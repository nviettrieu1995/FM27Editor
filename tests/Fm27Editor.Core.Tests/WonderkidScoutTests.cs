using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class WonderkidScoutTests
{
    internal static PlayerRecord Player(int pa = 180, int familiarity = 20) => new()
    {
        Address = 0x1000, VtableRva = 1, Id = 1, FirstName = "Test", LastName = "Player",
        CurrentAbility = 100, PotentialAbility = (short)pa, Height = 180,
        HomeReputation = 100, CurrentReputation = 100, WorldReputation = 100,
        RawAttributes = Enumerable.Repeat((byte)50, 64).ToArray(), AttributeScale = 5,
        Positions = Enum.GetValues<PlayerPosition>().Select(p => (byte)(p == PlayerPosition.Striker ? familiarity : 1)).ToArray(),
        Personality = Enumerable.Repeat((byte)10, 8).ToArray(), PreferredMoveBits = (1UL << 48) | (1UL << 62),
    };
    static RoleDefinition Role => RoleScores.All.Single(r => r.Code == "AF (A)");

    [Fact] public void LowDefaultsAndCustomRangesAreNotForcedTo140()
    {
        Assert.Equal(new AbilityBand(100, 120), WonderkidSettings.Defaults.Bands[BuffLevel.Chicken]);
        Assert.Equal(new AbilityBand(120, 130), WonderkidSettings.Defaults.Bands[BuffLevel.Low]);
        var plan = WonderkidGenerator.Generate(Player(), Role, PlayerPosition.Striker, new(103, 107), 180, 42);
        Assert.InRange(plan.CurrentAbility, 103, 107);
    }

    [Fact] public void GenerationHonoursBudgetAndHasDistinctiveAttributes()
    {
        foreach (int seed in Enumerable.Range(0, 12))
        {
            var plan = WonderkidGenerator.Generate(Player(), Role, PlayerPosition.Striker, new(140, 180), 180, seed);
            Assert.InRange(plan.CurrentAbility, 140, 180);
            Assert.Equal(180, plan.PotentialAbility);
            Assert.InRange(Math.Abs(plan.RecommendedAbility - plan.CurrentAbility), 0, 3);
            Assert.All(plan.Attributes.Values, v => Assert.InRange(v, 1, 20));
            Assert.True(plan.Attributes.Values.Distinct().Count() >= 4);
            Assert.Equal(1UL << 62, plan.PreferredMoves & (1UL << 62));
            Assert.NotEqual(0UL, plan.PreferredMoves & (1UL << 48));
            Assert.False((plan.PreferredMoves & (1UL << 51)) != 0 && (plan.PreferredMoves & (1UL << 52)) != 0);
        }
    }

    [Fact] public void InvalidOrImpossibleRangesFailBeforeGenerating()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WonderkidGenerator.Generate(Player(), Role, PlayerPosition.Striker, new(150, 140), 180, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WonderkidGenerator.Generate(Player(), Role, PlayerPosition.Striker, new(140, 180), 130, 1));
    }

    [Fact] public void GradesAndFamiliarityUseHandCalculatedBoundaries()
    {
        Assert.Equal("F", TacticalScout.Grade(20)); Assert.Equal("S+", TacticalScout.Grade(95));
        Assert.Equal("A", TacticalScout.Grade(75));
        var native = TacticalScout.Rate(Player(), Role, PlayerPosition.Striker, TacticalStyle.Balanced);
        var unfamiliar = TacticalScout.Rate(Player(familiarity: 1), Role, PlayerPosition.Striker, TacticalStyle.Balanced);
        // Uniform displayed attributes 10 => role score 50, balanced style 50, no trait bonus.
        Assert.Equal(50, native.Score, 4);
        Assert.True(unfamiliar.Score < native.Score - 15);
        Assert.Null(TacticalScout.Project(Player(pa: -9), Role, PlayerPosition.Striker, TacticalStyle.Balanced));
    }

    [Fact] public void FormationsHaveElevenUniqueSlotsAndThreeCentralDefendersIn343()
    {
        foreach (var f in ScoutFormations.All)
        {
            Assert.Equal(11, f.Slots.Count);
            Assert.Equal(11, f.Slots.Select(s => s.Id).Distinct().Count());
        }
        Assert.Equal(3, ScoutFormations.All.Single(f => f.Name == "3-4-3").Slots.Count(s => s.Position == PlayerPosition.DefenderCentral));
    }

    [Fact] public void IdenticalProfilesHaveFullStyleSimilarity()
    {
        Assert.Equal(100, TacticalScout.Similarity(Player(), Player(), Role), 4);
    }

    [Fact] public void EveryPositionAndBuffLevelProducesAValidDraftWithoutMutatingSource()
    {
        foreach (var position in Enum.GetValues<PlayerPosition>())
        foreach (var band in WonderkidSettings.Defaults.Bands.Values)
        {
            var source = Player(200);
            Array.Fill(source.Positions, (byte)1); source.Positions[(int)position] = 20;
            var original = source.RawAttributes.ToArray();
            var role = TacticalScout.RolesFor(position).First();
            var plan = WonderkidGenerator.Generate(source, role, position, band, 200, 7);
            Assert.InRange(plan.CurrentAbility, band.Minimum, band.Maximum);
            Assert.InRange(Math.Abs(plan.RecommendedAbility - plan.CurrentAbility), 0, 3);
            Assert.Equal(original, source.RawAttributes);
        }
    }

    [Fact] public void UpperRangeIsClippedToPaAndInvalidRoleIsRejected()
    {
        var plan = WonderkidGenerator.Generate(Player(160), Role, PlayerPosition.Striker, new(140, 180), 160, 1);
        Assert.InRange(plan.CurrentAbility, 140, 160);
        Assert.Throws<ArgumentException>(() => WonderkidGenerator.Generate(Player(), RoleScores.All.First(r => r.Group == RoleGroup.Goalkeeper), PlayerPosition.Striker, new(100, 120), 180, 1));
    }

    [Fact] public void DefensiveTraitsRemoveTheOppositeTacklingInstruction()
    {
        var role = RoleScores.All.Single(r => r.Code == "CD (D)");
        var attrs = Enum.GetValues<PlayerAttribute>().ToDictionary(a => a, _ => 13);
        ulong traits = WonderkidGenerator.Traits(1UL << 37, role, PlayerPosition.DefenderCentral, attrs);
        Assert.Equal(0UL, traits & (1UL << 37)); Assert.NotEqual(0UL, traits & (1UL << 38));
        Assert.Contains(TacticalScout.RolesFor(PlayerPosition.AttackingMidLeft), r => r.Code.StartsWith("WTM ", StringComparison.Ordinal));
    }

    [Fact] public void NoRemainingPotentialDoesNotInventAttributeGrowth()
    {
        var source = Player(pa: 100);
        var projected = TacticalScout.ProjectPlayer(source);
        Assert.Equal(source.RawAttributes, projected.RawAttributes);
        Assert.Equal(TacticalScout.Rate(source, Role, PlayerPosition.Striker, TacticalStyle.Balanced).Score,
            TacticalScout.Rate(projected, Role, PlayerPosition.Striker, TacticalStyle.Balanced).Score);
    }

    [Fact] public void SelectedTacticalStyleChangesProfileInsideTheSameAbilityBudget()
    {
        var press = WonderkidGenerator.Generate(Player(), Role, PlayerPosition.Striker, new(145, 145), 180, 42, TacticalStyle.HighPress);
        var possession = WonderkidGenerator.Generate(Player(), Role, PlayerPosition.Striker, new(145, 145), 180, 42, TacticalStyle.Possession);
        Assert.False(press.Attributes.OrderBy(a => a.Key).SequenceEqual(possession.Attributes.OrderBy(a => a.Key)));
        Assert.InRange(Math.Abs(press.RecommendedAbility - 145), 0, 3);
        Assert.InRange(Math.Abs(possession.RecommendedAbility - 145), 0, 3);
    }

    [Fact] public void AttackingMidfieldAndCentralMidfieldHaveDifferentRoleCatalogues()
    {
        var am = TacticalScout.RolesFor(PlayerPosition.AttackingMidCentral);
        var cm = TacticalScout.RolesFor(PlayerPosition.MidfielderCentral);
        Assert.Contains(am, r => r.Code == "AM (A)");
        Assert.DoesNotContain(am, r => r.Code.StartsWith("BBM ", StringComparison.Ordinal) || r.Code.StartsWith("CM ", StringComparison.Ordinal));
        Assert.DoesNotContain(cm, r => r.Code.StartsWith("SS ", StringComparison.Ordinal));
    }
}
