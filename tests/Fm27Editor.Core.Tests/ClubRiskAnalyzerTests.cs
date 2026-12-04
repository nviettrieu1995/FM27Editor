using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class ClubRiskAnalyzerTests
{
    static readonly DateOnly Today = new(2026, 12, 3);
    static readonly ClubInfo OurClub = new(0x9000, "Test FC", "Test FC", Gender.Men);
    static readonly ClubInfo SellerClub = new(0x9100, "Seller United", "Seller Utd", Gender.Men);

    static PlayerRecord MakePlayer(
        int id,
        string name,
        short ca = 140,
        short pa = 155,
        int wage = 25_000,
        DateOnly? expires = null,
        long? askingPrice = 10_000_000)
    {
        var raw = Enumerable.Repeat((byte)65, 64).ToArray();
        var positions = Enumerable.Repeat((byte)1, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)PlayerPosition.Striker] = 20;

        ulong addr = 0x1000_0000UL + (ulong)id * 0x100;
        var contract = new ContractInfo(addr + 0x40, wage, expires ?? Today.AddYears(3), Today.AddYears(-1), OurClub);

        return new PlayerRecord
        {
            Address = addr,
            VtableRva = 1,
            Id = id,
            FirstName = name,
            LastName = "",
            CommonName = name,
            CurrentAbility = ca,
            PotentialAbility = pa,
            HomeReputation = 120,
            CurrentReputation = 120,
            WorldReputation = 120,
            Height = 180,
            DateOfBirth = new DateOnly(2000, 1, 15),
            Gender = Gender.Men,
            Contract = contract,
            GameDate = Today,
            AskingPrice = askingPrice,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = new byte[8],
        };
    }

    static ContractDetails MakeContractDetails(
        PlayerRecord player,
        DateOnly? expires = null,
        int? wage = null,
        PlayingTime playingTime = PlayingTime.RegularStarter,
        params ContractTerm[] terms) =>
        new(
            Address: player.Contract!.Address,
            Wage: wage ?? player.Contract.Wage,
            Expires: expires ?? player.Contract.Expires,
            Signed: Today.AddYears(-1),
            Started: Today.AddYears(-1),
            JoinedClub: Today.AddYears(-1),
            Type: ContractType.FullTime,
            LoyaltyBonus: 0,
            SquadNumber: 9,
            PlayingTime: playingTime,
            PreviousPlayingTime: playingTime,
            FuturePlayingTime: PlayingTime.Unset,
            FuturePlayingTimeYear: 1900,
            Happiness: 0,
            PlayingTimeHappiness: 0,
            LoanListed: false,
            Terms: terms);

    [Fact]
    public void Analyze_flags_bosman_and_expiring_contracts_only_within_365_days()
    {
        var bosman = MakePlayer(1, "Bosman Player", expires: Today.AddDays(120));
        var expiring = MakePlayer(2, "Expiring Player", expires: Today.AddDays(300));
        var expired = MakePlayer(3, "Expired Player", expires: Today.AddDays(-5));
        var safe = MakePlayer(4, "Long Contract", expires: Today.AddDays(500));

        var report = ClubRiskAnalyzer.Analyze(OurClub.Address, OurClub.DisplayName, Today, [bosman, expiring, expired, safe]);

        var expiryRisks = report.Items.Where(i => i.Category == ClubRiskCategory.ContractExpiry).ToList();
        Assert.Equal(3, expiryRisks.Count);
        Assert.Equal(3, report.Summary.ExpiringContractsCount);
        Assert.Equal(2, report.Summary.BosmanEligibleCount);

        var bosmanItem = expiryRisks.Single(i => i.PlayerId == 1);
        Assert.Equal(RiskSeverity.High, bosmanItem.Severity);
        Assert.Equal(120, bosmanItem.DaysRemaining);

        var expiringItem = expiryRisks.Single(i => i.PlayerId == 2);
        Assert.Equal(RiskSeverity.Medium, expiringItem.Severity);
        Assert.Equal(300, expiringItem.DaysRemaining);

        var expiredItem = expiryRisks.Single(i => i.PlayerId == 3);
        Assert.Equal(RiskSeverity.High, expiredItem.Severity);
        Assert.Equal(-5, expiredItem.DaysRemaining);
    }

    [Fact]
    public void Analyze_flags_overdue_and_imminent_promises_within_60_days()
    {
        var player = MakePlayer(10, "Promise Player");
        var overdue = new PromiseRecord(0x5000, 1, 0x6000, 0x7000, OurClub.Address, 0x8000, Today.AddMonths(-3), Today.AddDays(-7), -1, -1, "");
        var imminentHigh = new PromiseRecord(0x5008, 2, 0x6000, 0x7000, OurClub.Address, 0x8000, Today.AddMonths(-2), Today.AddDays(10), -1, -1, "");
        var imminentMed = new PromiseRecord(0x5010, 42, 0x6000, 0x7000, OurClub.Address, 0x8000, Today.AddMonths(-1), Today.AddDays(45), -1, -1, "");
        var distant = new PromiseRecord(0x5018, 3, 0x6000, 0x7000, OurClub.Address, 0x8000, Today, Today.AddDays(120), -1, -1, "");

        var inputs = new Dictionary<ulong, PlayerRiskInput>
        {
            [player.Address] = new(Promises: [overdue, imminentHigh, imminentMed, distant]),
        };

        var report = ClubRiskAnalyzer.Analyze(OurClub.Address, OurClub.DisplayName, Today, [player], inputs);
        var promiseRisks = report.Items.Where(i => i.Category == ClubRiskCategory.Promise).ToList();

        Assert.Equal(3, promiseRisks.Count);
        Assert.Equal(RiskSeverity.High, promiseRisks.Single(i => i.Promise == overdue).Severity);
        Assert.Equal(-7, promiseRisks.Single(i => i.Promise == overdue).DaysRemaining);
        Assert.Equal(RiskSeverity.High, promiseRisks.Single(i => i.Promise == imminentHigh).Severity);
        Assert.Equal(RiskSeverity.Medium, promiseRisks.Single(i => i.Promise == imminentMed).Severity);
        Assert.DoesNotContain(promiseRisks, i => i.Promise == distant);
    }

    [Fact]
    public void Analyze_flags_active_unhappiness_and_ignores_ended_motives()
    {
        var player = MakePlayer(20, "Unhappy Star");
        var askedToLeave = new PlayerUnhappiness(0, Today.AddDays(-20), null, -1, -1, 600, 5);
        var concerned = new PlayerUnhappiness(1, Today.AddDays(-10), Today.AddDays(30), -1, -1, 802, 1);
        var endedToday = new PlayerUnhappiness(2, Today.AddDays(-40), Today, -1, -1, 600, 5);
        var endedEarlier = new PlayerUnhappiness(3, Today.AddDays(-60), Today.AddDays(-5), -1, -1, 600, 1);

        var inputs = new Dictionary<ulong, PlayerRiskInput>
        {
            [player.Address] = new(Unhappiness: [askedToLeave, concerned, endedToday, endedEarlier]),
        };

        var report = ClubRiskAnalyzer.Analyze(OurClub.Address, OurClub.DisplayName, Today, [player], inputs);
        var moraleRisks = report.Items.Where(i => i.Category == ClubRiskCategory.Unhappiness).ToList();

        Assert.Equal(2, moraleRisks.Count);
        Assert.Equal(2, report.Summary.ActivePromisesAndMoraleCount);
        Assert.Equal(RiskSeverity.High, moraleRisks.Single(i => i.Unhappiness == askedToLeave).Severity);
        Assert.Equal(RiskSeverity.Medium, moraleRisks.Single(i => i.Unhappiness == concerned).Severity);
    }

    [Fact]
    public void Analyze_flags_low_release_clauses_and_steep_wage_rises()
    {
        var p1 = MakePlayer(30, "Underpriced Clause", askingPrice: 20_000_000);
        var p2 = MakePlayer(31, "Borderline Clause", askingPrice: 20_000_000);
        var p3 = MakePlayer(32, "Safe Clause", askingPrice: 20_000_000);

        var inputs = new Dictionary<ulong, PlayerRiskInput>
        {
            [p1.Address] = new(Contract: MakeContractDetails(p1, terms:
            [
                new ContractTerm(0, 18_000_000, -1, 0), // <= AskingPrice => High
                new ContractTerm(1, 25, -1, 3),         // 25% yearly wage rise => High
            ])),
            [p2.Address] = new(Contract: MakeContractDetails(p2, terms:
            [
                new ContractTerm(0, 21_500_000, -1, 0), // <= AskingPrice * 1.1 (22M) => Medium
                new ContractTerm(1, 30, -1, 4),         // 30% promotion wage rise => Medium
            ])),
            [p3.Address] = new(Contract: MakeContractDetails(p3, terms:
            [
                new ContractTerm(0, 60_000_000, -1, 0), // Safe
                new ContractTerm(1, 5, -1, 3),          // Normal 5% rise
            ])),
        };

        var report = ClubRiskAnalyzer.Analyze(OurClub.Address, OurClub.DisplayName, Today, [p1, p2, p3], inputs);
        var clauseRisks = report.Items.Where(i => i.Category == ClubRiskCategory.ContractClause).ToList();

        Assert.Equal(4, clauseRisks.Count);
        Assert.Equal(4, report.Summary.ContractClauseRisksCount);
        Assert.Equal(RiskSeverity.High, clauseRisks.Single(i => i.PlayerId == 30 && i.ContractTerm?.Type == 0).Severity);
        Assert.Equal(RiskSeverity.High, clauseRisks.Single(i => i.PlayerId == 30 && i.ContractTerm?.Type == 3).Severity);
        Assert.Equal(RiskSeverity.Medium, clauseRisks.Single(i => i.PlayerId == 31 && i.ContractTerm?.Type == 0).Severity);
        Assert.Equal(RiskSeverity.Medium, clauseRisks.Single(i => i.PlayerId == 31 && i.ContractTerm?.Type == 4).Severity);
        Assert.DoesNotContain(clauseRisks, i => i.PlayerId == 32);
    }

    [Fact]
    public void Analyze_flags_planned_retirements_and_high_wage_per_ca()
    {
        var keyVeteran = MakePlayer(40, "Key Veteran", ca: 145, wage: 40_000);
        var backupVeteran = MakePlayer(41, "Backup Veteran", ca: 105, wage: 10_000);
        var overpaidPlayer = MakePlayer(42, "Overpaid Fringe", ca: 110, wage: 240_000);
        var efficientPlayer = MakePlayer(43, "Value Starter", ca: 155, wage: 30_000);

        var inputs = new Dictionary<ulong, PlayerRiskInput>
        {
            [keyVeteran.Address] = new(Contract: MakeContractDetails(keyVeteran, playingTime: PlayingTime.ImportantPlayer), RetirementPlanned: true),
            [backupVeteran.Address] = new(Contract: MakeContractDetails(backupVeteran, playingTime: PlayingTime.EmergencyBackup), RetirementPlanned: true),
            [overpaidPlayer.Address] = new(Contract: MakeContractDetails(overpaidPlayer, playingTime: PlayingTime.FringePlayer)),
            [efficientPlayer.Address] = new(Contract: MakeContractDetails(efficientPlayer, playingTime: PlayingTime.RegularStarter)),
        };

        var report = ClubRiskAnalyzer.Analyze(OurClub.Address, OurClub.DisplayName, Today, [keyVeteran, backupVeteran, overpaidPlayer, efficientPlayer], inputs);

        var retirements = report.Items.Where(i => i.Category == ClubRiskCategory.Retirement).ToList();
        Assert.Equal(2, retirements.Count);
        Assert.Equal(2, report.Summary.PlannedRetirementsCount);
        Assert.Equal(RiskSeverity.High, retirements.Single(i => i.PlayerId == 40).Severity);
        Assert.Equal(RiskSeverity.Medium, retirements.Single(i => i.PlayerId == 41).Severity);

        var wageRisk = Assert.Single(report.Items, i => i.Category == ClubRiskCategory.WageEfficiency);
        Assert.Equal(42, wageRisk.PlayerId);
        Assert.Equal(RiskSeverity.High, wageRisk.Severity);
        Assert.True(wageRisk.WagePerCa > 2_000);
    }

    [Fact]
    public void Analyze_flags_imminent_appearance_fee_triggers_within_5_appearances()
    {
        var striker = MakePlayer(50, "Imminent Striker");
        var midfielder = MakePlayer(51, "Approaching Mid");
        var farPlayer = MakePlayer(52, "Distant Winger");

        var clauses = new List<TransferClause>
        {
            new(0xA000, TransferClauseKind.AppearanceFee, 50, SellerClub, 2_500_000, null, null, 20, 18, null, null, null)
                { Condition = TransferClauseCondition.LeagueAppearances }, // 2 left => High
            new(0xA008, TransferClauseKind.AppearanceFee, 51, SellerClub, 1_000_000, null, null, 30, 26, null, null, null)
                { Condition = TransferClauseCondition.LeagueAppearances }, // 4 left => Medium
            new(0xA010, TransferClauseKind.AppearanceFee, 52, SellerClub, 3_000_000, null, null, 50, 44, null, null, null)
                { Condition = TransferClauseCondition.LeagueAppearances }, // 6 left => ignored
            new(0xA018, TransferClauseKind.SellOn, 50, SellerClub, null, 20, 5_000_000, null, null, null, null, null),
        };

        var report = ClubRiskAnalyzer.Analyze(
            OurClub.Address,
            OurClub.DisplayName,
            Today,
            [striker, midfielder, farPlayer],
            transferClauses: clauses);

        var triggers = report.Items.Where(i => i.Category == ClubRiskCategory.TransferClauseTrigger).ToList();
        Assert.Equal(2, triggers.Count);
        Assert.Equal(2, report.Summary.ImminentClauseTriggersCount);

        var twoLeft = triggers.Single(i => i.PlayerId == 50);
        Assert.Equal(RiskSeverity.High, twoLeft.Severity);
        Assert.Equal(2, twoLeft.RemainingCount);
        Assert.Equal(2_500_000L, twoLeft.FinancialImpact);
        Assert.Same(striker, twoLeft.Player);

        var fourLeft = triggers.Single(i => i.PlayerId == 51);
        Assert.Equal(RiskSeverity.Medium, fourLeft.Severity);
        Assert.Equal(4, fourLeft.RemainingCount);
        Assert.Same(midfielder, fourLeft.Player);
    }

    [Fact]
    public void Analyze_uses_supplied_date_and_currency_formatters()
    {
        var player = MakePlayer(60, "Formatted Player", ca: 110, wage: 240_000, expires: Today.AddDays(90), askingPrice: 10_000_000);
        var inputs = new Dictionary<ulong, PlayerRiskInput>
        {
            [player.Address] = new(Contract: MakeContractDetails(player, playingTime: PlayingTime.FringePlayer, terms:
            [
                new ContractTerm(0, 8_000_000, -1, 0),
            ])),
        };

        var report = ClubRiskAnalyzer.Analyze(
            OurClub.Address,
            OurClub.DisplayName,
            Today,
            [player],
            inputs,
            formatDate: d => d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture),
            formatCurrency: v => $"EUR {v:N0}");

        var expiry = Assert.Single(report.Items, i => i.Category == ClubRiskCategory.ContractExpiry);
        Assert.Contains("03/03/2027", expiry.Detail);
        Assert.DoesNotContain("2027-03-03", expiry.Detail);

        var clause = Assert.Single(report.Items, i => i.Category == ClubRiskCategory.ContractClause);
        Assert.Contains("EUR 8,000,000", clause.Detail);

        var wage = Assert.Single(report.Items, i => i.Category == ClubRiskCategory.WageEfficiency);
        Assert.Contains("EUR 240,000", wage.Detail);
    }
}
