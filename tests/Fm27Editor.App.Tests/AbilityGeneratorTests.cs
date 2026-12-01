using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class AbilityGeneratorTests
{
    [Fact]
    public void DefaultsKeepPaAndSpanCurrentCaToPa()
    {
        var world = new TestWorld();
        var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var settings = MainWindow.DefaultGenerator(player);
        Assert.Equal(player.PotentialAbility, settings.Pa);
        Assert.Equal(player.CurrentAbility, settings.MinCa);
        Assert.Equal(player.PotentialAbility, settings.MaxCa);
        Assert.Contains(TacticalScout.RolesFor(settings.Position), r => r.Code == settings.RoleCode);
    }

    [Fact]
    public void LegendBecomesAComparableRecordWithItsOwnRatings()
    {
        var legend = PlayerLegends.All.First(l => l.Attributes.ContainsKey(PlayerAttribute.Finishing));
        var record = MainWindow.LegendAsPlayer(legend);
        Assert.Equal(legend.Name, record.DisplayName);
        Assert.Equal(legend.Attributes[PlayerAttribute.Finishing], record.Attribute(PlayerAttribute.Finishing));
        Assert.Equal(legend.CurrentAbility, record.CurrentAbility);
        foreach (var (position, value) in legend.Positions) Assert.Equal(value, record.Position(position));
    }
}
