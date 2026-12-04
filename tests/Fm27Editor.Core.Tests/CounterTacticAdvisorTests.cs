using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

public class CounterTacticAdvisorTests
{
    static PlayerRecord MakePlayer(
        ulong address,
        PlayerPosition naturalPos,
        string name = "Player",
        int baseAttr = 12,
        Action<byte[]>? customize = null)
    {
        var raw = Enumerable.Repeat((byte)(baseAttr * 5), 64).ToArray();
        customize?.Invoke(raw);
        var positions = Enumerable.Repeat((byte)1, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)naturalPos] = 20;
        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            FirstName = name,
            LastName = $"#{address}",
            CurrentAbility = 135,
            PotentialAbility = 150,
            Height = 182,
            HomeReputation = 100,
            CurrentReputation = 100,
            WorldReputation = 100,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = new byte[8],
        };
    }

    static void SetAttr(byte[] raw, PlayerAttribute attr, int value) => raw[(int)attr] = (byte)(value * 5);

    static StaffRecord MakeCoach(params (StaffAttribute Attr, int Value)[] overrides)
    {
        var attrs = Enumerable.Repeat((byte)10, Enum.GetValues<StaffAttribute>().Length).ToArray();
        foreach (var (attr, val) in overrides) attrs[(int)attr] = (byte)val;
        return new StaffRecord
        {
            Address = 0x1000,
            StaffAddress = 0x2000,
            FirstName = "Test",
            LastName = "Coach",
            Attributes = attrs,
            Personality = new byte[8],
            Kind = new StaffKind(1, 2, 0, null, false),
        };
    }

    static StaffTendency Tend(byte type, byte level) => new(0, 0, 0, 0, type, level);

    static IReadOnlyList<PlayerRecord> BuildOwnSquad(int forwardPace = 15)
    {
        return
        [
            MakePlayer(1, PlayerPosition.Goalkeeper, "GK"),
            MakePlayer(2, PlayerPosition.DefenderLeft, "DL"),
            MakePlayer(3, PlayerPosition.DefenderCentral, "DC1"),
            MakePlayer(4, PlayerPosition.DefenderCentral, "DC2"),
            MakePlayer(5, PlayerPosition.DefenderRight, "DR"),
            MakePlayer(6, PlayerPosition.MidfielderCentral, "MC1"),
            MakePlayer(7, PlayerPosition.MidfielderCentral, "MC2"),
            MakePlayer(8, PlayerPosition.AttackingMidLeft, "AML", 12, r => { SetAttr(r, PlayerAttribute.Pace, forwardPace); SetAttr(r, PlayerAttribute.Acceleration, forwardPace); }),
            MakePlayer(9, PlayerPosition.AttackingMidCentral, "AMC"),
            MakePlayer(10, PlayerPosition.AttackingMidRight, "AMR", 12, r => { SetAttr(r, PlayerAttribute.Pace, forwardPace); SetAttr(r, PlayerAttribute.Acceleration, forwardPace); }),
            MakePlayer(11, PlayerPosition.Striker, "ST", 12, r => { SetAttr(r, PlayerAttribute.Pace, forwardPace); SetAttr(r, PlayerAttribute.Acceleration, forwardPace); }),
        ];
    }

    static TacticalSetupRating UniformScorer(IReadOnlyList<PlayerRecord> squad, ScoutFormation formation, TacticalStyle style)
    {
        if (squad.Count == 0) return new(0, 0, 0, 0, 0, 0);
        return new(70, 70, 70, 70, 70, 60);
    }

    [Fact]
    public void BestRoleFor_PicksHighestScoringRoleForPositionAndStyle()
    {
        var poacher = MakePlayer(100, PlayerPosition.Striker, "Speedy", 10, r =>
        {
            SetAttr(r, PlayerAttribute.Finishing, 18);
            SetAttr(r, PlayerAttribute.Anticipation, 18);
            SetAttr(r, PlayerAttribute.Composure, 18);
            SetAttr(r, PlayerAttribute.OffTheBall, 18);
            SetAttr(r, PlayerAttribute.Acceleration, 17);
            SetAttr(r, PlayerAttribute.Heading, 5);
            SetAttr(r, PlayerAttribute.JumpingReach, 5);
            SetAttr(r, PlayerAttribute.Strength, 5);
        });

        var (bestRole, bestRating) = TacticalScout.BestRoleFor(poacher, PlayerPosition.Striker, TacticalStyle.CounterAttack);
        var allRatings = TacticalScout.RolesFor(PlayerPosition.Striker)
            .Select(r => (Role: r, Rating: TacticalScout.Rate(poacher, r, PlayerPosition.Striker, TacticalStyle.CounterAttack)))
            .ToArray();
        double maxScore = allRatings.Max(x => x.Rating.Score);

        Assert.Equal(maxScore, bestRating.Score, 6);
        Assert.NotEqual("TM (S)", bestRole.Code);
        Assert.NotEqual("TM (A)", bestRole.Code);
        Assert.Contains(bestRole.Code, new[] { "P (A)", "AF (A)" });
    }

    [Fact]
    public void Analyze_HighLineAndSlowCenterBacks_RecommendsCounterAttack()
    {
        var own = BuildOwnSquad(forwardPace: 17);
        var slowCb1 = MakePlayer(201, PlayerPosition.DefenderCentral, "SlowCB1", 12, r =>
        {
            SetAttr(r, PlayerAttribute.Pace, 8);
            SetAttr(r, PlayerAttribute.Acceleration, 8);
        });
        var slowCb2 = MakePlayer(202, PlayerPosition.DefenderCentral, "SlowCB2", 12, r =>
        {
            SetAttr(r, PlayerAttribute.Pace, 9);
            SetAttr(r, PlayerAttribute.Acceleration, 8);
        });
        var coach = MakeCoach((StaffAttribute.Depth, 18), (StaffAttribute.Offside, 17));
        var formation = ScoutFormations.All.First(f => f.Name == "4-3-3");
        var slots = new[]
        {
            new CounterLineupSlot(PlayerPosition.DefenderCentral, "CD (D)", slowCb1, 68),
            new CounterLineupSlot(PlayerPosition.DefenderCentral, "CD (D)", slowCb2, 67),
        };
        var rival = new CounterRivalProfile(formation, TacticalStyle.HighPress, 68, 72, 74, slots, coach, [Tend(77, 17)]);

        var result = CounterTacticAdvisor.Analyze(own, rival, UniformScorer);

        Assert.Contains(result.Weaknesses, w => w.Code == "HighLineSlowCbs");
        Assert.NotNull(result.BestSetup);
        Assert.Equal(TacticalStyle.CounterAttack, result.BestSetup!.Style);
        Assert.True(result.BestSetup.CounterBonus > 0);
    }

    [Fact]
    public void Analyze_PlaysOutOfDefenceWithLowComposure_RecommendsHighPress()
    {
        var own = BuildOwnSquad();
        var shakyGk = MakePlayer(301, PlayerPosition.Goalkeeper, "ShakyGK", 12, r =>
        {
            SetAttr(r, PlayerAttribute.Composure, 7);
            SetAttr(r, PlayerAttribute.FirstTouch, 7);
        });
        var shakyCb = MakePlayer(302, PlayerPosition.DefenderCentral, "ShakyCB", 12, r =>
        {
            SetAttr(r, PlayerAttribute.Composure, 8);
            SetAttr(r, PlayerAttribute.FirstTouch, 8);
        });
        var coach = MakeCoach((StaffAttribute.Directness, 5));
        var formation = ScoutFormations.All.First(f => f.Name == "4-2-3-1");
        var slots = new[]
        {
            new CounterLineupSlot(PlayerPosition.Goalkeeper, "GK (D)", shakyGk, 64),
            new CounterLineupSlot(PlayerPosition.DefenderCentral, "BPD (D)", shakyCb, 66),
        };
        // Tendency 85 = "Plays out of defence"
        var rival = new CounterRivalProfile(formation, TacticalStyle.Possession, 65, 74, 72, slots, coach, [Tend(85, 18)]);

        var result = CounterTacticAdvisor.Analyze(own, rival, UniformScorer);

        Assert.Contains(result.Weaknesses, w => w.Code == "FragileBuildUp");
        Assert.NotNull(result.BestSetup);
        Assert.Equal(TacticalStyle.HighPress, result.BestSetup!.Style);
    }

    [Fact]
    public void Analyze_FlankFocusAndNarrowFormation_DetectsVulnerabilities()
    {
        var own = BuildOwnSquad();
        var wideCoach = MakeCoach((StaffAttribute.Width, 18));
        // 82 = "Will look for overlaps", 89 = "Will focus play down flanks"
        var wideRival = new CounterRivalProfile(
            ScoutFormations.All.First(f => f.Name == "4-3-3"),
            TacticalStyle.Balanced,
            70, 70, 70,
            [],
            wideCoach,
            [Tend(82, 17), Tend(89, 17)]);

        var wideResult = CounterTacticAdvisor.Analyze(own, wideRival, UniformScorer);
        Assert.Contains(wideResult.Weaknesses, w => w.Code == "FlankOvercommit");

        var narrowCoach = MakeCoach((StaffAttribute.Width, 5));
        var weakFb = MakePlayer(401, PlayerPosition.WingBackLeft, "WeakWB");
        var narrowRival = new CounterRivalProfile(
            ScoutFormations.All.First(f => f.Name == "3-5-2"),
            TacticalStyle.Balanced,
            66, 72, 70,
            [new CounterLineupSlot(PlayerPosition.WingBackLeft, "WB (S)", weakFb, 55)],
            narrowCoach,
            []);

        var narrowResult = CounterTacticAdvisor.Analyze(own, narrowRival, UniformScorer);
        Assert.Contains(narrowResult.Weaknesses, w => w.Code == "NarrowOrWeakFlanks");
        Assert.Contains(narrowResult.Weaknesses, w => w.Code == "WeakestSlot");
        Assert.Contains(narrowResult.BestSetup!.Formation.Name, new[] { "4-3-3", "4-2-3-1", "4-2-4", "3-4-3" });
    }

    [Fact]
    public void Analyze_SetPiecesAndAerialMismatch_WarnsWhenOwnCbsAreShortInAir()
    {
        var own = new List<PlayerRecord>(BuildOwnSquad());
        own[2] = MakePlayer(3, PlayerPosition.DefenderCentral, "ShortCB1", 12, r =>
        {
            SetAttr(r, PlayerAttribute.JumpingReach, 8);
            SetAttr(r, PlayerAttribute.Heading, 9);
        });
        own[3] = MakePlayer(4, PlayerPosition.DefenderCentral, "ShortCB2", 12, r =>
        {
            SetAttr(r, PlayerAttribute.JumpingReach, 9);
            SetAttr(r, PlayerAttribute.Heading, 9);
        });
        var setPieceCoach = MakeCoach();
        // 38 = "Rely on set pieces", 20 = "Use target man"
        var rival = new CounterRivalProfile(
            ScoutFormations.All.First(f => f.Name == "4-4-2"),
            TacticalStyle.Balanced,
            70, 70, 70,
            [],
            setPieceCoach,
            [Tend(38, 17), Tend(20, 16)]);

        var result = CounterTacticAdvisor.Analyze(own, rival, UniformScorer);
        Assert.Contains(result.Weaknesses, w => w.Code == "AerialMismatch");
    }

    [Fact]
    public void Analyze_EmptyOrNullRivalAndEmptySquad_HandledGracefully()
    {
        var own = BuildOwnSquad();

        var nullRival = CounterTacticAdvisor.Analyze(own, null, UniformScorer);
        Assert.Empty(nullRival.Weaknesses);
        Assert.Equal(ScoutFormations.All.Count * Enum.GetValues<TacticalStyle>().Length, nullRival.RankedSetups.Count);
        Assert.NotNull(nullRival.BestSetup);

        var emptyRival = new CounterRivalProfile(ScoutFormations.All[0], TacticalStyle.Balanced, 0, 0, 0, []);
        var emptyRivalResult = CounterTacticAdvisor.Analyze(own, emptyRival, UniformScorer);
        Assert.Empty(emptyRivalResult.Weaknesses);
        Assert.NotNull(emptyRivalResult.BestSetup);

        var emptySquadResult = CounterTacticAdvisor.Analyze([], null, UniformScorer);
        Assert.Null(emptySquadResult.BestSetup);
        Assert.Empty(emptySquadResult.RankedSetups);
        Assert.False(string.IsNullOrWhiteSpace(emptySquadResult.SummaryEn));
    }

    [Fact]
    public void BestRoleFor_DefensiveMidfielder_IncludesRegistaAndSegundoVolante()
    {
        var dmRoles = TacticalScout.RolesFor(PlayerPosition.DefensiveMidfielder).Select(r => r.Code).ToArray();
        Assert.Contains("RGA (S)", dmRoles);
        Assert.Contains("VOL (S)", dmRoles);
        Assert.Contains("VOL (A)", dmRoles);

        var regista = MakePlayer(501, PlayerPosition.DefensiveMidfielder, "Regista", 6, r =>
        {
            foreach (var attr in new[]
            {
                PlayerAttribute.FirstTouch, PlayerAttribute.Passing, PlayerAttribute.Technique,
                PlayerAttribute.Composure, PlayerAttribute.Decisions, PlayerAttribute.Flair,
                PlayerAttribute.OffTheBall, PlayerAttribute.Teamwork, PlayerAttribute.Vision,
                PlayerAttribute.Dribbling, PlayerAttribute.LongShots, PlayerAttribute.Anticipation,
                PlayerAttribute.Balance,
            })
                SetAttr(r, attr, 18);
        });
        var (bestRegista, _) = TacticalScout.BestRoleFor(regista, PlayerPosition.DefensiveMidfielder, TacticalStyle.Possession);
        Assert.Equal("RGA (S)", bestRegista.Code);

        var volante = MakePlayer(502, PlayerPosition.DefensiveMidfielder, "Volante", 6, r =>
        {
            foreach (var attr in new[]
            {
                PlayerAttribute.FirstTouch, PlayerAttribute.Passing, PlayerAttribute.Decisions,
                PlayerAttribute.OffTheBall, PlayerAttribute.LongShots, PlayerAttribute.Tackling,
                PlayerAttribute.Technique, PlayerAttribute.Anticipation, PlayerAttribute.Composure,
                PlayerAttribute.Teamwork, PlayerAttribute.Vision, PlayerAttribute.WorkRate,
                PlayerAttribute.Acceleration, PlayerAttribute.Stamina,
            })
                SetAttr(r, attr, 18);
        });
        var (bestVolante, _) = TacticalScout.BestRoleFor(volante, PlayerPosition.DefensiveMidfielder, TacticalStyle.Balanced);
        Assert.StartsWith("VOL (", bestVolante.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void Analyze_ZeroOwnCenterBacks_DoesNotClaimSolidAerialCover()
    {
        var ownWithoutCbs = new[]
        {
            MakePlayer(601, PlayerPosition.Goalkeeper, "GK"),
            MakePlayer(602, PlayerPosition.MidfielderCentral, "MC1"),
            MakePlayer(603, PlayerPosition.Striker, "ST1"),
        };
        var setPieceCoach = MakeCoach();
        var rival = new CounterRivalProfile(
            ScoutFormations.All.First(f => f.Name == "4-4-2"),
            TacticalStyle.Balanced,
            70, 70, 70,
            [],
            setPieceCoach,
            [Tend(38, 17), Tend(20, 16)]);

        var result = CounterTacticAdvisor.Analyze(ownWithoutCbs, rival, UniformScorer);

        Assert.DoesNotContain(result.Weaknesses, w => w.Code == "SetPieceReliance");
        Assert.DoesNotContain(result.Weaknesses, w => w.En.Contains("solid aerial cover", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Weaknesses, w => w.Code == "AerialMismatch");
    }

    [Fact]
    public void Analyze_UnfilledRivalLines_AndMissingWideDefendersInFourBack()
    {
        var own = BuildOwnSquad();
        var cb1 = MakePlayer(701, PlayerPosition.DefenderCentral, "CB1");
        var cb2 = MakePlayer(702, PlayerPosition.DefenderCentral, "CB2");
        var mc1 = MakePlayer(703, PlayerPosition.MidfielderCentral, "MC1");
        var formation = ScoutFormations.All.First(f => f.Name == "4-3-3");
        var slots = new[]
        {
            new CounterLineupSlot(PlayerPosition.DefenderCentral, "CD (D)", cb1, 78),
            new CounterLineupSlot(PlayerPosition.DefenderCentral, "CD (D)", cb2, 78),
            new CounterLineupSlot(PlayerPosition.MidfielderCentral, "CM (S)", mc1, 74),
        };
        // Attack has 0 loaded players and Attack rating 0.0 -> must NOT be diagnosed as weakest line.
        var rival = new CounterRivalProfile(formation, TacticalStyle.Balanced, 78, 74, 0, slots);

        var result = CounterTacticAdvisor.Analyze(own, rival, UniformScorer);

        var weakestLine = Assert.Single(result.Weaknesses, w => w.Code == "WeakestLine");
        Assert.Contains("midfield", weakestLine.En, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("attack", weakestLine.En, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(result.Weaknesses, w => w.Code == "NarrowOrWeakFlanks" && w.En.Contains("4-back", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyze_RivalStyleOverride_AndHumanReadableStyleSummary()
    {
        var own = BuildOwnSquad();
        var coach = MakeCoach();
        var formation = ScoutFormations.All.First(f => f.Name == "4-3-3");
        var coachRead = new CoachTacticRead(TacticalStyle.Possession, [], []);

        // Explicit rival.Style (CounterAttack) overrides coachRead.Style (Possession) and promotes Possession counter.
        var rival = new CounterRivalProfile(formation, TacticalStyle.CounterAttack, 72, 72, 72, [], coach, [], coachRead);
        var result = CounterTacticAdvisor.Analyze(own, rival, UniformScorer);

        Assert.NotNull(result.BestSetup);
        Assert.Equal(TacticalStyle.Possession, result.BestSetup!.Style);

        // When CounterAttack is best (high-line rival), summary uses human-readable "Counter-Attack" / "Phản công".
        var highPressRival = new CounterRivalProfile(formation, TacticalStyle.HighPress, 72, 72, 72, [], coach, [], new CoachTacticRead(TacticalStyle.HighPress, [], []));
        var counterResult = CounterTacticAdvisor.Analyze(own, highPressRival, UniformScorer);
        Assert.Equal(TacticalStyle.CounterAttack, counterResult.BestSetup!.Style);
        Assert.Contains("Counter-Attack", counterResult.SummaryEn, StringComparison.Ordinal);
        Assert.DoesNotContain("CounterAttack", counterResult.SummaryEn, StringComparison.Ordinal);
        Assert.Contains("Phản công", counterResult.SummaryVi, StringComparison.Ordinal);
    }
}
