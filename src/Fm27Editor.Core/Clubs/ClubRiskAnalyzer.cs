using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.Core.Clubs;

public enum RiskSeverity
{
    High,
    Medium,
    Low,
}

public enum ClubRiskCategory
{
    ContractExpiry,
    ContractClause,
    TransferClauseTrigger,
    Promise,
    Unhappiness,
    WageEfficiency,
    Retirement,
}

/// <summary>Optional per-player supplementary data read from memory (contract details, promises, unhappiness, retirement flags).</summary>
public sealed record PlayerRiskInput(
    ContractDetails? Contract = null,
    IReadOnlyList<PromiseRecord>? Promises = null,
    IReadOnlyList<PlayerUnhappiness>? Unhappiness = null,
    bool? RetirementPlanned = null,
    bool? RetiringAfterSpell = null,
    long? AskingPrice = null);

public sealed record ClubRiskItem(
    ClubRiskCategory Category,
    RiskSeverity Severity,
    PlayerRecord? Player,
    int? PlayerId,
    string PlayerName,
    string Title,
    string Detail,
    DateOnly? RelevantDate = null,
    int? DaysRemaining = null,
    int? RemainingCount = null,
    long? FinancialImpact = null,
    double? WagePerCa = null,
    ContractTerm? ContractTerm = null,
    PromiseRecord? Promise = null,
    PlayerUnhappiness? Unhappiness = null,
    TransferClause? TransferClause = null)
{
    public int SeverityRank => Severity switch
    {
        RiskSeverity.High => 0,
        RiskSeverity.Medium => 1,
        _ => 2,
    };
}

public sealed record ClubRiskSummary(
    int TotalRisks,
    int HighCount,
    int MediumCount,
    int LowCount,
    int ExpiringContractsCount,
    int BosmanEligibleCount,
    int ActivePromisesAndMoraleCount,
    int ImminentClauseTriggersCount,
    int PlannedRetirementsCount,
    int ContractClauseRisksCount,
    int WageEfficiencyRisksCount);

public sealed record ClubRiskReport(
    ulong ClubAddress,
    string ClubName,
    DateOnly? GameDate,
    int SquadSize,
    IReadOnlyList<ClubRiskItem> Items,
    ClubRiskSummary Summary);

/// <summary>
/// Pure analyzer that evaluates club-wide contract, clause, promise, morale, wage efficiency,
/// retirement, and transfer-clause trigger risks across a squad.
/// </summary>
public static class ClubRiskAnalyzer
{
    public const int BosmanWindowDays = 180;
    public const int ExpiringWindowDays = 365;
    public const int PromiseWarningDays = 60;
    public const int ClauseTriggerRemainingThreshold = 5;

