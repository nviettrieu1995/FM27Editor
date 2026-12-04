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

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record MedicalStyleOption(TacticalStyle Style, string Label)
    {
        public override string ToString() => Label;
    }

    sealed class MedicalPlayerRow
    {
        public required PlayerMedicalSummary Summary { get; init; }
        public required string Name { get; init; }
        public required string Position { get; init; }
        public required string ConditionText { get; init; }
        public required string SharpnessText { get; init; }
        public required string JadednessText { get; init; }
        public required string MoraleText { get; init; }
        public required string RiskLabel { get; init; }
        public required string RiskFg { get; init; }
        public required string RiskBg { get; init; }
        public required string RiskBorder { get; init; }
        public required string RiskTooltip { get; init; }
        public required string StatusText { get; init; }
        public required string StatusFg { get; init; }
        public required string CoverText { get; init; }
        public int RiskOrder => (int)Summary.RiskTier;
    }

    sealed class MedicalTimelineRow
    {
        public required PlayerMedicalSummary Summary { get; init; }
        public required string Name { get; init; }
        public required string Position { get; init; }
        public required string TypeLabel { get; init; }
        public required string DetailText { get; init; }
        public required string StartText { get; init; }
        public required string ReturnText { get; init; }
        public required string RemainingText { get; init; }
        public required string CoverText { get; init; }
        public int SortDays => Summary.DaysUntilReturn ?? (Summary.BanMatchesRemaining is { } m ? m * 7 : int.MaxValue);
    }

    sealed class MedicalCoverRow
    {
        public required ReserveCoverOption Option { get; init; }
        public required string Name { get; init; }
        public required string AgeText { get; init; }
        public required string PositionText { get; init; }
        public required string RoleText { get; init; }
        public required string RoleScoreText { get; init; }
        public required string ConditionText { get; init; }
        public required string SharpnessText { get; init; }
        public required string CoverScoreText { get; init; }
        public required string CoveringForText { get; init; }
    }

    Control BuildClubMedicalView(ClubEntry club, IReadOnlyList<PlayerRecord> firstTeam, IReadOnlyList<PlayerRecord> reservePool)
    {
        var inv = CultureInfo.InvariantCulture;
        var root = new StackPanel
        {
            Spacing = UiTokens.SpaceMd,
            Margin = new Thickness(UiTokens.SpaceSm, 0, 0, UiTokens.SpaceLg),
        };

        if (firstTeam.Count == 0 && reservePool.Count == 0)
        {
            root.Children.Add(ScreenLayout.Empty(
                Loc.T("No squad players", "Không có cầu thủ"),
                Loc.T("No players were found in this club's first team or reserves.", "Không tìm thấy cầu thủ nào ở đội một hoặc đội dự bị.")));
            return root;
        }

        // Top KPIs & tactical style selector
        var kpiStrip = new WrapPanel { Orientation = Orientation.Horizontal };
        var styleOptions = new MedicalStyleOption[]
        {
            new(TacticalStyle.Balanced, Loc.T("Style: Balanced", "Lối chơi: Cân bằng")),
            new(TacticalStyle.Possession, Loc.T("Style: Possession", "Lối chơi: Kiểm soát bóng")),
            new(TacticalStyle.HighPress, Loc.T("Style: High Press", "Lối chơi: Pressing tầm cao")),
            new(TacticalStyle.CounterAttack, Loc.T("Style: Counter-Attack", "Lối chơi: Phản công")),
        };
        var styleCombo = new ComboBox
        {
            ItemsSource = styleOptions,
            SelectedIndex = 0,
            MinWidth = 190,
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            FontSize = UiTokens.FontControl,
        };
        var statusNote = new TextBlock
        {
            Text = Loc.T("Reading player condition, sharpness, injuries & bans…", "Đang đọc thể lực, độ sắc bén, chấn thương và thẻ phạt…"),
            FontSize = UiTokens.FontCaption,
            Foreground = UiKit.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var headerRow = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(UiTokens.SpaceSm, UiTokens.SpaceSm, UiTokens.SpaceSm, UiTokens.SpaceXs),
            Children =
            {
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceMd, UiTokens.SpaceXs), Child = styleCombo },
                new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, UiTokens.SpaceXs), Child = statusNote },
            },
        };
        var kpiContainer = new StackPanel
        {
            Spacing = UiTokens.SpaceXs,
            Children =
            {
                headerRow,
                new Border { Margin = new Thickness(UiTokens.SpaceSm, 0, UiTokens.SpaceSm, UiTokens.SpaceSm), Child = kpiStrip },
            },
        };
        root.Children.Add(UiKit.Card("Medical & Match-Readiness Summary", kpiContainer));

        // 1. First-Team Readiness Grid
        var teamGrid = ToolGrid.Create();
        teamGrid.SelectionMode = DataGridSelectionMode.Single;
        teamGrid.Columns.Add(ToolGrid.StarText<MedicalPlayerRow>("Name", r => r.Name, 1.35, 118, "Player name (double-click to open)", "#F1F5F9", bold: true));
        teamGrid.Columns.Add(ToolGrid.Number<MedicalPlayerRow>("Pos", r => r.Position, 54, "Primary natural position"));
        teamGrid.Columns.Add(ToolGrid.Number<MedicalPlayerRow>("Cond %", r => r.ConditionText, 66, "Condition percentage (0–10000 scaled to %)"));
        teamGrid.Columns.Add(ToolGrid.Number<MedicalPlayerRow>("Sharp %", r => r.SharpnessText, 68, "Match sharpness percentage (0–10000 scaled to %)"));
        teamGrid.Columns.Add(ToolGrid.Number<MedicalPlayerRow>("Jade", r => r.JadednessText, 56, "Raw Jadedness scalar"));
        teamGrid.Columns.Add(ToolGrid.Number<MedicalPlayerRow>("Mor", r => r.MoraleText, 48, "Morale (1–20)"));
        teamGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("Fatigue Risk", "Fatigue & injury risk from Jadedness + Injury Proneness + low Natural Fitness"),
            Width = new DataGridLength(98),
            CellTemplate = new FuncDataTemplate<MedicalPlayerRow>((row, _) =>
            {
                var badge = new Border
                {
                    Background = UiKit.Brush(row.RiskBg),
                    BorderBrush = UiKit.Brush(row.RiskBorder),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(6, 1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = row.RiskLabel,
                        FontSize = UiTokens.FontCaption,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = UiKit.Brush(row.RiskFg),
                        TextWrapping = TextWrapping.NoWrap,
                    },
                };
                ToolTip.SetTip(badge, row.RiskTooltip);
                return badge;
            }),
        });
        teamGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("Availability / Return", "Injury, suspension, or readiness status", HorizontalAlignment.Left),
            Width = new DataGridLength(1.6, DataGridLengthUnitType.Star),
            MinWidth = 150,
            CellTemplate = new FuncDataTemplate<MedicalPlayerRow>((row, _) =>
            {
                var tb = new TextBlock
                {
                    Text = row.StatusText,
                    Foreground = UiKit.Brush(row.StatusFg),
                    FontSize = UiTokens.FontBody,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(4, 0),
                };
                ToolTip.SetTip(tb, row.StatusText);
                return tb;
            }),
        });
        teamGrid.Columns.Add(ToolGrid.StarText<MedicalPlayerRow>("U21 Cover", r => r.CoverText, 1.15, 110, "Sharpest ready-to-play cover from U21/reserves", "#93C5FD"));

        ToolGrid.EnableSort(teamGrid, new Dictionary<string, Func<MedicalPlayerRow, IComparable?>>
        {
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Pos"] = r => r.Position,
            ["Cond %"] = r => r.Summary.ConditionPct,
            ["Sharp %"] = r => r.Summary.SharpnessPct,
            ["Jade"] = r => r.Summary.Jadedness,
            ["Mor"] = r => r.Summary.Morale,
            ["Fatigue Risk"] = r => r.RiskOrder,
            ["Availability / Return"] = r => r.StatusText.ToLowerInvariant(),
            ["U21 Cover"] = r => r.CoverText.ToLowerInvariant(),
        });
        AttachDoubleClickOpen(teamGrid, item => (item as MedicalPlayerRow)?.Summary.Player);

        root.Children.Add(UiKit.Card(
            Loc.T("First Team Readiness & Fatigue Monitor", "Mức sẵn sàng & Rủi ro quá tải đội một"),
            new Border { Padding = new Thickness(UiTokens.SpaceSm), Child = teamGrid }));

        // 2. Injury & Ban Timeline Grid
        var timelineGrid = ToolGrid.Create();
        timelineGrid.SelectionMode = DataGridSelectionMode.Single;
        timelineGrid.Columns.Add(ToolGrid.StarText<MedicalTimelineRow>("Name", r => r.Name, 1.2, 110, "Player name (double-click to open)", "#F1F5F9", bold: true));
        timelineGrid.Columns.Add(ToolGrid.Number<MedicalTimelineRow>("Pos", r => r.Position, 52, "Position"));
        timelineGrid.Columns.Add(ToolGrid.Number<MedicalTimelineRow>("Type", r => r.TypeLabel, 82, "Injury or Ban"));
        timelineGrid.Columns.Add(ToolGrid.StarText<MedicalTimelineRow>("Detail", r => r.DetailText, 1.5, 130, "Injury diagnosis or ban reason"));
        timelineGrid.Columns.Add(ToolGrid.Number<MedicalTimelineRow>("Start", r => r.StartText, 92, "Start date"));
        timelineGrid.Columns.Add(ToolGrid.Number<MedicalTimelineRow>("Est. Return", r => r.ReturnText, 96, "Estimated return date"));
        timelineGrid.Columns.Add(ToolGrid.Number<MedicalTimelineRow>("Remaining", r => r.RemainingText, 96, "Days or matches remaining"));
        timelineGrid.Columns.Add(ToolGrid.StarText<MedicalTimelineRow>("Suggested Cover", r => r.CoverText, 1.2, 110, "Top ready U21/reserve replacement", "#93C5FD"));

        ToolGrid.EnableSort(timelineGrid, new Dictionary<string, Func<MedicalTimelineRow, IComparable?>>
        {
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Pos"] = r => r.Position,
            ["Type"] = r => r.TypeLabel,
            ["Start"] = r => r.StartText,
            ["Est. Return"] = r => r.ReturnText,
            ["Remaining"] = r => r.SortDays,
        });
        AttachDoubleClickOpen(timelineGrid, item => (item as MedicalTimelineRow)?.Summary.Player);

        var timelineCard = UiKit.Card(
            Loc.T("Injury & Suspension Timeline", "Lộ trình chấn thương & Treo giò"),
            new Border { Padding = new Thickness(UiTokens.SpaceSm), Child = timelineGrid });

        // 3. Sharpest Ready U21 / Reserve Cover Grid
        var coverGrid = ToolGrid.Create();
        coverGrid.SelectionMode = DataGridSelectionMode.Single;
        coverGrid.Columns.Add(ToolGrid.StarText<MedicalCoverRow>("Name", r => r.Name, 1.3, 114, "Reserve / U21 player (double-click to open)", "#F1F5F9", bold: true));
        coverGrid.Columns.Add(ToolGrid.Number<MedicalCoverRow>("Age", r => r.AgeText, 48, "Age"));
        coverGrid.Columns.Add(ToolGrid.Number<MedicalCoverRow>("Pos", r => r.PositionText, 52, "Primary position"));
        coverGrid.Columns.Add(ToolGrid.StarText<MedicalCoverRow>("Best Role", r => r.RoleText, 1.0, 90, "Best tactical role via TacticalScout", "#C4B5FD"));
        coverGrid.Columns.Add(ToolGrid.Number<MedicalCoverRow>("Role", r => r.RoleScoreText, 58, "TacticalScout role fit score (0–100)"));
        coverGrid.Columns.Add(ToolGrid.Number<MedicalCoverRow>("Cond %", r => r.ConditionText, 64, "Condition %"));
        coverGrid.Columns.Add(ToolGrid.Number<MedicalCoverRow>("Sharp %", r => r.SharpnessText, 66, "Match sharpness %"));
        coverGrid.Columns.Add(ToolGrid.Number<MedicalCoverRow>("Cover", r => r.CoverScoreText, 62, "Combined cover score (65% Role Fit + 35% Readiness)"));
        coverGrid.Columns.Add(ToolGrid.StarText<MedicalCoverRow>("Covers For", r => r.CoveringForText, 1.25, 110, "Unavailable or high-risk first-team players in this position"));

        ToolGrid.EnableSort(coverGrid, new Dictionary<string, Func<MedicalCoverRow, IComparable?>>
        {
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Age"] = r => r.Option.Player.Age,
            ["Pos"] = r => r.PositionText,
            ["Best Role"] = r => r.RoleText,
            ["Role"] = r => r.Option.RoleFitScore,
            ["Cond %"] = r => r.Option.ConditionPct,
            ["Sharp %"] = r => r.Option.SharpnessPct,
            ["Cover"] = r => r.Option.CoverScore,
            ["Covers For"] = r => r.CoveringForText.ToLowerInvariant(),
        });
        AttachDoubleClickOpen(coverGrid, item => (item as MedicalCoverRow)?.Option.Player);

        var coverCard = UiKit.Card(
            Loc.T("Sharpest Ready U21 / Reserve Cover", "Phương án thay thế sẵn sàng nhất từ U21 / Dự bị"),
            new Border { Padding = new Thickness(UiTokens.SpaceSm), Child = coverGrid });

        root.Children.Add(timelineCard);
        root.Children.Add(coverCard);

        // Mutable cached readouts populated asynchronously
        DateOnly? gameDate = null;
        Dictionary<ulong, IReadOnlyDictionary<PlayerField, long>> fieldsMap = [];
        Dictionary<ulong, IReadOnlyList<PlayerInjury>> injuriesMap = [];
        Dictionary<ulong, IReadOnlyList<PlayerBan>> bansMap = [];

        void RenderReport()
        {
            var style = (styleCombo.SelectedItem as MedicalStyleOption)?.Style ?? TacticalStyle.Balanced;
            var report = ClubMedicalAnalyzer.Analyze(
                firstTeam,
                reservePool,
                fieldsMap,
                injuriesMap,
                bansMap,
                gameDate,
                style);

            kpiStrip.Children.Clear();
            kpiStrip.Children.Add(UiKit.MetaPill(Loc.T($"Available: {report.AvailableCount}/{report.FirstTeamCount}", $"Sẵn sàng: {report.AvailableCount}/{report.FirstTeamCount}"), highlight: report.AvailableCount == report.FirstTeamCount));
            kpiStrip.Children.Add(CreateMedicalBadge(
                Loc.T($"Injured: {report.InjuredCount}", $"Chấn thương: {report.InjuredCount}"),
                report.InjuredCount > 0 ? "#F87171" : "#34D399",
                report.InjuredCount > 0 ? "#3A1822" : "#102B24",
                report.InjuredCount > 0 ? "#7F1D1D" : "#065F46"));
            kpiStrip.Children.Add(CreateMedicalBadge(
                Loc.T($"Suspended: {report.SuspendedCount}", $"Treo giò: {report.SuspendedCount}"),
                report.SuspendedCount > 0 ? "#FBBF24" : "#34D399",
                report.SuspendedCount > 0 ? "#332512" : "#102B24",
                report.SuspendedCount > 0 ? "#78350F" : "#065F46"));
            kpiStrip.Children.Add(CreateMedicalBadge(
                Loc.T($"High Fatigue Risk: {report.HighRiskCount}", $"Nguy cơ quá tải cao: {report.HighRiskCount}"),
                report.HighRiskCount > 0 ? "#FB923C" : "#34D399",
                report.HighRiskCount > 0 ? "#381F12" : "#102B24",
                report.HighRiskCount > 0 ? "#9A3412" : "#065F46"));
            if (report.AverageConditionPct is { } avgCond)
                kpiStrip.Children.Add(UiKit.MetaPill(Loc.T($"Avg Cond: {avgCond.ToString("0.0", inv)}%", $"TB Thể lực: {avgCond.ToString("0.0", inv)}%")));
            if (report.AverageSharpnessPct is { } avgSharp)
                kpiStrip.Children.Add(UiKit.MetaPill(Loc.T($"Avg Sharp: {avgSharp.ToString("0.0", inv)}%", $"TB Cảm giác bóng: {avgSharp.ToString("0.0", inv)}%")));
            kpiStrip.Children.Add(UiKit.MetaPill(Loc.T($"Ready U21 Cover: {report.ReserveCoverPool.Count}", $"U21 sẵn sàng: {report.ReserveCoverPool.Count}")));

            // 1. First-Team rows
            var teamRows = report.FirstTeam.Select(s =>
            {
                var (riskLabel, riskFg, riskBg, riskBr) = s.RiskTier switch
                {
                    MedicalRiskTier.Critical => (Loc.T("Critical", "Nguy cấp"), "#F87171", "#3A1822", "#7F1D1D"),
                    MedicalRiskTier.High => (Loc.T("High", "Cao"), "#FB923C", "#381F12", "#9A3412"),
                    MedicalRiskTier.Moderate => (Loc.T("Moderate", "Trung bình"), "#FBBF24", "#332512", "#78350F"),
                    _ => (Loc.T("Low", "Thấp"), "#34D399", "#102B24", "#065F46"),
                };

                string statusText;
                string statusFg;
                if (s.IsInjured || s.IsBanned)
                {
                    var parts = new List<string>();
                    foreach (var inj in s.Injuries)
                    {
                        string ret = inj.EstimatedReturnDate is { } d ? DateSetting.Format(d) : Loc.T("Unknown", "Chưa rõ");
                        string rem = inj.DaysRemaining is { } dr ? Loc.T($" ({dr}d)", $" ({dr}n)") : "";
                        parts.Add($"{inj.Name} · {ret}{rem}");
                    }
                    foreach (var ban in s.Bans)
                    {
                        if (ban.IsMatchBan && ban.MatchesRemaining is { } m)
                            parts.Add(Loc.T($"Ban: {m} match(es) left", $"Treo giò: còn {m} trận"));
                        else if (ban.BanEndDate is { } bd)
                            parts.Add(Loc.T($"Ban until {DateSetting.Format(bd)}", $"Cấm đến {DateSetting.Format(bd)}"));
                        else
                            parts.Add(Loc.T("Suspended", "Đang bị treo giò"));
                    }
                    statusText = string.Join(" | ", parts);
                    statusFg = s.IsInjured ? "#F87171" : "#FBBF24";
                }
                else if (s.RiskTier >= MedicalRiskTier.High)
                {
                    statusText = Loc.T("Available (Rest advised)", "Sẵn sàng (Nên xoay tua)");
                    statusFg = "#FB923C";
                }
                else
                {
                    statusText = Loc.T("Available", "Sẵn sàng");
                    statusFg = "#34D399";
                }

                string coverText = s.SuggestedCover.Count > 0
                    ? $"{s.SuggestedCover[0].Player.DisplayName} ({s.SuggestedCover[0].BestRole.Code} · {s.SuggestedCover[0].CoverScore.ToString("0.0", inv)})"
                    : "—";

                string riskTip = Loc.T(
                    $"Risk {s.FatigueRiskScore.ToString("0.0", inv)}/100 · Jadedness: {s.Jadedness?.ToString(inv) ?? "?"} · Injury Proneness: {s.InjuryProneness}/20 · Natural Fitness: {s.NaturalFitness}/20",
                    $"Rủi ro {s.FatigueRiskScore.ToString("0.0", inv)}/100 · Quá tải: {s.Jadedness?.ToString(inv) ?? "?"} · Dễ chấn thương: {s.InjuryProneness}/20 · Thể lực tự nhiên: {s.NaturalFitness}/20");

                return new MedicalPlayerRow
                {
                    Summary = s,
                    Name = s.Player.DisplayName,
                    Position = PositionLabels.Short(s.PrimaryPosition),
                    ConditionText = s.ConditionPct is { } c ? $"{c.ToString("0.0", inv)}%" : "—",
                    SharpnessText = s.SharpnessPct is { } sh ? $"{sh.ToString("0.0", inv)}%" : "—",
                    JadednessText = s.Jadedness?.ToString(inv) ?? "—",
                    MoraleText = s.Morale?.ToString(inv) ?? "—",
                    RiskLabel = riskLabel,
                    RiskFg = riskFg,
                    RiskBg = riskBg,
                    RiskBorder = riskBr,
                    RiskTooltip = riskTip,
                    StatusText = statusText,
                    StatusFg = statusFg,
                    CoverText = coverText,
                };
            }).ToList();
            ToolGrid.SetItems(teamGrid, teamRows);

            // 2. Timeline rows (expanded per injury / ban)
            var timelineRows = new List<MedicalTimelineRow>();
            foreach (var s in report.UnavailabilityTimeline)
            {
                string pos = PositionLabels.Short(s.PrimaryPosition);
                string coverText = s.SuggestedCover.Count > 0
                    ? string.Join(", ", s.SuggestedCover.Take(2).Select(c => $"{c.Player.DisplayName} ({c.CoverScore.ToString("0.0", inv)})"))
                    : Loc.T("No ready cover", "Chưa có U21 phù hợp");

                foreach (var inj in s.Injuries)
                {
                    timelineRows.Add(new MedicalTimelineRow
                    {
                        Summary = s,
                        Name = s.Player.DisplayName,
                        Position = pos,
                        TypeLabel = Loc.T("Injury", "Chấn thương"),
                        DetailText = inj.Name,
                        StartText = inj.StartDate is { } sd ? DateSetting.Format(sd) : "—",
                        ReturnText = inj.EstimatedReturnDate is { } rd ? DateSetting.Format(rd) : "—",
                        RemainingText = inj.DaysRemaining is { } rem
                            ? Loc.T($"{rem} days", $"{rem} ngày")
                            : $"{inj.TotalDays}d",
                        CoverText = coverText,
                    });
                }

                foreach (var ban in s.Bans)
                {
                    string reason = BanLabels.ReasonName(ban.Ban.Reason);
                    string scope = BanLabels.ScopeName(ban.Ban.Scope);
                    timelineRows.Add(new MedicalTimelineRow
                    {
                        Summary = s,
                        Name = s.Player.DisplayName,
                        Position = pos,
                        TypeLabel = Loc.T("Ban", "Treo giò"),
                        DetailText = $"{reason} ({scope})",
                        StartText = ban.Ban.Start is { } sd ? DateSetting.Format(sd) : "—",
                        ReturnText = ban.BanEndDate is { } bd ? DateSetting.Format(bd) : "—",
                        RemainingText = ban.IsMatchBan && ban.MatchesRemaining is { } m
                            ? Loc.T($"{m} match(es)", $"{m} trận")
                            : ban.DaysRemaining is { } d ? Loc.T($"{d} days", $"{d} ngày") : "—",
                        CoverText = coverText,
                    });
                }
            }
            ToolGrid.SetItems(timelineGrid, timelineRows);

            // 3. Reserve cover pool rows
            var coverRows = report.ReserveCoverPool.Select(c => new MedicalCoverRow
            {
                Option = c,
                Name = c.Player.DisplayName,
                AgeText = c.Player.Age?.ToString(inv) ?? "—",
                PositionText = PositionLabels.Short(c.CoveredPosition),
                RoleText = c.BestRole.Code,
                RoleScoreText = c.RoleFitScore.ToString("0.0", inv),
                ConditionText = c.ConditionPct is { } cond ? $"{cond.ToString("0.0", inv)}%" : "—",
                SharpnessText = c.SharpnessPct is { } sharp ? $"{sharp.ToString("0.0", inv)}%" : "—",
                CoverScoreText = c.CoverScore.ToString("0.0", inv),
                CoveringForText = c.CoveringForNames.Count > 0 ? string.Join(", ", c.CoveringForNames) : Loc.T("General depth", "Dự phòng chung"),
            }).ToList();
            ToolGrid.SetItems(coverGrid, coverRows);
        }

        styleCombo.SelectionChanged += (_, _) => RenderReport();

        CancellationTokenSource? loadCts = null;
        int loadGeneration = 0;
        bool isDetached = false;
        bool isLoaded = false;
        bool isLoading = false;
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
                _ = LoadMedicalContextAsync();
        };

        RenderReport();
        _ = LoadMedicalContextAsync();

        async Task LoadMedicalContextAsync()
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
                    statusNote.Text = Loc.T(
                        "Offline preview · Connect to FM27 to load live condition, sharpness, injuries, and bans.",
                        "Chế độ xem ngoại tuyến · Kết nối FM27 để đọc thể lực, chấn thương và thẻ phạt trực tiếp.");
                }
                return;
            }

            statusNote.Text = Loc.T("Reading player condition, sharpness, injuries & bans…", "Đang đọc thể lực, độ sắc bén, chấn thương và thẻ phạt…");
            try
            {
                var loaded = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    DateOnly? gd = null;
                    try { gd = session.ReadGameDate(); } catch { }

                    var fMap = new Dictionary<ulong, IReadOnlyDictionary<PlayerField, long>>();
                    var iMap = new Dictionary<ulong, IReadOnlyList<PlayerInjury>>();
                    var bMap = new Dictionary<ulong, IReadOnlyList<PlayerBan>>();

                    foreach (var p in firstTeam.Concat(reservePool).DistinctBy(x => x.Address))
                    {
                        token.ThrowIfCancellationRequested();
                        try { fMap[p.Address] = session.PlayerFields.ReadAll(p); } catch { }
                        try { iMap[p.Address] = session.ReadInjuries(p); } catch { }
                        try { bMap[p.Address] = session.ReadBans(p); } catch { }
                    }

                    return (gd, fMap, iMap, bMap);
                }, token);

                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;

                gameDate = loaded.gd;
                fieldsMap = loaded.fMap;
                injuriesMap = loaded.iMap;
                bansMap = loaded.bMap;

                string dateLabel = gameDate is { } d ? DateSetting.Format(d) : Loc.T("Unknown date", "Chưa rõ ngày");
                statusNote.Text = Loc.T(
                    $"Game date: {dateLabel} · Double-click any player row to open their profile.",
                    $"Ngày trong game: {dateLabel} · Nhấp đúp vào cầu thủ bất kỳ để mở hồ sơ.");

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
                    statusNote.Text = Loc.F("Could not read medical data: {0}", UserMessage.For(ex));
                }
            }
            finally
            {
                if (gen == loadGeneration)
                    isLoading = false;
            }
        }

        return root;

        void AttachDoubleClickOpen(DataGrid dg, Func<object?, PlayerRecord?> pickPlayer)
        {
            dg.DoubleTapped += (_, e) =>
            {
                if (UiKit.OnRow(e) && pickPlayer(dg.SelectedItem) is { } p)
                    OpenPlayerFromSquad(p);
            };
            dg.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.Enter && pickPlayer(dg.SelectedItem) is { } p)
                {
                    OpenPlayerFromSquad(p);
                    e.Handled = true;
                }
            }, RoutingStrategies.Tunnel);
        }
    }

    static Border CreateMedicalBadge(string text, string fgHex, string bgHex, string borderHex) => new()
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
