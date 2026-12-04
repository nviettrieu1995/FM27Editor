using Fm27Editor.Core.Clubs;

namespace Fm27Editor.Core.Staff;

public enum StaffWorkloadLevel
{
    Light,
    Moderate,
    Overloaded,
}

public enum StaffDepartmentKind
{
    Coaching,
    Recruitment,
    Medical,
    BoardOrOther,
}

public sealed record TrainingCategoryAudit(
    TrainingCategory Category,
    string Label,
    StaffRecord? BestCoach,
    double BestStars,
    StaffRecord? AssignedCoach,
    double AssignedStars,
    int AssignedCoachWorkload,
    bool IsBottleneck);

public sealed record CoachWorkloadAudit(
    StaffRecord Coach,
    IReadOnlyList<TrainingCategory> AssignedCategories,
    StaffWorkloadLevel WorkloadLevel,
    bool IsOverloaded);

public sealed record DepartmentRoleCount(
    short? JobCode,
    StaffDepartmentKind Department,
    int Count);

public sealed record AllowanceSummary(
    bool IsAvailable,
    int CoachesUsed,
    int? ExtraCoachesAllowed,
    int PhysiosUsed,
    int? ExtraPhysiosAllowed,
    int SportsScientistsUsed,
    int? ExtraSportsScientistsAllowed,
    int PerformanceAnalystsUsed,
    int? ExtraPerformanceAnalystsAllowed,
    int ScoutsUsed,
    int? ExtraScoutsAllowed,
    int RecruitmentAnalystsUsed,
    int? ExtraRecruitmentAnalystsAllowed);

public sealed record NationKnowledgeCoverage(
    string Nation,
    int BestKnowledge,
    string? BestStaffName,
    bool IsKeyNation,
    bool IsGap);

public sealed record ScoutingKnowledgeAudit(
    bool IsAvailable,
    IReadOnlyList<NationKnowledgeCoverage> CoveredNations,
    IReadOnlyList<string> KeyNationGaps,
    int StrongNationCount);

public sealed record StaffAuditReport(
    IReadOnlyList<TrainingCategoryAudit> Categories,
    IReadOnlyList<CoachWorkloadAudit> CoachWorkloads,
    IReadOnlyList<CoachWorkloadAudit> OverloadedCoaches,
    IReadOnlyList<TrainingCategoryAudit> BottleneckCategories,
    IReadOnlyList<DepartmentRoleCount> RoleCounts,
    AllowanceSummary Allowances,
    ScoutingKnowledgeAudit Knowledge);

public sealed record StaffReplacementCandidate(
    StaffRecord Staff,
    double Stars,
    int PrimaryScore,
    bool IsFreeAgent,
    DateOnly? ContractExpires,
    bool IsExpiringSoon);

/// <summary>
/// Read-only auditor for a club's backroom staff: evaluates the 11 training star categories, computes a
/// load-balanced optimal coaching assignment, flags overloaded coaches (&gt;= 3 areas) and bottleneck categories
/// (&lt; 3.5 stars), summarizes job-role headcounts vs. optional extra allowances, summarizes scouting nation
/// coverage, and searches loaded staff for unattached or expiring replacements.
/// </summary>
public static class StaffDepartmentAuditor
{
    public const double BottleneckStarThreshold = 3.5;
    public const int OverloadCategoryThreshold = 3;
    public const int KeyNationGapThreshold = 40;
    public const int StrongNationThreshold = 75;

    public static readonly IReadOnlyList<TrainingCategory> AllCategories = Enum.GetValues<TrainingCategory>();

    public static readonly IReadOnlyList<string> DefaultKeyNations =
    [
        "England",
        "Spain",
        "Germany",
        "Italy",
        "France",
        "Portugal",
        "Netherlands",
        "Brazil",
        "Argentina",
        "Belgium",
        "Croatia",
        "Colombia",
    ];

    public static bool IsCoachingJob(short? jobCode) => jobCode is
        2 or 3 or 16 or 17 or 20 or 21 or 22 or 26 or 27 or 34 or 35 or 52 or 64 or 144;