    public static ClubRiskReport Analyze(
        ulong clubAddress,
        string clubName,
        DateOnly? gameDate,
        IReadOnlyList<PlayerRecord> squad,
        IReadOnlyDictionary<ulong, PlayerRiskInput>? playerInputs = null,
        IReadOnlyList<TransferClause>? transferClauses = null,
        IReadOnlyDictionary<int, PlayerRecord>? playerById = null,
        Func<DateOnly, string>? formatDate = null,
        Func<long, string>? formatCurrency = null)
    {
        ArgumentNullException.ThrowIfNull(squad);
        var dateFormatter = formatDate ?? DateSetting.Format;
        var currencyFormatter = formatCurrency ?? CurrencySetting.Format;

        var items = new List<ClubRiskItem>();
        var squadById = new Dictionary<int, PlayerRecord>();
        foreach (var player in squad)
        {
            if (player.Id is { } id)
                squadById.TryAdd(id, player);
        }

        var wageEntries = new List<(PlayerRecord Player, int Wage, double WagePerCa, PlayingTime? Role)>(squad.Count);

        foreach (var player in squad)
        {
            PlayerRiskInput? input = null;
            playerInputs?.TryGetValue(player.Address, out input);

            var contract = input?.Contract;
            int wage = contract?.Wage ?? player.Contract?.Wage ?? 0;
            DateOnly? expires = contract?.Expires ?? player.Contract?.Expires;
            PlayingTime? role = contract?.PlayingTime;
            long? askingPrice = input?.AskingPrice is >= 0 ? input.AskingPrice : player.DisplayAskingPrice;

            if (wage > 0 && player.CurrentAbility > 0)
                wageEntries.Add((player, wage, (double)wage / player.CurrentAbility, role));

            EvaluateContractExpiry(items, player, expires, gameDate, dateFormatter);
            EvaluateContractClauses(items, player, contract?.Terms, askingPrice, currencyFormatter);
            EvaluatePromises(items, player, input?.Promises, gameDate);
            EvaluateUnhappiness(items, player, input?.Unhappiness, gameDate);
            EvaluateRetirement(items, player, input, role);
        }

        EvaluateWageEfficiency(items, wageEntries, currencyFormatter);
        EvaluateTransferClauseTriggers(items, transferClauses, squadById, playerById);

        var ordered = items
            .OrderBy(i => i.SeverityRank)
            .ThenBy(i => i.DaysRemaining ?? i.RemainingCount ?? int.MaxValue)
            .ThenBy(i => i.Category)
            .ThenBy(i => i.PlayerName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var summary = new ClubRiskSummary(
            TotalRisks: ordered.Count,
            HighCount: ordered.Count(i => i.Severity == RiskSeverity.High),
            MediumCount: ordered.Count(i => i.Severity == RiskSeverity.Medium),
            LowCount: ordered.Count(i => i.Severity == RiskSeverity.Low),
            ExpiringContractsCount: ordered.Count(i => i.Category == ClubRiskCategory.ContractExpiry),
            BosmanEligibleCount: ordered.Count(i => i.Category == ClubRiskCategory.ContractExpiry && i.DaysRemaining is <= BosmanWindowDays),
            ActivePromisesAndMoraleCount: ordered.Count(i => i.Category is ClubRiskCategory.Promise or ClubRiskCategory.Unhappiness),
            ImminentClauseTriggersCount: ordered.Count(i => i.Category == ClubRiskCategory.TransferClauseTrigger),
            PlannedRetirementsCount: ordered.Count(i => i.Category == ClubRiskCategory.Retirement),
            ContractClauseRisksCount: ordered.Count(i => i.Category == ClubRiskCategory.ContractClause),
            WageEfficiencyRisksCount: ordered.Count(i => i.Category == ClubRiskCategory.WageEfficiency));

        return new ClubRiskReport(clubAddress, clubName, gameDate, squad.Count, ordered, summary);
    }

    static void EvaluateContractExpiry(
        List<ClubRiskItem> items,
        PlayerRecord player,
        DateOnly? expires,
        DateOnly? gameDate,
        Func<DateOnly, string> formatDate)
    {
        if (gameDate is not { } today || expires is not { } exp) return;
        int days = exp.DayNumber - today.DayNumber;
        if (days > ExpiringWindowDays) return;

        bool bosman = days <= BosmanWindowDays;
        var severity = bosman ? RiskSeverity.High : RiskSeverity.Medium;
        string title = days < 0
            ? "Contract expired"
            : bosman ? "Bosman eligible (≤180d)" : "Contract expiring (≤365d)";
        string formattedExp = formatDate(exp);
        string detail = days < 0
            ? $"Expired {-days}d ago ({formattedExp})"
            : $"{days}d remaining (expires {formattedExp})";

        items.Add(new ClubRiskItem(
            Category: ClubRiskCategory.ContractExpiry,
            Severity: severity,
            Player: player,
            PlayerId: player.Id,
            PlayerName: player.DisplayName,
            Title: title,
            Detail: detail,
            RelevantDate: exp,
            DaysRemaining: days,
            FinancialImpact: player.DisplayAskingPrice));
    }

    static void EvaluateContractClauses(
        List<ClubRiskItem> items,
        PlayerRecord player,
        IReadOnlyList<ContractTerm>? terms,
        long? askingPrice,
        Func<long, string> formatCurrency)
    {
        if (terms is null || terms.Count == 0) return;

        foreach (var term in terms)
        {
            switch (term.Type)
            {
                case 0 when term.Value >= 0: // Minimum Fee Release Clause
                {
                    if (askingPrice is > 0)
                    {
                        decimal threshold = askingPrice.Value * 1.1m;
                        if (term.Value > threshold) break;

                        var severity = term.Value <= askingPrice.Value ? RiskSeverity.High : RiskSeverity.Medium;
                        string title = term.Value <= askingPrice.Value
                            ? "Release clause at/below asking price"
                            : "Low release clause (≤110% asking price)";
                        string detail = $"Clause {formatCurrency(term.Value)} vs Asking {formatCurrency(askingPrice.Value)}";

                        items.Add(new ClubRiskItem(
                            Category: ClubRiskCategory.ContractClause,
                            Severity: severity,
                            Player: player,
                            PlayerId: player.Id,
                            PlayerName: player.DisplayName,
                            Title: title,
                            Detail: detail,
                            FinancialImpact: term.Value,
                            ContractTerm: term));
                    }
                    else
                    {
                        var severity = term.Value == 0 ? RiskSeverity.High : RiskSeverity.Low;
                        items.Add(new ClubRiskItem(
                            Category: ClubRiskCategory.ContractClause,
                            Severity: severity,
                            Player: player,
                            PlayerId: player.Id,
                            PlayerName: player.DisplayName,
                            Title: "Minimum fee release clause",
                            Detail: $"Release clause {formatCurrency(term.Value)}",
                            FinancialImpact: term.Value,
                            ContractTerm: term));
                    }
                    break;
                }
                case 7: // Release At Any Time
                    items.Add(new ClubRiskItem(
                        Category: ClubRiskCategory.ContractClause,
                        Severity: RiskSeverity.High,
                        Player: player,
                        PlayerId: player.Id,
                        PlayerName: player.DisplayName,
                        Title: "Release at any time clause",
                        Detail: "Player can leave on demand",
                        ContractTerm: term));
                    break;

                case 3 when term.Value >= 10: // Yearly Wage Rise
                    items.Add(new ClubRiskItem(
                        Category: ClubRiskCategory.ContractClause,
                        Severity: term.Value >= 20 ? RiskSeverity.High : RiskSeverity.Medium,
                        Player: player,
                        PlayerId: player.Id,
                        PlayerName: player.DisplayName,
                        Title: "Steep yearly wage rise",
                        Detail: $"+{term.Value}% annual wage escalation",
                        ContractTerm: term));
                    break;

                case 4 or 14 when term.Value >= 25: // Promotion / Top Division Promotion Wage Rise
                    items.Add(new ClubRiskItem(
                        Category: ClubRiskCategory.ContractClause,
                        Severity: term.Value >= 40 ? RiskSeverity.High : RiskSeverity.Medium,
                        Player: player,
                        PlayerId: player.Id,
                        PlayerName: player.DisplayName,
                        Title: "Steep promotion wage rise",
                        Detail: $"+{term.Value}% wage rise on promotion",
                        ContractTerm: term));
                    break;

                case 12: // Match Highest Earner
                    items.Add(new ClubRiskItem(
                        Category: ClubRiskCategory.ContractClause,
                        Severity: RiskSeverity.Medium,
                        Player: player,
                        PlayerId: player.Id,
                        PlayerName: player.DisplayName,
                        Title: "Match highest earner clause",
                        Detail: "Automatic wage escalation risk",
                        ContractTerm: term));
                    break;
            }
        }
    }

    static void EvaluatePromises(List<ClubRiskItem> items, PlayerRecord player, IReadOnlyList<PromiseRecord>? promises, DateOnly? gameDate)
    {
        if (promises is null || promises.Count == 0 || gameDate is not { } today) return;

        foreach (var promise in promises)
        {
            if (promise.Deadline is not { } deadline) continue;
            int days = deadline.DayNumber - today.DayNumber;
            if (days > PromiseWarningDays) continue;

            var severity = days < 0 || days <= 14 ? RiskSeverity.High : RiskSeverity.Medium;
            string promiseLabel = promise.Type?.Text ?? $"Promise #{promise.TypeId}";
            string title = days < 0 ? "Promise deadline overdue" : "Promise deadline approaching";
            string detail = days < 0
                ? $"{promiseLabel} (overdue {-days}d)"
                : $"{promiseLabel} ({days}d left)";

            items.Add(new ClubRiskItem(
                Category: ClubRiskCategory.Promise,
                Severity: severity,
                Player: player,
                PlayerId: player.Id,
                PlayerName: player.DisplayName,
                Title: title,
                Detail: detail,
                RelevantDate: deadline,
                DaysRemaining: days,
                Promise: promise));
        }
    }

    static void EvaluateUnhappiness(List<ClubRiskItem> items, PlayerRecord player, IReadOnlyList<PlayerUnhappiness>? motives, DateOnly? gameDate)
    {
        if (motives is null || motives.Count == 0) return;

        foreach (var motive in motives)
        {
            bool active = gameDate is { } today ? motive.IsActive(today) : motive.End is null;
            if (!active) continue;

            var severity = motive.Type switch
            {
                3 or 4 or 5 or 6 => RiskSeverity.High, // Public, Asked to leave, Alienated
                1 or 2 => RiskSeverity.Medium,          // Concerned, Internal
                _ => RiskSeverity.Low,                  // Slight Concern or other
            };

            string title = motive.Type is 5 or 6
                ? "Severe player unhappiness"
                : "Active player unhappiness";
            string detail = $"Motive #{motive.Motive} (type {motive.Type})";

            items.Add(new ClubRiskItem(
                Category: ClubRiskCategory.Unhappiness,
                Severity: severity,
                Player: player,
                PlayerId: player.Id,
                PlayerName: player.DisplayName,
                Title: title,
                Detail: detail,
                RelevantDate: motive.End,
                Unhappiness: motive));
        }
    }

    static void EvaluateRetirement(List<ClubRiskItem> items, PlayerRecord player, PlayerRiskInput? input, PlayingTime? role)
    {
        if (input is null) return;

        if (input.RetirementPlanned == true)
        {
            bool key = player.CurrentAbility >= 125
                || role is PlayingTime.Star or PlayingTime.ImportantPlayer or PlayingTime.RegularStarter or PlayingTime.FirstChoiceGoalkeeper;
            items.Add(new ClubRiskItem(
                Category: ClubRiskCategory.Retirement,
                Severity: key ? RiskSeverity.High : RiskSeverity.Medium,
                Player: player,
                PlayerId: player.Id,
                PlayerName: player.DisplayName,
                Title: "Planned retirement",
                Detail: key ? $"Key player retiring (CA {player.CurrentAbility})" : $"Retiring (CA {player.CurrentAbility})"));
        }
        else if (input.RetiringAfterSpell == true)
        {
            items.Add(new ClubRiskItem(
                Category: ClubRiskCategory.Retirement,
                Severity: player.CurrentAbility >= 130 ? RiskSeverity.Medium : RiskSeverity.Low,
                Player: player,
                PlayerId: player.Id,
                PlayerName: player.DisplayName,
                Title: "Retiring after current spell",
                Detail: $"CA {player.CurrentAbility}"));
        }
    }

    static void EvaluateWageEfficiency(
        List<ClubRiskItem> items,
        List<(PlayerRecord Player, int Wage, double WagePerCa, PlayingTime? Role)> entries,
        Func<long, string> formatCurrency)
    {
        if (entries.Count == 0) return;

        double medianWagePerCa = 0;
        if (entries.Count >= 3)
        {
            var sorted = entries.Select(e => e.WagePerCa).OrderBy(x => x).ToArray();
            int mid = sorted.Length / 2;
            medianWagePerCa = sorted.Length % 2 == 0
                ? (sorted[mid - 1] + sorted[mid]) / 2.0
                : sorted[mid];
        }

        foreach (var (player, wage, wagePerCa, role) in entries)
        {
            bool fringeOrBackup = role is PlayingTime.FringePlayer or PlayingTime.FringePlayer2
                or PlayingTime.EmergencyBackup or PlayingTime.SquadPlayer or PlayingTime.SquadPlayer2;

            bool highRisk = wagePerCa >= 2_000.0
                || (medianWagePerCa > 0 && wagePerCa >= medianWagePerCa * 3.0 && wage >= 20_000);
            bool mediumRisk = !highRisk && (
                (wagePerCa >= 1_000.0 && player.CurrentAbility <= 135)
                || (fringeOrBackup && wage >= 40_000 && wagePerCa >= 500.0)
                || (medianWagePerCa > 0 && wagePerCa >= medianWagePerCa * 2.2 && wage >= 10_000));

            if (!highRisk && !mediumRisk) continue;

            items.Add(new ClubRiskItem(
                Category: ClubRiskCategory.WageEfficiency,
                Severity: highRisk ? RiskSeverity.High : RiskSeverity.Medium,
                Player: player,
                PlayerId: player.Id,
                PlayerName: player.DisplayName,
                Title: highRisk ? "Severe wage vs CA imbalance" : "High wage vs CA / role",
                Detail: $"Wage {formatCurrency(wage)}/wk for CA {player.CurrentAbility} ({formatCurrency((long)Math.Round(wagePerCa))}/CA)",
                FinancialImpact: wage,
                WagePerCa: wagePerCa));
        }
    }

    static void EvaluateTransferClauseTriggers(
        List<ClubRiskItem> items,
        IReadOnlyList<TransferClause>? clauses,
        IReadOnlyDictionary<int, PlayerRecord> squadById,
        IReadOnlyDictionary<int, PlayerRecord>? playerById)
    {
        if (clauses is null || clauses.Count == 0) return;

        foreach (var clause in clauses)
        {
            if (clause.Kind != TransferClauseKind.AppearanceFee) continue;
            if (clause.Appearances is not { } target || target <= 0 || clause.AppearancesSoFar is not { } soFar) continue;

            int remaining = target - soFar;
            if (remaining < 0 || remaining > ClauseTriggerRemainingThreshold) continue;

            PlayerRecord? player = null;
            if (!squadById.TryGetValue(clause.PlayerId, out player))
                playerById?.TryGetValue(clause.PlayerId, out player);

            string playerName = player?.DisplayName ?? $"Player #{clause.PlayerId}";
            bool isGoals = clause.Condition == TransferClauseCondition.LeagueGoals;
            string unit = isGoals ? "goals" : "apps";
            string title = isGoals ? "Goals fee trigger imminent" : "Appearance fee trigger imminent";
            string beneficiary = clause.Beneficiary?.DisplayName ?? "Club";
            string detail = $"{remaining} {unit} left ({soFar}/{target}) → {beneficiary}";

            items.Add(new ClubRiskItem(
                Category: ClubRiskCategory.TransferClauseTrigger,
                Severity: remaining <= 2 ? RiskSeverity.High : RiskSeverity.Medium,
                Player: player,
                PlayerId: clause.PlayerId,
                PlayerName: playerName,
                Title: title,
                Detail: detail,
                RemainingCount: remaining,
                FinancialImpact: clause.Amount,
                TransferClause: clause));
        }
    }
}
