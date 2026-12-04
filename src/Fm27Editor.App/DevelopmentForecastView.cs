using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

/// <summary>Development page: CA/PA headroom, development-related values and the Potential Scout projection to PA. No game forecast.</summary>
public sealed partial class MainWindow
{
    /// <summary>Role attributes now and in the Potential Scout projection; null when PA is unknown.</summary>
    internal static IReadOnlyList<(PlayerAttribute Attribute, int Now, int Projected)>? ProjectedRoleAttributes(PlayerRecord player, RoleDefinition role)
    {
        if (player.PotentialAbility is < 1 or > 200 || player.PotentialAbility < player.CurrentAbility) return null;
        var projected = TacticalScout.ProjectPlayer(player);
        return role.Primary.Concat(role.Secondary).Distinct().Select(a => (a, player.Attribute(a), projected.Attribute(a))).ToArray();
    }

    Control DevelopmentForecastPanel(PlayerRecord player, PlayerDraft draft)
    {
        var positions = Enum.GetValues<PlayerPosition>();
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.OrderByDescending(player.Position).First(), MinWidth = 200, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        var role = new ComboBox { MinWidth = 240, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        role.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleDefinition>((r, _) => new TextBlock { Text = r is null ? "" : $"{WonderkidRoleGuide.Name(r)} · {r.Code}" });
        ScreenLayout.ScoutPicker(position);
        var body = new ContentControl();
        string Name(PlayerAttribute a) => Loc.S(PlayerChangeLabels.Words(a.ToString()));
        int lastRevision = -1;
        CancellationTokenSource? ledgerCts = null;

        void CancelLedgerScan()
        {
            ledgerCts?.Cancel();
            ledgerCts = null;
        }

        void Render()
        {
            lastRevision = draft.Revision;
            var snapshot = draft.PreviewPlayer();
            bool paKnown = snapshot.PotentialAbility is >= 1 and <= 200 && snapshot.PotentialAbility >= snapshot.CurrentAbility;
            int rca = draft.RecommendedAbility();

            var summary = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            void Line(string label, string value, string tone)
            {
                bool unknown = value == Loc.T("Unknown", "Chưa rõ");
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = UiTokens.SpaceSm };
                var name = new TextBlock { Text = label, FontSize = UiTokens.FontControl, Foreground = UiKit.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(name, label); row.Children.Add(name);
                var text = new TextBlock { Text = value, FontSize = unknown ? UiTokens.FontControl : UiTokens.FontTitle, FontWeight = unknown ? FontWeight.Normal : FontWeight.Bold, Foreground = unknown ? UiKit.TextMuted : UiKit.Brush(tone), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(text, 1); row.Children.Add(text);
                summary.Children.Add(row);
            }
            Line(Loc.T("Current CA (game)", "CA hiện tại (game)"), snapshot.CurrentAbility.ToString(Inv), "#38BDF8");
            Line(Loc.T("Max PA (game)", "PA tối đa (game)"), paKnown ? snapshot.PotentialAbility.ToString(Inv) : Loc.T("Unknown", "Chưa rõ"), "#C084FC");
            Line(Loc.T("RCA (estimate)", "RCA (ước tính)"), rca.ToString(Inv), "#4ADE80");
            Line(Loc.T("Room to grow", "Còn lên được"), paKnown ? $"+{snapshot.PotentialAbility - snapshot.CurrentAbility}" : Loc.T("Unknown", "Chưa rõ"), "#4ADE80");
            Line(Loc.T("Age", "Tuổi"), snapshot.Age is { } age ? $"{age}" : Loc.T("Unknown", "Chưa rõ"), "#E2E8F0");
            if (paKnown)
            {
                summary.Children.Add(new ProgressBar { Minimum = 0, Maximum = snapshot.PotentialAbility, Value = snapshot.CurrentAbility, Height = 10, Foreground = UiKit.Brush("#38BDF8") });
                summary.Children.Add(ScoutText(Loc.T($"At {100.0 * snapshot.CurrentAbility / Math.Max(1, (int)snapshot.PotentialAbility):0}% of PA ceiling.", $"Đã đạt {100.0 * snapshot.CurrentAbility / Math.Max(1, (int)snapshot.PotentialAbility):0}% mức trần PA.")));
            }

            var factors = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            void Factor(string label, int? value, bool lowerIsBetter = false)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,56,40"), ColumnSpacing = UiTokens.SpaceSm };
                var name = new TextBlock { Text = label, FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(name, label); row.Children.Add(name);
                bool known = value is >= 1 and <= 20;
                int shownTone = known ? lowerIsBetter ? 21 - value!.Value : value!.Value : 0;
                var bar = new ProgressBar { Minimum = 0, Maximum = 20, Value = known ? value!.Value : 0, Height = 8, MinWidth = 0, Foreground = known ? RatingFill(shownTone) : UiKit.BorderSubtle, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, 1); row.Children.Add(bar);
                var text = new TextBlock { Text = known ? $"{value}/20" : "—", FontSize = UiTokens.FontBody, FontWeight = FontWeight.SemiBold, Foreground = known ? RatingColor(shownTone) : UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(text, 2); row.Children.Add(text);
                factors.Children.Add(row);
            }
            Factor(Loc.S("Professionalism"), snapshot.PersonalityValue(PersonalityAttribute.Professionalism));
            Factor(Loc.S("Ambition"), snapshot.PersonalityValue(PersonalityAttribute.Ambition));
            Factor(Name(PlayerAttribute.Determination), snapshot.Attribute(PlayerAttribute.Determination));
            Factor(Name(PlayerAttribute.NaturalFitness), snapshot.Attribute(PlayerAttribute.NaturalFitness));
            Factor(Name(PlayerAttribute.InjuryProneness) + Loc.T(" (lower is better)", " (càng thấp càng tốt)"), snapshot.Attribute(PlayerAttribute.InjuryProneness), lowerIsBetter: true);
            factors.Children.Add(ScoutText(Loc.T("Attributes usually linked to development; the tool doesn't weigh how much each one matters.", "Các chỉ số thường ảnh hưởng tới phát triển; tool không tính chỉ số nào nặng ký hơn.")));

            var compare = new StackPanel { Spacing = UiTokens.SpaceXs, Margin = new Thickness(UiTokens.SpaceMd) };
            if (role.SelectedItem is not RoleDefinition r) compare.Children.Add(ScoutText(Loc.T("No roles for this position yet.", "Vị trí này chưa có vai trò.")));
            else if (ProjectedRoleAttributes(snapshot, r) is not { } rows) compare.Children.Add(ScreenLayout.Empty(Loc.T("Can't project yet", "Chưa dự đoán được"), Loc.T("PA is unknown or below CA, so no fixed ceiling can be inferred.", "PA chưa rõ hoặc thấp hơn CA nên không suy ra được mức trần.")));
            else
            {
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,70,70,70") };
                foreach (var (title, column) in new[] { (Loc.T("Attribute", "Chỉ số"), 0), (Loc.T("Now", "Hiện tại"), 1), (Loc.T("Projected*", "Dự kiến*"), 2), (Loc.T("Change", "Thay đổi"), 3) })
                { var t = new TextBlock { Text = title, FontSize = UiTokens.FontBody, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextMuted, HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center }; Grid.SetColumn(t, column); header.Children.Add(t); }
                compare.Children.Add(header);
                foreach (var (attribute, now, projected) in rows.OrderByDescending(x => x.Projected - x.Now).ThenByDescending(x => x.Now))
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,70,70,70"), MinHeight = 26 };
                    row.Children.Add(new TextBlock { Text = Name(attribute) + (r.Primary.Contains(attribute) ? "" : " ·"), FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
                    Control Cell(string text, IBrush brush, int column) { var c = new TextBlock { Text = text, FontSize = UiTokens.FontControl, FontWeight = FontWeight.SemiBold, Foreground = brush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(c, column); return c; }
                    row.Children.Add(Cell(now.ToString(Inv), RatingColor(now), 1));
                    row.Children.Add(Cell(projected.ToString(Inv), RatingColor(projected), 2));
                    row.Children.Add(Cell(projected > now ? $"+{projected - now}" : projected < now ? $"{projected - now}" : "—", UiKit.Brush(projected > now ? "#4ADE80" : projected < now ? "#F87171" : "#94A3B8"), 3));
                    compare.Children.Add(row);
                }
                compare.Children.Add(ScoutText(Loc.T("* Projected: Potential Scout raises the profile evenly until RCA ≈ PA. This isn't the game's forecast and the player may not get there.", "* Dự kiến: Soi tiềm năng nâng đều các chỉ số tới khi RCA ≈ PA. Đây không phải dự báo của game, cầu thủ chưa chắc đạt được.")));
            }

            var right = new StackPanel { Spacing = UiTokens.SpaceMd, Children = {
                ConceptUi.Card(Loc.T("Development tools", "Công cụ phát triển"), new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd), Children = {
                    ScoutText(Loc.T("Make Wonderkid builds role-based attributes/preferred moves and puts them in the draft.", "Tạo thần đồng tạo chỉ số/thói quen theo vai trò rồi đưa vào bản nháp.")),
                    OpenButton(Loc.T("Open Make Wonderkid", "Mở Tạo thần đồng"), "Make Wonderkid"), OpenButton(Loc.T("Open Potential Scout", "Mở Soi tiềm năng"), "Potential Scout") } }) } };

            var ledgerHost = new ContentControl();
            void RenderLedger(PlayerRecord currentPlayer, bool useCurrentPlayerDirectly = false)
            {
                CancelLedgerScan();
                var scanCts = new CancellationTokenSource();
                ledgerCts = scanCts;

                var targetForLedger = useCurrentPlayerDirectly || draft.Count == 0 ? currentPlayer : snapshot;
                ledgerHost.Content = BuildDevelopmentLedgerCard(
                    targetForLedger,
                    (PlayerPosition)position.SelectedItem!,
                    () =>
                    {
                        var liveTarget = CaptureLivePlayerForSnapshot(player, snapshot, out var liveDate);
                        string? saveKey = CurrentSaveLedgerKey();
                        if (string.IsNullOrWhiteSpace(saveKey) || liveTarget.Id is not > 0 || liveDate is null)
                        {
                            status.Text = Loc.T("Unable to save development snapshot without an active save and player ID.", "Không thể lưu mốc phát triển khi chưa có file save hoặc ID cầu thủ hợp lệ.");
                            return;
                        }
                        PlayerDevelopmentLedger.Shared.RecordPlayer(saveKey, liveDate.Value, liveTarget, manual: true);
                        _ = PlayerDevelopmentLedger.Shared.SaveAsync();
                        status.Text = Loc.T($"Saved development snapshot ({DateSetting.Format(liveDate.Value)} · CA {liveTarget.CurrentAbility}).", $"Đã lưu mốc phát triển ({DateSetting.Format(liveDate.Value)} · CA {liveTarget.CurrentAbility}).");
                        RenderLedger(liveTarget, useCurrentPlayerDirectly: true);
                    },
                    scanCts);
            }
            RenderLedger(player);

            body.Content = new StackPanel { Spacing = UiTokens.SpaceMd, Children = {
                new ConceptDashboard { Children = {
                    new StackPanel { Spacing = UiTokens.SpaceMd, Children = { ConceptUi.Card(Loc.T("Development outlook", "Đánh giá phát triển"), summary), ConceptUi.Card(Loc.T("What affects it", "Yếu tố ảnh hưởng"), factors) } },
                    ConceptUi.Card(Loc.T("Attributes by role", "So sánh chỉ số theo vai trò"), compare), right } },
                ledgerHost,
                new Border { Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(UiTokens.SpaceSm), Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm),
                    Child = new TextBlock { Text = Loc.T("Note: figures come from current data and PA; this page doesn't change game data and isn't a development history.", "Lưu ý: số liệu dựa trên dữ liệu hiện tại và PA; trang này không sửa gì trong game và không phải lịch sử phát triển."), FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap } } } };
        }
        Button OpenButton(string text, string key)
        {
            var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs) };
            b.Click += (_, _) => NavigatePlayerSection(key);
            return b;
        }
        bool updatingPickers = false;
        void Roles()
        {
            var roles = TacticalScout.RolesFor((PlayerPosition)position.SelectedItem!).ToArray();
            role.ItemsSource = roles;
            role.SelectedItem = roles.FirstOrDefault();
        }
        position.SelectionChanged += (_, _) =>
        {
            if (updatingPickers) return;
            updatingPickers = true;
            try { Roles(); }
            finally { updatingPickers = false; }
            Render();
        };
        role.SelectionChanged += (_, _) => { if (!updatingPickers) Render(); };
        var root = new StackPanel { Spacing = UiTokens.SpaceSm, Children = { new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Children = { ScoutField(Loc.T("Position", "Vị trí"), position), ScoutField(Loc.T("Role", "Vai trò"), role) } }, body } };
        void RefreshIfStale()
        {
            if (lastRevision != draft.Revision) Render();
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => { if (root.IsEffectivelyVisible) RefreshIfStale(); };
        root.AttachedToVisualTree += (_, _) => { timer.Start(); RefreshIfStale(); };
        root.DetachedFromVisualTree += (_, _) => { timer.Stop(); CancelLedgerScan(); };
        root.PropertyChanged += (_, e) => { if (e.Property == Visual.IsVisibleProperty && root.IsEffectivelyVisible) RefreshIfStale(); };
        root.EffectiveViewportChanged += (_, _) => { if (root.IsEffectivelyVisible) RefreshIfStale(); };
        updatingPickers = true;
        try { Roles(); }
        finally { updatingPickers = false; }
        Render();
        return root;
    }

