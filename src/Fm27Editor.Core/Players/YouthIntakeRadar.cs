using System.Globalization;
using Fm27Editor.Core.Clubs;

namespace Fm27Editor.Core.Players;

/// <summary>A nation's usual youth intake window evaluated against a given in-game date.</summary>
public sealed record UpcomingIntakeWindow(
    string Nation,
    YouthIntakeWindow Window,
    string WindowText,
    bool IsOpen,
    int DaysUntilOpen,
    int DaysRemaining,
    DateOnly NextStart,
    DateOnly NextEnd);

/// <summary>How a regen prospect was identified during a radar scan.</summary>
public enum RegenDiscoverySource
{
    BaselineDiff,
    AgeAndIdFilter,
}

/// <summary>Ranked youth prospect discovered by <see cref="YouthIntakeRadar"/>.</summary>
public sealed record RegenProspect(
    PlayerRecord Player,
    int? Age,
    int CurrentAbility,
    int PotentialAbility,
    RoleDefinition BestRole,
    PlayerPosition BestPosition,
    double BestRoleScore,
    string BestRoleGrade,
    PersonalityClassification Personality,
    int Professionalism,
    int Determination,
    int InjuryProneness,
    double WonderkidProspectScore,
    RegenDiscoverySource Source,
    bool IsKnownRegenId);

/// <summary>Output of a youth intake radar scan.</summary>
public sealed record YouthIntakeScanResult(
    IReadOnlyList<RegenProspect> Prospects,
    bool UsedBaselineDiff,
    int? RegenIdFloor,
    int TotalEvaluated,
    RegenDiffResult? DiffResult = null);

/// <summary>
/// Legitimate Youth Intake Radar &amp; Regen Diff: tracks upcoming/active global intake windows from
/// <see cref="YouthIntakeWindows"/>, isolates newly spawned players via baseline snapshots or
/// <see cref="RegenIntakeDiff"/>, and ranks prospects by PA, tactical role fit, personality and hidden traits.
/// </summary>
public static class YouthIntakeRadar
{
    static readonly int AttributeCount = Enum.GetValues<PlayerAttribute>().Length;
    static readonly int PositionCount = Enum.GetValues<PlayerPosition>().Length;
    static readonly int PersonalityCount = Enum.GetValues<PersonalityAttribute>().Length;

    static readonly HashSet<string> ElitePersonalities = new(StringComparer.OrdinalIgnoreCase)
    {
        "Model Citizen",
        "Model Professional",
        "Perfectionist",
        "Resolute",
        "Driven",
        "Professional",
        "Fairly Professional",
    };

    /// <summary>Canonical nation labels known to <see cref="YouthIntakeWindows"/>.</summary>
    public static IReadOnlyList<string> KnownNations { get; } =
    [
        "Austria", "Albania", "Andorra", "Azerbaijan", "Belarus", "Belgium", "Bosnia & Herzegovina",
        "Bulgaria", "Croatia", "Czech Rep.", "Cyprus", "Denmark", "England", "Finland", "Faroe Islands",
        "France", "Germany", "Greece", "Gibraltar", "Holland", "Hungary", "Iceland", "Ireland", "Israel",
        "Italy", "Kosovo", "Latvia", "Lithuania", "Luxembourg", "Malta", "Montenegro", "N. Ireland",
        "North Macedonia", "Norway", "Poland", "Portugal", "Romania", "Russia", "San Marino", "Scotland",
        "Serbia", "Slovakia", "Slovenia", "Spain", "Sweden", "Switzerland", "Türkiye", "Ukraine", "Wales",
        "Argentina", "Bolivia", "Brazil", "Chile", "Colombia", "Ecuador", "Paraguay", "Peru", "Uruguay",
        "Venezuela", "Canada", "Costa Rica", "Mexico", "U.S.A", "South Africa", "Australia", "India",
        "Indonesia", "Japan", "South Korea",
    ];

