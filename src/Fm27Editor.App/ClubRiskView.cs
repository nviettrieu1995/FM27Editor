using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
    enum RiskFilterKind
    {
        All,
        Contracts,
        PromisesMorale,
        Clauses,
        Retirements,
    }

    sealed class ClubRiskRow
    {
        public required ClubRiskItem Item { get; init; }
        public required string SeverityLabel { get; init; }
        public required string SeverityFg { get; init; }
        public required string SeverityBg { get; init; }
        public required string SeverityBorder { get; init; }
        public required string CategoryLabel { get; init; }
        public required string PlayerName { get; init; }
        public required string PosCaText { get; init; }
        public required string Title { get; init; }
        public required string Detail { get; init; }
        public required string ImpactText { get; init; }
        public required double SortMetric { get; init; }
        public int? PlayerCa => Item.Player?.CurrentAbility;
    }

    internal Control BuildClubRiskView(ClubEntry club, IReadOnlyList<PlayerRecord> squad)
    {
        var root = new StackPanel
        {
            Spacing = UiTokens.SpaceMd,
            Margin = new Thickness(UiTokens.SpaceMd, 0, 0, UiTokens.SpaceLg),
        };

        if (backend.State.Status != ConnectionStatus.Connected)
        {
            var offlineReport = ClubRiskAnalyzer.Analyze(
                club.Address,
                club.DisplayName,
                backend.Data?.GameDate,
                squad);
            RenderClubRiskCockpit(root, offlineReport, isConnected: false);
            return root;
        }

        var loading = ScreenLayout.Empty(
            Loc.T("Analyzing club risks…", "Đang phân tích rủi ro CLB…"),
            Loc.T("Reading contracts, clauses, promises, unhappiness, and retirement flags…", "Đang đọc hợp đồng, điều khoản, lời hứa, bất mãn và kế hoạch giải nghệ…"));
        root.Children.Add(loading);

        var session = backend.Session;
        var fallbackPlayers = rows.OfType<PlayerRecord>().ToArray();
        var existingComps = competitionCache;

        CancellationTokenSource? cts = null;
        int loadGeneration = 0;
        bool isDetached = false;
        bool isLoaded = false;
        bool isLoading = false;
        root.DetachedFromVisualTree += (_, _) =>
        {
            isDetached = true;
            isLoading = false;
            ++loadGeneration;
            try { cts?.Cancel(); } catch { }
            cts?.Dispose();
            cts = null;
        };
        root.AttachedToVisualTree += (_, _) =>
        {
            isDetached = false;
            if (!isLoaded && !isLoading)
                _ = LoadAndRenderAsync();
        };

        _ = LoadAndRenderAsync();
        return root;

        async Task LoadAndRenderAsync()
        {
            if (isLoaded || isLoading || isDetached) return;
            isLoading = true;
            cts?.Cancel();
            cts?.Dispose();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            int gen = ++loadGeneration;
            try
            {
                var result = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();

                    IReadOnlyList<PlayerRecord> effectiveSquad = squad;
                    if (effectiveSquad.Count == 0)
                    {
                        var byAddr = new Dictionary<ulong, PlayerRecord>();
                        foreach (var team in club.Teams)
                        {
                            token.ThrowIfCancellationRequested();
                            try
                            {
                                foreach (var p in session.ReadSquad(team.Address))
                                    byAddr.TryAdd(p.Address, p);
                            }
                            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException)
                            {
                            }
                        }

                        if (byAddr.Count == 0)
                        {
                            foreach (var p in fallbackPlayers)
                            {
                                if (p.Club?.Address == club.Address)
                                    byAddr.TryAdd(p.Address, p);
                            }
                        }

                        effectiveSquad = [.. byAddr.Values];
                    }

                    var playerById = new Dictionary<int, PlayerRecord>();
                    foreach (var p in effectiveSquad)
                    {
                        if (p.Id is { } id)
                            playerById.TryAdd(id, p);
                    }
                    foreach (var p in fallbackPlayers)
                    {
                        if (p.Id is { } id)
                            playerById.TryAdd(id, p);
                    }

                    DateOnly? gameDate = null;
                    try { gameDate = session.ReadGameDate(); }
                    catch (Exception ex) when (ex is MemoryAccessException or InvalidOperationException) { }

                    var inputs = new Dictionary<ulong, PlayerRiskInput>(effectiveSquad.Count);
                    var contracts = session.Contracts;
                    var promises = session.Promises;
                    var unhappinessReader = new UnhappinessReader(session.Memory, session.Profile, session.ModuleBase);
                    var fields = session.PlayerFields;

                    bool canReadContracts = session.Profile.Contract is not null;
                    bool canReadPromises = promises.Available;
                    bool canReadUnhappiness = session.Profile.Unhappiness is not null && session.Profile.Contract is not null;
                    bool hasRetirementPlanned = fields.IsMapped(PlayerField.RetirementPlanned);
                    bool hasRetiringAfterSpell = fields.IsMapped(PlayerField.RetiringAfterSpellAtCurrentClub);
                    bool hasAskingPrice = fields.IsMapped(PlayerField.AskingPrice);

                    foreach (var p in effectiveSquad)
                    {
                        token.ThrowIfCancellationRequested();

                        ContractDetails? contractDetails = null;
                        if (canReadContracts && p.Contract is not null)
                        {
                            try { contractDetails = contracts.Read(p); }
                            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException) { }
                        }

                        IReadOnlyList<PromiseRecord>? playerPromises = null;
                        if (canReadPromises)
                        {
                            try { playerPromises = promises.Read(session.Owner(p)); }
                            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException) { }
                        }

                        IReadOnlyList<PlayerUnhappiness>? playerUnhappiness = null;
                        if (canReadUnhappiness && p.Contract is not null)
                        {
                            try { playerUnhappiness = unhappinessReader.Read(p); }
                            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException) { }
                        }

                        bool? retirementPlanned = null;
                        if (hasRetirementPlanned)
                        {
                            try { retirementPlanned = fields.Read(p, PlayerField.RetirementPlanned) is { } rp ? rp == 1 : null; }
                            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException) { }
                        }

                        bool? retiringAfterSpell = null;
                        if (hasRetiringAfterSpell)
                        {
                            try { retiringAfterSpell = fields.Read(p, PlayerField.RetiringAfterSpellAtCurrentClub) is { } ras ? ras == 1 : null; }
                            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException) { }
                        }

                        long? askingPrice = null;
                        if (hasAskingPrice)
                        {
                            try { askingPrice = fields.Read(p, PlayerField.AskingPrice); }
                            catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException) { }
                        }

                        inputs[p.Address] = new PlayerRiskInput(
                            Contract: contractDetails,
                            Promises: playerPromises,
                            Unhappiness: playerUnhappiness,
                            RetirementPlanned: retirementPlanned,
                            RetiringAfterSpell: retiringAfterSpell,
                            AskingPrice: askingPrice);
                    }

                    IReadOnlyDictionary<int, CompetitionInfo>? loadedComps = existingComps;
                    IReadOnlyList<TransferClause> clauses = [];
                    if (session.Profile.Club?.TransferClauses is not null)
                    {
                        try
                        {
                            if (loadedComps is null && (fallbackPlayers.Length > 0 || effectiveSquad.Count > 0))
                                loadedComps = session.LoadCompetitions(fallbackPlayers.Length > 0 ? fallbackPlayers : effectiveSquad);
                            clauses = session.ReadTransferClauses(club.Address, loadedComps);
                        }
                        catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException or InvalidOperationException)
                        {
                        }
                    }

                    var report = ClubRiskAnalyzer.Analyze(
                        club.Address,
                        club.DisplayName,
                        gameDate,
                        effectiveSquad,
                        inputs,
                        clauses,
                        playerById);

                    return (Report: report, Comps: loadedComps);
                }, token);

                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;
                if (competitionCache is null && result.Comps is not null)
                    competitionCache = result.Comps;

                isLoaded = true;
                root.Children.Clear();
                RenderClubRiskCockpit(root, result.Report, isConnected: true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;
                isLoaded = true;
                root.Children.Clear();
                root.Children.Add(ScreenLayout.Empty(
                    Loc.T("Risk analysis failed", "Phân tích rủi ro thất bại"),
                    UserMessage.For(ex)));
                status.Text = UserMessage.For(ex);
            }
            finally
            {
                if (gen == loadGeneration)
                    isLoading = false;
            }
        }
    }

    void RenderClubRiskCockpit(StackPanel root, ClubRiskReport report, bool isConnected)
    {
        var summary = report.Summary;
        var allRows = report.Items.Select(BuildRiskRow).ToList();
        var activeFilter = RiskFilterKind.All;
        string searchQuery = "";

        // 1. Summary KPI cards (4-column grid)
        var kpiGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*"),
            ColumnSpacing = UiTokens.SpaceSm,
        };

        Button BuildKpiCard(string title, int count, string subtitle, string accentHex, RiskFilterKind targetFilter)
        {
            var body = new StackPanel
            {
                Spacing = UiTokens.SpaceXs,
                Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm),
                Children =
                {
                    new TextBlock
                    {
                        Text = count.ToString(CultureInfo.InvariantCulture),
                        FontSize = UiTokens.FontTitle,
                        FontWeight = FontWeight.Bold,
                        Foreground = count > 0 ? UiKit.Brush(accentHex) : UiKit.Brush("#34D399"),
                    },
                    new TextBlock
                    {
                        Text = subtitle,
                        FontSize = UiTokens.FontCaption,
                        Foreground = UiKit.TextMuted,
                        TextWrapping = TextWrapping.Wrap,
                    },
                },
            };

            var card = UiKit.Card(title, body);
            var btn = new Button
            {
                Content = card,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            ToolTip.SetTip(btn, Loc.T("Click to filter by this risk group", "Nhấn để lọc theo nhóm rủi ro này"));
            return btn;
        }

        string expiringSub = summary.BosmanEligibleCount > 0
            ? Loc.T($"{summary.BosmanEligibleCount} Bosman (≤180d)", $"{summary.BosmanEligibleCount} Bosman (≤180 ngày)")
            : Loc.T("≤365d expiry window", "Hết hạn trong 365 ngày");
        string moraleSub = Loc.T("Active motives & ≤60d promises", "Bất mãn hiện tại & lời hứa ≤60 ngày");
        string clauseSub = summary.ContractClauseRisksCount > 0
            ? Loc.T($"+{summary.ContractClauseRisksCount} contract clause risks", $"+{summary.ContractClauseRisksCount} rủi ro điều khoản HĐ")
            : Loc.T("≤5 appearances to trigger", "Còn ≤5 trận là kích hoạt");
        string retireSub = summary.WageEfficiencyRisksCount > 0
            ? Loc.T($"+{summary.WageEfficiencyRisksCount} wage/CA warnings", $"+{summary.WageEfficiencyRisksCount} cảnh báo lương/CA")
            : Loc.T("Players planning retirement", "Cầu thủ có kế hoạch giải nghệ");

        var kpiContracts = BuildKpiCard(
            Loc.T("Expiring Contracts", "Hợp đồng sắp hết"),
            summary.ExpiringContractsCount,
            expiringSub,
            summary.BosmanEligibleCount > 0 ? "#F87171" : "#FBBF24",
            RiskFilterKind.Contracts);

        var kpiMorale = BuildKpiCard(
            Loc.T("Active Unhappiness / Promises", "Bất mãn / Lời hứa"),
            summary.ActivePromisesAndMoraleCount,
            moraleSub,
            "#F87171",
            RiskFilterKind.PromisesMorale);

        var kpiTriggers = BuildKpiCard(
            Loc.T("Imminent Clause Triggers", "Điều khoản sắp kích hoạt"),
            summary.ImminentClauseTriggersCount,
            clauseSub,
            "#FBBF24",
            RiskFilterKind.Clauses);

        var kpiRetire = BuildKpiCard(
            Loc.T("Planned Retirements", "Dự kiến giải nghệ"),
            summary.PlannedRetirementsCount,
            retireSub,
            "#C084FC",
            RiskFilterKind.Retirements);

        Grid.SetColumn(kpiContracts, 0);
        Grid.SetColumn(kpiMorale, 1);
        Grid.SetColumn(kpiTriggers, 2);
        Grid.SetColumn(kpiRetire, 3);
        kpiGrid.Children.Add(kpiContracts);
        kpiGrid.Children.Add(kpiMorale);
        kpiGrid.Children.Add(kpiTriggers);
        kpiGrid.Children.Add(kpiRetire);
        root.Children.Add(kpiGrid);

        // 2. Filter pills + severity MetaPills + search box
        int countAll = allRows.Count;
        int countContracts = allRows.Count(r => MatchesFilter(r.Item.Category, RiskFilterKind.Contracts));
        int countMorale = allRows.Count(r => MatchesFilter(r.Item.Category, RiskFilterKind.PromisesMorale));
        int countClauses = allRows.Count(r => MatchesFilter(r.Item.Category, RiskFilterKind.Clauses));
        int countRetire = allRows.Count(r => MatchesFilter(r.Item.Category, RiskFilterKind.Retirements));

        var pillDefinitions = new (RiskFilterKind Kind, string Label)[]
        {
            (RiskFilterKind.All, Loc.T($"All ({countAll})", $"Tất cả ({countAll})")),
            (RiskFilterKind.Contracts, Loc.T($"Contracts ({countContracts})", $"Hợp đồng ({countContracts})")),
            (RiskFilterKind.PromisesMorale, Loc.T($"Promises/Morale ({countMorale})", $"Lời hứa/Tâm lý ({countMorale})")),
            (RiskFilterKind.Clauses, Loc.T($"Clauses ({countClauses})", $"Điều khoản ({countClauses})")),
            (RiskFilterKind.Retirements, Loc.T($"Retirements ({countRetire})", $"Giải nghệ ({countRetire})")),
        };

        var pillWrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var pillButtons = new Dictionary<RiskFilterKind, Button>();

        var searchBox = new TextBox
        {
            Watermark = Loc.T("Filter player or risk…", "Lọc cầu thủ hoặc rủi ro…"),
            Width = 210,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FontSize = UiTokens.FontBody,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        var severityPills = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                UiKit.MetaPill(Loc.T($"High: {summary.HighCount}", $"Cao: {summary.HighCount}"), highlight: summary.HighCount > 0),
                UiKit.MetaPill(Loc.T($"Med: {summary.MediumCount}", $"TB: {summary.MediumCount}")),
                UiKit.MetaPill(Loc.T($"Low: {summary.LowCount}", $"Thấp: {summary.LowCount}")),
            },
        };

        var toolbarDock = new DockPanel { LastChildFill = true };
        var rightControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = UiTokens.SpaceSm,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { severityPills, searchBox },
        };
        DockPanel.SetDock(rightControls, Dock.Right);
        toolbarDock.Children.Add(rightControls);
        toolbarDock.Children.Add(pillWrap);
        root.Children.Add(toolbarDock);

        // 3. Sortable ToolGrid table inside UiKit.Card
        var riskGrid = ToolGrid.Create();
        riskGrid.SelectionMode = DataGridSelectionMode.Single;
        riskGrid.MinHeight = 260;
        riskGrid.MaxHeight = 520;

        string colSeverity = Loc.T("Severity", "Mức độ");
        string colCategory = Loc.T("Category", "Nhóm");
        string colPlayer = Loc.T("Player", "Cầu thủ");
        string colPosCa = Loc.T("Pos / CA", "VT / CA");
        string colRisk = Loc.T("Risk", "Rủi ro");
        string colDetail = Loc.T("Detail", "Chi tiết");
        string colImpact = Loc.T("Due / Impact", "Hạn / Tác động");

        riskGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header(colSeverity, Loc.T("Risk severity", "Mức độ rủi ro")),
            Width = new DataGridLength(86),
            CellTemplate = new FuncDataTemplate<ClubRiskRow>((row, _) => new Border
            {
                Background = UiKit.Brush(row.SeverityBg),
                BorderBrush = UiKit.Brush(row.SeverityBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = row.SeverityLabel,
                    FontSize = UiTokens.FontCaption,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = UiKit.Brush(row.SeverityFg),
                    TextWrapping = TextWrapping.NoWrap,
                },
            }),
        });
        riskGrid.Columns.Add(ToolGrid.Text<ClubRiskRow>(colCategory, r => r.CategoryLabel, 112, Loc.T("Risk category", "Nhóm rủi ro")));
        riskGrid.Columns.Add(ToolGrid.StarText<ClubRiskRow>(colPlayer, r => r.PlayerName, 1.15, 130, Loc.T("Player name (double-click to open)", "Tên cầu thủ (nhấn đúp để mở)"), "#F1F5F9", bold: true));
        riskGrid.Columns.Add(ToolGrid.Text<ClubRiskRow>(colPosCa, r => r.PosCaText, 92, Loc.T("Natural position and Current Ability", "Vị trí sở trường và CA"), "#C4B5FD"));
        riskGrid.Columns.Add(ToolGrid.StarText<ClubRiskRow>(colRisk, r => r.Title, 1.25, 150, Loc.T("Risk summary", "Tóm tắt rủi ro"), "#F8FAFC", bold: true));
        riskGrid.Columns.Add(ToolGrid.StarText<ClubRiskRow>(colDetail, r => r.Detail, 1.85, 190, Loc.T("Risk details", "Chi tiết rủi ro")));
        riskGrid.Columns.Add(ToolGrid.Number<ClubRiskRow>(colImpact, r => r.ImpactText, 128, Loc.T("Days remaining, triggers left, or financial impact", "Số ngày còn lại, số trận còn lại hoặc tác động tài chính")));

        ToolGrid.EnableSort(riskGrid, new Dictionary<string, Func<ClubRiskRow, IComparable?>>
        {
            [colSeverity] = r => r.Item.SeverityRank,
            [colCategory] = r => r.CategoryLabel.ToLowerInvariant(),
            [colPlayer] = r => r.PlayerName.ToLowerInvariant(),
            [colPosCa] = r => r.PlayerCa,
            [colRisk] = r => r.Title.ToLowerInvariant(),
            [colDetail] = r => r.Detail.ToLowerInvariant(),
            [colImpact] = r => r.SortMetric,
        });

        riskGrid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && riskGrid.SelectedItem is ClubRiskRow row && row.Item.Player is { } player)
                OpenPlayerFromSquad(player);
        };
        riskGrid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && riskGrid.SelectedItem is ClubRiskRow row && row.Item.Player is { } player)
            {
                OpenPlayerFromSquad(player);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        AttachPlayerContextMenu(riskGrid, item => (item as ClubRiskRow)?.Item.Player);

        var tableHost = new ContentControl();
        var tableCard = UiKit.Card(
            Loc.T("Squad Risk Register", "Bảng theo dõi rủi ro đội hình"),
            new Border { Padding = new Thickness(UiTokens.SpaceSm), Child = tableHost },
            rightHeader: report.GameDate is { } gd
                ? UiKit.MetaPill(Loc.T($"Game Date: {DateSetting.Format(gd)}", $"Ngày game: {DateSetting.Format(gd)}"))
                : null);
        root.Children.Add(tableCard);

        void ApplyFilter()
        {
            foreach (var (kind, btn) in pillButtons)
            {
                bool active = kind == activeFilter;
                btn.Background = active ? UiKit.AccentSoft : UiKit.Brush("#191D2B");
                btn.BorderBrush = active ? UiKit.AccentBorder : UiKit.Brush("#282F45");
                btn.Foreground = active ? UiKit.Brush("#E9D5FF") : UiKit.TextSecondary;
                btn.FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium;
            }

            string q = searchQuery.Trim();
            var filtered = allRows
                .Where(r => MatchesFilter(r.Item.Category, activeFilter))
                .Where(r => q.Length == 0
                    || r.PlayerName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || r.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || r.Detail.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || r.CategoryLabel.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (filtered.Count == 0)
            {
                string emptyTitle = allRows.Count == 0
                    ? Loc.T("No squad risks detected", "Không phát hiện rủi ro nào")
                    : Loc.T("No matching risks", "Không có rủi ro phù hợp");
                string emptyDetail = allRows.Count == 0
                    ? (isConnected
                        ? Loc.T("No expiring contracts, risky clauses, urgent promises, active unhappiness, or planned retirements were found for this club.", "Không tìm thấy hợp đồng sắp hết hạn, điều khoản rủi ro, lời hứa gấp, bất mãn hay cầu thủ sắp giải nghệ.")
                        : Loc.T("Connect to FM27 to inspect live contract clauses, promises, unhappiness, and retirement flags.", "Kết nối FM27 để kiểm tra điều khoản hợp đồng, lời hứa, bất mãn và kế hoạch giải nghệ."))
                    : Loc.T("Try switching the category filter or clearing the search box.", "Hãy thử chuyển bộ lọc nhóm hoặc xóa ô tìm kiếm.");
                tableHost.Content = ScreenLayout.Empty(emptyTitle, emptyDetail);
            }
            else
            {
                ToolGrid.SetItems(riskGrid, filtered);
                tableHost.Content = riskGrid;
            }
        }

        foreach (var (kind, label) in pillDefinitions)
        {
            var btn = new Button
            {
                Content = label,
                Height = UiTokens.ControlCompact,
                MinHeight = UiTokens.ControlCompact,
                Padding = new Thickness(10, 0),
                Margin = new Thickness(0, 0, 6, 4),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
                FontSize = UiTokens.FontControl,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            var captured = kind;
            btn.Click += (_, _) => { activeFilter = captured; ApplyFilter(); };
            pillButtons[kind] = btn;
            pillWrap.Children.Add(btn);
        }

        kpiContracts.Click += (_, _) => { activeFilter = RiskFilterKind.Contracts; ApplyFilter(); };
        kpiMorale.Click += (_, _) => { activeFilter = RiskFilterKind.PromisesMorale; ApplyFilter(); };
        kpiTriggers.Click += (_, _) => { activeFilter = RiskFilterKind.Clauses; ApplyFilter(); };
        kpiRetire.Click += (_, _) => { activeFilter = RiskFilterKind.Retirements; ApplyFilter(); };
        searchBox.TextChanged += (_, _) => { searchQuery = searchBox.Text ?? ""; ApplyFilter(); };

        ApplyFilter();
    }

    static bool MatchesFilter(ClubRiskCategory category, RiskFilterKind filter) => filter switch
    {
        RiskFilterKind.All => true,
        RiskFilterKind.Contracts => category is ClubRiskCategory.ContractExpiry or ClubRiskCategory.WageEfficiency,
        RiskFilterKind.PromisesMorale => category is ClubRiskCategory.Promise or ClubRiskCategory.Unhappiness,
        RiskFilterKind.Clauses => category is ClubRiskCategory.ContractClause or ClubRiskCategory.TransferClauseTrigger,
        RiskFilterKind.Retirements => category == ClubRiskCategory.Retirement,
        _ => true,
    };

    static ClubRiskRow BuildRiskRow(ClubRiskItem item)
    {
        var (sevLabel, sevFg, sevBg, sevBorder) = item.Severity switch
        {
            RiskSeverity.High => (Loc.T("High", "Cao"), "#F87171", "#3A1822", "#7F1D1D"),
            RiskSeverity.Medium => (Loc.T("Medium", "Trung bình"), "#FBBF24", "#332512", "#78350F"),
            _ => (Loc.T("Low", "Thấp"), "#60A5FA", "#13233A", "#1E3A8A"),
        };

        string categoryLabel = item.Category switch
        {
            ClubRiskCategory.ContractExpiry => Loc.T("Contract", "Hợp đồng"),
            ClubRiskCategory.ContractClause => Loc.T("Clause", "Điều khoản"),
            ClubRiskCategory.TransferClauseTrigger => Loc.T("Trigger", "Kích hoạt"),
            ClubRiskCategory.Promise => Loc.T("Promise", "Lời hứa"),
            ClubRiskCategory.Unhappiness => Loc.T("Morale", "Tâm lý"),
            ClubRiskCategory.WageEfficiency => Loc.T("Wage / CA", "Lương / CA"),
            ClubRiskCategory.Retirement => Loc.T("Retirement", "Giải nghệ"),
            _ => item.Category.ToString(),
        };

        string posCa = item.Player is { } player
            ? $"{player.PositionSummary} · {player.CurrentAbility}"
            : "—";

        var (title, detail, impact, sortMetric) = FormatRiskContent(item);

        return new ClubRiskRow
        {
            Item = item,
            SeverityLabel = sevLabel,
            SeverityFg = sevFg,
            SeverityBg = sevBg,
            SeverityBorder = sevBorder,
            CategoryLabel = categoryLabel,
            PlayerName = item.PlayerName,
            PosCaText = posCa,
            Title = title,
            Detail = detail,
            ImpactText = impact,
            SortMetric = sortMetric,
        };
    }

    static (string Title, string Detail, string Impact, double SortMetric) FormatRiskContent(ClubRiskItem item)
    {
        switch (item.Category)
        {
            case ClubRiskCategory.ContractExpiry:
            {
                int days = item.DaysRemaining ?? 0;
                string title = days < 0
                    ? Loc.T("Contract expired", "Hợp đồng đã hết hạn")
                    : days <= ClubRiskAnalyzer.BosmanWindowDays
                        ? Loc.T("Bosman eligible (≤180d)", "Có thể ký Bosman (≤180 ngày)")
                        : Loc.T("Contract expiring (≤365d)", "Sắp hết hợp đồng (≤365 ngày)");
                string expText = DateSetting.Format(item.RelevantDate);
                string valueSuffix = item.FinancialImpact is > 0
                    ? $" · {Loc.T("Asking", "Giá")}: {CurrencySetting.Format(item.FinancialImpact.Value)}"
                    : "";
                string detail = days < 0
                    ? Loc.T($"Expired {-days}d ago ({expText}){valueSuffix}", $"Hết hạn {-days} ngày trước ({expText}){valueSuffix}")
                    : Loc.T($"Expires {expText}{valueSuffix}", $"Hết hạn {expText}{valueSuffix}");
                string impact = days < 0
                    ? Loc.T($"-{-days}d", $"-{-days}n")
                    : Loc.T($"{days}d", $"{days}n");
                return (title, detail, impact, days);
            }

            case ClubRiskCategory.ContractClause:
            {
                var term = item.ContractTerm;
                if (term?.Type == 0)
                {
                    long clauseVal = item.FinancialImpact ?? term.Value;
                    long? asking = item.Player?.DisplayAskingPrice;
                    string title = asking is > 0 && clauseVal <= asking.Value
                        ? Loc.T("Release clause ≤ asking price", "Phí giải phóng ≤ giá bán")
                        : asking is > 0
                            ? Loc.T("Low release clause", "Điều khoản giải phóng thấp")
                            : ContractLabels.Term(0);
                    string detail = asking is > 0
                        ? $"{CurrencySetting.Format(clauseVal)} vs {Loc.T("Asking", "Giá")} {CurrencySetting.Format(asking.Value)}"
                        : $"{ContractLabels.Term(0)}: {CurrencySetting.Format(clauseVal)}";
                    return (title, detail, CurrencySetting.Format(clauseVal), clauseVal);
                }

                if (term is not null)
                {
                    string termName = ContractLabels.Term(term.Type);
                    string detail = ContractTermRules.IsPercentage(term.Type)
                        ? Loc.T($"+{term.Value}% wage escalation", $"Tăng lương +{term.Value}%")
                        : term.Type == 7
                            ? Loc.T("Can leave at any time", "Có thể rời CLB bất kỳ lúc nào")
                            : item.Detail;
                    string impact = ContractTermRules.IsPercentage(term.Type)
                        ? $"+{term.Value}%"
                        : "—";
                    double metric = ContractTermRules.IsPercentage(term.Type) ? term.Value : 0;
                    return (termName, detail, impact, metric);
                }

                return (item.Title, item.Detail, "—", 0);
            }

            case ClubRiskCategory.TransferClauseTrigger:
            {
                var clause = item.TransferClause;
                int remaining = item.RemainingCount ?? 0;
                bool isGoals = clause?.Condition == TransferClauseCondition.LeagueGoals;
                string title = isGoals
                    ? Loc.T("Goals fee trigger", "Sắp chạm thưởng bàn thắng")
                    : Loc.T("Appearance fee trigger", "Sắp chạm phí ra sân");
                string unit = isGoals ? Loc.S("goals") : Loc.S("apps");
                string beneficiary = clause?.Beneficiary?.DisplayName ?? Loc.T("Club", "CLB");
                string progress = clause is not null
                    ? $"{clause.AppearancesSoFar}/{clause.Appearances} {unit}"
                    : item.Detail;
                string detail = $"{progress} → {beneficiary}";
                string impact = item.FinancialImpact is > 0
                    ? $"{remaining} {unit} · {CurrencySetting.Format(item.FinancialImpact.Value)}"
                    : $"{remaining} {unit}";
                return (title, detail, impact, remaining);
            }

            case ClubRiskCategory.Promise:
            {
                int days = item.DaysRemaining ?? 0;
                string title = days < 0
                    ? Loc.T("Promise overdue", "Lời hứa quá hạn")
                    : Loc.T("Promise deadline", "Hạn lời hứa");
                string promiseText = item.Promise?.Type is { } pt ? Loc.S(pt.Text) : item.Detail;
                string dateText = DateSetting.Format(item.RelevantDate);
                string detail = string.IsNullOrEmpty(dateText) ? promiseText : $"{promiseText} ({dateText})";
                string impact = days < 0
                    ? Loc.T($"{-days}d overdue", $"Quá {-days}n")
                    : Loc.T($"{days}d", $"{days}n");
                return (title, detail, impact, days);
            }

            case ClubRiskCategory.Unhappiness:
            {
                var u = item.Unhappiness;
                string title = u is not null ? UnhappinessLabels.Type(u.Type) : Loc.T("Unhappy", "Bất mãn");
                string motive = u is not null ? UnhappinessLabels.Motive(u.Motive) : item.Detail;
                string detail = u?.End is { } end
                    ? $"{motive} ({Loc.T("until", "đến")} {DateSetting.Format(end)})"
                    : motive;
                string impact = u?.End is { } e ? DateSetting.Format(e) : Loc.T("Ongoing", "Đang diễn ra");
                double metric = u?.End is { } d ? d.DayNumber : double.MaxValue;
                return (title, detail, impact, metric);
            }

            case ClubRiskCategory.WageEfficiency:
            {
                string title = item.Severity == RiskSeverity.High
                    ? Loc.T("Severe wage / CA", "Lương / CA quá cao")
                    : Loc.T("High wage / CA", "Lương / CA cao");
                long wage = item.FinancialImpact ?? 0;
                long perCa = (long)Math.Round(item.WagePerCa ?? 0);
                int ca = item.Player?.CurrentAbility ?? 0;
                string detail = Loc.T(
                    $"{CurrencySetting.Format(wage)}/wk · CA {ca} ({CurrencySetting.Format(perCa)}/CA)",
                    $"{CurrencySetting.Format(wage)}/tuần · CA {ca} ({CurrencySetting.Format(perCa)}/CA)");
                string impact = $"{CurrencySetting.Format(wage)}/wk";
                return (title, detail, impact, item.WagePerCa ?? wage);
            }

            case ClubRiskCategory.Retirement:
            {
                string title = item.Title == "Retiring after current spell"
                    ? Loc.T("Retiring after spell", "Giải nghệ sau giai đoạn này")
                    : Loc.T("Planned retirement", "Kế hoạch giải nghệ");
                string detail = item.Player is { } p
                    ? (p.Age is { } age
                        ? Loc.T($"CA {p.CurrentAbility} · Age {age}", $"CA {p.CurrentAbility} · {age} tuổi")
                        : $"CA {p.CurrentAbility}")
                    : item.Detail;
                string impact = item.Player?.Age is { } a
                    ? Loc.T($"Age {a}", $"{a} tuổi")
                    : "—";
                return (title, detail, impact, item.Player?.Age ?? 0);
            }

            default:
                return (item.Title, item.Detail, "—", 0);
        }
    }
}
