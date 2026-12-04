using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class Wave1UiBugFixTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static GameSession CreateTestSession(TestWorld world)
    {
        var ctor = typeof(GameSession).GetConstructors(Private).Single();
        return (GameSession)ctor.Invoke([world.Memory, new GameProcess(1, TestWorld.ModuleBase, 0x100000, "27", null), world.Profile, false]);
    }

    static void AttachTestSession(MainWindow main, TestWorld world, GameSession session, params PlayerRecord[] players)
    {
        typeof(MainWindow).GetField("rows", Private)!.SetValue(main, players.Cast<object>().ToArray());
        typeof(MainWindow).GetField("nationCatalogue", Private)!.SetValue(main, Array.Empty<Fm27Editor.Core.Nations.NationRecord>());
        var backend = (EditorBackend)typeof(MainWindow).GetField("backend", Private)!.GetValue(main)!;
        typeof(EditorBackend).GetField("session", Private)!.SetValue(backend, session);
        typeof(EditorBackend).GetProperty("State")!.SetValue(backend, new ConnectionState(ConnectionStatus.Connected, "Connected (test)"));
    }

    static PlayerRecord SyntheticPlayer(ulong address, int id, string name, short ca, short pa)
    {
        var raw = Enumerable.Repeat((byte)70, 64).ToArray();
        var positions = Enumerable.Repeat((byte)20, Enum.GetValues<PlayerPosition>().Length).ToArray();
        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = id,
            FirstName = name,
            LastName = $"#{id}",
            CurrentAbility = ca,
            PotentialAbility = pa,
            Height = 180,
            HomeReputation = 5000,
            CurrentReputation = 5000,
            WorldReputation = 5000,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = Enumerable.Repeat((byte)14, 8).ToArray(),
            Gender = Fm27Editor.Core.Offsets.Gender.Men,
        };
    }

    [Fact]
    public void PotentialScoutShowsComparingWhileLoadingThenUpdatesStatesAndOpensClickedPlayer()
    {
        MainWindow? main = null;
        Window? host = null;
        Control? panel = null;
        DataGrid[] tables = [];
        ContentControl[] stateOverlays = [];
        PlayerRecord? target = null;
        GameSession? session = null;

        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                session = CreateTestSession(world);
                var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                target = SyntheticPlayer(0x1000_9000, 99001, "Match Candidate", 148, 172);
                main = new MainWindow();
                AttachTestSession(main, world, session, player, target);
                panel = (Control)typeof(MainWindow).GetMethod("PotentialScoutPanel", Private)!.Invoke(main, [player])!;
                host = new Window { Width = 1200, Height = 900, Content = new ScrollViewer { Content = panel } };

                host.Show();
                host.UpdateLayout();

                tables = panel.GetVisualDescendants().OfType<DataGrid>().ToArray();
                Assert.Equal(3, tables.Length);

                // Every table (now, future, legends) is wrapped in ScreenLayout.TableState and remains visible while Task.Run runs.
                stateOverlays = tables.Select(t => ((Grid)t.Parent!).Children.OfType<ContentControl>().Single()).ToArray();
                Assert.All(stateOverlays, s => Assert.True(s.IsVisible));
            });

            var wait = Stopwatch.StartNew();
            bool ready = false;
            while (!ready && wait.ElapsedMilliseconds < 5000)
            {
                AvaloniaTestThread.Run(() =>
                {
                    AvaloniaTestThread.RunJobs();
                    ready = tables[0].ItemsSource is not null && tables[2].ItemsSource is not null;
                });
                if (!ready) Thread.Sleep(5);
            }

            AvaloniaTestThread.Run(() =>
            {
                Assert.True(ready, "PotentialScoutPanel did not finish loading within 5s.");

                var nowRows = tables[0].ItemsSource!.Cast<object>().ToArray();
                var legendRows = tables[2].ItemsSource!.Cast<object>().ToArray();
                Assert.NotEmpty(nowRows);
                Assert.NotEmpty(legendRows);
                Assert.False(stateOverlays[0].IsVisible);
                Assert.False(stateOverlays[2].IsVisible);

                var playerProp = nowRows[0].GetType().GetProperty("Player")!;
                Assert.Same(target, playerProp.GetValue(nowRows[0]));

                var playerTabs = (IList)typeof(MainWindow).GetField("playerTabs", Private)!.GetValue(main)!;
                Assert.Empty(playerTabs);

                tables[0].SelectedItem = nowRows[0];
                tables[0].Focus();
                AvaloniaTestThread.RunJobs();
                tables[0].RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                AvaloniaTestThread.RunJobs();

                Assert.Single(playerTabs);
            });
        }
        finally
        {
            AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); session?.Dispose(); AvaloniaTestThread.RunJobs(); });
        }
    }

    [Fact]
    public void PotentialScoutShowsEmptyStateWhenNoComparisonCandidatesMatch()
    {
        MainWindow? main = null;
        Window? host = null;
        DataGrid[] tables = [];
        ContentControl[] stateOverlays = [];

        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                main = new MainWindow();
                typeof(MainWindow).GetField("rows", Private)!.SetValue(main, new object[] { player });
                var panel = (Control)typeof(MainWindow).GetMethod("PotentialScoutPanel", Private)!.Invoke(main, [player])!;
                host = new Window { Width = 1200, Height = 900, Content = new ScrollViewer { Content = panel } };
                host.Show();
                host.UpdateLayout();

                tables = panel.GetVisualDescendants().OfType<DataGrid>().ToArray();
                stateOverlays = tables.Select(t => ((Grid)t.Parent!).Children.OfType<ContentControl>().Single()).ToArray();
            });

            var wait = Stopwatch.StartNew();
            bool ready = false;
            while (!ready && wait.ElapsedMilliseconds < 5000)
            {
                AvaloniaTestThread.Run(() =>
                {
                    AvaloniaTestThread.RunJobs();
                    ready = tables[0].ItemsSource is not null && tables[2].ItemsSource is not null;
                });
                if (!ready) Thread.Sleep(5);
            }

            AvaloniaTestThread.Run(() =>
            {
                Assert.True(ready);
                Assert.True(stateOverlays[0].IsVisible);
                Assert.True(stateOverlays[1].IsVisible);
                Assert.False(stateOverlays[2].IsVisible);
            });
        }
        finally
        {
            AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); AvaloniaTestThread.RunJobs(); });
        }
    }

    [Fact]
    public void PreferredMovesButtonsMeetCompactHeightClearMovesToCardHeaderAndEscapeClearsSearch()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            AttachTestSession(main, world, session, player);

            var panel = (Control)typeof(MainWindow).GetMethod("PreferredMovesPanel", Private)!.Invoke(main, [player])!;
            var host = new Window { Width = 1360, Height = 900, Content = new ScrollViewer { Content = panel } };
            try
            {
                host.Show();
                AvaloniaTestThread.RunJobs();
                host.UpdateLayout();

                // Chip buttons, reset button, clear button, and suggestion "+ ..." buttons must not be clipped at 24px.
                var actionButtons = panel.GetVisualDescendants().Where(v => v.GetType() == typeof(Button)).Cast<Button>().ToArray();
                Assert.NotEmpty(actionButtons);
                Assert.All(actionButtons, b =>
                {
                    Assert.True(b.Height >= UiTokens.ControlCompact, $"Expected button Height >= {UiTokens.ControlCompact}, got {b.Height}");
                    Assert.True(b.MinHeight >= UiTokens.ControlCompact, $"Expected button MinHeight >= {UiTokens.ControlCompact}, got {b.MinHeight}");
                });

                // Clear button ("Untick visible items") lives inside the Preferred moves card's header DockPanel.
                var clearBtn = actionButtons.Single(b => Equals(b.Content, Loc.T("Untick visible items", "Bỏ chọn các mục đang hiện")));
                Assert.IsType<DockPanel>(clearBtn.Parent);

                // The trait list lives in its own bounded ScrollViewer (MaxHeight = 520).
                var listScroll = panel.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.MaxHeight == 520);
                Assert.IsType<StackPanel>(listScroll.Content);

                // Pressing Escape inside the search TextBox clears the query.
                var searchBox = panel.GetVisualDescendants().OfType<TextBox>()
                    .Single(t => Equals(t.Watermark, Loc.T("Search preferred moves…", "Tìm thói quen…")));
                searchBox.Text = "Shots";
                var esc = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
                searchBox.RaiseEvent(esc);
                Assert.Equal("", searchBox.Text);
                Assert.True(esc.Handled);
            }
            finally
            {
                host.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void ConceptPlayerPersonalityCardNavigatesToHiddenAttributesSubtab()
    {
        Assert.Equal("Information", MainWindow.PlayerGroupKey("Hidden"));
        Assert.Equal(["Ability", "Hidden"], MainWindow.InformationPath("Hidden"));

        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();

            try
            {
                main.Show();
                AvaloniaTestThread.RunJobs();
                AttachTestSession(main, world, session, player);
                typeof(MainWindow).GetMethod("ShowDetailTab", Private)!.Invoke(main, [player]);
                AvaloniaTestThread.RunJobs();
                main.UpdateLayout();

                var personalityCard = main.GetVisualDescendants().OfType<Button>()
                    .Single(b => Equals(Avalonia.Automation.AutomationProperties.GetName(b), Loc.T("Edit Personality & Reputation", "Sửa Tính cách & Danh tiếng")));
                personalityCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                AvaloniaTestThread.RunJobs();
                main.UpdateLayout();

                var hiddenHeading = Loc.T("Hidden attributes & Personality", "Chỉ số ẩn & Tính cách");
                Assert.Contains(main.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == hiddenHeading && t.IsEffectivelyVisible);
            }
            finally
            {
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void MainWindowMountsSortAndExportControls()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            try
            {
                main.Show();
                AvaloniaTestThread.RunJobs();
                main.UpdateLayout();

                var sortCombo = (ComboBox)typeof(MainWindow).GetField("sortCombo", Private)!.GetValue(main)!;
                var sortDirButton = (Button)typeof(MainWindow).GetField("sortDirButton", Private)!.GetValue(main)!;
                var exportCsvButton = (Button)typeof(MainWindow).GetField("exportCsvButton", Private)!.GetValue(main)!;
                var exportJsonButton = (Button)typeof(MainWindow).GetField("exportJsonButton", Private)!.GetValue(main)!;

                var descendants = main.GetVisualDescendants().ToHashSet();
                Assert.Contains(sortCombo, descendants);
                Assert.Contains(sortDirButton, descendants);
                Assert.Contains(exportCsvButton, descendants);
                Assert.Contains(exportJsonButton, descendants);
                Assert.False(exportCsvButton.IsEnabled);
                Assert.False(exportJsonButton.IsEnabled);
            }
            finally
            {
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }
}
