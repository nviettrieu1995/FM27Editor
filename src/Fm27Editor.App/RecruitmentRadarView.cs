using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record RadarClubOption(ClubInfo Club, ClubEntry? Entry)
    {
        public override string ToString() => Club.DisplayName;
    }

    sealed record RadarTargetRow(
        RecruitmentTarget Target,
        string MoneyballText,
        string Name,
        string Club,
        string Pos,
        string AgeText,
        string CaText,
        string PaText,
        string RoleText,
        string GainText,
        string FeeText,
        string ClauseText,
        string ClauseDiscountBadge,
        string WageText,
        string ValueRatioText,
        string ExpiryText,
        string TagsSummary);

    /// <summary>Opens the Club Recruitment &amp; Moneyball Radar window seeded with optional club, starter, and tactical slot.</summary>
    internal void OpenRecruitmentRadarWindow(
        ClubInfo? club,
        PlayerRecord? starter,
        PlayerPosition position,
        RoleDefinition role,
        TacticalStyle style)
    {
        string clubTitle = club?.DisplayName ?? starter?.Club?.DisplayName ?? "";
        string baseTitle = Loc.T("Club Recruitment & Moneyball Radar", "Radar chuyển nhượng & Moneyball CLB");
        var window = new Window
        {
            Title = string.IsNullOrEmpty(clubTitle) ? baseTitle : $"{baseTitle} · {clubTitle}",
            Width = 1240,
            Height = 780,
            MinWidth = 940,
            MinHeight = 560,
            Background = UiKit.WindowBg,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.Content = BuildRecruitmentRadarPanel(
            club,
            starter,
            position,
            role,
            style,
            title => window.Title = title);
        window.Show(this);
    }

    Control BuildRecruitmentRadarPanel(
        ClubInfo? initialClub,
        PlayerRecord? starter,
        PlayerPosition initialPosition,
        RoleDefinition initialRole,
        TacticalStyle initialStyle,
        Action<string>? setTitle = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var allPlayers = ScoutPlayers();
        var clubEntriesByAddr = (backend.Data?.Clubs ?? [])
            .GroupBy(c => c.Address)
            .ToDictionary(g => g.Key, g => g.First());

        var clubOptions = allPlayers
            .Where(p => p.Club is not null)
            .GroupBy(p => p.Club!.Address)
            .Select(g =>
            {
                var info = g.First().Club!;
                clubEntriesByAddr.TryGetValue(info.Address, out var entry);
                return new RadarClubOption(info, entry);
            })
            .OrderBy(c => c.Club.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        ClubInfo? seedClub = initialClub ?? starter?.Club;
        RadarClubOption? selectedClubOption = seedClub is not null
            ? clubOptions.FirstOrDefault(c => c.Club.Address == seedClub.Address)
              ?? new RadarClubOption(seedClub, clubEntriesByAddr.GetValueOrDefault(seedClub.Address))
            : null;
        if (selectedClubOption is not null && !clubOptions.Contains(selectedClubOption))
            clubOptions.Insert(0, selectedClubOption);

        var root = new DockPanel { Margin = new Thickness(UiTokens.SpaceLg) };
        root.Styles.Add(new Style(x => x.OfType<ComboBox>())
        {
            Setters =
            {
                new Setter(ComboBox.HeightProperty, UiTokens.ControlCompact),
                new Setter(ComboBox.MinHeightProperty, UiTokens.ControlCompact),
                new Setter(ComboBox.FontSizeProperty, UiTokens.FontControl),
                new Setter(ComboBox.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        root.Styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(Button.HeightProperty, UiTokens.ControlCompact),
                new Setter(Button.MinHeightProperty, UiTokens.ControlCompact),
                new Setter(Button.FontSizeProperty, UiTokens.FontControl),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
            },
        });

        // Header + budget summary pills
        var clubBox = new AutoCompleteBox
        {
            ItemsSource = clubOptions,
            SelectedItem = selectedClubOption,
            Text = selectedClubOption?.Club.DisplayName ?? "",
            Watermark = Loc.T("Club budget context (optional)…", "CLB để xét ngân sách (tuỳ chọn)…"),
            FilterMode = AutoCompleteFilterMode.ContainsOrdinal,
            MinimumPrefixLength = 1,
            MinWidth = 220,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FontSize = UiTokens.FontControl,
        };
        var myTeamBtn = new Button { Content = Loc.T("My team", "Đội của tôi") };
        var clearClubBtn = new Button { Content = Loc.T("No club", "Bỏ CLB") };
        var budgetPills = new WrapPanel { ItemSpacing = UiTokens.SpaceXs, LineSpacing = UiTokens.SpaceXs };

        var headerCard = new StackPanel
        {
            Spacing = UiTokens.SpaceSm,
            Margin = new Thickness(0, 0, 0, UiTokens.SpaceMd),
            Children =
            {
                new DockPanel
                {
                    LastChildFill = false,
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 2,
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = Loc.T("Club Recruitment & Moneyball Radar", "Radar chuyển nhượng & Moneyball CLB"),
                                    FontSize = UiTokens.FontTitle,
                                    FontWeight = FontWeight.SemiBold,
                                    Foreground = UiKit.TextPrimary,
                                },
                                new TextBlock
                                {
                                    Text = Loc.T(
                                        "Find high-value upgrades within club budget: Bosman deals, release-clause bargains, unhappy targets, loans & affiliates.",
                                        "Tìm bản nâng cấp giá trị cao trong ngân sách CLB: hàng Bosman, phá vỡ hợp đồng giá hời, cầu thủ bất mãn, cho mượn & CLB liên kết."),
                                    FontSize = UiTokens.FontBody,
                                    Foreground = UiKit.TextMuted,
                                    TextWrapping = TextWrapping.Wrap,
                                },
                            },
                        },
                    },
                },
                new WrapPanel
                {
                    ItemSpacing = UiTokens.SpaceSm,
                    LineSpacing = UiTokens.SpaceSm,
                    Children = { clubBox, myTeamBtn, clearClubBtn },
                },
                budgetPills,
            },
        };
        DockPanel.SetDock(headerCard, Dock.Top);
        root.Children.Add(headerCard);

        // Filter controls
        var positionBox = new ComboBox
        {
            ItemsSource = Enum.GetValues<PlayerPosition>(),
            SelectedItem = initialPosition,
            MinWidth = 175,
        };
        ScreenLayout.ScoutPicker(positionBox);

        var roleBox = new ComboBox { MinWidth = 230 };
        ScreenLayout.ScoutPicker(roleBox);

        void PopulateRoles(RoleDefinition? preferred)
        {
            var pos = (PlayerPosition)(positionBox.SelectedItem ?? initialPosition);
            var available = TacticalScout.RolesFor(pos);
            if (available.Count == 0) available = RoleScores.All;
            var codes = available.Select(r => r.Code).ToArray();
            roleBox.ItemsSource = codes;
            roleBox.SelectedItem = preferred is not null && codes.Contains(preferred.Code)
                ? preferred.Code
                : codes.FirstOrDefault();
        }
        PopulateRoles(initialRole);

        var styleBox = new ComboBox
        {
            ItemsSource = Enum.GetValues<TacticalStyle>(),
            SelectedItem = initialStyle,
            MinWidth = 160,
        };
        ScreenLayout.ScoutPicker(styleBox);

        var queryBox = new TextBox
        {
            Watermark = Loc.T("Player or club…", "Tên cầu thủ hoặc CLB…"),
            MinWidth = 165,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FontSize = UiTokens.FontControl,
        };

        NumericUpDown CompactNum(decimal min, decimal max, string watermark, double width = 92) => new()
        {
            Minimum = min,
            Maximum = max,
            Value = null,
            Watermark = watermark,
            Width = width,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FontSize = UiTokens.FontControl,
            ShowButtonSpinner = false,
            FormatString = "N0",
            HorizontalContentAlignment = HorizontalAlignment.Right,
        };

        string currencySymbol = CurrencySetting.Current.Symbol;
        var maxFeeBox = CompactNum(0, 1_000_000_000_000_000_000m, Loc.T("any", "không giới hạn"), 118);
        var maxWageBox = CompactNum(0, 1_000_000_000_000_000m, Loc.T("any", "không giới hạn"), 110);
        var maxAgeBox = CompactNum(15, 45, Loc.T("any", "mọi tuổi"), 76);
        maxAgeBox.FormatString = "0";
        var minGainBox = CompactNum(-50, 80, Loc.T("any", "bất kỳ"), 76);
        minGainBox.FormatString = "0";

        CheckBox Toggle(string text, bool initial = false) => new()
        {
            Content = text,
            IsChecked = initial,
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var respectBudgetToggle = Toggle(Loc.T("Respect club budget", "Theo ngân sách CLB"), initial: true);
        var includeFreeToggle = Toggle(Loc.T("Include free agents", "Gồm cầu thủ tự do"), initial: true);
        var bosmanOnlyToggle = Toggle(Loc.T("Bosman ≤6m only", "Chỉ Bosman ≤6 tháng"), initial: false);
        var loanOnlyToggle = Toggle(Loc.T("Loan listed only", "Chỉ đang cho mượn"), initial: false);
        var unhappyOnlyToggle = Toggle(Loc.T("Unhappy only", "Chỉ cầu thủ bất mãn"), initial: false);
        var affiliatesOnlyToggle = Toggle(Loc.T("Affiliates only", "Chỉ CLB liên kết"), initial: false);
        var excludeOwnClubToggle = Toggle(Loc.T("Exclude own club", "Loại CLB hiện tại"), initial: true);

        var scanBtn = new Button
        {
            Content = Loc.T("Scan Radar", "Quét Radar"),
            Classes = { "accent" },
            Padding = new Thickness(UiTokens.SpaceMd, 0),
        };
        var cancelBtn = new Button
        {
            Content = Loc.T("Stop", "Dừng"),
            IsEnabled = false,
            Padding = new Thickness(UiTokens.SpaceMd, 0),
        };

        var filtersPanel = new StackPanel
        {
            Spacing = UiTokens.SpaceSm,
            Margin = new Thickness(UiTokens.SpaceMd),
            Children =
            {
                new WrapPanel
                {
                    ItemSpacing = UiTokens.SpaceSm,
                    LineSpacing = UiTokens.SpaceXs,
                    Children =
                    {
                        ScoutField(Loc.T("Position", "Vị trí"), positionBox),
                        ScoutField(Loc.T("Role", "Vai trò"), roleBox),
                        ScoutField(Loc.T("Style", "Lối đá"), styleBox),
                        ScoutField(Loc.T("Search", "Tìm kiếm"), queryBox),
                        ScoutField(Loc.T($"Max fee ({currencySymbol})", $"Giá tối đa ({currencySymbol})"), maxFeeBox),
                        ScoutField(Loc.T($"Max wage/wk ({currencySymbol})", $"Lương/tuần ≤ ({currencySymbol})"), maxWageBox),
                        ScoutField(Loc.T("Max age", "Tuổi ≤"), maxAgeBox),
                        ScoutField(Loc.T("Min gain", "Tăng tối thiểu"), minGainBox),
                    },
                },
                new WrapPanel
                {
                    ItemSpacing = UiTokens.SpaceMd,
                    LineSpacing = UiTokens.SpaceXs,
                    Children =
                    {
                        respectBudgetToggle,
                        includeFreeToggle,
                        bosmanOnlyToggle,
                        loanOnlyToggle,
                        unhappyOnlyToggle,
                        affiliatesOnlyToggle,
                        excludeOwnClubToggle,
                        scanBtn,
                        cancelBtn,
                    },
                },
            },
        };
        var filtersCard = UiKit.Card("Recruitment filters", filtersPanel);
        filtersCard.Margin = new Thickness(0, 0, 0, UiTokens.SpaceMd);
        DockPanel.SetDock(filtersCard, Dock.Top);
        root.Children.Add(filtersCard);

        // Bottom detail + action bar
        var statusLine = ScoutText(Loc.T("Ready to scan.", "Sẵn sàng quét."));
        var detailSummary = new ContentControl
        {
            Content = ScoutText(Loc.T("Select a target to inspect tactical fit, strengths and watch-outs. Double-click or press Enter to open profile.", "Chọn mục tiêu để xem độ hợp chiến thuật, điểm mạnh và lưu ý. Nháy đúp hoặc nhấn Enter để mở hồ sơ.")),
        };
        var openProfileBtn = new Button
        {
            Content = Loc.T("Open player profile", "Mở hồ sơ cầu thủ"),
            IsEnabled = false,
            Classes = { "accent" },
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(UiTokens.SpaceMd, 0),
        };
        var detailBody = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
        var detailTop = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = UiTokens.SpaceMd };
        detailTop.Children.Add(statusLine);
        Grid.SetColumn(openProfileBtn, 1);
        detailTop.Children.Add(openProfileBtn);
        detailBody.Children.Add(detailTop);
        detailBody.Children.Add(new ScrollViewer
        {
            MaxHeight = 200,
            Content = detailSummary,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        });
        var detailCard = UiKit.Card("Target analysis", detailBody);
        detailCard.Margin = new Thickness(0, UiTokens.SpaceMd, 0, 0);
        DockPanel.SetDock(detailCard, Dock.Bottom);
        root.Children.Add(detailCard);

        // Sortable ToolGrid
        var grid = ToolGrid.Create();
        string colMb = Loc.T("MB", "MB");
        string colPlayer = Loc.T("Player", "Cầu thủ");
        string colClub = Loc.T("Club", "CLB");
        string colPos = Loc.T("Pos", "Vị trí");
        string colAge = Loc.T("Age", "Tuổi");
        string colCa = "CA";
        string colPa = "PA";
        string colRole = Loc.T("Role", "Vai trò");
        string colGain = Loc.T("Gain", "Chênh");
        string colFee = Loc.T("Fee", "Phí");
        string colClause = Loc.T("Clause", "Giải phóng");
        string colWage = Loc.T("Wage/wk", "Lương/tuần");
        string colVal = Loc.T("CA/1k", "CA/1k");
        string colExpiry = Loc.T("Expires", "Hết HĐ");
        string colTags = Loc.T("Signals", "Tín hiệu");

        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colMb, r => r.MoneyballText, 56, Loc.T("Composite Moneyball Score", "Điểm Moneyball tổng hợp")));
        grid.Columns.Add(ToolGrid.StarText<RadarTargetRow>(colPlayer, r => r.Name, 1.4, 130, Loc.T("Player Name", "Tên cầu thủ"), "#F1F5F9", bold: true));
        grid.Columns.Add(ToolGrid.StarText<RadarTargetRow>(colClub, r => r.Club, 1.1, 105, Loc.T("Current Club", "CLB hiện tại")));
        grid.Columns.Add(ToolGrid.Text<RadarTargetRow>(colPos, r => r.Pos, 74, Loc.T("Positions", "Vị trí"), "#C4B5FD"));
        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colAge, r => r.AgeText, 46, Loc.T("Age", "Tuổi")));
        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colCa, r => r.CaText, 46, "Current Ability"));
        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colPa, r => r.PaText, 46, "Potential Ability"));
        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colRole, r => r.RoleText, 76, Loc.T("Role Fit Score & Grade", "Điểm hợp vai trò & Hạng")));

        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header(colGain, Loc.T("Role score difference vs current starter", "Chênh lệch điểm vai trò so với cầu thủ đá chính hiện tại"), HorizontalAlignment.Right),
            Width = new DataGridLength(64),
            CellTemplate = new FuncDataTemplate<RadarTargetRow>((row, _) =>
            {
                double g = row.Target.RoleGain;
                string color = g >= 5 ? "#4ADE80" : g >= 0 ? "#A3E635" : g >= -4 ? "#FACC15" : "#F87171";
                return new TextBlock
                {
                    Text = row.GainText,
                    Foreground = UiKit.Brush(color),
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 6, 0),
                };
            }),
        });

        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colFee, r => r.FeeText, 102, Loc.T("Asking price or effective free/loan route", "Giá đòi hoặc đường ký miễn phí/cho mượn")));

        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header(colClause, Loc.T("Minimum fee release clause (green badge when below asking price)", "Điều khoản giải phóng hợp đồng (hiện thẻ xanh khi rẻ hơn giá đòi)"), HorizontalAlignment.Right),
            Width = new DataGridLength(122),
            CellTemplate = new FuncDataTemplate<RadarTargetRow>((row, _) =>
            {
                if (!row.Target.IsReleaseBargain)
                {
                    return new TextBlock
                    {
                        Text = row.ClauseText,
                        Foreground = UiKit.TextMuted,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 0, 6, 0),
                    };
                }
                return new Border
                {
                    Background = UiKit.Brush("#064E3B"),
                    BorderBrush = UiKit.Brush("#10B981"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1),
                    Margin = new Thickness(2, 0, 4, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = row.ClauseDiscountBadge,
                        FontSize = UiTokens.FontCaption,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = UiKit.Brush("#6EE7B7"),
                    },
                };
            }),
        });

        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colWage, r => r.WageText, 92, Loc.T("Weekly wage", "Lương hàng tuần")));
        grid.Columns.Add(ToolGrid.Number<RadarTargetRow>(colVal, r => r.ValueRatioText, 62, Loc.T("CA per 1,000 weekly wage (Moneyball efficiency)", "CA trên mỗi 1.000 lương/tuần (hiệu suất Moneyball)")));
        grid.Columns.Add(ToolGrid.Text<RadarTargetRow>(colExpiry, r => r.ExpiryText, 88, Loc.T("Contract expiry date", "Ngày hết hạn hợp đồng")));

        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header(colTags, Loc.T("Moneyball & availability signals", "Tín hiệu Moneyball & khả năng chiêu mộ"), HorizontalAlignment.Left),
            Width = new DataGridLength(1.4, DataGridLengthUnitType.Star),
            MinWidth = 150,
            CellTemplate = new FuncDataTemplate<RadarTargetRow>((row, _) =>
            {
                var t = row.Target;
                var strip = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0),
                };
                void Badge(string label, string bg, string fg) => strip.Children.Add(new Border
                {
                    Background = UiKit.Brush(bg),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(5, 1),
                    Child = new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush(fg) },
                });
                if (t.IsBosman) Badge(Loc.T("Bosman", "Bosman"), "#164E63", "#67E8F9");
                if (t.IsOutOfContract) Badge(Loc.T("Free", "Tự do"), "#14532D", "#86EFAC");
                if (t.IsReleaseBargain) Badge(Loc.T("Bargain", "Kèo hời"), "#065F46", "#6EE7B7");
                if (t.IsLoanListed) Badge(Loc.T("Loan", "Cho mượn"), "#1E3A8A", "#93C5FD");
                if (t.IsUnhappy) Badge(Loc.T("Unhappy", "Bất mãn"), "#78350F", "#FDE68A");
                if (t.IsAffiliate) Badge(Loc.T("Affiliate", "Liên kết"), "#4C1D95", "#DDD6FE");
                ToolTip.SetTip(strip, row.TagsSummary);
                return strip;
            }),
        });

        var sortKeys = new Dictionary<string, Func<RadarTargetRow, IComparable?>>
        {
            [colMb] = r => r.Target.MoneyballScore,
            [colPlayer] = r => r.Name.ToLowerInvariant(),
            [colClub] = r => r.Club.ToLowerInvariant(),
            [colPos] = r => r.Pos.ToLowerInvariant(),
            [colAge] = r => r.Target.Player.Age,
            [colCa] = r => r.Target.Player.CurrentAbility,
            [colPa] = r => r.Target.Player.PotentialAbility > 0 ? r.Target.Player.PotentialAbility : null,
            [colRole] = r => r.Target.RoleScore,
            [colGain] = r => r.Target.RoleGain,
            [colFee] = r => r.Target.EffectiveFee ?? r.Target.AskingPrice,
            [colClause] = r => r.Target.ReleaseClause,
            [colWage] = r => r.Target.WagePerWeek,
            [colVal] = r => r.Target.CaPerWageUnit,
            [colExpiry] = r => r.Target.Player.Contract?.Expires,
            [colTags] = r => (int)r.Target.Tags,
        };
        ToolGrid.EnableSort(grid, sortKeys);

        var gridHost = ScreenLayout.TableState(grid, out var gridState);
        gridState.Content = ScreenLayout.Empty(
            Loc.T("Scanning radar…", "Đang quét radar…"),
            Loc.T("Evaluating candidates for the selected role and club budgets.", "Đang đánh giá ứng viên theo vai trò và ngân sách CLB."));
        root.Children.Add(UiKit.Card("Ranked recruitment targets", gridHost, fill: true));

        // State & async execution
        CancellationTokenSource? scanCts = null;
        CancellationTokenSource? debounceCts = null;
        int scanVersion = 0;
        bool isDetached = false;

        RecruitmentBudgetContext? currentBudget = null;
        DateOnly? currentGameDate = backend.Data?.GameDate;

        void RenderBudgetPills(ClubInfo? club, RecruitmentBudgetContext? ctx, DateOnly? gameDate)
        {
            budgetPills.Children.Clear();
            if (club is not null)
                budgetPills.Children.Add(UiKit.MetaPill(club.DisplayName, highlight: true));
            else
                budgetPills.Children.Add(UiKit.MetaPill(Loc.T("No club selected (uncapped)", "Chưa chọn CLB (không giới hạn ngân sách)")));

            if (starter is not null)
            {
                var posNow = (PlayerPosition)(positionBox.SelectedItem ?? initialPosition);
                var roleNow = RoleScores.All.FirstOrDefault(r => r.Code == roleBox.SelectedItem as string) ?? initialRole;
                var styleNow = (TacticalStyle)(styleBox.SelectedItem ?? initialStyle);
                double baseScore = TacticalScout.Rate(starter, roleNow, posNow, styleNow).Score;
                budgetPills.Children.Add(UiKit.MetaPill(Loc.T($"Starter: {starter.DisplayName} ({baseScore:0.0})", $"Đá chính: {starter.DisplayName} ({baseScore:0.0})")));
            }

            if (ctx is not null && club is not null)
            {
                budgetPills.Children.Add(UiKit.MetaPill(
                    ctx.TransferBudgetRemaining is { } tb
                        ? Loc.T($"Transfer budget: {CurrencySetting.Format(tb)}", $"Quỹ chuyển nhượng: {CurrencySetting.Format(tb)}")
                        : Loc.T("Transfer budget: ?", "Quỹ chuyển nhượng: ?")));

                if (ctx.WageBudgetRemaining is { } wb)
                {
                    budgetPills.Children.Add(UiKit.MetaPill(
                        wb >= 0
                            ? Loc.T($"Wage room: {CurrencySetting.Format(wb)}/wk", $"Dư quỹ lương: {CurrencySetting.Format(wb)}/tuần")
                            : Loc.T($"Over wage budget: {CurrencySetting.Format(wb)}/wk", $"Vượt quỹ lương: {CurrencySetting.Format(wb)}/tuần"),
                        highlight: wb < 0));
                }

                if (ctx.MaxWage is > 0 and var mw)
                    budgetPills.Children.Add(UiKit.MetaPill(Loc.T($"Max wage: {CurrencySetting.Format(mw)}/wk", $"Lương trần: {CurrencySetting.Format(mw)}/tuần")));

                if (ctx.AffiliateClubAddresses is { Count: > 0 } aff)
                    budgetPills.Children.Add(UiKit.MetaPill(Loc.T($"Affiliates: {aff.Count}", $"CLB liên kết: {aff.Count}")));
            }

            if (gameDate is { } gd)
                budgetPills.Children.Add(UiKit.MetaPill(Loc.T($"Date: {DateSetting.Format(gd)}", $"Ngày: {DateSetting.Format(gd)}")));
        }

        async Task RunScanAsync()
        {
            if (isDetached) return;
            if (roleBox.SelectedItem is not string roleCode) return;

            debounceCts?.Cancel();
            debounceCts?.Dispose();
            debounceCts = null;

            scanCts?.Cancel();
            scanCts?.Dispose();
            scanCts = new CancellationTokenSource();
            var token = scanCts.Token;
            int version = ++scanVersion;

            var pos = (PlayerPosition)(positionBox.SelectedItem ?? initialPosition);
            var role = RoleScores.All.FirstOrDefault(r => r.Code == roleCode) ?? initialRole;
            var style = (TacticalStyle)(styleBox.SelectedItem ?? initialStyle);

            string baseTitle = Loc.T("Club Recruitment & Moneyball Radar", "Radar chuyển nhượng & Moneyball CLB");
            var activeClubOption = clubBox.SelectedItem as RadarClubOption;
            var activeClub = activeClubOption?.Club;
            setTitle?.Invoke(activeClub is not null
                ? $"{baseTitle} · {activeClub.DisplayName}"
                : baseTitle);

            long? maxFee = maxFeeBox.Value is { } mf ? CurrencySetting.FromDisplay(mf) : null;
            long? maxWage = maxWageBox.Value is { } mw ? CurrencySetting.FromDisplay(mw) : null;
            int? maxAge = maxAgeBox.Value is { } ma ? (int)ma : null;
            double minGain = minGainBox.Value is { } mg ? (double)mg : double.NegativeInfinity;
            string searchQuery = queryBox.Text?.Trim() ?? "";
            bool useBudget = respectBudgetToggle.IsChecked == true;
            bool includeFree = includeFreeToggle.IsChecked == true;
            bool bosmanOnly = bosmanOnlyToggle.IsChecked == true;
            bool loanOnly = loanOnlyToggle.IsChecked == true;
            bool unhappyOnly = unhappyOnlyToggle.IsChecked == true;
            bool affiliatesOnly = affiliatesOnlyToggle.IsChecked == true;
            bool excludeOwn = excludeOwnClubToggle.IsChecked == true;

            scanBtn.IsEnabled = false;
            cancelBtn.IsEnabled = true;
            statusLine.Text = Loc.T("Scanning candidates & reading live contract/unhappiness signals…", "Đang quét ứng viên & đọc dữ liệu hợp đồng/bất mãn…");
            gridState.IsVisible = true;
            gridState.Content = ScreenLayout.Empty(
                Loc.T("Scanning radar…", "Đang quét radar…"),
                Loc.T("Ranking role fit, release clauses, Bosman expiries and wage efficiency.", "Đang xếp hạng độ hợp vai trò, điều khoản giải phóng, hạn Bosman và hiệu suất lương."));

            try
            {
                bool connected = backend.State.Status == ConnectionStatus.Connected;
                var session = connected ? backend.Session : null;

                var scanResult = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();

                    DateOnly? gameDate = currentGameDate;
                    long? transferRemaining = null;
                    long? wageRemaining = null;
                    long? maxClubWage = null;
                    HashSet<ulong>? affiliates = null;

                    if (connected && session is not null)
                    {
                        try { gameDate = session.ReadGameDate() ?? gameDate; }
                        catch (Exception) { }

                        if (activeClub is not null && activeClub.Address != 0)
                        {
                            try
                            {
                                transferRemaining = session.ClubFields.Read(activeClub.Address, ClubField.TransferBudgetRemaining);
                                long? wageBudget = session.ClubFields.Read(activeClub.Address, ClubField.WageBudget);
                                long? wageUsed = session.ClubFields.Read(activeClub.Address, ClubField.WageUsed);
                                if (wageBudget is { } wb && wageUsed is { } wu)
                                    wageRemaining = wb - wu;
                                long? mwVal = session.ClubFields.Read(activeClub.Address, ClubField.MaxWage);
                                if (mwVal is > 0) maxClubWage = mwVal;
                            }
                            catch (Exception) { }

                            try
                            {
                                var entries = session.ReadAffiliations(activeClub.Address);
                                if (entries.Count > 0)
                                {
                                    affiliates = new HashSet<ulong>();
                                    foreach (var a in entries)
                                    {
                                        if (a.ParentClub is { Address: > 0 } p && p.Address != activeClub.Address)
                                            affiliates.Add(p.Address);
                                        if (a.FeederClub is { Address: > 0 } f && f.Address != activeClub.Address)
                                            affiliates.Add(f.Address);
                                    }
                                }
                            }
                            catch (Exception) { }
                        }
                    }

                    Gender clubGender = activeClub?.Gender is { } g && g != Gender.Unknown
                        ? g
                        : activeClubOption?.Entry?.Gender ?? starter?.Gender ?? Gender.Unknown;

                    var fullContext = new RecruitmentBudgetContext(
                        OwnClubAddress: activeClub?.Address,
                        ClubGender: clubGender,
                        TransferBudgetRemaining: useBudget ? transferRemaining : null,
                        WageBudgetRemaining: useBudget ? wageRemaining : null,
                        MaxWage: useBudget ? maxClubWage : null,
                        AffiliateClubAddresses: affiliates);

                    var displayContext = new RecruitmentBudgetContext(
                        OwnClubAddress: activeClub?.Address,
                        ClubGender: clubGender,
                        TransferBudgetRemaining: transferRemaining,
                        WageBudgetRemaining: wageRemaining,
                        MaxWage: maxClubWage,
                        AffiliateClubAddresses: affiliates);

                    // Pre-filter by text query (if any) before Core analysis
                    IReadOnlyList<PlayerRecord> pool = allPlayers;
                    if (searchQuery.Length > 0)
                    {
                        string folded = Fold(searchQuery);
                        pool = allPlayers
                            .Where(p => Fold(p.DisplayName).Contains(folded, StringComparison.Ordinal)
                                        || Fold(p.ClubName).Contains(folded, StringComparison.Ordinal))
                            .ToArray();
                    }

                    // Pre-screen with snapshot data (without permanent-fee cutoff or premature truncation when filtering by live signals)
                    int preScreenLimit = (unhappyOnly || loanOnly || affiliatesOnly || bosmanOnly || searchQuery.Length > 0)
                        ? 0
                        : 1000;
                    var preScreenBudget = fullContext with { TransferBudgetRemaining = null };
                    var preScreenOptions = new RecruitmentRadarOptions(
                        MaxAskingPrice: null,
                        MaxWage: maxWage,
                        IncludeOutOfContract: includeFree,
                        IncludeBosman: true,
                        IncludeLoanListed: true,
                        IncludeUnhappyOnly: false,
                        BosmanOnly: bosmanOnly,
                        LoanListedOnly: false,
                        AffiliatesOnly: affiliatesOnly,
                        MaxAge: maxAge,
                        MinRoleGain: minGain,
                        ExcludeOwnClub: excludeOwn,
                        MaxResults: preScreenLimit);

                    var preRanked = RecruitmentRadar.FindTargets(
                        pos,
                        role,
                        style,
                        starter,
                        preScreenBudget,
                        pool,
                        enrichment: p => gameDate is not null ? new RecruitmentPlayerExtras(GameDate: gameDate) : null,
                        options: preScreenOptions,
                        cancellationToken: token);

                    var enrichedMap = new Dictionary<ulong, RecruitmentPlayerExtras>(preRanked.Count);
                    if (connected && session is not null && preRanked.Count > 0)
                    {
                        var contractWriter = new ContractWriter(session.Memory, session.Profile, session.ModuleBase);
                        var unhappinessReader = new UnhappinessReader(session.Memory, session.Profile, session.ModuleBase);
                        bool canReadUnhappiness = gameDate is not null && session.Profile.Unhappiness is not null;

                        foreach (var candidate in preRanked)
                        {
                            token.ThrowIfCancellationRequested();
                            var p = candidate.Player;
                            long? releaseClause = null;
                            bool isLoanListed = false;
                            bool isUnhappy = false;
                            DateOnly? expires = p.Contract?.Expires;

                            if (p.Contract is not null)
                            {
                                bool readUnhappyFirst = unhappyOnly && !loanOnly && canReadUnhappiness;
                                if (readUnhappyFirst)
                                {
                                    try
                                    {
                                        isUnhappy = unhappinessReader.Read(p).Any(m => m.IsActive(gameDate!.Value));
                                    }
                                    catch (Exception) { }

                                    if (!isUnhappy)
                                    {
                                        enrichedMap[p.Address] = new RecruitmentPlayerExtras(
                                            ReleaseClause: null,
                                            IsLoanListed: false,
                                            IsUnhappy: false,
                                            ContractExpires: expires,
                                            GameDate: gameDate);
                                        continue;
                                    }
                                }

                                ContractDetails? details = null;
                                try
                                {
                                    details = contractWriter.Read(p);
                                    if (details is not null)
                                    {
                                        isLoanListed = details.LoanListed == true || details.Loan == LoanListing.Listed;
                                        if (details.Expires is { } exp) expires = exp;
                                        if (details.Terms is { Count: > 0 } terms)
                                        {
                                            releaseClause = terms
                                                .Where(t => t.Type == 0 && t.Value >= 0)
                                                .Select(t => (long?)t.Value)
                                                .Min();
                                        }
                                    }
                                }
                                catch (Exception) { }

                                if (loanOnly && !isLoanListed)
                                {
                                    enrichedMap[p.Address] = new RecruitmentPlayerExtras(
                                        ReleaseClause: releaseClause,
                                        IsLoanListed: false,
                                        IsUnhappy: isUnhappy,
                                        ContractExpires: expires,
                                        GameDate: gameDate);
                                    continue;
                                }

                                if (!readUnhappyFirst && canReadUnhappiness)
                                {
                                    try
                                    {
                                        isUnhappy = unhappinessReader.Read(p).Any(m => m.IsActive(gameDate!.Value));
                                    }
                                    catch (Exception) { }
                                }
                            }

                            enrichedMap[p.Address] = new RecruitmentPlayerExtras(
                                ReleaseClause: releaseClause,
                                IsLoanListed: isLoanListed,
                                IsUnhappy: isUnhappy,
                                ContractExpires: expires,
                                GameDate: gameDate);
                        }
                    }

                    var finalOptions = new RecruitmentRadarOptions(
                        MaxAskingPrice: maxFee,
                        MaxWage: maxWage,
                        IncludeOutOfContract: includeFree,
                        IncludeBosman: true,
                        IncludeLoanListed: true,
                        IncludeUnhappyOnly: unhappyOnly,
                        BosmanOnly: bosmanOnly,
                        LoanListedOnly: loanOnly,
                        AffiliatesOnly: affiliatesOnly,
                        MaxAge: maxAge,
                        MinRoleGain: minGain,
                        ExcludeOwnClub: excludeOwn,
                        MaxResults: 150);

                    var shortlistedPlayers = preRanked.Select(r => r.Player).ToArray();
                    var finalTargets = RecruitmentRadar.FindTargets(
                        pos,
                        role,
                        style,
                        starter,
                        fullContext,
                        shortlistedPlayers,
                        enrichment: p => enrichedMap.TryGetValue(p.Address, out var ex)
                            ? ex
                            : (gameDate is not null ? new RecruitmentPlayerExtras(GameDate: gameDate) : null),
                        options: finalOptions,
                        cancellationToken: token);

                    return (Targets: finalTargets, Budget: displayContext, GameDate: gameDate, Enriched: enrichedMap);
                }, token);

                if (version != scanVersion || token.IsCancellationRequested || isDetached) return;

                currentBudget = scanResult.Budget;
                currentGameDate = scanResult.GameDate;
                RenderBudgetPills(activeClub, currentBudget, currentGameDate);

                var tableRows = scanResult.Targets.Select(t =>
                {
                    string clubText = t.IsOutOfContract
                        ? Loc.T("Free Agent", "Cầu thủ tự do")
                        : t.Player.ClubName;

                    string feeText = t.IsOutOfContract
                        ? Loc.T("Free", "Miễn phí")
                        : t.IsBosman
                            ? Loc.T("Bosman (0)", "Bosman (0)")
                            : t.IsLoanListed
                                ? (t.AskingPrice is { } askLoan
                                    ? Loc.T($"Loan ({CurrencySetting.Format(askLoan)})", $"Mượn ({CurrencySetting.Format(askLoan)})")
                                    : Loc.T("Loan", "Cho mượn"))
                                : t.AskingPrice is { } ask
                                    ? CurrencySetting.Format(ask)
                                    : "?";

                    string clauseText = t.ReleaseClause is { } rc ? CurrencySetting.Format(rc) : "—";
                    string clauseBadge = clauseText;
                    if (t.IsReleaseBargain && t.ReleaseClause is { } rcVal && t.AskingPrice is > 0 and var askVal)
                    {
                        int pct = (int)Math.Round((askVal - rcVal) * 100.0 / askVal);
                        clauseBadge = $"{CurrencySetting.Format(rcVal)} (-{pct}%)";
                    }

                    string gainText = starter is null
                        ? "—"
                        : t.RoleGain >= 0
                            ? $"+{t.RoleGain.ToString("0.0", inv)}"
                            : t.RoleGain.ToString("0.0", inv);

                    var tags = new List<string>();
                    if (t.IsBosman) tags.Add(Loc.T("Bosman", "Bosman"));
                    if (t.IsOutOfContract) tags.Add(Loc.T("Free agent", "Cầu thủ tự do"));
                    if (t.IsReleaseBargain) tags.Add(Loc.T("Release bargain", "Phá HĐ giá hời"));
                    if (t.IsLoanListed) tags.Add(Loc.T("Loan listed", "Cho mượn"));
                    if (t.IsUnhappy) tags.Add(Loc.T("Unhappy", "Bất mãn"));
                    if (t.IsAffiliate) tags.Add(Loc.T("Affiliate", "CLB liên kết"));

                    var expiryDate = scanResult.Enriched.GetValueOrDefault(t.Player.Address)?.ContractExpires ?? t.Player.Contract?.Expires;
                    string expiryText = expiryDate is { } expD && DateSetting.Format(expD) is { Length: > 0 } formattedExp
                        ? formattedExp
                        : "—";

                    return new RadarTargetRow(
                        t,
                        t.MoneyballScore.ToString("0.0", inv),
                        t.Player.DisplayName,
                        clubText,
                        t.Player.PositionSummary,
                        t.Player.Age?.ToString(inv) ?? "?",
                        t.Player.CurrentAbility.ToString(inv),
                        t.Player.PotentialAbility > 0 ? t.Player.PotentialAbility.ToString(inv) : "?",
                        $"{t.RoleScore.ToString("0.0", inv)} {t.Rating.Grade}",
                        gainText,
                        feeText,
                        clauseText,
                        clauseBadge,
                        t.WagePerWeek is { } w ? CurrencySetting.Format(w) : "?",
                        t.CaPerWageUnit is { } ratio ? ratio.ToString("0.0", inv) : "—",
                        expiryText,
                        tags.Count > 0 ? string.Join(" · ", tags) : Loc.T("Standard target", "Mục tiêu tiêu chuẩn"));
                }).ToArray();

                ToolGrid.SetItems(grid, tableRows);
                gridState.IsVisible = tableRows.Length == 0;
                if (tableRows.Length == 0)
                {
                    gridState.Content = ScreenLayout.Empty(
                        Loc.T("No matching targets", "Không tìm thấy mục tiêu phù hợp"),
                        Loc.T("Relax budget, age, or signal filters and scan again.", "Hãy nới lỏng bộ lọc ngân sách, tuổi hoặc tín hiệu rồi quét lại."));
                }

                statusLine.Text = Loc.T(
                    $"{tableRows.Length} targets ranked · {WonderkidRoleGuide.Name(role)} ({role.Code}) · {StyleName(style)}",
                    $"Đã xếp hạng {tableRows.Length} mục tiêu · {WonderkidRoleGuide.Name(role)} ({role.Code}) · {StyleName(style)}");
            }
            catch (OperationCanceledException)
            {
                if (version == scanVersion && !isDetached)
                {
                    statusLine.Text = Loc.T("Scan stopped.", "Đã dừng quét.");
                    gridState.IsVisible = grid.ItemsSource is not System.Collections.IEnumerable items || !items.Cast<object>().Any();
                }
            }
            catch (Exception ex)
            {
                if (version == scanVersion && !isDetached)
                {
                    string msg = UserMessage.For(ex);
                    statusLine.Text = msg;
                    gridState.IsVisible = true;
                    gridState.Content = ScreenLayout.Empty(Loc.T("Scan failed", "Quét thất bại"), msg);
                }
            }
            finally
            {
                if (version == scanVersion && !isDetached)
                {
                    scanBtn.IsEnabled = true;
                    cancelBtn.IsEnabled = false;
                }
            }
        }

        async void ScheduleScan()
        {
            if (isDetached) return;
            debounceCts?.Cancel();
            debounceCts?.Dispose();
            var cts = debounceCts = new CancellationTokenSource();
            try
            {
                await Task.Delay(180, cts.Token).ConfigureAwait(false);
                if (isDetached || cts.IsCancellationRequested) return;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (!isDetached && !cts.IsCancellationRequested) _ = RunScanAsync();
                });
            }
            catch (OperationCanceledException) { }
        }

        positionBox.SelectionChanged += (_, _) =>
        {
            PopulateRoles(null);
            ScheduleScan();
        };
        roleBox.SelectionChanged += (_, _) => ScheduleScan();
        styleBox.SelectionChanged += (_, _) => ScheduleScan();
        clubBox.SelectionChanged += (_, _) => ScheduleScan();
        queryBox.TextChanged += (_, _) => ScheduleScan();
        foreach (var num in new[] { maxFeeBox, maxWageBox, maxAgeBox, minGainBox })
            num.ValueChanged += (_, _) => ScheduleScan();
        foreach (var chk in new[] { respectBudgetToggle, includeFreeToggle, bosmanOnlyToggle, loanOnlyToggle, unhappyOnlyToggle, affiliatesOnlyToggle, excludeOwnClubToggle })
            chk.IsCheckedChanged += (_, _) => ScheduleScan();

        scanBtn.Click += async (_, _) => await RunScanAsync();
        cancelBtn.Click += (_, _) => scanCts?.Cancel();

        clearClubBtn.Click += (_, _) =>
        {
            clubBox.SelectedItem = null;
            clubBox.Text = "";
            ScheduleScan();
        };

        myTeamBtn.Click += async (_, _) =>
        {
            myTeamBtn.IsEnabled = false;
            try
            {
                if (backend.Data is not { } data)
                {
                    statusLine.Text = Loc.T("Load game data first.", "Tải dữ liệu Game trước đã.");
                    return;
                }
                var managed = await Task.Run(() => ReadCurrentHumanManagers(data.Session)
                    .Where(m => m.Club is not null)
                    .Select(m => m.Club!.Address)
                    .ToHashSet());
                if (isDetached) return;
                var owned = clubOptions.Where(c => managed.Contains(c.Club.Address)).ToArray();
                if (owned.Length == 1)
                {
                    clubBox.SelectedItem = owned[0];
                    clubBox.Text = owned[0].Club.DisplayName;
                }
                else
                {
                    statusLine.Text = owned.Length == 0
                        ? Loc.T("No human-managed club found.", "Không tìm thấy CLB do người chơi dẫn dắt.")
                        : Loc.T("Multiple managed clubs: pick one from the box.", "Có nhiều CLB do người chơi dẫn: hãy chọn từ danh sách.");
                }
            }
            catch (Exception ex) { statusLine.Text = UserMessage.For(ex); }
            finally { myTeamBtn.IsEnabled = true; }
        };

        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedItem is RadarTargetRow row)
            {
                openProfileBtn.IsEnabled = true;
                var roleNow = RoleScores.All.FirstOrDefault(r => r.Code == roleBox.SelectedItem as string) ?? initialRole;
                    string clauseDisplay = row.Target.IsReleaseBargain ? row.ClauseDiscountBadge : row.ClauseText;
                    detailSummary.Content = new StackPanel
                    {
                        Spacing = UiTokens.SpaceXs,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = $"{row.TagsSummary} · {Loc.T("Fee", "Phí")}: {row.FeeText}"
                                       + (row.Target.ReleaseClause is not null ? $" · {Loc.T("Release clause", "Giải phóng")}: {clauseDisplay}" : "")
                                       + $" · {Loc.T("Wage", "Lương")}: {row.WageText}",
                                FontSize = UiTokens.FontBody,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = UiKit.Brush("#38BDF8"),
                                TextWrapping = TextWrapping.Wrap,
                            },
                            CandidateAnalysis(row.Target.Player, row.Target.Rating, roleNow),
                        },
                    };
            }
            else
            {
                openProfileBtn.IsEnabled = false;
                detailSummary.Content = ScoutText(Loc.T(
                    "Select a target to inspect tactical fit, strengths and watch-outs. Double-click or press Enter to open profile.",
                    "Chọn mục tiêu để xem độ hợp chiến thuật, điểm mạnh và lưu ý. Nháy đúp hoặc nhấn Enter để mở hồ sơ."));
            }
        };

        void OpenSelected()
        {
            if (grid.SelectedItem is RadarTargetRow row)
                OpenPlayerFromSquad(row.Target.Player);
        }

        openProfileBtn.Click += (_, _) => OpenSelected();
        grid.DoubleTapped += (_, e) => { if (UiKit.OnRow(e)) OpenSelected(); };
        grid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && grid.SelectedItem is RadarTargetRow)
            {
                OpenSelected();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        root.DetachedFromVisualTree += (_, _) =>
        {
            isDetached = true;
            debounceCts?.Cancel();
            debounceCts?.Dispose();
            debounceCts = null;
            scanCts?.Cancel();
            scanCts?.Dispose();
            scanCts = null;
            ++scanVersion;
        };

        RenderBudgetPills(selectedClubOption?.Club, null, currentGameDate);
        _ = RunScanAsync();

        return root;
    }
}