    PlayerRecord CaptureLivePlayerForSnapshot(PlayerRecord original, PlayerRecord fallbackSnapshot, out DateOnly? gameDate)
    {
        gameDate = null;
        if (backend.State.Status == ConnectionStatus.Connected && !backend.SaveChanged)
        {
            try
            {
                gameDate = backend.Session.ReadGameDate() ?? backend.GameDate;
                if (backend.Session.Players.Reload(original.Address) is { } live)
                {
                    live.GameDate = gameDate ?? original.GameDate;
                    return live;
                }
            }
            catch { }
        }
        gameDate ??= fallbackSnapshot.GameDate ?? original.GameDate ?? DateOnly.FromDateTime(DateTime.Today);
        return fallbackSnapshot;
    }

    static Control CreatePeerPercentileChip(PlayerTrajectory trajectory, PlayerRecord activePlayer, PlayerPosition selectedPosition)
    {
        if (trajectory.PeerPercentile is { } pct)
        {
            int topPct = Math.Clamp((int)Math.Ceiling(100.0 - pct), 1, 100);
            int? age = activePlayer.Age ?? (trajectory.History.Count > 0 ? trajectory.History[^1].Age : null);
            string scopeText = trajectory.PeerScope switch
            {
                PeerCohortScope.AgeAndPosition when age is not null => Loc.T($"Age {age}±1 · {WonderkidRoleGuide.PositionName(selectedPosition)} ({trajectory.PeerCount:N0})", $"Tuổi {age}±1 · {WonderkidRoleGuide.PositionName(selectedPosition)} ({trajectory.PeerCount:N0})"),
                PeerCohortScope.AgeOnly when age is not null => Loc.T($"Age {age}±1 ({trajectory.PeerCount:N0})", $"Tuổi {age}±1 ({trajectory.PeerCount:N0})"),
                _ => Loc.T($"All players ({trajectory.PeerCount:N0})", $"Toàn bộ cầu thủ ({trajectory.PeerCount:N0})"),
            };
            string pctTone = pct >= 85 ? "#4ADE80" : pct >= 60 ? "#38BDF8" : pct >= 35 ? "#FACC15" : "#94A3B8";
            string pctBg = pct >= 85 ? "#0D2A1C" : pct >= 60 ? "#0A2340" : pct >= 35 ? "#181611" : "#110C1E";
            string pctBorder = pct >= 85 ? "#1F5A37" : pct >= 60 ? "#1C4F7A" : pct >= 35 ? "#3B341B" : "#332643";
            string pctLabel = pct >= 50
                ? Loc.T($"CA-by-Age: Top {topPct}% ({pct:0}%ile) · {scopeText}", $"CA theo tuổi: Top {topPct}% ({pct:0}%) · {scopeText}")
                : Loc.T($"CA-by-Age: {pct:0}%ile · {scopeText}", $"CA theo tuổi: {pct:0}% · {scopeText}");
            string? avgTip = trajectory.PeerAverageCa is { } avgCa
                ? Loc.T($"Cohort average CA: {avgCa:0.0}", $"CA trung bình nhóm tuổi: {avgCa:0.0}")
                : null;
            return LedgerChip(pctLabel, pctTone, pctBg, pctBorder, avgTip);
        }

        return LedgerChip(
            Loc.T("CA-by-Age: Load save for peer cohort", "CA theo tuổi: Tải save để so sánh nhóm tuổi"),
            "#94A3B8", "#110C1E", "#332643");
    }

