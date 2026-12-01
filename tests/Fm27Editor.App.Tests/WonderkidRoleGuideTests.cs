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
        Assert.Contains("Tiền đạo", position.ToString()); Assert.Contains("20/20", position.ToString());
        var role = RoleScores.All.Single(r => r.Code == "AM (A)");
        Assert.Contains("Tiền vệ công", WonderkidRoleGuide.Name(role));
        Assert.Equal("Tấn công", WonderkidRoleGuide.Duty(role));
        Assert.Equal("Dập", WonderkidRoleGuide.Duty(RoleScores.All.Single(r => r.Code == "CD (S)")));
        Assert.Equal("Hỗ trợ", WonderkidRoleGuide.Duty(RoleScores.All.Single(r => r.Code == "CM (S)")));
        Assert.Contains("Chỉ số trọng tâm", WonderkidRoleGuide.Explain(p, role, PlayerPosition.AttackingMidCentral, TacticalStyle.Possession));
    }
}
