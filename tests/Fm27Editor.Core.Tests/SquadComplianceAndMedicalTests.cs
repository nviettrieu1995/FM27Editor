using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class SquadComplianceAndMedicalTests
{
    static readonly DateOnly RefDate = new(2026, 11, 1);

    static PlayerRecord MakePlayer(
        ulong address,
        string name,
        int age,
        PlayerPosition primaryPos = PlayerPosition.MidfielderCentral,
        int ca = 140,
        int weeklyWage = 20_000,
        DateOnly? joined = null,
        NationInfo? nationality = null,
        long? treatedAsNonEuInItaly = null,
        int injuryProneness = 8,
        int naturalFitness = 14,
        int attributeDisplay = 13)
    {
        var raw = Enumerable.Repeat((byte)(attributeDisplay * 5), 64).ToArray();
        raw[(int)PlayerAttribute.InjuryProneness] = (byte)(injuryProneness * 5);
        raw[(int)PlayerAttribute.NaturalFitness] = (byte)(naturalFitness * 5);

        var positions = Enum.GetValues<PlayerPosition>()
            .Select(p => (byte)(p == primaryPos ? 20 : 1))
            .ToArray();

        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = (int)(address & 0xFFFF),
            FirstName = name,
            LastName = "Test",
            CurrentAbility = (short)ca,
            PotentialAbility = (short)Math.Min(200, ca + 15),
            HomeReputation = 120,
            CurrentReputation = 120,
            WorldReputation = 120,
            Height = 180,
            DateOfBirth = RefDate.AddYears(-age).AddDays(-10),
            GameDate = RefDate,
            Nationality = nationality,
            TreatedAsNonEuInItaly = treatedAsNonEuInItaly,
            Contract = new ContractInfo(address + 0x100, weeklyWage, RefDate.AddYears(3), joined ?? RefDate.AddYears(-2), null),
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = Enumerable.Repeat((byte)12, 8).ToArray(),
        };
    }

    [Fact]
    public void U21ExemptionsAllow24SeniorsPlus3U21Within25ManCap()
    {
        var squad = new List<PlayerRecord>();
        for (int i = 0; i < 24; i++)
            squad.Add(MakePlayer(0x1000UL + (ulong)i, $"Senior{i}", age: 25, primaryPos: i < 2 ? PlayerPosition.Goalkeeper : PlayerPosition.MidfielderCentral));
        for (int i = 0; i < 3; i++)
            squad.Add(MakePlayer(0x2000UL + (ulong)i, $"Youth{i}", age: 20, primaryPos: PlayerPosition.Striker));

        var rules = new List<CompetitionRuleVariant>
        {
            new(0x009, 25, false, ""),
            new(0x057, 2, true, ""),
        };

        var exemptReport = SquadComplianceAnalyzer.Analyze(rules, squad, new SquadComplianceOptions(
            ReferenceDate: RefDate,
            U21ExemptFromMaxSquadSize: true));

        Assert.Equal(ComplianceStatus.Pass, exemptReport.OverallStatus);
        Assert.Equal(27, exemptReport.SelectedCount);
        Assert.Equal(24, exemptReport.SeniorSelectedCount);
        Assert.Equal(3, exemptReport.U21ExemptSelectedCount);
        Assert.Equal(ComplianceStatus.Pass, exemptReport.Checks.Single(c => c.Key == "MaxSquadSize").Status);

        var strictReport = SquadComplianceAnalyzer.Analyze(rules, squad, new SquadComplianceOptions(
            ReferenceDate: RefDate,
            U21ExemptFromMaxSquadSize: false));

        Assert.Equal(ComplianceStatus.Fail, strictReport.OverallStatus);
        Assert.Equal(ComplianceStatus.Fail, strictReport.Checks.Single(c => c.Key == "MaxSquadSize").Status);
    }

    [Fact]
    public void NonEuGoalkeeperAndSalaryCapChecksDetectViolationsAndSelectionChanges()
    {
        var england = new NationInfo(0xA001, "England", "ENG", 765);
        var france = new NationInfo(0xA002, "France", "FRA", 769);
        var brazil = new NationInfo(0xA003, "Brazil", "BRA", 1651);

        var gk1 = MakePlayer(0x101, "GK1", 27, PlayerPosition.Goalkeeper, weeklyWage: 20_000, nationality: england);
        var euMid = MakePlayer(0x102, "FrenchMid", 26, PlayerPosition.MidfielderCentral, weeklyWage: 30_000, nationality: france);
        var nonEu1 = MakePlayer(0x103, "Brazilian1", 25, PlayerPosition.Striker, weeklyWage: 40_000, nationality: brazil);
        var nonEu2 = MakePlayer(0x104, "ItalianFlagNonEu", 24, PlayerPosition.DefenderCentral, weeklyWage: 30_000, nationality: france, treatedAsNonEuInItaly: 1);

        var squad = new[] { gk1, euMid, nonEu1, nonEu2 };
        var rules = new Dictionary<int, int>
        {
            [0x057] = 2,          // Min 2 GK -> fails (1 GK)
            [0x012] = 1,          // Max 1 Non-EU -> fails (2 Non-EU)
            [0x015] = 2,          // Max 2 Foreign -> fails (3 Foreign)
            [0x000] = 5_200_000,  // Annual wage cap 5.2M (100k/wk) -> fails (120k/wk = 6.24M)
        };

        var options = new SquadComplianceOptions(
            ReferenceDate: RefDate,
            HomeNationAddress: england.Address,
            EuNationAddresses: new HashSet<ulong> { england.Address, france.Address });

        var failReport = SquadComplianceAnalyzer.Analyze(rules, squad, options);
        Assert.Equal(ComplianceStatus.Fail, failReport.OverallStatus);
        Assert.Equal(1, failReport.GoalkeeperSelectedCount);
        Assert.Equal(3, failReport.ForeignSelectedCount);
        Assert.Equal(2, failReport.NonEuSelectedCount);
        Assert.Equal(120_000, failReport.TotalWeeklyWage);
        Assert.Equal(6_240_000, failReport.TotalAnnualWage);
        Assert.Equal(ComplianceStatus.Fail, failReport.Checks.Single(c => c.Key == "Goalkeepers").Status);
        Assert.Equal(ComplianceStatus.Fail, failReport.Checks.Single(c => c.Key.StartsWith("NonEu_", StringComparison.Ordinal)).Status);
        Assert.Equal(ComplianceStatus.Fail, failReport.Checks.Single(c => c.Key == "ForeignPlayers").Status);
        Assert.Equal(ComplianceStatus.Fail, failReport.Checks.Single(c => c.Key.StartsWith("SalaryCap_", StringComparison.Ordinal)).Status);

        // Deselect nonEu1 & nonEu2 and add second GK -> Non-EU/Foreign/GK/Salary all pass
        var gk2 = MakePlayer(0x105, "GK2", 29, PlayerPosition.Goalkeeper, weeklyWage: 15_000, nationality: england);
        var selected = new HashSet<ulong> { gk1.Address, gk2.Address, euMid.Address };
        var passReport = SquadComplianceAnalyzer.Analyze(rules, [gk1, gk2, euMid, nonEu1, nonEu2], options with { SelectedAddresses = selected });
        Assert.Equal(ComplianceStatus.Pass, passReport.OverallStatus);
        Assert.Equal(2, passReport.GoalkeeperSelectedCount);
        Assert.Equal(0, passReport.NonEuSelectedCount);
        Assert.Equal(1, passReport.ForeignSelectedCount);
    }

    [Fact]
    public void EstimatedHomegrownManualOverridesAndCitizenshipCountdownWork()
    {
        var england = new NationInfo(0xA001, "England", "ENG", 765);
        var brazil = new NationInfo(0xA003, "Brazil", "BRA", 1651);

        // Joined at age 17 (2019-07-01 for 24yo born 2002-10-22) -> >= 3 yrs between 15 and 21 -> Estimated HGC & HGN
        var academyGrad = MakePlayer(0x201, "AcademyGrad", 24, joined: new DateOnly(2019, 7, 1), nationality: england);
        // Joined at age 24 -> NOT estimated HGC
        var seniorSigning = MakePlayer(0x202, "SeniorSigning", 25, joined: new DateOnly(2025, 7, 1), nationality: brazil);

        var arrival = SquadComplianceAnalyzer.DecodeArrivedInCountry(20231101);
        Assert.Equal(new DateOnly(2023, 11, 1), arrival);

        var metadata = new Dictionary<ulong, PlayerComplianceMetadata>
        {
            [seniorSigning.Address] = new PlayerComplianceMetadata(ArrivedInCountry: arrival),
        };

        var rules = new List<CompetitionRuleVariant>
        {
            new(0x026, 2, true, ""), // Min 2 HGC
            new(0x027, 2, true, ""), // Min 2 HGN
        };

        var reportBefore = SquadComplianceAnalyzer.Analyze(rules, [academyGrad, seniorSigning], new SquadComplianceOptions(
            ReferenceDate: RefDate,
            HomeNationAddress: england.Address,
            PlayerMetadata: metadata,
            YearsToGainNationality: 5));

        Assert.True(reportBefore.HasEstimatedHomegrown);
        Assert.Equal(1, reportBefore.HgcSelectedCount);
        Assert.Equal(1, reportBefore.HgnSelectedCount);
        Assert.Equal(ComplianceStatus.Fail, reportBefore.OverallStatus);

        var gradRow = reportBefore.Players.Single(p => p.Player.Address == academyGrad.Address);
        Assert.True(gradRow.IsHgc);
        Assert.Equal(HomegrownStatusSource.EstimatedFromContractAndAge, gradRow.HgcSource);

        var foreignRow = reportBefore.Players.Single(p => p.Player.Address == seniorSigning.Address);
        Assert.Equal(new DateOnly(2028, 11, 1), foreignRow.CitizenshipEligibleDate);
        Assert.Equal(new DateOnly(2028, 11, 1).DayNumber - RefDate.DayNumber, foreignRow.DaysToCitizenship);

        // Manual override turns SeniorSigning into HGC + HGN -> both rules pass
        var reportAfter = SquadComplianceAnalyzer.Analyze(rules, [academyGrad, seniorSigning], new SquadComplianceOptions(
            ReferenceDate: RefDate,
            HomeNationAddress: england.Address,
            PlayerMetadata: metadata,
            ManualHgcOverrides: new Dictionary<ulong, bool> { [seniorSigning.Address] = true }));

        Assert.Equal(ComplianceStatus.Pass, reportAfter.OverallStatus);
        Assert.Equal(2, reportAfter.HgcSelectedCount);
        Assert.Equal(2, reportAfter.HgnSelectedCount);
        Assert.Equal(HomegrownStatusSource.ManualOverride, reportAfter.Players.Single(p => p.Player.Address == seniorSigning.Address).HgcSource);
    }

    [Fact]
    public void MedicalAnalyzerComputesPercentagesFatigueTiersReturnDatesAndU21Cover()
    {
        var freshMid = MakePlayer(0x301, "FreshMid", 24, PlayerPosition.MidfielderCentral, ca: 150, injuryProneness: 4, naturalFitness: 17);
        var jadedStriker = MakePlayer(0x302, "InjuredStriker", 27, PlayerPosition.Striker, ca: 165, injuryProneness: 18, naturalFitness: 6);
        var bannedWinger = MakePlayer(0x303, "BannedWinger", 25, PlayerPosition.AttackingMidRight, ca: 145, injuryProneness: 9, naturalFitness: 13);

        var u21SharpStriker = MakePlayer(0x401, "SharpU21ST", 19, PlayerPosition.Striker, ca: 130, attributeDisplay: 15);
        var u21RustyStriker = MakePlayer(0x402, "RustyU21ST", 19, PlayerPosition.Striker, ca: 130, attributeDisplay: 13);
        var u21InjuredStriker = MakePlayer(0x403, "InjuredU21ST", 19, PlayerPosition.Striker, ca: 140, attributeDisplay: 16);

        var injury = new PlayerInjury(0x9001, 12, "hamstring strain", new DateOnly(2026, 10, 25), MinimumDays: 14, ExtraDays: 7);
        var ban = new PlayerBan(0x9002, 11, 10, new DateOnly(2026, 10, 29), Days: -1, Points: 0, Reason: 2, Matches: 3, MatchesFulfilled: 1);

        var firstTeam = new[]
        {
            new PlayerMedicalInput(freshMid, Condition: 9500, MatchSharpness: 9000, Jadedness: 0, Morale: 18),
            new PlayerMedicalInput(jadedStriker, Condition: 6800, MatchSharpness: 7000, Jadedness: 600, Morale: 12, Injuries: [injury]),
            new PlayerMedicalInput(bannedWinger, Condition: 9200, MatchSharpness: 8800, Jadedness: 100, Morale: 15, Bans: [ban]),
        };

        var reserves = new[]
        {
            new PlayerMedicalInput(u21SharpStriker, Condition: 9800, MatchSharpness: 9500, Jadedness: 0, Morale: 16),
            new PlayerMedicalInput(u21RustyStriker, Condition: 7000, MatchSharpness: 6000, Jadedness: 150, Morale: 13),
            new PlayerMedicalInput(u21InjuredStriker, Condition: 6500, MatchSharpness: 6500, Jadedness: 100, Morale: 12, Injuries: [injury]),
        };

        var report = ClubMedicalAnalyzer.Analyze(firstTeam, reserves, RefDate, TacticalStyle.Balanced);

        Assert.Equal(3, report.FirstTeamCount);
        Assert.Equal(1, report.AvailableCount);
        Assert.Equal(1, report.InjuredCount);
        Assert.Equal(1, report.SuspendedCount);
        Assert.Equal(1, report.HighRiskCount);

        var freshSummary = report.FirstTeam.Single(p => p.Player.Address == freshMid.Address);
        Assert.Equal(95.0, freshSummary.ConditionPct!.Value, 2);
        Assert.Equal(90.0, freshSummary.SharpnessPct!.Value, 2);
        Assert.Equal(MedicalRiskTier.Low, freshSummary.RiskTier);
        Assert.Equal(PlayerAvailabilityState.Available, freshSummary.Availability);

        var strikerSummary = report.FirstTeam.Single(p => p.Player.Address == jadedStriker.Address);
        Assert.Equal(MedicalRiskTier.Critical, strikerSummary.RiskTier);
        Assert.Equal(PlayerAvailabilityState.Injured, strikerSummary.Availability);
        Assert.Equal(new DateOnly(2026, 11, 15), strikerSummary.ExpectedReturnDate); // Oct 25 + 21 days
        Assert.Equal(14, strikerSummary.DaysUntilReturn);

        // Cover ranking: SharpU21ST beats RustyU21ST, and InjuredU21ST is excluded
        Assert.Equal(2, strikerSummary.SuggestedCover.Count);
        Assert.Equal(u21SharpStriker.Address, strikerSummary.SuggestedCover[0].Player.Address);
        Assert.Equal(u21RustyStriker.Address, strikerSummary.SuggestedCover[1].Player.Address);
        Assert.DoesNotContain(strikerSummary.SuggestedCover, c => c.Player.Address == u21InjuredStriker.Address);

        var wingerSummary = report.FirstTeam.Single(p => p.Player.Address == bannedWinger.Address);
        Assert.Equal(PlayerAvailabilityState.Suspended, wingerSummary.Availability);
        Assert.Equal(2, wingerSummary.BanMatchesRemaining);
    }

    [Fact]
    public void U21BoundaryRespectsU21MaxAgeAndForeignU21RulesWhenExemptionDisabled()
    {
        var england = new NationInfo(0xA001, "England", "ENG", 765);
        var brazil = new NationInfo(0xA003, "Brazil", "BRA", 1651);

        var p21 = MakePlayer(0x501, "Age21", 21, nationality: brazil);
        var p22 = MakePlayer(0x502, "Age22", 22, nationality: brazil);
        var p23 = MakePlayer(0x503, "Age23", 23, nationality: england);

        var rules = new List<CompetitionRuleVariant>
        {
            new(0x009, 1, false, ""), // Max Squad Size = 1
            new(0x07F, 1, false, ""), // Max Foreign U21 = 1
            new(0x135, 1, false, ""), // Max Foreign O21 = 1
        };

        var report21 = SquadComplianceAnalyzer.Analyze(rules, [p21, p22, p23], new SquadComplianceOptions(
            ReferenceDate: RefDate,
            HomeNationAddress: england.Address,
            U21ExemptFromMaxSquadSize: true,
            U21MaxAge: 21));

        Assert.True(report21.Players.Single(r => r.Player.Address == p21.Address).IsU21Exempt);
        Assert.False(report21.Players.Single(r => r.Player.Address == p22.Address).IsU21Exempt);
        Assert.Equal(1, report21.U21ExemptSelectedCount);
        Assert.Equal(2, report21.SeniorSelectedCount);
        Assert.Equal(ComplianceStatus.Pass, report21.Checks.Single(c => c.Key == "ForeignU21").Status);
        Assert.Equal(ComplianceStatus.Pass, report21.Checks.Single(c => c.Key == "ForeignO21").Status);

        // When U21MaxAge is raised to 22, Age22 must also be U21 exempt
        var report22 = SquadComplianceAnalyzer.Analyze(rules, [p21, p22, p23], new SquadComplianceOptions(
            ReferenceDate: RefDate,
            HomeNationAddress: england.Address,
            U21ExemptFromMaxSquadSize: true,
            U21MaxAge: 22));

        Assert.True(report22.Players.Single(r => r.Player.Address == p22.Address).IsU21Exempt);
        Assert.Equal(2, report22.U21ExemptSelectedCount);
        Assert.Equal(1, report22.SeniorSelectedCount);
        Assert.Equal(ComplianceStatus.Pass, report22.Checks.Single(c => c.Key == "MaxSquadSize").Status);

        // Disabling U21 exemption from MaxSquadSize must NOT cause ForeignU21/ForeignO21 to misclassify p21
        var noExempt = SquadComplianceAnalyzer.Analyze(rules, [p21, p22], new SquadComplianceOptions(
            ReferenceDate: RefDate,
            HomeNationAddress: england.Address,
            U21ExemptFromMaxSquadSize: false));

        Assert.Equal(1L, noExempt.Checks.Single(c => c.Key == "ForeignU21").ActualValue);
        Assert.Equal(1L, noExempt.Checks.Single(c => c.Key == "ForeignO21").ActualValue);
    }

    [Fact]
    public void DuplicatePlayersAndDuplicateHgcHgnRuleCodesAreNotDoubleCounted()
    {
        var england = new NationInfo(0xA001, "England", "ENG", 765);
        var academy = MakePlayer(0x601, "Academy", 24, joined: new DateOnly(2019, 7, 1), nationality: england, weeklyWage: 25_000);
        var other = MakePlayer(0x602, "Other", 26, joined: new DateOnly(2025, 7, 1), nationality: england, weeklyWage: 15_000);

        // Multiple HGC codes (0x00B, 0x026, 0x091) and multiple HGN codes (0x027, 0x092, 0x102)
        var rules = new List<CompetitionRuleVariant>
        {
            new(0x00B, 2, true, ""),
            new(0x026, 2, true, ""),
            new(0x091, 2, true, ""),
            new(0x027, 2, true, ""),
            new(0x092, 2, true, ""),
            new(0x102, 2, true, ""),
        };

        // Pass duplicate player record in squad
        var report = SquadComplianceAnalyzer.Analyze(rules, [academy, academy, other], new SquadComplianceOptions(
            ReferenceDate: RefDate,
            HomeNationAddress: england.Address));

        Assert.Equal(2, report.TotalSquadCount);
        Assert.Equal(2, report.SelectedCount);
        Assert.Equal(1, report.HgcSelectedCount);
        Assert.Equal(1, report.HgnSelectedCount);
        Assert.Equal(40_000, report.TotalWeeklyWage);

        Assert.Single(report.Checks, c => c.Key.StartsWith("HGC_", StringComparison.Ordinal));
        Assert.Single(report.Checks, c => c.Key.StartsWith("HGN_", StringComparison.Ordinal));
    }

    [Fact]
    public void MedicalAnalyzerGuardsSentinelMinMaxAndOverflowDatesInAddDays()
    {
        var player = MakePlayer(0x701, "SentinelGuy", 26);
        var injuries = new[]
        {
            new PlayerInjury(0x9101, 1, "max date", DateOnly.MaxValue, MinimumDays: 30, ExtraDays: 10),
            new PlayerInjury(0x9102, 2, "min date", DateOnly.MinValue, MinimumDays: 14, ExtraDays: 7),
            new PlayerInjury(0x9103, 3, "fm none", new DateOnly(1900, 1, 1), MinimumDays: 14, ExtraDays: 7),
            new PlayerInjury(0x9104, 4, "huge days", new DateOnly(2026, 10, 1), MinimumDays: int.MaxValue, ExtraDays: int.MaxValue),
        };
        var bans = new[]
        {
            new PlayerBan(0x9201, 1, 10, DateOnly.MaxValue, Days: 30, Points: 0, Reason: 2, Matches: -1, MatchesFulfilled: 0),
            new PlayerBan(0x9202, 2, 10, new DateOnly(1900, 1, 1), Days: 14, Points: 0, Reason: 2, Matches: -1, MatchesFulfilled: 0),
        };

        var input = new PlayerMedicalInput(player, Condition: 9000, MatchSharpness: 8500, Jadedness: 0, Morale: 15, Injuries: injuries, Bans: bans);
        var report = ClubMedicalAnalyzer.Analyze([input], null, RefDate, TacticalStyle.Balanced);

        var summary = Assert.Single(report.FirstTeam);
        Assert.True(summary.IsInjured);
        Assert.True(summary.IsBanned);
        Assert.Null(summary.ExpectedReturnDate);
        Assert.All(summary.Injuries, i =>
        {
            Assert.Null(i.MinReturnDate);
            Assert.Null(i.EstimatedReturnDate);
        });
        Assert.All(summary.Bans, b => Assert.Null(b.BanEndDate));
    }
}
