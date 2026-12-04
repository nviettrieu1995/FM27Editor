using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Nations;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    readonly TextBox unifiedSearch = new()
    {
        Width = 280,
        Height = UiTokens.ControlCompact,
        FontSize = UiTokens.FontControl,
        Watermark = Loc.S("Universal search: player, club, stadium, staff, competition, award or ID"),
    };
    readonly Border searchOverlay = new()
    {
        Background = UiKit.Brush("#E6080A10"),
        IsVisible = false,
        ZIndex = 200,
    };
    readonly TextBlock unifiedResultsLabel = new() { FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = Brush("#F1F5F9"), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock unifiedResultsCountText = new() { Text = "0", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    readonly Border unifiedCountBadge = new()
    {
        Background = UiKit.Accent,
        CornerRadius = new CornerRadius(9),
        Padding = new Thickness(6, 1),
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false,
    };
    bool unifiedGroupByType;
    Button? unifiedGroupToggleBtn;
    int unifiedSelectedIndex = -1;
    sealed record UnifiedSearchResult(string Kind, string Name, string Meta, int TotalScore, Action Pick);
    List<UnifiedSearchResult> lastUnifiedResults = [];

    Control BuildSearchOverlay()
    {
        unifiedSearch.Width = double.NaN;
        unifiedSearch.Height = UiTokens.ControlRegular;
        unifiedSearch.FontSize = UiTokens.FontSection;
        unifiedSearch.HorizontalAlignment = HorizontalAlignment.Stretch;
        Loc.Bind(unifiedSearch, () => unifiedSearch.Watermark = Loc.T(
            "Universal search or >command (player, club, staff, tab, ID)…",
            "Tìm nhanh hoặc gõ >lệnh (cầu thủ, CLB, HLV, tab đang mở, ID)…"));

        var closeBtn = Loc.BindContent(new Button
        {
            FontSize = UiTokens.FontControl,
            Padding = new Thickness(UiTokens.SpaceMd, 3),
            MinHeight = UiTokens.ControlRegular,
            Height = UiTokens.ControlRegular,
            Margin = new Thickness(UiTokens.SpaceSm, 0, 0, 0),
        }, "Close");
        closeBtn.Click += (_, _) => CloseUnified();

        var fieldRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(closeBtn, Dock.Right);
        fieldRow.Children.Add(closeBtn);
        fieldRow.Children.Add(unifiedSearch);

        var resultsRow = new DockPanel { LastChildFill = false, Margin = new Thickness(2, 6, 2, 6) };

        var leftSummary = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        leftSummary.Children.Add(unifiedResultsLabel);
        unifiedCountBadge.Child = unifiedResultsCountText;
        leftSummary.Children.Add(unifiedCountBadge);
        resultsRow.Children.Add(leftSummary);

        var rightActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = UiTokens.SpaceMd,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(rightActions, Dock.Right);

        // A local, not the field: Bind runs apply at once, before the field is assigned (that crashed the app at start).
        var groupToggle = new Button
        {
            Classes = { "meta-link" },
            FontSize = UiTokens.FontControl,
            Foreground = unifiedGroupByType ? UiKit.Brush("#C084FC") : UiKit.TextMuted,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        unifiedGroupToggleBtn = Loc.Bind(groupToggle, () => groupToggle.Content = Loc.S(unifiedGroupByType ? "Grouped ✓" : "Group by type"));
        unifiedGroupToggleBtn.Click += (_, _) =>
        {
            unifiedGroupByType = !unifiedGroupByType;
            unifiedGroupToggleBtn.Content = Loc.S(unifiedGroupByType ? "Grouped ✓" : "Group by type");
            unifiedGroupToggleBtn.Foreground = unifiedGroupByType ? UiKit.Brush("#C084FC") : UiKit.TextMuted;
            RenderCurrentUnifiedResults();
        };

        var advSearchBtn = Loc.BindContent(new Button
        {
            Classes = { "meta-link" },
            FontSize = UiTokens.FontControl,
            Foreground = UiKit.Brush("#A78BFA"),
            Cursor = new Cursor(StandardCursorType.Hand),
        }, "Advanced search...");
        advSearchBtn.Click += (_, _) =>
        {
            CloseUnified();
            SwitchModule("Players");
            _ = OpenAttributeFilterDialogAsync();
        };

        rightActions.Children.Add(unifiedGroupToggleBtn);
        rightActions.Children.Add(advSearchBtn);
        resultsRow.Children.Add(rightActions);

        var panel = new Border
        {
            MaxWidth = 720,
            Background = UiKit.Surface,
            BorderBrush = UiKit.BorderControl,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(UiTokens.SpaceMd),
            Margin = new Thickness(28, 72, 28, 0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 14, Blur = 36, Color = Color.Parse("#AA000000") }),
            Child = new StackPanel
            {
                Spacing = UiTokens.SpaceXs,
                Children =
                {
                    fieldRow,
                    resultsRow,
                    new Border
                    {
                        BorderBrush = UiKit.BorderSubtle,
                        BorderThickness = new Thickness(0, 1, 0, 0),
                        Padding = new Thickness(0, UiTokens.SpaceXs, 0, 0),
                        Child = new ScrollViewer
                        {
                            MaxHeight = 420,
                            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                            Content = unifiedList,
                        },
                    },
                },
            },
        };

        panel.KeyDown += (_, e) => HandleUnifiedKeyDown(e);
        searchOverlay.Child = panel;
        searchOverlay.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.Source, searchOverlay)) CloseUnified();
        };
        return searchOverlay;
    }

    void OpenUnified()
    {
        searchOverlay.IsVisible = true;
        unifiedSelectedIndex = -1;
        unifiedResultsLabel.Text = Loc.S("Results");
        unifiedCountBadge.IsVisible = false;
        unifiedList.Children.Clear();
        unifiedSearch.Focus();
        unifiedSearch.SelectAll();
        if (!string.IsNullOrEmpty(unifiedSearch.Text)) RunUnifiedSearch();
    }

    readonly StackPanel unifiedList = new() { Spacing = 2 };
    readonly DispatcherTimer unifiedTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    IReadOnlyList<ClubEntry> unifiedClubs = [];
    IReadOnlyList<NationRecord> unifiedNations = [];
    IReadOnlyList<CompetitionRecord> unifiedCompetitions = [];
    IReadOnlyList<Fm27Editor.Core.Staff.StaffRecord> unifiedStaff = [];
    IReadOnlyList<Fm27Editor.Core.Stadiums.StadiumRecord> unifiedStadiums = [];
    IReadOnlyList<Fm27Editor.Core.Awards.AwardRecord> unifiedAwards = [];
    IReadOnlyList<Fm27Editor.Core.Officials.RefereeRecord> unifiedReferees = [];
    IReadOnlyList<CityRecord> unifiedCities = [];
    readonly object unifiedCacheLock = new();
    bool unifiedCacheLoaded;
    int unifiedSearchVersion;
    CancellationTokenSource? unifiedSearchCts;
    Dictionary<ulong, string> unifiedNationNames = [];

    sealed record UnifiedIndexEntry(
        string Kind,
        string Name,
        Func<string>? MetaFactory,
        string FoldedPrimary,
        string FoldedSecondary,
        int? Id,
        string? IdString,
        int Weight,
        Action Pick);

    sealed class UnifiedStaticSnapshot(
        UnifiedIndexEntry[] competitions,
        UnifiedIndexEntry[] clubs,
        UnifiedIndexEntry[] staff,
        UnifiedIndexEntry[] nations,
        UnifiedIndexEntry[] stadiums,
        UnifiedIndexEntry[] awards,
        UnifiedIndexEntry[] referees,
        UnifiedIndexEntry[] cities)
    {
        public UnifiedIndexEntry[] Competitions { get; } = competitions;
        public UnifiedIndexEntry[] Clubs { get; } = clubs;
        public UnifiedIndexEntry[] Staff { get; } = staff;
        public UnifiedIndexEntry[] Nations { get; } = nations;
        public UnifiedIndexEntry[] Stadiums { get; } = stadiums;
        public UnifiedIndexEntry[] Awards { get; } = awards;
        public UnifiedIndexEntry[] Referees { get; } = referees;
        public UnifiedIndexEntry[] Cities { get; } = cities;
    }

    sealed record UnifiedPlayerCache(IReadOnlyList<object> Source, UnifiedIndexEntry[] Entries);
    UnifiedStaticSnapshot? unifiedStaticSnapshot;
    UnifiedPlayerCache? unifiedPlayerCache;
    int unifiedCacheGeneration;

    Control BuildTopBar()
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceXs, VerticalAlignment = VerticalAlignment.Center };

        left.Children.Add(new Border
        {
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(10, 0), Width = 176,
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "FM27",
                FontSize = 30, FontStyle = FontStyle.Italic,
                FontWeight = FontWeight.Black,
                Foreground = UiKit.TextPrimary,
                LetterSpacing = 0.5,
            },
        });

        static Border Divider() => new()
        {
            Width = 1,
            Height = 16,
            Background = UiKit.BorderSubtle,
            Margin = new Thickness(4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var toolTipKeys = new Dictionary<Button, string> { [favouritesFilter] = "Favourites" };

        Button ToolBtn(string iconData, string tip, Action? action)
        {
            var b = new Button
            {
                // Every icon is drawn in its Material 24x24 frame, then scaled down whole. Stretching the geometry
                // itself (Uniform) anchors it to the top-left, which left wide glyphs such as the link icon high
                // in the button.
                Content = new Viewbox
                {
                    Width = 16,
                    Height = 16,
                    Child = new Canvas
                    {
                        Width = 24,
                        Height = 24,
                        Children =
                        {
                            new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(iconData), Fill = Brush("#DCE2EE"), Stretch = Stretch.None },
                        },
                    },
                },
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0),
                MinWidth = 34,
                Width = 34,
                MinHeight = UiTokens.ControlCompact,
                Height = UiTokens.ControlCompact,
                Background = Brush("#181C29"),
                BorderBrush = Brush("#272D42"),
                BorderThickness = new Thickness(1),
                Foreground = Brush("#DCE2EE"),
            };
            Loc.BindTip(b, tip);
            toolTipKeys[b] = tip;
            if (action is not null) b.Click += (_, _) => action();
            return b;
        }

        left.Children.Add(ToolBtn("M10,20V14H14V20H19V12H22L12,3L2,12H5V20H10Z", "Return to module list", GoHome));
        var saveBtn = ToolBtn("M15,9H5V5H15M12,19A3,3 0 0,1 9,16A3,3 0 0,1 12,13A3,3 0 0,1 15,16A3,3 0 0,1 12,19M17,3H5C3.89,3 3,3.9 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V7L17,3Z", "Save changes on current page (Ctrl+S)", SaveCurrentEntity);
        tourSaveTarget = saveBtn;
        saveBtn.Classes.Add("accent");
        left.Children.Add(saveBtn);
        left.Children.Add(ToolBtn("M17.65,6.35C16.2,4.9 14.21,4 12,4A8,8 0 0,0 4,12A8,8 0 0,0 12,20C15.73,20 18.84,17.45 19.73,14H17.65C16.83,16.33 14.61,18 12,18A6,6 0 0,1 6,12A6,6 0 0,1 12,6C13.66,6 15.14,6.69 16.22,7.78L13,11H20V4L17.65,6.35Z", "Reload current screen (Ctrl+R)", ReloadCurrentScreen));
        left.Children.Add(ToolBtn("M13.5,8H12V13L16.28,15.54L17,14.33L13.5,12.25V8M13,3A9,9 0 0,0 4,12H1L4.96,16.03L9,12H6A7,7 0 0,1 13,5A7,7 0 0,1 20,12A7,7 0 0,1 13,19C11.07,19 9.32,18.21 8.06,16.94L6.64,18.36C8.27,20 10.5,21 13,21A9,9 0 0,0 22,12A9,9 0 0,0 13,3", "Session edit history", () => _ = ShowEditHistoryAsync()));
        left.Children.Add(Divider());
        left.Children.Add(ToolBtn("M15.5,14L20.5,19L19,20.5L14,15.5V14.71L13.73,14.43C12.59,15.41 11.11,16 9.5,16A6.5,6.5 0 0,1 3,9.5A6.5,6.5 0 0,1 9.5,3A6.5,6.5 0 0,1 16,9.5C16,11.11 15.41,12.59 14.43,13.73L14.71,14H15.5M9.5,14C12,14 14,12 14,9.5C14,7 12,5 9.5,5C7,5 5,7 5,9.5C5,12 7,14 9.5,14M12,10H10V12H9V10H7V9H9V7H10V9H12V10Z", "Advanced Search", () => _ = OpenAttributeFilterDialogAsync()));
        var managerButton = ToolBtn("M12,12A4,4 0 1,0 12,4A4,4 0 0,0 12,12M4,20V18C4,15.33 9.33,14 12,14C14.67,14 20,15.33 20,18V20Z", "Your Manager", null);
        Loc.Bind(managerButton, () => Avalonia.Automation.AutomationProperties.SetName(managerButton, Loc.S("Your Manager")));
        managerButton.Click += (_, _) => OpenMyManager(managerButton);
        left.Children.Add(managerButton);
        left.Children.Add(ToolBtn("M20.79,13.95L18.46,14.57L16.46,13.44V10.56L18.46,9.43L20.79,10.05L21.31,8.12L19.54,7.65L20,5.88L18.07,5.36L17.45,7.69L15.45,8.82L13,7.38V5.12L14.71,3.41L13.29,2L12,3.29L10.71,2L9.29,3.41L11,5.12V7.38L8.55,8.82L6.55,7.69L5.93,5.36L4,5.88L4.46,7.65L2.69,8.12L3.21,10.05L5.54,9.43L7.54,10.56V13.44L5.54,14.57L3.21,13.95L2.69,15.88L4.46,16.35L4,18.12L5.93,18.64L6.55,16.31L8.55,15.18L11,16.62V18.88L9.29,20.59L10.71,22L12,20.71L13.29,22L14.71,20.59L13,18.88V16.62L15.45,15.18L17.45,16.31L18.07,18.64L20,18.12L19.54,16.35L21.31,15.88L20.79,13.95Z", "Freezer Manager", OpenCurrentFreezer));
        left.Children.Add(ToolBtn("M3.9,12C3.9,10.29 5.29,8.9 7,8.9H11V7H7A5,5 0 0,0 2,12A5,5 0 0,0 7,17H11V15.1H7C5.29,15.1 3.9,13.71 3.9,12M8,13H16V11H8V13M17,7H13V8.9H17C18.71,8.9 20.1,10.29 20.1,12C20.1,13.71 18.71,15.1 17,15.1H13V17H17A5,5 0 0,0 22,12A5,5 0 0,0 17,7Z", "Gameplay Tools", OpenGameplayTools));
        left.Children.Add(favouritesFilter);
        left.Children.Add(ToolBtn("M20.71,7.04C21.1,6.65 21.1,6 20.71,5.63L18.37,3.29C18,2.9 17.35,2.9 16.96,3.29L15.12,5.12L18.87,8.87M3,17.25V21H6.75L17.81,9.93L14.06,6.18L3,17.25Z", "Mass Edit (Ctrl+M)", OpenMassEdit));
        // Calendar: the players about to retire; arrows: the pending future transfers (FMRTE has both on its toolbar).
        left.Children.Add(ToolBtn("M19,19H5V8H19M16,1V3H8V1H6V3H5C3.89,3 3,3.89 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V5C21,3.89 20.1,3 19,3H18V1M17,12H12V17H17V12Z", "View Players Retirements", ShowRetirementsTab));
        left.Children.Add(ToolBtn("M21,9L17,5V8H10V10H17V13M7,11L3,15L7,19V16H14V14H7V11Z", "View Future Transfers", ShowFutureTransfersTab));
        left.Children.Add(ToolBtn("M11,18H13V16H11V18M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12A10,10 0 0,0 12,2M12,20C7.59,20 4,16.41 4,12C4,7.59 7.59,4 12,4C16.41,4 20,7.59 20,12C20,16.41 16.41,20 12,20M12,6A4,4 0 0,0 8,10H10A2,2 0 0,1 12,8A2,2 0 0,1 14,10C14,12 11,11.75 11,15H13C13,12.75 16,12.5 16,10A4,4 0 0,0 12,6Z", "Shortcuts & Query Syntax (Ctrl+/)", ShowShortcutsDialog));
        var themeToggle = BuildThemeToggle();
        var settingsButton = BuildSettingsButton();
        var toolList = new StackPanel { Spacing = 5, Margin = new Thickness(8) };
        foreach (var button in left.Children.OfType<Button>().Skip(4).ToArray())
        {
            left.Children.Remove(button);
            var icon = button.Content as Control; button.Content = null;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            if (icon is not null) row.Children.Add(icon);
            var labelTb = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            if (toolTipKeys.TryGetValue(button, out var tipKey))
                Loc.BindText(labelTb, tipKey);
            else
                labelTb.Text = ToolTip.GetTip(button)?.ToString() ?? Loc.T("Tools", "Công cụ");
            row.Children.Add(labelTb);
            button.Content = row; button.Width = 290; button.Height = 34; button.MinHeight = 34;
            button.HorizontalContentAlignment = HorizontalAlignment.Left; button.Padding = new Thickness(10, 5);
            toolList.Children.Add(button);
        }
        var toolsDropdown = new Button { MinHeight = 30, Flyout = new Flyout { Content = toolList } };
        Loc.Bind(toolsDropdown, () => toolsDropdown.Content = Loc.T("Tools ▾", "Công cụ ▾"));
        left.Children.Add(toolsDropdown);

        modules.Width = 124;
        modules.MinHeight = UiTokens.ControlCompact;
        modules.Height = UiTokens.ControlCompact;
        modules.FontSize = 13.5;
        modules.Margin = new Thickness(UiTokens.SpaceXs, 0, 0, 0);
        modules.IsVisible = false;
        left.Children.Add(modules);

        var searchRow = new DockPanel { LastChildFill = true };
        var shortcutPill = new Border
        {
            Background = Brush("#181C29"),
            BorderBrush = Brush("#272D42"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(6, 2),
            Margin = new Thickness(UiTokens.SpaceSm, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = Shortcuts.Label("Ctrl+K"), FontSize = 11.5, Foreground = Brush("#94A3B8") },
        };
        DockPanel.SetDock(shortcutPill, Dock.Right);
        searchRow.Children.Add(shortcutPill);
        searchRow.Children.Add(Loc.BindText(new TextBlock
        {
            FontSize = 13.5,
            Foreground = Brush("#64748B"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        }, "Universal search: player, club, stadium, award or ID…"));

        var searchOpen = new Button
        {
            Content = searchRow,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 0, 6, 0),
            Background = UiKit.SurfaceInput,
            BorderBrush = Brush("#272D42"),
            BorderThickness = new Thickness(1),
        };
        searchOpen.Click += (_, _) => OpenUnified();
        var searchHost = new Panel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(10, 0, 10, 0),
        };
        searchHost.Children.Add(searchOpen);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(themeToggle); right.Children.Add(settingsButton);
        var github = new Button
        {
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M12 .297c-6.63 0-12 5.373-12 12 0 5.303 3.438 9.8 8.205 11.385.6.113.82-.258.82-.577 0-.285-.01-1.04-.015-2.04-3.338.724-4.042-1.61-4.042-1.61C4.422 18.07 3.633 17.7 3.633 17.7c-1.087-.744.084-.729.084-.729 1.205.084 1.838 1.236 1.838 1.236 1.07 1.835 2.809 1.305 3.495.998.108-.776.417-1.305.76-1.605-2.665-.3-5.466-1.332-5.466-5.93 0-1.31.465-2.38 1.235-3.22-.135-.303-.54-1.523.105-3.176 0 0 1.005-.322 3.3 1.23.96-.267 1.98-.399 3-.405 1.02.006 2.04.138 3 .405 2.28-1.552 3.285-1.23 3.285-1.23.645 1.653.24 2.873.12 3.176.765.84 1.23 1.91 1.23 3.22 0 4.61-2.805 5.625-5.475 5.92.42.36.81 1.096.81 2.22 0 1.606-.015 2.896-.015 3.286 0 .315.21.69.825.57C20.565 22.092 24 17.592 24 12.297c0-6.627-5.373-12-12-12"),
                Fill = Brush("#CBD5E1"),
                Stretch = Stretch.Uniform,
                Width = 15,
                Height = 15,
            },
            Width = 32,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(7, 4),
            Background = Brush("#181C29"),
            BorderBrush = Brush("#272D42"),
            BorderThickness = new Thickness(1),
        };
        Loc.BindTip(github, "Open the project repository");
        github.Click += (_, _) => OpenUrl("https://github.com/Jackhamerp24/Football-Manager-27-Editor");
        var loadGame = Loc.BindContent(new Button
        {
            FontSize = 13.5,
            Padding = new Thickness(14, 0),
            MinHeight = UiTokens.ControlCompact,
            Height = UiTokens.ControlCompact,
            Classes = { "accent" },
        }, "Load Game");
        loadGame.Click += async (_, _) =>
        {
            try { await ReloadGameAsync(); }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        tourLoadTarget = loadGame;
        right.Children.Add(github);
        right.Children.Add(loadGame);

        var topGrid = new Grid
        {
            Margin = new Thickness(UiTokens.SpaceMd, 7),
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(searchHost, 1);
        Grid.SetColumn(right, 2);

        topGrid.Children.Add(left);
        topGrid.Children.Add(searchHost);
        topGrid.Children.Add(right);

        unifiedSearch.TextChanged += (_, _) =>
        {
            if (!searchOverlay.IsVisible) return;
            unifiedTimer.Stop();
            unifiedTimer.Start();
        };
        unifiedTimer.Tick += (_, _) =>
        {
            unifiedTimer.Stop();
            if (searchOverlay.IsVisible) RunUnifiedSearch();
        };
        unifiedSearch.AddHandler(InputElement.KeyDownEvent, (_, e) => HandleUnifiedKeyDown(e), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Shortcuts.Holds(e.KeyModifiers))
            {
                OpenUnified();
                e.Handled = true;
            }
            else if (e.Key == Key.S && Shortcuts.Holds(e.KeyModifiers))
            {
                SaveCurrentEntity();
                e.Handled = true;
            }
            else if (e.Key == Key.R && Shortcuts.Holds(e.KeyModifiers))
            {
                ReloadCurrentScreen();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && searchOverlay.IsVisible)
            {
                CloseUnified();
                e.Handled = true;
            }
        };
        AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Left && !searchOverlay.IsVisible)
            {
                if (NavigateTabBack()) e.Handled = true;
            }
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Right && !searchOverlay.IsVisible)
            {
                if (NavigateTabForward()) e.Handled = true;
            }
            else if ((e.Key == Key.OemQuestion || e.Key == Key.Divide) && Shortcuts.Holds(e.KeyModifiers))
            {
                CloseUnified();
                ShowShortcutsDialog();
                e.Handled = true;
            }
            else if (e.Key == Key.Tab && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !searchOverlay.IsVisible)
            {
                if (CycleEntityTab(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1))
                    e.Handled = true;
            }
            else if (Shortcuts.Only(e.KeyModifiers) && !searchOverlay.IsVisible)
            {
                int tabIndex = e.Key switch
                {
                    >= Key.D1 and <= Key.D9 => e.Key - Key.D1,
                    >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1,
                    _ => -1,
                };
                if (tabIndex >= 0 && ActivateEntityTabAt(tabIndex))
                    e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return new Border
        {
            Background = UiKit.Surface,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = topGrid,
        };
    }

    void OpenMyManager(Button source)
    {
        if (busy || backend.SaveChanged || backend.Data is not { } data)
        {
            status.Text = Loc.S("Load game first");
            return;
        }

        var managers = ReadCurrentHumanManagers(data.Session).ToArray();
        if (managers.Length == 0)
        {
            status.Text = Loc.S("No player-controlled manager is currently managing a team.");
            return;
        }
        CloseUnified();
        if (managers.Length == 1)
        {
            OpenClubStaff(managers[0]);
            return;
        }

        var menu = new ContextMenu();
        foreach (var manager in managers)
        {
            var item = new MenuItem { Header = manager.Club is { } club ? $"{manager.DisplayName} · {club.DisplayName}" : manager.DisplayName };
            item.Click += (_, _) => OpenClubStaff(manager);
            menu.Items.Add(item);
        }
        menu.Open(source);
    }

    static void RaiseClick(Button? button)
    {
        if (button is null || !button.IsEnabled) return;
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { }
    }

    void GoHome()
    {
        CloseUnified();
        ShowModule(activeModule ?? "Players");
    }

    sealed class PlayerTab
    {
        public PlayerRecord? Player;
        public EntityTabIdentity Identity;
        public string Title = null!;
        public bool Dirty;
        public StackPanel Panel = null!;
        public Control Root = null!;
        public ContentControl Sticky = null!;
        public ContentControl Header = null!;
        public ContentControl Rail = null!;
        public Border Button = null!;
        public Button? Save;
        public TextBlock? RcaValue;
        public Func<bool>? InformationDirty;
        public Func<bool>? SaveInformation;
        public Fm27Editor.Core.Settings.AppLanguage RenderedLanguage = Fm27Editor.Core.Settings.LanguageSetting.Current;
    }

    readonly WrapPanel moduleBar = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel entityStrip = new() { Orientation = Orientation.Horizontal, Spacing = 0 };
    readonly ScrollViewer entityScroll = new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
    };
    readonly StackPanel entityScrollButtons = new() { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    // Side gutters so lists and cards never touch the window edge.
    // Side gutters; on 2K–4K screens the content stops at 1920px and is centred so related facts stay close together.
    readonly ContentControl bodyHost = new() { Background = UiKit.WindowBg, Padding = new Thickness(20, 0, 20, 0), MaxWidth = 1920, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    readonly Dictionary<string, Control> moduleRoots = new(StringComparer.Ordinal);
    readonly Dictionary<string, object?> moduleNav = new(StringComparer.Ordinal);
    readonly Dictionary<string, Button> moduleButtons = new(StringComparer.Ordinal);
    readonly List<PlayerTab> playerTabs = [];
    readonly List<KindTab> kindTabs = [];
    const int MaxNavHistory = 64;
    readonly List<Border> navBackStack = [];
    readonly List<Border> navForwardStack = [];
    Button? navBackButton;
    Button? navForwardButton;
    bool navigatingTabHistory;
    string? activeModule;
    Border? activeEntityButton;
    Border? entityRowHost;

    Border BuildEntityRow()
    {
        tabDragScroll.Tick += (_, _) => ScrollDraggedTab();
        entityScroll.Content = new Grid
        {
            Children = { entityStrip, new Canvas { IsHitTestVisible = false, Children = { tabDropMarker } } },
        };
        entityScroll.PointerWheelChanged += (_, e) =>
        {
            double delta = Math.Abs(e.Delta.X) > 0.01 ? e.Delta.X : -e.Delta.Y;
            entityScroll.Offset = new Vector(Math.Max(0, entityScroll.Offset.X + delta * 48), 0);
            UpdateEntityScrollButtons();
            e.Handled = true;
        };
        entityScroll.ScrollChanged += (_, _) => UpdateEntityScrollButtons();

        Button HistoryBtn(string glyph, Func<string> tip, Func<bool> action)
        {
            var b = new Button
            {
                Content = glyph,
                Width = 22,
                Height = 24,
                MinHeight = 24,
                Padding = new Thickness(0),
                FontSize = 12,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brush("#94A3B8"),
                IsEnabled = false,
            };
            Loc.Bind(b, () => ToolTip.SetTip(b, tip()));
            b.Click += (_, _) => action();
            return b;
        }
        navBackButton = HistoryBtn("<", () => Loc.T("Back (Alt+Left)", "Quay lại (Alt+Left)"), NavigateTabBack);
        navForwardButton = HistoryBtn(">", () => Loc.T("Forward (Alt+Right)", "Tiến tới (Alt+Right)"), NavigateTabForward);
        var historyButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            Margin = new Thickness(4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { navBackButton, navForwardButton },
        };

        Button NavBtn(string glyph, double dir)
        {
            var b = new Button
            {
                Content = glyph,
                Width = 24,
                Height = 24,
                MinHeight = 24,
                Padding = new Thickness(0),
                FontSize = 13.5,
            };
            b.Click += (_, _) =>
            {
                entityScroll.Offset = new Vector(Math.Max(0, entityScroll.Offset.X + dir * 160), 0);
                UpdateEntityScrollButtons();
            };
            return b;
        }
        entityScrollButtons.Children.Add(NavBtn("‹", -1));
        entityScrollButtons.Children.Add(NavBtn("›", 1));

        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(historyButtons, Dock.Left);
        DockPanel.SetDock(entityScrollButtons, Dock.Right);
        dock.Children.Add(historyButtons);
        dock.Children.Add(entityScrollButtons);
        dock.Children.Add(entityScroll);

        var row = new Border
        {
            Background = Brush("#0E111A"),
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = 33,
            IsVisible = false,
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("204,*"), Children = {
                new Border { Background = ConceptUi.Surface("#170E29", "#250D3B") }, dock } },
        };
        Grid.SetColumn(dock, 1);
        row.SizeChanged += (_, _) => UpdateEntityScrollButtons();
        entityRowHost = row;
        return row;
    }

    void UpdateEntityScrollButtons()
    {
        entityScrollButtons.IsVisible = entityScroll.Extent.Width > entityScroll.Viewport.Width + 2;
    }

    /// <summary>Set by link navigation just before the entity screen opens its tab.</summary>
    bool openLinkedEntityInNewTab;

    sealed class KindTab
    {
        public EntityTabContent? Content;
        public Border Button = null!;
        public string Kind = null!;
        public string? Module;
        public EntityTabIdentity Identity;
        public string Title = null!;
        public bool Dirty;
    }

    void UpdateEntityRow()
    {
        if (entityRowHost is not null)
            entityRowHost.IsVisible = entityStrip.Children.Count > 0;
        Dispatcher.UIThread.Post(UpdateEntityScrollButtons, DispatcherPriority.Loaded);
    }

    void OpenKindTab(string kind, EntityTabIdentity identity, EntityTabContent content)
    {
        if (content.Address == 0) return;
        // A link inside a screen opens its own tab, so two tabs can show the same club; the module list still reuses one.
        bool forceNew = openLinkedEntityInNewTab;
        openLinkedEntityInNewTab = false;
        var existing = kindTabs.LastOrDefault(t => t.Kind == kind && (t.Content?.Address == content.Address
            || t.Content is null && t.Identity.Matches(identity)));
        if (!forceNew && existing is not null)
        {
            existing.Content = content;
            existing.Identity = identity;
            existing.Title = content.Title;
            SetEntityTitle(existing.Button, existing.Title, existing.Dirty);
            RecordTabLeave(existing.Button);
            activeEntityButton = existing.Button;
            bodyHost.Content = content.Body;
            HighlightEntityTab();
            UpdateModuleBarStyles();
            UpdateTabNavButtons();
            Dispatcher.UIThread.Post(() => existing.Button.BringIntoView(), DispatcherPriority.Loaded);
            return;
        }

        var tab = new KindTab { Content = content, Identity = identity, Title = content.Title, Kind = kind, Module = activeModule };
        tab.Button = MakeEntityButton(tab.Title, () => ActivateKindTab(tab), () => CloseKindTab(tab));
        kindTabs.Add(tab);
        entityStrip.Children.Add(tab.Button);
        UpdateEntityRow();
        RecordTabLeave(tab.Button);
        bodyHost.Content = content.Body;
        activeEntityButton = tab.Button;
        HighlightEntityTab();
        UpdateModuleBarStyles();
        UpdateTabNavButtons();
        Dispatcher.UIThread.Post(() => tab.Button.BringIntoView(), DispatcherPriority.Loaded);
    }

    bool IsActiveTabDirty()
    {
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } player) return player.Dirty;
        if (kindTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } kind) return kind.Dirty;
        return false;
    }

    /// <summary>FMRTE's leave check: a tab with unsaved changes asks Save / Discard / Cancel before the shell switches away.</summary>
    async Task<bool> ConfirmLeaveAsync()
    {
        if (!IsActiveTabDirty()) return true;
        switch (await UnsavedDialog.Ask(this))
        {
            case 0: SaveCurrentEntity(); if (IsActiveTabDirty()) return false; break;
            case 1:
                DropActiveTab();
                return true;
            default: return false;
        }
        SetActiveTabDirty(false);
        return true;
    }

    /// <summary>Discard: throw away the active page's drafts and its tab, without saving anything.</summary>
    void DropActiveTab()
    {
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } player)
        {
            DropTabDrafts(player, null);
            playerTabs.Remove(player);
            entityStrip.Children.Remove(player.Button);
            activeEntityButton = null;
            PruneNavHistory(player.Button);
            UpdateEntityRow();
            ShowModule(activeModule ?? "Players");
            return;
        }
        if (kindTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } kind)
        {
            DropTabDrafts(null, kind);
            kindTabs.Remove(kind);
            entityStrip.Children.Remove(kind.Button);
            activeEntityButton = null;
            PruneNavHistory(kind.Button);
            UpdateEntityRow();
            ShowModule(activeModule ?? "Players");
        }
    }
    async Task<bool> ConfirmCloseAsync(PlayerTab? player, KindTab? kind)
    {
        bool dirty = player?.Dirty == true || kind?.Dirty == true;
        if (!dirty) { DropTabDrafts(player, kind); return true; }
        bool active = ReferenceEquals(player?.Button ?? kind?.Button, activeEntityButton);
        int choice = await UnsavedDialog.Ask(this, active);
        if (choice == 2) return false;
        if (choice == 0)
        {
            if (!active) return false;
            SaveCurrentEntity();
            if (player?.Dirty == true || kind?.Dirty == true) return false;
        }
        DropTabDrafts(player, kind);
        return true;
    }

    void DropTabDrafts(PlayerTab? player, KindTab? kind)
    {
        if (player?.Player is { } record)
        {
            if (record.Id is { } noteId) noteDrafts.Remove(noteId);
            drafts.Remove(record.Address);
            playerScalarDrafts.Remove(record.Address);
            playerDirtySections.Remove(record.Address);
            playerPageSections.Remove(record.Address);
            foreach (var key in contractDrafts.Where(c => c.Value.Player.Address == record.Address).Select(c => c.Key).ToArray())
                contractDrafts.Remove(key);
            player.Dirty = false;
        }
        if (kind is not null)
        {
            if (kind.Content is { Address: > 0 } content)
            {
                if (kind.Kind == "club") DiscardClubDrafts(content.Address);
                foreach (var screen in screens)
                {
                    if (string.Equals(screen.Kind, kind.Kind, StringComparison.Ordinal))
                        screen.DiscardDraft(content.Address);
                }
            }
            kind.Dirty = false;
        }
    }
    void ActivateKindTab(KindTab tab)
    {
        if (!CanActivateEntityTab(tab.Button)) return;
        RecordTabLeave(tab.Button);
        if (tab.Module is { } header) SelectModuleNavigation(header);
        activeEntityButton = tab.Button;
        if (tab.Content is { } content)
        {
            bodyHost.Content = content.Body;
            content.Restore();
        }
        else ShowUnavailableEntityTab();
        FinishTabActivation(tab.Button);
        UpdateTabNavButtons();
    }

    async void CloseKindTab(KindTab tab)
    {
        try
        {
            if (!await ConfirmCloseAsync(null, tab)) return;
            kindTabs.Remove(tab);
            RemoveEntityButton(tab.Button);
            PruneNavHistory(tab.Button);
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    static void SetEntityTitle(Border button, string title, bool dirty = false)
    {
        string shown = dirty ? title + " *" : title;
        ToolTip.SetTip(button, shown);
        if (button.Child is StackPanel { Children: [TextBlock text, _] }) text.Text = shown;
    }

    /// <summary>The page reports whether it has unsaved changes so its tab (and the entity tab above it) can carry a star.</summary>
    void SetActiveTabDirty(bool dirty)
    {
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } player)
        {
            player.Dirty = dirty;
            SetEntityTitle(player.Button, player.Title, dirty);
            if (!dirty) lastDraftCount = 0;
            RefreshActionBar(dirty);
            return;
        }
        if (kindTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } kind)
        {
            kind.Dirty = dirty;
            SetEntityTitle(kind.Button, kind.Title, dirty);
        }
    }

    /// <summary>Registers one list screen; the module row is the app's navigation, entity tabs stay in their own strip.</summary>
    void AddModuleTab(string header, Control content, object? navItem)
    {
        if (moduleRoots.ContainsKey(header)) return;
        moduleRoots[header] = content;
        moduleNav[header] = navItem;

        var button = Loc.BindContent(new Button
        {
            FontSize = 13,
            Padding = new Thickness(11, 3),
            MinHeight = 25,
            Height = 25,
            CornerRadius = new CornerRadius(3),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = Brushes.Transparent,
            Foreground = Brush("#94A3B8"),
        }, header);
        button.Click += (_, _) => ShowModule(header);
        moduleButtons[header] = button;
        RefreshModuleGroups();
    }

    void UpdateModuleBarStyles()
    {
        RefreshModuleGroups();
        bool onListScreen = activeEntityButton is null;
        foreach (var (name, button) in moduleButtons)
        {
            bool active = name == activeModule;
            button.Foreground = Brush(active ? "#F8FAFC" : "#94A3B8");
            button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
            button.Background = active && onListScreen ? Brush("#201B38") : Brushes.Transparent;
            button.BorderBrush = active ? UiKit.Accent : Brushes.Transparent;
        }
    }

    void ShowModule(string header)
    {
        if (header == "Squad Builder") EnsureSquadBuilderModule();
        if (header == "Tactics Rating") EnsureTacticsRatingModule();
        if (!moduleRoots.TryGetValue(header, out var root)) return;
        RecordTabLeave(null);
        activeEntityButton = null;
        HighlightEntityTab();
        bodyHost.Content = root;
        root.IsVisible = true;
        SelectModuleNavigation(header);
        UpdateModuleBarStyles();
        UpdateTabNavButtons();
    }

    void SelectModuleNavigation(string header)
    {
        if (!moduleNav.TryGetValue(header, out var nav)) return;
        activeModule = header;
        if (nav is not null) modules.SelectedItem = nav;
        else modules.SelectedIndex = 0;
    }

    /// <summary>Shows or hides a top-bar module button and switches away if that module was active.</summary>
    void SetModuleVisible(string header, bool visible)
    {
        if (moduleButtons.TryGetValue(header, out var button)) button.IsVisible = visible;
        if (visible) return;

        if (string.Equals(activeModule, header, StringComparison.Ordinal))
        {
            if (activeEntityButton is null) ShowModule("Players");
            else
            {
                activeModule = "Players";
                UpdateModuleBarStyles();
            }
        }
        else if (activeEntityButton is null)
        {
            HighlightEntityTab();
            UpdateModuleBarStyles();
        }
    }

    void ShowDetailTab(PlayerRecord? player)
    {
        if (busy || backend.SaveChanged) return;
        if (player is null) { CloseDetailTab(); return; }
        // The record handed in may come from a list read at Load Game (Players table, a club's squad); the game has moved on
        // since, so the page starts from a fresh read of this one player (staged edits stay in the rebased draft).
        try
        {
            if (backend.State.Status == ConnectionStatus.Connected && backend.Players.Reload(player.Address) is { } fresh && fresh.Id == player.Id)
            {
                fresh.GameDate = backend.GameDate;
                ReplaceRow(fresh);
                if (drafts.TryGetValue(fresh.Address, out var staged)) drafts[fresh.Address] = staged.Rebase(fresh);
                player = fresh;
            }
        }
        catch (Exception) { /* keep the record as handed in; the page still opens */ }
        var identity = PlayerIdentity(player);
        var existing = playerTabs.FirstOrDefault(tab => tab.Player?.Address == player.Address
            || tab.Player is null && tab.Identity.Matches(identity));
        if (existing is not null)
        {
            existing.Player = player;
            existing.Identity = identity;
            existing.Title = player.DisplayName;
            SetEntityTitle(existing.Button, existing.Title, existing.Dirty);
            ActivatePlayerTab(existing);
            return;
        }

        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 8, 10) };
        var scroll = new ScrollViewer
        {
            Content = panel,
            Background = UiKit.WindowBg,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var sticky = new ContentControl();
        DockPanel.SetDock(sticky, Dock.Bottom);
        var header = new ContentControl { Margin = new Thickness(10, 8, 10, 7) };
        DockPanel.SetDock(header, Dock.Top);
        var rail = new ContentControl { Margin = new Thickness(10, 0, 0, 8), VerticalAlignment = VerticalAlignment.Top };
        var railStack = new DockPanel { Margin = new Thickness(12, 10) };
        var profileTitle = new TextBlock { FontSize = 11, Foreground = UiKit.TextMuted, Margin = new Thickness(4, 0, 0, 14) };
        Loc.Bind(profileTitle, () => profileTitle.Text = Loc.T("PLAYER PROFILE", "HỒ SƠ CẦU THỦ"));
        var railTop = new StackPanel { Children = { profileTitle } };
        DockPanel.SetDock(railTop, Dock.Top); railStack.Children.Add(railTop); rail.Margin = new Thickness(0); railStack.Children.Add(rail);
        var root = new Grid { Background = UiKit.WindowBg, ColumnDefinitions = new ColumnDefinitions("204,*"), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var railBorder = new Border { Background = ConceptUi.Surface("#170E29", "#250D3B"), BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 1, 0), Child = railStack };
        Grid.SetRowSpan(railBorder, 3); root.Children.Add(railBorder);
        Grid.SetColumn(header, 1); root.Children.Add(header);
        Grid.SetColumn(scroll, 1); Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        Grid.SetColumn(sticky, 1); Grid.SetRow(sticky, 2); root.Children.Add(sticky);
        var tab = new PlayerTab { Player = player, Identity = identity, Title = player.DisplayName, Panel = panel, Root = root, Sticky = sticky, Header = header, Rail = rail };
        tab.Button = MakeEntityButton(player.DisplayName, () => ActivatePlayerTab(tab), () => ClosePlayerTab(tab));
        playerTabs.Add(tab);
        entityStrip.Children.Add(tab.Button);
        UpdateEntityRow();
        RecordTabLeave(tab.Button);
        selected = tab.Player;
        editor = tab.Panel;
        bodyHost.Content = tab.Root;
        activeEntityButton = tab.Button;
        HighlightEntityTab();
        UpdateModuleBarStyles();
        UpdateTabNavButtons();
        RenderEditor();
        Dispatcher.UIThread.Post(() => tab.Button.BringIntoView(), DispatcherPriority.Loaded);
    }

    void RebindPlayerTabs()
    {
        playerScalarDrafts.Clear();
        playerDirtySections.Clear();
        playerPageSections.Clear();
        var players = rows.OfType<PlayerRecord>().ToLookup(p => p.Id);
        foreach (var tab in playerTabs)
        {
            ClearPlayerTabView(tab);
            tab.Player = tab.Identity.Find(players[tab.Identity.Id], PlayerIdentity, p => p.Address);
            if (tab.Player is { } fresh) tab.Title = fresh.DisplayName;
            SetEntityTitle(tab.Button, tab.Title);
        }
    }

    void ActivatePlayerTab(PlayerTab tab)
    {
        if (!CanActivateEntityTab(tab.Button)) return;
        RecordTabLeave(tab.Button);
        activeEntityButton = tab.Button;
        selected = tab.Player;
        if (selected is null)
        {
            ShowUnavailableEntityTab();
            FinishTabActivation(tab.Button);
            UpdateTabNavButtons();
            return;
        }
        editor = tab.Panel;
        saveButton = tab.Save;
        playerRcaValue = tab.RcaValue;
        informationDirty = tab.InformationDirty;
        saveInformation = tab.SaveInformation;
        bodyHost.Content = tab.Root;
        if (tab.Panel.Children.Count == 0 || tab.RenderedLanguage != Fm27Editor.Core.Settings.LanguageSetting.Current) RenderEditor();
        else SectionHost.Activate("player", tab.Rail);
        FinishTabActivation(tab.Button);
        UpdateTabNavButtons();
    }

    async void ClosePlayerTab(PlayerTab tab)
    {
        try
        {
            if (!await ConfirmCloseAsync(tab, null)) return;
            playerTabs.Remove(tab);
            RemoveEntityButton(tab.Button);
            PruneNavHistory(tab.Button);
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    /// <summary>Ctrl+W: closes the entity tab that is showing, whichever section of it is open.</summary>
    void CloseActiveTab()
    {
        if (busy || activeEntityButton is null) return;
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } player)
        {
            ClosePlayerTab(player);
            return;
        }
        if (kindTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { } kind) CloseKindTab(kind);
    }

    void CloseDetailTab()
    {
        foreach (var tab in playerTabs.ToArray()) entityStrip.Children.Remove(tab.Button);
        playerTabs.Clear();
        foreach (var tab in kindTabs) entityStrip.Children.Remove(tab.Button);
        kindTabs.Clear();
        activeEntityButton = null;
        ClearNavigationHistory();
        UpdateEntityRow();
    }

    Border MakeEntityButton(string title, Action activate, Action close)
    {
        var label = new TextBlock
        {
            Text = title,
            FontSize = 13,
            MaxWidth = 148,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brush("#CBD5E1"),
        };
        var closeButton = new Button
        {
            Content = "✕",
            FontSize = 11.5,
            Padding = new Thickness(4, 0),
            MinHeight = 16,
            Height = 18,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brush("#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        closeButton.Click += (_, e) => { e.Handled = true; if (!busy) close(); };

        var border = new Border
        {
            Background = Brush("#0E111A"),
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 2, 1, 0),
            Padding = new Thickness(10, 0, 4, 0),
            Height = 32,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { label, closeButton },
            },
        };
        ToolTip.SetTip(border, title);
        AttachEntityTabInteractions(border, closeButton, activate);
        AttachEntityTabContextMenu(border, close);
        return border;
    }

    void AttachEntityTabContextMenu(Border border, Action close)
    {
        var moveLeft = new MenuItem { Header = Loc.S("Move tab left") };
        var moveRight = new MenuItem { Header = Loc.S("Move tab right") };
        moveLeft.Click += (_, _) => MoveEntityTab(border, entityStrip.Children.IndexOf(border) - 1);
        moveRight.Click += (_, _) => MoveEntityTab(border, entityStrip.Children.IndexOf(border) + 1);

        var closeItem = new MenuItem { Header = Loc.T("Close", "Đóng") };
        var closeOthersItem = new MenuItem { Header = Loc.T("Close Others", "Đóng các tab khác") };
        var closeUnmodifiedItem = new MenuItem { Header = Loc.T("Close Unmodified", "Đóng tab chưa sửa") };
        var copyIdItem = new MenuItem { Header = Loc.T("Copy ID", "Sao chép ID") };

        closeItem.Click += (_, _) => { if (!busy) close(); };
        closeOthersItem.Click += async (_, _) =>
        {
            try { await CloseOtherEntityTabsAsync(border); }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        closeUnmodifiedItem.Click += (_, _) =>
        {
            try { CloseUnmodifiedEntityTabs(); }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        copyIdItem.Click += async (_, _) =>
        {
            try
            {
                if (GetEntityTabId(border) is not { } id) return;
                var clipboard = TopLevel.GetTopLevel(border)?.Clipboard ?? Clipboard;
                if (clipboard is null) return;
                await clipboard.SetTextAsync(id.ToString(Inv));
                status.Text = Loc.T($"Copied ID {id}", $"Đã sao chép ID {id}");
            }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };

        var menu = new ContextMenu
        {
            Items =
            {
                moveLeft,
                moveRight,
                new Separator(),
                closeItem,
                closeOthersItem,
                closeUnmodifiedItem,
                new Separator(),
                copyIdItem,
            },
        };
        menu.Opening += (_, e) =>
        {
            int index = entityStrip.Children.IndexOf(border);
            e.Cancel = busy || index < 0;
            if (e.Cancel) return;
            moveLeft.Header = Loc.S("Move tab left");
            moveRight.Header = Loc.S("Move tab right");
            closeItem.Header = Loc.T("Close", "Đóng");
            closeOthersItem.Header = Loc.T("Close Others", "Đóng các tab khác");
            closeUnmodifiedItem.Header = Loc.T("Close Unmodified", "Đóng tab chưa sửa");
            copyIdItem.Header = Loc.T("Copy ID", "Sao chép ID");
            moveLeft.IsEnabled = index > 0;
            moveRight.IsEnabled = index < entityStrip.Children.Count - 1;
            closeItem.IsEnabled = !busy;
            closeOthersItem.IsEnabled = !busy && entityStrip.Children.Count > 1;
            closeUnmodifiedItem.IsEnabled = !busy && HasAnyUnmodifiedTab();
            copyIdItem.IsEnabled = GetEntityTabId(border) is > 0;
        };
        border.ContextMenu = menu;
    }

    int? GetEntityTabId(Border button)
    {
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, button)) is { } player)
            return player.Player?.Id ?? player.Identity.Id;
        if (kindTabs.FirstOrDefault(t => ReferenceEquals(t.Button, button)) is { } kind && kind.Kind != "list")
            return kind.Identity.Id;
        return null;
    }

    bool HasAnyUnmodifiedTab() => playerTabs.Any(t => !t.Dirty) || kindTabs.Any(t => !t.Dirty);

    internal async Task CloseOtherEntityTabsAsync(Border keepButton)
    {
        if (busy) return;
        var others = entityStrip.Children.OfType<Border>().Where(b => !ReferenceEquals(b, keepButton)).ToArray();
        if (others.Length == 0) return;

        // Close non-active tabs first so RemoveEntityButton does not needlessly render intermediate tabs.
        var ordered = others.OrderBy(b => ReferenceEquals(b, activeEntityButton) ? 1 : 0).ToArray();
        foreach (var button in ordered)
        {
            if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, button)) is { } player)
            {
                if (!await ConfirmCloseAsync(player, null)) continue;
                playerTabs.Remove(player);
                RemoveEntityButton(player.Button);
                PruneNavHistory(player.Button);
            }
            else if (kindTabs.FirstOrDefault(t => ReferenceEquals(t.Button, button)) is { } kind)
            {
                if (!await ConfirmCloseAsync(null, kind)) continue;
                kindTabs.Remove(kind);
                RemoveEntityButton(kind.Button);
                PruneNavHistory(kind.Button);
            }
        }
        if (entityStrip.Children.Contains(keepButton) && !ReferenceEquals(activeEntityButton, keepButton))
            ActivateEntityButton(keepButton);
        UpdateTabNavButtons();
    }

    internal void CloseUnmodifiedEntityTabs()
    {
        if (busy) return;
        var oldActive = activeEntityButton;
        var unmodifiedPlayers = playerTabs.Where(t => !t.Dirty).ToArray();
        var unmodifiedKinds = kindTabs.Where(t => !t.Dirty).ToArray();

        foreach (var tab in unmodifiedPlayers)
        {
            if (ReferenceEquals(tab.Button, oldActive)) continue;
            DropTabDrafts(tab, null);
            playerTabs.Remove(tab);
            RemoveEntityButton(tab.Button);
            PruneNavHistory(tab.Button);
        }
        foreach (var tab in unmodifiedKinds)
        {
            if (ReferenceEquals(tab.Button, oldActive)) continue;
            DropTabDrafts(null, tab);
            kindTabs.Remove(tab);
            RemoveEntityButton(tab.Button);
            PruneNavHistory(tab.Button);
        }

        if (oldActive is not null)
        {
            if (unmodifiedPlayers.FirstOrDefault(t => ReferenceEquals(t.Button, oldActive)) is { } activePlayer)
            {
                DropTabDrafts(activePlayer, null);
                playerTabs.Remove(activePlayer);
                RemoveEntityButton(activePlayer.Button);
                PruneNavHistory(activePlayer.Button);
            }
            else if (unmodifiedKinds.FirstOrDefault(t => ReferenceEquals(t.Button, oldActive)) is { } activeKind)
            {
                DropTabDrafts(null, activeKind);
                kindTabs.Remove(activeKind);
                RemoveEntityButton(activeKind.Button);
                PruneNavHistory(activeKind.Button);
            }
        }
        UpdateTabNavButtons();
    }

    bool IsTabValidForHistory(Border tab) =>
        entityStrip.Children.Contains(tab) &&
        (playerTabs.Any(t => ReferenceEquals(t.Button, tab) && t.Player is not null)
         || kindTabs.Any(t => ReferenceEquals(t.Button, tab) && t.Content is not null));

    void RecordTabLeave(Border? nextTab)
    {
        if (navigatingTabHistory) return;
        PruneNavHistory();
        if (activeEntityButton is { } prev && !ReferenceEquals(prev, nextTab) && IsTabValidForHistory(prev))
        {
            if (navBackStack.Count == 0 || !ReferenceEquals(navBackStack[^1], prev))
            {
                navBackStack.Add(prev);
                if (navBackStack.Count > MaxNavHistory) navBackStack.RemoveAt(0);
            }
            navForwardStack.Clear();
        }
        UpdateTabNavButtons();
    }

    void PruneNavHistory(Border? removed = null)
    {
        navBackStack.RemoveAll(b => ReferenceEquals(b, removed) || !IsTabValidForHistory(b));
        navForwardStack.RemoveAll(b => ReferenceEquals(b, removed) || !IsTabValidForHistory(b));
        UpdateTabNavButtons();
    }

    void ClearNavigationHistory()
    {
        navBackStack.Clear();
        navForwardStack.Clear();
        UpdateTabNavButtons();
    }

    void UpdateTabNavButtons()
    {
        if (navBackButton is not null) navBackButton.IsEnabled = navBackStack.Count > 0;
        if (navForwardButton is not null) navForwardButton.IsEnabled = navForwardStack.Count > 0;
    }

    internal bool CycleEntityTab(int delta)
    {
        if (busy || backend.SaveChanged) return false;
        var buttons = entityStrip.Children.OfType<Border>().Where(CanActivateEntityTab).ToList();
        if (buttons.Count < 2) return false;
        int current = activeEntityButton is null ? -1 : buttons.FindIndex(b => ReferenceEquals(b, activeEntityButton));
        int next = current < 0
            ? (delta >= 0 ? 0 : buttons.Count - 1)
            : (current + delta + buttons.Count) % buttons.Count;
        ActivateEntityButton(buttons[next]);
        return ReferenceEquals(activeEntityButton, buttons[next]);
    }

    internal bool ActivateEntityTabAt(int index)
    {
        if (busy || backend.SaveChanged || index < 0) return false;
        var buttons = entityStrip.Children.OfType<Border>().ToList();
        if (index >= buttons.Count || !CanActivateEntityTab(buttons[index])) return false;
        ActivateEntityButton(buttons[index]);
        return ReferenceEquals(activeEntityButton, buttons[index]);
    }

    internal bool NavigateTabBack()
    {
        if (busy || backend.SaveChanged) return false;
        PruneNavHistory();
        while (navBackStack.Count > 0)
        {
            var target = navBackStack[^1];
            navBackStack.RemoveAt(navBackStack.Count - 1);
            if (ReferenceEquals(target, activeEntityButton) || !CanActivateEntityTab(target)) continue;
            var current = activeEntityButton;
            navigatingTabHistory = true;
            try
            {
                if (current is not null && IsTabValidForHistory(current) &&
                    (navForwardStack.Count == 0 || !ReferenceEquals(navForwardStack[^1], current)))
                {
                    navForwardStack.Add(current);
                    if (navForwardStack.Count > MaxNavHistory) navForwardStack.RemoveAt(0);
                }
                ActivateEntityButton(target);
                return ReferenceEquals(activeEntityButton, target);
            }
            finally
            {
                navigatingTabHistory = false;
                UpdateTabNavButtons();
            }
        }
        UpdateTabNavButtons();
        return false;
    }

    internal bool NavigateTabForward()
    {
        if (busy || backend.SaveChanged) return false;
        PruneNavHistory();
        while (navForwardStack.Count > 0)
        {
            var target = navForwardStack[^1];
            navForwardStack.RemoveAt(navForwardStack.Count - 1);
            if (ReferenceEquals(target, activeEntityButton) || !CanActivateEntityTab(target)) continue;
            var current = activeEntityButton;
            navigatingTabHistory = true;
            try
            {
                if (current is not null && IsTabValidForHistory(current) &&
                    (navBackStack.Count == 0 || !ReferenceEquals(navBackStack[^1], current)))
                {
                    navBackStack.Add(current);
                    if (navBackStack.Count > MaxNavHistory) navBackStack.RemoveAt(0);
                }
                ActivateEntityButton(target);
                return ReferenceEquals(activeEntityButton, target);
            }
            finally
            {
                navigatingTabHistory = false;
                UpdateTabNavButtons();
            }
        }
        UpdateTabNavButtons();
        return false;
    }

    void HighlightEntityTab()
    {
        foreach (var child in entityStrip.Children)
        {
            if (child is not Border border) continue;
            bool active = ReferenceEquals(border, activeEntityButton);
            border.Background = Brush(active ? "#171B2A" : "#0E111A");
            border.BorderBrush = active ? UiKit.Accent : UiKit.BorderSubtle;
            if (border.Child is StackPanel { Children: [TextBlock text, _] })
            {
                text.Foreground = Brush(active ? "#F8FAFC" : "#94A3B8");
                text.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }
    }

    void CloseUnified()
    {
        unifiedSearchVersion++;
        Interlocked.Exchange(ref unifiedSearchCts, null)?.Cancel();
        unifiedSelectedIndex = -1;
        unifiedTimer.Stop();
        searchOverlay.IsVisible = false;
        unifiedList.Children.Clear();
    }

    /// <summary>Drops the previous connection's catalogue only when Load Game replaces it.</summary>
    void ReleaseUnifiedCache()
    {
        ClearNavigationHistory();
        lock (unifiedCacheLock)
        {
            unifiedClubs = [];
            unifiedNations = [];
            unifiedCompetitions = [];
            unifiedStaff = [];
            unifiedStadiums = [];
            unifiedAwards = [];
            unifiedReferees = [];
            unifiedCities = [];
            unifiedNationNames = [];
            unifiedCacheGeneration++;
            Volatile.Write(ref unifiedStaticSnapshot, null);
            Volatile.Write(ref unifiedPlayerCache, null);
            unifiedCacheLoaded = false;
        }
    }

    void EnsureUnifiedCache(Action<string>? progress = null)
    {
        if (unifiedCacheLoaded || backend.Data is not { } data) return;
        unifiedClubs = data.Clubs;
        unifiedNations = data.Nations;
        unifiedCompetitions = data.Competitions;
        unifiedStaff = data.Staff;
        unifiedStadiums = data.Stadiums;
        unifiedAwards = data.Awards;
        unifiedReferees = data.Referees;
        unifiedCities = data.Cities;
        unifiedNationNames = data.Nations.Where(n => n.Address != 0).GroupBy(n => n.Address).ToDictionary(g => g.Key, g => g.First().DisplayName);
        Volatile.Write(ref unifiedStaticSnapshot, BuildUnifiedStaticSnapshot());
        unifiedCacheLoaded = true;
    }

    Task EnsureUnifiedCacheAsync(Action<string>? progress = null)
    {
        EnsureUnifiedCache(progress);
        return Task.CompletedTask;
    }

    static UnifiedIndexEntry MakeUnifiedEntry(string kind, string name, string? secondary, int? id, int weight, Action pick, Func<string>? metaFactory = null) =>
        new(
            kind,
            name,
            metaFactory,
            PlayersModule.FoldSearchText(name),
            PlayersModule.FoldSearchText(secondary),
            id,
            id is { } v ? v.ToString(Inv) : null,
            weight,
            pick);

    UnifiedStaticSnapshot BuildUnifiedStaticSnapshot()
    {
        var compSource = competitionScreen.Rows.Count > 0
            ? competitionScreen.Rows.Select(r => r.Competition).ToArray()
            : unifiedCompetitions;
        var competitions = new UnifiedIndexEntry[compSource.Count];
        for (int i = 0; i < compSource.Count; i++)
        {
            var comp = compSource[i];
            int rep = comp.Reputation;
            competitions[i] = MakeUnifiedEntry(
                "COMPETITION",
                comp.DisplayName,
                comp.ShortName,
                comp.Id,
                15,
                () => PickCompetition(comp),
                rep > 0 ? () => Loc.F("Rep {0}", rep) : null);
        }

        var clubsList = new List<UnifiedIndexEntry>(unifiedClubs.Count);
        foreach (var club in unifiedClubs)
        {
            if (club.Gender == Fm27Editor.Core.Offsets.Gender.Women) continue;
            string name = club.Name ?? club.DisplayName;
            clubsList.Add(MakeUnifiedEntry("CLUB", name, club.ShortName, club.Id, 14, () => PickClub(club)));
        }

        var staffList = new List<UnifiedIndexEntry>();
        if (staffRows.Count > 0)
        {
            foreach (var row in staffRows)
            {
                var staff = row.Staff;
                if (!StaffFilter.IsInUniversalSearch(staff)) continue;
                string job = row.Job;
                staffList.Add(MakeUnifiedEntry(
                    "STAFF",
                    row.Name,
                    staff.FullName,
                    staff.Id,
                    12,
                    () => PickStaff(staff),
                    () => string.Join(" · ", new[] { staff.Nationality?.DisplayName, job }.Where(s => !string.IsNullOrEmpty(s)))));
            }
        }
        else
        {
            foreach (var staff in unifiedStaff)
            {
                if (!StaffFilter.IsInUniversalSearch(staff)) continue;
                string job = StaffLabels.Job(staff.JobCode);
                staffList.Add(MakeUnifiedEntry(
                    "STAFF",
                    staff.DisplayName,
                    staff.FullName,
                    staff.Id,
                    12,
                    () => PickStaff(staff),
                    () => string.Join(" · ", new[] { staff.Nationality?.DisplayName, job }.Where(s => !string.IsNullOrEmpty(s)))));
            }
        }

        var nationSource = nationScreen.Rows.Count > 0
            ? nationScreen.Rows.Select(r => r.Nation).ToArray()
            : unifiedNations;
        var nations = new UnifiedIndexEntry[nationSource.Count];
        for (int i = 0; i < nationSource.Count; i++)
        {
            var nation = nationSource[i];
            nations[i] = MakeUnifiedEntry("NATION", nation.DisplayName, nation.ShortName, nation.Id, 11, () => PickNation(nation));
        }

        UnifiedIndexEntry[] stadiums;
        if (stadiumScreen.Rows.Count > 0)
        {
            stadiums = new UnifiedIndexEntry[stadiumScreen.Rows.Count];
            for (int i = 0; i < stadiumScreen.Rows.Count; i++)
            {
                var row = stadiumScreen.Rows[i];
                var stadium = row.Stadium;
                string owner = row.Owner;
                stadiums[i] = MakeUnifiedEntry("STADIUM", row.Name, null, row.Id, 10, () => PickStadium(stadium), string.IsNullOrEmpty(owner) ? null : () => owner);
            }
        }
        else
        {
            stadiums = new UnifiedIndexEntry[unifiedStadiums.Count];
            for (int i = 0; i < unifiedStadiums.Count; i++)
            {
                var stadium = unifiedStadiums[i];
                string owner = stadium.Owner?.DisplayName ?? "";
                stadiums[i] = MakeUnifiedEntry("STADIUM", stadium.DisplayName, null, stadium.Id, 10, () => PickStadium(stadium), string.IsNullOrEmpty(owner) ? null : () => owner);
            }
        }

        UnifiedIndexEntry[] awards;
        if (awardScreen.Rows.Count > 0)
        {
            awards = new UnifiedIndexEntry[awardScreen.Rows.Count];
            for (int i = 0; i < awardScreen.Rows.Count; i++)
            {
                var row = awardScreen.Rows[i];
                var award = row.Award;
                int rep = row.Reputation;
                awards[i] = MakeUnifiedEntry("AWARD", row.Name, award.ShortName, row.Id, 9, () => PickAward(award), rep > 0 ? () => Loc.F("Rep {0}", rep) : null);
            }
        }
        else
        {
            awards = new UnifiedIndexEntry[unifiedAwards.Count];
            for (int i = 0; i < unifiedAwards.Count; i++)
            {
                var award = unifiedAwards[i];
                int rep = award.Reputation;
                awards[i] = MakeUnifiedEntry("AWARD", award.DisplayName, award.ShortName, award.Id, 9, () => PickAward(award), rep > 0 ? () => Loc.F("Rep {0}", rep) : null);
            }
        }

        var referees = new UnifiedIndexEntry[unifiedReferees.Count];
        for (int i = 0; i < unifiedReferees.Count; i++)
        {
            var referee = unifiedReferees[i];
            referees[i] = MakeUnifiedEntry("REFEREE", referee.DisplayName, null, referee.UniqueId, 8, () => refereeScreen.Pick(referee));
        }

        var nationNames = unifiedNationNames;
        var cities = new UnifiedIndexEntry[unifiedCities.Count];
        for (int i = 0; i < unifiedCities.Count; i++)
        {
            var city = unifiedCities[i];
            string nationName = nationNames.GetValueOrDefault(city.Nation, "");
            cities[i] = MakeUnifiedEntry("CITY", city.Name, null, city.Id, 7, () => cityScreen.Pick(city), nationName.Length > 0 ? () => nationName : null);
        }

        return new UnifiedStaticSnapshot(
            competitions,
            [.. clubsList],
            [.. staffList],
            nations,
            stadiums,
            awards,
            referees,
            cities);
    }

    UnifiedIndexEntry[] EnsureUnifiedPlayerEntries(IReadOnlyList<object> currentRows, CancellationToken ct) =>
        EnsureUnifiedPlayerEntries(currentRows, Volatile.Read(ref unifiedCacheGeneration), ct);

    UnifiedIndexEntry[] EnsureUnifiedPlayerEntries(IReadOnlyList<object> currentRows, int cacheGen, CancellationToken ct)
    {
        var cached = Volatile.Read(ref unifiedPlayerCache);
        if (cached is not null && ReferenceEquals(cached.Source, currentRows))
            return cached.Entries;

        var list = new List<UnifiedIndexEntry>();
        for (int i = 0; i < currentRows.Count; i++)
        {
            if ((i & 255) == 0) ct.ThrowIfCancellationRequested();
            if (currentRows[i] is not PlayerRecord player) continue;
            if (player.Gender == Fm27Editor.Core.Offsets.Gender.Women || player.Club?.Gender == Fm27Editor.Core.Offsets.Gender.Women) continue;
            list.Add(MakeUnifiedEntry(
                "PLAYER",
                player.DisplayName,
                player.FullName,
                player.Id,
                13,
                () => PickPlayer(player),
                () => string.Join(" · ", new[] { player.NationalityName, player.Club?.DisplayName ?? Loc.S("Free agent") }.Where(s => !string.IsNullOrEmpty(s)))));
        }
        var built = list.ToArray();
        lock (unifiedCacheLock)
        {
            if (!ct.IsCancellationRequested && cacheGen == unifiedCacheGeneration)
                Volatile.Write(ref unifiedPlayerCache, new UnifiedPlayerCache(currentRows, built));
        }
        return built;
    }

    static readonly string[] UnifiedArticles = ["le", "la", "les", "el", "los", "las", "il", "lo", "the", "de", "do", "da", "os", "as", "al", "das", "der", "die", "den"];

    static bool AnyWordStartsWith(ReadOnlySpan<char> folded, ReadOnlySpan<char> query)
    {
        if (query.IsEmpty || query.IndexOf(' ') >= 0) return false;
        int pos = 0;
        while (pos < folded.Length)
        {
            while (pos < folded.Length && folded[pos] == ' ') pos++;
            if (pos >= folded.Length) break;
            if (folded[pos..].StartsWith(query, StringComparison.Ordinal)) return true;
            int nextSpace = folded[pos..].IndexOf(' ');
            if (nextSpace < 0) break;
            pos += nextSpace + 1;
        }
        return false;
    }

    static bool MatchesLooseFolded(ReadOnlySpan<char> folded, string[] tokens)
    {
        for (int i = 0; i < tokens.Length; i++)
            if (!folded.Contains(tokens[i].AsSpan(), StringComparison.Ordinal)) return false;
        return true;
    }

    static int ScorePreFolded(string folded, string q, string[] qTokens)
    {
        if (string.IsNullOrWhiteSpace(folded)) return -1;
        if (folded == q) return 100;
        if (folded.StartsWith(q, StringComparison.Ordinal)) return 85;
        var span = folded.AsSpan();
        if (AnyWordStartsWith(span, q.AsSpan())) return 65;
        if (qTokens.Length > 1 && MatchesLooseFolded(span, qTokens)) return 45;
        if (span.Contains(q.AsSpan(), StringComparison.Ordinal)) return 20;
        return -1;
    }

    static List<UnifiedSearchResult> SearchUnifiedEntries(
        UnifiedStaticSnapshot staticSnap,
        UnifiedIndexEntry[] playerEntries,
        string raw,
        CancellationToken ct,
        IReadOnlyList<OpenTabSearchEntry>? openTabs = null)
    {
        const int MaxTotalResults = 300;
        const int MaxPerCategory = 120;

        ct.ThrowIfCancellationRequested();
        string query = PlayersModule.FoldSearchText(raw);
        if (query.Length == 0) return [];

        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool numericQuery = int.TryParse(raw, NumberStyles.Integer, Inv, out int idQuery);
        string withoutArticle = tokens.Length > 1 && UnifiedArticles.Contains(tokens[0]) ? string.Join(' ', tokens.Skip(1)) : query;
        string[] tokensWithoutArticle = withoutArticle == query ? tokens : withoutArticle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool hasArticleVariant = withoutArticle != query;

        var results = new List<UnifiedSearchResult>();
        if (openTabs is { Count: > 0 }) AddOpenTabMatches(results, openTabs, query, tokens, numericQuery, idQuery);

        void ScanCategory(UnifiedIndexEntry[] entries)
        {
            int catCount = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                if ((i & 63) == 0) ct.ThrowIfCancellationRequested();
                if (catCount >= MaxPerCategory) break;
                var entry = entries[i];
                int score;
                if (numericQuery && entry.Id == idQuery)
                {
                    score = 1000 + entry.Weight;
                }
                else
                {
                    int textScore = ScorePreFolded(entry.FoldedPrimary, query, tokens);
                    if (hasArticleVariant)
                    {
                        int alt = ScorePreFolded(entry.FoldedPrimary, withoutArticle, tokensWithoutArticle);
                        if (alt > textScore) textScore = alt;
                    }
                    if (entry.FoldedSecondary.Length > 0)
                    {
                        int sec = ScorePreFolded(entry.FoldedSecondary, query, tokens);
                        if (hasArticleVariant)
                        {
                            int secAlt = ScorePreFolded(entry.FoldedSecondary, withoutArticle, tokensWithoutArticle);
                            if (secAlt > sec) sec = secAlt;
                        }
                        if (sec > textScore) textScore = sec;
                    }
                    if (textScore < 0) continue;
                    score = textScore * 100 + entry.Weight;
                }
                results.Add(new(entry.Kind, entry.Name, entry.MetaFactory?.Invoke() ?? "", score, entry.Pick));
                catCount++;
            }
        }

        ScanCategory(staticSnap.Competitions);
        ScanCategory(staticSnap.Clubs);
        ScanCategory(playerEntries);
        ScanCategory(staticSnap.Staff);
        ScanCategory(staticSnap.Nations);
        ScanCategory(staticSnap.Stadiums);
        ScanCategory(staticSnap.Awards);
        ScanCategory(staticSnap.Referees);
        ScanCategory(staticSnap.Cities);

        ct.ThrowIfCancellationRequested();
        results.Sort((a, b) => b.TotalScore.CompareTo(a.TotalScore));
        if (results.Count > MaxTotalResults) results.RemoveRange(MaxTotalResults, results.Count - MaxTotalResults);
        return results;
    }

    IReadOnlyList<(string Command, string Aliases, string Meta, Action Run)> BuildUnifiedCommands() =>
    [
        ("Mass Edit", "mass edit bulk batch", Shortcuts.Label("Ctrl+M"), OpenMassEdit),
        ("Freezer Manager", "freezer dong bang", "", OpenCurrentFreezer),
        ("Edit History", "edit history lich su undo", "", () => _ = ShowEditHistoryAsync()),
        ("Gameplay Tools", "gameplay tools academy speed", "", OpenGameplayTools),
        ("Youth Intake Radar", "youth radar regen", "", OpenYouthIntakeRadarWindow),
        ("View Players Retirements", "retirements giai nghe", "", ShowRetirementsTab),
        ("View Future Transfers", "future transfers chuyen nhuong tuong lai", "", ShowFutureTransfersTab),
        ("Favourites", "favourites shortlists yeu thich danh sach", "", ShowFavourites),
        ("Settings", "settings cai dat", "", ShowSettings),
        ("Keyboard Shortcuts & Query Syntax", "shortcuts help phim tat cu phap", Shortcuts.Label("Ctrl+/"), ShowShortcutsDialog),
        ("Replay Onboarding Tour", "tour help guide huong dan", "F1", () => ShowTourStep(0)),
        ("Save Current Page", "save luu apply", Shortcuts.Label("Ctrl+S"), SaveCurrentEntity),
        ("Reload Screen", "reload refresh tai lai", Shortcuts.Label("Ctrl+R"), ReloadCurrentScreen),
        ("Module: Players", "players cau thu", "", () => SwitchModule("Players")),
        ("Module: Clubs", "clubs clb", "", () => SwitchModule("Clubs")),
        ("Module: Staff", "staff hlv nhan su", "", () => SwitchModule("Staff")),
        ("Module: Competitions", "competitions giai dau", "", () => SwitchModule("Competitions")),
        ("Module: Nations", "nations quoc gia", "", () => SwitchModule("Nations")),
        ("Module: Stadiums", "stadiums san van dong", "", () => SwitchModule("Stadiums")),
        ("Module: Cities", "cities thanh pho", "", () => SwitchModule("Cities")),
        ("Module: Awards", "awards giai thuong", "", () => SwitchModule("Awards")),
        ("Module: Referees", "referees trong tai", "", () => SwitchModule("Referees")),
        ("Module: Injury Types", "injury types chan thuong", "", () => SwitchModule("Injury Types")),
    ];

    List<UnifiedSearchResult> SearchUnifiedCommands(string rawCommandQuery)
    {
        string q = PlayersModule.FoldSearchText(rawCommandQuery.Trim());
        string[] tokens = q.Length == 0 ? [] : q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = new List<UnifiedSearchResult>();
        int orderWeight = 100;
        foreach (var (name, aliases, meta, run) in BuildUnifiedCommands())
        {
            string localized = Loc.S(name);
            int score;
            if (q.Length == 0)
            {
                score = 1000 + orderWeight;
            }
            else
            {
                int primary = ScorePreFolded(PlayersModule.FoldSearchText(localized), q, tokens);
                int eng = ScorePreFolded(PlayersModule.FoldSearchText(name), q, tokens);
                int alt = ScorePreFolded(PlayersModule.FoldSearchText(aliases), q, tokens);
                int best = Math.Max(primary, Math.Max(eng, alt));
                if (best < 0) { orderWeight--; continue; }
                score = best * 100 + orderWeight;
            }
            hits.Add(new UnifiedSearchResult("COMMAND", localized, meta, score, run));
            orderWeight--;
        }
        hits.Sort((a, b) => b.TotalScore.CompareTo(a.TotalScore));
        return hits;
    }

    sealed record OpenTabSearchEntry(string Title, string FoldedTitle, string KindLabel, int? Id, Action Pick);

    IReadOnlyList<OpenTabSearchEntry> SnapshotOpenTabEntries()
    {
        var list = new List<OpenTabSearchEntry>(playerTabs.Count + kindTabs.Count);
        foreach (var tab in playerTabs)
        {
            if (tab.Player is null) continue;
            var captured = tab;
            list.Add(new(captured.Title, PlayersModule.FoldSearchText(captured.Title), Loc.S("Player"), captured.Player.Id ?? captured.Identity.Id, () => ActivatePlayerTab(captured)));
        }
        foreach (var tab in kindTabs)
        {
            if (tab.Content is null) continue;
            var captured = tab;
            string kindLabel = captured.Kind.Length > 0 ? Loc.S(string.Concat(char.ToUpperInvariant(captured.Kind[0]), captured.Kind[1..])) : "";
            list.Add(new(captured.Title, PlayersModule.FoldSearchText(captured.Title), kindLabel,
                string.Equals(captured.Kind, "list", StringComparison.Ordinal) ? null : captured.Identity.Id,
                () => ActivateKindTab(captured)));
        }
        return list;
    }

    static void AddOpenTabMatches(List<UnifiedSearchResult> results, IReadOnlyList<OpenTabSearchEntry> openTabs, string query, string[] tokens, bool numericQuery, int idQuery)
    {
        for (int i = 0; i < openTabs.Count; i++)
        {
            var tab = openTabs[i];
            int score;
            if (numericQuery && tab.Id == idQuery) score = 210_000;
            else
            {
                int s = ScorePreFolded(tab.FoldedTitle, query, tokens);
                if (s < 0) continue;
                score = 200_000 + s * 100;
            }
            results.Add(new UnifiedSearchResult("OPEN TAB", tab.Title, tab.KindLabel, score, tab.Pick));
        }
    }

    internal IReadOnlyList<(string Kind, string Name, string Meta, int TotalScore)> SearchUnifiedForTest(string raw, CancellationToken ct = default)
    {
        string trimmed = raw.Trim();
        if (trimmed.Length == 0) return [];
        if (trimmed.StartsWith('>'))
            return SearchUnifiedCommands(trimmed[1..]).Select(r => (r.Kind, r.Name, r.Meta, r.TotalScore)).ToArray();
        var staticSnap = Volatile.Read(ref unifiedStaticSnapshot) ?? BuildUnifiedStaticSnapshot();
        var playerEntries = EnsureUnifiedPlayerEntries(rows, ct);
        var results = SearchUnifiedEntries(staticSnap, playerEntries, trimmed, ct, SnapshotOpenTabEntries());
        return results
            .Select(r => (r.Kind, r.Name, r.Meta, r.TotalScore))
            .ToArray();
    }

    async void RunUnifiedSearch()
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref unifiedSearchCts, cts)?.Cancel();
        var ct = cts.Token;
        try
        {
            string raw = (unifiedSearch.Text ?? "").Trim();
            if (raw.Length == 0)
            {
                lastUnifiedResults.Clear();
                unifiedSelectedIndex = -1;
                unifiedList.Children.Clear();
                unifiedResultsLabel.Text = Loc.S("Results");
                unifiedCountBadge.IsVisible = false;
                return;
            }
            if (raw.StartsWith('>'))
            {
                unifiedSearchVersion++;
                lastUnifiedResults = SearchUnifiedCommands(raw[1..]);
                RenderCurrentUnifiedResults();
                searchOverlay.IsVisible = true;
                return;
            }
            int version = ++unifiedSearchVersion;
            await EnsureUnifiedCacheAsync();
            if (version != unifiedSearchVersion || !searchOverlay.IsVisible) return;

            var staticSnap = Volatile.Read(ref unifiedStaticSnapshot);
            if (staticSnap is null)
            {
                staticSnap = BuildUnifiedStaticSnapshot();
                Volatile.Write(ref unifiedStaticSnapshot, staticSnap);
            }
            var currentRows = rows;
            int cacheGen = Volatile.Read(ref unifiedCacheGeneration);
            var openTabs = SnapshotOpenTabEntries();

            // Scoring every list (players, staff, 58k cities, 29k stadiums...) runs in the background; only the
            // newest keystroke's results are shown.
            var results = await Task.Run(() =>
            {
                var playerEntries = EnsureUnifiedPlayerEntries(currentRows, cacheGen, ct);
                return SearchUnifiedEntries(staticSnap, playerEntries, raw, ct, openTabs);
            }, ct);
            if (version != unifiedSearchVersion || !searchOverlay.IsVisible || ct.IsCancellationRequested) return;

            lastUnifiedResults = results;
            RenderCurrentUnifiedResults();
            searchOverlay.IsVisible = true;
        }
        catch (OperationCanceledException)
        {
            // Ignored when a newer keystroke or closing the overlay cancels the search.
        }
        catch (Exception ex)
        {
            status.Text = UserMessage.For(ex);
        }
        finally
        {
            Interlocked.CompareExchange(ref unifiedSearchCts, null, cts);
            cts.Dispose();
        }
    }

    void RenderCurrentUnifiedResults()
    {
        unifiedSelectedIndex = -1;
        unifiedList.Children.Clear();
        if (lastUnifiedResults.Count == 0)
        {
            unifiedResultsLabel.Text = Loc.S("Results");
            unifiedCountBadge.IsVisible = false;
            if (!string.IsNullOrWhiteSpace(unifiedSearch.Text))
            {
                unifiedList.Children.Add(ScreenLayout.Empty(
                    Loc.T("No matches found", "Không tìm thấy kết quả"),
                    Loc.T("Try another name, club, nation, competition, or ID.", "Thử tên khác, CLB, quốc gia, giải đấu hoặc ID.")));
            }
            return;
        }

        unifiedResultsLabel.Text = Loc.S("Results");
        unifiedResultsCountText.Text = lastUnifiedResults.Count.ToString(Inv);
        unifiedCountBadge.IsVisible = true;

        if (unifiedGroupByType)
        {
            string[] groupOrder = ["OPEN TAB", "COMMAND", "COMPETITION", "CLUB", "PLAYER", "STAFF", "REFEREE", "NATION", "STADIUM", "AWARD", "CITY"];
            var groups = lastUnifiedResults
                .GroupBy(r => r.Kind)
                .OrderBy(g =>
                {
                    int idx = Array.IndexOf(groupOrder, g.Key);
                    return idx >= 0 ? idx : 999;
                });

            foreach (var group in groups)
            {
                var groupItems = group.ToList();
                if (groupItems.Count == 0) continue;

                var headerBar = new Border
                {
                    Background = UiKit.SurfaceHeader,
                    BorderBrush = UiKit.BorderSubtle,
                    BorderThickness = new Thickness(0, 1, 0, 1),
                    Padding = new Thickness(10, 4),
                    Margin = new Thickness(0, 6, 0, 2),
                    CornerRadius = new CornerRadius(3),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new Border
                            {
                                Width = 3,
                                Height = 12,
                                CornerRadius = new CornerRadius(1.5),
                                Background = UiKit.Accent,
                                VerticalAlignment = VerticalAlignment.Center,
                            },
                            new TextBlock
                            {
                                Text = PluralizeKind(group.Key),
                                FontSize = 12.5,
                                FontWeight = FontWeight.Bold,
                                Foreground = UiKit.TextSecondary,
                                LetterSpacing = 0.5,
                                VerticalAlignment = VerticalAlignment.Center,
                            },
                            new Border
                            {
                                Background = UiKit.AccentSoft,
                                BorderBrush = UiKit.AccentBorder,
                                BorderThickness = new Thickness(1),
                                CornerRadius = new CornerRadius(8),
                                Padding = new Thickness(6, 1),
                                VerticalAlignment = VerticalAlignment.Center,
                                Child = new TextBlock
                                {
                                    Text = groupItems.Count.ToString(Inv),
                                    FontSize = 11.5,
                                    FontWeight = FontWeight.Bold,
                                    Foreground = UiKit.Brush("#E9D5FF"),
                                }
                            }
                        }
                    }
                };
                unifiedList.Children.Add(headerBar);

                foreach (var item in groupItems)
                {
                    unifiedList.Children.Add(CreateUnifiedResultRow(item, showPill: false));
                }
            }
        }
        else
        {
            foreach (var item in lastUnifiedResults)
            {
                unifiedList.Children.Add(CreateUnifiedResultRow(item, showPill: true));
            }
        }
    }

    Control CreateUnifiedResultRow(UnifiedSearchResult item, bool showPill)
    {
        var rowContent = new DockPanel { LastChildFill = true };
        var roleText = item.Kind switch
        {
            "OPEN TAB" => Loc.T("Open Tab", "Tab đang mở"),
            "COMMAND" => Loc.T("Command", "Lệnh nhanh"),
            _ => Loc.S(string.Concat(item.Kind[..1], item.Kind[1..].ToLowerInvariant())),
        };
        var role = new TextBlock
        {
            Text = roleText,
            FontSize = 12.5,
            Foreground = UiKit.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        DockPanel.SetDock(role, Dock.Right);
        rowContent.Children.Add(role);
        rowContent.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = item.Name, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = item.Meta, FontSize = 12.5, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center },
            },
        });
        var row = new Button
        {
            Content = rowContent,
            Tag = item,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = UiTokens.ControlCompact,
            Height = UiTokens.ControlCompact,
            Padding = new Thickness(UiTokens.SpaceSm, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        row.Click += (_, _) => { CloseUnified(); item.Pick(); };
        return row;
    }

    static string PluralizeKind(string kind) => kind switch
    {
        "OPEN TAB" => Loc.T("OPEN TABS", "TAB ĐANG MỞ"),
        "COMMAND" => Loc.T("COMMANDS", "LỆNH NHANH"),
        "COMPETITION" => Loc.S("COMPETITIONS"),
        "CLUB" => Loc.S("CLUBS"),
        "PLAYER" => Loc.S("PLAYERS"),
        "STAFF" => Loc.S("STAFF"),
        "NATION" => Loc.S("NATIONS"),
        "STADIUM" => Loc.S("STADIUMS"),
        "AWARD" => Loc.S("AWARDS"),
        "REFEREE" => Loc.S("REFEREES"),
        "CITY" => Loc.S("CITIES"),
        _ => Loc.S(kind)
    };

    static Border CreateKindPill(string kind)
    {
        string label = Loc.S(kind switch
        {
            "COMPETITION" => "Competition",
            "CLUB" => "Club",
            "PLAYER" => "Player",
            "STAFF" => "Staff",
            "NATION" => "Nation",
            "STADIUM" => "Stadium",
            "AWARD" => "Award",
            _ => kind
        });
        return UiKit.MetaPill(label, highlight: kind is "COMPETITION" or "PLAYER");
    }

    void PickCompetition(CompetitionRecord competition) => competitionScreen.Pick(competition);

    void HandleUnifiedKeyDown(KeyEventArgs e)
    {
        if (!searchOverlay.IsVisible || e.Handled) return;
        if (e.Key == Key.Escape)
        {
            CloseUnified();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            UpdateUnifiedSelection(unifiedSelectedIndex < 0 ? 0 : unifiedSelectedIndex + 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            UpdateUnifiedSelection(unifiedSelectedIndex <= 0 ? 0 : unifiedSelectedIndex - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ChooseFirstUnified();
            e.Handled = true;
        }
    }

    void UpdateUnifiedSelection(int index)
    {
        var items = unifiedList.Children.OfType<Button>().ToList();
        if (items.Count == 0)
        {
            unifiedSelectedIndex = -1;
            return;
        }
        unifiedSelectedIndex = Math.Clamp(index, 0, items.Count - 1);
        for (int i = 0; i < items.Count; i++)
        {
            bool isSelected = i == unifiedSelectedIndex;
            items[i].Background = isSelected ? UiKit.AccentSoft : Brushes.Transparent;
            items[i].BorderThickness = new Thickness(isSelected ? 2 : 0, 0, 0, 0);
            items[i].BorderBrush = isSelected ? UiKit.Accent : Brushes.Transparent;
        }
        items[unifiedSelectedIndex].BringIntoView();
    }

    void ChooseFirstUnified()
    {
        if (!searchOverlay.IsVisible) return;
        var items = unifiedList.Children.OfType<Button>().ToList();
        if (items.Count == 0) return;
        int idx = unifiedSelectedIndex >= 0 && unifiedSelectedIndex < items.Count ? unifiedSelectedIndex : 0;
        if (items[idx].Tag is UnifiedSearchResult chosen)
        {
            CloseUnified();
            chosen.Pick();
        }
        else
        {
            items[idx].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
    }

    bool collectingPlayerSave, playerRenderRequested, anyPlayerRender, playerSaveFailed;
    bool primaryPlayerSaveSucceeded = true, rebuildAfterPrimaryFailure;
    void SaveCurrentEntity()
    {
        if (!playerTabs.Any(t => ReferenceEquals(t.Root, bodyHost.Content))) { SaveCurrentEntityCore(); return; }
        collectingPlayerSave = true; playerRenderRequested = anyPlayerRender = playerSaveFailed = rebuildAfterPrimaryFailure = false;
        try { SaveCurrentEntityCore(); }
        catch (Exception ex) { playerSaveFailed = true; status.Text = UserMessage.For(ex); }
        finally
        {
            collectingPlayerSave = false;
            if (playerSaveFailed) { if (rebuildAfterPrimaryFailure) RenderEditor(); SetActiveTabDirty(true); }
            else if (anyPlayerRender) RenderEditor();
        }
    }

    void SaveCurrentEntityCore()
    {
        bool savedNote = false;
        if (playerTabs.Any(t => ReferenceEquals(t.Root, bodyHost.Content)) && selected?.Id is { } noteId && noteDrafts.ContainsKey(noteId))
        {
            try { SavePlayerNote(); savedNote = true; }
            catch (Exception ex) { playerSaveFailed = true; status.Text = UserMessage.For(ex); return; }
        }
        Button? primary = null;
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Root, bodyHost.Content)) is { } playerTab) primary = playerTab.Save;
        else if (bodyHost.Content is Control shownBody && screens.FirstOrDefault(s => s.OwnsBody(shownBody)) is { } screen) primary = screen.SaveButton;

        // The contract tab has no Save of its own: its edits are saved with the player's, by this one button.
        var pendingContracts = playerTabs.Any(t => ReferenceEquals(t.Root, bodyHost.Content)) && selected is { } shownPlayer
            ? contractDrafts.Where(c => c.Value.Player.Address == shownPlayer.Address && c.Value.Changes.Count > 0).ToArray()
            : [];
        // Every tab's own Save button is hidden; this one button runs them all (and the entity's own Save), once each.
        var subSaves = bodyHost.Content is Visual root
            ? root.GetVisualDescendants().OfType<Button>()
                .Where(b => !ReferenceEquals(b, primary) && b.IsEnabled && SectionHost.IsSaveButton(b))
                .ToArray()
            : [];
        bool ranAny = false;
        foreach (var (key, draft) in pendingContracts)
            if (selected is { } owner)
            {
                SaveContract(owner, draft, key == owner.Address ? 0UL : key); ranAny = true;
                if (draft.Changes.Count > 0) { playerSaveFailed = true; return; }
            }
        foreach (var button in subSaves)
            if (button.IsEnabled)
            {
                playerRenderRequested = false; RaiseClick(button); ranAny = true;
                if (collectingPlayerSave && !playerRenderRequested && button.IsEnabled) { playerSaveFailed = true; return; }
                if (collectingPlayerSave && playerRenderRequested) button.IsEnabled = false;
            }
        // Local editors must finish before primary Save removes/rebases the shared attribute draft.
        if (primary is { IsEnabled: true })
        {
            playerRenderRequested = false; primaryPlayerSaveSucceeded = true;
            RaiseClick(primary); ranAny = true;
            if (collectingPlayerSave && !primaryPlayerSaveSucceeded)
            {
                playerSaveFailed = true; rebuildAfterPrimaryFailure = playerRenderRequested; return;
            }
        }
        if (ranAny || savedNote) return;

        status.Text = Loc.S("No unsaved changes");
    }

    async void OpenCurrentFreezer()
    {
        try
        {
            if (backend.State.Status != ConnectionStatus.Connected) { status.Text = Loc.S("Load game first"); return; }
            if (backend.Freezer is null) { status.Text = backend.FreezeError is { } err ? Loc.F("Freezer unavailable: {0}", err) : Loc.S("Freezer unavailable"); return; }
            await ShowFreezerManagerAsync();
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    async Task ShowEditHistoryAsync()
    {
        if (backend.State.Status != ConnectionStatus.Connected || backend.Edits?.Journal is not { } journal) { status.Text = Loc.S("Load game first"); return; }
        EditHistoryWindow? window = null;
        window = new EditHistoryWindow(journal, backend.Session.Memory, text => status.Text = text, RefreshAfterHistoryUndo, backend.Edits,
            onOpenEntity: (kind, name) => OpenEntityFromHistory(kind, name, window));
        await window.ShowDialog(this);
    }

    bool OpenEntityFromHistory(string kind, string entityName, EditHistoryWindow? historyWindow)
    {
        if (busy || backend.SaveChanged) return false;
        if (kind is "Player")
        {
            var player = rows.OfType<PlayerRecord>().FirstOrDefault(p => string.Equals(p.DisplayName, entityName, StringComparison.OrdinalIgnoreCase));
            if (player is not null)
            {
                historyWindow?.Close();
                PickPlayer(player);
                return true;
            }
        }
        else if (kind is "Club")
        {
            var club = clubScreen.Rows.Select(r => r.Club).FirstOrDefault(c => string.Equals(c.DisplayName, entityName, StringComparison.OrdinalIgnoreCase))
                ?? clubCache?.FirstOrDefault(c => string.Equals(c.DisplayName, entityName, StringComparison.OrdinalIgnoreCase));
            if (club is not null)
            {
                historyWindow?.Close();
                PickClub(club);
                return true;
            }
        }
        else if (kind is "Staff")
        {
            var staff = staffScreen.Rows.Select(r => r.Staff).FirstOrDefault(s => string.Equals(s.DisplayName, entityName, StringComparison.OrdinalIgnoreCase))
                ?? backend.Data?.Staff.FirstOrDefault(s => string.Equals(s.DisplayName, entityName, StringComparison.OrdinalIgnoreCase));
            if (staff is not null)
            {
                historyWindow?.Close();
                PickStaff(staff);
                return true;
            }
        }
        return false;
    }

    /// <summary>After an undo from the history window: re-read the open player so the page shows the restored values.</summary>
    void RefreshAfterHistoryUndo()
    {
        try
        {
            if (selected is { } player && backend.Players.Reload(player.Address) is { } fresh)
            {
                fresh.GameDate = backend.GameDate;
                ReplaceRow(fresh);
                selected = fresh;
                RenderEditor();
            }
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    void PickPlayer(PlayerRecord player)
    {
        SwitchModule("Players");
        updating = true;
        grid.SelectedItem = player;
        updating = false;
        selected = player;
        ShowDetailTab(player);
    }

    async Task OpenPlayerClubAsync(ulong address)
    {
        if (busy || backend.SaveChanged) return;
        int requestGeneration = generation;
        try
        {
            var session = backend.Session;
            var players = rows;
            var clubs = clubCache ?? await Task.Run(() => session.LoadClubs(players.OfType<PlayerRecord>().ToArray()));
            if (busy || backend.SaveChanged || requestGeneration != generation) return;
            clubCache = clubs;
            var club = clubs.FirstOrDefault(c => c.Address == address);
            if (club is null) { status.Text = Loc.S("Club unavailable"); return; }
            PickClub(club);
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    async Task OpenPlayerNationAsync(ulong address)
    {
        if (busy || backend.SaveChanged) return;
        int requestGeneration = generation;
        try
        {
            var session = backend.Session;
            var nations = nationCatalogue ?? await Task.Run(() => session.Nations.LoadAll());
            if (busy || backend.SaveChanged || requestGeneration != generation) return;
            nationCatalogue = nations;
            var nation = nations.FirstOrDefault(n => n.Address == address);
            if (nation is null) { status.Text = Loc.S("Nation unavailable"); return; }
            PickNation(nation);
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    void OpenPlayerCompetition(ulong address)
    {
        try
        {
            var competition = backend.Session.Competitions.Reload(address);
            if (competition is null) { status.Text = Loc.S("Competition unavailable"); return; }
            competitionScreen.Pick(competition);
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    void PickNation(NationRecord nation) => nationScreen.Pick(nation);

    void PickStadium(Fm27Editor.Core.Stadiums.StadiumRecord stadium) => stadiumScreen.Pick(stadium);

    void PickAward(Fm27Editor.Core.Awards.AwardRecord award) => awardScreen.Pick(award);

    void SwitchModule(string title)
    {
        foreach (var header in moduleRoots.Keys)
        {
            if (header.StartsWith(title, StringComparison.OrdinalIgnoreCase))
            {
                ShowModule(header);
                return;
            }
        }
        for (int i = 0; i < modules.ItemCount; i++)
        {
            if (modules.Items[i] is IEditorModule candidate && candidate.Title.StartsWith(title, StringComparison.OrdinalIgnoreCase))
            {
                modules.SelectedIndex = i;
                return;
            }
        }
    }
}
