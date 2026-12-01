using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Players;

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
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.OrderByDescending(player.Position).First(), MinWidth = 200 };
        var role = new ComboBox { MinWidth = 240 };
        role.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleDefinition>((r, _) => new TextBlock { Text = r is null ? "" : $"{WonderkidRoleGuide.Name(r)} · {r.Code}" });
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 160 };
        ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(style);
        var body = new ContentControl();

        Border Tile(string label, string value, string tone, string? detail = null) => new()
        {
            Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10),
            Child = new StackPanel { Spacing = 3, Children = {
                new TextBlock { Text = label, FontSize = 12, Foreground = UiKit.TextMuted },
                value == Loc.T("Unknown", "Chưa rõ")
                    ? new TextBlock { Text = value, FontSize = 15, Foreground = UiKit.TextMuted, Margin = new Thickness(0, 6) }
                    : new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(tone) },
                new TextBlock { Text = detail ?? "", FontSize = 11.5, Foreground = UiKit.TextMuted, IsVisible = detail is not null, TextWrapping = TextWrapping.Wrap } } },
        };
        Control Bullets(IEnumerable<string> items, string none, string tone)
        {
            var panel = new StackPanel { Spacing = 4 };
            foreach (var item in items) panel.Children.Add(new TextBlock { Text = "• " + item, FontSize = 12.5, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap });
            if (panel.Children.Count == 0) panel.Children.Add(ScoutText(none));
            return new Border { BorderBrush = UiKit.Brush(tone), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 2), Child = panel };
        }
        static string Top(int rank, int of) => of <= 1 ? Loc.T("Unique", "Độc nhất") : rank == 1 ? "#1" : $"Top {Math.Max(1, (int)Math.Ceiling(100.0 * rank / of))}%";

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

            var tiles = new AdaptiveColumns { MaximumColumns = 4, MinimumColumnWidth = 190, Gap = 12, Children = {
                Tile(Loc.T("Role score (estimate)", "Điểm vai trò (ước tính)"), $"{rating.Score:0.0} · {rating.Grade}", tone, Loc.T($"{WonderkidRoleGuide.Name(r)} · familiarity {rating.Familiarity}/20", $"{WonderkidRoleGuide.Name(r)} · độ quen {rating.Familiarity}/20")),
                Tile("CA / PA", paKnown ? $"{snapshot.CurrentAbility} / {snapshot.PotentialAbility}" : $"{snapshot.CurrentAbility} / ?", "#38BDF8",
                    paKnown ? Loc.T($"Room to grow {snapshot.PotentialAbility - snapshot.CurrentAbility} CA", $"Còn lên được {snapshot.PotentialAbility - snapshot.CurrentAbility} CA") : Loc.T("PA ceiling unknown", "Chưa rõ trần PA")),
                Tile(Loc.T($"CA rank · {WonderkidRoleGuide.PositionName(at)}", $"Xếp hạng CA · {WonderkidRoleGuide.PositionName(at)}"), $"#{rank:N0} / {of:N0}", "#C084FC", Top(rank, of) + Loc.T(" in the loaded data", " trong dữ liệu đã tải")),
                Tile(Loc.T("Same age, same position", "Cùng tuổi, cùng vị trí"), ageOf > 0 ? $"#{ageRank:N0} / {ageOf:N0}" : Loc.T("Unknown", "Chưa rõ"), "#C084FC", ageOf > 0 ? Loc.T($"{snapshot.Age} yrs · {Top(ageRank, ageOf)}", $"{snapshot.Age} tuổi · {Top(ageRank, ageOf)}") : null) } };

            var profile = new StackPanel { Spacing = 6, Margin = new Thickness(12) };
            foreach (var attribute in r.Primary.Concat(r.Secondary).Distinct().OrderByDescending(snapshot.Attribute))
            {
                int value = snapshot.Attribute(attribute);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,64,30"), ColumnSpacing = 8 };
                row.Children.Add(new TextBlock { Text = Loc.Attribute(PlayerChangeLabels.Words(attribute.ToString())) + (r.Primary.Contains(attribute) ? "" : " ·"), FontSize = 12.5, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var bar = new ProgressBar { Minimum = 0, Maximum = 20, Value = value, Height = 8, MinWidth = 0, Foreground = RatingFill(value), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, 1); row.Children.Add(bar);
                var number = new TextBlock { Text = value.ToString(Inv), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = RatingColor(value), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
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
            var findings = new StackPanel { Spacing = 14, Margin = new Thickness(12), Children = {
                new TextBlock { Text = Loc.T("Strengths", "Điểm mạnh"), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush("#4ADE80") },
                Bullets(strong, Loc.T("No key attribute is 15 or higher yet.", "Chưa có chỉ số chính nào từ 15 trở lên."), "#4ADE80"),
                new TextBlock { Text = Loc.T("Limitations", "Hạn chế"), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush("#FACC15") },
                Bullets(weak, Loc.T("No key attribute below 11.", "Không có chỉ số chính nào dưới 11."), "#FACC15"),
                ScoutText(Loc.T("Assessment from the Squad Builder scoring rules, not the game's scout report.", "Nhận định theo cách chấm của Xếp đội hình, không phải báo cáo trinh sát của game.")) } };

            var valueFacts = ScreenLayout.Facts(new[] {
                (Loc.T("Asking price · game units", "Giá chào bán · đơn vị trong game"), snapshot.DisplayAskingPrice is { } price ? price.ToString("N0", Loc.FormatCulture) : Loc.T("Unknown", "Chưa rõ")),
                (Loc.T("Wage/week · game units", "Lương/tuần · đơn vị trong game"), snapshot.Contract is { } contract ? contract.Wage.ToString("N0", Loc.FormatCulture) : Loc.T("Unknown", "Chưa rõ")),
                (Loc.T("Contract until", "Hợp đồng đến"), snapshot.Contract?.Expires is { } expires ? Fm27Editor.Core.Settings.DateSetting.Format(expires) : Loc.T("Unknown", "Chưa rõ")) });

            var similar = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
            foreach (var match in TacticalScout.Comparisons(snapshot, pool, r, at))
            {
                var link = new Button { Content = match.Player.DisplayName, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UiKit.TextPrimary, FontWeight = FontWeight.SemiBold };
                var target = match.Player; link.Click += (_, _) => PickPlayer(target);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                row.Children.Add(new StackPanel { Spacing = 1, Children = { link, new TextBlock { Text = $"{match.Player.PositionSummary} · CA {match.Player.CurrentAbility} · {match.Player.ClubName}", FontSize = 11.5, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis } } });
                var percent = new TextBlock { Text = $"{match.Similarity:0}%", FontSize = 15, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#4ADE80"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(percent, 1); row.Children.Add(percent);
                similar.Children.Add(row);
            }
            if (similar.Children.Count == 0) similar.Children.Add(ScoutText(Loc.T("No players in the same position (familiarity ≥ 15) in the loaded data.", "Dữ liệu đã tải chưa có ai cùng vị trí (độ quen từ 15).")));
            else similar.Children.Add(ScoutText(Loc.T("Similarity = the shape of the role's attributes, not their size.", "Độ giống = hình dáng bộ chỉ số theo vai trò, không tính độ lớn.")));

            // Style fit: the attributes each style demands, and the role score when playing that style.
            var styles = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
            foreach (var option in Enum.GetValues<TacticalStyle>().Select(st => (Style: st, Demand: TacticalScout.Demands(st).Average(snapshot.Attribute) * 5, Role: TacticalScout.Rate(snapshot, r, at, st).Score))
                .OrderByDescending(o => o.Demand))
            {
                var label = new TextBlock { Text = StyleName(option.Style), FontSize = 12.5, FontWeight = option.Style == (TacticalStyle)style.SelectedItem! ? FontWeight.SemiBold : FontWeight.Normal, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = option.Demand, Height = 8, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UiKit.Brush(option.Demand >= 75 ? "#4ADE80" : option.Demand >= 55 ? "#FACC15" : "#F87171") };
                var numbers = new TextBlock { Text = Loc.T($"{option.Demand:0}% · role {option.Role:0}", $"{option.Demand:0}% · vai trò {option.Role:0}"), FontSize = 12, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,70,Auto"), ColumnSpacing = 10, Children = { label } };
                Grid.SetColumn(bar, 1); line.Children.Add(bar); Grid.SetColumn(numbers, 2); line.Children.Add(numbers);
                var pickStyle = new Button { Content = line, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(4, 3), MinHeight = 0 };
                ToolTip.SetTip(pickStyle, Loc.T("Demands: ", "Đòi hỏi:") + string.Join(", ", TacticalScout.Demands(option.Style).Select(a => $"{AttributeLabel(a)} {snapshot.Attribute(a)}")));
                var chosenStyle = option.Style; pickStyle.Click += (_, _) => style.SelectedItem = chosenStyle;
                styles.Children.Add(pickStyle);
            }
            styles.Children.Add(ScoutText(Loc.T("% = average of the attributes the style demands; hover to see them. The tool can't read the tactic used in the save yet.", "% = trung bình các chỉ số mà lối đá đòi hỏi; rê chuột để xem. Tool chưa đọc được chiến thuật đang dùng trong save.")));
            var right = new StackPanel { Spacing = 14, Children = { ConceptUi.Card(Loc.T("Style fit", "Hợp lối đá"), styles), ConceptUi.Card(Loc.T("Value & Contract", "Giá trị & Hợp đồng"), valueFacts), ConceptUi.Card(Loc.T("Similar players", "Cầu thủ tương đồng"), similar) } };
            var columns = new ConceptDashboard { Children = { ConceptUi.Card(Loc.T("Ability profile by role", "Năng lực theo vai trò"), profile), ConceptUi.Card(Loc.T("Scouting verdict", "Nhận định trinh sát"), findings), right } };
            var fits = CompareRoles(snapshot, (TacticalStyle)style.SelectedItem!, at);
            var table = new StackPanel { Spacing = 2, Margin = new Thickness(8) };
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("2.2*,90,1.2*,2.4*"), ColumnSpacing = 12, Margin = new Thickness(8, 0, 8, 4) };
            foreach (var (title, column) in new[] { (Loc.T("Role · position", "Vai trò · vị trí"), 0), (Loc.T("Score", "Điểm"), 1), (Loc.T("Weakest attribute", "Điểm yếu nhất"), 2), (Loc.T("Preferred moves to add", "Thói quen nên học"), 3) })
            { var t = new TextBlock { Text = title, FontSize = 11.5, Foreground = UiKit.TextMuted }; Grid.SetColumn(t, column); head.Children.Add(t); }
            table.Children.Add(head);
            foreach (var (fitRow, index) in fits.Take(10).Select((f, i) => (f, i)))
            {
                bool shown = fitRow.Role == r && fitRow.Position == at;
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("2.2*,90,1.2*,2.4*"), ColumnSpacing = 12 };
                var name = new TextBlock { Text = $"{(index == 0 ? "★ " : "")}{WonderkidRoleGuide.Name(fitRow.Role)} · {fitRow.Role.Code} — {WonderkidRoleGuide.PositionName(fitRow.Position)}",
                    FontSize = 12.5, FontWeight = index == 0 || shown ? FontWeight.SemiBold : FontWeight.Normal, Foreground = UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                line.Children.Add(name);
                var score = new TextBlock { Text = $"{fitRow.Rating.Score:0.0} {fitRow.Rating.Grade}", FontSize = 13, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UiKit.Brush(fitRow.Rating.Score >= 75 ? "#4ADE80" : fitRow.Rating.Score >= 55 ? "#FACC15" : "#F87171") };
                Grid.SetColumn(score, 1); line.Children.Add(score);
                int weakValue = snapshot.Attribute(fitRow.Weakest);
                var weakest = new TextBlock { Text = $"{AttributeLabel(fitRow.Weakest)} {weakValue}", FontSize = 12, Foreground = RatingColor(weakValue), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(weakest, 2); line.Children.Add(weakest);
                var traits = new TextBlock { Text = fitRow.SuggestedTraits.Length == 0 ? Loc.T("Nothing to add", "Không cần thêm") : string.Join(" · ", fitRow.SuggestedTraits.Select(PreferredMovesLabels.Display)),
                    FontSize = 12, Foreground = fitRow.SuggestedTraits.Length == 0 ? UiKit.TextMuted : UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(traits, 3); line.Children.Add(traits);
                var pick = new Button { Content = line, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 5),
                    Background = shown ? UiKit.Brush("#0A2842") : Brushes.Transparent, BorderThickness = new Thickness(0), MinHeight = 0 };
                ToolTip.SetTip(pick, Loc.T("See the report for this role", "Xem báo cáo theo vai trò này"));
                var choice = fitRow;
                pick.Click += (_, _) => { position.SelectedItem = choice.Position; role.SelectedItem = choice.Role; };
                table.Children.Add(pick);
            }
            table.Children.Add(ScoutText(Loc.T("★ best role. The score uses all key and secondary attributes of the role, position familiarity and style; suggested moves follow related attributes (the tool's own rule).", "★ là vai trò hợp nhất. Điểm tính từ toàn bộ chỉ số chính và phụ của vai trò, độ quen vị trí và lối đá; thói quen gợi ý dựa trên chỉ số liên quan (quy ước của tool).")));
            var rolesCard = ConceptUi.Card(Loc.T("Role comparison · playable positions", "So sánh vai trò · các vị trí đá được"), table);
            body.Content = new StackPanel { Spacing = 14, Children = { tiles, rolesCard, columns } };
        }
        void Roles()
        {
            var at = (PlayerPosition)position.SelectedItem!;
            var roles = TacticalScout.RolesFor(at).ToArray(); role.ItemsSource = roles;
            role.SelectedItem = roles.OrderByDescending(r => TacticalScout.Rate(draft.PreviewPlayer(), r, at, (TacticalStyle)style.SelectedItem!).Score).FirstOrDefault();
        }
        position.SelectionChanged += (_, _) => { Roles(); Render(); };
        role.SelectionChanged += (_, _) => Render(); style.SelectionChanged += (_, _) => Render();
        Roles(); Render();
        var pickers = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { ScoutField(Loc.T("Position", "Vị trí"), position), ScoutField(Loc.T("Role", "Vai trò"), role), ScoutField(Loc.T("Style", "Lối đá"), style) } };
        return new StackPanel { Spacing = 6, Children = { pickers, body } };
    }
}
