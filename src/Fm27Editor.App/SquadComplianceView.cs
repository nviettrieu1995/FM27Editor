using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Nations;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed class ClubComplianceState
    {
        public int? SelectedCompetitionId { get; set; }
        public bool U21Exempt { get; set; } = true;
        public HashSet<ulong> SelectedAddresses { get; } = [];
        public bool SelectionInitialized { get; set; }
        public Dictionary<ulong, bool> ManualHgc { get; } = [];
        public Dictionary<ulong, bool> ManualHgn { get; } = [];
    }

    readonly Dictionary<ulong, ClubComplianceState> clubComplianceStates = [];

    void ClearComplianceStates() => clubComplianceStates.Clear();

    sealed record ComplianceCompetitionOption(
        int Id,
        string Title,
        IReadOnlyList<CompetitionRuleVariant> Variants)
    {
        public override string ToString() => Title;
    }

    sealed class ComplianceGridRow
    {
        public required PlayerComplianceRow Data { get; init; }
        public required string Name { get; init; }
        public required string Positions { get; init; }
        public required string AgeText { get; init; }
        public required string Nationality { get; init; }
        public required string StatusTags { get; init; }
        public required string StatusFg { get; init; }
        public required string WageText { get; init; }
        public required string CitizenshipText { get; init; }
        public required string HgcTooltip { get; init; }
        public required string HgnTooltip { get; init; }
        public int Ca => Data.Player.CurrentAbility;
        public string CaText => Data.Player.CurrentAbility.ToString(CultureInfo.InvariantCulture);
    }

    Control BuildClubComplianceView(ClubEntry club, IReadOnlyList<PlayerRecord> squad)
    {
        var inv = CultureInfo.InvariantCulture;
        if (!clubComplianceStates.TryGetValue(club.Address, out var state))
        {
            state = new ClubComplianceState();
            clubComplianceStates[club.Address] = state;
        }
        if (!state.SelectionInitialized)
        {
            foreach (var p in squad)
                state.SelectedAddresses.Add(p.Address);
            state.SelectionInitialized = true;
        }

        var root = new StackPanel
        {
            Spacing = UiTokens.SpaceMd,
            Margin = new Thickness(UiTokens.SpaceSm, 0, 0, UiTokens.SpaceLg),
        };

        if (squad.Count == 0)
        {
            root.Children.Add(ScreenLayout.Empty(
                Loc.T("No squad players", "Không có cầu thủ"),
                Loc.T("No players were found in this club's squad.", "Không tìm thấy cầu thủ nào trong đội hình CLB này.")));
            return root;
        }

        // Controls header
        var compCombo = new ComboBox
        {
            MinWidth = 240,
            MaxWidth = 360,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FontSize = UiTokens.FontControl,
        };
        var u21Toggle = new CheckBox
        {
            Content = Loc.T("U21 Exempt (Age ≤ 21)", "Miễn đăng ký U21 (Tuổi ≤ 21)"),
            IsChecked = state.U21Exempt,
            FontSize = UiTokens.FontControl,
            Foreground = UiKit.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var selectAllBtn = ToolGrid.ToolButton(Loc.T("Select All", "Chọn hết"), () => { },
            Loc.T("Include every squad player in the simulated registration", "Chọn toàn bộ cầu thủ vào danh sách đăng ký giả lập"));
        selectAllBtn.Width = 92;
        var autoPickBtn = ToolGrid.ToolButton(Loc.T("Auto-Pick 25", "Tự chọn 25"), () => { },
            Loc.T("Select the highest-CA senior 25 players (keeping GKs) plus all U21s", "Chọn tối đa 25 cầu thủ trên 21 tuổi có CA cao nhất (giữ thủ môn) và toàn bộ U21"));
        autoPickBtn.Width = 104;
        var clearBtn = ToolGrid.ToolButton(Loc.T("Clear", "Bỏ chọn"), () => { },
            Loc.T("Clear all simulated registration selections", "Bỏ chọn toàn bộ cầu thủ"));
        clearBtn.Width = 76;

        var infoText = new TextBlock
        {
            Text = Loc.T("Loading competition rules & player eligibility…", "Đang tải luật giải đấu và điều kiện cầu thủ…"),
            FontSize = UiTokens.FontCaption,
            Foreground = UiKit.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var controlsWrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(UiTokens.SpaceSm),
            Children =
            {
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceSm, UiTokens.SpaceXs), Child = compCombo },
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceMd, UiTokens.SpaceXs), Child = u21Toggle },
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceXs, UiTokens.SpaceXs), Child = selectAllBtn },
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceXs, UiTokens.SpaceXs), Child = autoPickBtn },
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceMd, UiTokens.SpaceXs), Child = clearBtn },
            },
        };
        var controlsPanel = new StackPanel
        {
            Spacing = UiTokens.SpaceXs,
            Children =
            {
                controlsWrap,
                new Border { Margin = new Thickness(UiTokens.SpaceSm, 0, UiTokens.SpaceSm, UiTokens.SpaceSm), Child = infoText },
            },
        };
        root.Children.Add(UiKit.Card("Registration Simulator", controlsPanel));

        // Summary traffic-light strip + rule breakdown
        var statusPillStrip = new WrapPanel { Orientation = Orientation.Horizontal };
        var rulesBreakdownPanel = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, UiTokens.SpaceXs, 0, 0) };
        var summaryHost = new StackPanel
        {
            Spacing = UiTokens.SpaceXs,
            Margin = new Thickness(UiTokens.SpaceSm),
            Children = { statusPillStrip, rulesBreakdownPanel },
        };
        root.Children.Add(UiKit.Card("Compliance Traffic Lights", summaryHost));

        // Player table
        var grid = ToolGrid.Create();
        grid.SelectionMode = DataGridSelectionMode.Single;
        var currentRows = new List<ComplianceGridRow>();

        Action? recompute = null;

        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("Reg", "Include player in simulated squad registration"),
            Width = new DataGridLength(44),
            CellTemplate = new FuncDataTemplate<ComplianceGridRow>((row, _) =>
            {
                var box = new CheckBox
                {
                    IsChecked = row.Data.IsSelected,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    MinWidth = 0,
                    Padding = new Thickness(0),
                };
                box.IsCheckedChanged += (_, _) =>
                {
                    if (box.IsChecked == true) state.SelectedAddresses.Add(row.Data.Player.Address);
                    else state.SelectedAddresses.Remove(row.Data.Player.Address);
                    recompute?.Invoke();
                };
                return box;
            }),
        });
        grid.Columns.Add(ToolGrid.StarText<ComplianceGridRow>("Name", r => r.Name, 1.4, 120, "Player name (double-click to open)", "#F1F5F9", bold: true));
        grid.Columns.Add(ToolGrid.StarText<ComplianceGridRow>("Pos", r => r.Positions, 0.85, 76, "Natural/accomplished positions", "#C4B5FD"));
        grid.Columns.Add(ToolGrid.Number<ComplianceGridRow>("Age", r => r.AgeText, 72, "Age (U21 indicates exemption eligibility)"));
        grid.Columns.Add(ToolGrid.StarText<ComplianceGridRow>("Nat", r => r.Nationality, 0.9, 84, "Nationality"));
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("Eligibility", "Foreign / Non-EU / GK / Work permit flags", HorizontalAlignment.Left),
            Width = new DataGridLength(1.1, DataGridLengthUnitType.Star),
            MinWidth = 100,
            CellTemplate = new FuncDataTemplate<ComplianceGridRow>((row, _) => new TextBlock
            {
                Text = row.StatusTags,
                Foreground = UiKit.Brush(row.StatusFg),
                FontSize = UiTokens.FontBody,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 0),
            }),
        });
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("HGC", "Homegrown at Club (estimated from Contract.Joined/Age or relation rows; click to override)"),
            Width = new DataGridLength(62),
            CellTemplate = new FuncDataTemplate<ComplianceGridRow>((row, _) =>
            {
                var box = new CheckBox
                {
                    IsChecked = row.Data.IsHgc,
                    Content = row.Data.HgcSource == HomegrownStatusSource.ManualOverride ? "M" : row.Data.HgcSource == HomegrownStatusSource.RelationVerified ? "R" : row.Data.HgcSource == HomegrownStatusSource.EstimatedFromContractAndAge ? "~" : "",
                    FontSize = UiTokens.FontCaption,
                    Foreground = UiKit.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    MinWidth = 0,
                    Padding = new Thickness(2, 0),
                };
                ToolTip.SetTip(box, row.HgcTooltip);
                box.IsCheckedChanged += (_, _) =>
                {
                    state.ManualHgc[row.Data.Player.Address] = box.IsChecked == true;
                    recompute?.Invoke();
                };
                return box;
            }),
        });
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("HGN", "Homegrown in Nation (estimated from Contract.Joined/Age or relation rows; click to override)"),
            Width = new DataGridLength(62),
            CellTemplate = new FuncDataTemplate<ComplianceGridRow>((row, _) =>
            {
                var box = new CheckBox
                {
                    IsChecked = row.Data.IsHgn,
                    Content = row.Data.HgnSource == HomegrownStatusSource.ManualOverride ? "M" : row.Data.HgnSource == HomegrownStatusSource.RelationVerified ? "R" : row.Data.HgnSource == HomegrownStatusSource.EstimatedFromContractAndAge ? "~" : "",
                    FontSize = UiTokens.FontCaption,
                    Foreground = UiKit.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    MinWidth = 0,
                    Padding = new Thickness(2, 0),
                };
                ToolTip.SetTip(box, row.HgnTooltip);
                box.IsCheckedChanged += (_, _) =>
                {
                    state.ManualHgn[row.Data.Player.Address] = box.IsChecked == true;
                    recompute?.Invoke();
                };
                return box;
            }),
        });
        grid.Columns.Add(ToolGrid.Number<ComplianceGridRow>("Wage/wk", r => r.WageText, 92, "Weekly wage"));
        grid.Columns.Add(ToolGrid.Number<ComplianceGridRow>("Citizenship", r => r.CitizenshipText, 108, "Days in country / days remaining to citizenship"));
        grid.Columns.Add(ToolGrid.Number<ComplianceGridRow>("CA", r => r.CaText, 48, "Current Ability"));

        ToolGrid.EnableSort(grid, new Dictionary<string, Func<ComplianceGridRow, IComparable?>>
        {
            ["Reg"] = r => r.Data.IsSelected ? 0 : 1,
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Pos"] = r => r.Positions.ToLowerInvariant(),
            ["Age"] = r => r.Data.Age,
            ["Nat"] = r => r.Nationality.ToLowerInvariant(),
            ["Eligibility"] = r => r.StatusTags.ToLowerInvariant(),
            ["HGC"] = r => r.Data.IsHgc ? 0 : 1,
            ["HGN"] = r => r.Data.IsHgn ? 0 : 1,
            ["Wage/wk"] = r => r.Data.WeeklyWage,
            ["Citizenship"] = r => r.Data.DaysToCitizenship,
            ["CA"] = r => r.Ca,
        });

        grid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && grid.SelectedItem is ComplianceGridRow r)
                OpenPlayerFromSquad(r.Data.Player);
        };
        grid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && grid.SelectedItem is ComplianceGridRow r)
            {
                OpenPlayerFromSquad(r.Data.Player);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        root.Children.Add(UiKit.Card(
            Loc.T("Squad Registration Planner", "Bảng kế hoạch đăng ký cầu thủ"),
            new Border { Padding = new Thickness(UiTokens.SpaceSm), Child = grid }));

        // Async context populated once
        DateOnly? gameDate = null;
        ulong clubNationAddr = 0;
        int? clubNationId = null;
        string? clubNationName = null;
        int yearsToCitizen = 5;
        HashSet<ulong> euNationAddresses = [];
        Dictionary<ulong, PlayerComplianceMetadata> metadataMap = [];
        List<ComplianceCompetitionOption> compOptions = [];

        CancellationTokenSource? loadCts = null;
        int loadGeneration = 0;
        bool isDetached = false;
        bool isLoaded = false;
        bool isLoading = false;

        void RenderReport()
        {
            if (isDetached) return;
            var selectedComp = compCombo.SelectedItem as ComplianceCompetitionOption;
            var variants = selectedComp?.Variants ?? [];
            var options = new SquadComplianceOptions(
                SelectedAddresses: state.SelectedAddresses,
                ReferenceDate: gameDate,
                HomeNationAddress: clubNationAddr != 0 ? clubNationAddr : null,
                HomeNationId: clubNationId,
                HomeNationName: clubNationName,
                EuNationAddresses: euNationAddresses.Count > 0 ? euNationAddresses : null,
                PlayerMetadata: metadataMap,
                ManualHgcOverrides: state.ManualHgc,
                ManualHgnOverrides: state.ManualHgn,
                YearsToGainNationality: yearsToCitizen,
                U21ExemptFromMaxSquadSize: state.U21Exempt);

            var report = SquadComplianceAnalyzer.Analyze(variants, squad, options);

            // Rebuild status pills
            statusPillStrip.Children.Clear();
            var (ovLabel, ovFg, ovBg, ovBorder) = report.OverallStatus switch
            {
                ComplianceStatus.Fail => (Loc.T("NON-COMPLIANT", "VI PHẠM QUY ĐỊNH"), "#F87171", "#3A1822", "#7F1D1D"),
                ComplianceStatus.Warning => (Loc.T("WARNING", "CẢNH BÁO"), "#FBBF24", "#332512", "#78350F"),
                _ => (Loc.T("COMPLIANT", "ĐẠT QUY ĐỊNH"), "#34D399", "#102B24", "#065F46"),
            };
            statusPillStrip.Children.Add(CreateComplianceBadge(ovLabel, ovFg, ovBg, ovBorder));
            statusPillStrip.Children.Add(UiKit.MetaPill(Loc.T($"Selected: {report.SelectedCount}/{report.TotalSquadCount}", $"Đã chọn: {report.SelectedCount}/{report.TotalSquadCount}")));
            statusPillStrip.Children.Add(UiKit.MetaPill(Loc.T($"Senior: {report.SeniorSelectedCount}", $"Cầu thủ chính: {report.SeniorSelectedCount}")));
            statusPillStrip.Children.Add(UiKit.MetaPill(Loc.T($"U21 Exempt: {report.U21ExemptSelectedCount}", $"Miễn U21: {report.U21ExemptSelectedCount}"), highlight: report.U21ExemptSelectedCount > 0));
            statusPillStrip.Children.Add(UiKit.MetaPill(Loc.T($"GK: {report.GoalkeeperSelectedCount}", $"TM: {report.GoalkeeperSelectedCount}")));
            statusPillStrip.Children.Add(UiKit.MetaPill(Loc.T($"Foreign: {report.ForeignSelectedCount} · Non-EU: {report.NonEuSelectedCount}", $"Ngoại binh: {report.ForeignSelectedCount} · Ngoài EU: {report.NonEuSelectedCount}")));
            statusPillStrip.Children.Add(UiKit.MetaPill(Loc.T($"HGC (est.): {report.HgcSelectedCount} · HGN (est.): {report.HgnSelectedCount}", $"HGC (ước tính): {report.HgcSelectedCount} · HGN (ước tính): {report.HgnSelectedCount}")));
            statusPillStrip.Children.Add(UiKit.MetaPill(Loc.T($"Wage: {CurrencySetting.Format(report.TotalWeeklyWage)}/wk ({CurrencySetting.Format(report.TotalAnnualWage)}/yr)", $"Lương: {CurrencySetting.Format(report.TotalWeeklyWage)}/tuần ({CurrencySetting.Format(report.TotalAnnualWage)}/năm)")));

            rulesBreakdownPanel.Children.Clear();
            foreach (var check in report.Checks)
            {
                var (fg, bg, br) = check.Status switch
                {
                    ComplianceStatus.Fail => ("#F87171", "#3A1822", "#7F1D1D"),
                    ComplianceStatus.Warning => ("#FBBF24", "#332512", "#78350F"),
                    ComplianceStatus.Pass => ("#34D399", "#102B24", "#065F46"),
                    _ => ("#CBD5E1", "#191D2B", "#282F45"),
                };
                string checkLabel = LocalizeComplianceCheckLabel(check.Key, check.Label);
                string text = check.LimitValue.HasValue
                    ? $"{checkLabel}: {check.ActualText} ({check.LimitText})"
                    : $"{checkLabel}: {check.ActualText}";
                var badge = CreateComplianceBadge(text, fg, bg, br);
                ToolTip.SetTip(badge, check.Detail);
                rulesBreakdownPanel.Children.Add(badge);
            }

            currentRows = report.Players.Select(r =>
            {
                string ageText = r.Age is { } a
                    ? (r.IsU21Exempt ? $"{a.ToString(inv)} (U21)" : a.ToString(inv))
                    : "—";

                var tags = new List<string>();
                if (r.IsGoalkeeper) tags.Add("GK");
                if (r.IsNonEu) tags.Add("Non-EU");
                else if (r.IsForeign) tags.Add(Loc.T("Foreign", "Ngoại"));
                else tags.Add(Loc.T("Domestic", "Nội địa"));
                if (r.IsOnLoan) tags.Add(Loc.T("Loan", "Mượn"));
                if (r.HasWorkPermit == false) tags.Add(Loc.T("No WP", "Thiếu WP"));

                string statusFg = r.HasWorkPermit == false || r.IsNonEu ? "#FBBF24" : r.IsForeign ? "#93C5FD" : "#CBD5E1";

                string citizenText = r.IsForeign
                    ? r.DaysToCitizenship switch
                    {
                        0 => Loc.T("Eligible", "Đủ ĐK"),
                        { } rem => Loc.T($"{rem}d left", $"Còn {rem}d"),
                        null => r.DaysInCountry is { } d ? $"{d.ToString(inv)}d" : "—",
                    }
                    : Loc.T("Citizen", "Nội địa");

                string SourceDesc(HomegrownStatusSource src) => src switch
                {
                    HomegrownStatusSource.ManualOverride => Loc.T("Manual override (click to toggle)", "Chỉnh tay (nhấp để đổi)"),
                    HomegrownStatusSource.RelationVerified => Loc.T("Verified from game relation row (click to override)", "Xác nhận từ dữ liệu CLB/QG (nhấp để ghi đè)"),
                    HomegrownStatusSource.EstimatedFromContractAndAge => Loc.T("Estimated from Contract.Joined & Age — no raw HGC bit exists in FM27 (click to override)", "Ước tính từ Ngày gia nhập & Tuổi — FM27 không lưu bit HGC gốc (nhấp để ghi đè)"),
                    _ => Loc.T("Not homegrown (click to override)", "Không phải homegrown (nhấp để ghi đè)"),
                };

                return new ComplianceGridRow
                {
                    Data = r,
                    Name = r.Player.DisplayName,
                    Positions = SquadFormatters.FormatPositions(r.Player),
                    AgeText = ageText,
                    Nationality = r.Player.NationalityName,
                    StatusTags = string.Join(" · ", tags),
                    StatusFg = statusFg,
                    WageText = r.WeeklyWage > 0 ? CurrencySetting.Format(r.WeeklyWage) : "—",
                    CitizenshipText = citizenText,
                    HgcTooltip = SourceDesc(r.HgcSource),
                    HgnTooltip = SourceDesc(r.HgnSource),
                };
            }).ToList();

            ToolGrid.SetItems(grid, currentRows);
        }

        recompute = RenderReport;

        bool syncingControls = false;
        compCombo.SelectionChanged += (_, _) =>
        {
            if (syncingControls) return;
            if (compCombo.SelectedItem is ComplianceCompetitionOption opt)
                state.SelectedCompetitionId = opt.Id;
            RenderReport();
        };

        u21Toggle.IsCheckedChanged += (_, _) =>
        {
            state.U21Exempt = u21Toggle.IsChecked == true;
            RenderReport();
        };

        selectAllBtn.Click += (_, _) =>
        {
            state.SelectedAddresses.Clear();
            foreach (var p in squad) state.SelectedAddresses.Add(p.Address);
            RenderReport();
        };

        clearBtn.Click += (_, _) =>
        {
            state.SelectedAddresses.Clear();
            RenderReport();
        };

        autoPickBtn.Click += (_, _) =>
        {
            state.SelectedAddresses.Clear();
            var refDate = gameDate ?? squad.Select(p => p.GameDate).FirstOrDefault(d => d.HasValue) ?? DateOnly.FromDateTime(DateTime.Today);
            var ordered = squad.OrderByDescending(p => p.CurrentAbility).ToList();
            if (state.U21Exempt)
            {
                foreach (var p in ordered.Where(p => (p.AgeOn(refDate) ?? p.Age) is <= 21))
                    state.SelectedAddresses.Add(p.Address);
            }
            var seniors = ordered.Where(p => !state.SelectedAddresses.Contains(p.Address)).ToList();
            int slotsLeft = 25;
            foreach (var gk in seniors.Where(p => p.Position(PlayerPosition.Goalkeeper) >= 15).Take(3))
            {
                if (slotsLeft <= 0) break;
                state.SelectedAddresses.Add(gk.Address);
                slotsLeft--;
            }
            foreach (var p in seniors)
            {
                if (slotsLeft <= 0) break;
                if (state.SelectedAddresses.Add(p.Address))
                    slotsLeft--;
            }
            RenderReport();
        };

        root.DetachedFromVisualTree += (_, _) =>
        {
            isDetached = true;
            isLoading = false;
            ++loadGeneration;
            try { loadCts?.Cancel(); } catch { }
            loadCts?.Dispose();
            loadCts = null;
        };
        root.AttachedToVisualTree += (_, _) =>
        {
            isDetached = false;
            if (!isLoaded && !isLoading)
                _ = LoadComplianceContextAsync();
        };

        // Initial fast render before background metadata read finishes
        RenderReport();

        // Background read: club nation, EU agreements, competition squad rules, ArrivedInCountry, statuses
        _ = LoadComplianceContextAsync();

        async Task LoadComplianceContextAsync()
        {
            if (isLoaded || isLoading || isDetached) return;
            isLoading = true;
            loadCts?.Cancel();
            loadCts?.Dispose();
            loadCts = new CancellationTokenSource();
            var token = loadCts.Token;
            int gen = ++loadGeneration;

            GameSession? session = null;
            try
            {
                if (backend.State.Status == ConnectionStatus.Connected)
                    session = backend.Session;
            }
            catch { session = null; }

            if (session is null)
            {
                if (gen == loadGeneration)
                    isLoading = false;
                if (!isDetached && gen == loadGeneration)
                {
                    isLoaded = true;
                    infoText.Text = Loc.T(
                        "Offline preview · HGC/HGN estimated from Contract.Joined & Age (click checkboxes to override).",
                        "Chế độ xem ngoại tuyến · HGC/HGN ước tính từ Ngày gia nhập & Tuổi (nhấp ô kiểm để ghi đè).");
                }
                return;
            }

            infoText.Text = Loc.T("Loading competition rules & player eligibility…", "Đang tải luật giải đấu và điều kiện cầu thủ…");
            try
            {
                var loaded = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    DateOnly? gd = null;
                    try { gd = session.ReadGameDate(); } catch { }

                    ulong nationAddr = 0;
                    int? nationId = null;
                    string? nationName = null;
                    int citizenYears = 5;
                    var euAddrs = new HashSet<ulong>();

                    try
                    {
                        if (session.Profile.Club?.Nation is not null)
                            nationAddr = session.NationOfClub(club.Address);
                    }
                    catch { }

                    if (nationAddr != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        var nations = nationCatalogue ?? backend.Data?.Nations ?? [];
                        if (nations.Count == 0)
                        {
                            try { nations = session.Nations.LoadAll(); } catch { }
                        }
                        var natRecord = nations.FirstOrDefault(n => n.Address == nationAddr);
                        nationId = natRecord?.Id;
                        nationName = natRecord?.DisplayName;
                        euAddrs.Add(nationAddr);

                        try
                        {
                            var nfa = new NationFieldAccess(session.Memory, session.Profile, session.ModuleBase);
                            if (nfa.Read(nationAddr, NationField.YearsToGainNationality) is { } yrs and > 0 and <= 30)
                                citizenYears = (int)yrs;
                        }
                        catch { }

                        try
                        {
                            var euRows = session.NationAgreements.Read(nationAddr, NationAgreements.EuVector, []);
                            var euRegionTargets = euRows.Where(r => r.Kind == AgreementKind.Region && r.Target != 0).Select(r => r.Target).ToHashSet();
                            foreach (var r in euRows)
                            {
                                if (r.Kind == AgreementKind.Nation && r.Target != 0)
                                    euAddrs.Add(r.Target);
                            }
                            if (euRegionTargets.Count > 0 && nations.Count > 0)
                            {
                                foreach (var n in nations)
                                {
                                    token.ThrowIfCancellationRequested();
                                    if (session.NationAgreements.RegionOf(n.Address) is { } reg && euRegionTargets.Contains(reg.Address))
                                        euAddrs.Add(n.Address);
                                }
                            }
                        }
                        catch { }
                    }

                    // Discover club's primary competition + major/relevant competitions with squad rules
                    var options = new List<ComplianceCompetitionOption>();
                    var seenCompIds = new HashSet<int>();
                    ulong primaryTeamAddr = club.FirstTeam?.Address ?? (ClubCatalog.OrderedTeams(club).FirstOrDefault()?.Address ?? 0);
                    CompetitionRecord? primaryComp = null;

                    if (primaryTeamAddr != 0 && session.Profile.Competition is { } compOffsets)
                    {
                        try
                        {
                            ulong compAddr = session.Memory.ReadUInt64(primaryTeamAddr + (ulong)compOffsets.TeamCompetition);
                            if (compAddr != 0) primaryComp = session.Competitions.Reload(compAddr);
                        }
                        catch { }
                    }

                    if (primaryComp is not null && seenCompIds.Add(primaryComp.Id))
                    {
                        var variants = session.CompetitionSquadRules.ReadVariants(primaryComp);
                        options.Add(new ComplianceCompetitionOption(primaryComp.Id, primaryComp.DisplayName, variants));
                    }

                    var allComps = backend.Data?.Competitions ?? [];
                    if (allComps.Count == 0)
                    {
                        try { allComps = session.Competitions.LoadAll(); } catch { }
                    }

                    foreach (var p in squad)
                    {
                        token.ThrowIfCancellationRequested();
                        if (p.Division is { Address: > 0 } div)
                        {
                            try
                            {
                                if (session.Competitions.Reload(div.Address) is { } dc && seenCompIds.Add(dc.Id))
                                {
                                    var variants = session.CompetitionSquadRules.ReadVariants(dc);
                                    if (variants.Count > 0)
                                        options.Add(new ComplianceCompetitionOption(dc.Id, dc.DisplayName, variants));
                                }
                            }
                            catch { }
                        }
                    }

                    foreach (var comp in allComps.OrderByDescending(c => c.Reputation).Take(45))
                    {
                        token.ThrowIfCancellationRequested();
                        if (!seenCompIds.Add(comp.Id)) continue;
                        try
                        {
                            var variants = session.CompetitionSquadRules.ReadVariants(comp);
                            if (variants.Count > 0)
                                options.Add(new ComplianceCompetitionOption(comp.Id, comp.DisplayName, variants));
                        }
                        catch { }
                    }

                    // Always provide standard 25-man fallback preset
                    options.Add(new ComplianceCompetitionOption(-1, Loc.T("Standard 25-Man Preset (8 HGN, 4 HGC)", "Mẫu chuẩn 25 cầu thủ (8 HGN, 4 HGC)"),
                    [
                        new CompetitionRuleVariant(0x009, 25, false, ""),
                        new CompetitionRuleVariant(0x057, 2, true, ""),
                        new CompetitionRuleVariant(0x026, 4, true, ""),
                        new CompetitionRuleVariant(0x027, 8, true, ""),
                    ]));

                    // Per-player metadata
                    var clubTeamAddrs = club.Teams.Select(t => t.Address).ToHashSet();
                    var pMeta = new Dictionary<ulong, PlayerComplianceMetadata>();
                    int wpFlagsOffset = WorkPermitTable.FlagsFor(session.Profile);
                    Span<byte> fb = stackalloc byte[1];
                    foreach (var p in squad)
                    {
                        token.ThrowIfCancellationRequested();
                        DateOnly? arrived = null;
                        try
                        {
                            if (session.PlayerFields.Read(p, PlayerField.ArrivedInCountry) is { } rawArr)
                                arrived = SquadComplianceAnalyzer.DecodeArrivedInCountry(rawArr);
                        }
                        catch { }

                        bool? trainedClub = null, trainedNation = null, hasWp = null, onLoan = null;
                        IReadOnlyList<ulong>? secNations = null;
                        try
                        {
                            var statuses = session.ReadStatuses(p);
                            trainedClub = statuses.TrainedAtClubs.Any(c => c.Club?.Address == club.Address);
                            trainedNation = nationAddr != 0 && statuses.TrainedAtNations.Any(n => n.Nation?.Address == nationAddr);
                            secNations = statuses.Relationships
                                .Where(r => r.Kind == RelationshipKind.OtherNationality && r.TargetAddress != 0)
                                .Select(r => r.TargetAddress)
                                .ToArray();
                            bool denied = statuses.Entries.Any(e => e.Type == WorkPermitAccess.CannotApplyType && clubTeamAddrs.Contains(e.Target));
                            if (denied) hasWp = false;
                        }
                        catch { }

                        if (hasWp is null)
                        {
                            try
                            {
                                ulong flagsAt = PersonOwner.Of(p, session.Profile).At(wpFlagsOffset);
                                if (session.Memory.TryRead(flagsAt, fb) && (fb[0] & WorkPermitTable.HasPermitBit) != 0)
                                    hasWp = true;
                            }
                            catch { }
                        }

                        try
                        {
                            onLoan = session.ReadLoan(p) is not null;
                        }
                        catch { }

                        pMeta[p.Address] = new PlayerComplianceMetadata(
                            ArrivedInCountry: arrived,
                            HasWorkPermit: hasWp,
                            IsOnLoan: onLoan,
                            TrainedAtClubRelation: trainedClub,
                            TrainedAtNationRelation: trainedNation,
                            SecondaryNationAddresses: secNations);
                    }

                    return (gd, nationAddr, nationId, nationName, citizenYears, euAddrs, options, pMeta);
                }, token);

                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;

                gameDate = loaded.gd;
                clubNationAddr = loaded.nationAddr;
                clubNationId = loaded.nationId;
                clubNationName = loaded.nationName;
                yearsToCitizen = loaded.citizenYears;
                euNationAddresses = loaded.euAddrs;
                compOptions = loaded.options;
                metadataMap = loaded.pMeta;

                syncingControls = true;
                compCombo.ItemsSource = compOptions;
                var chosen = state.SelectedCompetitionId is { } savedId
                    ? compOptions.FirstOrDefault(o => o.Id == savedId) ?? compOptions.FirstOrDefault()
                    : compOptions.FirstOrDefault();
                compCombo.SelectedItem = chosen;
                syncingControls = false;

                infoText.Text = Loc.T(
                    $"Citizenship rule: {yearsToCitizen} yrs · HGC/HGN tagged R (relation), ~ (estimated from Contract.Joined & Age), or M (manual override).",
                    $"Thời hạn nhập tịch: {yearsToCitizen} năm · HGC/HGN: R (dữ liệu CLB/QG), ~ (ước tính từ Ngày gia nhập & Tuổi), M (chỉnh tay).");

                isLoaded = true;
                RenderReport();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException)
            {
                if (!isDetached && gen == loadGeneration)
                {
                    isLoaded = true;
                    infoText.Text = Loc.F("Could not read live competition rules: {0}", UserMessage.For(ex));
                }
            }
            finally
            {
                if (gen == loadGeneration)
                    isLoading = false;
            }
        }

        return root;
    }

    static string LocalizeComplianceCheckLabel(string key, string fallbackLabel) => key switch
    {
        "MaxSquadSize" => Loc.T("Max Squad Size", "Số cầu thủ tối đa"),
        "MinSquadSize" => Loc.T("Min Squad Size", "Số cầu thủ tối thiểu"),
        "OutfieldPlayers" => Loc.T("Outfield Players", "Cầu thủ sân"),
        "Goalkeepers" when fallbackLabel.StartsWith("Max", StringComparison.Ordinal) => Loc.T("Max Goalkeepers", "Thủ môn tối đa"),
        "Goalkeepers" => Loc.T("Min Goalkeepers", "Thủ môn tối thiểu"),
        "DomesticGoalkeepers" => Loc.T("Min Domestic Goalkeepers", "Thủ môn nội tối thiểu"),
        "ForeignGoalkeepers" => Loc.T("Max Foreign Goalkeepers", "Thủ môn ngoại tối đa"),
        "NonEu_110" => Loc.T("Max Non-EU (Over-23)", "Ngoài EU tối đa (trên 23 tuổi)"),
        _ when key.StartsWith("NonEu_", StringComparison.Ordinal) => Loc.T("Max Non-EU Players", "Cầu thủ ngoài EU tối đa"),
        "ForeignPlayers" => Loc.T("Max Foreign Players", "Ngoại binh tối đa"),
        "ForeignO21" => Loc.T("Max Foreign O21 Players", "Ngoại binh trên 21 tuổi tối đa"),
        "ForeignU21" => Loc.T("Max Foreign U21 Players", "Ngoại binh U21 tối đa"),
        "DomesticPlayers" => Loc.T("Min Domestic Players", "Cầu thủ nội tối thiểu"),
        _ when key.StartsWith("HGC_", StringComparison.Ordinal) => Loc.T("Homegrown at Club (HGC)", "Đào tạo tại CLB (HGC)"),
        _ when key.StartsWith("HGN_", StringComparison.Ordinal) => Loc.T("Homegrown in Nation (HGN)", "Đào tạo tại QG (HGN)"),
        "NonHgn" => Loc.T("Max Non-Homegrown Players", "Không Homegrown tối đa"),
        _ when key.StartsWith("SalaryCap_", StringComparison.Ordinal) => Loc.T("Annual Salary Cap", "Trần lương năm"),
        "ForeignSalaryCap" => Loc.T("Foreign Annual Salary Cap", "Trần lương năm ngoại binh"),
        "MaxLoans" => Loc.T("Max Loan Players", "Cầu thủ mượn tối đa"),
        "U21InSquad" => Loc.T("U21 Players In Squad", "Cầu thủ U21 trong đội hình"),
        "O21InSquad" => Loc.T("Over-21 Players In Squad", "Cầu thủ trên 21 tuổi trong đội hình"),
        "SquadSummary" => Loc.T("Selected Squad", "Đội hình đã chọn"),
        _ => Loc.S(fallbackLabel),
    };

    static Border CreateComplianceBadge(string text, string fgHex, string bgHex, string borderHex) => new()
    {
        Background = UiKit.Brush(bgHex),
        BorderBrush = UiKit.Brush(borderHex),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3),
        Padding = new Thickness(7, 2),
        Margin = new Thickness(0, 0, 5, 4),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontSize = UiTokens.FontControl,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.Brush(fgHex),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
        },
    };
}
