using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fm27Editor.Core.Players;

/// <summary>One shortlisted player entry inside a named shortlist bucket.</summary>
public sealed record ShortlistItem(
    int PlayerId,
    string? Note,
    IReadOnlyList<string> Tags,
    DateTimeOffset AddedUtc);

/// <summary>One named shortlist bucket with its ordered player entries.</summary>
public sealed record ShortlistBucket(
    string Id,
    string Name,
    IReadOnlyList<ShortlistItem> Entries);

internal sealed class ShortlistItemDto
{
    public int PlayerId { get; set; }
    public string? Note { get; set; }
    public List<string>? Tags { get; set; }
    public DateTimeOffset AddedUtc { get; set; }
}

internal sealed class ShortlistBucketDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<ShortlistItemDto>? Entries { get; set; }
}

internal sealed class ShortlistFileDto
{
    public int Version { get; set; } = 1;
    public List<ShortlistBucketDto>? Buckets { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ShortlistFileDto))]
internal partial class ShortlistStoreJsonContext : JsonSerializerContext;

/// <summary>
/// Persistent, thread-safe JSON multi-bucket shortlist store under <c>%LocalApplicationData%\Fm27Editor\shortlists.json</c>.
/// Resilient to missing or corrupt JSON files and uses atomic temporary-file writes.
/// </summary>
public sealed class ShortlistStore
{
    const int CurrentFileVersion = 1;
    public const string DefaultBucketId = "starred";
    public const string DefaultBucketName = "Starred";

    static readonly (string Id, string Name)[] SeedBuckets =
    [
        (DefaultBucketId, DefaultBucketName),
        ("summer-targets", "Summer Targets"),
        ("wonderkids", "Wonderkids"),
        ("emergency-loans", "Emergency Loans"),
    ];

