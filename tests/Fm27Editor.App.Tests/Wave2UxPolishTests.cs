using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class Wave2UxPolishTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static GameSession CreateTestSession(TestWorld world)
    {
        var ctor = typeof(GameSession).GetConstructors(Private).Single();
        return (GameSession)ctor.Invoke([world.Memory, new GameProcess(1, TestWorld.ModuleBase, 0x100000, "27", null), world.Profile, false]);
    }

    static void AttachTestSession(MainWindow main, GameSession session, params PlayerRecord[] players)
    {
        typeof(MainWindow).GetField("rows", Private)!.SetValue(main, players.Cast<object>().ToArray());
        typeof(MainWindow).GetField("nationCatalogue", Private)!.SetValue(main, Array.Empty<Fm27Editor.Core.Nations.NationRecord>());
        var backend = (EditorBackend)typeof(MainWindow).GetField("backend", Private)!.GetValue(main)!;
        typeof(EditorBackend).GetField("session", Private)!.SetValue(backend, session);
        typeof(EditorBackend).GetProperty("State")!.SetValue(backend, new ConnectionState(ConnectionStatus.Connected, "Connected (test)"));
    }

    [Fact]
    public void UnifiedSearchSupportsArrowNavigationEnterAndEmptyState()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            try
            {
                main.Show();
                AvaloniaTestThread.RunJobs();
                main.UpdateLayout();

                var overlay = (Border)typeof(MainWindow).GetField("searchOverlay", Private)!.GetValue(main)!;
                var unifiedSearch = (TextBox)typeof(MainWindow).GetField("unifiedSearch", Private)!.GetValue(main)!;
                var unifiedList = (StackPanel)typeof(MainWindow).GetField("unifiedList", Private)!.GetValue(main)!;
                var lastResults = (IList)typeof(MainWindow).GetField("lastUnifiedResults", Private)!.GetValue(main)!;
                var resultType = typeof(MainWindow).GetNestedType("UnifiedSearchResult", Private)!;
                var render = typeof(MainWindow).GetMethod("RenderCurrentUnifiedResults", Private)!;
                var selectedIdxField = typeof(MainWindow).GetField("unifiedSelectedIndex", Private)!;

                // Ctrl+K opens unified search overlay.
                main.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.K,
                    KeyModifiers = Shortcuts.Command,
                });
                Assert.True(overlay.IsVisible);

                // Non-empty query with 0 matches renders empty-state message inside unifiedList.
                unifiedSearch.Text = "zzzz_no_match_999";
                lastResults.Clear();
                render.Invoke(main, null);
                Assert.NotEmpty(unifiedList.Children);
                Assert.Empty(unifiedList.Children.OfType<Button>());
                var emptyTexts = unifiedList.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
                Assert.Contains(emptyTexts, t => t == Loc.T("No matches found", "Không tìm thấy kết quả"));

                // Up/Down navigation selects result rows and Enter activates the highlighted item.
                var picked = new List<string>();
                lastResults.Add(Activator.CreateInstance(resultType, "PLAYER", "Alpha", "Club A", 100, (Action)(() => picked.Add("Alpha")))!);
                lastResults.Add(Activator.CreateInstance(resultType, "CLUB", "Beta", "League B", 90, (Action)(() => picked.Add("Beta")))!);
                lastResults.Add(Activator.CreateInstance(resultType, "NATION", "Gamma", "", 80, (Action)(() => picked.Add("Gamma")))!);
                render.Invoke(main, null);

                var buttons = unifiedList.Children.OfType<Button>().ToArray();
                Assert.Equal(3, buttons.Length);
                Assert.Equal(-1, (int)selectedIdxField.GetValue(main)!);

                var down1 = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down };
                unifiedSearch.RaiseEvent(down1);
                Assert.True(down1.Handled);
                Assert.Equal(0, (int)selectedIdxField.GetValue(main)!);
                Assert.Same(UiKit.AccentSoft, buttons[0].Background);

                var down2 = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down };
                unifiedSearch.RaiseEvent(down2);
                Assert.Equal(1, (int)selectedIdxField.GetValue(main)!);
                Assert.Same(UiKit.AccentSoft, buttons[1].Background);
                Assert.Same(Brushes.Transparent, buttons[0].Background);

                var up1 = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up };
                unifiedSearch.RaiseEvent(up1);
                Assert.True(up1.Handled);
                Assert.Equal(0, (int)selectedIdxField.GetValue(main)!);

                // Down again to pick second item ("Beta") and press Enter.
                unifiedSearch.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
                var enter = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
                unifiedSearch.RaiseEvent(enter);
                Assert.True(enter.Handled);
                Assert.Equal(["Beta"], picked);
                Assert.False(overlay.IsVisible);
            }
            finally
            {
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void PlayerQuickFiltersUseCompactTokensEscapeClearsAndNumericInputsDebounce()
    {
        MainWindow? main = null;
        FieldInfo? searchVersionField = null;
        NumericUpDown? minCa = null;
        int versionBefore = 0;

        try
        {
            AvaloniaTestThread.Run(() =>
            {
                main = new MainWindow();
                main.Show();
                AvaloniaTestThread.RunJobs();
                main.UpdateLayout();

                var quickNation = (AutoCompleteBox)typeof(MainWindow).GetField("quickNation", Private)!.GetValue(main)!;
                var quickClub = (AutoCompleteBox)typeof(MainWindow).GetField("quickClub", Private)!.GetValue(main)!;
                var quickPosition = (ComboBox)typeof(MainWindow).GetField("quickPosition", Private)!.GetValue(main)!;
                minCa = (NumericUpDown)typeof(MainWindow).GetField("quickMinCa", Private)!.GetValue(main)!;
                var search = (TextBox)typeof(MainWindow).GetField("search", Private)!.GetValue(main)!;
                var grid = (DataGrid)typeof(MainWindow).GetField("grid", Private)!.GetValue(main)!;
                var activeNationField = typeof(MainWindow).GetField("activeNationality", Private)!;
                var activeClubField = typeof(MainWindow).GetField("activeClub", Private)!;
                searchVersionField = typeof(MainWindow).GetField("searchVersion", Private)!;

                Assert.Equal(UiTokens.ControlCompact, quickNation.Height);
                Assert.Equal(UiTokens.ControlCompact, quickClub.Height);
                Assert.Equal(UiTokens.ControlCompact, quickPosition.Height);
                Assert.Equal(UiTokens.ControlCompact, minCa.Height);

                // Escape clears quickNation, quickClub, and search.
                quickNation.Text = "England";
                activeNationField.SetValue(main, "England");
                var escNation = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
                quickNation.RaiseEvent(escNation);
                Assert.True(escNation.Handled);
                Assert.Equal("", quickNation.Text);
                Assert.Null(activeNationField.GetValue(main));

                quickClub.Text = "Arsenal";
                activeClubField.SetValue(main, "Arsenal");
                var escClub = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
                quickClub.RaiseEvent(escClub);
                Assert.True(escClub.Handled);
                Assert.Equal("", quickClub.Text);
                Assert.Null(activeClubField.GetValue(main));

                search.Text = "Mainoo";
                var escSearch = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
                search.RaiseEvent(escSearch);
                Assert.True(escSearch.Handled);
                Assert.Equal("", search.Text);

                // Key.Down on search moves handling to grid.
                var downSearch = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down };
                search.RaiseEvent(downSearch);
                Assert.True(downSearch.Handled);
                Assert.True(grid.Focusable);

                // Ctrl+F on Players view handles shortcut and focuses search.
                var ctrlF = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.F,
                    KeyModifiers = Shortcuts.Command,
                };
                main.RaiseEvent(ctrlF);
                Assert.True(ctrlF.Handled);

                // Flush any pending search TextChanged timer before testing numeric debounce isolation.
                AvaloniaTestThread.RunJobs();
            });
            Thread.Sleep(300);
            AvaloniaTestThread.Run(() =>
            {
                AvaloniaTestThread.RunJobs();

                // Rapid numeric ValueChanged edits debounce (~150ms) instead of filtering synchronously 3 times.
                versionBefore = (int)searchVersionField!.GetValue(main)!;
                minCa!.Value = 1;
                minCa.Value = 18;
                minCa.Value = 180;
                Assert.Equal(versionBefore, (int)searchVersionField.GetValue(main)!);
            });

            var wait = Stopwatch.StartNew();
            int versionAfter = versionBefore;
            while (wait.ElapsedMilliseconds < 2000)
            {
                AvaloniaTestThread.Run(() =>
                {
                    AvaloniaTestThread.RunJobs();
                    versionAfter = (int)searchVersionField!.GetValue(main)!;
                });
                if (versionAfter > versionBefore) break;
                Thread.Sleep(15);
            }

            Assert.Equal(versionBefore + 1, versionAfter);
        }
        finally
        {
            AvaloniaTestThread.Run(() =>
            {
                main?.Close();
                AvaloniaTestThread.RunJobs();
            });
        }
    }

    [Fact]
    public void ClubFinancesRendersSubTabsWithUiKitOptionTabs()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();

            try
            {
                AttachTestSession(main, session, player);
                var club = new ClubEntry(0x5000_0000, 1, "Test FC", "TFC", 0x5002_0000, []);
                var access = new ClubFieldAccess(world.Memory, world.Profile, TestWorld.ModuleBase);
                var draft = new ClubDraft(club.Address);
                var values = new Dictionary<ClubField, long>();

                typeof(MainWindow).GetMethod("RenderClubFinancesSection", Private)!.Invoke(
                    main,
                    [session, club, Array.Empty<TeamEntry>(), null, 0UL, world.Profile, access, values, draft]);

                var clubScreen = typeof(MainWindow).GetField("clubScreen", Private)!.GetValue(main)!;
                var editorPanel = (StackPanel)clubScreen.GetType().GetProperty("EditorPanel")!.GetValue(clubScreen)!;

                // OptionTabs produces a StackPanel whose first child is a WrapPanel of 25px bottom-accent tab buttons.
                var optionTabs = Assert.IsType<StackPanel>(editorPanel.Children[0]);
                var bar = Assert.IsType<WrapPanel>(optionTabs.Children[0]);
                var buttons = bar.Children.OfType<Button>().ToArray();
                Assert.True(buttons.Length >= 3);
                Assert.All(buttons, b =>
                {
                    Assert.Equal(25, b.Height);
                    Assert.Equal(new Thickness(0, 0, 0, 2), b.BorderThickness);
                    Assert.DoesNotContain("accent", b.Classes);
                });

                var sponsorsTab = buttons.Single(b => Equals(b.Content, Loc.S(ClubFieldInfo.SectionTitle(ClubSection.Sponsors))));
                sponsorsTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                var selectedSub = (ClubSection)typeof(MainWindow).GetField("selectedFinanceSubSection", Private)!.GetValue(main)!;
                Assert.Equal(ClubSection.Sponsors, selectedSub);
            }
            finally
            {
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }
}
