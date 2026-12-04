using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Players;

/// <summary>A single chronological CA/PA and attribute-group snapshot for one player on one in-game date.</summary>
public sealed record DevelopmentSnapshot(
    DateOnly GameDate,
    short CurrentAbility,
    short PotentialAbility,
    int? Age,
    long? AskingPrice,
    int? PhysicalAvg,
    int? TechnicalAvg,
    int? MentalAvg,
    bool IsManual = false);

public enum DevelopmentStatus
{
    InsufficientData,
    Breakout,
    Steady,
    Stagnating,
    Peaked,
    Declining,
}

public enum PeerCohortScope
{
    None,
    AgeAndPosition,
    AgeOnly,
    AllPlayers,
}

/// <summary>Computed progression metrics, stagnation/breakout classification, and CA-by-age peer benchmark.</summary>
public sealed record PlayerTrajectory(
    IReadOnlyList<DevelopmentSnapshot> History,
    int? CaDelta,
    double? VelocityPer90Days,
    double? VelocityPerYear,
    int ElapsedDays,
    bool IsStagnating,
    bool IsBreakout,
    DevelopmentStatus Status,
    double? PeerPercentile,
    int PeerCount,
    double? PeerAverageCa,
    PeerCohortScope PeerScope);

internal sealed record LedgerFileDto(
    int Version,
    Dictionary<string, Dictionary<string, List<DevelopmentSnapshot>>> Saves);

[JsonSourceGenerationOptions(WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LedgerFileDto))]
internal partial class DevelopmentLedgerJsonContext : JsonSerializerContext;

/// <summary>
/// Persistent, save-scoped player development ledger tracking CA/PA snapshots across in-game dates.
/// Thread-safe and resilient to missing or corrupt JSON files.
/// </summary>
public sealed class PlayerDevelopmentLedger
{
    const int CurrentFileVersion = 1;
    const int MinPositionCohortSize = 3;

    static readonly PlayerAttribute[] TechnicalAttributes = Enum.GetValues<PlayerAttribute>()
        .Where(a => PlayerAttributeInfo.GroupOf(a) == AttributeGroup.Technical)
        .ToArray();

    static readonly PlayerAttribute[] MentalAttributes = Enum.GetValues<PlayerAttribute>()
        .Where(a => PlayerAttributeInfo.GroupOf(a) == AttributeGroup.Mental)
        .ToArray();

    static readonly PlayerAttribute[] PhysicalAttributes = Enum.GetValues<PlayerAttribute>()
        .Where(a => PlayerAttributeInfo.GroupOf(a) == AttributeGroup.Physical
            && a is not (PlayerAttribute.LeftFoot or PlayerAttribute.RightFoot))
        .ToArray();

    static readonly int MaxTechnicalIdx = TechnicalAttributes.Length > 0 ? TechnicalAttributes.Max(a => (int)a) : -1;
    static readonly int MaxMentalIdx = MentalAttributes.Length > 0 ? MentalAttributes.Max(a => (int)a) : -1;
    static readonly int MaxPhysicalIdx = PhysicalAttributes.Length > 0 ? PhysicalAttributes.Max(a => (int)a) : -1;

