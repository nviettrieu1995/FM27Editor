using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Clubs;

public enum MedicalRiskTier
{
    Low,
    Moderate,
    High,
    Critical,
}

public enum PlayerAvailabilityState
{
    Available,
    HighFatigueRisk,
    Injured,
    Suspended,
    InjuredAndSuspended,
}

/// <summary>Raw medical and readiness inputs for one player.</summary>
public sealed record PlayerMedicalInput(
    PlayerRecord Player,
    long? Condition = null,
    long? MatchSharpness = null,
    long? Jadedness = null,
    long? Morale = null,
    IReadOnlyList<PlayerInjury>? Injuries = null,
    IReadOnlyList<PlayerBan>? Bans = null);

public sealed record InjuryTimelineEntry(
    PlayerInjury Injury,
    string Name,
    DateOnly? StartDate,
    DateOnly? MinReturnDate,
    DateOnly? EstimatedReturnDate,
    int TotalDays,
    int? DaysRemaining);

public sealed record BanTimelineEntry(
    PlayerBan Ban,
    bool IsMatchBan,
    int? MatchesRemaining,
    DateOnly? BanEndDate,
    int? DaysRemaining);

public sealed record ReserveCoverOption(
    PlayerRecord Player,
    PlayerPosition CoveredPosition,
    RoleDefinition BestRole,
    double RoleFitScore,
    double RawRoleScore,
    int PositionFamiliarity,
    double? ConditionPct,
    double? SharpnessPct,
    double ReadinessScore,
    double CoverScore,
    MedicalRiskTier RiskTier,
    IReadOnlyList<string> CoveringForNames);

public sealed record PlayerMedicalSummary(
    PlayerRecord Player,
    PlayerPosition PrimaryPosition,
    double? ConditionPct,
    double? SharpnessPct,
    long? RawCondition,
    long? RawSharpness,
    long? Jadedness,
    int? Morale,
    int InjuryProneness,
    int NaturalFitness,
    double FatigueRiskScore,
    MedicalRiskTier RiskTier,
    bool IsInjured,
    bool IsBanned,
    PlayerAvailabilityState Availability,
    IReadOnlyList<InjuryTimelineEntry> Injuries,
    IReadOnlyList<BanTimelineEntry> Bans,
    DateOnly? ExpectedReturnDate,
    int? DaysUntilReturn,
    int? BanMatchesRemaining,
    IReadOnlyList<ReserveCoverOption> SuggestedCover);

public sealed record ClubMedicalReport(
    DateOnly? GameDate,
    TacticalStyle Style,
    int FirstTeamCount,
    int AvailableCount,
    int InjuredCount,
    int SuspendedCount,
    int HighRiskCount,
    double? AverageConditionPct,
    double? AverageSharpnessPct,
    IReadOnlyList<PlayerMedicalSummary> FirstTeam,
    IReadOnlyList<PlayerMedicalSummary> UnavailabilityTimeline,
    IReadOnlyList<ReserveCoverOption> ReserveCoverPool);

/// <summary>
/// Pure Core analyzer for club medical and match readiness: converts 0–10000 scalars to percentages,
/// evaluates fatigue/injury risk from Jadedness + InjuryProneness + low NaturalFitness, computes injury
/// return dates and ban matches remaining, and ranks ready-to-play U21/reserve cover via TacticalScout.
/// </summary>
public static class ClubMedicalAnalyzer
{
    public const int MinimumCoverFamiliarity = 12;

    public static double? ToPercent(long? rawScalar) =>
        rawScalar is { } v and >= 0 ? Math.Clamp(v / 100.0, 0.0, 100.0) : null;

