using Fm27Editor.Core.Offsets;

namespace Fm27Editor.Core.Players;

/// <summary>Financial and club-network context used to filter and rank recruitment targets.</summary>
public sealed record RecruitmentBudgetContext(
    ulong? OwnClubAddress = null,
    Gender? ClubGender = null,
    long? TransferBudgetRemaining = null,
    long? WageBudgetRemaining = null,
    long? MaxWage = null,
    IReadOnlySet<ulong>? AffiliateClubAddresses = null);

/// <summary>Optional live-memory enrichment for a candidate player (clauses, listing, unhappiness, expiry).</summary>
public sealed record RecruitmentPlayerExtras(
    long? ReleaseClause = null,
    bool IsLoanListed = false,
    bool IsUnhappy = false,
    DateOnly? ContractExpires = null,
    DateOnly? GameDate = null);

/// <summary>Filtering and ranking options for <see cref="RecruitmentRadar.FindTargets"/>.</summary>
public sealed record RecruitmentRadarOptions(
    long? MaxAskingPrice = null,
    long? MaxWage = null,
    bool IncludeOutOfContract = true,
    bool IncludeBosman = true,
    bool IncludeLoanListed = true,
    bool IncludeUnhappyOnly = false,
    bool BosmanOnly = false,
    bool LoanListedOnly = false,
    bool AffiliatesOnly = false,
    int? MaxAge = null,
    double MinRoleGain = double.NegativeInfinity,
    double? BaselineScore = null,
    bool ExcludeOwnClub = true,
    int MaxResults = 150);

[Flags]
public enum RecruitmentTag
{
    None = 0,
    FreeAgent = 1 << 0,
    Bosman = 1 << 1,
    LoanListed = 1 << 2,
    Unhappy = 1 << 3,
    ReleaseBargain = 1 << 4,
    Affiliate = 1 << 5,
}

/// <summary>One ranked recruitment candidate with tactical fit, financial efficiency, and Moneyball signals.</summary>
public sealed record RecruitmentTarget(
    PlayerRecord Player,
    ScoutRating Rating,
    double RoleScore,
    double RoleGain,
    long? WagePerWeek,
    long? AskingPrice,
    long? ReleaseClause,
    long? EffectiveFee,
    bool IsReleaseBargain,
    bool IsOutOfContract,
    bool IsBosman,
    bool IsLoanListed,
    bool IsUnhappy,
    bool IsAffiliate,
    double? CaPerWageUnit,
    RecruitmentTag Tags,
    double MoneyballScore);