    Control BuildDevelopmentLedgerCard(
        PlayerRecord activePlayer,
        PlayerPosition selectedPosition,
        Action onSnapshotNow,
        CancellationTokenSource? externalCts = null)
    {
        string saveKey = CurrentSaveLedgerKey() ?? "";
        var peerPool = ScoutPlayers();
        var trajectory = PlayerDevelopmentLedger.Shared.ComputeTrajectory(
            saveKey,
            activePlayer,
            peerPool: null,
            targetPosition: selectedPosition);
        var history = trajectory.History;

        var ledgerBody = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd) };

        // Status chips: CA-by-age cohort percentile (async when peerPool is populated), CA velocity, and breakout/stagnation indicator
        var chips = new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceXs };
        Control pctChip = peerPool.Count > 0
            ? LedgerChip(
                Loc.T("CA-by-Age: Calculating…", "CA theo tuổi: Đang tính…"),
                "#94A3B8", "#110C1E", "#332643")
            : CreatePeerPercentileChip(trajectory, activePlayer, selectedPosition);
        chips.Children.Add(pctChip);

        if (trajectory.VelocityPer90Days is { } v90 && trajectory.VelocityPerYear is { } vYear)
        {
            string sign90 = v90 > 0 ? "+" : "";
            string signYr = vYear > 0 ? "+" : "";
            string vTone = v90 >= 3.0 ? "#4ADE80" : v90 > 0 ? "#38BDF8" : v90 < 0 ? "#F87171" : "#94A3B8";
            string vBg = v90 >= 3.0 ? "#0D2A1C" : v90 > 0 ? "#0A2340" : v90 < 0 ? "#2A1215" : "#110C1E";
            string vBorder = v90 >= 3.0 ? "#1F5A37" : v90 > 0 ? "#1C4F7A" : v90 < 0 ? "#7F1D1D" : "#332643";
            chips.Children.Add(LedgerChip(
                Loc.T($"Velocity: {sign90}{v90:0.1} CA/90d ({signYr}{vYear:0.1}/yr)", $"Tốc độ: {sign90}{v90:0.1} CA/90 ngày ({signYr}{vYear:0.1}/năm)"),
                vTone, vBg, vBorder,
                Loc.T($"Measured across {trajectory.ElapsedDays} in-game days", $"Đo qua {trajectory.ElapsedDays} ngày trong game")));
        }
        else
        {
            chips.Children.Add(LedgerChip(
                Loc.T("Velocity: —", "Tốc độ: —"),
                "#94A3B8", "#110C1E", "#332643"));
        }

        var (statusLabel, sFg, sBg, sBorder, sTip) = trajectory.Status switch
        {
            DevelopmentStatus.Breakout => (Loc.T("Breakout", "Bứt phá"), "#4ADE80", "#0D2A1C", "#1F5A37", Loc.T("Rapid CA growth (>= +3 CA at >= +3 CA per 90 days).", "CA tăng nhanh (>= +3 CA với tốc độ >= +3 CA / 90 ngày).")),
            DevelopmentStatus.Stagnating => (Loc.T("Stagnating", "Chững lại"), "#F87171", "#2A1215", "#7F1D1D", Loc.T(">= 90 days elapsed without CA gain despite >= 15 PA headroom (age <= 24).", ">= 90 ngày không tăng CA dù còn >= 15 khoảng trống PA (tuổi <= 24).")),
            DevelopmentStatus.Steady => (Loc.T("Steady", "Ổn định"), "#38BDF8", "#0A2340", "#1C4F7A", Loc.T("Consistent CA progression over tracked dates.", "CA tiến triển ổn định qua các mốc đã lưu.")),
            DevelopmentStatus.Peaked => (Loc.T("Near ceiling", "Gần chạm trần"), "#C084FC", "#24123A", "#4D2D73", Loc.T("CA is flat near PA ceiling or veteran age.", "CA giữ ổn định gần trần PA hoặc ở độ tuổi chín.")),
            DevelopmentStatus.Declining => (Loc.T("Declining", "Suy giảm"), "#F59E0B", "#261B0D", "#78350F", Loc.T("CA decreased compared to the first recorded snapshot.", "CA giảm so với mốc ghi nhận đầu tiên.")),
            _ => (history.Count == 1 ? Loc.T("Baseline saved", "Đã lưu mốc đầu") : Loc.T("No snapshots yet", "Chưa có mốc lưu"), "#94A3B8", "#110C1E", "#332643", Loc.T("Needs at least 2 dates to compute trajectory.", "Cần ít nhất 2 mốc ngày để tính quỹ đạo.")),
        };
        chips.Children.Add(LedgerChip(statusLabel, sFg, sBg, sBorder, sTip));
        ledgerBody.Children.Add(chips);

        if (history.Count >= 2)
        {
            ledgerBody.Children.Add(BuildLedgerSparkline(history, activePlayer.PotentialAbility));
        }
        else
        {
            ledgerBody.Children.Add(new Border
            {
                Background = UiKit.SurfaceAlt,
                BorderBrush = UiKit.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(UiTokens.SpaceSm),
                Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm),
                Child = new TextBlock
                {
                    Text = Loc.T("Continue in FM and reload or click Snapshot Now to track CA progression over seasons.", "Tiếp tục chơi trong FM rồi tải lại hoặc bấm Lưu mốc ngay để theo dõi tiến trình CA qua các mùa."),
                    FontSize = UiTokens.FontBody,
                    Foreground = UiKit.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                },
            });
        }

        if (history.Count > 0)
        {
            var tableHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("1.4*,0.7*,0.7*,0.7*,0.8*"), Margin = new Thickness(UiTokens.SpaceXs, 0) };
            foreach (var (colTitle, colIdx) in new[]
            {
                (Loc.T("Date", "Ngày"), 0),
                (Loc.T("Age", "Tuổi"), 1),
                ("CA", 2),
                ("PA", 3),
                (Loc.T("Delta", "Chênh"), 4),
            })
            {
                var hText = new TextBlock
                {
                    Text = colTitle,
                    FontSize = UiTokens.FontCaption,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = UiKit.TextMuted,
                    HorizontalAlignment = colIdx == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                };
                Grid.SetColumn(hText, colIdx);
                tableHeader.Children.Add(hText);
            }
            ledgerBody.Children.Add(tableHeader);

            var rowsStack = new StackPanel { Spacing = 2 };
            for (int i = history.Count - 1; i >= 0; i--)
            {
                var item = history[i];
                int? delta = i == 0 ? null : item.CurrentAbility - history[i - 1].CurrentAbility;
                string deltaText = delta is null ? "—" : delta > 0 ? $"+{delta}" : delta < 0 ? delta.Value.ToString(Inv) : "0";
                IBrush deltaBrush = delta is null or 0 ? UiKit.TextMuted : delta > 0 ? UiKit.Brush("#4ADE80") : UiKit.Brush("#F87171");

                var rowGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("1.4*,0.7*,0.7*,0.7*,0.8*"), MinHeight = 24 };
                string dateLabel = DateSetting.Format(item.GameDate) + (item.IsManual ? " · ★" : "");
                var dateText = new TextBlock { Text = dateLabel, FontSize = UiTokens.FontBody, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
                if (item.IsManual) ToolTip.SetTip(dateText, Loc.T("Manual snapshot", "Mốc lưu thủ công"));
                rowGrid.Children.Add(dateText);

                void AddNum(string val, IBrush fg, int col, FontWeight? weight = null)
                {
                    var tb = new TextBlock
                    {
                        Text = val,
                        FontSize = UiTokens.FontBody,
                        FontWeight = weight ?? FontWeight.Normal,
                        Foreground = fg,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    Grid.SetColumn(tb, col);
                    rowGrid.Children.Add(tb);
                }
                AddNum(item.Age?.ToString(Inv) ?? "—", UiKit.TextSecondary, 1);
                AddNum(item.CurrentAbility.ToString(Inv), UiKit.Brush("#38BDF8"), 2, FontWeight.SemiBold);
                AddNum(item.PotentialAbility is >= 1 and <= 200 ? item.PotentialAbility.ToString(Inv) : "—", UiKit.Brush("#C084FC"), 3);
                AddNum(deltaText, deltaBrush, 4, FontWeight.SemiBold);

                rowsStack.Children.Add(new Border
                {
                    Background = (history.Count - 1 - i) % 2 == 1 ? UiKit.SurfaceZebra : Brushes.Transparent,
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(UiTokens.SpaceXs, 2),
                    Child = rowGrid,
                });
            }

            Control tableContent = history.Count > 6
                ? new ScrollViewer { MaxHeight = 180, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = rowsStack }
                : rowsStack;
            ledgerBody.Children.Add(tableContent);
        }

        var snapshotButton = new Button
        {
            Content = Loc.T("Snapshot Now", "Lưu mốc ngay"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(UiTokens.SpaceMd, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        snapshotButton.Click += (_, _) => onSnapshotNow();

        var customTitle = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = Loc.T("Development Ledger & CA-by-Age", "Nhật ký phát triển & CA theo tuổi"),
                    FontSize = UiTokens.FontSection,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = UiKit.TextPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                UiKit.InfoBadge(Loc.T(
                    "Automatically records CA/PA snapshots when loading a save. Compares CA against peers within ±1 year in a similar role.",
                    "Tự động lưu mốc CA/PA mỗi khi tải save. So sánh CA với nhóm cầu thủ cùng độ tuổi (±1) ở vai trò tương đương.")),
            },
        };

        var card = UiKit.Card(
            Loc.T("Development Ledger & CA-by-Age", "Nhật ký phát triển & CA theo tuổi"),
            ledgerBody,
            customTitle: customTitle,
            rightHeader: snapshotButton);

        if (peerPool.Count > 0)
        {
            var cts = externalCts ?? new CancellationTokenSource();
            var token = cts.Token;
            card.DetachedFromVisualTree += (_, _) => cts.Cancel();
            _ = Task.Run<PlayerTrajectory?>(() =>
            {
                if (token.IsCancellationRequested) return null;
                return PlayerDevelopmentLedger.Shared.ComputeTrajectory(
                    saveKey,
                    activePlayer,
                    peerPool,
                    targetPosition: selectedPosition);
            }, token).ContinueWith(task =>
            {
                if (task.IsCanceled || task.IsFaulted || token.IsCancellationRequested) return;
                if (task.Result is not { } fullTrajectory) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (token.IsCancellationRequested) return;
                    var updatedChip = CreatePeerPercentileChip(fullTrajectory, activePlayer, selectedPosition);
                    int idx = chips.Children.IndexOf(pctChip);
                    if (idx >= 0)
                        chips.Children[idx] = updatedChip;
                    pctChip = updatedChip;
                });
            }, TaskScheduler.Default);
        }

        return card;
    }

    static Control LedgerChip(string text, string fgHex, string bgHex, string borderHex, string? tip = null)
    {
        var pill = new Border
        {
            Background = UiKit.Brush(bgHex),
            BorderBrush = UiKit.Brush(borderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(UiTokens.SpaceXs),
            Padding = new Thickness(UiTokens.SpaceSm, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = UiTokens.FontBody,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiKit.Brush(fgHex),
            },
        };
        if (!string.IsNullOrWhiteSpace(tip))
            ToolTip.SetTip(pill, tip);
        return pill;
    }

    static Control BuildLedgerSparkline(IReadOnlyList<DevelopmentSnapshot> history, short currentPa)
    {
        const double chartHeight = 120;
        const double padL = 34, padR = 14, padT = 14, padB = 22;

        var canvas = new Canvas
        {
            Height = chartHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ClipToBounds = true,
        };

        void Draw(double totalWidth)
        {
            canvas.Children.Clear();
            double width = totalWidth > 80 ? totalWidth : 440;
            double plotW = Math.Max(20, width - padL - padR);
            double plotH = Math.Max(20, chartHeight - padT - padB);

            int minCa = history.Min(s => (int)s.CurrentAbility);
            int maxCa = history.Max(s => (int)s.CurrentAbility);
            int yMin = Math.Max(1, minCa - 3);
            int yMax = Math.Min(200, Math.Max(yMin + 6, maxCa + 3));
            double ySpan = Math.Max(1, yMax - yMin);

            double MapY(double ca) => padT + plotH * (1.0 - (ca - yMin) / ySpan);

            int yMid = (int)Math.Round((yMin + yMax) / 2.0);
            foreach (int tick in new[] { yMax, yMid, yMin })
            {
                double gy = MapY(tick);
                canvas.Children.Add(new Line
                {
                    StartPoint = new Point(padL, gy),
                    EndPoint = new Point(padL + plotW, gy),
                    Stroke = UiKit.BorderSubtle,
                    StrokeThickness = 1,
                    StrokeDashArray = new AvaloniaList<double> { 3, 3 },
                });
                var yLabel = new TextBlock
                {
                    Text = tick.ToString(Inv),
                    FontSize = UiTokens.FontCaption,
                    Foreground = UiKit.TextMuted,
                    Width = 28,
                    TextAlignment = TextAlignment.Right,
                };
                Canvas.SetLeft(yLabel, 0);
                Canvas.SetTop(yLabel, gy - 8);
                canvas.Children.Add(yLabel);
            }

            if (currentPa is >= 1 and <= 200 && currentPa >= yMin && currentPa <= yMax)
            {
                double paY = MapY(currentPa);
                canvas.Children.Add(new Line
                {
                    StartPoint = new Point(padL, paY),
                    EndPoint = new Point(padL + plotW, paY),
                    Stroke = UiKit.Brush("#C084FC"),
                    StrokeThickness = 1,
                    StrokeDashArray = new AvaloniaList<double> { 5, 3 },
                });
            }

            long firstDay = history[0].GameDate.DayNumber;
            long daySpan = history[^1].GameDate.DayNumber - firstDay;
            var points = new List<Point>(history.Count);
            for (int i = 0; i < history.Count; i++)
            {
                var snap = history[i];
                double x = daySpan > 0
                    ? padL + plotW * (snap.GameDate.DayNumber - firstDay) / (double)daySpan
                    : padL + plotW * i / Math.Max(1, history.Count - 1);
                double y = MapY(snap.CurrentAbility);
                points.Add(new Point(x, y));
            }

            canvas.Children.Add(new Polyline
            {
                Points = points,
                Stroke = UiKit.Brush("#38BDF8"),
                StrokeThickness = 2.5,
                StrokeJoin = PenLineJoin.Round,
                StrokeLineCap = PenLineCap.Round,
            });

            for (int i = 0; i < history.Count; i++)
            {
                var snap = history[i];
                var pt = points[i];
                var dot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = UiKit.Brush(snap.IsManual ? "#C084FC" : "#4ADE80"),
                    Stroke = UiKit.Surface,
                    StrokeThickness = 1.5,
                };
                string tip = $"{DateSetting.Format(snap.GameDate)} · CA {snap.CurrentAbility} / PA {snap.PotentialAbility}"
                    + (snap.Age is { } age ? $" · {Loc.T($"Age {age}", $"Tuổi {age}")}" : "")
                    + (snap.IsManual ? $" ({Loc.T("Manual", "Thủ công")})" : "");
                ToolTip.SetTip(dot, tip);
                Canvas.SetLeft(dot, pt.X - 4);
                Canvas.SetTop(dot, pt.Y - 4);
                canvas.Children.Add(dot);
            }

            var startLabel = new TextBlock
            {
                Text = DateSetting.Format(history[0].GameDate),
                FontSize = UiTokens.FontCaption,
                Foreground = UiKit.TextMuted,
            };
            Canvas.SetLeft(startLabel, padL);
            Canvas.SetTop(startLabel, chartHeight - 18);
            canvas.Children.Add(startLabel);

            var endLabel = new TextBlock
            {
                Text = DateSetting.Format(history[^1].GameDate),
                FontSize = UiTokens.FontCaption,
                Foreground = UiKit.TextMuted,
                Width = 90,
                TextAlignment = TextAlignment.Right,
            };
            Canvas.SetLeft(endLabel, Math.Max(padL + 60, width - padR - 90));
            Canvas.SetTop(endLabel, chartHeight - 18);
            canvas.Children.Add(endLabel);
        }

        Draw(440);
        canvas.SizeChanged += (_, e) => Draw(e.NewSize.Width);

        return new Border
        {
            Background = UiKit.SurfaceAlt,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(UiTokens.SpaceSm),
            Padding = new Thickness(UiTokens.SpaceSm, UiTokens.SpaceXs),
            Child = canvas,
        };
    }
}
