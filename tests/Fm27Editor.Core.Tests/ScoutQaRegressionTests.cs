using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class ScoutQaRegressionTests
{
    [Fact] public void FutureComparisonUsesPaEvenWhenAttributesAlreadyExceedThePaBudget()
    {
        var player = WonderkidScoutTests.Player(180);
        Array.Fill(player.RawAttributes, (byte)100);
        var future = TacticalScout.ProjectPlayer(player);
        Assert.Equal(180, future.CurrentAbility);
        Assert.Equal(player.RawAttributes, future.RawAttributes);
    }

    [Theory]
    [InlineData(PlayerPosition.AttackingMidLeft, PlayerAttribute.LeftFoot, 57)]
    [InlineData(PlayerPosition.AttackingMidRight, PlayerAttribute.RightFoot, 58)]
    public void SameFootInsideForwardDoesNotForceAnUnusableCutInsideTrait(PlayerPosition position, PlayerAttribute dominant, int cut)
    {
        var attributes = Enum.GetValues<PlayerAttribute>().ToDictionary(a => a, _ => 15);
        attributes[PlayerAttribute.LeftFoot] = attributes[PlayerAttribute.RightFoot] = 1;
        attributes[dominant] = 20;
        var role = RoleScores.All.Single(r => r.Code == "IF (A)");
        ulong traits = WonderkidGenerator.Traits(1UL << 34, role, position, attributes);
        Assert.Equal(0UL, traits & (1UL << cut));
        Assert.NotEqual(0UL, traits & (1UL << 34));
    }

    [Fact] public void InvertedWingerUsesCutInsideRatherThanHugLineWhenFeetFit()
    {
        var attributes = Enum.GetValues<PlayerAttribute>().ToDictionary(a => a, _ => 15);
        attributes[PlayerAttribute.LeftFoot] = 1; attributes[PlayerAttribute.RightFoot] = 20;
        var role = RoleScores.All.Single(r => r.Code == "IW (S)");
        ulong traits = WonderkidGenerator.Traits(0, role, PlayerPosition.AttackingMidLeft, attributes);
        Assert.NotEqual(0UL, traits & (1UL << 57));
        Assert.Equal(0UL, traits & (1UL << 40));
    }
}