/// <summary>
/// Pure analyzer that finds realistic, high-value transfer targets for a tactical slot given club budgets,
/// affiliations, contract expiry (Bosman), release-clause bargains, loan listings, and player unhappiness.
/// </summary>
public static class RecruitmentRadar
{
    public static IReadOnlyList<RecruitmentTarget> FindTargets(
        PlayerPosition position,
        RoleDefinition role,
        TacticalStyle style,
        PlayerRecord? starter,
        RecruitmentBudgetContext? budget,
        IReadOnlyList<PlayerRecord> candidates,
        Func<PlayerRecord, RecruitmentPlayerExtras?>? enrichment = null,
        RecruitmentRadarOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(candidates);

        budget ??= new RecruitmentBudgetContext();
        options ??= new RecruitmentRadarOptions();

        double baselineScore = options.BaselineScore
            ?? (starter is not null ? TacticalScout.Rate(starter, role, position, style).Score : 0.0);

        Gender? targetGender = budget.ClubGender is { } cg && cg != Gender.Unknown
            ? cg
            : starter?.Gender is { } sg && sg != Gender.Unknown
                ? sg
                : null;
        bool poolHasMen = targetGender is null && candidates.Any(c => c.Gender == Gender.Men);

        ulong? ownClubAddress = budget.OwnClubAddress ?? starter?.Club?.Address;

        long? wageCap = MinCap(
            options.MaxWage is >= 0 ? options.MaxWage : null,
            MinCap(
                budget.WageBudgetRemaining is >= 0 ? budget.WageBudgetRemaining : null,
                budget.MaxWage is > 0 ? budget.MaxWage : null));

        long? feeCap = MinCap(
            options.MaxAskingPrice is >= 0 ? options.MaxAskingPrice : null,
            budget.TransferBudgetRemaining is { } tb ? Math.Max(0L, tb) : null);

        var results = new List<RecruitmentTarget>();

        foreach (var player in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!MatchesGender(player, targetGender, poolHasMen)) continue;
            if (starter is not null && player.Address == starter.Address) continue;
            if (options.ExcludeOwnClub && ownClubAddress is { } own && own != 0 && player.Club?.Address == own) continue;
            if (options.MaxAge is not null && player.DateOfBirth is null && player.Age is null) continue;

            var extras = enrichment?.Invoke(player);

            DateOnly? gameDate = extras?.GameDate ?? player.GameDate;
            if (options.MaxAge is { } maxAge)
            {
                int? age = gameDate is { } gdForAge ? player.AgeOn(gdForAge) : player.Age;
                if (age is not { } a || a > maxAge) continue;
            }

            bool isOutOfContract = player.Contract is null;
            if (isOutOfContract && !options.IncludeOutOfContract) continue;

            DateOnly? expires = extras?.ContractExpires ?? player.Contract?.Expires;
            bool isBosman = !isOutOfContract
                && gameDate is { } gd
                && expires is { } exp
                && exp >= gd
                && exp <= gd.AddMonths(6);
            if (isBosman && !options.IncludeBosman) continue;
            if (options.BosmanOnly && !isBosman) continue;

            bool isLoanListed = extras?.IsLoanListed ?? false;
            if (isLoanListed && !options.IncludeLoanListed) continue;
            if (options.LoanListedOnly && !isLoanListed) continue;

            bool isUnhappy = extras?.IsUnhappy ?? false;
            if (options.IncludeUnhappyOnly && !isUnhappy) continue;

            bool isAffiliate = player.Club is { } pc
                && pc.Address != 0
                && budget.AffiliateClubAddresses is { } affiliates
                && affiliates.Contains(pc.Address);
            if (options.AffiliatesOnly && !isAffiliate) continue;

            long? wage = player.Contract is { Wage: >= 0 } contract ? contract.Wage : null;
            if (wage is { } w && wageCap is { } wc && w > wc) continue;

            long? askingPrice = player.DisplayAskingPrice;
            long? releaseClause = extras?.ReleaseClause is >= 0 and var rc ? rc : null;
            bool isReleaseBargain = releaseClause is { } clause && askingPrice is { } ask && clause < ask;

            long? effectiveFee = isOutOfContract || isBosman || isLoanListed
                ? 0L
                : (releaseClause, askingPrice) switch
                {
                    ({ } c, { } a) => Math.Min(c, a),
                    ({ } c, null) => c,
                    (null, { } a) => a,
                    _ => null,
                };

            if (effectiveFee is { } ef && feeCap is { } fc && ef > fc) continue;

            var rating = TacticalScout.Rate(player, role, position, style);
            double roleScore = rating.Score;
            double roleGain = roleScore - baselineScore;
            if (!double.IsNegativeInfinity(options.MinRoleGain) && roleGain < options.MinRoleGain) continue;

            double? caPerWageUnit = wage is > 0
                ? player.CurrentAbility * 1000.0 / wage.Value
                : null;

            var tags = RecruitmentTag.None;
            if (isOutOfContract) tags |= RecruitmentTag.FreeAgent;
            if (isBosman) tags |= RecruitmentTag.Bosman;
            if (isLoanListed) tags |= RecruitmentTag.LoanListed;
            if (isUnhappy) tags |= RecruitmentTag.Unhappy;
            if (isReleaseBargain) tags |= RecruitmentTag.ReleaseBargain;
            if (isAffiliate) tags |= RecruitmentTag.Affiliate;

            double moneyballScore = ComputeMoneyballScore(
                player,
                roleScore,
                roleGain,
                caPerWageUnit,
                askingPrice,
                releaseClause,
                effectiveFee,
                budget.TransferBudgetRemaining,
                isOutOfContract,
                isBosman,
                isLoanListed,
                isUnhappy,
                isReleaseBargain,
                isAffiliate);

            results.Add(new RecruitmentTarget(
                player,
                rating,
                roleScore,
                roleGain,
                wage,
                askingPrice,
                releaseClause,
                effectiveFee,
                isReleaseBargain,
                isOutOfContract,
                isBosman,
                isLoanListed,
                isUnhappy,
                isAffiliate,
                caPerWageUnit,
                tags,
                moneyballScore));
        }