    /// <summary>
    /// Lists nations whose usual intake window is currently open or opens within <paramref name="horizonDays"/>,
    /// handling year wraparound (e.g. December into January). Active windows appear first, then soonest upcoming.
    /// </summary>
    public static IReadOnlyList<UpcomingIntakeWindow> UpcomingWindows(DateOnly today, int horizonDays = 14)
    {
        if (horizonDays < 0)
            throw new ArgumentOutOfRangeException(nameof(horizonDays), horizonDays, "Horizon days cannot be negative");

        var list = new List<UpcomingIntakeWindow>(KnownNations.Count);
        foreach (string nation in KnownNations)
        {
            if (YouthIntakeWindows.UsualFor(nation) is not { } window) continue;
            var evaluated = EvaluateWindow(nation, window, today);
            if (evaluated.IsOpen || evaluated.DaysUntilOpen <= horizonDays)
                list.Add(evaluated);
        }

        return list
            .OrderByDescending(w => w.IsOpen)
            .ThenBy(w => w.IsOpen ? w.DaysRemaining : w.DaysUntilOpen)
            .ThenBy(w => w.Nation, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Evaluates a single nation's intake window relative to <paramref name="today"/>, including Dec→Jan wraparound.</summary>
    public static UpcomingIntakeWindow EvaluateWindow(string nation, YouthIntakeWindow window, DateOnly today)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nation);
        ArgumentNullException.ThrowIfNull(window);

        bool wrapsYear = window.EndMonth < window.StartMonth
            || (window.EndMonth == window.StartMonth && window.EndDay < window.StartDay);

        for (int startYear = today.Year - 1; startYear <= today.Year; startYear++)
        {
            var start = SafeDate(startYear, window.StartMonth, window.StartDay);
            var end = SafeDate(wrapsYear ? startYear + 1 : startYear, window.EndMonth, window.EndDay);
            if (today >= start && today <= end)
            {
                return new UpcomingIntakeWindow(
                    nation,
                    window,
                    YouthIntakeWindows.FormatUsual(window),
                    IsOpen: true,
                    DaysUntilOpen: 0,
                    DaysRemaining: end.DayNumber - today.DayNumber,
                    NextStart: start,
                    NextEnd: end);
            }
        }

        DateOnly nextStart = default;
        DateOnly nextEnd = default;
        int bestDays = int.MaxValue;
        for (int startYear = today.Year; startYear <= today.Year + 1; startYear++)
        {
            var start = SafeDate(startYear, window.StartMonth, window.StartDay);
            if (start <= today) continue;
            int days = start.DayNumber - today.DayNumber;
            if (days < bestDays)
            {
                bestDays = days;
                nextStart = start;
                nextEnd = SafeDate(wrapsYear ? startYear + 1 : startYear, window.EndMonth, window.EndDay);
            }
        }

        return new UpcomingIntakeWindow(
            nation,
            window,
            YouthIntakeWindows.FormatUsual(window),
            IsOpen: false,
            DaysUntilOpen: bestDays,
            DaysRemaining: 0,
            NextStart: nextStart,
            NextEnd: nextEnd);
    }

    /// <summary>Captures a baseline set of valid player IDs for later diffing.</summary>
    public static HashSet<int> CaptureBaselineIds(IEnumerable<PlayerRecord> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        var ids = new HashSet<int>();
        foreach (var player in players)
            if (player.Id is > 0) ids.Add(player.Id.Value);
        return ids;
    }

    /// <summary>
    /// Scans <paramref name="players"/> for newly spawned regens (against <paramref name="baselineIds"/> when provided,
    /// or via age &amp; <see cref="RegenIds"/> floor otherwise) and ranks every discovered regen by composite
    /// <see cref="RegenProspect.WonderkidProspectScore"/>.
    /// </summary>
    public static YouthIntakeScanResult ScanRegens(
        IEnumerable<PlayerRecord> players,
        IReadOnlySet<int>? baselineIds = null,
        DateOnly? gameDate = null,
        int maxAge = 17,
        int minPotentialAbility = 0,
        TacticalStyle style = TacticalStyle.Balanced,
        int? regenIdFloorOverride = null)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (maxAge < 0)
            throw new ArgumentOutOfRangeException(nameof(maxAge), maxAge, "Maximum age cannot be negative");
        if (minPotentialAbility is < 0 or > 200)
            throw new ArgumentOutOfRangeException(nameof(minPotentialAbility), minPotentialAbility, "Minimum PA must be 0-200");

        int? floor = regenIdFloorOverride ?? RegenIds.Current;
        bool useDiff = baselineIds is not null;
        var prospects = new List<RegenProspect>();
        int totalEvaluated = 0;

        foreach (var player in players)
        {
            totalEvaluated++;
            int? age = ResolveAge(player, gameDate);
            bool isKnownRegen = floor is { } validFloor && validFloor > 0 && player.Id is { } pid && pid >= validFloor;

            if (useDiff)
            {
                if (player.Id is not { } id || id <= 0) continue;
                if (baselineIds!.Contains(id)) continue;
                if (age is > 0 && age > maxAge) continue;
            }
            else
            {
                if (age is not { } validAge || validAge < 0 || validAge > maxAge) continue;
                if (floor is { } f && f > 0 && !isKnownRegen) continue;
            }

            if (player.PotentialAbility < minPotentialAbility) continue;

            prospects.Add(EvaluateProspect(
                player,
                age,
                style,
                useDiff ? RegenDiscoverySource.BaselineDiff : RegenDiscoverySource.AgeAndIdFilter,
                isKnownRegen));
        }

