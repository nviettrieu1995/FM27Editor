using System.Globalization;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Clubs;

public enum ComplianceStatus
{
    Pass,
    Warning,
    Fail,
    Info,
}

public enum HomegrownStatusSource
{
    None,
    EstimatedFromContractAndAge,
    RelationVerified,
    ManualOverride,
}

/// <summary>Optional per-player registration metadata read from memory or overridden in UI/tests.</summary>
public sealed record PlayerComplianceMetadata(
    DateOnly? ArrivedInCountry = null,
    bool? HasWorkPermit = null,
    bool? IsNonEu = null,
    bool? IsForeign = null,
    bool? IsOnLoan = null,
    bool? TrainedAtClubRelation = null,
    bool? TrainedAtNationRelation = null,
    bool? ManualHgcOverride = null,
    bool? ManualHgnOverride = null,
    IReadOnlyList<ulong>? SecondaryNationAddresses = null,
    IReadOnlyList<int>? SecondaryNationIds = null);

/// <summary>Inputs controlling squad compliance evaluation.</summary>
public sealed record SquadComplianceOptions(
    IReadOnlySet<ulong>? SelectedAddresses = null,
    DateOnly? ReferenceDate = null,
    ulong? HomeNationAddress = null,
    int? HomeNationId = null,
    string? HomeNationName = null,
    IReadOnlySet<ulong>? EuNationAddresses = null,
    IReadOnlySet<int>? EuNationIds = null,
    IReadOnlyDictionary<ulong, PlayerComplianceMetadata>? PlayerMetadata = null,
    IReadOnlyDictionary<ulong, bool>? ManualHgcOverrides = null,
    IReadOnlyDictionary<ulong, bool>? ManualHgnOverrides = null,
    int YearsToGainNationality = 5,
    bool U21ExemptFromMaxSquadSize = true,
    int U21MaxAge = 21,
    string? ConditionFilter = null);

public sealed record ComplianceCheckItem(
    string Key,
    int? RuleCode,
    string Label,
    ComplianceStatus Status,
    long ActualValue,
    long? LimitValue,
    string ActualText,
    string LimitText,
    string Detail);

public sealed record PlayerComplianceRow(
    PlayerRecord Player,
    bool IsSelected,
    bool IsGoalkeeper,
    int? Age,
    bool IsU21Exempt,
    bool IsForeign,
    bool IsNonEu,
    bool IsHgc,
    HomegrownStatusSource HgcSource,
    bool IsHgn,
    HomegrownStatusSource HgnSource,
    bool? HasWorkPermit,
    bool IsOnLoan,
    int WeeklyWage,
    long AnnualWage,
    DateOnly? ArrivedInCountry,
    int? DaysInCountry,
    int? DaysToCitizenship,
    DateOnly? CitizenshipEligibleDate);

public sealed record SquadComplianceReport(
    ComplianceStatus OverallStatus,
    DateOnly ReferenceDate,
    int TotalSquadCount,
    int SelectedCount,
    int SeniorSelectedCount,
    int U21ExemptSelectedCount,
    int GoalkeeperSelectedCount,
    int ForeignSelectedCount,
    int NonEuSelectedCount,
    int HgcSelectedCount,
    int HgnSelectedCount,
    int LoanSelectedCount,
    long TotalWeeklyWage,
    long TotalAnnualWage,
    bool HasEstimatedHomegrown,
    IReadOnlyList<ComplianceCheckItem> Checks,
    IReadOnlyList<PlayerComplianceRow> Players);

/// <summary>
/// Pure Core analyzer evaluating a club squad against FM27 competition registration rules:
/// Max/Min squad size (with U21 exemption), goalkeepers, Non-EU/foreign caps, annual wage cap,
/// estimated HGC/HGN counts (from Contract.Joined/Age, relation rows, or manual overrides),
/// and days-to-citizenship countdown from ArrivedInCountry.
/// </summary>
public static class SquadComplianceAnalyzer
{
    public const int DefaultMinimumHomegrownDays = 3 * 365; // 1095 days between ages 15 and 21