    static readonly Lazy<ShortlistStore> SharedInstance = new(() => new ShortlistStore());

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Fm27Editor",
        "shortlists.json");

    public static ShortlistStore Shared => SharedInstance.Value;

    public static ShortlistStore Open(string filePath) => new(filePath);

    readonly string _filePath;
    readonly object _gate = new();
    readonly List<ShortlistBucketDto> _buckets = [];

    public event Action? Changed;

    public string FilePath => _filePath;

    public ShortlistStore() : this(DefaultPath) { }

    public ShortlistStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Shortlist file path is required.", nameof(filePath));
        _filePath = Path.GetFullPath(filePath);
        LoadFromDisk();
    }

    public IReadOnlyList<ShortlistBucket> ListBuckets()
    {
        lock (_gate)
        {
            return _buckets.Select(ToModel).ToArray();
        }
    }

    public ShortlistBucket? GetBucket(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_gate)
        {
            var bucket = _buckets.FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.Ordinal));
            return bucket is null ? null : ToModel(bucket);
        }
    }

    public ShortlistBucket GetDefaultBucket()
    {
        lock (_gate)
        {
            var bucket = _buckets.FirstOrDefault(b => string.Equals(b.Id, DefaultBucketId, StringComparison.Ordinal))
                ?? _buckets[0];
            return ToModel(bucket);
        }
    }

    public bool ContainsPlayer(string bucketId, int playerId)
    {
        if (string.IsNullOrWhiteSpace(bucketId)) return false;
        lock (_gate)
        {
            var bucket = _buckets.FirstOrDefault(b => string.Equals(b.Id, bucketId, StringComparison.Ordinal));
            return bucket?.Entries?.Any(e => e.PlayerId == playerId) == true;
        }
    }

    public IReadOnlyList<string> BucketIdsForPlayer(int playerId)
    {
        lock (_gate)
        {
            return _buckets
                .Where(b => b.Entries?.Any(e => e.PlayerId == playerId) == true)
                .Select(b => b.Id)
                .ToArray();
        }
    }

    public ShortlistBucket CreateBucket(string name)
    {
        string trimmed = NormalizeRequiredName(name, nameof(name));
        ShortlistBucket created;
        lock (_gate)
        {
            string id = GenerateUniqueBucketId(trimmed);
            var dto = new ShortlistBucketDto
            {
                Id = id,
                Name = trimmed,
                Entries = [],
            };
            _buckets.Add(dto);
            SaveToDiskLocked();
            created = ToModel(dto);
        }
        Changed?.Invoke();
        return created;
    }

    public ShortlistBucket RenameBucket(string id, string newName)
    {
        string trimmed = NormalizeRequiredName(newName, nameof(newName));
        ShortlistBucket updated;
        lock (_gate)
        {
            var bucket = FindBucketLocked(id);
            bucket.Name = trimmed;
            SaveToDiskLocked();
            updated = ToModel(bucket);
        }
        Changed?.Invoke();
        return updated;
    }

    /// <summary>Deletes a bucket unless it is the protected default bucket, the last remaining bucket, or does not exist.</summary>
    public bool DeleteBucket(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || string.Equals(id, DefaultBucketId, StringComparison.Ordinal))
            return false;
        lock (_gate)
        {
            if (_buckets.Count <= 1) return false;
            int idx = _buckets.FindIndex(b => string.Equals(b.Id, id, StringComparison.Ordinal));
            if (idx < 0) return false;
            _buckets.RemoveAt(idx);
            SaveToDiskLocked();
        }
        Changed?.Invoke();
        return true;
    }

    public void AddPlayer(string bucketId, int playerId, string? note = null, IEnumerable<string>? tags = null)
    {
        bool changed = false;
        lock (_gate)
        {
            var bucket = FindBucketLocked(bucketId);
            bucket.Entries ??= [];
            var existing = bucket.Entries.FirstOrDefault(e => e.PlayerId == playerId);
            if (existing is null)
            {
                bucket.Entries.Add(new ShortlistItemDto
                {
                    PlayerId = playerId,
                    Note = NormalizeNote(note),
                    Tags = NormalizeTags(tags),
                    AddedUtc = DateTimeOffset.UtcNow,
                });
                changed = true;
            }
            else
            {
                if (note is not null)
                {
                    string? normalizedNote = NormalizeNote(note);
                    if (!string.Equals(existing.Note, normalizedNote, StringComparison.Ordinal))
                    {
                        existing.Note = normalizedNote;
                        changed = true;
                    }
                }
                if (tags is not null)
                {
                    var normalizedTags = NormalizeTags(tags);
                    if (!(existing.Tags ?? []).SequenceEqual(normalizedTags, StringComparer.Ordinal))
                    {
                        existing.Tags = normalizedTags;
                        changed = true;
                    }
                }
            }
            if (changed) SaveToDiskLocked();
        }
        if (changed) Changed?.Invoke();
    }

    public bool RemovePlayer(string bucketId, int playerId)
    {
        bool removed;
        lock (_gate)
        {
            var bucket = FindBucketLocked(bucketId);
            if (bucket.Entries is null) return false;
            int count = bucket.Entries.RemoveAll(e => e.PlayerId == playerId);
            removed = count > 0;
            if (removed) SaveToDiskLocked();
        }
        if (removed) Changed?.Invoke();
        return removed;
    }

    public int RemovePlayers(string bucketId, IEnumerable<int> playerIds)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        int removed;
        lock (_gate)
        {
            var bucket = FindBucketLocked(bucketId);
            if (bucket.Entries is null) return 0;
            var idSet = playerIds as ISet<int> ?? new HashSet<int>(playerIds);
            if (idSet.Count == 0) return 0;
            removed = bucket.Entries.RemoveAll(e => idSet.Contains(e.PlayerId));
            if (removed > 0) SaveToDiskLocked();
        }
        if (removed > 0) Changed?.Invoke();
        return removed;
    }

    public bool MovePlayer(string fromBucketId, string toBucketId, int playerId)
    {
        bool changed = false;
        lock (_gate)
        {
            var fromBucket = FindBucketLocked(fromBucketId);
            var toBucket = FindBucketLocked(toBucketId);
            fromBucket.Entries ??= [];
            toBucket.Entries ??= [];

            if (string.Equals(fromBucketId, toBucketId, StringComparison.Ordinal))
                return fromBucket.Entries.Any(e => e.PlayerId == playerId);

            if (!MoveEntryLocked(fromBucket, toBucket, playerId))
                return false;

            changed = true;
            SaveToDiskLocked();
        }
        if (changed) Changed?.Invoke();
        return true;
    }

    public int MovePlayers(string fromBucketId, string toBucketId, IEnumerable<int> playerIds)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        int moved = 0;
        lock (_gate)
        {
            var fromBucket = FindBucketLocked(fromBucketId);
            var toBucket = FindBucketLocked(toBucketId);
            fromBucket.Entries ??= [];
            toBucket.Entries ??= [];

            if (string.Equals(fromBucketId, toBucketId, StringComparison.Ordinal))
                return playerIds.Distinct().Count(id => fromBucket.Entries.Any(e => e.PlayerId == id));

            var seen = new HashSet<int>();
            foreach (int playerId in playerIds)
            {
                if (!seen.Add(playerId)) continue;
                if (MoveEntryLocked(fromBucket, toBucket, playerId))
                    moved++;
            }
            if (moved > 0) SaveToDiskLocked();
        }
        if (moved > 0) Changed?.Invoke();
        return moved;
    }

    static bool MoveEntryLocked(ShortlistBucketDto fromBucket, ShortlistBucketDto toBucket, int playerId)
    {
        var fromEntries = fromBucket.Entries!;
        var toEntries = toBucket.Entries!;
        int fromIndex = fromEntries.FindIndex(e => e.PlayerId == playerId);
        if (fromIndex < 0) return false;

        var moving = fromEntries[fromIndex];
        fromEntries.RemoveAt(fromIndex);

        var targetExisting = toEntries.FirstOrDefault(e => e.PlayerId == playerId);
        if (targetExisting is null)
        {
            toEntries.Add(new ShortlistItemDto
            {
                PlayerId = moving.PlayerId,
                Note = moving.Note,
                Tags = [.. (moving.Tags ?? [])],
                AddedUtc = moving.AddedUtc,
            });
        }
        else
        {
            if (string.IsNullOrWhiteSpace(targetExisting.Note) && !string.IsNullOrWhiteSpace(moving.Note))
                targetExisting.Note = moving.Note;
            targetExisting.Tags = NormalizeTags((targetExisting.Tags ?? []).Concat(moving.Tags ?? []));
        }
        return true;
    }

    public bool SetNote(string bucketId, int playerId, string? note)
    {
        bool changed = false;
        lock (_gate)
        {
            var bucket = FindBucketLocked(bucketId);
            var entry = bucket.Entries?.FirstOrDefault(e => e.PlayerId == playerId);
            if (entry is null) return false;
            string? normalized = NormalizeNote(note);
            if (!string.Equals(entry.Note, normalized, StringComparison.Ordinal))
            {
                entry.Note = normalized;
                changed = true;
                SaveToDiskLocked();
            }
        }
        if (changed) Changed?.Invoke();
        return true;
    }

    public bool SetTags(string bucketId, int playerId, IEnumerable<string>? tags)
    {
        bool changed = false;
        lock (_gate)
        {
            var bucket = FindBucketLocked(bucketId);
            var entry = bucket.Entries?.FirstOrDefault(e => e.PlayerId == playerId);
            if (entry is null) return false;
            var normalized = NormalizeTags(tags);
            if (!(entry.Tags ?? []).SequenceEqual(normalized, StringComparer.Ordinal))
            {
                entry.Tags = normalized;
                changed = true;
                SaveToDiskLocked();
            }
        }
        if (changed) Changed?.Invoke();
        return true;
    }

    public bool SetNoteAndTags(string bucketId, int playerId, string? note, IEnumerable<string>? tags)
    {
        bool changed = false;
        lock (_gate)
        {
            var bucket = FindBucketLocked(bucketId);
            var entry = bucket.Entries?.FirstOrDefault(e => e.PlayerId == playerId);
            if (entry is null) return false;

            string? normalizedNote = NormalizeNote(note);
            if (!string.Equals(entry.Note, normalizedNote, StringComparison.Ordinal))
            {
                entry.Note = normalizedNote;
                changed = true;
            }

            var normalizedTags = NormalizeTags(tags);
            if (!(entry.Tags ?? []).SequenceEqual(normalizedTags, StringComparer.Ordinal))
            {
                entry.Tags = normalizedTags;
                changed = true;
            }

            if (changed) SaveToDiskLocked();
        }
        if (changed) Changed?.Invoke();
        return true;
    }

    public int ImportIds(string bucketId, IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        int added = 0;
        lock (_gate)
        {
            var bucket = FindBucketLocked(bucketId);
            bucket.Entries ??= [];
            var present = bucket.Entries.Select(e => e.PlayerId).ToHashSet();
            var now = DateTimeOffset.UtcNow;
            foreach (int id in ids)
            {
                if (!present.Add(id)) continue;
                bucket.Entries.Add(new ShortlistItemDto
                {
                    PlayerId = id,
                    Note = null,
                    Tags = [],
                    AddedUtc = now,
                });
                added++;
            }
            if (added > 0) SaveToDiskLocked();
        }
        if (added > 0) Changed?.Invoke();
        return added;
    }

    ShortlistBucketDto FindBucketLocked(string bucketId)
    {
        if (string.IsNullOrWhiteSpace(bucketId))
            throw new KeyNotFoundException("Shortlist bucket ID is required.");
        return _buckets.FirstOrDefault(b => string.Equals(b.Id, bucketId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"Shortlist bucket '{bucketId}' was not found.");
    }

    string GenerateUniqueBucketId(string name)
    {
        var sb = new StringBuilder();
        bool prevDash = false;
        foreach (char ch in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        string baseId = sb.ToString().Trim('-');
        if (string.IsNullOrEmpty(baseId)) baseId = "list";

        string candidate = baseId;
        int suffix = 2;
        while (_buckets.Any(b => string.Equals(b.Id, candidate, StringComparison.Ordinal)))
        {
            candidate = $"{baseId}-{suffix}";
            suffix++;
        }
        return candidate;
    }

    void LoadFromDisk()
    {
        lock (_gate)
        {
            _buckets.Clear();
            try
            {
                if (File.Exists(_filePath))
                {
                    string json = File.ReadAllText(_filePath);
                    var dto = JsonSerializer.Deserialize(json, ShortlistStoreJsonContext.Default.ShortlistFileDto);
                    if (dto?.Buckets is { Count: > 0 })
                    {
                        var seenIds = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var b in dto.Buckets)
                        {
                            if (b is null || string.IsNullOrWhiteSpace(b.Id) || string.IsNullOrWhiteSpace(b.Name)) continue;
                            if (!seenIds.Add(b.Id)) continue;

                            var dedupEntries = new List<ShortlistItemDto>();
                            var seenPlayers = new HashSet<int>();
                            foreach (var e in b.Entries ?? [])
                            {
                                if (e is null || !seenPlayers.Add(e.PlayerId)) continue;
                                dedupEntries.Add(new ShortlistItemDto
                                {
                                    PlayerId = e.PlayerId,
                                    Note = NormalizeNote(e.Note),
                                    Tags = NormalizeTags(e.Tags),
                                    AddedUtc = e.AddedUtc == default ? DateTimeOffset.UtcNow : e.AddedUtc,
                                });
                            }

                            _buckets.Add(new ShortlistBucketDto
                            {
                                Id = b.Id.Trim(),
                                Name = b.Name.Trim(),
                                Entries = dedupEntries,
                            });
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                _buckets.Clear();
            }

            if (_buckets.Count == 0)
            {
                foreach (var (id, name) in SeedBuckets)
                {
                    _buckets.Add(new ShortlistBucketDto
                    {
                        Id = id,
                        Name = name,
                        Entries = [],
                    });
                }
            }
            else if (_buckets.All(b => !string.Equals(b.Id, DefaultBucketId, StringComparison.Ordinal)))
            {
                _buckets.Insert(0, new ShortlistBucketDto
                {
                    Id = DefaultBucketId,
                    Name = DefaultBucketName,
                    Entries = [],
                });
            }
        }
    }

    void SaveToDiskLocked()
    {
        string tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var dto = new ShortlistFileDto
            {
                Version = CurrentFileVersion,
                Buckets = _buckets,
            };
            string json = JsonSerializer.Serialize(dto, ShortlistStoreJsonContext.Default.ShortlistFileDto);
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    static ShortlistBucket ToModel(ShortlistBucketDto dto) =>
        new(
            dto.Id,
            dto.Name,
            (dto.Entries ?? [])
                .Select(e => new ShortlistItem(
                    e.PlayerId,
                    e.Note,
                    (e.Tags ?? []).ToArray(),
                    e.AddedUtc))
                .ToArray());

    static string NormalizeRequiredName(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Bucket name is required.", paramName);
        return value.Trim();
    }

    static string? NormalizeNote(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    static List<string> NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null) return [];
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in tags)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string trimmed = raw.Trim();
            if (seen.Add(trimmed))
                list.Add(trimmed);
        }
        return list;
    }
}
