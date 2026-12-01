using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class ScoutReportTests
{
    static PlayerRecord Striker(ulong address, short ca, int familiarity = 20) => new()
    {
        Address = address, VtableRva = 1, CurrentAbility = ca, PotentialAbility = 180, Height = 180,
        HomeReputation = 1, CurrentReputation = 1, WorldReputation = 1,
        RawAttributes = Enumerable.Repeat((byte)50, 64).ToArray(), AttributeScale = 5,
        Positions = Enum.GetValues<PlayerPosition>().Select(p => (byte)(p == PlayerPosition.Striker ? familiarity : 1)).ToArray(),
        Personality = new byte[8],
    };

    [Fact]
    public void CaRankCountsOnlyAccomplishedPlayersAtThePosition()
    {
        var me = Striker(1, 150);
        // Higher: 160, 155. Equal 150 does not rank above. 170 is excluded (familiarity 14).
        var others = new[] { Striker(2, 160), Striker(3, 155), Striker(4, 150), Striker(5, 120), Striker(6, 170, familiarity: 14) };
        Assert.Equal((3, 5), MainWindow.CaRank(me, others.Append(me), PlayerPosition.Striker));
    }

    [Fact]
    public void ReportRendersForTheLoadedPlayerWithoutWriting()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var repo = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase);
            var player = repo.Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            typeof(MainWindow).GetField("rows", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, new object[] { player });
            var build = typeof(MainWindow).GetMethod("ScoutReportPanel", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var report = (Control)build.Invoke(main, [player, new PlayerDraft(player)])!;
            var host = new Window { Width = 1400, Height = 900, Content = new ScrollViewer { Content = report } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                var texts = report.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                Assert.Contains("Điểm vai trò (ước tính)", texts);
                Assert.Contains("#1 / 1", texts);
                var output = Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR");
                if (!string.IsNullOrWhiteSpace(output))
                {
                    Directory.CreateDirectory(output);
                    using var image = new RenderTargetBitmap(new PixelSize(1400, 900), new Vector(96, 96));
                    image.Render(host); image.Save(Path.Combine(output, "scout-report-1400.png"));
                }
                Assert.Equal(player.CurrentAbility, repo.Reload(player.Address)!.CurrentAbility);
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }
}