    /// <summary>Decodes FM27's YYYYMMDD integer stored in <see cref="PlayerField.ArrivedInCountry"/>.</summary>
    public static DateOnly? DecodeArrivedInCountry(long raw)
    {
        if (raw <= 0) return null;
        int year = (int)(raw / 10000);
        int month = (int)(raw / 100 % 100);
        int day = (int)(raw % 100);
        if (year is < 1900 or > 2300 || month is < 1 or > 12) return null;
        int maxDay = DateTime.DaysInMonth(year, month);
        if (day < 1 || day > maxDay) return null;
        return new DateOnly(year, month, day);
    }

    public static SquadComplianceReport Analyze(
        IReadOnlyDictionary<int, int> ruleValues,
        IReadOnlyList<PlayerRecord> squad,
        SquadComplianceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(ruleValues);
        var variants = ruleValues
            .Select(kvp => new CompetitionRuleVariant(kvp.Key, kvp.Value, null, ""))
            .ToArray();
        return Analyze(variants, squad, options);
    }

    public static SquadComplianceReport Analyze(
        IReadOnlyList<CompetitionRuleVariant> rules,
        IReadOnlyList<PlayerRecord> squad,
        SquadComplianceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(squad);
        options ??= new SquadComplianceOptions();

        DateOnly referenceDate = options.ReferenceDate
            ?? squad.Select(p => p.GameDate).FirstOrDefault(d => d.HasValue)
            ?? DateOnly.FromDateTime(DateTime.Today);

        int yearsToCitizen = Math.Max(1, options.YearsToGainNationality);
        var filteredRules = SelectApplicableRules(rules, options.ConditionFilter);

        var uniqueSquad = new List<PlayerRecord>(squad.Count);
        var seenAddrs = new HashSet<ulong>();
        var seenRefs = new HashSet<PlayerRecord>(ReferenceEqualityComparer.Instance);
        foreach (var player in squad)
        {
            if (!seenRefs.Add(player)) continue;
            if (player.Address != 0 && !seenAddrs.Add(player.Address)) continue;
            uniqueSquad.Add(player);
        }

        var rows = new List<PlayerComplianceRow>(uniqueSquad.Count);
        foreach (var player in uniqueSquad)
        {
            PlayerComplianceMetadata? meta = null;
            options.PlayerMetadata?.TryGetValue(player.Address, out meta);

            bool isSelected = options.SelectedAddresses is null || options.SelectedAddresses.Contains(player.Address);
            bool isGk = IsGoalkeeper(player);
            int? age = player.AgeOn(referenceDate) ?? player.Age;
            bool isU21Exempt = options.U21ExemptFromMaxSquadSize && age is { } a && a <= options.U21MaxAge;

            bool isForeign = ResolveIsForeign(player, meta, options);
            bool isNonEu = ResolveIsNonEu(player, meta, options, isForeign);

            var (isHgc, hgcSource) = ResolveHgc(player, meta, options, referenceDate);
            var (isHgn, hgnSource) = ResolveHgn(player, meta, options, isHgc, hgcSource);

            int weeklyWage = Math.Max(0, player.Contract?.Wage ?? 0);
            long annualWage = (long)weeklyWage * 52;

            DateOnly? arrived = meta?.ArrivedInCountry;
            int? daysInCountry = null;
            int? daysToCitizenship = null;
            DateOnly? eligibleDate = null;
            if (arrived is { } arrivalDate && isForeign)
            {
                daysInCountry = Math.Max(0, referenceDate.DayNumber - arrivalDate.DayNumber);
                if (arrivalDate.Year + yearsToCitizen <= 9999)
                {
                    eligibleDate = arrivalDate.AddYears(yearsToCitizen);
                    daysToCitizenship = Math.Max(0, eligibleDate.Value.DayNumber - referenceDate.DayNumber);
                }
            }
            else if (arrived is { } arrivalDateAll)
            {
                daysInCountry = Math.Max(0, referenceDate.DayNumber - arrivalDateAll.DayNumber);
            }

            bool isOnLoan = meta?.IsOnLoan ?? false;

            rows.Add(new PlayerComplianceRow(
                Player: player,
                IsSelected: isSelected,
                IsGoalkeeper: isGk,
                Age: age,
                IsU21Exempt: isU21Exempt,
                IsForeign: isForeign,
                IsNonEu: isNonEu,
                IsHgc: isHgc,
                HgcSource: hgcSource,
                IsHgn: isHgn,
                HgnSource: hgnSource,
                HasWorkPermit: meta?.HasWorkPermit,
                IsOnLoan: isOnLoan,
                WeeklyWage: weeklyWage,
                AnnualWage: annualWage,
                ArrivedInCountry: arrived,
                DaysInCountry: daysInCountry,
                DaysToCitizenship: daysToCitizenship,
                CitizenshipEligibleDate: eligibleDate));
        }

        var selected = rows.Where(r => r.IsSelected).ToList();
        int totalSelected = selected.Count;
        int u21ExemptSelected = selected.Count(r => r.IsU21Exempt);
        int seniorSelected = totalSelected - u21ExemptSelected;
        int gkSelected = selected.Count(r => r.IsGoalkeeper);
        int foreignSelected = selected.Count(r => r.IsForeign);
        int nonEuSelected = selected.Count(r => r.IsNonEu);
        int hgcSelected = selected.Count(r => r.IsHgc);
        int hgnSelected = selected.Count(r => r.IsHgn);
        int loanSelected = selected.Count(r => r.IsOnLoan);
        long totalWeekly = selected.Sum(r => (long)r.WeeklyWage);
        long totalAnnual = selected.Sum(r => r.AnnualWage);
        bool hasEstimatedHg = rows.Any(r =>
            r.HgcSource == HomegrownStatusSource.EstimatedFromContractAndAge ||
            r.HgnSource == HomegrownStatusSource.EstimatedFromContractAndAge);

        var checks = EvaluateRules(
            filteredRules,
            selected,
            totalSelected,
            seniorSelected,
            u21ExemptSelected,
            gkSelected,
            foreignSelected,
            nonEuSelected,
            hgcSelected,
            hgnSelected,
            loanSelected,
            totalWeekly,
            totalAnnual,
            hasEstimatedHg,
            options.U21ExemptFromMaxSquadSize);

        ComplianceStatus overall = checks.Any(c => c.Status == ComplianceStatus.Fail)
            ? ComplianceStatus.Fail
            : checks.Any(c => c.Status == ComplianceStatus.Warning)
                ? ComplianceStatus.Warning
                : ComplianceStatus.Pass;

        return new SquadComplianceReport(
            OverallStatus: overall,
            ReferenceDate: referenceDate,
            TotalSquadCount: rows.Count,
            SelectedCount: totalSelected,
            SeniorSelectedCount: seniorSelected,
            U21ExemptSelectedCount: u21ExemptSelected,
            GoalkeeperSelectedCount: gkSelected,
            ForeignSelectedCount: foreignSelected,
            NonEuSelectedCount: nonEuSelected,
            HgcSelectedCount: hgcSelected,
            HgnSelectedCount: hgnSelected,
            LoanSelectedCount: loanSelected,
            TotalWeeklyWage: totalWeekly,
            TotalAnnualWage: totalAnnual,
            HasEstimatedHomegrown: hasEstimatedHg,
            Checks: checks,
            Players: rows);
    }

