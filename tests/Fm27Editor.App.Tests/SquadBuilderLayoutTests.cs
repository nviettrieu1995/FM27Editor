using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class SquadBuilderLayoutTests
{
    [Theory]
    [InlineData(1600, true)]
    [InlineData(1100, true)]
    [InlineData(900, false)]
    public void Desktop_keeps_filters_pitch_and_candidates_visible_without_horizontal_overflow(int width, bool filtersBeside)
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            var panel = (Control)typeof(MainWindow).GetMethod("SquadBuilderPanel", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(main, new object?[] { player })!;
            var host = new Window { Width = width, Height = 1000, Content = new ScrollViewer { Content = panel,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout(); AvaloniaTestThread.RunJobs();
                var workspace = panel.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "ScoutWorkspace");
                var split = panel.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "ScoutPitchAndCandidates");
                var filters = workspace.Children[0];
                var pages = workspace.Children[1];
                Assert.Equal(filtersBeside ? 1 : 0, Grid.GetColumn(pages));
                Assert.Equal(filtersBeside ? 0 : 1, Grid.GetRow(pages));
                Assert.Equal(1, Grid.GetColumn(split.Children[1]));
                Assert.True(split.Children[0].Bounds.Width >= 280);
                var formation = panel.GetVisualDescendants().OfType<ComboBox>().Single(c =>
                    c.ItemsSource is string[] choices && choices.SequenceEqual(ScoutFormations.All.Select(f => f.Name)));
                for (int f = 0; f < ScoutFormations.All.Count; f++)
                {
                    formation.SelectedIndex = f; AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                    var pitch = panel.GetVisualDescendants().OfType<Canvas>().Single(c => c.Children.OfType<Button>().Count() == 11);
                    var slots = pitch.Children.OfType<Button>().ToArray();
                    for (int i = 0; i < slots.Length; i++)
                    {
                        var bounds = new Rect(Canvas.GetLeft(slots[i]), Canvas.GetTop(slots[i]), slots[i].Width, slots[i].Height);
                        Assert.True(new Rect(0, 0, pitch.Width, pitch.Height).Contains(bounds));
                        for (int j = i + 1; j < slots.Length; j++)
                            Assert.False(bounds.Intersects(new Rect(Canvas.GetLeft(slots[j]), Canvas.GetTop(slots[j]), slots[j].Width, slots[j].Height)));
                    }
                }
                formation.SelectedIndex = 0; AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                foreach (var part in new[] { filters, pages, split.Children[0], split.Children[1] })
                {
                    var origin = part.TranslatePoint(default, host)!.Value;
                    Assert.True(origin.X >= 0 && origin.X + part.Bounds.Width <= width + 1,
                        $"{part.GetType().Name}: {origin.X} + {part.Bounds.Width} exceeds {width}");
                }
                if (Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR") is { Length: > 0 } output)
                {
                    Directory.CreateDirectory(output);
                    using var image = new RenderTargetBitmap(new PixelSize(width, 1000), new Vector(96, 96));
                    image.Render(host); image.Save(Path.Combine(output, $"squad-layout-{width}.png"));
                }
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }
}
