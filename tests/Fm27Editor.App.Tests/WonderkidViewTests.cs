using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class WonderkidViewTests
{
    [Fact]
    public void SquadBuilderIsAMainModuleAndDefaultsToAllLoadedPlayers()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            try
            {
                var modules = (System.Collections.IDictionary)typeof(MainWindow).GetField("moduleRoots", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
                Assert.True(modules.Contains("Squad Builder"));
                var world = new TestWorld();
                var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                var panel = (Control)typeof(MainWindow).GetMethod("SquadBuilderPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, new object?[] { player })!;
                var host = new Window { Content = panel }; host.Show(); AvaloniaTestThread.RunJobs();
                try
                {
                    var scope = panel.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemsSource is string[] s && s.Contains("Toàn bộ dữ liệu đã tải"));
                    Assert.Equal("Toàn bộ dữ liệu đã tải", scope.SelectedItem);
                    Assert.Contains(panel.GetVisualDescendants().OfType<TabControl>().SelectMany(t => t.Items.Cast<TabItem>()), t => Equals(t.Header, "Đội trẻ"));
                }
                finally { host.Close(); }
            }
            finally { main.Close(); }
        });
    }
    [Fact]
    public void PreviewAndSquadPitchRenderAndScoutingDoesNotWriteToGame()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var repo = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase);
            var player = repo.Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            typeof(MainWindow).GetField("rows", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, new object[] { player });
            Control Build(string name, params object[] args) => (Control)typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, args)!;
            var host = new Window { Width = 1050, Height = 780 };
            try
            {
                var preview = Build("WonderkidPanel", player, new PlayerDraft(player));
                host.Content = new ScrollViewer { Content = preview }; host.Show(); AvaloniaTestThread.RunJobs();
                var button = preview.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Random / xem trước"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); host.UpdateLayout();
                Assert.NotEmpty(preview.GetVisualDescendants().OfType<DataGrid>().Single().ItemsSource!.Cast<object>());
                Assert.All(preview.GetVisualDescendants().OfType<NumericUpDown>(), n => Assert.False(n.ShowButtonSpinner));
                var output = Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR");
                void Capture(string name)
                {
                    if (string.IsNullOrWhiteSpace(output)) return;
                    Directory.CreateDirectory(output);
                    using var image = new RenderTargetBitmap(new PixelSize(1050, 780), new Vector(96, 96));
                    image.Render(host); image.Save(Path.Combine(output, name));
                }
                Capture("wonderkid.png");
                var squad = Build("SquadBuilderPanel", player);
                host.Content = new ScrollViewer { Content = squad }; AvaloniaTestThread.RunJobs();
                var pitch = squad.GetVisualDescendants().OfType<Canvas>().First(c => c.Children.OfType<Button>().Count() == 11);
                Assert.All(pitch.Children.OfType<Button>(), b => Assert.InRange(Canvas.GetLeft(b) + b.Width, 1, pitch.Width));
                Assert.All(pitch.Children.OfType<Button>(), b => Assert.InRange(Canvas.GetTop(b) + b.Height, 1, pitch.Height));
                Capture("squad-builder.png");
                host.Content = Build("PotentialScoutPanel", player); AvaloniaTestThread.RunJobs(); Capture("potential-scout.png");
                Assert.Equal(153, repo.Reload(player.Address)!.CurrentAbility);
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }
}