    static IReadOnlyList<CompetitionRuleVariant> SelectApplicableRules(
        IReadOnlyList<CompetitionRuleVariant> rules,
        string? conditionFilter)
    {
        var byCode = new Dictionary<int, CompetitionRuleVariant>();
        foreach (var rule in rules)
        {
            if (rule.Code <= 0 && rule.Value <= 0) continue;
            if (!byCode.TryGetValue(rule.Code, out var existing))
            {
                if (string.IsNullOrEmpty(conditionFilter) || string.IsNullOrEmpty(rule.Condition) || rule.Condition == conditionFilter)
                    byCode[rule.Code] = rule;
                continue;
            }
            if (!string.IsNullOrEmpty(conditionFilter) && rule.Condition == conditionFilter)
                byCode[rule.Code] = rule;
            else if (string.IsNullOrEmpty(rule.Condition) && !string.IsNullOrEmpty(existing.Condition))
                byCode[rule.Code] = rule;
        }
        return byCode.Values.OrderBy(r => r.Code).ToArray();
    }

    static List<ComplianceCheckItem> EvaluateRules(
        IReadOnlyList<CompetitionRuleVariant> rules,
        IReadOnlyList<PlayerComplianceRow> selected,
        int totalSelected,
        int seniorSelected,
        int u21ExemptSelected,
        int gkSelected,
        int foreignSelected,
        int nonEuSelected,
        int hgcSelected,
        int hgnSelected,
        int loanSelected,
        long totalWeeklyWage,
        long totalAnnualWage,
        bool hasEstimatedHg,
        bool u21ExemptEnabled)
    {
        var checks = new List<ComplianceCheckItem>();
        var inv = CultureInfo.InvariantCulture;

        // Deduplicate multiple rule codes that map to the same concept (e.g. HGC 0x0B / 0x26 / 0x91) while keeping distinct ones.
        var deduplicatedRules = DeduplicateConceptRules(rules);
        foreach (var rule in deduplicatedRules)
        {
            int limit = rule.Value;
            switch (rule.Code)
            {
                case 0x009: // Max Squad Size
                {
                    int counted = u21ExemptEnabled ? seniorSelected : totalSelected;
                    var status = counted <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    string detail = u21ExemptEnabled && u21ExemptSelected > 0
                        ? $"{counted} senior + {u21ExemptSelected} U21 exempt (total {totalSelected})"
                        : $"{counted} registered";
                    checks.Add(new("MaxSquadSize", rule.Code, "Max Squad Size", status, counted, limit,
                        counted.ToString(inv), $"<= {limit}", detail));
                    break;
                }
                case 0x0A5: // Min Squad Size
                {
                    var status = totalSelected >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("MinSquadSize", rule.Code, "Min Squad Size", status, totalSelected, limit,
                        totalSelected.ToString(inv), $">= {limit}", $"{totalSelected} selected"));
                    break;
                }
                case 0x0A9: // Outfield Players In Squad
                {
                    int outfield = (u21ExemptEnabled ? selected.Count(r => !r.IsGoalkeeper && !r.IsU21Exempt) : selected.Count(r => !r.IsGoalkeeper));
                    bool isMin = rule.IsMinimum == true;
                    var status = isMin ? (outfield >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (outfield <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    checks.Add(new("OutfieldPlayers", rule.Code, "Outfield Players", status, outfield, limit,
                        outfield.ToString(inv), isMin ? $">= {limit}" : $"<= {limit}",
                        $"{outfield} outfield players"));
                    break;
                }
                case 0x057: // Goalkeepers In Squad (typically minimum, unless IsMinimum == false)
                {
                    bool isMax = rule.IsMinimum == false;
                    var status = isMax ? (gkSelected <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (gkSelected >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    checks.Add(new("Goalkeepers", rule.Code, isMax ? "Max Goalkeepers" : "Min Goalkeepers", status, gkSelected, limit,
                        gkSelected.ToString(inv), isMax ? $"<= {limit}" : $">= {limit}",
                        $"{gkSelected} goalkeepers selected"));
                    break;
                }
                case 0x0E6: // Domestic Goalkeepers In Squad
                {
                    int domGk = selected.Count(r => r.IsGoalkeeper && !r.IsForeign);
                    var status = domGk >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("DomesticGoalkeepers", rule.Code, "Min Domestic Goalkeepers", status, domGk, limit,
                        domGk.ToString(inv), $">= {limit}", $"{domGk} domestic GK"));
                    break;
                }
                case 0x028: // Foreign Goalkeepers In Squad
                {
                    int forGk = selected.Count(r => r.IsGoalkeeper && r.IsForeign);
                    var status = forGk <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("ForeignGoalkeepers", rule.Code, "Max Foreign Goalkeepers", status, forGk, limit,
                        forGk.ToString(inv), $"<= {limit}", $"{forGk} foreign GK"));
                    break;
                }
                case 0x012: // Non-EU Players In Squad
                case 0x110: // Non-EU Players In Squad (Not Including U23 Players)
                {
                    int counted = rule.Code == 0x110 ? selected.Count(r => r.IsNonEu && r.Age is null or > 23) : nonEuSelected;
                    bool isMin = rule.IsMinimum == true;
                    var status = isMin ? (counted >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (counted <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    checks.Add(new($"NonEu_{rule.Code:X}", rule.Code,
                        rule.Code == 0x110 ? "Max Non-EU (Over-23)" : "Max Non-EU Players",
                        status, counted, limit, counted.ToString(inv),
                        isMin ? $">= {limit}" : $"<= {limit}",
                        $"{counted} Non-EU selected"));
                    break;
                }
                case 0x015: // Foreign Players In Squad
                {
                    bool isMin = rule.IsMinimum == true;
                    var status = isMin ? (foreignSelected >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (foreignSelected <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    checks.Add(new("ForeignPlayers", rule.Code, "Max Foreign Players", status, foreignSelected, limit,
                        foreignSelected.ToString(inv), isMin ? $">= {limit}" : $"<= {limit}",
                        $"{foreignSelected} foreign selected"));
                    break;
                }
                case 0x135: // Foreign Over-21 Players in Squad
                {
                    int count = selected.Count(r => r.IsForeign && r.Age is null or > 21);
                    var status = count <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("ForeignO21", rule.Code, "Max Foreign O21 Players", status, count, limit,
                        count.ToString(inv), $"<= {limit}", $"{count} foreign O21"));
                    break;
                }
                case 0x07F: // Foreign U21 Players in Squad
                {
                    int count = selected.Count(r => r.IsForeign && r.Age is <= 21);
                    var status = count <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("ForeignU21", rule.Code, "Max Foreign U21 Players", status, count, limit,
                        count.ToString(inv), $"<= {limit}", $"{count} foreign U21"));
                    break;
                }
                case 0x0D4: // Same Nation Players In Squad
                {
                    int count = selected.Count(r => !r.IsForeign);
                    var status = count >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("DomesticPlayers", rule.Code, "Min Domestic Players", status, count, limit,
                        count.ToString(inv), $">= {limit}", $"{count} domestic selected"));
                    break;
                }
                case 0x00B: // Homegrown Players From Club (3 Years Between 15 and 21) - Ignore Loans
                case 0x026: // Homegrown Players From Club (3 Years Between 15 and 21)
                case 0x091: // Homegrown Players From Club (3 Years Between 0 and 21)
                case 0x161: // Domestic Homegrown Players From Club (4 Years Between 12 and 21)
                {
                    bool isMax = rule.IsMinimum == false;
                    var status = isMax ? (hgcSelected <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (hgcSelected >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    string estTag = hasEstimatedHg ? " (est. from Joined/Age + overrides)" : "";
                    checks.Add(new($"HGC_{rule.Code:X}", rule.Code, "Homegrown at Club (HGC)", status, hgcSelected, limit,
                        hgcSelected.ToString(inv), isMax ? $"<= {limit}" : $">= {limit}",
                        $"{hgcSelected} HGC{estTag}"));
                    break;
                }
                case 0x027: // Homegrown Players From Nation (3 Years Between 15 and 21)
                case 0x092: // Homegrown Players From Nation (3 Years Between 0 and 21)
                case 0x0EF: // Homegrown Players From Nation (3 Years Between 0 and 23)
                case 0x0FD: // Homegrown Players From Club or Nation (3 Years Between 0 and 21)
                case 0x102: // Homegrown Players From Club or Nation (3 Years Between 15 and 21)
                {
                    bool isMax = rule.IsMinimum == false;
                    var status = isMax ? (hgnSelected <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (hgnSelected >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    string estTag = hasEstimatedHg ? " (est. from Joined/Age + overrides)" : "";
                    checks.Add(new($"HGN_{rule.Code:X}", rule.Code, "Homegrown in Nation (HGN)", status, hgnSelected, limit,
                        hgnSelected.ToString(inv), isMax ? $"<= {limit}" : $">= {limit}",
                        $"{hgnSelected} HGN{estTag}"));
                    break;
                }
                case 0x067: // Non Homegrown Players In Squad
                {
                    int nonHg = selected.Count(r => !r.IsHgn);
                    var status = nonHg <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("NonHgn", rule.Code, "Max Non-Homegrown Players", status, nonHg, limit,
                        nonHg.ToString(inv), $"<= {limit}", $"{nonHg} non-HGN"));
                    break;
                }
                case 0x000: // Annual Wage
                case 0x046: // Annual Wage Except Marquees
                case 0x06E: // Annual Wage (MLS Capped)
                {
                    var status = totalAnnualWage > limit
                        ? ComplianceStatus.Fail
                        : limit > 0 && totalAnnualWage >= (long)(limit * 0.90)
                            ? ComplianceStatus.Warning
                            : ComplianceStatus.Pass;
                    checks.Add(new($"SalaryCap_{rule.Code:X}", rule.Code, "Annual Salary Cap", status, totalAnnualWage, limit,
                        $"{totalAnnualWage.ToString("N0", inv)}/yr ({totalWeeklyWage.ToString("N0", inv)}/wk)",
                        $"<= {limit.ToString("N0", inv)}/yr",
                        totalAnnualWage > limit ? $"Over cap by {(totalAnnualWage - limit).ToString("N0", inv)}/yr" : "Within salary cap"));
                    break;
                }
                case 0x05D: // Annual Wage Of Foreign Players In Squad
                {
                    long foreignAnnual = selected.Where(r => r.IsForeign).Sum(r => r.AnnualWage);
                    var status = foreignAnnual > limit
                        ? ComplianceStatus.Fail
                        : limit > 0 && foreignAnnual >= (long)(limit * 0.90)
                            ? ComplianceStatus.Warning
                            : ComplianceStatus.Pass;
                    checks.Add(new("ForeignSalaryCap", rule.Code, "Foreign Annual Salary Cap", status, foreignAnnual, limit,
                        $"{foreignAnnual.ToString("N0", inv)}/yr", $"<= {limit.ToString("N0", inv)}/yr",
                        $"Foreign wages {foreignAnnual.ToString("N0", inv)}/yr"));
                    break;
                }
                case 0x00D: // Loan Players In Squad
                {
                    var status = loanSelected <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail;
                    checks.Add(new("MaxLoans", rule.Code, "Max Loan Players", status, loanSelected, limit,
                        loanSelected.ToString(inv), $"<= {limit}", $"{loanSelected} loan players"));
                    break;
                }
                case 0x08C: // U21 Players In Squad
                {
                    int u21Count = selected.Count(r => r.Age is <= 21);
                    bool isMin = rule.IsMinimum != false;
                    var status = isMin ? (u21Count >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (u21Count <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    checks.Add(new("U21InSquad", rule.Code, "U21 Players In Squad", status, u21Count, limit,
                        u21Count.ToString(inv), isMin ? $">= {limit}" : $"<= {limit}", $"{u21Count} U21 players"));
                    break;
                }
                case 0x074: // O21 Players In Squad
                {
                    int o21Count = selected.Count(r => r.Age is > 21);
                    bool isMin = rule.IsMinimum == true;
                    var status = isMin ? (o21Count >= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail)
                                       : (o21Count <= limit ? ComplianceStatus.Pass : ComplianceStatus.Fail);
                    checks.Add(new("O21InSquad", rule.Code, "Over-21 Players In Squad", status, o21Count, limit,
                        o21Count.ToString(inv), isMin ? $">= {limit}" : $"<= {limit}", $"{o21Count} O21 players"));
                    break;
                }
                default:
                {
                    string ruleName = CompetitionRuleNames.Name(rule.Code) ?? $"Rule 0x{rule.Code:X3}";
                    string dir = rule.IsMinimum == true ? ">= " : rule.IsMinimum == false ? "<= " : "";
                    checks.Add(new($"Rule_{rule.Code:X}", rule.Code, ruleName, ComplianceStatus.Info, 0, limit,
                        "—", $"{dir}{limit}", "Informational rule"));
                    break;
                }
            }
        }

        // Always include summary informational checks if no squad-size/salary rules were present
        if (rules.Count == 0)
        {
            checks.Add(new("SquadSummary", null, "Selected Squad", ComplianceStatus.Info, totalSelected, null,
                totalSelected.ToString(inv), "No rules loaded",
                $"{seniorSelected} senior + {u21ExemptSelected} U21 exempt · {gkSelected} GK · {nonEuSelected} Non-EU"));
        }

        return checks;
    }

    static IReadOnlyList<CompetitionRuleVariant> DeduplicateConceptRules(IReadOnlyList<CompetitionRuleVariant> rules)
    {
        static string? ConceptKey(int code) => code switch
        {
            0x00B or 0x026 or 0x091 or 0x161 => "HGC",
            0x027 or 0x092 or 0x0EF or 0x0FD or 0x102 => "HGN",
            0x000 or 0x046 or 0x06E => "SalaryCap",
            _ => null,
        };

        static int ConceptPriority(CompetitionRuleVariant r) => r.Code switch
        {
            0x026 => 3,
            0x00B => 2,
            0x091 => 1,
            0x027 => 3,
            0x092 => 2,
            0x102 => 1,
            0x000 => 3,
            _ => 0,
        };

        var bestByConcept = new Dictionary<string, CompetitionRuleVariant>(StringComparer.Ordinal);
        foreach (var r in rules)
        {
            if (ConceptKey(r.Code) is not { } key) continue;
            if (!bestByConcept.TryGetValue(key, out var existing))
            {
                bestByConcept[key] = r;
                continue;
            }
            bool rPositive = r.Value > 0;
            bool ePositive = existing.Value > 0;
            if ((rPositive && !ePositive) || (rPositive == ePositive && ConceptPriority(r) > ConceptPriority(existing)))
                bestByConcept[key] = r;
        }

        var result = new List<CompetitionRuleVariant>(rules.Count);
        var emittedConcepts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in rules)
        {
            if (ConceptKey(r.Code) is { } key)
            {
                if (emittedConcepts.Add(key))
                    result.Add(bestByConcept[key]);
            }
            else
            {
                result.Add(r);
            }
        }
        return result;
    }

    static bool IsGoalkeeper(PlayerRecord player)
    {
        if (player.Position(PlayerPosition.Goalkeeper) >= 15) return true;
        int bestPos = 0;
        foreach (var pos in Enum.GetValues<PlayerPosition>())
            bestPos = Math.Max(bestPos, player.Position(pos));
        return bestPos > 0 && player.Position(PlayerPosition.Goalkeeper) == bestPos;
    }

    static bool ResolveIsForeign(PlayerRecord player, PlayerComplianceMetadata? meta, SquadComplianceOptions options)
    {
        if (meta?.IsForeign is { } explicitForeign) return explicitForeign;
        if (player.Nationality is not { } nat) return false;

        bool MatchesHome(ulong addr, int? id, string? name)
        {
            if (options.HomeNationAddress is { } ha && ha != 0 && addr != 0) return addr == ha;
            if (options.HomeNationId is { } hi && id is { } pid) return pid == hi;
            if (!string.IsNullOrEmpty(options.HomeNationName) && !string.IsNullOrEmpty(name))
                return string.Equals(name, options.HomeNationName, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        bool hasHome = (options.HomeNationAddress is > 0) || options.HomeNationId.HasValue || !string.IsNullOrEmpty(options.HomeNationName);
        if (!hasHome) return false;

        if (MatchesHome(nat.Address, nat.Id, nat.DisplayName)) return false;
        if (meta?.SecondaryNationAddresses is { Count: > 0 } secAddrs && options.HomeNationAddress is { } homeA && secAddrs.Contains(homeA))
            return false;
        if (meta?.SecondaryNationIds is { Count: > 0 } secIds && options.HomeNationId is { } homeI && secIds.Contains(homeI))
            return false;

        return true;
    }

    static bool ResolveIsNonEu(PlayerRecord player, PlayerComplianceMetadata? meta, SquadComplianceOptions options, bool isForeign)
    {
        if (meta?.IsNonEu is { } explicitNonEu) return explicitNonEu;
        if (player.TreatedAsNonEuInItaly == 1) return true;
        if (!isForeign) return false;

        bool hasEuInfo = (options.EuNationAddresses is { Count: > 0 }) || (options.EuNationIds is { Count: > 0 });
        if (!hasEuInfo) return false;

        if (player.Nationality is { } nat)
        {
            if (options.EuNationAddresses is { } addrs && nat.Address != 0 && addrs.Contains(nat.Address)) return false;
            if (options.EuNationIds is { } ids && nat.Id is { } pid && ids.Contains(pid)) return false;
        }
        if (meta?.SecondaryNationAddresses is { Count: > 0 } secAddrs && options.EuNationAddresses is { } euAddrs && secAddrs.Any(euAddrs.Contains))
            return false;
        if (meta?.SecondaryNationIds is { Count: > 0 } secIds && options.EuNationIds is { } euIds && secIds.Any(euIds.Contains))
            return false;

        return true;
    }

    static (bool IsHgc, HomegrownStatusSource Source) ResolveHgc(
        PlayerRecord player,
        PlayerComplianceMetadata? meta,
        SquadComplianceOptions options,
        DateOnly referenceDate)
    {
        if (options.ManualHgcOverrides?.TryGetValue(player.Address, out bool dictOverride) == true)
            return (dictOverride, HomegrownStatusSource.ManualOverride);
        if (meta?.ManualHgcOverride is { } metaOverride)
            return (metaOverride, HomegrownStatusSource.ManualOverride);
        if (meta?.TrainedAtClubRelation == true)
            return (true, HomegrownStatusSource.RelationVerified);

        bool estimated = EstimateTrainedAtClub(player, referenceDate);
        return (estimated, estimated ? HomegrownStatusSource.EstimatedFromContractAndAge : HomegrownStatusSource.None);
    }

    static (bool IsHgn, HomegrownStatusSource Source) ResolveHgn(
        PlayerRecord player,
        PlayerComplianceMetadata? meta,
        SquadComplianceOptions options,
        bool isHgc,
        HomegrownStatusSource hgcSource)
    {
        if (options.ManualHgnOverrides?.TryGetValue(player.Address, out bool dictOverride) == true)
            return (dictOverride, HomegrownStatusSource.ManualOverride);
        if (meta?.ManualHgnOverride is { } metaOverride)
            return (metaOverride, HomegrownStatusSource.ManualOverride);
        if (meta?.TrainedAtNationRelation == true)
            return (true, HomegrownStatusSource.RelationVerified);
        if (isHgc)
            return (true, hgcSource);

        return (false, HomegrownStatusSource.None);
    }

    /// <summary>
    /// Estimates 3-year club-trained status (ages 15–21) from Contract.Joined and DateOfBirth,
    /// because FM27 stores no standalone raw HGC bit on the player object.
    /// </summary>
    public static bool EstimateTrainedAtClub(PlayerRecord player, DateOnly referenceDate)
    {
        if (player.DateOfBirth is not { } dob || player.Contract?.Joined is not { } joined) return false;
        if (joined > referenceDate) return false;

        var windowStart = dob.AddYears(15);
        var windowEnd = dob.AddYears(22);
        var start = joined > windowStart ? joined : windowStart;
        var end = referenceDate < windowEnd ? referenceDate : windowEnd;
        return end.DayNumber - start.DayNumber >= DefaultMinimumHomegrownDays;
    }
}
