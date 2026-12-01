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
}
