using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record RadarWindowRow(UpcomingIntakeWindow Window)
    {
        public string Nation => Window.Nation;
        public string UsualRange => Window.WindowText;
        public string Status => Window.IsOpen
            ? Loc.T("Open now", "Đang mở")
            : Loc.T("Upcoming", "Sắp tới");
        public string Countdown => Window.IsOpen
            ? Loc.T($"{Window.DaysRemaining}d left", $"Còn {Window.DaysRemaining} ngày")
            : Loc.T($"In {Window.DaysUntilOpen}d", $"Còn {Window.DaysUntilOpen} ngày");
        public string NextDates => $"{DateSetting.Format(Window.NextStart)} – {DateSetting.Format(Window.NextEnd)}";
        public int SortOrder => Window.IsOpen ? -1000 + Window.DaysRemaining : Window.DaysUntilOpen;
    }

    sealed record RadarProspectRow(RegenProspect Prospect, string PersonalityName)
    {
        public string ScoreText => Prospect.WonderkidProspectScore.ToString("0.0", CultureInfo.InvariantCulture);
        public string Name => Prospect.Player.DisplayName;
        public string AgeText => Prospect.Age?.ToString(CultureInfo.InvariantCulture) ?? "?";
        public string Club => Prospect.Player.ClubName;
        public string Nation => Prospect.Player.NationalityName;
        public string Positions => Prospect.Player.PositionSummary;
        public string BestRole => $"{Prospect.BestRole.Code} ({Prospect.BestRoleScore.ToString("0.0", CultureInfo.InvariantCulture)})";
        public string CaText => Prospect.CurrentAbility.ToString(CultureInfo.InvariantCulture);
        public string PaText => Prospect.PotentialAbility.ToString(CultureInfo.InvariantCulture);
        public string ProfText => Prospect.Professionalism.ToString(CultureInfo.InvariantCulture);
        public string DetText => Prospect.Determination.ToString(CultureInfo.InvariantCulture);
        public string InjText => Prospect.InjuryProneness.ToString(CultureInfo.InvariantCulture);
        public string SourceText => Prospect.Source == RegenDiscoverySource.BaselineDiff
            ? Loc.T("Baseline diff", "So với mốc")
            : Loc.T("Age ≤17 + ID", "Tuổi ≤17 + ID");
    }

    sealed record RadarCandidateRow(YouthCandidate Candidate)
    {
        public string Name => Candidate.DisplayName;
        public string Positions => Candidate.PositionSummary;
        public string AgeText => Candidate.Age?.ToString(CultureInfo.InvariantCulture) ?? "?";
        public string BornText => Candidate.DateOfBirth is { } d ? DateSetting.Format(d) : "";
        public string Nation => Candidate.NationalityName ?? "";
        public string City => Candidate.CityOfBirthName ?? "";
        public string HeightText => Candidate.Height.ToString(CultureInfo.InvariantCulture);
        public string CaText => Candidate.CurrentAbility.ToString(CultureInfo.InvariantCulture);
        public string PaText => Candidate.PotentialAbility.ToString(CultureInfo.InvariantCulture);
        public string DetText => Candidate.Attribute(PlayerAttribute.Determination).ToString(CultureInfo.InvariantCulture);
    }

    sealed record RadarClubChoice(ulong Address, string Name, bool IsHuman)
    {
        public override string ToString() => IsHuman
            ? $"{Name} ({Loc.T("My Club", "CLB của tôi")})"
            : Name;
    }

    sealed record RadarHorizonChoice(int Days, string En, string Vi)
    {
        public override string ToString() => Loc.T(En, Vi);
    }

    sealed record RadarStyleChoice(TacticalStyle Style, string En, string Vi)
    {
        public override string ToString() => Loc.T(En, Vi);
    }

    Window? youthIntakeRadarWindow;
    HashSet<int>? radarBaselineIds;
    DateOnly? radarBaselineDate;
    DateTime? radarBaselineCapturedAt;

    /// <summary>
    /// Opens the Legitimate Youth Intake Radar &amp; Regen Diff window: Tab 1 tracks upcoming/active global intake
    /// windows and scans newly spawned regens against a baseline snapshot; Tab 2 inspects the user's club youth
    /// candidates and spawned academy prospects.
    /// </summary>
    void OpenYouthIntakeRadarWindow()
    {
        if (youthIntakeRadarWindow is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var windowCts = new CancellationTokenSource();
        CancellationTokenSource? radarCts = null;
        CancellationTokenSource? clubCts = null;
        int radarGen = 0;
        int clubGen = 0;
        bool isClosed = false;

        bool IsConnected() => !isClosed && backend.State.Status == ConnectionStatus.Connected && !backend.SaveChanged;

        DateOnly CurrentDisplayDate()
        {
            if (IsConnected())
            {
                try { if (backend.GameDate is { } gd) return gd; }
                catch { }
            }
            return DateOnly.FromDateTime(DateTime.Today);
        }

        void OpenProspectPlayer(PlayerRecord player)
        {
            OpenPlayerFromSquad(player);
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        void WireOpenOnActivate(DataGrid targetGrid, Func<object?, PlayerRecord?> extractPlayer, Action<object?>? onUnavailable = null)
        {
            targetGrid.DoubleTapped += (_, e) =>
            {
                if (!UiKit.OnRow(e)) return;
                if (extractPlayer(targetGrid.SelectedItem) is { } p) OpenProspectPlayer(p);
                else onUnavailable?.Invoke(targetGrid.SelectedItem);
            };
            targetGrid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                if (extractPlayer(targetGrid.SelectedItem) is { } p)
                {
                    OpenProspectPlayer(p);
                    e.Handled = true;
                }
                else if (targetGrid.SelectedItem is not null && onUnavailable is not null)
                {
                    onUnavailable(targetGrid.SelectedItem);
                    e.Handled = true;
                }
            }, RoutingStrategies.Tunnel);
        }

        // --- Tab 1: Intake Calendar & Regen Diff Scanner ---
        var horizons = new[]
        {
            new RadarHorizonChoice(14, "Next 14 days", "14 ngày tới"),
            new RadarHorizonChoice(30, "Next 30 days", "30 ngày tới"),
            new RadarHorizonChoice(366, "All nations", "Tất cả quốc gia"),
        };
        var horizonCombo = new ComboBox
        {
            ItemsSource = horizons,
            SelectedIndex = 0,
            MinWidth = 150,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
        };
        var nationSearch = new TextBox
        {
            Watermark = Loc.T("Filter nation…", "Lọc quốc gia…"),
            MinWidth = 170,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
        };
        var gameDateLabel = new TextBlock
        {
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var windowSummary = new TextBlock
        {
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var windowsGrid = ToolGrid.Create();
        windowsGrid.Height = 200;
        windowsGrid.Columns.Add(ToolGrid.StarText<RadarWindowRow>("Nation", r => r.Nation, 1.3, 120, "Nation", "#F1F5F9", bold: true));
        windowsGrid.Columns.Add(ToolGrid.Text<RadarWindowRow>("Window", r => r.UsualRange, 145, "Usual seasonal intake window"));
        windowsGrid.Columns.Add(ToolGrid.Text<RadarWindowRow>("Status", r => r.Status, 95, "Active or upcoming status"));
        windowsGrid.Columns.Add(ToolGrid.Text<RadarWindowRow>("Countdown", r => r.Countdown, 120, "Days remaining or until open"));
        windowsGrid.Columns.Add(ToolGrid.Text<RadarWindowRow>("Next Dates", r => r.NextDates, 195, "Resolved window dates"));
        ToolGrid.EnableSort(windowsGrid, new Dictionary<string, Func<RadarWindowRow, IComparable?>>
        {
            ["Nation"] = r => r.Nation.ToLowerInvariant(),
            ["Window"] = r => (r.Window.Window.StartMonth * 100) + r.Window.Window.StartDay,
            ["Status"] = r => r.Window.IsOpen ? 0 : 1,
            ["Countdown"] = r => r.SortOrder,
            ["Next Dates"] = r => r.Window.NextStart,
        });

        void RefreshWindows()
        {
            var today = CurrentDisplayDate();
            bool liveDate = IsConnected() && backend.GameDate is not null;
            gameDateLabel.Text = liveDate
                ? Loc.T($"In-game date: {DateSetting.Format(today)}", $"Ngày trong game: {DateSetting.Format(today)}")
                : Loc.T($"Reference date: {DateSetting.Format(today)} (not connected)", $"Ngày tham chiếu: {DateSetting.Format(today)} (chưa kết nối)");

            int horizon = (horizonCombo.SelectedItem as RadarHorizonChoice)?.Days ?? 14;
            string needle = (nationSearch.Text ?? "").Trim();
            var upcoming = YouthIntakeRadar.UpcomingWindows(today, horizon)
                .Where(w => needle.Length == 0 || w.Nation.Contains(needle, StringComparison.OrdinalIgnoreCase))
                .Select(w => new RadarWindowRow(w))
                .ToList();
            ToolGrid.SetItems(windowsGrid, upcoming);

            int openCount = upcoming.Count(r => r.Window.IsOpen);
            windowSummary.Text = Loc.T(
                $"{openCount} open now · {upcoming.Count - openCount} upcoming",
                $"{openCount} đang mở · {upcoming.Count - openCount} sắp tới");
        }

        horizonCombo.SelectionChanged += (_, _) => RefreshWindows();
        nationSearch.TextChanged += (_, _) => RefreshWindows();

        var calendarHeader = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = UiTokens.SpaceSm,
            LineSpacing = UiTokens.SpaceXs,
            Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm, UiTokens.SpaceMd, UiTokens.SpaceXs),
            Children = { gameDateLabel, horizonCombo, nationSearch, windowSummary },
        };
        var calendarBody = new StackPanel
        {
            Spacing = UiTokens.SpaceXs,
            Children = { calendarHeader, windowsGrid },
        };
        var calendarCard = UiKit.Card("Intake Calendar", calendarBody);

        // Regen Diff & Prospect Scanner controls
        var captureBaselineBtn = new Button
        {
            Content = Loc.T("Capture Baseline Snapshot", "Chụp mốc Baseline"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(UiTokens.SpaceMd, 0),
        };
        var scanNewgensBtn = new Button
        {
            Content = Loc.T("Scan Newgens Since Baseline", "Quét Newgen từ mốc"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(UiTokens.SpaceMd, 0),
            Classes = { "accent" },
        };
        var maxAgeBox = new NumericUpDown
        {
            Minimum = 14,
            Maximum = 23,
            Value = 17,
            Width = 76,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FormatString = "0",
        };
        var minPaBox = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 200,
            Value = 100,
            Width = 84,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FormatString = "0",
        };
        var styleCombo = new ComboBox
        {
            ItemsSource = new[]
            {
                new RadarStyleChoice(TacticalStyle.Balanced, "Balanced", "Cân bằng"),
                new RadarStyleChoice(TacticalStyle.Possession, "Possession", "Kiểm soát bóng"),
                new RadarStyleChoice(TacticalStyle.HighPress, "High press", "Pressing tầm cao"),
                new RadarStyleChoice(TacticalStyle.CounterAttack, "Counter-attack", "Phản công"),
            },
            SelectedIndex = 0,
            MinWidth = 145,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
        };
        var prospectSearch = new TextBox
        {
            Watermark = Loc.T("Filter name, club, nation, role…", "Lọc tên, CLB, quốc gia, vai trò…"),
            MinWidth = 190,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
        };
        var baselineStatus = new TextBlock
        {
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };
        var scanStatus = new TextBlock
        {
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextMuted,
            TextWrapping = TextWrapping.Wrap,
        };

        void UpdateBaselineLabel()
        {
            if (radarBaselineIds is null)
            {
                baselineStatus.Text = Loc.T(
                    "Baseline: none captured (Scan will filter Age ≤ Max Age & known Regen IDs).",
                    "Mốc Baseline: chưa chụp (Quét sẽ lọc theo Tuổi ≤ tối đa & ID Regen).");
                return;
            }
            string datePart = radarBaselineDate is { } d ? DateSetting.Format(d) : Loc.T("unknown date", "chưa rõ ngày");
            string timePart = radarBaselineCapturedAt is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
            baselineStatus.Text = Loc.T(
                $"Baseline: {radarBaselineIds.Count:N0} players captured ({datePart} {timePart}).",
                $"Mốc Baseline: đã lưu {radarBaselineIds.Count:N0} cầu thủ ({datePart} {timePart}).");
        }
        UpdateBaselineLabel();

        var prospectsGrid = ToolGrid.Create();
        prospectsGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Score", r => r.ScoreText, 62, "Composite Wonderkid Prospect Score (0-100)"));
        prospectsGrid.Columns.Add(ToolGrid.StarText<RadarProspectRow>("Name", r => r.Name, 1.35, 130, "Player name (double-click or Enter to open)", "#F1F5F9", bold: true));
        prospectsGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Age", r => r.AgeText, 46, "Age"));
        prospectsGrid.Columns.Add(ToolGrid.StarText<RadarProspectRow>("Club", r => r.Club, 1.0, 100, "Club"));
        prospectsGrid.Columns.Add(ToolGrid.StarText<RadarProspectRow>("Nation", r => r.Nation, 0.85, 85, "Nationality"));
        prospectsGrid.Columns.Add(ToolGrid.Text<RadarProspectRow>("Pos", r => r.Positions, 82, "Natural positions"));
        prospectsGrid.Columns.Add(ToolGrid.Text<RadarProspectRow>("Best Role", r => r.BestRole, 128, "Best tactical role fit (TacticalScout)"));
        prospectsGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("CA", r => r.CaText, 46, "Current Ability"));
        prospectsGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("PA", r => r.PaText, 46, "Potential Ability"));
        prospectsGrid.Columns.Add(ToolGrid.Text<RadarProspectRow>("Personality", r => r.PersonalityName, 125, "Personality classification"));
        prospectsGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Prof", r => r.ProfText, 48, "Professionalism (1-20)"));
        prospectsGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Det", r => r.DetText, 46, "Determination (1-20)"));
        prospectsGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Inj", r => r.InjText, 46, "Injury Proneness (1-20, lower is better)"));
        prospectsGrid.Columns.Add(ToolGrid.Text<RadarProspectRow>("Source", r => r.SourceText, 105, "Discovery mode"));
        ToolGrid.EnableSort(prospectsGrid, new Dictionary<string, Func<RadarProspectRow, IComparable?>>
        {
            ["Score"] = r => r.Prospect.WonderkidProspectScore,
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Age"] = r => r.Prospect.Age,
            ["Club"] = r => r.Club.ToLowerInvariant(),
            ["Nation"] = r => r.Nation.ToLowerInvariant(),
            ["Pos"] = r => r.Positions.ToLowerInvariant(),
            ["Best Role"] = r => r.Prospect.BestRoleScore,
            ["CA"] = r => r.Prospect.CurrentAbility,
            ["PA"] = r => r.Prospect.PotentialAbility,
            ["Personality"] = r => r.PersonalityName.ToLowerInvariant(),
            ["Prof"] = r => r.Prospect.Professionalism,
            ["Det"] = r => r.Prospect.Determination,
            ["Inj"] = r => r.Prospect.InjuryProneness,
            ["Source"] = r => r.SourceText,
        });
        WireOpenOnActivate(prospectsGrid, item => (item as RadarProspectRow)?.Prospect.Player);

        List<RadarProspectRow> allScannedRows = [];
        void ApplyProspectFilter()
        {
            string q = (prospectSearch.Text ?? "").Trim();
            var filtered = allScannedRows.Where(r => q.Length == 0
                || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Club.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Nation.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.BestRole.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.PersonalityName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            ToolGrid.SetItems(prospectsGrid, filtered);
            if (allScannedRows.Count > 0)
            {
                scanStatus.Text = filtered.Count == allScannedRows.Count
                    ? Loc.T($"Showing {filtered.Count:N0} ranked regen prospects. Double-click or press Enter to inspect.", $"Hiển thị {filtered.Count:N0} regen tiềm năng. Nhấp đúp hoặc nhấn Enter để mở hồ sơ.")
                    : Loc.T($"Showing {filtered.Count:N0} of {allScannedRows.Count:N0} prospects.", $"Hiển thị {filtered.Count:N0}/{allScannedRows.Count:N0} regen.");
            }
        }
        prospectSearch.TextChanged += (_, _) => ApplyProspectFilter();

        captureBaselineBtn.Click += async (_, _) =>
        {
            int gen = radarGen;
            try
            {
                if (isClosed) return;
                if (!IsConnected())
                {
                    scanStatus.Text = Loc.S("Load game first");
                    status.Text = Loc.S("Load game first");
                    return;
                }

                radarCts?.Cancel();
                radarCts?.Dispose();
                radarCts = CancellationTokenSource.CreateLinkedTokenSource(windowCts.Token);
                var token = radarCts.Token;
                gen = ++radarGen;

                captureBaselineBtn.IsEnabled = false;
                scanNewgensBtn.IsEnabled = false;
                scanStatus.Text = Loc.T("Capturing baseline snapshot from live game…", "Đang chụp mốc dữ liệu cầu thủ từ game…");

                var session = backend.Session;
                var result = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    var livePlayers = session.Players.LoadAll();
                    token.ThrowIfCancellationRequested();
                    var ids = YouthIntakeRadar.CaptureBaselineIds(livePlayers);
                    var floor = RegenIds.FirstCreatedId(ids);
                    var date = session.ReadGameDate();
                    return (Ids: ids, Floor: floor, Date: date);
                }, token);

                if (isClosed || token.IsCancellationRequested || gen != radarGen) return;

                RegenIds.Current = result.Floor;
                radarBaselineIds = result.Ids;
                radarBaselineDate = result.Date;
                radarBaselineCapturedAt = DateTime.Now;
                UpdateBaselineLabel();
                RefreshWindows();
                scanStatus.Text = Loc.T(
                    $"Baseline captured ({result.Ids.Count:N0} players). Advance in FM past an intake day, then press Scan Newgens Since Baseline.",
                    $"Đã lưu mốc ({result.Ids.Count:N0} cầu thủ). Qua ngày tuyển trẻ trong FM rồi bấm Quét Newgen từ mốc.");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!isClosed && gen == radarGen)
                    scanStatus.Text = UserMessage.For(ex);
            }
            finally
            {
                if (!isClosed && gen == radarGen)
                {
                    captureBaselineBtn.IsEnabled = true;
                    scanNewgensBtn.IsEnabled = true;
                }
            }
        };

        scanNewgensBtn.Click += async (_, _) =>
        {
            int gen = radarGen;
            try
            {
                if (isClosed) return;
                if (!IsConnected())
                {
                    scanStatus.Text = Loc.S("Load game first");
                    status.Text = Loc.S("Load game first");
                    return;
                }

                radarCts?.Cancel();
                radarCts?.Dispose();
                radarCts = CancellationTokenSource.CreateLinkedTokenSource(windowCts.Token);
                var token = radarCts.Token;
                gen = ++radarGen;

                captureBaselineBtn.IsEnabled = false;
                scanNewgensBtn.IsEnabled = false;
                int maxAge = (int)(maxAgeBox.Value ?? 17);
                int minPa = (int)(minPaBox.Value ?? 0);
                var style = (styleCombo.SelectedItem as RadarStyleChoice)?.Style ?? TacticalStyle.Balanced;
                var baselineCopy = radarBaselineIds is null ? null : new HashSet<int>(radarBaselineIds);
                scanStatus.Text = Loc.T("Scanning live game database and ranking prospects…", "Đang quét toàn bộ dữ liệu game và xếp hạng triển vọng…");

                var session = backend.Session;
                var outcome = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    var today = session.ReadGameDate() ?? backend.GameDate;
                    var livePlayers = session.Players.LoadAll();
                    token.ThrowIfCancellationRequested();
                    foreach (var p in livePlayers) p.GameDate = today;
                    var floor = RegenIds.FirstCreatedId(livePlayers.Where(p => p.Id is not null).Select(p => p.Id!.Value));
                    var scan = YouthIntakeRadar.ScanRegens(livePlayers, baselineCopy, today, maxAge, minPa, style, floor);
                    token.ThrowIfCancellationRequested();
                    var rowsOut = scan.Prospects.Select(p =>
                    {
                        var personality = p.Personality;
                        try
                        {
                            var cached = ScoutingMetrics.Personality(p.Player);
                            if (cached.Id != 255) personality = cached;
                        }
                        catch { }
                        return new RadarProspectRow(p, personality.Name);
                    }).ToList();
                    return (Scan: scan, Floor: floor, Rows: rowsOut);
                }, token);

                if (isClosed || token.IsCancellationRequested || gen != radarGen) return;

                RegenIds.Current = outcome.Floor;
                allScannedRows = outcome.Rows;
                RefreshWindows();
                ApplyProspectFilter();
                if (allScannedRows.Count == 0)
                {
                    ToolGrid.SetItems(prospectsGrid, Array.Empty<RadarProspectRow>());
                    scanStatus.Text = outcome.Scan.UsedBaselineDiff
                        ? Loc.T("No newly spawned regens found since baseline matching your filters.", "Không tìm thấy regen mới nào từ mốc phù hợp với bộ lọc.")
                        : outcome.Scan.RegenIdFloor is null
                            ? Loc.T("No created regen ID block detected yet in this save (try capturing a baseline before intake day).", "Chưa phát hiện dải ID regen trong file save này (hãy chụp mốc Baseline trước ngày tuyển trẻ).")
                            : Loc.T("No regens matched the current age/PA filters.", "Không có regen nào khớp bộ lọc tuổi/PA.");
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!isClosed && gen == radarGen)
                    scanStatus.Text = UserMessage.For(ex);
            }
            finally
            {
                if (!isClosed && gen == radarGen)
                {
                    captureBaselineBtn.IsEnabled = true;
                    scanNewgensBtn.IsEnabled = true;
                }
            }
        };

        var scannerControls = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = UiTokens.SpaceSm,
            LineSpacing = UiTokens.SpaceXs,
            Children =
            {
                captureBaselineBtn,
                scanNewgensBtn,
                new TextBlock { Text = Loc.T("Max Age", "Tuổi tối đa"), VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextMuted, FontSize = UiTokens.FontBody },
                maxAgeBox,
                new TextBlock { Text = Loc.T("Min PA", "PA tối thiểu"), VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextMuted, FontSize = UiTokens.FontBody },
                minPaBox,
                styleCombo,
                prospectSearch,
            },
        };
        var scannerToolbar = new StackPanel
        {
            Spacing = UiTokens.SpaceXs,
            Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm, UiTokens.SpaceMd, UiTokens.SpaceXs),
            Children = { scannerControls, baselineStatus, scanStatus },
        };
        var scannerDock = new DockPanel();
        DockPanel.SetDock(scannerToolbar, Dock.Top);
        scannerDock.Children.Add(scannerToolbar);
        scannerDock.Children.Add(prospectsGrid);
        var scannerCard = UiKit.Card("Regen Diff & Wonderkid Prospect Radar", scannerDock, fill: true);

        var tab1Grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = UiTokens.SpaceSm,
            Margin = new Thickness(UiTokens.SpaceMd),
        };
        Grid.SetRow(calendarCard, 0);
        Grid.SetRow(scannerCard, 1);
        tab1Grid.Children.Add(calendarCard);
        tab1Grid.Children.Add(scannerCard);

        // --- Tab 2: Own Club Youth Candidates ---
        var clubCombo = new ComboBox
        {
            MinWidth = 260,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
        };
        var refreshClubBtn = new Button
        {
            Content = Loc.T("Refresh Candidates", "Làm mới ứng viên"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(UiTokens.SpaceMd, 0),
        };
        var clubInfoLabel = new TextBlock
        {
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        var candidatesStatus = new TextBlock
        {
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs, UiTokens.SpaceMd, UiTokens.SpaceXs),
        };

        var candidatesGrid = ToolGrid.Create();
        candidatesGrid.Columns.Add(ToolGrid.StarText<RadarCandidateRow>("Name", c => c.Name, 1.35, 130, "Candidate name", "#F1F5F9", bold: true));
        candidatesGrid.Columns.Add(ToolGrid.Text<RadarCandidateRow>("Pos", c => c.Positions, 90, "Natural positions"));
        candidatesGrid.Columns.Add(ToolGrid.Number<RadarCandidateRow>("Age", c => c.AgeText, 48, "Age"));
        candidatesGrid.Columns.Add(ToolGrid.Number<RadarCandidateRow>("Born", c => c.BornText, 88, "Date of birth"));
        candidatesGrid.Columns.Add(ToolGrid.StarText<RadarCandidateRow>("Nation", c => c.Nation, 0.9, 85, "Nationality"));
        candidatesGrid.Columns.Add(ToolGrid.StarText<RadarCandidateRow>("City", c => c.City, 0.9, 85, "City of birth"));
        candidatesGrid.Columns.Add(ToolGrid.Number<RadarCandidateRow>("Ht.", c => c.HeightText, 50, "Height (cm)"));
        candidatesGrid.Columns.Add(ToolGrid.Number<RadarCandidateRow>("CA", c => c.CaText, 48, "Current Ability"));
        candidatesGrid.Columns.Add(ToolGrid.Number<RadarCandidateRow>("PA", c => c.PaText, 48, "Potential Ability"));
        candidatesGrid.Columns.Add(ToolGrid.Number<RadarCandidateRow>("Det", c => c.DetText, 48, "Determination"));
        ToolGrid.EnableSort(candidatesGrid, new Dictionary<string, Func<RadarCandidateRow, IComparable?>>
        {
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Pos"] = r => r.Positions.ToLowerInvariant(),
            ["Age"] = r => r.Candidate.Age,
            ["Born"] = r => r.Candidate.DateOfBirth,
            ["Nation"] = r => r.Nation.ToLowerInvariant(),
            ["City"] = r => r.City.ToLowerInvariant(),
            ["Ht."] = r => r.Candidate.Height,
            ["CA"] = r => r.Candidate.CurrentAbility,
            ["PA"] = r => r.Candidate.PotentialAbility,
            ["Det"] = r => r.Candidate.Attribute(PlayerAttribute.Determination),
        });
        WireOpenOnActivate(
            candidatesGrid,
            item =>
            {
                if (item is not RadarCandidateRow row) return null;
                var c = row.Candidate;
                return rows.OfType<PlayerRecord>().FirstOrDefault(p =>
                    p.Club?.Address == c.ClubAddress
                    && p.DateOfBirth == c.DateOfBirth
                    && string.Equals(p.DisplayName, c.DisplayName, StringComparison.OrdinalIgnoreCase));
            },
            _ =>
            {
                candidatesStatus.Text = Loc.T(
                    "Pre-intake candidate is not yet a spawned player record. Edit in Clubs → Youth Intake, or wait until intake day.",
                    "Ứng viên trước ngày tuyển chưa thành cầu thủ chính thức. Hãy chỉnh ở Clubs → Youth Intake hoặc đợi tới ngày tuyển.");
            });

        var clubYouthGrid = ToolGrid.Create();
        clubYouthGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Score", r => r.ScoreText, 62, "Composite Wonderkid Prospect Score"));
        clubYouthGrid.Columns.Add(ToolGrid.StarText<RadarProspectRow>("Name", r => r.Name, 1.35, 130, "Player name (double-click or Enter to open)", "#F1F5F9", bold: true));
        clubYouthGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Age", r => r.AgeText, 46, "Age"));
        clubYouthGrid.Columns.Add(ToolGrid.Text<RadarProspectRow>("Pos", r => r.Positions, 82, "Natural positions"));
        clubYouthGrid.Columns.Add(ToolGrid.Text<RadarProspectRow>("Best Role", r => r.BestRole, 128, "Best tactical role fit"));
        clubYouthGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("CA", r => r.CaText, 46, "Current Ability"));
        clubYouthGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("PA", r => r.PaText, 46, "Potential Ability"));
        clubYouthGrid.Columns.Add(ToolGrid.Text<RadarProspectRow>("Personality", r => r.PersonalityName, 125, "Personality classification"));
        clubYouthGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Prof", r => r.ProfText, 48, "Professionalism"));
        clubYouthGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Det", r => r.DetText, 46, "Determination"));
        clubYouthGrid.Columns.Add(ToolGrid.Number<RadarProspectRow>("Inj", r => r.InjText, 46, "Injury Proneness"));
        ToolGrid.EnableSort(clubYouthGrid, new Dictionary<string, Func<RadarProspectRow, IComparable?>>
        {
            ["Score"] = r => r.Prospect.WonderkidProspectScore,
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Age"] = r => r.Prospect.Age,
            ["Pos"] = r => r.Positions.ToLowerInvariant(),
            ["Best Role"] = r => r.Prospect.BestRoleScore,
            ["CA"] = r => r.Prospect.CurrentAbility,
            ["PA"] = r => r.Prospect.PotentialAbility,
            ["Personality"] = r => r.PersonalityName.ToLowerInvariant(),
            ["Prof"] = r => r.Prospect.Professionalism,
            ["Det"] = r => r.Prospect.Determination,
            ["Inj"] = r => r.Prospect.InjuryProneness,
        });
        WireOpenOnActivate(clubYouthGrid, item => (item as RadarProspectRow)?.Prospect.Player);

        bool populatedClubs = false;
        bool suppressClubChange = false;

        async Task RefreshClubCandidatesAsync()
        {
            if (isClosed) return;
            if (!IsConnected())
            {
                clubInfoLabel.Text = Loc.S("Load game first");
                candidatesStatus.Text = Loc.T("Connect to a loaded FM27 save to inspect your club's youth candidates.", "Kết nối với file save FM27 đang mở để xem ứng viên trẻ của CLB.");
                ToolGrid.SetItems(candidatesGrid, Array.Empty<RadarCandidateRow>());
                ToolGrid.SetItems(clubYouthGrid, Array.Empty<RadarProspectRow>());
                return;
            }

            clubCts?.Cancel();
            clubCts?.Dispose();
            clubCts = CancellationTokenSource.CreateLinkedTokenSource(windowCts.Token);
            var token = clubCts.Token;
            int gen = ++clubGen;

            refreshClubBtn.IsEnabled = false;
            try
            {
                var session = backend.Session;
                if (!populatedClubs)
                {
                    var humanClubAddrs = await Task.Run(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        return ReadCurrentHumanManagers(session)
                            .Where(m => m.Club is not null)
                            .Select(m => (m.Club!.Address, Name: m.Club.DisplayName))
                            .DistinctBy(x => x.Address)
                            .ToList();
                    }, token);

                    if (isClosed || token.IsCancellationRequested || gen != clubGen) return;

                    suppressClubChange = true;
                    var humanSet = humanClubAddrs.Select(x => x.Address).ToHashSet();
                    var choices = new List<RadarClubChoice>();
                    foreach (var h in humanClubAddrs)
                        choices.Add(new RadarClubChoice(h.Address, h.Name, IsHuman: true));
                    if (clubCache is not null)
                    {
                        foreach (var c in clubCache.OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase))
                            if (!humanSet.Contains(c.Address))
                                choices.Add(new RadarClubChoice(c.Address, c.DisplayName, IsHuman: false));
                    }
                    clubCombo.ItemsSource = choices;
                    int defaultIdx = 0;
                    if (humanClubAddrs.Count == 0 && selectedClub is { } sel)
                    {
                        int found = choices.FindIndex(c => c.Address == sel.Address);
                        if (found >= 0) defaultIdx = found;
                    }
                    clubCombo.SelectedIndex = choices.Count > 0 ? defaultIdx : -1;
                    suppressClubChange = false;
                    populatedClubs = true;
                }

                if (clubCombo.SelectedItem is not RadarClubChoice picked)
                {
                    clubInfoLabel.Text = Loc.T("No club available.", "Không có CLB nào.");
                    ToolGrid.SetItems(candidatesGrid, Array.Empty<RadarCandidateRow>());
                    ToolGrid.SetItems(clubYouthGrid, Array.Empty<RadarProspectRow>());
                    return;
                }

                var clubPlayersSnapshot = rows.OfType<PlayerRecord>()
                    .Where(p => p.Club?.Address == picked.Address)
                    .ToList();
                var nationsSnapshot = nationCatalogue;
                int? floorOverride = RegenIds.Current;

                candidatesStatus.Text = Loc.T($"Reading youth candidates for {picked.Name}…", $"Đang đọc ứng viên trẻ cho {picked.Name}…");
                var result = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    var today = session.ReadGameDate() ?? backend.GameDate;
                    string? nationName = null;
                    try
                    {
                        ulong natAddr = session.NationOfClub(picked.Address);
                        nationName = nationsSnapshot?.FirstOrDefault(n => n.Address == natAddr)?.DisplayName;
                    }
                    catch { }

                    IReadOnlyList<YouthCandidate> preIntake = [];
                    string? readNote = null;
                    if (session.Profile.YouthCandidates is null)
                    {
                        readNote = Loc.S("Youth intake is not available for this game build.");
                    }
                    else
                    {
                        try
                        {
                            preIntake = session.YouthCandidates.ReadForClub(picked.Address);
                            foreach (var c in preIntake) c.GameDate = today;
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or MemoryAccessException or StaleObjectException)
                        {
                            readNote = Loc.T(
                                "Pre-intake candidate pool unavailable right now (outside intake preview window).",
                                "Chưa có danh sách ứng viên trước ngày tuyển (ngoài cửa sổ xem trước lứa trẻ).");
                        }
                    }

                    token.ThrowIfCancellationRequested();
                    var scan = YouthIntakeRadar.ScanRegens(
                        clubPlayersSnapshot,
                        baselineIds: null,
                        gameDate: today,
                        maxAge: 18,
                        minPotentialAbility: 0,
                        style: TacticalStyle.Balanced,
                        regenIdFloorOverride: floorOverride);
                    var spawnedRows = scan.Prospects.Select(p =>
                    {
                        var personality = p.Personality;
                        try
                        {
                            var cached = ScoutingMetrics.Personality(p.Player);
                            if (cached.Id != 255) personality = cached;
                        }
                        catch { }
                        return new RadarProspectRow(p, personality.Name);
                    }).ToList();

                    return (Today: today, Nation: nationName, PreIntake: preIntake, Note: readNote, Spawned: spawnedRows);
                }, token);

                if (isClosed || token.IsCancellationRequested || gen != clubGen) return;

                var usual = YouthIntakeWindows.UsualFor(result.Nation);
                string windowSuffix = usual is null
                    ? ""
                    : Loc.T($" · Usual window: {YouthIntakeWindows.FormatUsual(usual)}", $" · Lịch thường lệ: {YouthIntakeWindows.FormatUsual(usual)}");
                clubInfoLabel.Text = $"{picked.Name}{(string.IsNullOrEmpty(result.Nation) ? "" : $" ({result.Nation})")}{windowSuffix}";

                var candidateRows = result.PreIntake
                    .OrderByDescending(c => c.PotentialAbility)
                    .ThenByDescending(c => c.CurrentAbility)
                    .Select(c => new RadarCandidateRow(c))
                    .ToList();
                ToolGrid.SetItems(candidatesGrid, candidateRows);
                ToolGrid.SetItems(clubYouthGrid, result.Spawned);

                candidatesStatus.Text = result.Note ?? (candidateRows.Count == 0
                    ? Loc.T("No pre-intake youth candidates found for this club right now.", "CLB này hiện chưa có ứng viên lứa trẻ nào.")
                    : Loc.T($"Found {candidateRows.Count:N0} pre-intake candidates and {result.Spawned.Count:N0} club U18 regens.", $"Tìm thấy {candidateRows.Count:N0} ứng viên trước tuyển và {result.Spawned.Count:N0} regen U18 tại CLB."));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!isClosed && gen == clubGen)
                    candidatesStatus.Text = UserMessage.For(ex);
            }
            finally
            {
                if (!isClosed && gen == clubGen)
                    refreshClubBtn.IsEnabled = true;
            }
        }

        refreshClubBtn.Click += async (_, _) =>
        {
            try { await RefreshClubCandidatesAsync(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!isClosed) candidatesStatus.Text = UserMessage.For(ex); }
        };
        clubCombo.SelectionChanged += async (_, _) =>
        {
            if (suppressClubChange) return;
            try { await RefreshClubCandidatesAsync(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!isClosed) candidatesStatus.Text = UserMessage.For(ex); }
        };

        var clubTopBar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = UiTokens.SpaceSm,
            LineSpacing = UiTokens.SpaceXs,
            Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm, UiTokens.SpaceMd, UiTokens.SpaceXs),
            Children = { clubCombo, refreshClubBtn, clubInfoLabel },
        };

        var preIntakeDock = new DockPanel();
        var preHeader = new StackPanel { Children = { clubTopBar, candidatesStatus } };
        DockPanel.SetDock(preHeader, Dock.Top);
        preIntakeDock.Children.Add(preHeader);
        preIntakeDock.Children.Add(candidatesGrid);
        var preIntakeCard = UiKit.Card("Pre-Intake Youth Candidates", preIntakeDock, fill: true);
        var clubRegenCard = UiKit.Card("Club Youth Regens (Double-click / Enter to open)", clubYouthGrid, fill: true);

        var tab2Grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,*"),
            RowSpacing = UiTokens.SpaceSm,
            Margin = new Thickness(UiTokens.SpaceMd),
        };
        Grid.SetRow(preIntakeCard, 0);
        Grid.SetRow(clubRegenCard, 1);
        tab2Grid.Children.Add(preIntakeCard);
        tab2Grid.Children.Add(clubRegenCard);

        var tabs = UiKit.OptionTabs(
        [
            (Loc.T("Intake Calendar", "Lịch lứa trẻ"), tab1Grid),
            (Loc.T("Own Club Youth Candidates", "Ứng viên trẻ CLB của bạn"), tab2Grid),
        ],
        selectedIndex: 0,
        onSelected: idx => { if (idx == 1 && !populatedClubs) _ = RefreshClubCandidatesAsync(); },
        stretchContent: true);

        RefreshWindows();

        var window = new Window
        {
            Title = Loc.T("Youth Intake Radar & Regen Diff", "Radar Lứa Trẻ & So Sánh Regen"),
            Width = 1120,
            Height = 760,
            MinWidth = 860,
            MinHeight = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = UiKit.WindowBg,
            Foreground = UiKit.TextPrimary,
            Content = tabs,
        };
        youthIntakeRadarWindow = window;
        window.Closed += (_, _) =>
        {
            isClosed = true;
            ++radarGen;
            ++clubGen;
            try { windowCts.Cancel(); } catch { }
            radarCts?.Dispose();
            clubCts?.Dispose();
            windowCts.Dispose();
            if (ReferenceEquals(youthIntakeRadarWindow, window)) youthIntakeRadarWindow = null;
        };
        window.Show(this);
    }
}
