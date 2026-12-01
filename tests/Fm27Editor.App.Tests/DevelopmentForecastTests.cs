using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class DevelopmentForecastTests
{
    static PlayerRecord Player(int pa) => new()
    {
        Address = 0x1000, VtableRva = 1, CurrentAbility = 100, PotentialAbility = (short)pa, Height = 180,
        HomeReputation = 1, CurrentReputation = 1, WorldReputation = 1,
        RawAttributes = Enumerable.Repeat((byte)50, 64).ToArray(), AttributeScale = 5,
        Positions = Enum.GetValues<PlayerPosition>().Select(p => (byte)(p == PlayerPosition.Striker ? 20 : 1)).ToArray(),
        Personality = new byte[8],
    };
    static RoleDefinition Role => RoleScores.All.Single(r => r.Code == "AF (A)");

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(90)]   // below CA 100
    public void NoProjectionWithoutAUsablePa(int pa) =>
        Assert.Null(MainWindow.ProjectedRoleAttributes(Player(pa), Role));

    [Fact]
    public void PaEqualToCaProjectsNoChange()
    {
        var rows = MainWindow.ProjectedRoleAttributes(Player(100), Role)!;
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(r.Now, r.Projected));
    }

    [Fact]
    public void PageRendersWithoutWriting()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var repo = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase);
            var player = repo.Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            var build = typeof(MainWindow).GetMethod("DevelopmentForecastPanel", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var page = (Control)build.Invoke(main, [player, new PlayerDraft(player)])!;
            var host = new Window { Width = 1400, Height = 900, Content = new ScrollViewer { Content = page } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Projected*");
                var output = Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR");
                if (!string.IsNullOrWhiteSpace(output))
                {
                    Directory.CreateDirectory(output);
                    using var image = new RenderTargetBitmap(new PixelSize(1400, 900), new Vector(96, 96));
                    image.Render(host); image.Save(Path.Combine(output, "development-1400.png"));
                }
                Assert.Equal(player.CurrentAbility, repo.Reload(player.Address)!.CurrentAbility);
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }
}