    public static StaffDepartmentKind DepartmentOfJob(short? jobCode) => jobCode switch
    {
        2 or 3 or 16 or 17 or 20 or 21 or 22 or 26 or 27 or 34 or 35 or 52 or 60 or 61 or 62 or 64 or 144 => StaffDepartmentKind.Coaching,
        10 or 14 or 44 or 45 or 58 or 86 or 88 or 89 => StaffDepartmentKind.Recruitment,
        12 or 38 or 40 or 46 or 48 or 50 => StaffDepartmentKind.Medical,
        _ => StaffDepartmentKind.BoardOrOther,
    };

    public static StaffAuditReport Audit(
        IReadOnlyList<StaffRecord> clubStaff,
        StaffAllowanceSnapshot? allowances = null,
        IReadOnlyDictionary<ulong, IReadOnlyList<StaffKnowledgeRow>>? knowledgeByStaff = null,
        IReadOnlyList<string>? keyNations = null)
    {
        ArgumentNullException.ThrowIfNull(clubStaff);

        var uniqueStaff = DeduplicateStaff(clubStaff);
        var coaches = uniqueStaff.Where(s => IsCoachingJob(s.JobCode)).ToList();

        var bestPerCategory = new Dictionary<TrainingCategory, (StaffRecord? Coach, double Stars)>(AllCategories.Count);
        foreach (var category in AllCategories)
        {
            if (coaches.Count == 0)
            {
                bestPerCategory[category] = (null, 0.0);
                continue;
            }
            var best = coaches
                .OrderByDescending(c => TrainingRatings.Stars(c, category))
                .ThenByDescending(c => TrainingRatings.Score(category, c.Attribute))
                .ThenByDescending(c => c.CurrentAbility)
                .ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
                .First();
            bestPerCategory[category] = (best, TrainingRatings.Stars(best, category));
        }

        var assignedCoachByCategory = AssignOptimalCoaches(coaches);
        var categoriesByCoach = new Dictionary<StaffRecord, List<TrainingCategory>>(StaffReferenceComparer.Instance);
        foreach (var coach in coaches)
            categoriesByCoach[coach] = [];

        foreach (var category in AllCategories)
        {
            if (assignedCoachByCategory.TryGetValue(category, out var assigned) && assigned is not null)
                categoriesByCoach[assigned].Add(category);
        }

        var categoryAudits = new List<TrainingCategoryAudit>(AllCategories.Count);
        foreach (var category in AllCategories)
        {
            var (bestCoach, bestStars) = bestPerCategory[category];
            assignedCoachByCategory.TryGetValue(category, out var assignedCoach);
            double assignedStars = assignedCoach is not null ? TrainingRatings.Stars(assignedCoach, category) : 0.0;
            int workload = assignedCoach is not null ? categoriesByCoach[assignedCoach].Count : 0;
            bool isBottleneck = assignedStars < BottleneckStarThreshold;
            categoryAudits.Add(new TrainingCategoryAudit(
                category,
                TrainingRatings.Label(category),
                bestCoach,
                bestStars,
                assignedCoach,
                assignedStars,
                workload,
                isBottleneck));
        }

        var coachWorkloads = coaches
            .Select(c =>
            {
                var list = categoriesByCoach[c];
                var level = list.Count >= OverloadCategoryThreshold
                    ? StaffWorkloadLevel.Overloaded
                    : list.Count == 2
                        ? StaffWorkloadLevel.Moderate
                        : StaffWorkloadLevel.Light;
                return new CoachWorkloadAudit(c, list, level, list.Count >= OverloadCategoryThreshold);
            })
            .OrderByDescending(w => w.AssignedCategories.Count)
            .ThenByDescending(w => w.Coach.CurrentAbility)
            .ThenBy(w => w.Coach.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var overloadedCoaches = coachWorkloads.Where(w => w.IsOverloaded).ToList();
        var bottlenecks = categoryAudits.Where(c => c.IsBottleneck).ToList();
        var roleCounts = SummarizeRoles(uniqueStaff);
        var allowanceSummary = SummarizeAllowances(uniqueStaff, allowances);
        var knowledgeAudit = SummarizeKnowledge(uniqueStaff, knowledgeByStaff, keyNations ?? DefaultKeyNations);

        return new StaffAuditReport(
            categoryAudits,
            coachWorkloads,
            overloadedCoaches,
            bottlenecks,
            roleCounts,
            allowanceSummary,
            knowledgeAudit);
    }

    public static IReadOnlyList<StaffReplacementCandidate> FindReplacements(
        IEnumerable<StaffRecord> allStaff,
        TrainingCategory category,
        ulong excludeClubAddress = 0,
        DateOnly? today = null,
        Func<StaffRecord, DateOnly?>? contractExpiryLookup = null,
        int expiringWithinDays = 180,
        int maxResults = 25)
    {
        ArgumentNullException.ThrowIfNull(allStaff);
        if (maxResults <= 0) return [];

        var candidates = new List<StaffReplacementCandidate>();
        foreach (var staff in DeduplicateStaff(allStaff))
        {
            if (excludeClubAddress != 0 && staff.Club?.Address == excludeClubAddress) continue;
            if (staff.Kind.Manager) continue;
            if (!IsCoachCandidate(staff, category)) continue;

            if (!TryGetMarketEligibility(staff, today, contractExpiryLookup, expiringWithinDays,
                out bool isFreeAgent, out var expires, out bool isExpiringSoon))
                continue;

            double stars = TrainingRatings.Stars(staff, category);
            int score = TrainingRatings.Score(category, staff.Attribute);
            if (stars <= 0) continue;

            candidates.Add(new StaffReplacementCandidate(staff, stars, score, isFreeAgent, expires, isExpiringSoon));
        }

        return candidates
            .OrderByDescending(c => c.Stars)
            .ThenByDescending(c => c.PrimaryScore)
            .ThenByDescending(c => c.IsFreeAgent)
            .ThenByDescending(c => c.Staff.CurrentAbility)
            .ThenBy(c => c.Staff.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .ToList();
    }

    public static IReadOnlyList<StaffReplacementCandidate> FindScoutReplacements(
        IEnumerable<StaffRecord> allStaff,
        ulong excludeClubAddress = 0,
        DateOnly? today = null,
        Func<StaffRecord, DateOnly?>? contractExpiryLookup = null,
        int expiringWithinDays = 180,
        int maxResults = 25)
    {
        ArgumentNullException.ThrowIfNull(allStaff);
        if (maxResults <= 0) return [];

        var candidates = new List<StaffReplacementCandidate>();
        foreach (var staff in DeduplicateStaff(allStaff))
        {
            if (excludeClubAddress != 0 && staff.Club?.Address == excludeClubAddress) continue;
            if (staff.Kind.Manager) continue;
            if (!IsScoutCandidate(staff)) continue;

            if (!TryGetMarketEligibility(staff, today, contractExpiryLookup, expiringWithinDays,
                out bool isFreeAgent, out var expires, out bool isExpiringSoon))
                continue;

            int jpa = staff.Attribute(StaffAttribute.JudgingPlayerAbility);
            int jpp = staff.Attribute(StaffAttribute.JudgingPlayerPotential);
            int score = jpa + jpp;
            double stars = Math.Round(score / 40.0 * 5.0 * 2.0, MidpointRounding.AwayFromZero) * 0.5;
            candidates.Add(new StaffReplacementCandidate(staff, stars, score, isFreeAgent, expires, isExpiringSoon));
        }

        return candidates
            .OrderByDescending(c => c.PrimaryScore)
            .ThenByDescending(c => c.Staff.Attribute(StaffAttribute.JudgingPlayerData))
            .ThenByDescending(c => c.IsFreeAgent)
            .ThenByDescending(c => c.Staff.CurrentAbility)
            .ThenBy(c => c.Staff.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .ToList();
    }

    public static IReadOnlyList<StaffReplacementCandidate> FindPhysioReplacements(
        IEnumerable<StaffRecord> allStaff,
        ulong excludeClubAddress = 0,
        DateOnly? today = null,
        Func<StaffRecord, DateOnly?>? contractExpiryLookup = null,
        int expiringWithinDays = 180,
        int maxResults = 25)
    {
        ArgumentNullException.ThrowIfNull(allStaff);
        if (maxResults <= 0) return [];

        var candidates = new List<StaffReplacementCandidate>();
        foreach (var staff in DeduplicateStaff(allStaff))
        {
            if (excludeClubAddress != 0 && staff.Club?.Address == excludeClubAddress) continue;
            if (staff.Kind.Manager) continue;
            if (!IsPhysioCandidate(staff)) continue;

            if (!TryGetMarketEligibility(staff, today, contractExpiryLookup, expiringWithinDays,
                out bool isFreeAgent, out var expires, out bool isExpiringSoon))
                continue;

            int physio = staff.Attribute(StaffAttribute.Physiotherapy);
            int science = staff.Attribute(StaffAttribute.SportsScience);
            int det = staff.Attribute(StaffAttribute.Determination);
            int score = physio * 3 + science + det;
            double stars = Math.Round(physio / 20.0 * 5.0 * 2.0, MidpointRounding.AwayFromZero) * 0.5;
            candidates.Add(new StaffReplacementCandidate(staff, stars, score, isFreeAgent, expires, isExpiringSoon));
        }

        return candidates
            .OrderByDescending(c => c.Staff.Attribute(StaffAttribute.Physiotherapy))
            .ThenByDescending(c => c.PrimaryScore)
            .ThenByDescending(c => c.IsFreeAgent)
            .ThenByDescending(c => c.Staff.CurrentAbility)
            .ThenBy(c => c.Staff.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .ToList();
    }

    static bool IsCoachCandidate(StaffRecord staff, TrainingCategory category)
    {
        if (staff.JobCode is { } job)
            return IsCoachingJob(job);
        if (staff.Club is not null)
            return false;
        if (staff.Roles is { } roles)
        {
            return roles[(int)StaffRole.Coach] >= 10
                || roles[(int)StaffRole.AssistantManager] >= 10
                || roles[(int)StaffRole.GoalkeepingCoach] >= 10
                || roles[(int)StaffRole.FitnessCoach] >= 10
                || roles[(int)StaffRole.SetPieceCoach] >= 10
                || roles[(int)StaffRole.HeadOfYouthDevelopment] >= 10
                || roles[(int)StaffRole.Manager] >= 10;
        }
        return TrainingRatings.Weights(category).All(w => staff.Attribute(w.Attribute) >= 10);
    }

    static bool IsScoutCandidate(StaffRecord staff)
    {
        if (staff.JobCode is { } job)
            return job is 14 or 44 or 45 or 10 or 58 or 88 or 89;
        if (staff.Club is not null)
            return false;
        if (staff.Roles is { } roles)
            return roles[(int)StaffRole.Scout] >= 10 || roles[(int)StaffRole.DirectorOfFootball] >= 10;
        return staff.Attribute(StaffAttribute.JudgingPlayerAbility) >= 10
            || staff.Attribute(StaffAttribute.JudgingPlayerPotential) >= 10;
    }

    static bool IsPhysioCandidate(StaffRecord staff)
    {
        if (staff.JobCode is { } job)
            return job is 12 or 38 or 46 or 50 or 40 or 48;
        if (staff.Club is not null)
            return false;
        if (staff.Roles is { } roles)
            return roles[(int)StaffRole.Physio] >= 10 || roles[(int)StaffRole.SportsScientist] >= 10;
        return staff.Attribute(StaffAttribute.Physiotherapy) >= 10;
    }

    static bool TryGetMarketEligibility(
        StaffRecord staff,
        DateOnly? today,
        Func<StaffRecord, DateOnly?>? contractExpiryLookup,
        int expiringWithinDays,
        out bool isFreeAgent,
        out DateOnly? expires,
        out bool isExpiringSoon)
    {
        isFreeAgent = staff.Club is null;
        expires = null;
        isExpiringSoon = false;
        if (isFreeAgent) return true;
        if (contractExpiryLookup is null || today is not { } currentDay) return false;

        expires = contractExpiryLookup(staff);
        if (expires is not { } exp) return false;

        isExpiringSoon = exp <= currentDay.AddDays(expiringWithinDays);
        return isExpiringSoon;
    }

    static Dictionary<TrainingCategory, StaffRecord?> AssignOptimalCoaches(IReadOnlyList<StaffRecord> coaches)
    {
        var result = new Dictionary<TrainingCategory, StaffRecord?>(AllCategories.Count);
        if (coaches.Count == 0)
        {
            foreach (var category in AllCategories) result[category] = null;
            return result;
        }

        var load = new Dictionary<StaffRecord, int>(StaffReferenceComparer.Instance);
        foreach (var coach in coaches) load[coach] = 0;

        var remaining = new HashSet<TrainingCategory>(AllCategories);
        while (remaining.Count > 0)
        {
            TrainingCategory? chosenCategory = null;
            StaffRecord? chosenCoach = null;
            double bestPriority = double.NegativeInfinity;

            foreach (var category in remaining)
            {
                var ranked = coaches
                    .Select(c => (Coach: c, Utility: AssignmentUtility(c, category, load[c]), Stars: TrainingRatings.Stars(c, category)))
                    .OrderByDescending(x => x.Utility)
                    .ThenByDescending(x => x.Coach.CurrentAbility)
                    .ToList();

                double regret = ranked.Count > 1 ? ranked[0].Utility - ranked[1].Utility : ranked[0].Utility;
                double priority = regret * 100.0 + ranked[0].Stars;
                if (chosenCategory is null || priority > bestPriority)
                {
                    bestPriority = priority;
                    chosenCategory = category;
                    chosenCoach = ranked[0].Coach;
                }
            }

            result[chosenCategory!.Value] = chosenCoach;
            load[chosenCoach!] = load[chosenCoach!] + 1;
            remaining.Remove(chosenCategory.Value);
        }

        return result;

        static double AssignmentUtility(StaffRecord coach, TrainingCategory category, int currentLoad)
        {
            double stars = TrainingRatings.Stars(coach, category);
            int score = TrainingRatings.Score(category, coach.Attribute);
            double loadPenalty = currentLoad switch
            {
                0 => 0.0,
                1 => 1.25,
                _ => 1.25 + 1.5 * (currentLoad - 1),
            };
            double bottleneckBonus = stars >= BottleneckStarThreshold ? 0.5 : 0.0;
            return stars + bottleneckBonus - loadPenalty + score * 0.0001;
        }
    }

    static IReadOnlyList<DepartmentRoleCount> SummarizeRoles(IReadOnlyList<StaffRecord> staff) =>
        staff.GroupBy(s => s.JobCode)
            .Select(g => new DepartmentRoleCount(g.Key, DepartmentOfJob(g.Key), g.Count()))
            .OrderBy(r => r.Department)
            .ThenByDescending(r => r.Count)
            .ThenBy(r => r.JobCode ?? short.MaxValue)
            .ToList();

    static AllowanceSummary SummarizeAllowances(IReadOnlyList<StaffRecord> staff, StaffAllowanceSnapshot? allowances)
    {
        int coachesUsed = staff.Count(s => s.JobCode is 2 or 3 or 22 or 26 or 27 or 34 or 35 or 64);
        int physiosUsed = staff.Count(s => s.JobCode is 12 or 38 or 46 or 50);
        int scientistsUsed = staff.Count(s => s.JobCode is 40 or 48);
        int perfAnalystsUsed = staff.Count(s => s.JobCode is 60 or 61 or 62);
        int scoutsUsed = staff.Count(s => s.JobCode is 14 or 44 or 45);
        int recAnalystsUsed = staff.Count(s => s.JobCode == 58);

        if (allowances is null)
        {
            return new AllowanceSummary(
                IsAvailable: false,
                coachesUsed, null,
                physiosUsed, null,
                scientistsUsed, null,
                perfAnalystsUsed, null,
                scoutsUsed, null,
                recAnalystsUsed, null);
        }

        return new AllowanceSummary(
            IsAvailable: true,
            coachesUsed,
            allowances[StaffAllowanceField.CoachesFirstTeam] + allowances[StaffAllowanceField.CoachesU21] + allowances[StaffAllowanceField.CoachesU18],
            physiosUsed,
            allowances[StaffAllowanceField.PhysiosFirstTeam] + allowances[StaffAllowanceField.PhysiosU21] + allowances[StaffAllowanceField.PhysiosU18],
            scientistsUsed,
            allowances[StaffAllowanceField.SportsScientistsFirstTeam] + allowances[StaffAllowanceField.SportsScientistsU21] + allowances[StaffAllowanceField.SportsScientistsU18],
            perfAnalystsUsed,
            allowances[StaffAllowanceField.PerformanceAnalystsFirstTeam] + allowances[StaffAllowanceField.PerformanceAnalystsU21] + allowances[StaffAllowanceField.PerformanceAnalystsU18],
            scoutsUsed,
            allowances[StaffAllowanceField.Scouts],
            recAnalystsUsed,
            allowances[StaffAllowanceField.RecruitmentAnalysts]);
    }

    static ScoutingKnowledgeAudit SummarizeKnowledge(
        IReadOnlyList<StaffRecord> staff,
        IReadOnlyDictionary<ulong, IReadOnlyList<StaffKnowledgeRow>>? knowledgeByStaff,
        IReadOnlyList<string> keyNations)
    {
        if (knowledgeByStaff is null)
            return new ScoutingKnowledgeAudit(false, [], [], 0);

        var keySet = new HashSet<string>(keyNations, StringComparer.OrdinalIgnoreCase);
        var bestByNation = new Dictionary<string, (int Value, string StaffName)>(StringComparer.OrdinalIgnoreCase);

        foreach (var member in staff)
        {
            if (!knowledgeByStaff.TryGetValue(member.Address, out var rows)) continue;
            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.Nation)) continue;
                if (!bestByNation.TryGetValue(row.Nation, out var current) || row.Value > current.Value)
                    bestByNation[row.Nation] = (row.Value, member.DisplayName);
            }
        }

        var coverage = new List<NationKnowledgeCoverage>();
        foreach (var (nation, info) in bestByNation)
        {
            bool isKey = keySet.Contains(nation);
            bool isGap = isKey && info.Value < KeyNationGapThreshold;
            coverage.Add(new NationKnowledgeCoverage(nation, info.Value, info.StaffName, isKey, isGap));
        }

        var gaps = new List<string>();
        foreach (var keyNation in keyNations)
        {
            if (!bestByNation.TryGetValue(keyNation, out var info))
            {
                gaps.Add(keyNation);
                coverage.Add(new NationKnowledgeCoverage(keyNation, 0, null, IsKeyNation: true, IsGap: true));
            }
            else if (info.Value < KeyNationGapThreshold)
            {
                gaps.Add(keyNation);
            }
        }

        var orderedCoverage = coverage
            .OrderByDescending(c => c.BestKnowledge)
            .ThenByDescending(c => c.IsKeyNation)
            .ThenBy(c => c.Nation, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int strongCount = orderedCoverage.Count(c => c.BestKnowledge >= StrongNationThreshold);
        return new ScoutingKnowledgeAudit(true, orderedCoverage, gaps, strongCount);
    }

    static List<StaffRecord> DeduplicateStaff(IEnumerable<StaffRecord> staff)
    {
        var seenIds = new HashSet<int>();
        var seenRefs = new HashSet<StaffRecord>(StaffReferenceComparer.Instance);
        var result = new List<StaffRecord>();
        foreach (var member in staff)
        {
            if (!seenRefs.Add(member)) continue;
            if (member.Id > 0 && !seenIds.Add(member.Id)) continue;
            result.Add(member);
        }
        return result;
    }

    sealed class StaffReferenceComparer : IEqualityComparer<StaffRecord>
    {
        public static readonly StaffReferenceComparer Instance = new();
        public bool Equals(StaffRecord? x, StaffRecord? y) => ReferenceEquals(x, y);
        public int GetHashCode(StaffRecord obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
