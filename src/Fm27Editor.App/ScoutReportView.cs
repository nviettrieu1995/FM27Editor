using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

/// <summary>Scouting report: tool role rating, CA ranks among loaded players, role attribute profile, findings and look-alikes.</summary>
public sealed partial class MainWindow
{
    /// <summary>Rank by CA among players at least accomplished (15/20) in the position, the player counted in; ties share the better rank.</summary>
    internal static (int Rank, int Of) CaRank(PlayerRecord player, IEnumerable<PlayerRecord> candidates, PlayerPosition position, Func<PlayerRecord, bool>? also = null)
    {
        var pool = candidates.Where(p => p.Address != player.Address && p.Position(position) >= 15 && (also?.Invoke(p) ?? true)).ToArray();
        return (pool.Count(p => p.CurrentAbility > player.CurrentAbility) + 1, pool.Length + 1);
    }

    internal sealed record RoleFit(PlayerPosition Position, RoleDefinition Role, ScoutRating Rating, PlayerAttribute Weakest, int[] SuggestedTraits);
    sealed record RoleComparisonRow(RoleFit Fit, string RoleLabel, string ScoreText, double ScoreValue, string WeakestText, int WeakestValue, string TraitsText);

    /// <summary>Every role at the positions the player is accomplished in (or the given fallback), best first, with traits that role would add.</summary>
    internal static IReadOnlyList<RoleFit> CompareRoles(PlayerRecord player, TacticalStyle style, PlayerPosition fallback)
    {
        var positions = Enum.GetValues<PlayerPosition>().Where(p => player.Position(p) >= 15).DefaultIfEmpty(fallback).Distinct();
        ulong owned = player.PreferredMoveBits ?? 0;
        return positions.SelectMany(position => TacticalScout.RolesFor(position).Select(role =>
        {
            var rating = TacticalScout.Rate(player, role, position, style);
            var attributes = role.Primary.Concat(role.Secondary).Distinct().ToArray();
            var weakest = attributes.OrderBy(player.Attribute).First();
            ulong suggested = TraitAdvice.Recommended(player, role, position) & ~owned;
            // Traits whose basis overlaps this role's attributes come first, so each role gets its own suggestions.
            int Relevance(int bit) => TraitAdvice.Profiles.TryGetValue(bit, out var profile) ? profile.Basis.Count(attributes.Contains) : 0;
            var traits = Enumerable.Range(0, 64).Where(b => (suggested >> b & 1) != 0 && !TraitAdvice.ConflictsWith(b, owned).Any())
                .OrderByDescending(Relevance).ThenByDescending(b => TraitAdvice.Fit(player, b) ?? 0).Take(3).ToArray();
            return new RoleFit(position, role, rating, weakest, traits);
        })).OrderByDescending(f => f.Rating.Score).ToArray();
    }

    internal static string StyleName(TacticalStyle style) => style switch
    {
        TacticalStyle.Possession => Loc.T("Possession (tiki-taka)", "Kiểm soát bóng (tiki-taka)"), TacticalStyle.HighPress => Loc.T("High press", "Pressing tầm cao"),
        TacticalStyle.CounterAttack => Loc.T("Fast counter", "Phản công nhanh"), _ => Loc.T("Balanced / structured", "Cân bằng / tổ chức"),
    };

