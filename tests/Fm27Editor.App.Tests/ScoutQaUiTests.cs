using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class ScoutQaUiTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static Button Button(Control panel, string name) => panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, name));
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    [Fact] public void EditingFmBaseSourceInvalidatesThePreviouslySelectedTactic()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            var panel = (Control)typeof(MainWindow).GetMethod("FmBaseLibraryPanel", Private)!.Invoke(main, new object[] { (Action<string>)(_ => { }) })!;
            var host = new Window { Content = panel, Width = 1100, Height = 700 };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs();
                var choices = panel.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemsSource is IEnumerable<CommunityTactic> entries && entries.Count() == 4);
                choices.SelectedIndex = 0;
                Assert.True(Button(panel, "Use formation for scouting").IsEnabled);
                panel.GetVisualDescendants().OfType<TextBox>().Single(t => Equals(t.Watermark, "FMBase tactics thread link")).Text = "https://fm-base.co.uk/threads/different.2/";
                Assert.Null(choices.SelectedItem);
                Assert.False(Button(panel, "Use formation for scouting").IsEnabled);
            }
            finally { host.Close(); main.Close(); }
        });
    }

    [Fact] public void FormationChangeClearsThePreviouslySelectedCandidateExplanation()
    {
        MainWindow? main = null; Window? host = null; Control? panel = null; DataGrid? grid = null; PlayerRecord? player = null;
        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                main = new MainWindow();
                typeof(MainWindow).GetField("rows", Private)!.SetValue(main, new object[] { player });
                panel = (Control)typeof(MainWindow).GetMethod("SquadBuilderPanel", Private)!.Invoke(main, new object?[] { player })!;
                host = new Window { Content = panel, Width = 1100, Height = 820 };
                host.Show(); host.UpdateLayout();
                var striker = panel.GetVisualDescendants().OfType<Canvas>().SelectMany(c => c.Children.OfType<Button>()).Single(b => b.Content is Grid cellGrid && cellGrid.Children[0] is StackPanel token && string.Join("\n", token.Children.OfType<TextBlock>().Select(x => x.Text)) == "ST\nAF (A)");
                Click(striker); host.UpdateLayout();
                grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
            });
            // Yield the UI thread between checks: pumping RunJobs inside an active render/layout callback can deadlock the compositor.
            var wait = System.Diagnostics.Stopwatch.StartNew(); bool ready = false;
            while (!ready && wait.ElapsedMilliseconds < 5000)
            {
                AvaloniaTestThread.Run(() => ready = grid!.ItemsSource is not null);
                if (!ready) Thread.Sleep(5);
            }
            AvaloniaTestThread.Run(() =>
            {
                Assert.NotNull(grid!.ItemsSource);
                grid.SelectedIndex = 0;
                Assert.Contains(panel!.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == player!.DisplayName && t.FontSize == 17 /* analysis header, not a table cell */);
                var formation = panel!.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] entries && entries.Contains("4-4-2"));
                formation.SelectedItem = "4-4-2";
                Assert.DoesNotContain(panel!.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == player!.DisplayName && t.FontSize == 17 /* analysis header, not a table cell */);
                Assert.False(Button(panel!, "Stop search").IsEnabled);
            });
        }
        finally { AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); }); }
    }
    [Fact] public void SquadModuleFitsDefaultWidthAndCaColumnsCanDisplayThreeDigits()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            try
            {
                typeof(MainWindow).GetField("rows", Private)!.SetValue(main, new object[] { player });
                typeof(MainWindow).GetMethod("EnsureSquadBuilderModule", Private)!.Invoke(main, null);
                var module = (ContentControl)typeof(MainWindow).GetField("squadBuilderModule", Private)!.GetValue(main)!;
                var viewer = Assert.IsType<ScrollViewer>(module.Content);
                Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, viewer.HorizontalScrollBarVisibility);
                var host = new Window { Content = module, Width = 1100, Height = 820 };
                try
                {
                    host.Show(); AvaloniaTestThread.RunJobs();
                    var grid = module.GetVisualDescendants().OfType<DataGrid>().Single();
                    Assert.All(grid.Columns.Where(c => Equals(c.Header, "CA") || Equals(c.Header, "PA")), c => Assert.True(c.Width.Value >= 55));
                    Assert.True(grid.Columns.Single(c => Equals(c.Header, "Score")).Width.Value >= 70);
                }
                finally { host.Close(); }
            }
            finally { main.Close(); }
        });
    }
}