    static readonly Lazy<PlayerDevelopmentLedger> SharedInstance = new(() => new PlayerDevelopmentLedger());

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Fm27Editor",
        "dev-ledger.json");

    public static PlayerDevelopmentLedger Shared => SharedInstance.Value;

    public static PlayerDevelopmentLedger Open(string filePath) => new(filePath);

    readonly string _filePath;
    readonly object _gate = new();
    readonly object _ioGate = new();
    readonly Dictionary<string, Dictionary<int, List<DevelopmentSnapshot>>> _saves = new(StringComparer.Ordinal);

    public string FilePath => _filePath;

    public PlayerDevelopmentLedger() : this(DefaultPath) { }

    public PlayerDevelopmentLedger(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Ledger file path is required", nameof(filePath));
        _filePath = Path.GetFullPath(filePath);
        LoadFromDisk();
    }

    /// <summary>Computes a stable save key across seasons/reloads using human managers and a club/player fingerprint.</summary>
    public static string BuildSaveKey(
        OffsetProfile? profile,
        IEnumerable<StaffRecord>? staff = null,
        IEnumerable<ClubEntry>? clubs = null,
        IEnumerable<PlayerRecord>? players = null)
    {
        string store = profile?.Build?.Contains("Game Pass", StringComparison.OrdinalIgnoreCase) == true ? "gamepass" : "steam";
        string? fingerprint = ComputeEntityFingerprint(store, profile, clubs, players);

        if (staff is not null)
        {
            int[] managerIds = staff
                .Where(s => s.Kind.Manager && s.Id > 0)
                .Select(s => s.Id)
                .Distinct()
                .Order()
                .ToArray();
            if (managerIds.Length > 0)
            {
                string mgrPart = string.Join(',', managerIds);
                return fingerprint is not null
                    ? $"{store}:{mgrPart}:fp:{fingerprint}"
                    : $"{store}:{mgrPart}";
            }
        }

        return fingerprint is not null ? $"{store}:fp:{fingerprint}" : $"{store}:default";
    }

    static string? ComputeEntityFingerprint(
        string store,
        OffsetProfile? profile,
        IEnumerable<ClubEntry>? clubs,
        IEnumerable<PlayerRecord>? players)
    {
        var sb = new StringBuilder();
        sb.Append(store).Append('|').Append(profile?.Build ?? "");
        bool hasEntities = false;

        if (clubs is not null)
        {
            foreach (var c in clubs.Where(c => c.Id is > 0 || !string.IsNullOrWhiteSpace(c.DisplayName))
                .OrderBy(c => c.Id ?? int.MaxValue)
                .ThenBy(c => c.DisplayName, StringComparer.Ordinal)
                .Take(12))
            {
                hasEntities = true;
                sb.Append("|c:").Append(c.Id ?? 0).Append(':').Append(c.DisplayName);
            }
        }

        if (players is not null)
        {
            foreach (var p in players.Where(p => p.Id is > 0)
                .OrderBy(p => p.Id!.Value)
                .Take(12))
            {
                hasEntities = true;
                sb.Append("|p:").Append(p.Id!.Value).Append(':').Append(p.DisplayName);
            }
        }

        if (!hasEntities) return null;
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    /// <summary>Creates a <see cref="DevelopmentSnapshot"/> from a player record at the specified in-game date.</summary>
    public static DevelopmentSnapshot CreateSnapshot(PlayerRecord player, DateOnly gameDate, bool manual = false)
    {
        ArgumentNullException.ThrowIfNull(player);
        int? age = player.AgeOn(gameDate) ?? player.Age;
        return new DevelopmentSnapshot(
            GameDate: gameDate,
            CurrentAbility: player.CurrentAbility,
            PotentialAbility: player.PotentialAbility,
            Age: age,
            AskingPrice: player.DisplayAskingPrice,
            PhysicalAvg: AverageAttributes(player, PhysicalAttributes, MaxPhysicalIdx),
            TechnicalAvg: AverageAttributes(player, TechnicalAttributes, MaxTechnicalIdx),
            MentalAvg: AverageAttributes(player, MentalAttributes, MaxMentalIdx),
            IsManual: manual);
    }

    /// <summary>Records a single player snapshot in memory. Returns true if a snapshot was added or updated.</summary>
    public bool RecordPlayer(string saveKey, DateOnly gameDate, PlayerRecord player, bool manual = false)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (string.IsNullOrWhiteSpace(saveKey) || player.Id is not > 0) return false;
        var snapshot = CreateSnapshot(player, gameDate, manual);
        lock (_gate)
            return UpsertLocked(saveKey, player.Id.Value, snapshot);
    }

    /// <summary>Records a batch of players in memory without blocking on disk I/O. Returns the count of added/updated entries.</summary>
    public int RecordBatch(string saveKey, DateOnly gameDate, IEnumerable<PlayerRecord> players, bool manual = false)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (string.IsNullOrWhiteSpace(saveKey)) return 0;

        var prepared = new List<(int PlayerId, DevelopmentSnapshot Snapshot)>();
        foreach (var player in players)
        {
            if (player is null || player.Id is not > 0) continue;
            prepared.Add((player.Id.Value, CreateSnapshot(player, gameDate, manual)));
        }
        if (prepared.Count == 0) return 0;

        int changed = 0;
        lock (_gate)
        {
            foreach (var (playerId, snapshot) in prepared)
            {
                if (UpsertLocked(saveKey, playerId, snapshot))
                    changed++;
            }
        }
        return changed;
    }

    /// <summary>Records a batch and persists asynchronously without throwing or blocking the caller.</summary>
    public Task<int> RecordBatchAsync(
        string saveKey,
        DateOnly gameDate,
        IEnumerable<PlayerRecord> players,
        bool manual = false,
        CancellationToken ct = default) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            int changed = RecordBatch(saveKey, gameDate, players, manual);
            if (changed > 0 || !File.Exists(_filePath))
                Save();
            return changed;
        }, ct);

    /// <summary>Persists the current ledger state atomically to disk. Never throws on IO errors.</summary>
    public bool Save()
    {
        LedgerFileDto dto;
        lock (_gate)
        {
            var savesCopy = new Dictionary<string, Dictionary<string, List<DevelopmentSnapshot>>>(_saves.Count, StringComparer.Ordinal);
            foreach (var (saveKey, playersMap) in _saves)
            {
                var pCopy = new Dictionary<string, List<DevelopmentSnapshot>>(playersMap.Count, StringComparer.Ordinal);
                foreach (var (playerId, snapshots) in playersMap)
                    pCopy[playerId.ToString(CultureInfo.InvariantCulture)] = [.. snapshots];
                savesCopy[saveKey] = pCopy;
            }
            dto = new LedgerFileDto(CurrentFileVersion, savesCopy);
        }

        lock (_ioGate)
        {
            string? directory = Path.GetDirectoryName(_filePath);
            string temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                string json = JsonSerializer.Serialize(dto, DevelopmentLedgerJsonContext.Default.LedgerFileDto);
                File.WriteAllText(temporary, json);
                File.Move(temporary, _filePath, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                return false;
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch { }
            }
        }
    }

    /// <summary>Persists the ledger state asynchronously on a background thread.</summary>
    public Task<bool> SaveAsync(CancellationToken ct = default) =>
        Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return Save();
        }, ct);

    /// <summary>Returns the chronological snapshot history for a player in a save.</summary>
    public IReadOnlyList<DevelopmentSnapshot> GetHistory(string saveKey, int playerId)
    {
        if (string.IsNullOrWhiteSpace(saveKey) || playerId <= 0) return [];
        lock (_gate)
        {
            if (_saves.TryGetValue(saveKey, out var playersMap) && playersMap.TryGetValue(playerId, out var list))
                return list.ToArray();
            return [];
        }
    }

    /// <summary>
    /// Computes CA progression delta, velocity (per 90 days and per year), stagnation/breakout flags,
    /// and CA-by-age benchmark percentile against <paramref name="peerPool"/>.
    /// </summary>
    public PlayerTrajectory ComputeTrajectory(
        string saveKey,
        PlayerRecord player,
        IReadOnlyList<PlayerRecord>? peerPool = null,
        PlayerPosition? targetPosition = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var history = player.Id is > 0 ? GetHistory(saveKey, player.Id.Value) : [];

        int? caDelta = null;
        double? velocityPer90Days = null;
        double? velocityPerYear = null;
        int elapsedDays = 0;

        if (history.Count >= 2)
        {
            var first = history[0];
            var latest = history[^1];
            caDelta = latest.CurrentAbility - first.CurrentAbility;
            elapsedDays = latest.GameDate.DayNumber - first.GameDate.DayNumber;
            if (elapsedDays > 0)
            {
                velocityPer90Days = Math.Round(caDelta.Value * 90.0 / elapsedDays, 2);
                velocityPerYear = Math.Round(caDelta.Value * 365.25 / elapsedDays, 2);
            }
        }

        int? age = player.Age ?? (history.Count > 0 ? history[^1].Age : null);
        int headroom = player.PotentialAbility is >= 1 and <= 200
            ? player.PotentialAbility - player.CurrentAbility
            : 0;

        bool isStagnating = history.Count >= 2
            && elapsedDays >= 90
            && caDelta <= 0
            && headroom >= 15
            && age is <= 24;

        bool isBreakout = history.Count >= 2
            && elapsedDays > 0
            && !isStagnating
            && caDelta >= 3
            && velocityPer90Days >= 3.0;

        var status = history.Count < 2 || elapsedDays <= 0
            ? DevelopmentStatus.InsufficientData
            : isStagnating
                ? DevelopmentStatus.Stagnating
                : isBreakout
                    ? DevelopmentStatus.Breakout
                    : caDelta < 0
                        ? DevelopmentStatus.Declining
                        : caDelta == 0 && (headroom <= 5 || age is >= 27)
                            ? DevelopmentStatus.Peaked
                            : DevelopmentStatus.Steady;

        var (percentile, peerCount, peerAverageCa, peerScope) = ComputePeerBenchmark(player, age, history, peerPool, targetPosition);

        return new PlayerTrajectory(
            History: history,
            CaDelta: caDelta,
            VelocityPer90Days: velocityPer90Days,
            VelocityPerYear: velocityPerYear,
            ElapsedDays: elapsedDays,
            IsStagnating: isStagnating,
            IsBreakout: isBreakout,
            Status: status,
            PeerPercentile: percentile,
            PeerCount: peerCount,
            PeerAverageCa: peerAverageCa,
            PeerScope: peerScope);
    }

    static (double? Percentile, int Count, double? AvgCa, PeerCohortScope Scope) ComputePeerBenchmark(
        PlayerRecord player,
        int? targetAge,
        IReadOnlyList<DevelopmentSnapshot> history,
        IReadOnlyList<PlayerRecord>? peerPool,
        PlayerPosition? targetPosition)
    {
        if (peerPool is null || peerPool.Count == 0)
            return (null, 0, null, PeerCohortScope.None);

        var sameGender = new List<PlayerRecord>();
        var allOthers = new List<PlayerRecord>();
        for (int i = 0; i < peerPool.Count; i++)
        {
            var p = peerPool[i];
            if (p is null || IsSamePlayer(player, p)) continue;
            allOthers.Add(p);
            if (p.Gender == player.Gender)
                sameGender.Add(p);
        }

        if (allOthers.Count == 0)
            return (null, 0, null, PeerCohortScope.None);

        var basePool = sameGender.Count > 0 ? sameGender : allOthers;

        DateOnly? referenceDate = player.GameDate ?? (history.Count > 0 ? history[^1].GameDate : null);
        int? AgeOf(PlayerRecord p) => p.Age ?? (referenceDate is { } d ? p.AgeOn(d) : null);

        var targetBucket = targetPosition is { } pos
            ? PositionBucketOf(pos)
            : PrimaryPositionBucket(player);

        var ageCohort = new List<PlayerRecord>();
        var posCohort = new List<PlayerRecord>();
        if (targetAge is { } age)
        {
            for (int i = 0; i < basePool.Count; i++)
            {
                var p = basePool[i];
                if (AgeOf(p) is { } pa && Math.Abs(pa - age) <= 1)
                {
                    ageCohort.Add(p);
                    if (PrimaryPositionBucket(p) == targetBucket)
                        posCohort.Add(p);
                }
            }
        }

        List<PlayerRecord> selected;
        PeerCohortScope scope;
        if (posCohort.Count >= MinPositionCohortSize)
        {
            selected = posCohort;
            scope = PeerCohortScope.AgeAndPosition;
        }
        else if (ageCohort.Count > 0)
        {
            if (posCohort.Count > 0 && ageCohort.Count == posCohort.Count)
            {
                selected = posCohort;
                scope = PeerCohortScope.AgeAndPosition;
            }
            else
            {
                selected = ageCohort;
                scope = PeerCohortScope.AgeOnly;
            }
        }
        else
        {
            selected = basePool;
            scope = PeerCohortScope.AllPlayers;
        }

        int below = 0, equal = 0;
        long sumCa = 0;
        for (int i = 0; i < selected.Count; i++)
        {
            var peer = selected[i];
            sumCa += peer.CurrentAbility;
            if (peer.CurrentAbility < player.CurrentAbility) below++;
            else if (peer.CurrentAbility == player.CurrentAbility) equal++;
        }

        double percentile = Math.Round((below + 0.5 * equal) / selected.Count * 100.0, 1);
        double avgCa = Math.Round(sumCa / (double)selected.Count, 1);
        return (percentile, selected.Count, avgCa, scope);
    }

    static bool IsSamePlayer(PlayerRecord a, PlayerRecord b)
    {
        if (a.Id is > 0 && b.Id is > 0) return a.Id.Value == b.Id.Value;
        if (a.Address != 0 && b.Address != 0) return a.Address == b.Address;
        return ReferenceEquals(a, b);
    }

    enum PositionBucket { Goalkeeper, Defender, Midfielder, Attacker }

    static PositionBucket PositionBucketOf(PlayerPosition position) => position switch
    {
        PlayerPosition.Goalkeeper => PositionBucket.Goalkeeper,
        PlayerPosition.DefenderLeft or PlayerPosition.DefenderCentral or PlayerPosition.DefenderRight
            or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight => PositionBucket.Defender,
        PlayerPosition.AttackingMidLeft or PlayerPosition.AttackingMidRight
            or PlayerPosition.Striker => PositionBucket.Attacker,
        _ => PositionBucket.Midfielder,
    };

    static PositionBucket PrimaryPositionBucket(PlayerRecord player)
    {
        var positions = player.Positions;
        if (positions is null || positions.Length == 0) return PositionBucket.Midfielder;
        int bestIndex = 0;
        byte bestValue = positions[0];
        for (int i = 1; i < positions.Length; i++)
        {
            if (positions[i] > bestValue)
            {
                bestValue = positions[i];
                bestIndex = i;
            }
        }
        return PositionBucketOf((PlayerPosition)bestIndex);
    }

    static int? AverageAttributes(PlayerRecord player, PlayerAttribute[] attributes, int maxIdx)
    {
        if (player.RawAttributes is null || player.AttributeScale <= 0 || attributes.Length == 0 || maxIdx < 0)
            return null;
        if (player.RawAttributes.Length <= maxIdx)
            return null;

        double total = 0;
        foreach (var attr in attributes)
            total += player.Attribute(attr);
        return (int)Math.Round(total / attributes.Length);
    }

    bool UpsertLocked(string saveKey, int playerId, DevelopmentSnapshot snapshot)
    {
        if (!_saves.TryGetValue(saveKey, out var playersMap))
        {
            playersMap = new Dictionary<int, List<DevelopmentSnapshot>>();
            _saves[saveKey] = playersMap;
        }
        if (!playersMap.TryGetValue(playerId, out var list))
        {
            list = [snapshot];
            playersMap[playerId] = list;
            return true;
        }

        // Fast path: most loads advance chronologically.
        if (list.Count == 0 || list[^1].GameDate < snapshot.GameDate)
        {
            list.Add(snapshot);
            return true;
        }
        if (list[^1].GameDate == snapshot.GameDate)
        {
            var existing = list[^1];
            var merged = snapshot with { IsManual = existing.IsManual || snapshot.IsManual };
            if (existing == merged) return false;
            list[^1] = merged;
            return true;
        }

        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            var cmp = list[mid].GameDate.CompareTo(snapshot.GameDate);
            if (cmp == 0)
            {
                var existing = list[mid];
                var merged = snapshot with { IsManual = existing.IsManual || snapshot.IsManual };
                if (existing == merged) return false;
                list[mid] = merged;
                return true;
            }
            if (cmp < 0) lo = mid + 1;
            else hi = mid - 1;
        }

        list.Insert(lo, snapshot);
        return true;
    }

    void LoadFromDisk()
    {
        lock (_ioGate)
        {
            if (!File.Exists(_filePath)) return;
            LedgerFileDto? dto;
            try
            {
                string json = File.ReadAllText(_filePath);
                if (string.IsNullOrWhiteSpace(json)) return;
                dto = JsonSerializer.Deserialize(json, DevelopmentLedgerJsonContext.Default.LedgerFileDto);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                return;
            }

            if (dto?.Saves is null) return;
            lock (_gate)
            {
                _saves.Clear();
                foreach (var (saveKey, rawPlayers) in dto.Saves)
                {
                    if (string.IsNullOrWhiteSpace(saveKey) || rawPlayers is null) continue;
                    foreach (var (playerIdText, rawSnapshots) in rawPlayers)
                    {
                        if (!int.TryParse(playerIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int playerId)
                            || playerId <= 0
                            || rawSnapshots is null)
                            continue;
                        foreach (var snap in rawSnapshots)
                        {
                            if (snap is not null)
                                UpsertLocked(saveKey, playerId, snap);
                        }
                    }
                }
            }
        }
    }
}
