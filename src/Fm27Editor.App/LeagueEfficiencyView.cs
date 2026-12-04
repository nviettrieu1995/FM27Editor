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
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record EfficiencyGridRow(
        LeagueEfficiencyRow Row,
        string PosText,
        string ClubName,
        string PtsText,
        string GdText,
        string WageText,
        string WageRankText,
        string DeltaText,
        string PtsPer100kText,
        string EffRankText,
        string Top11CaText,
        string AvgCaText,
        string FacilitiesText,
        string VerdictText,
        string VerdictBg,
        string VerdictBorder,
        string VerdictFg,
        string? WageTooltip);

    /// <summary>Builds the Moneyball "Wage &amp; Squad Efficiency" table for a competition.</summary>
    internal Control BuildCompetitionEfficiencyView(CompetitionRecord competition) =>
        BuildCompetitionEfficiencyView(competition, preloadedStandings: null);

    internal Control BuildCompetitionEfficiencyView(
        CompetitionRecord competition,
        IReadOnlyList<CompetitionStanding>? preloadedStandings)
    {
        ArgumentNullException.ThrowIfNull(competition);

        GameSession? session = null;
        try
        {
            if (backend.Data?.Session is { } dataSession)
                session = dataSession;
            else if (backend.State.Status == ConnectionStatus.Connected)
                session = backend.Session;
        }
        catch
        {
            session = null;
        }

        if (session is null)
        {
            return ScreenLayout.Empty(
                Loc.T("League efficiency unavailable", "Chưa có dữ liệu hiệu suất giải đấu"),
                Loc.T("Connect to a loaded save to analyze wage efficiency and overperformers.", "Hãy kết nối tới file save đang mở để phân tích hiệu suất quỹ lương."));
        }

        var host = new ContentControl
        {
            Content = ScreenLayout.Empty(
                Loc.T("Analyzing league efficiency…", "Đang phân tích hiệu suất giải đấu…"),
                Loc.T("Reading standings, club wages, budgets, facilities, and squad ability…", "Đang đọc bảng xếp hạng, quỹ lương, ngân sách, cơ sở vật chất và CA đội hình…")),
        };

        var cachedPlayers = backend.Data?.Players
            ?? playerSource
            ?? (rows.OfType<PlayerRecord>().ToArray() is { Length: > 0 } shown ? shown : null);
        var cachedClubs = clubCache ?? backend.Data?.Clubs;

        CancellationTokenSource? cts = null;
        int loadGeneration = 0;
        bool isDetached = false;
        bool isLoaded = false;
        bool isLoading = false;
        host.DetachedFromVisualTree += (_, _) =>
        {
            isDetached = true;
            isLoading = false;
            ++loadGeneration;
            try { cts?.Cancel(); } catch { }
            cts?.Dispose();
            cts = null;
        };
        host.AttachedToVisualTree += (_, _) =>
        {
            isDetached = false;
            if (!isLoaded && !isLoading)
                _ = LoadEfficiencyAsync();
        };

        _ = LoadEfficiencyAsync();
        return host;

        async Task LoadEfficiencyAsync()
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
                var loaded = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    PlayerRecord[]? loadedPlayersArray = null;
                    IReadOnlyList<PlayerRecord> players = cachedPlayers!;
                    if (players is null)
                    {
                        loadedPlayersArray = session.Players.LoadAll().ToArray();
                        players = loadedPlayersArray;
                    }

                    token.ThrowIfCancellationRequested();
                    IReadOnlyList<ClubEntry>? loadedClubs = null;
                    var clubs = cachedClubs;
                    if (clubs is null)
                    {
                        loadedClubs = session.LoadClubs(players);
                        clubs = loadedClubs;
                    }

                    token.ThrowIfCancellationRequested();
                    var report = LeagueEfficiencyAnalyzer.Analyze(
                        competition,
                        session.CompetitionStandings,
                        session.ClubFields,
                        clubs,
                        players,
                        preloadedStandings,
                        token);

                    return (Report: report, LoadedPlayers: loadedPlayersArray, LoadedClubs: loadedClubs);
                }, token);

                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;
                if (playerSource is null && loaded.LoadedPlayers is not null)
                    playerSource = loaded.LoadedPlayers;
                if (clubCache is null && loaded.LoadedClubs is not null)
                    clubCache = loaded.LoadedClubs;

                isLoaded = true;
                host.Content = BuildLeagueEfficiencyContent(loaded.Report);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;
                isLoaded = true;
                host.Content = ScreenLayout.Empty(
                    Loc.T("League efficiency unavailable", "Chưa có dữ liệu hiệu suất giải đấu"),
                    UserMessage.For(ex));
            }
            finally
            {
                if (gen == loadGeneration)
                    isLoading = false;
            }
        }
    }

    Control BuildLeagueEfficiencyContent(LeagueEfficiencyReport report)
    {
        if (report.Rows.Count == 0)
        {
            return ScreenLayout.Empty(
                Loc.T("No league efficiency data", "Không có dữ liệu hiệu suất giải đấu"),
                Loc.T("Wage & squad efficiency requires a single-stage league with live standings.", "Bảng hiệu suất lương chỉ hỗ trợ giải vô địch 1 giai đoạn có bảng xếp hạng."));
        }

        var inv = CultureInfo.InvariantCulture;
        string wageBenchmark = CurrencySetting.Format(100_000);
        var summaryBar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = UiTokens.SpaceXs,
            LineSpacing = UiTokens.SpaceXs,
            Margin = new Thickness(0, 0, 0, UiTokens.SpaceSm),
        };
        summaryBar.Children.Add(UiKit.MetaPill(Loc.T($"{report.Rows.Count} teams", $"{report.Rows.Count} đội")));

        if (report.MostEfficient is { PointsPer100kWage: { } bestEff } me)
        {
            summaryBar.Children.Add(UiKit.MetaPill(
                Loc.T($"Best Value: {me.ClubName} ({bestEff.ToString("0.00", inv)} pts / {wageBenchmark})",
                      $"Hiệu quả nhất: {me.ClubName} ({bestEff.ToString("0.00", inv)} đ / {wageBenchmark})"),
                highlight: true));
        }

        if (report.BestOverperformer is { WageRankDelta: { } overDelta } bo)
        {
            summaryBar.Children.Add(UiKit.MetaPill(
                Loc.T($"Top Overperformer: {bo.ClubName} (+{overDelta} vs wage)",
                      $"Vượt kỳ vọng: {bo.ClubName} (+{overDelta} bậc)"),
                highlight: true));
        }

        if (report.BiggestUnderperformer is { WageRankDelta: { } underDelta } bu)
        {
            summaryBar.Children.Add(UiKit.MetaPill(
                Loc.T($"Underperformer: {bu.ClubName} ({underDelta} vs wage)",
                      $"Dưới kỳ vọng: {bu.ClubName} ({underDelta} bậc)")));
        }

        var displayRows = report.Rows.Select(r =>
        {
            string gdText = r.GoalDifference > 0 ? $"+{r.GoalDifference}" : r.GoalDifference.ToString(inv);
            string wageText = r.WageUsed is { } w ? CurrencySetting.Format(w) : "—";
            string wageRankText = r.WageRank is { } wr ? $"#{wr}" : "—";
            string deltaText = r.WageRankDelta switch
            {
                > 0 and var d => $"+{d}",
                < 0 and var d => d.ToString(inv),
                0 => "0",
                _ => "—",
            };
            string pts100k = r.PointsPer100kWage is { } p100 ? p100.ToString("0.00", inv) : "—";
            string effRank = r.EfficiencyRank is { } er ? $"#{er}" : "—";
            string top11 = r.Top11AverageCa is { } t11 ? t11.ToString("0.0", inv) : "—";
            string avgCa = r.SquadAverageCa is { } avg ? avg.ToString("0.0", inv) : "—";
            string facilities = r.TrainingFacilities is { } tr && r.YouthFacilities is { } yf
                ? $"{tr}/{yf}"
                : r.TrainingFacilities is { } trOnly
                    ? $"{trOnly}/—"
                    : r.YouthFacilities is { } yfOnly
                        ? $"—/{yfOnly}"
                        : "—";

            var (vText, vBg, vBorder, vFg) = r.Verdict switch
            {
                LeagueEfficiencyVerdict.Overperformer => (Loc.T("Overperformer", "Vượt kỳ vọng"), "#064E3B", "#10B981", "#6EE7B7"),
                LeagueEfficiencyVerdict.Underperformer => (Loc.T("Underperformer", "Dưới kỳ vọng"), "#3A1822", "#7F1D1D", "#FCA5A5"),
                LeagueEfficiencyVerdict.Balanced => (Loc.T("On Par", "Đúng kỳ vọng"), "#1E293B", "#334155", "#CBD5E1"),
                _ => (Loc.T("No Wage", "Thiếu lương"), "#191D2B", "#282F45", "#94A3B8"),
            };

            var tipParts = new List<string>();
            if (r.CostPerPoint is { } cpp)
                tipParts.Add(Loc.T($"Cost per point: {CurrencySetting.Format((long)Math.Round(cpp))}/wk",
                    $"Chi phí mỗi điểm: {CurrencySetting.Format((long)Math.Round(cpp))}/tuần"));
            if (r.WageBudget is { } wb)
                tipParts.Add(Loc.T($"Wage budget: {CurrencySetting.Format(wb)}/wk",
                    $"Quỹ lương: {CurrencySetting.Format(wb)}/tuần"));
            if (r.TransferBudgetRemaining is { } tb)
                tipParts.Add(Loc.T($"Transfer budget: {CurrencySetting.Format(tb)}",
                    $"Quỹ chuyển nhượng: {CurrencySetting.Format(tb)}"));
            string? tip = tipParts.Count > 0 ? string.Join(" · ", tipParts) : null;

            return new EfficiencyGridRow(
                r,
                r.LeagueRank.ToString(inv),
                r.ClubName,
                r.Points.ToString(inv),
                gdText,
                wageText,
                wageRankText,
                deltaText,
                pts100k,
                effRank,
                top11,
                avgCa,
                facilities,
                vText,
                vBg,
                vBorder,
                vFg,
                tip);
        }).ToList();

        var grid = ToolGrid.Create();
        grid.SelectionMode = DataGridSelectionMode.Single;
        grid.Height = Math.Clamp(displayRows.Count * 29 + 36, 240, 620);

        string colPos = Loc.T("Pos", "Hạng");
        string colClub = Loc.T("Club", "CLB");
        string colPts = Loc.T("Pts", "Điểm");
        string colGd = Loc.T("GD", "HS");
        string colWage = Loc.T("Wage/wk", "Lương/tuần");
        string colWageRank = Loc.T("Wage #", "Hạng lương");
        string colDelta = Loc.T("Δ Rank", "Chênh bậc");
        string colEff = Loc.T("Pts/100k", "Đ/100k");
        string colEffRank = Loc.T("Eff #", "Hạng HQ");
        string colTop11 = Loc.T("Top 11 CA", "CA Top 11");
        string colAvgCa = Loc.T("Avg CA", "CA TB");
        string colFac = Loc.T("Tr/Yth", "HL/Trẻ");
        string colVerdict = Loc.T("Verdict", "Đánh giá");

        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colPos, r => r.PosText, 46, Loc.T("Current league standing", "Thứ hạng giải hiện tại")));
        grid.Columns.Add(ToolGrid.StarText<EfficiencyGridRow>(colClub, r => r.ClubName, 1.5, 130, Loc.T("Club (double-click to open)", "CLB (nhấp đúp để mở)"), "#F1F5F9", bold: true));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colPts, r => r.PtsText, 48, Loc.T("League points", "Điểm số")));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colGd, r => r.GdText, 50, Loc.T("Goal difference", "Hiệu số bàn thắng bại")));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colWage, r => r.WageText, 102, Loc.T("Weekly wage bill used", "Tổng quỹ lương tuần đang dùng"), r => r.WageTooltip));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colWageRank, r => r.WageRankText, 64, Loc.T("Rank by wage expenditure (1 = highest spender)", "Xếp hạng quỹ lương (1 = chi cao nhất)")));

        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header(colDelta, Loc.T("Wage Rank minus League Rank (+ = overperforming wage bill)", "Hạng lương trừ Hạng giải (+ = đá vượt quỹ lương)"), HorizontalAlignment.Right),
            Width = new DataGridLength(68),
            CellTemplate = new FuncDataTemplate<EfficiencyGridRow>((row, _) =>
            {
                string color = row.Row.WageRankDelta switch
                {
                    > 0 => "#4ADE80",
                    < 0 => "#F87171",
                    0 => "#CBD5E1",
                    _ => "#64748B",
                };
                return new TextBlock
                {
                    Text = row.DeltaText,
                    Foreground = UiKit.Brush(color),
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 6, 0),
                };
            }),
        });

        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colEff, r => r.PtsPer100kText, 74, Loc.T($"Points earned per {wageBenchmark} weekly wage", $"Số điểm giành được trên mỗi {wageBenchmark} lương/tuần"), r => r.WageTooltip));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colEffRank, r => r.EffRankText, 56, Loc.T("Moneyball efficiency rank (1 = most points per wage)", "Thứ hạng hiệu suất Moneyball (1 = hiệu quả nhất)")));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colTop11, r => r.Top11CaText, 74, Loc.T("Average Current Ability of the club's top 11 players", "CA trung bình của 11 cầu thủ mạnh nhất")));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colAvgCa, r => r.AvgCaText, 62, Loc.T("Average Current Ability across loaded squad", "CA trung bình toàn đội")));
        grid.Columns.Add(ToolGrid.Number<EfficiencyGridRow>(colFac, r => r.FacilitiesText, 64, Loc.T("Training / Youth Facilities (0–20)", "Cơ sở tập luyện / Đào tạo trẻ (0–20)")));

        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header(colVerdict, Loc.T("Wage efficiency verdict", "Nhận định hiệu suất"), HorizontalAlignment.Center),
            Width = new DataGridLength(118),
            CellTemplate = new FuncDataTemplate<EfficiencyGridRow>((row, _) => new Border
            {
                Background = UiKit.Brush(row.VerdictBg),
                BorderBrush = UiKit.Brush(row.VerdictBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = row.VerdictText,
                    FontSize = UiTokens.FontCaption,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = UiKit.Brush(row.VerdictFg),
                    TextWrapping = TextWrapping.NoWrap,
                },
            }),
        });

        ToolGrid.EnableSort(grid, new Dictionary<string, Func<EfficiencyGridRow, IComparable?>>
        {
            [colPos] = r => r.Row.LeagueRank,
            [colClub] = r => r.ClubName.ToLowerInvariant(),
            [colPts] = r => r.Row.Points,
            [colGd] = r => r.Row.GoalDifference,
            [colWage] = r => r.Row.WageUsed,
            [colWageRank] = r => r.Row.WageRank,
            [colDelta] = r => r.Row.WageRankDelta,
            [colEff] = r => r.Row.PointsPerWageUnit,
            [colEffRank] = r => r.Row.EfficiencyRank,
            [colTop11] = r => r.Row.Top11AverageCa,
            [colAvgCa] = r => r.Row.SquadAverageCa,
            [colFac] = r => r.Row.TrainingFacilities,
            [colVerdict] = r => (int)r.Row.Verdict,
        });

        grid.DoubleTapped += async (_, e) =>
        {
            if (UiKit.OnRow(e) && grid.SelectedItem is EfficiencyGridRow row && row.Row.ClubAddress != 0)
                await ((IScreenHost)this).OpenClubAsync(row.Row.ClubAddress);
        };
        grid.AddHandler(InputElement.KeyDownEvent, async (_, e) =>
        {
            if (e.Key == Key.Enter && grid.SelectedItem is EfficiencyGridRow row && row.Row.ClubAddress != 0)
            {
                e.Handled = true;
                await ((IScreenHost)this).OpenClubAsync(row.Row.ClubAddress);
            }
        }, RoutingStrategies.Tunnel);

        ToolGrid.SetItems(grid, displayRows);

        var body = new StackPanel
        {
            Spacing = UiTokens.SpaceXs,
            Margin = new Thickness(UiTokens.SpaceSm),
            Children = { summaryBar, grid },
        };

        return UiKit.Card("Wage & Squad Efficiency (Moneyball)", body);
    }
}