    Control ScoutReportPanel(PlayerRecord player, PlayerDraft draft)
    {
        var positions = Enum.GetValues<PlayerPosition>();
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.OrderByDescending(player.Position).First(), MinWidth = 200, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        var role = new ComboBox { MinWidth = 240, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        role.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleDefinition>((r, _) => new TextBlock { Text = r is null ? "" : $"{WonderkidRoleGuide.Name(r)} · {r.Code}" });
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 160, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(style);
        var body = new ContentControl();

        Border Tile(string label, string value, string tone, string? detail = null) => new()
        {
            Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm),
            Child = new StackPanel { Spacing = UiTokens.SpaceXs, Children = {
                new TextBlock { Text = label, FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted },
                value == Loc.T("Unknown", "Chưa rõ")
                    ? new TextBlock { Text = value, FontSize = UiTokens.FontSection, Foreground = UiKit.TextMuted, Margin = new Thickness(0, UiTokens.SpaceXs) }
                    : new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(tone) },
                new TextBlock { Text = detail ?? "", FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted, IsVisible = detail is not null, TextWrapping = TextWrapping.Wrap } } },
        };
        Control Bullets(IEnumerable<string> items, string none, string tone)
        {
            var panel = new StackPanel { Spacing = UiTokens.SpaceXs };
            foreach (var item in items) panel.Children.Add(new TextBlock { Text = "• " + item, FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap });
            if (panel.Children.Count == 0) panel.Children.Add(ScoutText(none));
            return new Border { BorderBrush = UiKit.Brush(tone), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs), Child = panel };
        }
        static string Top(int rank, int of) => of <= 1 ? Loc.T("Unique", "Độc nhất") : rank == 1 ? "#1" : $"Top {Math.Max(1, (int)Math.Ceiling(100.0 * rank / of))}%";

        bool updatingPickers = false;
        void Roles(RoleDefinition? preferred = null)
        {
            var at = (PlayerPosition)position.SelectedItem!;
            var available = TacticalScout.RolesFor(at).ToArray();
            role.ItemsSource = available;
            role.SelectedItem = preferred is not null && available.Contains(preferred)
                ? preferred
                : available.OrderByDescending(x => TacticalScout.Rate(draft.PreviewPlayer(), x, at, (TacticalStyle)style.SelectedItem!).Score).FirstOrDefault();
        }

        void Render()
        {
            if (role.SelectedItem is not RoleDefinition r) { body.Content = ScreenLayout.Empty(Loc.T("No role yet", "Chưa có vai trò"), Loc.T("No roles to rate for this position yet.", "Vị trí này chưa có vai trò để chấm.")); return; }
            var snapshot = draft.PreviewPlayer();
            var at = (PlayerPosition)position.SelectedItem!;
            var rating = TacticalScout.Rate(snapshot, r, at, (TacticalStyle)style.SelectedItem!);
            var pool = ScoutPlayers().Where(p => p.Gender == player.Gender).ToArray();
            var (rank, of) = CaRank(snapshot, pool, at);
            var (ageRank, ageOf) = snapshot.Age is { } age ? CaRank(snapshot, pool, at, p => p.Age == age) : (0, 0);
            bool paKnown = snapshot.PotentialAbility is >= 1 and <= 200 && snapshot.PotentialAbility >= snapshot.CurrentAbility;
            string tone = rating.Score >= 75 ? "#4ADE80" : rating.Score >= 55 ? "#FACC15" : "#F87171";

            var tiles = new AdaptiveColumns { MaximumColumns = 4, MinimumColumnWidth = 190, Gap = UiTokens.SpaceMd, Children = {
                Tile(Loc.T("Role score (estimate)", "Điểm vai trò (ước tính)"), $"{rating.Score:0.0} · {rating.Grade}", tone, Loc.T($"{WonderkidRoleGuide.Name(r)} · familiarity {rating.Familiarity}/20", $"{WonderkidRoleGuide.Name(r)} · độ quen {rating.Familiarity}/20")),
                Tile("CA / PA", paKnown ? $"{snapshot.CurrentAbility} / {snapshot.PotentialAbility}" : $"{snapshot.CurrentAbility} / ?", "#38BDF8",
                    paKnown ? Loc.T($"Room to grow {snapshot.PotentialAbility - snapshot.CurrentAbility} CA", $"Còn lên được {snapshot.PotentialAbility - snapshot.CurrentAbility} CA") : Loc.T("PA ceiling unknown", "Chưa rõ trần PA")),
                Tile(Loc.T($"CA rank · {WonderkidRoleGuide.PositionName(at)}", $"Xếp hạng CA · {WonderkidRoleGuide.PositionName(at)}"), $"#{rank:N0} / {of:N0}", "#C084FC", Top(rank, of) + Loc.T(" in the loaded data", " trong dữ liệu đã tải")),
                Tile(Loc.T("Same age, same position", "Cùng tuổi, cùng vị trí"), ageOf > 0 ? $"#{ageRank:N0} / {ageOf:N0}" : Loc.T("Unknown", "Chưa rõ"), "#C084FC", ageOf > 0 ? Loc.T($"{snapshot.Age} yrs · {Top(ageRank, ageOf)}", $"{snapshot.Age} tuổi · {Top(ageRank, ageOf)}") : null) } };

            var profile = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var attribute in r.Primary.Concat(r.Secondary).Distinct().OrderByDescending(snapshot.Attribute))
            {
                int value = snapshot.Attribute(attribute);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,64,30"), ColumnSpacing = UiTokens.SpaceSm };
                row.Children.Add(new TextBlock { Text = Loc.Attribute(PlayerChangeLabels.Words(attribute.ToString())) + (r.Primary.Contains(attribute) ? "" : " ·"), FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var bar = new ProgressBar { Minimum = 0, Maximum = 20, Value = value, Height = 8, MinWidth = 0, Foreground = RatingFill(value), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, 1); row.Children.Add(bar);
                var number = new TextBlock { Text = value.ToString(Inv), FontSize = UiTokens.FontControl, FontWeight = FontWeight.Bold, Foreground = RatingColor(value), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(number, 2); row.Children.Add(number);
                profile.Children.Add(row);
            }
            profile.Children.Add(ScoutText(Loc.T("The role's key attributes; · marks a secondary one.", "Chỉ số chính của vai trò; dấu · là chỉ số phụ.")));

            string Name(PlayerAttribute a) => Loc.S(PlayerChangeLabels.Words(a.ToString()));
            // Attribute findings use the scout's thresholds (strong from 15, weak below 11); trait and familiarity notes come from its rating.
            var strong = r.Primary.Where(a => snapshot.Attribute(a) >= 15).OrderByDescending(snapshot.Attribute).Select(a => $"{Name(a)} {snapshot.Attribute(a)}")
                .Concat(rating.Reasons.Where(x => x.Contains("(+"))).ToArray();
            var weak = r.Primary.Where(a => snapshot.Attribute(a) < 11).OrderBy(snapshot.Attribute).Select(a => $"{Name(a)} {snapshot.Attribute(a)}")
                .Concat(rating.Familiarity < 15 ? [Loc.T($"Position familiarity {rating.Familiarity}/20 · needs retraining", $"Độ quen vị trí {rating.Familiarity}/20 · cần tập lại")] : [])
                .Concat(rating.Risks.Where(x => x.Contains("(-"))).ToArray();
            var findings = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd), Children = {
                new TextBlock { Text = Loc.T("Strengths", "Điểm mạnh"), FontSize = UiTokens.FontControl, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush("#4ADE80") },
                Bullets(strong, Loc.T("No key attribute is 15 or higher yet.", "Chưa có chỉ số chính nào từ 15 trở lên."), "#4ADE80"),
                new TextBlock { Text = Loc.T("Limitations", "Hạn chế"), FontSize = UiTokens.FontControl, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush("#FACC15") },
                Bullets(weak, Loc.T("No key attribute below 11.", "Không có chỉ số chính nào dưới 11."), "#FACC15"),
                ScoutText(Loc.T("Assessment from the Squad Builder scoring rules, not the game's scout report.", "Nhận định theo cách chấm của Xếp đội hình, không phải báo cáo trinh sát của game.")) } };

            var valueFacts = ScreenLayout.Facts(new[] {
                (Loc.T("Asking price · game units", "Giá chào bán · đơn vị trong game"), snapshot.DisplayAskingPrice is { } price ? price.ToString("N0", Loc.FormatCulture) : Loc.T("Unknown", "Chưa rõ")),
                (Loc.T("Wage/week · game units", "Lương/tuần · đơn vị trong game"), snapshot.Contract is { } contract ? contract.Wage.ToString("N0", Loc.FormatCulture) : Loc.T("Unknown", "Chưa rõ")),
                (Loc.T("Contract until", "Hợp đồng đến"), snapshot.Contract?.Expires is { } expires ? Fm27Editor.Core.Settings.DateSetting.Format(expires) : Loc.T("Unknown", "Chưa rõ")) });

            var similar = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var match in TacticalScout.Comparisons(snapshot, pool, r, at))
            {
                var link = UiKit.MetaLinkButton(match.Player.DisplayName, highlight: true);
                link.HorizontalAlignment = HorizontalAlignment.Left;
                var target = match.Player; link.Click += (_, _) => PickPlayer(target);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = UiTokens.SpaceMd };
                row.Children.Add(new StackPanel { Spacing = 1, Children = { link, new TextBlock { Text = $"{match.Player.PositionSummary} · CA {match.Player.CurrentAbility} · {match.Player.ClubName}", FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis } } });
                var percent = new TextBlock { Text = $"{match.Similarity:0}%", FontSize = UiTokens.FontSection, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#4ADE80"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(percent, 1); row.Children.Add(percent);
                similar.Children.Add(row);
            }
            if (similar.Children.Count == 0) similar.Children.Add(ScoutText(Loc.T("No players in the same position (familiarity ≥ 15) in the loaded data.", "Dữ liệu đã tải chưa có ai cùng vị trí (độ quen từ 15).")));
            else similar.Children.Add(ScoutText(Loc.T("Similarity = the shape of the role's attributes, not their size.", "Độ giống = hình dáng bộ chỉ số theo vai trò, không tính độ lớn.")));

            // Style fit: the attributes each style demands, and the role score when playing that style.
            var styles = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var option in Enum.GetValues<TacticalStyle>().Select(st => (Style: st, Demand: TacticalScout.Demands(st).Average(snapshot.Attribute) * 5, Role: TacticalScout.Rate(snapshot, r, at, st).Score))
                .OrderByDescending(o => o.Demand))
            {
                var label = new TextBlock { Text = StyleName(option.Style), FontSize = UiTokens.FontBody, FontWeight = option.Style == (TacticalStyle)style.SelectedItem! ? FontWeight.SemiBold : FontWeight.Normal, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = option.Demand, Height = 8, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UiKit.Brush(option.Demand >= 75 ? "#4ADE80" : option.Demand >= 55 ? "#FACC15" : "#F87171") };
                var numbers = new TextBlock { Text = Loc.T($"{option.Demand:0}% · role {option.Role:0}", $"{option.Demand:0}% · vai trò {option.Role:0}"), FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,70,Auto"), ColumnSpacing = UiTokens.SpaceMd, Children = { label } };
                Grid.SetColumn(bar, 1); line.Children.Add(bar); Grid.SetColumn(numbers, 2); line.Children.Add(numbers);
                var pickStyle = new Button { Content = line, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(UiTokens.SpaceXs), MinHeight = 0 };
                ToolTip.SetTip(pickStyle, Loc.T("Demands: ", "Đòi hỏi: ") + string.Join(", ", TacticalScout.Demands(option.Style).Select(a => $"{AttributeLabel(a)} {snapshot.Attribute(a)}")));
                var chosenStyle = option.Style; pickStyle.Click += (_, _) => style.SelectedItem = chosenStyle;
                styles.Children.Add(pickStyle);
            }
            styles.Children.Add(ScoutText(Loc.T("% = average of the attributes the style demands; hover to see them. The tool can't read the tactic used in the save yet.", "% = trung bình các chỉ số mà lối đá đòi hỏi; rê chuột để xem. Tool chưa đọc được chiến thuật đang dùng trong save.")));
            var right = new StackPanel { Spacing = UiTokens.SpaceMd, Children = { ConceptUi.Card(Loc.T("Style fit", "Hợp lối đá"), styles), ConceptUi.Card(Loc.T("Value & Contract", "Giá trị & Hợp đồng"), valueFacts), ConceptUi.Card(Loc.T("Similar players", "Cầu thủ tương đồng"), similar) } };
            var columns = new ConceptDashboard { Children = { ConceptUi.Card(Loc.T("Ability profile by role", "Năng lực theo vai trò"), profile), ConceptUi.Card(Loc.T("Scouting verdict", "Nhận định trinh sát"), findings), right } };

            var fits = CompareRoles(snapshot, (TacticalStyle)style.SelectedItem!, at);
            var roleRows = fits.Select((fitRow, index) =>
            {
                int weakValue = snapshot.Attribute(fitRow.Weakest);
                string label = $"{(index == 0 ? "★ " : "")}{WonderkidRoleGuide.Name(fitRow.Role)} · {fitRow.Role.Code} — {WonderkidRoleGuide.PositionName(fitRow.Position)}";
                string traits = fitRow.SuggestedTraits.Length == 0
                    ? Loc.T("Nothing to add", "Không cần thêm")
                    : string.Join(" · ", fitRow.SuggestedTraits.Select(PreferredMovesLabels.Display));
                return new RoleComparisonRow(fitRow, label, $"{fitRow.Rating.Score:0.0} {fitRow.Rating.Grade}", fitRow.Rating.Score, $"{AttributeLabel(fitRow.Weakest)} {weakValue}", weakValue, traits);
            }).ToArray();

            string colRole = Loc.T("Role · position", "Vai trò · vị trí");
            string colScore = Loc.T("Score", "Điểm");
            string colWeak = Loc.T("Weakest attribute", "Điểm yếu nhất");
            string colTraits = Loc.T("Preferred moves to add", "Thói quen nên học");
            var rolesGrid = ToolGrid.Create();
            rolesGrid.SelectionMode = DataGridSelectionMode.Single;
            rolesGrid.Height = Math.Clamp(34 + roleRows.Length * 28, 120, 340);
            rolesGrid.Columns.Add(ToolGrid.StarText<RoleComparisonRow>(colRole, row => row.RoleLabel, 2.2, 180, Loc.T("Role and playable position", "Vai trò và vị trí đá được"), foreground: "#F8FAFC", bold: true));
            rolesGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = ToolGrid.Header(colScore, Loc.T("Estimated role fit score and grade", "Điểm và hạng ước tính độ hợp vai trò"), HorizontalAlignment.Right),
                Width = new DataGridLength(84),
                CellTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleComparisonRow>((row, _) => new TextBlock
                {
                    Text = row?.ScoreText ?? "",
                    FontSize = UiTokens.FontControl,
                    FontWeight = FontWeight.Bold,
                    Foreground = UiKit.Brush(row is null ? "#94A3B8" : row.ScoreValue >= 75 ? "#4ADE80" : row.ScoreValue >= 55 ? "#FACC15" : "#F87171"),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(0, 0, UiTokens.SpaceXs, 0),
                }),
            });
            rolesGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = ToolGrid.Header(colWeak, Loc.T("Lowest attribute required by the role", "Chỉ số thấp nhất trong yêu cầu của vai trò"), HorizontalAlignment.Left),
                Width = new DataGridLength(1.2, DataGridLengthUnitType.Star),
                MinWidth = 110,
                CellTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleComparisonRow>((row, _) => new TextBlock
                {
                    Text = row?.WeakestText ?? "",
                    FontSize = UiTokens.FontBody,
                    Foreground = row is null ? UiKit.TextMuted : RatingColor(row.WeakestValue),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(UiTokens.SpaceXs, 0),
                }),
            });
            rolesGrid.Columns.Add(ToolGrid.StarText<RoleComparisonRow>(colTraits, row => row.TraitsText, 2.4, 150, Loc.T("Suggested preferred moves to add for this role", "Thói quen gợi ý nên học thêm cho vai trò này")));
            ToolGrid.EnableSort<RoleComparisonRow>(rolesGrid, new Dictionary<string, Func<RoleComparisonRow, IComparable?>>
            {
                [colRole] = row => row.RoleLabel,
                [colScore] = row => row.ScoreValue,
                [colWeak] = row => row.WeakestValue,
                [colTraits] = row => row.TraitsText,
            });
            bool syncingGrid = true;
            rolesGrid.ItemsSource = roleRows;
            rolesGrid.SelectedItem = roleRows.FirstOrDefault(x => x.Fit.Role == r && x.Fit.Position == at);
            syncingGrid = false;
            rolesGrid.SelectionChanged += (_, _) =>
            {
                if (syncingGrid || rolesGrid.SelectedItem is not RoleComparisonRow picked) return;
                if (picked.Fit.Position == at && picked.Fit.Role == r) return;
                updatingPickers = true;
                try
                {
                    if (!Equals(position.SelectedItem, picked.Fit.Position))
                    {
                        position.SelectedItem = picked.Fit.Position;
                        Roles(picked.Fit.Role);
                    }
                    else
                    {
                        role.SelectedItem = picked.Fit.Role;
                    }
                }
                finally { updatingPickers = false; }
                Render();
            };

            var rolesCardBody = new StackPanel
            {
                Spacing = UiTokens.SpaceSm,
                Margin = new Thickness(UiTokens.SpaceSm),
                Children =
                {
                    rolesGrid,
                    ScoutText(Loc.T("★ best role. Click any row to view its report. The score uses all key and secondary attributes of the role, position familiarity and style; suggested moves follow related attributes (the tool's own rule).", "★ là vai trò hợp nhất. Bấm một dòng để xem báo cáo theo vai trò đó. Điểm tính từ toàn bộ chỉ số chính và phụ của vai trò, độ quen vị trí và lối đá; thói quen gợi ý dựa trên chỉ số liên quan (quy ước của tool).")),
                },
            };
            var rolesCard = ConceptUi.Card(Loc.T("Role comparison · playable positions", "So sánh vai trò · các vị trí đá được"), rolesCardBody);
            body.Content = new StackPanel { Spacing = UiTokens.SpaceMd, Children = { tiles, rolesCard, columns } };
        }
        position.SelectionChanged += (_, _) => { if (updatingPickers) return; updatingPickers = true; try { Roles(); } finally { updatingPickers = false; } Render(); };
        role.SelectionChanged += (_, _) => { if (!updatingPickers) Render(); }; style.SelectionChanged += (_, _) => { if (!updatingPickers) Render(); };
        Roles(); Render();

        var shortlistFlyoutPanel = new StackPanel { Spacing = 6, MinWidth = 220 };
        var shortlistFlyout = new Flyout
        {
            Content = shortlistFlyoutPanel,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
        };
        var shortlistBtn = new Button
        {
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(10, 0),
            IsEnabled = player.Id is not null,
            Flyout = shortlistFlyout,
        };
        if (player.Id is null)
            ToolTip.SetTip(shortlistBtn, Loc.T("Player ID is unavailable for shortlists.", "Không có ID cầu thủ để thêm vào danh sách."));

        void RefreshShortlistButtonLabel()
        {
            if (player.Id is not { } id)
            {
                shortlistBtn.Content = Loc.T("Add to Shortlist…", "Thêm vào danh sách…");
                return;
            }
            int inCount = ShortlistStore.Shared.BucketIdsForPlayer(id).Count;
            shortlistBtn.Content = inCount > 0
                ? Loc.T($"Shortlisted ({inCount}) ▾", $"Đã lưu ({inCount}) ▾")
                : Loc.T("Add to Shortlist… ▾", "Thêm vào danh sách… ▾");
        }
        RefreshShortlistButtonLabel();

        shortlistFlyout.Opening += (_, _) =>
        {
            shortlistFlyoutPanel.Children.Clear();
            if (player.Id is not { } id) return;
            shortlistFlyoutPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Shortlist Buckets", "Các danh sách theo dõi"),
                FontSize = UiTokens.FontCaption,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiKit.TextMuted,
                Margin = new Thickness(0, 0, 0, 2),
            });

            foreach (var bucket in ShortlistStore.Shared.ListBuckets())
            {
                var capturedBucket = bucket;
                bool isDefault = string.Equals(capturedBucket.Id, ShortlistStore.DefaultBucketId, StringComparison.Ordinal);
                bool isIn = ShortlistStore.Shared.ContainsPlayer(capturedBucket.Id, id)
                    || (isDefault && FavoriteStore.Contains(id));
                var cb = new CheckBox
                {
                    Content = $"{capturedBucket.Name} ({capturedBucket.Entries.Count})",
                    IsChecked = isIn,
                    FontSize = UiTokens.FontBody,
                };
                cb.IsCheckedChanged += (_, _) =>
                {
                    bool on = cb.IsChecked == true;
                    if (isDefault)
                    {
                        FavoriteStore.Set(id, on);
                        if (on && !ShortlistStore.Shared.ContainsPlayer(capturedBucket.Id, id))
                            ShortlistStore.Shared.AddPlayer(capturedBucket.Id, id);
                        else if (!on && ShortlistStore.Shared.ContainsPlayer(capturedBucket.Id, id))
                            ShortlistStore.Shared.RemovePlayer(capturedBucket.Id, id);
                    }
                    else
                    {
                        if (on) ShortlistStore.Shared.AddPlayer(capturedBucket.Id, id);
                        else ShortlistStore.Shared.RemovePlayer(capturedBucket.Id, id);
                    }
                    int updatedCount = ShortlistStore.Shared.GetBucket(capturedBucket.Id)?.Entries.Count ?? capturedBucket.Entries.Count;
                    cb.Content = $"{capturedBucket.Name} ({updatedCount})";
                    RefreshShortlistButtonLabel();
                    status.Text = on
                        ? Loc.T($"Added {player.DisplayName} to '{capturedBucket.Name}'", $"Đã thêm {player.DisplayName} vào '{capturedBucket.Name}'")
                        : Loc.T($"Removed {player.DisplayName} from '{capturedBucket.Name}'", $"Đã bỏ {player.DisplayName} khỏi '{capturedBucket.Name}'");
                };
                shortlistFlyoutPanel.Children.Add(cb);
            }
        };

        string BuildCurrentDossierMarkdown()
        {
            var snapshot = draft.PreviewPlayer();
            var at = (PlayerPosition)position.SelectedItem!;
            var r = role.SelectedItem as RoleDefinition;
            var st = (TacticalStyle)style.SelectedItem!;
            var dossierRole = r is not null
                ? new ScoutingDossierRole(at, r, TacticalScout.Rate(snapshot, r, at, st), st)
                : null;

            var noteParts = new List<string>();
            var tagList = new List<string>();
            if (player.Id is { } id)
            {
                if (noteDrafts.TryGetValue(id, out var unsavedNote) && !string.IsNullOrWhiteSpace(unsavedNote))
                {
                    noteParts.Add(unsavedNote.Trim());
                }
                else
                {
                    try
                    {
                        if (File.Exists(NotePath(id)))
                        {
                            string savedNote = File.ReadAllText(NotePath(id)).Trim();
                            if (!string.IsNullOrEmpty(savedNote)) noteParts.Add(savedNote);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }

                foreach (var b in ShortlistStore.Shared.ListBuckets())
                {
                    var entry = b.Entries.FirstOrDefault(e => e.PlayerId == id);
                    if (entry is null) continue;
                    if (!string.IsNullOrWhiteSpace(entry.Note))
                        noteParts.Add($"[{b.Name}] {entry.Note.Trim()}");
                    foreach (var tag in entry.Tags)
                    {
                        if (!tagList.Contains(tag, StringComparer.OrdinalIgnoreCase))
                            tagList.Add(tag);
                    }
                }
            }

            string? combinedNotes = noteParts.Count > 0 ? string.Join(Environment.NewLine + Environment.NewLine, noteParts) : null;
            return ScoutingReportExport.ExportPlayerDossierMarkdown(
                snapshot,
                dossierRole,
                snapshot.GameDate ?? backend.GameDate,
                CurrencySetting.Format,
                DateSetting.Format,
                combinedNotes,
                tagList);
        }

        var exportReportBtn = new Button
        {
            Content = Loc.T("Export Report (.md)", "Xuất báo cáo (.md)"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(10, 0),
        };
        var copyReportBtn = new Button
        {
            Content = Loc.T("Copy Report", "Chép báo cáo"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(10, 0),
            Classes = { "accent" },
        };

        exportReportBtn.Click += async (_, _) =>
        {
            try
            {
                string safeName = string.Concat(player.DisplayName.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
                if (string.IsNullOrWhiteSpace(safeName)) safeName = "player";
                var provider = TopLevel.GetTopLevel(body)?.StorageProvider ?? StorageProvider;
                var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Loc.T("Export Scouting Report (Markdown)", "Xuất báo cáo trinh sát (Markdown)"),
                    SuggestedFileName = $"{safeName}-scout-report.md",
                    DefaultExtension = "md",
                    FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }],
                });
                if (file is null) return;
                string md = BuildCurrentDossierMarkdown();
                await using var stream = await file.OpenWriteAsync();
                stream.SetLength(0);
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                await writer.WriteAsync(md);
                status.Text = Loc.T($"Exported scouting report for {player.DisplayName}", $"Đã xuất báo cáo trinh sát cho {player.DisplayName}");
            }
            catch (Exception ex)
            {
                status.Text = Loc.F("Export failed: {0}", UserMessage.For(ex));
            }
        };

        copyReportBtn.Click += async (_, _) =>
        {
            try
            {
                var clipboard = TopLevel.GetTopLevel(body)?.Clipboard ?? Clipboard;
                if (clipboard is null) return;
                string md = BuildCurrentDossierMarkdown();
                await clipboard.SetTextAsync(md);
                status.Text = Loc.T($"Copied scouting report for {player.DisplayName}", $"Đã chép báo cáo trinh sát cho {player.DisplayName}");
            }
            catch (Exception ex)
            {
                status.Text = Loc.F("Copy failed: {0}", UserMessage.For(ex));
            }
        };

        var actionButtons = new WrapPanel
        {
            ItemSpacing = UiTokens.SpaceSm,
            LineSpacing = UiTokens.SpaceXs,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, UiTokens.SpaceSm),
            Children = { shortlistBtn, exportReportBtn, copyReportBtn },
        };

        var pickers = new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Children = { ScoutField(Loc.T("Position", "Vị trí"), position), ScoutField(Loc.T("Role", "Vai trò"), role), ScoutField(Loc.T("Style", "Lối đá"), style) } };
        var topBar = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(actionButtons, Dock.Right);
        topBar.Children.Add(actionButtons);
        topBar.Children.Add(pickers);

        var rootPanel = new StackPanel { Spacing = UiTokens.SpaceSm, Children = { topBar, body } };
        bool shortlistSubscribed = false;
        void OnShortlistChanged() => Dispatcher.UIThread.Post(RefreshShortlistButtonLabel);
        void SubscribeShortlist()
        {
            if (shortlistSubscribed) return;
            shortlistSubscribed = true;
            ShortlistStore.Shared.Changed += OnShortlistChanged;
            FavoriteStore.Changed += OnShortlistChanged;
        }
        void UnsubscribeShortlist()
        {
            if (!shortlistSubscribed) return;
            shortlistSubscribed = false;
            ShortlistStore.Shared.Changed -= OnShortlistChanged;
            FavoriteStore.Changed -= OnShortlistChanged;
        }
        SubscribeShortlist();
        rootPanel.AttachedToVisualTree += (_, _) => { SubscribeShortlist(); RefreshShortlistButtonLabel(); };
        rootPanel.DetachedFromVisualTree += (_, _) => UnsubscribeShortlist();
        return rootPanel;
    }
}
