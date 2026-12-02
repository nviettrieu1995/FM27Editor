using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

public class CoachTacticsTests
{
    static Func<StaffAttribute, int> Attrs(params (StaffAttribute A, int V)[] values)
    {
        var map = values.ToDictionary(v => v.A, v => v.V);
        return a => map.TryGetValue(a, out var v) ? v : 10;
    }

    // Values read from a live FM27 save (Michael Carrick, Man Utd, 2/12/2026).
    [Fact]
    public void PressingCoachReadsAsHighPress()
    {
        var read = CoachTactics.Infer(
            Attrs((StaffAttribute.TacticalAttacking, 17), (StaffAttribute.Depth, 7), (StaffAttribute.Directness, 10), (StaffAttribute.Pressing, 17),
                (StaffAttribute.SittingBack, 14), (StaffAttribute.Tempo, 16), (StaffAttribute.UseOfPlaymaker, 6), (StaffAttribute.Width, 16), (StaffAttribute.Flamboyancy, 19)),
            new Dictionary<string, int> { ["Uses counter-pressing"] = 17, ["Plays out of defence"] = 17, ["Will look for overlaps"] = 17, ["Will use man-marking"] = 17 });
        Assert.Equal(TacticalStyle.HighPress, read.Style);
        Assert.Contains(read.Instructions, l => l.Vi == "Mất bóng là phản pressing ngay");
        Assert.Contains(read.Roles, r => r.Vi.StartsWith("Tiền đạo pressing"));
        Assert.DoesNotContain(read.Roles, r => r.Vi.StartsWith("Có tiền vệ kiến thiết"));
    }

    // Values read from a live FM27 save (Jose Mourinho, Real Madrid, 2/12/2026).
    [Fact]
    public void CounterAttackingCoachReadsAsCounterAttack()
    {
        var read = CoachTactics.Infer(
            Attrs((StaffAttribute.TacticalAttacking, 10), (StaffAttribute.Depth, 8), (StaffAttribute.Directness, 8), (StaffAttribute.Pressing, 8),
                (StaffAttribute.SittingBack, 9), (StaffAttribute.Tempo, 10), (StaffAttribute.UseOfPlaymaker, 3), (StaffAttribute.Width, 12), (StaffAttribute.Flamboyancy, 6)),
            new Dictionary<string, int> { ["Use counter-attacks"] = 17, ["Will sit back and defend a lead"] = 18, ["Rely on set pieces"] = 17, ["Plays out of defence"] = 10, ["Uses counter-pressing"] = 10 });
        Assert.Equal(TacticalStyle.CounterAttack, read.Style);
        Assert.Contains(read.Instructions, l => l.Vi == "Phản công nhanh");
        Assert.Contains(read.Instructions, l => l.Vi == "Dựa nhiều vào bóng chết");
    }

    [Fact]
    public void MiddleOfTheRoadCoachIsBalanced()
    {
        var read = CoachTactics.Infer(_ => 10, new Dictionary<string, int>());
        Assert.Equal(TacticalStyle.Balanced, read.Style);
        Assert.Empty(read.Instructions);
    }
}
