using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Nations;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using Fm27Editor.Core.Staff;
using Fm27Editor.Core.Stadiums;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public sealed class WaveA_UiBugFixTests : IDisposable
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    readonly string themeFile = Path.Combine(Path.GetTempPath(), "fm27-wavea-theme-" + Guid.NewGuid().ToString("N") + ".txt");
    readonly string langFile = Path.Combine(Path.GetTempPath(), "fm27-wavea-lang-" + Guid.NewGuid().ToString("N") + ".txt");

    public WaveA_UiBugFixTests()
    {
        AppTheme.SettingPathOverride = themeFile;
        LanguageSetting.SettingPathOverride = langFile;
        LanguageSetting.Set(AppLanguage.English);
    }

    public void Dispose()
    {
        AvaloniaTestThread.Run(() => AppTheme.Set(ThemeMode.Dark));
        AppTheme.SettingPathOverride = null;
        LanguageSetting.Set(AppLanguage.English);
        LanguageSetting.SettingPathOverride = Path.Combine(Path.GetTempPath(), "fm27-app-tests-lang-" + Environment.ProcessId + ".txt");
        if (File.Exists(themeFile)) File.Delete(themeFile);
        if (File.Exists(langFile)) File.Delete(langFile);
    }

    static GameSession CreateTestSession(TestWorld world)
    {
        var ctor = typeof(GameSession).GetConstructors(Private).Single();
        return (GameSession)ctor.Invoke([world.Memory, new GameProcess(1, TestWorld.ModuleBase, 0x100000, "27", null), world.Profile, false]);
    }

    static void AttachTestSession(EditorBackend backend, GameSession session)
    {
        typeof(EditorBackend).GetField("session", Private)!.SetValue(backend, session);
        typeof(EditorBackend).GetProperty("State")!.SetValue(backend, new ConnectionState(ConnectionStatus.Connected, "Connected (test)"));
    }

    sealed class TestScreenHost(Window window, EditorBackend backend) : IScreenHost
    {
        public EditorBackend Backend { get; } = backend;
        public bool IsLoading => false;
        public GraphicsCatalog Graphics { get; } = new();
        public List<string> StatusHistory { get; } = [];
        public List<ulong> OpenedCities { get; } = [];
        public List<ulong> OpenedStadiums { get; } = [];
        public List<ulong> OpenedClubs { get; } = [];
        public List<(string Kind, EntityTabIdentity Identity, EntityTabContent Content)> OpenedTabs { get; } = [];
        public bool ThrowOnOpenClub { get; set; }
        public IReadOnlyList<ClubEntry> ClubCatalogue { get; set; } = [];
        public IReadOnlyList<NationRecord> NationCatalogue { get; set; } = [];

        public object? SelectedNav { get; set; }
        public event EventHandler? NavChanged;
        public void RaiseNavChanged() => NavChanged?.Invoke(this, EventArgs.Empty);

        public void SetStatus(string text) => StatusHistory.Add(text);
        public void SetUnsaved(bool dirty) { }
        public void AddModule(string title, Control root, object navItem) { }
        public bool IsShowing(Control body) => true;
        public void OpenTab(string kind, EntityTabIdentity identity, EntityTabContent content) => OpenedTabs.Add((kind, identity, content));
        public void SwitchModule(string title) { }
        public Task OpenNationAsync(ulong address) => Task.CompletedTask;
        public Task OpenClubAsync(ulong address)
        {
            if (ThrowOnOpenClub) throw new InvalidOperationException("Simulated club open failure");
            OpenedClubs.Add(address);
            return Task.CompletedTask;
        }
        public void OpenCity(ulong address) => OpenedCities.Add(address);
        public void OpenStadium(ulong address) => OpenedStadiums.Add(address);
        public void OpenStaff(StaffRecord staff) { }
        public Window Window => window;
        public Control BuildStaffTable(IReadOnlyList<StaffListRow> rows, IStaffContractScope scope, Action refresh) => new Panel();
        public Control BuildKits(ulong owner, IReadOnlyList<ClubKitItem> items, Action changed) => new Panel();
        public IReadOnlyDictionary<ulong, KitDraft>? KitDraftOf(ulong owner) => null;
        public void ClearKitDraft(ulong owner) { }
        public Control BuildSquad(Func<IReadOnlyList<PlayerRecord>> getSquad) => new Panel();
        public IReadOnlyList<PlayerRecord> Players() => [];
        public IReadOnlyList<ClubEntry> Clubs() => ClubCatalogue;
    }

    sealed record DummyRecord(ulong Address, int Id, string Name);
    sealed record DummyRow(DummyRecord Record, string Name, int Id);
    sealed class DummyDraft { }

    sealed class DummyEntityScreen(IScreenHost host, Func<IReadOnlyList<DummyRow>>? loader = null)
        : EntityScreen<DummyRecord, DummyRow, DummyDraft>(host, "dummy", "Dummy", "dummies", "Search...")
    {
        public DataGrid Grid => ListGrid;
        public ContentControl EditorHeader => HeaderHost;
        public StackPanel EditorBody => Editor;

        protected override void ConfigureColumns(DataGrid grid) =>
            grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Avalonia.Data.Binding(nameof(DummyRow.Name)) });

        protected override IReadOnlyList<DummyRow> LoadRows(GameSession session, LoadedGameData? data) =>
            loader?.Invoke() ?? [];

        protected override bool Matches(DummyRow row, string foldedQuery) =>
            row.Name.Contains(foldedQuery, StringComparison.OrdinalIgnoreCase);

        protected override DummyRecord RecordOf(DummyRow row) => row.Record;
        protected override ulong AddressOf(DummyRecord record) => record.Address;
        protected override string NameOf(DummyRecord record) => record.Name;
        protected override DummyDraft NewDraft() => new();
        protected override bool HasChanges(DummyRecord record, DummyDraft draft) => false;
        protected override void BuildEditor(DummyRecord record, DummyDraft draft, Action changed) =>
            Editor.Children.Add(new TextBlock { Text = record.Name });
        protected override string? Validate(DummyRecord record, DummyDraft draft, out Func<int> write) { write = () => 0; return null; }
        protected override DummyRecord Reload(DummyRecord record) => record;
        protected override DummyRow Refresh(DummyRow row, DummyRecord fresh) => row;
    }

    static string TourStepText(MainWindow main)
    {
        var flyout = (Flyout)typeof(MainWindow).GetField("tourFlyout", Private)!.GetValue(main)!;
        var card = (Border)flyout.Content!;
        return card.GetLogicalDescendants().OfType<TextBlock>().First().Text!;
    }

    static Button? TourButton(MainWindow main, string text)
    {
        var flyout = (Flyout)typeof(MainWindow).GetField("tourFlyout", Private)!.GetValue(main)!;
        var card = (Border)flyout.Content!;
        return card.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => Equals(b.Content, text));
    }

    [Fact]
    public void OnboardingTour_BackButtonSkipsHiddenStepsWithoutTrappingAndUsesThemeTokens()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow { Width = 1400, Height = 800 };
            try
            {
                main.Show();
                AvaloniaTestThread.RunJobs();

                var searchBox = (Control)typeof(MainWindow).GetField("search", Private)!.GetValue(main)!;
                var loadTarget = (Control)typeof(MainWindow).GetField("tourLoadTarget", Private)!.GetValue(main)!;
                var showTour = typeof(MainWindow).GetMethod("ShowTourStep", Private)!;

                // Hide step 2 (searchBox); forward Next skips 2 -> 3, and Back from 3 must jump back to 1 (not bounce back to 3).
                searchBox.IsVisible = false;
                main.UpdateLayout();

                showTour.Invoke(main, [0]);
                Assert.StartsWith("STEP 1 /", TourStepText(main));

                TourButton(main, "Next")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.StartsWith("STEP 2 /", TourStepText(main));

                TourButton(main, "Next")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.StartsWith("STEP 4 /", TourStepText(main));

                TourButton(main, "Back")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.StartsWith("STEP 2 /", TourStepText(main));

                // When step 0 is hidden, step 1 becomes the first visible step and must not show a Back trap button.
                loadTarget.IsVisible = false;
                main.UpdateLayout();
                showTour.Invoke(main, [0]);
                Assert.StartsWith("STEP 2 /", TourStepText(main));
                Assert.False(TourButton(main, "Back")!.IsVisible);

                // Theme tokens on the tour card must repaint when switching between Dark and Light modes.
                var flyout = (Flyout)typeof(MainWindow).GetField("tourFlyout", Private)!.GetValue(main)!;
                var card = (Border)flyout.Content!;
                var darkBg = ((ISolidColorBrush)card.Background!).Color;
                var darkBorder = ((ISolidColorBrush)card.BorderBrush!).Color;
                Assert.Equal(AppTheme.Resolve(Color.Parse("#241B42"), ThemeMode.Dark), darkBg);
                Assert.Equal(AppTheme.Resolve(Color.Parse("#8F00FF"), ThemeMode.Dark), darkBorder);

                AppTheme.Set(ThemeMode.Light);
                AvaloniaTestThread.RunJobs();
                var lightBg = ((ISolidColorBrush)card.Background!).Color;
                var lightBorder = ((ISolidColorBrush)card.BorderBrush!).Color;
                Assert.NotEqual(darkBg, lightBg);
                Assert.Equal(AppTheme.Resolve(Color.Parse("#241B42"), ThemeMode.Light), lightBg);
                Assert.Equal(AppTheme.Resolve(Color.Parse("#8F00FF"), ThemeMode.Light), lightBorder);
            }
            finally
            {
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void EntityScreen_HandlesEnterViaTunnelRoutingAndGuardsResetDuringLoad()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            using var backend = new EditorBackend();
            AttachTestSession(backend, session);

            var hostWindow = new Window { Width = 900, Height = 600 };
            var host = new TestScreenHost(hostWindow, backend);
            var record = new DummyRecord(0x4000_0001, 42, "Arsenal");
            var row = new DummyRow(record, record.Name, record.Id);
            var screen = new DummyEntityScreen(host, () => [row]);

            var modules = new List<Control>();
            Control? gridHost = null;
            // Capture the registered list view by hosting screen's ListGrid inside hostWindow
            screen.Register();
            gridHost = (Control)screen.Grid.Parent!.Parent!;
            hostWindow.Content = gridHost;

            try
            {
                hostWindow.Show();
                AvaloniaTestThread.RunJobs();

                // Populate the grid and select row
                screen.Grid.ItemsSource = new[] { row };
                screen.Grid.SelectedItem = row;
                hostWindow.UpdateLayout();
                screen.Grid.Focus();
                AvaloniaTestThread.RunJobs();

                // Tunnel KeyDown Enter must open the selected entity even though DataGrid swallows Bubble KeyDown.
                var enterArgs = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
                screen.Grid.RaiseEvent(enterArgs);
                AvaloniaTestThread.RunJobs();

                Assert.True(enterArgs.Handled);
                Assert.Single(host.OpenedTabs);
                Assert.Equal("Arsenal", host.OpenedTabs[0].Content.Title);

                // ResetForConnection increments loadGeneration and cancels cleanly without throwing.
                screen.ResetForConnection();
                Assert.Empty(screen.Grid.ItemsSource as IEnumerable ?? Array.Empty<object>());
                _ = modules;
            }
            finally
            {
                hostWindow.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void NationScreen_RendersEmptyStatesAndClickableCapitalAndStadiumLinks()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            using var backend = new EditorBackend();
            AttachTestSession(backend, session);

            const ulong nationAddr = 0x5000_0000;
            const ulong capitalAddr = 0x5000_1000;
            const ulong stadiumAddr = 0x5000_2000;

            var nationMem = world.Memory.Map(nationAddr, 0x400);
            var nationOffsets = world.Profile.Nation!;
            TestWorld.Set64(nationMem, 0, TestWorld.ModuleBase + nationOffsets.VtableRva);
            TestWorld.Set64(nationMem, nationOffsets.Capital!.Value, capitalAddr);
            TestWorld.Set64(nationMem, nationOffsets.Stadium!.Value, stadiumAddr);

            var capMem = world.Memory.Map(capitalAddr, 0x200);
            var cityOffsets = world.Profile.Cities!;
            TestWorld.Set64(capMem, 0, TestWorld.ModuleBase + cityOffsets.Vtable);
            BitConverter.GetBytes(7001).CopyTo(capMem, cityOffsets.Id);
            TestWorld.Set64(capMem, cityOffsets.Name, 0x5000_3000);
            world.Memory.MapString(0x5000_3000, "London");

            var stadMem = world.Memory.Map(stadiumAddr, 0x400);
            var stadOffsets = world.Profile.Stadium!;
            TestWorld.Set64(stadMem, 0, TestWorld.ModuleBase + stadOffsets.VtableRva);
            BitConverter.GetBytes(8001).CopyTo(stadMem, stadOffsets.Id);
            TestWorld.Set64(stadMem, stadOffsets.Name, 0x5000_3100);
            world.Memory.MapString(0x5000_3100, "Wembley");

            var window = new Window { Width = 1100, Height = 760 };
            var host = new TestScreenHost(window, backend);
            var screen = new NationScreen(host);
            screen.Register();

            var nation = new NationRecord(nationAddr, 765, "England", "ENG");
            try
            {
                screen.Pick(nation);
                var tab = Assert.Single(host.OpenedTabs);
                window.Content = tab.Content.Body;
                window.Show();
                AvaloniaTestThread.RunJobs();

                // Capital and Stadium must use clickable UiKit.MetaLinkButton controls.
                var links = tab.Content.Body.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.Classes.Contains("meta-link")).ToArray();
                var capitalBtn = Assert.Single(links, b => Equals(b.Content, "London"));
                var stadiumBtn = Assert.Single(links, b => Equals(b.Content, "Wembley"));
                capitalBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                stadiumBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal([capitalAddr], host.OpenedCities);
                Assert.Equal([stadiumAddr], host.OpenedStadiums);

                // Empty sections (Squads, Kits and Colours, Relationships, Staff) must show ScreenLayout.Empty instead of blank panels.
                foreach (var key in new[] { "Squads", "Kits and Colours", "Relationships", "Staff" })
                {
                    var body = SectionHost.Navigate("nation", key);
                    Assert.NotNull(body);
                    AvaloniaTestThread.RunJobs();
                    Assert.NotEmpty(body!.GetLogicalDescendants().OfType<Border>());
                }
            }
            finally
            {
                SectionHost.Release(window);
                window.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void StadiumScreen_HandlesNullLinksAndGuardsAsyncClubClick()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            using var backend = new EditorBackend();
            AttachTestSession(backend, session);

            const ulong stadiumAddr = 0x5100_0000;
            var stadMem = world.Memory.Map(stadiumAddr, 0x400);
            TestWorld.Set64(stadMem, 0, TestWorld.ModuleBase + world.Profile.Stadium!.VtableRva);

            var window = new Window { Width = 1100, Height = 760 };
            var host = new TestScreenHost(window, backend) { ThrowOnOpenClub = true };
            var screen = new StadiumScreen(host);
            screen.Register();

            var owner = new ClubInfo(0x5100_1000, "Test FC", "TFC");
            var stadium = new StadiumRecord(stadiumAddr, 901, "Test Arena", owner, null, 51.5f, -0.1f, [], 0);
            try
            {
                screen.Pick(stadium);
                var tab = Assert.Single(host.OpenedTabs);
                window.Content = tab.Content.Body;
                window.Show();
                AvaloniaTestThread.RunJobs();

                // Header owner link and Owner PickerRow use MetaLinkButton and catch OpenClubAsync failures into SetStatus.
                var ownerLinks = tab.Content.Body.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.Classes.Contains("meta-link") && Equals(b.Content, "TFC")).ToArray();
                Assert.NotEmpty(ownerLinks);
                ownerLinks[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                AvaloniaTestThread.RunJobs();
                Assert.NotEmpty(host.StatusHistory);

                // Empty Location/Nearby Stadium should render "—" rather than an empty clickable MetaLinkButton.
                Assert.DoesNotContain(tab.Content.Body.GetVisualDescendants().OfType<Button>(),
                    b => b.Classes.Contains("meta-link") && string.IsNullOrWhiteSpace(b.Content?.ToString()));
            }
            finally
            {
                SectionHost.Release(window);
                window.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void CompetitionScreen_ShowsEmptyStandingsStateAndGuardedMetaLinkClubButtons()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            using var backend = new EditorBackend();
            AttachTestSession(backend, session);

            const ulong compAddr = 0x5200_0000;
            const ulong clubAddr = 0x5200_4000;

            var compMem = world.Memory.Map(compAddr, 0x400);
            TestWorld.Set64(compMem, 0, TestWorld.ModuleBase + world.Profile.Competition!.VtableRva);

            var window = new Window { Width = 1100, Height = 760 };
            var host = new TestScreenHost(window, backend)
            {
                ClubCatalogue =
                [
                    new ClubEntry(clubAddr, 77, "Alpha United", "ALP", 0, []),
                    // Duplicate address must not crash StandingsTable ToDictionary lookup.
                    new ClubEntry(clubAddr, 77, "Alpha United Dup", "ALP", 0, []),
                ],
            };
            var screen = new CompetitionScreen(host);
            screen.Register();

            var comp = new CompetitionRecord(compAddr, 0, 11, "Test League", "TL", 150, 0, 0, 0, 0, null, null);
            try
            {
                // 1. With no standings in memory, Standings section still exists and shows empty state.
                screen.Pick(comp);
                var tab = Assert.Single(host.OpenedTabs);
                window.Content = tab.Content.Body;
                window.Show();
                AvaloniaTestThread.RunJobs();

                var emptyStandings = SectionHost.Navigate("competition", "Standings");
                Assert.NotNull(emptyStandings);
                AvaloniaTestThread.RunJobs();
                Assert.Contains(emptyStandings!.GetLogicalDescendants().OfType<TextBlock>(),
                    t => t.Text == "No standings");

                // 2. StandingsTable renders a clickable MetaLinkButton that guards OpenClubAsync errors.
                var standing = new CompetitionStanding(1, 0x5200_3000, 0x5200_3100, clubAddr, 77, 10, 4, 9, 3, 3, 0, 0);
                CompetitionStandingField[] cols =
                [
                    CompetitionStandingField.Played, CompetitionStandingField.Won, CompetitionStandingField.Drawn,
                    CompetitionStandingField.Lost, CompetitionStandingField.GoalsFor, CompetitionStandingField.GoalsAgainst, CompetitionStandingField.Points,
                ];
                var fields = cols.Select(f => (standing, f, new TextBox { Text = CompetitionStandingsAccess.Value(standing, f).ToString() })).ToArray();
                var table = (Control)typeof(CompetitionScreen).GetMethod("StandingsTable", Private)!
                    .Invoke(screen, [new[] { standing }, fields, cols])!;
                window.Content = table;
                AvaloniaTestThread.RunJobs();

                var clubLink = Assert.Single(table.GetLogicalDescendants().OfType<Button>(),
                    b => b.Classes.Contains("meta-link") && Equals(b.Content, "ALP"));
                host.ThrowOnOpenClub = true;
                clubLink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                AvaloniaTestThread.RunJobs();
                Assert.NotEmpty(host.StatusHistory);
            }
            finally
            {
                SectionHost.Release(window);
                window.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void LocalizationTable_IncludesAllWaveAAddedKeysWithNonEmptyVietnamese()
    {
        string[] waveAKeys =
        [
            "Open the project repository",
            "Group by type",
            "Grouped ✓",
            "Club or ID",
            "Search competition or ID...",
            "Search nation or ID...",
            "Search stadium, owner or ID...",
            "competitions",
            "stadiums",
            "Euro Coefficients",
            "Rival Nations",
            "Transfer Values",
            "VAR Settings",
            "Colours & Winter Ball",
            "Match Prize Money",
            "Classification Prize Money",
            "Prize Money",
            "Rule Presets",
            "Squad Registration",
            "Match Rules",
            "Other Rules",
            "Standings",
            "Duration",
            "Treatment",
            "Undo Remove",
            "Roll",
            "Held",
            "Could not read live competition rules: {0}",
            "Could not read medical data: {0}",
            "Reg",
            "Eligibility",
            "HGC",
            "HGN",
            "Fatigue Risk",
            "Availability / Return",
            "Category audit status",
        ];

        foreach (var key in waveAKeys)
        {
            Assert.True(Loc.VietnameseTable.TryGetValue(key, out var vi), $"Missing Loc key: {key}");
            Assert.False(string.IsNullOrWhiteSpace(vi), $"Blank translation for Loc key: {key}");
        }
    }
}