        var ordered = results
            .OrderByDescending(t => t.MoneyballScore)
            .ThenByDescending(t => t.RoleScore)
            .ThenByDescending(t => t.Player.CurrentAbility)
            .ThenBy(t => t.EffectiveFee ?? long.MaxValue)
            .ThenBy(t => t.Player.DisplayName, StringComparer.OrdinalIgnoreCase);

        return options.MaxResults > 0
            ? ordered.Take(options.MaxResults).ToArray()
            : ordered.ToArray();
    }

    static bool MatchesGender(PlayerRecord player, Gender? targetGender, bool poolHasMen)
    {
        if (targetGender == Gender.Men || poolHasMen)
            return player.Gender != Gender.Women && player.Club?.Gender != Gender.Women;

        if (targetGender == Gender.Women)
            return player.Gender == Gender.Women || (player.Gender == Gender.Unknown && player.Club?.Gender == Gender.Women);

        return true;
    }

    static long? MinCap(long? first, long? second) => (first, second) switch
    {
        ({ } a, { } b) => Math.Min(a, b),
        ({ } a, null) => a,
        (null, { } b) => b,
        _ => null,
    };

    static double ComputeMoneyballScore(
        PlayerRecord player,
        double roleScore,
        double roleGain,
        double? caPerWageUnit,
        long? askingPrice,
        long? releaseClause,
        long? effectiveFee,
        long? transferBudgetRemaining,
        bool isOutOfContract,
        bool isBosman,
        bool isLoanListed,
        bool isUnhappy,
        bool isReleaseBargain,
        bool isAffiliate)
    {
        double score = roleScore + Math.Clamp(roleGain, -15.0, 25.0) * 0.6;

        if (player.PotentialAbility is >= 1 and <= 200
            && player.PotentialAbility > player.CurrentAbility
            && player.Age is >= 14 and <= 24)
        {
            score += Math.Min(30, player.PotentialAbility - player.CurrentAbility) * 0.25;
        }

        if (caPerWageUnit is > 0 and var ratio)
        {
            score += Math.Min(12.0, Math.Log10(1.0 + ratio) * 6.0);
        }

        if (isOutOfContract)
        {
            score += 10.0;
        }
        else if (isBosman)
        {
            score += 9.0;
        }
        else if (isReleaseBargain && askingPrice is > 0 && releaseClause is { } rcVal)
        {
            double discountRatio = Math.Clamp((double)(askingPrice.Value - rcVal) / askingPrice.Value, 0.0, 1.0);
            score += 4.0 + 6.0 * discountRatio;
        }
        else if (effectiveFee is { } fee && transferBudgetRemaining is > 0 and var budget && fee <= budget * 0.25)
        {
            score += 3.0;
        }

        if (isUnhappy) score += 5.0;
        if (isLoanListed) score += 4.0;
        if (isAffiliate) score += 4.5;

        return Math.Round(Math.Max(0.0, score), 2);
    }
}