    public static ClubMedicalReport Analyze(
        IReadOnlyList<PlayerRecord> firstTeam,
        IReadOnlyList<PlayerRecord>? reservePool,
        IReadOnlyDictionary<ulong, IReadOnlyDictionary<PlayerField, long>>? fieldsByPlayer,
        IReadOnlyDictionary<ulong, IReadOnlyList<PlayerInjury>>? injuriesByPlayer,
        IReadOnlyDictionary<ulong, IReadOnlyList<PlayerBan>>? bansByPlayer,
        DateOnly? gameDate = null,
        TacticalStyle style = TacticalStyle.Balanced)
    {
        ArgumentNullException.ThrowIfNull(firstTeam);

        static PlayerMedicalInput BuildInput(
            PlayerRecord p,
            IReadOnlyDictionary<ulong, IReadOnlyDictionary<PlayerField, long>>? fMap,
            IReadOnlyDictionary<ulong, IReadOnlyList<PlayerInjury>>? iMap,
            IReadOnlyDictionary<ulong, IReadOnlyList<PlayerBan>>? bMap)
        {
            IReadOnlyDictionary<PlayerField, long>? fields = null;
            fMap?.TryGetValue(p.Address, out fields);
            IReadOnlyList<PlayerInjury>? inj = null;
            iMap?.TryGetValue(p.Address, out inj);
            IReadOnlyList<PlayerBan>? bans = null;
            bMap?.TryGetValue(p.Address, out bans);

            long? ReadField(PlayerField f) => fields is not null && fields.TryGetValue(f, out long val) ? val : null;
            return new PlayerMedicalInput(
                p,
                ReadField(PlayerField.Condition),
                ReadField(PlayerField.MatchSharpness),
                ReadField(PlayerField.Jadedness),
                ReadField(PlayerField.Morale),
                inj,
                bans);
        }

        var ftInputs = firstTeam.Select(p => BuildInput(p, fieldsByPlayer, injuriesByPlayer, bansByPlayer)).ToArray();
        var resInputs = reservePool?.Select(p => BuildInput(p, fieldsByPlayer, injuriesByPlayer, bansByPlayer)).ToArray();
        return Analyze(ftInputs, resInputs, gameDate, style);
    }

