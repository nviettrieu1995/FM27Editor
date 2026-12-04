using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public sealed class ShortlistAndLeagueEfficiencyTests
{
    static readonly DateOnly Today = new(2026, 12, 3);
    static readonly RoleDefinition StrikerRole = RoleScores.All.Single(r => r.Code == "AF (A)");

    static PlayerRecord MakePlayer(
        ulong address,
        string name,
        short ca = 145,
        short pa = 160,
        int attr = 14,
        int age = 23,
        ClubInfo? club = null,
        int? wage = 30_000,
        long? askingPrice = 12_000_000,
        PlayerPosition pos = PlayerPosition.Striker,
        Action<byte[]>? customizeRaw = null)
    {
        var raw = Enumerable.Repeat((byte)(attr * 5), 64).ToArray();
        customizeRaw?.Invoke(raw);
        var positions = Enumerable.Repeat((byte)1, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)pos] = 20;
        var personality = Enumerable.Repeat((byte)14, Enum.GetValues<PersonalityAttribute>().Length).ToArray();
        var dob = Today.AddYears(-age);
        var contract = club is null && wage is null
            ? null
            : new ContractInfo(address + 0x100, wage ?? 0, Today.AddYears(2), Today.AddYears(-1), club);

        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = (int)(1000 + address),
            FirstName = name,
            LastName = $"#{address}",
            CurrentAbility = ca,
            PotentialAbility = pa,
            Height = 182,
            HomeReputation = 120,
            CurrentReputation = 120,
            WorldReputation = 120,
            DateOfBirth = dob,
            Gender = Gender.Men,
            Contract = contract,
            GameDate = Today,
            AskingPrice = askingPrice,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = personality,
        };
    }

    [Fact]
    public void ShortlistMatrix_CapsAtEightPlayers_RanksRoleFit_AndMarksHeatmapLeaders()
    {
        var club = new ClubInfo(0x5000, "Test FC", "TFC");
        var players = Enumerable.Range(1, 10)
            .Select(i => MakePlayer(
                address: (ulong)i,
                name: $"Striker{i}",
                ca: (short)(130 + i * 3),
                pa: (short)(150 + i * 2),
                attr: Math.Clamp(10 + i, 1, 20),
                age: 19 + i,
                club: club,
                wage: 15_000 + i * 5_000,
                askingPrice: 5_000_000L + i * 2_000_000L))
            .ToList();

        var matrix = ShortlistMatrix.Build(players, PlayerPosition.Striker, StrikerRole, TacticalStyle.HighPress);

        Assert.Equal(10, matrix.InputCount);
        Assert.True(matrix.WasTruncated);
        Assert.Equal(ShortlistMatrix.MaxPlayers, matrix.Players.Count);
        Assert.Equal(PlayerPosition.Striker, matrix.Position);
        Assert.Equal(StrikerRole, matrix.Role);
        Assert.Equal(TacticalStyle.HighPress, matrix.Style);

        // Player #8 (index 7) has highest attributes & CA among the first 8.
        Assert.True(matrix.Players[7].IsBestOverallFit);
        Assert.False(matrix.Players[0].IsBestOverallFit);

        // Higher-is-better row: CA -> player 7 (CA 154) is best, player 0 (CA 133) is worst.
        var caRow = Assert.Single(matrix.Rows, r => r.Key == "CA");
        Assert.True(caRow.HigherIsBetter);
        Assert.Equal(133, caRow.MinValue);
        Assert.Equal(154, caRow.MaxValue);
        Assert.True(caRow.Cells[7].IsBest);
        Assert.Equal(1.0, caRow.Cells[7].NormalizedHeat, 3);
        Assert.True(caRow.Cells[0].IsWorst);
        Assert.Equal(0.0, caRow.Cells[0].NormalizedHeat, 3);

        // Lower-is-better row: Wage -> player 0 (20k) is best, player 7 (55k) is worst.
        var wageRow = Assert.Single(matrix.Rows, r => r.Key == "Wage");
        Assert.False(wageRow.HigherIsBetter);
        Assert.True(wageRow.Cells[0].IsBest);
        Assert.True(wageRow.Cells[7].IsWorst);

        // Primary & Secondary attributes included without duplicates.
        Assert.Equal(StrikerRole.Primary.Distinct().Count(), matrix.PrimaryAttributeRows.Count);
        var primaryKeys = matrix.PrimaryAttributeRows.Select(r => r.Attribute!.Value).ToHashSet();
        Assert.DoesNotContain(matrix.SecondaryAttributeRows, r => primaryKeys.Contains(r.Attribute!.Value));
    }

    [Fact]
    public void ShortlistMatrix_HandlesTiedValuesAndUnderTwoPlayersSafely()
    {
        var p1 = MakePlayer(1, "TwinA", ca: 150, pa: 170, attr: 15, age: 22, wage: 40_000, askingPrice: 10_000_000);
        var p2 = MakePlayer(2, "TwinB", ca: 150, pa: 170, attr: 15, age: 22, wage: 40_000, askingPrice: 10_000_000);

        var tied = ShortlistMatrix.Build([p1, p2], PlayerPosition.Striker, StrikerRole, TacticalStyle.Balanced);
        Assert.Equal(2, tied.Players.Count);
        Assert.All(tied.Players, c => Assert.False(c.IsBestOverallFit));
        var caRow = Assert.Single(tied.Rows, r => r.Key == "CA");
        Assert.All(caRow.Cells, cell =>
        {
            Assert.False(cell.IsBest);
            Assert.False(cell.IsWorst);
            Assert.Equal(0.5, cell.NormalizedHeat, 3);
        });

        var empty = ShortlistMatrix.Build([]);
        Assert.Empty(empty.Players);
        Assert.Empty(empty.Rows);
        Assert.False(empty.WasTruncated);

        var single = ShortlistMatrix.Build([p1]);
        Assert.Single(single.Players);
        Assert.NotEmpty(single.Rows);
        Assert.False(single.Players[0].IsBestOverallFit);
    }

    [Fact]
    public void LeagueEfficiencyAnalyzer_RanksPointsPerWage_AndFlagsOverAndUnderperformers()
    {
        var bigSpender = new ClubInfo(0x1000, "Rich FC", "RFC");
        var moneyball = new ClubInfo(0x2000, "Smart Town", "SMT");
        var midClub = new ClubInfo(0x3000, "Steady Utd", "STU");
        var zeroWageClub = new ClubInfo(0x4000, "Unknown Wage FC", "UWF");

        // League table: Smart Town 1st (60 pts, 50k wage), Steady Utd 2nd (45 pts, 100k), Rich FC 3rd (40 pts, 400k), ZeroWage 4th (20 pts, 0 wage)
        var standings = new CompetitionStanding[]
        {
            new(1, 0xA1, 0xB1, moneyball.Address, 101, 55, 20, 60, 28, 18, 6, 4),
            new(2, 0xA2, 0xB2, midClub.Address, 102, 42, 30, 45, 28, 13, 6, 9),
            new(3, 0xA3, 0xB3, bigSpender.Address, 103, 44, 34, 40, 28, 11, 7, 10),
            new(4, 0xA4, 0xB4, zeroWageClub.Address, 104, 22, 48, 20, 28, 5, 5, 18),
        };

        var metrics = new Dictionary<ulong, ClubEfficiencyMetrics>
        {
            [moneyball.Address] = new("Smart Town", WageUsed: 50_000, WageBudget: 60_000, TransferBudgetRemaining: 2_000_000, TrainingFacilities: 14, YouthFacilities: 13),
            [midClub.Address] = new("Steady Utd", WageUsed: 100_000, WageBudget: 120_000, TransferBudgetRemaining: 5_000_000, TrainingFacilities: 15, YouthFacilities: 14),
            [bigSpender.Address] = new("Rich FC", WageUsed: 400_000, WageBudget: 500_000, TransferBudgetRemaining: 50_000_000, TrainingFacilities: 20, YouthFacilities: 19),
            [zeroWageClub.Address] = new("Unknown Wage FC", WageUsed: 0, WageBudget: null, TransferBudgetRemaining: null, TrainingFacilities: null, YouthFacilities: null),
        };

        // 13 players at Smart Town so Top11AverageCa != SquadAverageCa
        var players = new List<PlayerRecord>();
        for (int i = 0; i < 13; i++)
            players.Add(MakePlayer((ulong)(100 + i), $"ST{i}", ca: (short)(i < 11 ? 140 : 100), club: moneyball));
        for (int i = 0; i < 11; i++)
            players.Add(MakePlayer((ulong)(200 + i), $"RF{i}", ca: 165, club: bigSpender));

        var report = LeagueEfficiencyAnalyzer.Analyze(standings, metrics, players);

        Assert.Equal(4, report.Rows.Count);
        // Ordered by EfficiencyRank first: Smart Town (60/50k = 0.0012), Steady Utd (45/100k = 0.00045), Rich FC (40/400k = 0.0001), ZeroWage (null)
        Assert.Equal("Smart Town", report.Rows[0].ClubName);
        Assert.Equal(1, report.Rows[0].EfficiencyRank);
        Assert.Equal(3, report.Rows[0].WageRank);
        Assert.Equal(1, report.Rows[0].LeagueRank);
        Assert.Equal(2, report.Rows[0].WageRankDelta); // WageRank 3 - LeagueRank 1 = +2
        Assert.Equal(LeagueEfficiencyVerdict.Overperformer, report.Rows[0].Verdict);
        Assert.Equal(120.0, report.Rows[0].PointsPer100kWage!.Value, 2);
        Assert.Equal(140.0, report.Rows[0].Top11AverageCa!.Value, 2);
        Assert.True(report.Rows[0].SquadAverageCa < report.Rows[0].Top11AverageCa);

        var rich = report.Rows.Single(r => r.ClubName == "Rich FC");
        Assert.Equal(1, rich.WageRank);
        Assert.Equal(3, rich.LeagueRank);
        Assert.Equal(-2, rich.WageRankDelta); // WageRank 1 - LeagueRank 3 = -2
        Assert.Equal(LeagueEfficiencyVerdict.Underperformer, rich.Verdict);
        Assert.Equal(10_000.0, rich.CostPerPoint!.Value, 2); // 400_000 / 40

        var zeroRow = report.Rows.Single(r => r.ClubName == "Unknown Wage FC");
        Assert.Null(zeroRow.WageUsed);
        Assert.Null(zeroRow.PointsPerWageUnit);
        Assert.Null(zeroRow.EfficiencyRank);
        Assert.Null(zeroRow.WageRank);
        Assert.Null(zeroRow.WageRankDelta);
        Assert.Equal(LeagueEfficiencyVerdict.Unknown, zeroRow.Verdict);

        Assert.Equal("Smart Town", report.MostEfficient?.ClubName);
        Assert.Equal("Smart Town", report.BestOverperformer?.ClubName);
        Assert.Equal("Rich FC", report.BiggestUnderperformer?.ClubName);
    }

    [Fact]
    public void LeagueEfficiencyAnalyzer_HandlesZeroPointsAndLiveStandingsAccess()
    {
        var profile = GameSession.BuiltInProfiles().Single(x => x.Build == "27.0.0+2493426 Game Pass");
        var memory = new FakeMemory();
        const ulong b = 0x7000_0000_0000, comp = 0x100000, holder = 0x102000,
            stages = 0x104000, stage = 0x106000, group = 0x108000, vector = 0x10A000;

        var c = memory.Map(comp, 0x200);
        TestWorld.Set64(c, 0, b + profile.Competition!.VtableRva);
        BitConverter.GetBytes(11).CopyTo(c, 0xC);
        TestWorld.Set64(c, 0xB0, holder);
        var h = memory.Map(holder, 0x1D0);
        TestWorld.Set64(h, 0, b + 0x4C91958);
        TestWorld.Set64(h, 0x1C0, stages);
        TestWorld.Set64(h, 0x1C8, stages + 8);
        TestWorld.Set64(memory.Map(stages, 8), 0, stage);
        var s = memory.Map(stage, 0xF8);
        TestWorld.Set64(s, 0, b + 0x4D7C7B8);
        TestWorld.Set64(s, 0x70, comp);
        TestWorld.Set64(s, 0xC0, vector);
        TestWorld.Set64(s, 0xC8, vector + 16);
        TestWorld.Set64(s, 0xF0, group);
        TestWorld.Set64(memory.Map(group, 0x1F8), 0, b + 0x4D7EA18);

        var v = memory.Map(vector, 16);
        void Row(int index, ulong rowAddr, ulong teamAddr, ulong clubAddr, int clubId, string hexData)
        {
            TestWorld.Set64(v, index * 8, rowAddr);
            var r = memory.Map(rowAddr, 0x90);
            Convert.FromHexString(hexData).CopyTo(r, 8);
            TestWorld.Set64(r, 0x88, teamAddr);
            var t = memory.Map(teamAddr, 0x38);
            TestWorld.Set64(t, 0, b + profile.Team!.VtableRva);
            TestWorld.Set64(t, 0x30, clubAddr);
            var cb = memory.Map(clubAddr, 0x100);
            TestWorld.Set64(cb, 0, b + profile.Club!.ClubVtableRva);
            BitConverter.GetBytes(clubId).CopyTo(cb, profile.Club.Id!.Value);
        }

        // Row 0: 37 pts, Row 1: 0 pts
        Row(0, 0x10C000, 0x10E000, 0x110000, 680, "22000F0025000B0B0A01");
        Row(1, 0x112000, 0x114000, 0x116000, 602, "05000E0000000A0A0000");

        var competition = new CompetitionRecord(comp, 0, 11, "Premier League", "PL", 190, 0, 0, 0, 0, null, null);
        var standingsAccess = new CompetitionStandingsAccess(memory, profile, b);
        var clubFieldAccess = new ClubFieldAccess(memory, profile, b);

        ClubEntry[] clubs =
        [
            new(0x110000, 680, "Manchester United", "Man Utd", 0, []),
            new(0x116000, 602, "Arsenal", "Arsenal", 0, []),
        ];

        var report = LeagueEfficiencyAnalyzer.Analyze(competition, standingsAccess, clubFieldAccess, clubs, []);
        Assert.Equal(2, report.Rows.Count);
        Assert.Equal("Man Utd", report.Rows[0].ClubName);
        Assert.Equal(37, report.Rows[0].Points);
        Assert.Equal(0, report.Rows[1].Points);
        Assert.Null(report.Rows[1].CostPerPoint);
    }

    [Fact]
    public void LeagueEfficiencyAnalyzer_FiltersToLeagueClubs_AndIgnoresUnrelatedWorldPlayers()
    {
        var leagueClub = new ClubInfo(0x1000, "League FC", "LFC");
        var unrelatedClub = new ClubInfo(0x9999, "Foreign FC", "FFC");
        var standings = new CompetitionStanding[]
        {
            new(1, 0xA1, 0xB1, leagueClub.Address, 101, 20, 10, 30, 15, 9, 3, 3),
        };
        var metrics = new Dictionary<ulong, ClubEfficiencyMetrics>
        {
            [leagueClub.Address] = new("League FC", WageUsed: 100_000),
        };
        var players = new List<PlayerRecord>
        {
            MakePlayer(1, "LeagueStar", ca: 150, club: leagueClub),
            MakePlayer(2, "ForeignStar", ca: 199, club: unrelatedClub),
        };

        var report = LeagueEfficiencyAnalyzer.Analyze(standings, metrics, players);
        var row = Assert.Single(report.Rows);
        Assert.Equal(1, row.SquadSize);
        Assert.Equal(150.0, row.SquadAverageCa!.Value, 2);
    }
}
