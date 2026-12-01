using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public class TacticsRatingTests
{
    static PlayerRecord Player(ulong address) => new()
    {
        Address = address, VtableRva = 1, CurrentAbility = 120, PotentialAbility = 140, Height = 180,
        HomeReputation = 1, CurrentReputation = 1, WorldReputation = 1,
        RawAttributes = Enumerable.Repeat((byte)60, 64).ToArray(), AttributeScale = 5,
        Positions = Enumerable.Repeat((byte)20, Enum.GetValues<PlayerPosition>().Length).ToArray(), Personality = new byte[8],
    };

    [Fact]
    public void EachPlayerFillsOneSlotAndShortSquadsLeaveGaps()
    {
        var formation = ScoutFormations.All[0];
        var squad = Enumerable.Range(1, 5).Select(i => Player((ulong)i)).ToArray();
        var score = MainWindow.RateTactics(squad, formation, TacticalStyle.Balanced);
        Assert.Equal(formation.Slots.Count, score.Picks.Count);
        var used = score.Picks.Where(p => p.Player is not null).Select(p => p.Player!.Address).ToArray();
        Assert.Equal(5, used.Length);
        Assert.Equal(used.Length, used.Distinct().Count());
        Assert.All(score.Picks.Where(p => p.Player is null), p => Assert.Equal(0, p.Score));
        Assert.All(score.Picks, p => Assert.Null(p.Backup)); // nobody left on the bench
    }

    [Fact]
    public void BackupsComeFromOutsideTheXi()
    {
        var formation = ScoutFormations.All[0];
        var squad = Enumerable.Range(1, formation.Slots.Count + 3).Select(i => Player((ulong)i)).ToArray();
        var score = MainWindow.RateTactics(squad, formation, TacticalStyle.Balanced);
        Assert.All(score.Picks, p => Assert.NotNull(p.Player));
        Assert.All(score.Picks, p => Assert.NotNull(p.Backup));
        var starters = score.Picks.Select(p => p.Player!.Address).ToHashSet();
        Assert.All(score.Picks, p => Assert.DoesNotContain(p.BackupPlayer!.Address, starters));
        Assert.Equal(score.Overall, score.Picks.Average(p => p.Score), 6);
    }
}
