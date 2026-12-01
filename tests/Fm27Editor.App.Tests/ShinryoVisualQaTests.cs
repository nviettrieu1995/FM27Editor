using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

/// <summary>Renders the reference pages at three widths in both themes; asserts nothing spills sideways.</summary>
public class ShinryoVisualQaTests
{
    [Theory]
    [InlineData("ConceptPlayerOverview", 900)]
    [InlineData("ConceptPlayerOverview", 1500)]
    [InlineData("ScoutReportPanel", 900)]
    [InlineData("ScoutReportPanel", 1100)]
    [InlineData("DevelopmentForecastPanel", 900)]
    [InlineData("DevelopmentForecastPanel", 1100)]
    public void PagesFitTheirWidthInBothThemes(string page, int width)
    {
        string settings = Path.Combine(Path.GetTempPath(), $"fm27-theme-{Guid.NewGuid():N}.txt");
        AppTheme.SettingPathOverride = settings;
        try
        {
            foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Light })
                AvaloniaTestThread.Run(() =>
                {
                    AppTheme.Set(mode);
                    var world = new TestWorld();
                    var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                    var main = new MainWindow();
                    typeof(MainWindow).GetField("rows", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, new object[] { player });
                    var method = typeof(MainWindow).GetMethod(page, BindingFlags.Instance | BindingFlags.NonPublic)!;
                    object[] args = method.GetParameters().Length == 3 ? [player, new PlayerDraft(player), (Action)(() => { })] : [player, new PlayerDraft(player)];
                    var content = (Control)method.Invoke(main, args)!;
                    var host = new Window { Width = width, Height = 900, Content = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } };
                    try
                    {
                        host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                        foreach (var control in content.GetVisualDescendants().OfType<Control>().Where(c => c.TemplatedParent is null && c is not Viewbox && c.GetType().Name != "ViewboxContainer" && !c.GetVisualAncestors().OfType<Viewbox>().Any() && c.IsEffectivelyVisible && c.Bounds.Width > 0))
                        {
                            var origin = control.TranslatePoint(new Point(0, 0), content);
                            if (origin is { } o) Assert.True(o.X + control.Bounds.Width <= content.Bounds.Width + 1.5,
                                $"{page} {mode} {width}px: {control.GetType().Name} '{(control as TextBlock)?.Text}' ends at {o.X + control.Bounds.Width:0} > {content.Bounds.Width:0}");
                        }
                        // Text squeezed to nothing inside a card does not spill, so check it separately.
                        foreach (var text in content.GetVisualDescendants().OfType<TextBlock>().Where(t => t.TemplatedParent is null && t.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(t.Text)))
                            Assert.True(text.Bounds.Width >= 4, $"{page} {mode} {width}px: '{text.Text}' squeezed to {text.Bounds.Width:0}px");
                        var output = Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR");
                        if (!string.IsNullOrWhiteSpace(output))
                        {
                            Directory.CreateDirectory(output);
                            using var image = new RenderTargetBitmap(new PixelSize(width, 900), new Vector(96, 96));
                            image.Render(host); image.Save(Path.Combine(output, $"qa-{page}-{width}-{mode}.png".ToLowerInvariant()));
                        }
                    }
                    finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
                });
        }
        finally
        {
            AvaloniaTestThread.Run(() => AppTheme.Set(ThemeMode.Dark));
            AppTheme.SettingPathOverride = null;
            try { File.Delete(settings); } catch (IOException) { }
        }
    }
}
