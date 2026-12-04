using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class OverviewRedesignTests
{
    [Theory]
    [InlineData(20, 8, "Left")]
    [InlineData(6, 19, "Right")]
    [InlineData(17, 16, "Either")]
    [InlineData(18, 14, "Left")]
    public void PreferredFootFollowsTheStatedRule(int left, int right, string expected) =>
        Assert.Equal(expected, MainWindow.PreferredFoot(left, right));

    [Theory]
    [InlineData(PlayerField.Condition, 8215, "82.15%")]
    [InlineData(PlayerField.MatchSharpness, 10000, "100%")]
    [InlineData(PlayerField.Morale, 16, "16/20")]
    public void ConditionValuesShowOnTheGameScale(PlayerField field, long value, string expected) =>
        Assert.Equal(expected, MainWindow.ConditionDisplay(field, value));

    [Fact]
    public void RestoreSetsFullFitnessNoJadednessAndTopMorale()
    {
        long Restored(PlayerField f) => MainWindow.RestoredValue(SquadScalarDefinitions.Descriptors.First(d => d.Field == f));
        Assert.Equal(10000, Restored(PlayerField.Condition));
        Assert.Equal(10000, Restored(PlayerField.MatchSharpness));
        Assert.Equal(0, Restored(PlayerField.Jadedness));
        Assert.Equal(20, Restored(PlayerField.Morale));
    }

    [Theory]
    [InlineData("Notes", "Career Plans")]
    [InlineData("Work Permit", "Work Permit")]
    [InlineData("Languages", "Languages")]
    public void OldProfileLinksLandOnTheFiveReferenceTabs(string key, string tab) =>
        Assert.Equal(new[] { "Profile", tab }, MainWindow.InformationPath(key));

    [Fact]
    public void UnderlinedTabsSelectByKeyLikeFilledOnes()
    {
        AvaloniaTestThread.Run(() =>
        {
            var tabs = WorkspaceTabs.Create(new[] { new WorkspaceTabs.Page("Personal", () => new Panel(), "Personal"), new WorkspaceTabs.Page("Career", () => new TextBlock { Text = "career" }, "Career Plans") }, underline: true);
            var host = new Window { Width = 600, Height = 300, Content = tabs };
            try
            {
                host.Show();
                Assert.True(WorkspaceTabs.TrySelectPath(tabs, "Career Plans"));
                AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                Assert.Contains(tabs.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "career" && t.IsEffectivelyVisible);
            }
            finally { host.Close(); }
        });
    }

    [Fact]
    public void AbilityTilesUseThreeDistinctTones()
    {
        var tones = new[] { "RCA", "CA", "PA" }.Select(l => ConceptUi.MetricTone(l).Accent).ToArray();
        Assert.Equal(3, tones.Distinct().Count());
    }

    [Theory]
    [InlineData(1100)]
    [InlineData(1500)]
    public void OverviewShowsHighlightsInsideTheirCardsAndDoesNotWrite(int width)
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var repo = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase);
            var player = repo.Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            var build = typeof(MainWindow).GetMethod("ConceptPlayerOverview", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var overview = (Control)build.Invoke(main, [player, new PlayerDraft(player), (Action)(() => { })])!;
            var host = new Window { Width = width, Height = 900, Content = new ScrollViewer { Content = overview } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                // Three groups of six highlights, each a value pill holding 1–20.
                var pills = overview.GetVisualDescendants().OfType<Border>()
                    .Where(b => b.Width == 30 && b.Child is TextBlock t && int.TryParse(t.Text, out _)).ToArray();
                Assert.True(pills.Length >= 18, $"expected at least 18 value pills, found {pills.Length}");
                var outside = pills.Select(p => int.Parse(((TextBlock)p.Child!).Text!)).Where(v => v is < 1 or > 20).ToArray();
                Assert.True(outside.Length == 0, $"values outside 1–20: {string.Join(",", outside)}; personality {string.Join(",", player.Personality)}");
                // Every card stays inside the page width.
                foreach (var card in overview.GetVisualDescendants().OfType<Border>().Where(b => b.CornerRadius.TopLeft > 0 && b.Bounds.Width > 200))
                {
                    var origin = card.TranslatePoint(new Point(0, 0), overview)!.Value;
                    Assert.True(origin.X + card.Bounds.Width <= overview.Bounds.Width + 1, $"card overflows at {width}px");
                }
                var output = Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR");
                if (!string.IsNullOrWhiteSpace(output))
                {
                    Directory.CreateDirectory(output);
                    using var image = new RenderTargetBitmap(new PixelSize(width, 900), new Vector(96, 96));
                    image.Render(host); image.Save(Path.Combine(output, $"overview-{width}.png"));
                }
                var header = typeof(MainWindow).GetMethod("ConceptPlayerHeader", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var commands = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = {
                    ConceptUi.Metric("RCA", new TextBlock { Text = "150" }), ConceptUi.Metric("CA", new TextBlock { Text = player.CurrentAbility.ToString() }), ConceptUi.Metric("PA", new TextBlock { Text = player.PotentialAbility.ToString() }) } };
                host.Content = header.Invoke(main, [player, new WrapPanel(), commands, new Border { Width = 94, Height = 94 }]);
                AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                Assert.Contains(((Control)host.Content!).GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Preferred foot");
                if (!string.IsNullOrWhiteSpace(output))
                {
                    using var image = new RenderTargetBitmap(new PixelSize(width, 160), new Vector(96, 96));
                    image.Render(host); image.Save(Path.Combine(output, $"header-{width}.png"));
                }
                Assert.Equal(player.CurrentAbility, repo.Reload(player.Address)!.CurrentAbility);
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }

    [Fact]
    public void ClassifyHighlight_identifies_key_highest_both_and_regular_attributes()
    {
        var primary = new HashSet<PlayerAttribute> { PlayerAttribute.Passing, PlayerAttribute.Composure };

        Assert.Equal(MainWindow.HighlightTag.KeyAndHighest, MainWindow.ClassifyHighlight(PlayerAttribute.Composure, 18, 18, primary));
        Assert.Equal(MainWindow.HighlightTag.Highest, MainWindow.ClassifyHighlight(PlayerAttribute.Bravery, 18, 18, primary));
        Assert.Equal(MainWindow.HighlightTag.Key, MainWindow.ClassifyHighlight(PlayerAttribute.Passing, 16, 18, primary));
        Assert.Equal(MainWindow.HighlightTag.None, MainWindow.ClassifyHighlight(PlayerAttribute.Heading, 11, 18, primary));
    }

    [Fact]
    public void OverviewHighlights_render_left_accent_lines_for_key_and_highest_attributes()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var repo = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase);
            var player = repo.Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            var build = typeof(MainWindow).GetMethod("ConceptPlayerOverview", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var overview = (Control)build.Invoke(main, [player, new PlayerDraft(player), (Action)(() => { })])!;
            var host = new Window { Width = 1100, Height = 900, Content = new ScrollViewer { Content = overview } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                var accentedRows = overview.GetVisualDescendants().OfType<Border>()
                    .Where(b => b.BorderThickness == new Thickness(3, 0, 0, 0) && b.BorderBrush != Avalonia.Media.Brushes.Transparent)
                    .ToArray();
                Assert.NotEmpty(accentedRows);
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }
}
