using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class TacticFileNameTests
{
    [Theory]
    [InlineData("GYR - BEAST 4231 FM27.fmf", "4-2-3-1")]
    [InlineData("GYR - RED GUARDIAN 343 FM27.fmf", "3-4-3")]
    [InlineData("My 4-4-2 v2.fmf", "4-4-2")]
    [InlineData("Klomfay Tiki-Taka Control Possession.fmf", null)]
    [InlineData("Season 2027 FM27.fmf", null)]
    public void FormationIsGuessedFromFileName(string file, string? expected) => Assert.Equal(expected, ScoutFormations.FromFileName(file)?.Name);

    [Theory]
    [InlineData("4-3-3 DM Wide", "4-3-3", true)]
    [InlineData("4-4-2 Diamond Narrow", "4-4-2", true)]
    [InlineData("4-2-3-1 DM AM Wide", "4-2-3-1", true)]
    [InlineData("5-3-2 DM WB", "3-5-2", false)]
    [InlineData("5-2-3 DM Wide", "3-4-3", false)]
    [InlineData("5-2-2-1 DM AM", "3-4-3", false)]
    [InlineData("5-2-1-2 DM AM", "3-5-2", false)]
    [InlineData("3-2-5 DM 2AM Wide", "3-4-3", false)]
    [InlineData("4-1-4-1 DM", "4-3-3", false)]
    [InlineData("4-3-2-1 DM AM Narrow", "4-3-3", false)]
    [InlineData("4-4-1-1 2DM", "4-4-2", false)]
    [InlineData("4-2-2-2 DM AM Narrow", "4-4-2", false)]
    public void FmFormationMapsToClosestRatedShape(string fm, string expected, bool exact)
    {
        var hit = ScoutFormations.FromFmName(fm);
        Assert.NotNull(hit);
        Assert.Equal((expected, exact), (hit!.Value.Formation.Name, hit.Value.Exact));
    }

    [Fact]
    public void EveryFmFormationCodeMaps() =>
        Assert.All(Fm27Editor.Core.Staff.StaffFormations.Codes.Where(c => c.Code != 0), c => Assert.NotNull(ScoutFormations.FromFmName(c.Name)));
}