        SortProspects(prospects);
        return new YouthIntakeScanResult(prospects, useDiff, floor, totalEvaluated);
    }

    /// <summary>
    /// Combines <see cref="RegenIntakeDiff.Compare"/> with full <see cref="PlayerRecord"/> scoring so verified or
    /// pending-review newly spawned players from a snapshot diff are ranked consistently.
    /// </summary>
    public static YouthIntakeScanResult ScanFromDiff(
        IEnumerable<PlayerRecord> players,
        RegenSnapshot? baseline,
        RegenSnapshot current,
        RegenIntakeOptions? options = null,
        RegenIntakeEvent? intakeEvent = null,
        DateOnly? gameDate = null,
        int maxAge = 17,
        int minPotentialAbility = 0,
        TacticalStyle style = TacticalStyle.Balanced,
        int? regenIdFloorOverride = null)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(current);
        if (maxAge < 0)
            throw new ArgumentOutOfRangeException(nameof(maxAge), maxAge, "Maximum age cannot be negative");
        if (minPotentialAbility is < 0 or > 200)
            throw new ArgumentOutOfRangeException(nameof(minPotentialAbility), minPotentialAbility, "Minimum PA must be 0-200");

        var diff = RegenIntakeDiff.Compare(baseline, current, options ?? new RegenIntakeOptions(), intakeEvent);
        int? floor = regenIdFloorOverride ?? RegenIds.Current;
        if (diff.Verdict != RegenScanVerdict.Classified)
            return new YouthIntakeScanResult([], UsedBaselineDiff: true, floor, TotalEvaluated: 0, DiffResult: diff);

        var newUids = diff.Candidates
            .Where(c => c.Status != RegenStatus.NewToClub)
            .Select(c => c.PersonUid)
            .ToHashSet(StringComparer.Ordinal);

        var prospects = new List<RegenProspect>();
        int evaluated = 0;
        foreach (var player in players)
        {
            evaluated++;
            if (player.Id is not { } id) continue;
            if (!newUids.Contains(id.ToString(CultureInfo.InvariantCulture))) continue;
            int? age = ResolveAge(player, gameDate);
            if (age is > 0 && age > maxAge) continue;
            if (player.PotentialAbility < minPotentialAbility) continue;

            bool isKnownRegen = floor is { } validFloor && validFloor > 0 && id >= validFloor;
            prospects.Add(EvaluateProspect(player, age, style, RegenDiscoverySource.BaselineDiff, isKnownRegen));
        }

        SortProspects(prospects);
        return new YouthIntakeScanResult(prospects, UsedBaselineDiff: true, floor, evaluated, diff);
    }

    /// <summary>
    /// Computes the composite Wonderkid Prospect Score (0-100):
    /// 65% PotentialAbility, 15% BestRoleScore, 8% Professionalism, 7% low InjuryProneness,
    /// 5% Determination, plus small personality bonus/penalty.
    /// </summary>
    public static double ComputeProspectScore(
        int potentialAbility,
        double bestRoleScore,
        PersonalityClassification personality,
        int professionalism,
        int determination,
        int injuryProneness)
    {
        double paNorm = Math.Clamp(potentialAbility / 200.0, 0.0, 1.0) * 100.0;
        double roleNorm = Math.Clamp(bestRoleScore, 0.0, 100.0);
        double profNorm = Math.Clamp((professionalism - 1) / 19.0, 0.0, 1.0) * 100.0;
        double detNorm = Math.Clamp((determination - 1) / 19.0, 0.0, 1.0) * 100.0;
        double injNorm = Math.Clamp((20 - injuryProneness) / 19.0, 0.0, 1.0) * 100.0;

        double score = paNorm * 0.65
            + roleNorm * 0.15
            + profNorm * 0.08
            + detNorm * 0.05
            + injNorm * 0.07;

        if (personality.IsNegative) score -= 3.0;
        else if (ElitePersonalities.Contains(personality.Name)) score += 2.0;

        return Math.Round(Math.Clamp(score, 0.0, 100.0), 1);
    }

    static RegenProspect EvaluateProspect(
        PlayerRecord player,
        int? age,
        TacticalStyle style,
        RegenDiscoverySource source,
        bool isKnownRegen)
    {
        var (bestPos, bestRole, rating) = BestRoleAcrossPositions(player, style);
        var personality = ClassifyAsRegen(player, age);
        int prof = ReadPersonality(player, PersonalityAttribute.Professionalism);
        int det = ReadAttribute(player, PlayerAttribute.Determination);
        int inj = ReadAttribute(player, PlayerAttribute.InjuryProneness);
        double composite = ComputeProspectScore(player.PotentialAbility, rating.Score, personality, prof, det, inj);

        return new RegenProspect(
            Player: player,
            Age: age,
            CurrentAbility: player.CurrentAbility,
            PotentialAbility: player.PotentialAbility,
            BestRole: bestRole,
            BestPosition: bestPos,
            BestRoleScore: Math.Round(rating.Score, 1),
            BestRoleGrade: rating.Grade,
            Personality: personality,
            Professionalism: prof,
            Determination: det,
            InjuryProneness: inj,
            WonderkidProspectScore: composite,
            Source: source,
            IsKnownRegenId: isKnownRegen);
    }

    static (PlayerPosition Position, RoleDefinition Role, ScoutRating Rating) BestRoleAcrossPositions(PlayerRecord player, TacticalStyle style)
    {
        if (player.RawAttributes.Length < AttributeCount)
            return (PlayerPosition.MidfielderCentral, RoleScores.All[0], new ScoutRating(0, "F", 0, 1, [], []));

        var positions = Enum.GetValues<PlayerPosition>();
        if (player.Positions.Length < PositionCount)
        {
            var fallback = TacticalScout.BestRoleFor(player, PlayerPosition.MidfielderCentral, style);
            return (PlayerPosition.MidfielderCentral, fallback.Role, fallback.Rating);
        }

        int maxRating = positions.Max(player.Position);
        int threshold = maxRating >= 15 ? 15 : maxRating;
        var candidates = positions.Where(p => player.Position(p) >= threshold).ToArray();
        if (candidates.Length == 0) candidates = [PlayerPosition.MidfielderCentral];

        PlayerPosition bestPos = candidates[0];
        var best = TacticalScout.BestRoleFor(player, bestPos, style);
        for (int i = 1; i < candidates.Length; i++)
        {
            var pos = candidates[i];
            var candidate = TacticalScout.BestRoleFor(player, pos, style);
            if (candidate.Rating.Score > best.Rating.Score)
            {
                bestPos = pos;
                best = candidate;
            }
        }
        return (bestPos, best.Role, best.Rating);
    }

    static PersonalityClassification ClassifyAsRegen(PlayerRecord player, int? age)
    {
        if (player.Personality.Length < PersonalityCount || player.RawAttributes.Length <= (int)PlayerAttribute.Leadership)
            return PersonalityClassifier.Describe(255);

        return PersonalityClassifier.Classify(
            isRegen: true,
            age: age is >= 0 ? age.Value : 16,
            ambition: player.PersonalityValue(PersonalityAttribute.Ambition),
            loyalty: player.PersonalityValue(PersonalityAttribute.Loyalty),
            pressure: player.PersonalityValue(PersonalityAttribute.Pressure),
            professionalism: player.PersonalityValue(PersonalityAttribute.Professionalism),
            sportsmanship: player.PersonalityValue(PersonalityAttribute.Sportsmanship),
            temperament: player.PersonalityValue(PersonalityAttribute.Temperament),
            determination: player.Attribute(PlayerAttribute.Determination),
            leadership: player.Attribute(PlayerAttribute.Leadership));
    }

    static int ReadAttribute(PlayerRecord player, PlayerAttribute attr) =>
        (int)attr < player.RawAttributes.Length ? player.Attribute(attr) : 10;

    static int ReadPersonality(PlayerRecord player, PersonalityAttribute attr) =>
        (int)attr < player.Personality.Length ? player.PersonalityValue(attr) : 10;

    static int? ResolveAge(PlayerRecord player, DateOnly? gameDate) =>
        gameDate is { } gd ? player.AgeOn(gd) : player.Age;

    static void SortProspects(List<RegenProspect> prospects)
    {
        prospects.Sort(static (a, b) =>
        {
            int score = b.WonderkidProspectScore.CompareTo(a.WonderkidProspectScore);
            if (score != 0) return score;
            int pa = b.PotentialAbility.CompareTo(a.PotentialAbility);
            if (pa != 0) return pa;
            int role = b.BestRoleScore.CompareTo(a.BestRoleScore);
            if (role != 0) return role;
            int prof = b.Professionalism.CompareTo(a.Professionalism);
            if (prof != 0) return prof;
            int inj = a.InjuryProneness.CompareTo(b.InjuryProneness);
            if (inj != 0) return inj;
            return string.Compare(a.Player.DisplayName, b.Player.DisplayName, StringComparison.OrdinalIgnoreCase);
        });
    }

    static DateOnly SafeDate(int year, int month, int day)
    {
        int clampedDay = Math.Min(day, DateTime.DaysInMonth(year, month));
        return new DateOnly(year, month, clampedDay);
    }
}
