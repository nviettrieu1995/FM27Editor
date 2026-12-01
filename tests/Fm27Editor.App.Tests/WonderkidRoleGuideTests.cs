using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class WonderkidRoleGuideTests
{
    [Fact] public void RoleOptionsExplainFullNameDutyAndFamiliarity()
    {
        var world = new TestWorld();
        var p = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var position = WonderkidRoleGuide.Positions(p).Single(v => v.Position == PlayerPosition.Striker);
        Assert.Contains("Striker", position.ToString()); Assert.Contains("20/20", position.ToString());
        var role = RoleScores.All.Single(r => r.Code == "AM (A)");
        Assert.Contains("Attacking midfielder", WonderkidRoleGuide.Name(role));
        Assert.Equal("Attack", WonderkidRoleGuide.Duty(role));
        Assert.Equal("Stopper", WonderkidRoleGuide.Duty(RoleScores.All.Single(r => r.Code == "CD (S)")));
        Assert.Equal("Support", WonderkidRoleGuide.Duty(RoleScores.All.Single(r => r.Code == "CM (S)")));
        Assert.Contains("Key attributes", WonderkidRoleGuide.Explain(p, role, PlayerPosition.AttackingMidCentral, TacticalStyle.Possession));
    }
}