    public static ClubMedicalReport Analyze(
        IReadOnlyList<PlayerMedicalInput> firstTeam,
        IReadOnlyList<PlayerMedicalInput>? reservePool = null,
        DateOnly? gameDate = null,
        TacticalStyle style = TacticalStyle.Balanced)
    {
        ArgumentNullException.ThrowIfNull(firstTeam);

        DateOnly? effectiveDate = gameDate
            ?? firstTeam.Select(x => x.Player.GameDate).FirstOrDefault(d => d.HasValue)
            ?? reservePool?.Select(x => x.Player.GameDate).FirstOrDefault(d => d.HasValue);

        var firstTeamAddresses = firstTeam.Select(x => x.Player.Address).ToHashSet();
        var readyReserves = (reservePool ?? [])
            .Where(r => !firstTeamAddresses.Contains(r.Player.Address))
            .Where(r => (r.Injuries is null || r.Injuries.Count == 0) && (r.Bans is null || r.Bans.Count == 0))
            .Where(r => ToPercent(r.Condition) is not < 50.0)
            .ToArray();

        var firstTeamSummaries = new List<PlayerMedicalSummary>(firstTeam.Count);
        foreach (var item in firstTeam)
        {
            var summary = EvaluatePlayer(item, effectiveDate, readyReserves, style);
            firstTeamSummaries.Add(summary);
        }

        var unavailable = firstTeamSummaries
            .Where(s => s.IsInjured || s.IsBanned)
            .OrderBy(s => s.DaysUntilReturn ?? int.MaxValue)
            .ThenBy(s => s.BanMatchesRemaining ?? int.MaxValue)
            .ThenByDescending(s => s.Player.CurrentAbility)
            .ToArray();

        var needCoverByPosition = firstTeamSummaries
            .Where(s => s.IsInjured || s.IsBanned || s.RiskTier >= MedicalRiskTier.High)
            .GroupBy(s => s.PrimaryPosition)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Player.DisplayName).ToArray());

        var reserveCoverPool = readyReserves
            .Select(r =>
            {
                var pos = PrimaryPosition(r.Player);
                var (riskScore, tier) = ComputeFatigueRisk(r.Player, r.Jadedness, ToPercent(r.Condition));
                _ = riskScore;
                double? condPct = ToPercent(r.Condition);
                double? sharpPct = ToPercent(r.MatchSharpness);
                double readiness = ComputeReadiness(condPct, sharpPct);
                var (bestRole, rating) = TacticalScout.BestRoleFor(r.Player, pos, style);
                double coverScore = 0.65 * rating.Score + 0.35 * readiness;
                string[] coveringFor = needCoverByPosition.TryGetValue(pos, out var names) ? names : [];

                return new ReserveCoverOption(
                    Player: r.Player,
                    CoveredPosition: pos,
                    BestRole: bestRole,
                    RoleFitScore: rating.Score,
                    RawRoleScore: rating.RoleScore,
                    PositionFamiliarity: rating.Familiarity,
                    ConditionPct: condPct,
                    SharpnessPct: sharpPct,
                    ReadinessScore: readiness,
                    CoverScore: coverScore,
                    RiskTier: tier,
                    CoveringForNames: coveringFor);
            })
            .OrderByDescending(c => c.CoveringForNames.Count > 0 ? 1 : 0)
            .ThenByDescending(c => c.CoverScore)
            .ThenByDescending(c => c.Player.CurrentAbility)
            .ToArray();

        var condValues = firstTeamSummaries.Where(s => s.ConditionPct.HasValue).Select(s => s.ConditionPct!.Value).ToArray();
        var sharpValues = firstTeamSummaries.Where(s => s.SharpnessPct.HasValue).Select(s => s.SharpnessPct!.Value).ToArray();

        return new ClubMedicalReport(
            GameDate: effectiveDate,
            Style: style,
            FirstTeamCount: firstTeamSummaries.Count,
            AvailableCount: firstTeamSummaries.Count(s => !s.IsInjured && !s.IsBanned),
            InjuredCount: firstTeamSummaries.Count(s => s.IsInjured),
            SuspendedCount: firstTeamSummaries.Count(s => s.IsBanned),
            HighRiskCount: firstTeamSummaries.Count(s => s.RiskTier >= MedicalRiskTier.High),
            AverageConditionPct: condValues.Length > 0 ? condValues.Average() : null,
            AverageSharpnessPct: sharpValues.Length > 0 ? sharpValues.Average() : null,
            FirstTeam: firstTeamSummaries,
            UnavailabilityTimeline: unavailable,
            ReserveCoverPool: reserveCoverPool);
    }

    static PlayerMedicalSummary EvaluatePlayer(
        PlayerMedicalInput input,
        DateOnly? gameDate,
        IReadOnlyList<PlayerMedicalInput> readyReserves,
        TacticalStyle style)
    {
        var p = input.Player;
        var primaryPos = PrimaryPosition(p);
        double? condPct = ToPercent(input.Condition);
        double? sharpPct = ToPercent(input.MatchSharpness);
        int? morale = input.Morale is >= 0 ? (int)input.Morale.Value : null;
        int injProneness = p.Attribute(PlayerAttribute.InjuryProneness);
        int natFitness = p.Attribute(PlayerAttribute.NaturalFitness);
        var (riskScore, riskTier) = ComputeFatigueRisk(p, input.Jadedness, condPct);

        var injuries = (input.Injuries ?? []).Select(inj =>
        {
            DateOnly? start = IsValidMedicalDate(inj.Start) ? inj.Start : null;
            int minDays = Math.Max(0, inj.MinimumDays);
            int extraDays = Math.Max(0, inj.ExtraDays);
            long totalDaysLong = (long)minDays + extraDays;
            int totalDays = (int)Math.Min(int.MaxValue, totalDaysLong);
            DateOnly? minRet = SafeAddDays(start, minDays);
            DateOnly? estRet = SafeAddDays(start, totalDaysLong);
            int? rem = estRet is { } ret && gameDate is { } now ? Math.Max(0, ret.DayNumber - now.DayNumber) : null;
            string name = !string.IsNullOrWhiteSpace(inj.Name)
                ? char.ToUpperInvariant(inj.Name[0]) + inj.Name[1..]
                : "Injury";
            return new InjuryTimelineEntry(inj, name, start, minRet, estRet, totalDays, rem);
        }).ToArray();

        var bans = (input.Bans ?? []).Select(ban =>
        {
            DateOnly? start = IsValidMedicalDate(ban.Start) ? ban.Start : null;
            bool isMatch = ban.Matches > 0 && ban.Days < 0;
            int? matchesRem = isMatch ? Math.Max(0, ban.Matches - Math.Max(0, (int)ban.MatchesFulfilled)) : null;
            DateOnly? endDate = ban.Days > 0 ? SafeAddDays(start, ban.Days) : null;
            int? daysRem = endDate is { } end && gameDate is { } now ? Math.Max(0, end.DayNumber - now.DayNumber) : null;
            return new BanTimelineEntry(ban, isMatch, matchesRem, endDate, daysRem);
        }).ToArray();

        bool isInjured = injuries.Length > 0;
        bool isBanned = bans.Length > 0;

        var availability = (isInjured, isBanned, riskTier >= MedicalRiskTier.High) switch
        {
            (true, true, _) => PlayerAvailabilityState.InjuredAndSuspended,
            (true, false, _) => PlayerAvailabilityState.Injured,
            (false, true, _) => PlayerAvailabilityState.Suspended,
            (false, false, true) => PlayerAvailabilityState.HighFatigueRisk,
            _ => PlayerAvailabilityState.Available,
        };

        var returnDates = injuries.Where(i => i.EstimatedReturnDate.HasValue).Select(i => i.EstimatedReturnDate!.Value)
            .Concat(bans.Where(b => b.BanEndDate.HasValue).Select(b => b.BanEndDate!.Value))
            .ToArray();
        DateOnly? expectedReturn = returnDates.Length > 0 ? returnDates.Max() : null;
        int? daysUntilReturn = expectedReturn is { } retDate && gameDate is { } today
            ? Math.Max(0, retDate.DayNumber - today.DayNumber)
            : null;
        int? banMatchesRemaining = bans.Any(b => b.MatchesRemaining.HasValue)
            ? bans.Where(b => b.MatchesRemaining.HasValue).Max(b => b.MatchesRemaining!.Value)
            : null;

        IReadOnlyList<ReserveCoverOption> cover = [];
        if ((isInjured || isBanned || riskTier >= MedicalRiskTier.High) && readyReserves.Count > 0)
        {
            cover = FindCoverForPosition(primaryPos, p.DisplayName, readyReserves, style, take: 3);
        }

        return new PlayerMedicalSummary(
            Player: p,
            PrimaryPosition: primaryPos,
            ConditionPct: condPct,
            SharpnessPct: sharpPct,
            RawCondition: input.Condition,
            RawSharpness: input.MatchSharpness,
            Jadedness: input.Jadedness,
            Morale: morale,
            InjuryProneness: injProneness,
            NaturalFitness: natFitness,
            FatigueRiskScore: riskScore,
            RiskTier: riskTier,
            IsInjured: isInjured,
            IsBanned: isBanned,
            Availability: availability,
            Injuries: injuries,
            Bans: bans,
            ExpectedReturnDate: expectedReturn,
            DaysUntilReturn: daysUntilReturn,
            BanMatchesRemaining: banMatchesRemaining,
            SuggestedCover: cover);
    }

    public static IReadOnlyList<ReserveCoverOption> FindCoverForPosition(
        PlayerPosition targetPosition,
        string? playerName,
        IReadOnlyList<PlayerMedicalInput> readyReserves,
        TacticalStyle style,
        int take = 3)
    {
        var candidates = new List<ReserveCoverOption>();
        foreach (var r in readyReserves)
        {
            int familiarity = r.Player.Position(targetPosition);
            if (familiarity < MinimumCoverFamiliarity) continue;
            var (role, rating) = TacticalScout.BestRoleFor(r.Player, targetPosition, style);
            double? condPct = ToPercent(r.Condition);
            double? sharpPct = ToPercent(r.MatchSharpness);
            double readiness = ComputeReadiness(condPct, sharpPct);
            double coverScore = 0.65 * rating.Score + 0.35 * readiness;
            var (_, riskTier) = ComputeFatigueRisk(r.Player, r.Jadedness, condPct);

            candidates.Add(new ReserveCoverOption(
                Player: r.Player,
                CoveredPosition: targetPosition,
                BestRole: role,
                RoleFitScore: rating.Score,
                RawRoleScore: rating.RoleScore,
                PositionFamiliarity: familiarity,
                ConditionPct: condPct,
                SharpnessPct: sharpPct,
                ReadinessScore: readiness,
                CoverScore: coverScore,
                RiskTier: riskTier,
                CoveringForNames: string.IsNullOrEmpty(playerName) ? [] : [playerName]));
        }

        return candidates
            .OrderByDescending(c => c.CoverScore)
            .ThenByDescending(c => c.PositionFamiliarity)
            .ThenByDescending(c => c.Player.CurrentAbility)
            .Take(take)
            .ToArray();
    }

    public static (double Score, MedicalRiskTier Tier) ComputeFatigueRisk(
        PlayerRecord player,
        long? jadedness,
        double? conditionPct)
    {
        int injProneness = player.Attribute(PlayerAttribute.InjuryProneness);
        int natFitness = player.Attribute(PlayerAttribute.NaturalFitness);

        double jadedPts = jadedness is > 0 ? Math.Clamp(jadedness.Value / 12.0, 0.0, 50.0) : 0.0;
        double injPronePts = Math.Clamp((injProneness - 1) / 19.0 * 30.0, 0.0, 30.0);
        double lowFitnessPts = Math.Clamp((20 - natFitness) / 19.0 * 20.0, 0.0, 20.0);
        double lowCondPts = conditionPct is < 70.0 ? Math.Clamp((70.0 - conditionPct.Value) * 0.4, 0.0, 15.0) : 0.0;

        double score = Math.Clamp(jadedPts + injPronePts + lowFitnessPts + lowCondPts, 0.0, 100.0);
        var tier = score switch
        {
            >= 75.0 => MedicalRiskTier.Critical,
            >= 55.0 => MedicalRiskTier.High,
            >= 30.0 => MedicalRiskTier.Moderate,
            _ => MedicalRiskTier.Low,
        };
        return (score, tier);
    }

    static bool IsValidMedicalDate(DateOnly? date) =>
        date is { } d
        && d != DateOnly.MinValue
        && d != DateOnly.MaxValue
        && d != new DateOnly(1900, 1, 1)
        && d.Year is >= 1900 and <= 2300;

    static DateOnly? SafeAddDays(DateOnly? start, long days)
    {
        if (start is not { } d || !IsValidMedicalDate(d)) return null;
        if (days < 0) return null;
        int maxRemaining = DateOnly.MaxValue.DayNumber - d.DayNumber;
        if (days > maxRemaining) return null;
        return d.AddDays((int)days);
    }

    static double ComputeReadiness(double? conditionPct, double? sharpnessPct) =>
        0.55 * (conditionPct ?? 75.0) + 0.45 * (sharpnessPct ?? 75.0);

    public static PlayerPosition PrimaryPosition(PlayerRecord player)
    {
        var best = PlayerPosition.MidfielderCentral;
        int bestRating = -1;
        foreach (var pos in Enum.GetValues<PlayerPosition>())
        {
            int rating = player.Position(pos);
            if (rating > bestRating)
            {
                bestRating = rating;
                best = pos;
            }
        }
        return best;
    }
}
