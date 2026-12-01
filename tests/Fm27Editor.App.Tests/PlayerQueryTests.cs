using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class PlayerQueryTests
{
    [Fact]
    public void ShortcutsAreLiftedOutAndTheRestStaysText()
    {
        var q = PlayerQuery.Parse("st u21 ca>140 arsenal");
        Assert.Equal("arsenal", q.Text);
        Assert.Equal(new[] { PlayerPosition.Striker }, q.Positions);
        Assert.Equal(21, q.MaxAge);
        Assert.Equal(141, q.MinCa);
        Assert.Null(q.MaxCa);
    }

    [Theory]
    [InlineData("pa170-190", null, null, 170, 190)]
    [InlineData("pa190-170", null, null, 170, 190)]
    [InlineData("ca<=150", null, 150, null, null)]
    [InlineData("ca<150", null, 149, null, null)]
    [InlineData("CA>=160", 160, null, null, null)]
    public void RangesOnCaAndPa(string text, int? minCa, int? maxCa, int? minPa, int? maxPa)
    {
        var q = PlayerQuery.Parse(text);
        Assert.Equal((minCa, maxCa, minPa, maxPa), (q.MinCa, q.MaxCa, q.MinPa, q.MaxPa));
        Assert.Equal("", q.Text);
    }

    [Fact]
    public void AgeAcceptsVietnameseAndEnglish()
    {
        Assert.Equal(30, PlayerQuery.Parse("tuổi>=30").MinAge);
        Assert.Equal(23, PlayerQuery.Parse("age<24").MaxAge);
        Assert.Equal((18, 18), (PlayerQuery.Parse("tuoi=18").MinAge, PlayerQuery.Parse("tuoi=18").MaxAge));
    }

    [Fact]
    public void PlainNamesAndMultiplePositions()
    {
        var name = PlayerQuery.Parse("Bukayo Saka");
        Assert.False(name.HasShortcuts);
        Assert.Equal("Bukayo Saka", name.Text);
        Assert.Equal(new[] { PlayerPosition.DefenderCentral, PlayerPosition.DefensiveMidfielder }, PlayerQuery.Parse("dc dm").Positions);
        Assert.Equal(new[] { PlayerPosition.DefenderLeft, PlayerPosition.DefenderRight }, PlayerQuery.Parse("fb").Positions);
    }

    [Fact]
    public void TighterBoundWins()
    {
        Assert.Equal(150, PlayerQuery.Lower(140, 150));
        Assert.Equal(140, PlayerQuery.Lower(140, null));
        Assert.Equal(21, PlayerQuery.Upper(23, 21));
        Assert.Null(PlayerQuery.Upper(null, null));
    }

    [Theory]
    [InlineData(1100)]
    [InlineData(1700)]
    public void QuickFilterRowRendersAndPresetSyncReachesIt(int width)
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow { Width = width, Height = 420 };
            try
            {
                main.Show(); AvaloniaTestThread.RunJobs(); main.UpdateLayout();
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(MainWindow).GetField("activeMinCa", flags)!.SetValue(main, 150);
                typeof(MainWindow).GetMethod("RenderAttrChips", flags)!.Invoke(main, null);
                var minCa = (Avalonia.Controls.NumericUpDown)typeof(MainWindow).GetField("quickMinCa", flags)!.GetValue(main)!;
                Assert.Equal(150m, minCa.Value);
                var output = Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR");
                if (!string.IsNullOrWhiteSpace(output))
                {
                    Directory.CreateDirectory(output);
                    using var image = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(width, 420), new Avalonia.Vector(96, 96));
                    image.Render(main); image.Save(Path.Combine(output, $"filters-{width}.png"));
                }
            }
            finally { main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }

    [Fact]
    public void WordsMatchInAnyOrder()
    {
        var world = new TestWorld();
        var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var module = new PlayersModule();
        var words = player.DisplayName.Split(' ');
        Assert.True(module.Matches(player, string.Join(' ', words.Reverse())));
        Assert.False(module.Matches(player, words[0] + " zzzqx"));
    }
}
