using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Players;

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
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.OrderByDescending(player.Position).First(), MinWidth = 200 };
        var role = new ComboBox { MinWidth = 240 };
        role.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleDefinition>((r, _) => new TextBlock { Text = r is null ? "" : $"{WonderkidRoleGuide.Name(r)} · {r.Code}" });
        ScreenLayout.ScoutPicker(position);
        var body = new ContentControl();
        string Name(PlayerAttribute a) => Loc.S(PlayerChangeLabels.Words(a.ToString()));

        void Render()
        {
            var snapshot = draft.PreviewPlayer();
            bool paKnown = snapshot.PotentialAbility is >= 1 and <= 200 && snapshot.PotentialAbility >= snapshot.CurrentAbility;
            int rca = draft.RecommendedAbility();

            var summary = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
            void Line(string label, string value, string tone)
            {
                bool unknown = value == "Chưa xác định";
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
                var name = new TextBlock { Text = label, FontSize = 13, Foreground = UiKit.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(name, label); row.Children.Add(name);
                var text = new TextBlock { Text = value, FontSize = unknown ? 13 : 18, FontWeight = unknown ? FontWeight.Normal : FontWeight.Bold, Foreground = unknown ? UiKit.TextMuted : UiKit.Brush(tone), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(text, 1); row.Children.Add(text);
                summary.Children.Add(row);
            }
            Line("CA hiện tại (game)", snapshot.CurrentAbility.ToString(Inv), "#38BDF8");
            Line("PA tối đa (game)", paKnown ? snapshot.PotentialAbility.ToString(Inv) : "Chưa xác định", "#C084FC");
            Line("RCA (ước tính)", rca.ToString(Inv), "#4ADE80");
            Line("Dư địa phát triển", paKnown ? $"+{snapshot.PotentialAbility - snapshot.CurrentAbility}" : "Chưa xác định", "#4ADE80");
            Line("Tuổi", snapshot.Age is { } age ? $"{age}" : "Chưa xác định", "#E2E8F0");
            if (paKnown)
            {
                summary.Children.Add(new ProgressBar { Minimum = 0, Maximum = snapshot.PotentialAbility, Value = snapshot.CurrentAbility, Height = 10, Foreground = UiKit.Brush("#38BDF8") });
                summary.Children.Add(ScoutText($"Đã đạt {100.0 * snapshot.CurrentAbility / Math.Max(1, (int)snapshot.PotentialAbility):0}% trần PA."));
            }

            var factors = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
            void Factor(string label, int? value, bool lowerIsBetter = false)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,56,40"), ColumnSpacing = 8 };
                var name = new TextBlock { Text = label, FontSize = 12.5, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(name, label); row.Children.Add(name);
                bool known = value is >= 1 and <= 20;
                int shownTone = known ? lowerIsBetter ? 21 - value!.Value : value!.Value : 0;
                var bar = new ProgressBar { Minimum = 0, Maximum = 20, Value = known ? value!.Value : 0, Height = 8, MinWidth = 0, Foreground = known ? RatingFill(shownTone) : UiKit.BorderSubtle, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, 1); row.Children.Add(bar);
                var text = new TextBlock { Text = known ? $"{value}/20" : "—", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = known ? RatingColor(shownTone) : UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(text, 2); row.Children.Add(text);
                factors.Children.Add(row);
            }
            Factor(Loc.S("Professionalism"), snapshot.PersonalityValue(PersonalityAttribute.Professionalism));
            Factor(Loc.S("Ambition"), snapshot.PersonalityValue(PersonalityAttribute.Ambition));
            Factor(Name(PlayerAttribute.Determination), snapshot.Attribute(PlayerAttribute.Determination));
            Factor(Name(PlayerAttribute.NaturalFitness), snapshot.Attribute(PlayerAttribute.NaturalFitness));
            Factor(Name(PlayerAttribute.InjuryProneness) + " (thấp = tốt)", snapshot.Attribute(PlayerAttribute.InjuryProneness), lowerIsBetter: true);
            factors.Children.Add(ScoutText("Các chỉ số thường liên quan đến phát triển; tool không tính mức ảnh hưởng của từng chỉ số."));

            var compare = new StackPanel { Spacing = 6, Margin = new Thickness(12) };
            if (role.SelectedItem is not RoleDefinition r) compare.Children.Add(ScoutText("Vị trí này chưa có vai trò."));
            else if (ProjectedRoleAttributes(snapshot, r) is not { } rows) compare.Children.Add(ScreenLayout.Empty("Chưa thể dự phóng", "PA chưa xác định hoặc thấp hơn CA; không suy ra một trần cố định."));
            else
            {
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,70,70,70") };
                foreach (var (title, column) in new[] { ("Thuộc tính", 0), ("Hiện tại", 1), ("Dự kiến*", 2), ("Thay đổi", 3) })
                { var t = new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextMuted, HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center }; Grid.SetColumn(t, column); header.Children.Add(t); }
                compare.Children.Add(header);
                foreach (var (attribute, now, projected) in rows.OrderByDescending(x => x.Projected - x.Now).ThenByDescending(x => x.Now))
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,70,70,70"), MinHeight = 26 };
                    row.Children.Add(new TextBlock { Text = Name(attribute) + (r.Primary.Contains(attribute) ? "" : " ·"), FontSize = 12.5, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
                    Control Cell(string text, IBrush brush, int column) { var c = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = brush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(c, column); return c; }
                    row.Children.Add(Cell(now.ToString(Inv), RatingColor(now), 1));
                    row.Children.Add(Cell(projected.ToString(Inv), RatingColor(projected), 2));
                    row.Children.Add(Cell(projected > now ? $"+{projected - now}" : projected < now ? $"{projected - now}" : "—", UiKit.Brush(projected > now ? "#4ADE80" : projected < now ? "#F87171" : "#94A3B8"), 3));
                    compare.Children.Add(row);
                }
                compare.Children.Add(ScoutText("* Dự kiến: phép chiếu của Potential Scout, nâng đều hồ sơ tới khi RCA ≈ PA. Không phải dự báo của game, không bảo đảm cầu thủ đạt được."));
            }

            var right = new StackPanel { Spacing = 14, Children = {
                ConceptUi.Card("Công cụ phát triển", new StackPanel { Spacing = 10, Margin = new Thickness(12), Children = {
                    ScoutText("Make Wonderkid tạo phương án thuộc tính/traits theo vai trò và đưa vào bản nháp."),
                    OpenButton("Mở Make Wonderkid", "Make Wonderkid"), OpenButton("Mở Potential Scout", "Potential Scout") } }) } };
            body.Content = new StackPanel { Spacing = 14, Children = {
                new ConceptDashboard { Children = {
                    new StackPanel { Spacing = 14, Children = { ConceptUi.Card("Đánh giá phát triển", summary), ConceptUi.Card("Yếu tố ảnh hưởng", factors) } },
                    ConceptUi.Card("So sánh thuộc tính theo vai trò", compare), right } },
                new Border { Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10),
                    Child = new TextBlock { Text = "Lưu ý: số liệu trên dựa trên dữ liệu hiện tại và PA; trang này không tự sửa dữ liệu game và không phải lịch sử phát triển.", FontSize = 12.5, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap } } } };
        }
        Button OpenButton(string text, string key) { var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch }; b.Click += (_, _) => NavigatePlayerSection(key); return b; }
        void Roles() { var roles = TacticalScout.RolesFor((PlayerPosition)position.SelectedItem!).ToArray(); role.ItemsSource = roles; role.SelectedItem = roles.FirstOrDefault(); }
        position.SelectionChanged += (_, _) => { Roles(); Render(); };
        role.SelectionChanged += (_, _) => Render();
        Roles(); Render();
        return new StackPanel { Spacing = 6, Children = { new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { ScoutField("Vị trí", position), ScoutField("Vai trò", role) } }, body } };
    }
}
