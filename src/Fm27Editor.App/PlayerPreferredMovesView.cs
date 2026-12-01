using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    internal static readonly string[] TraitStatusFilters = ["Tất cả", "Đang sở hữu", "Chưa sở hữu", "Đề xuất", "Nên loại bỏ", "Xung đột"];
    static (string Text, string Tone) VerdictTag(TraitVerdict verdict) => verdict switch
    {
        TraitVerdict.Recommended => ("Đề xuất", "#4ADE80"),
        TraitVerdict.Discouraged => ("Nên loại bỏ", "#FACC15"),
        TraitVerdict.Conflict => ("Xung đột", "#F87171"),
        _ => ("", "#94A3B8"),
    };
    static Border TagPill(string text, string tone) => new()
    {
        Padding = new Thickness(7, 3), CornerRadius = new CornerRadius(5), BorderBrush = UiKit.Brush(tone), BorderThickness = new Thickness(1),
        IsVisible = text.Length > 0, VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11.5, Foreground = UiKit.Brush(tone) },
    };

    Control PreferredMovesPanel(PlayerRecord player)
    {
        var session = backend.Session;
        var access = new PreferredMovesAccess(session.Memory, session.Profile, session.Game.ModuleBase);
        if (access.Read(player) is not { } current) return ScreenLayout.Empty("Chưa đọc được traits", "Tải lại dữ liệu Game để kiểm tra cầu thủ này. Không có giá trị nào được thay thế bằng mặc định.");
        if (!drafts.TryGetValue(player.Address, out var draft)) drafts[player.Address] = draft = new PlayerDraft(player);
        if (draft.Legend is not null) return ScreenLayout.Empty("Đang có bản nháp huyền thoại", "Lưu hoặc bỏ bản nháp huyền thoại trước khi chỉnh traits.");
        ulong displayed = draft.WonderkidTraits?.Value ?? current;

        // Filters
        var search = new TextBox { Watermark = "Tìm thói quen…", HorizontalAlignment = HorizontalAlignment.Stretch };
        int statusIndex = 0;
        var positions = Enum.GetValues<PlayerPosition>();
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.OrderByDescending(player.Position).First(), HorizontalAlignment = HorizontalAlignment.Stretch };
        var role = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, HorizontalAlignment = HorizontalAlignment.Stretch };
        var groupFilter = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(style);
        role.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleDefinition>((r, _) => new TextBlock { Text = r is null ? "" : $"{WonderkidRoleGuide.Name(r)} · {r.Code}", TextTrimming = TextTrimming.CharacterEllipsis });

        // Rows
        var boxes = new CheckBox[PreferredMovesAccess.Count];
        var rows = new Grid[boxes.Length];
        var verdictTags = new Border[boxes.Length];
        var list = new StackPanel { Spacing = 2 };
        var noMatch = ScreenLayout.Empty("Không tìm thấy thói quen", "Thử từ khóa khác hoặc đặt lại bộ lọc."); noMatch.IsVisible = false;
        var count = ScoutText("");
        // Status filters live in the filter card; built once and only relabelled, so keyboard focus survives.
        var statusList = new StackPanel { Spacing = 4 };
        var chipCounts = new TextBlock[TraitStatusFilters.Length];
        var chipButtons = TraitStatusFilters.Select((_, index) =>
        {
            chipCounts[index] = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextMuted };
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            body.Children.Add(new TextBlock { Text = TraitStatusFilters[index], VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(chipCounts[index], 1); body.Children.Add(chipCounts[index]);
            var chip = new Button { Content = body, Padding = new Thickness(10, 5), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            statusList.Children.Add(chip);
            return chip;
        }).ToArray();
        var fitTexts = new TextBlock[PreferredMovesAccess.Count];
        ulong Moves() => boxes.Select((b, i) => b.IsChecked == true ? 1UL << i : 0).Aggregate(0UL, (a, b) => a | b);
        ulong recommended = 0, discouraged = 0;
        var verdicts = new TraitVerdict[boxes.Length];
        for (int i = 0; i < boxes.Length; i++)
        {
            boxes[i] = new CheckBox { Content = new TextBlock { Text = PreferredMovesLabels.Display(i), TextWrapping = TextWrapping.Wrap }, IsChecked = (displayed >> i & 1) != 0, IsEnabled = session.CanWrite, VerticalAlignment = VerticalAlignment.Center };
            verdictTags[i] = TagPill("", "#94A3B8");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,96,48"), ColumnSpacing = 10, Margin = new Thickness(4, 2) };
            fitTexts[i] = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(fitTexts[i], 3); row.Children.Add(fitTexts[i]);
            row.Children.Add(boxes[i]);
            var category = TagPill(TraitBrowseGroups.Category(i), "#65B4FF"); Grid.SetColumn(category, 1); row.Children.Add(category);
            Grid.SetColumn(verdictTags[i], 2); verdictTags[i].HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(verdictTags[i]);
            rows[i] = row;
        }
        groupFilter.ItemsSource = new[] { "Tất cả nhóm" }.Concat(Enumerable.Range(0, boxes.Length).Select(TraitBrowseGroups.Category).Distinct()).ToArray(); groupFilter.SelectedIndex = 0;

        // Advice
        var fit = new ContentControl(); var strengths = new ContentControl(); var suggestions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var cautions = new ContentControl(); var changes = new ContentControl();
        Control Section(string title, Control body) => new StackPanel { Spacing = 6, Children = { new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary }, body } };
        Control Bullets(IEnumerable<string> items, string none)
        {
            var panel = new StackPanel { Spacing = 4 };
            foreach (var item in items) panel.Children.Add(new TextBlock { Text = "• " + item, FontSize = 12, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap });
            if (panel.Children.Count == 0) panel.Children.Add(ScoutText(none));
            return panel;
        }
        var advice = new StackPanel { Spacing = 14, Margin = new Thickness(12), Children = {
            fit, Section("Điểm mạnh", strengths), Section("Gợi ý bổ sung", suggestions), Section("Lưu ý", cautions), Section("Thay đổi trong bản nháp", changes),
            ScoutText("Đề xuất, nên loại bỏ và % phù hợp dựa trên thuộc tính liên quan của từng thói quen và nhóm vai trò (quy ước của tool), không phải đánh giá của game. Vai trò chọn tay vì tool chưa đọc được tactics đang dùng trong save.") } };

        void Filter()
        {
            string query = Fold(search.Text ?? "");
            int visible = 0;
            for (int i = 0; i < boxes.Length; i++)
            {
                bool owned = boxes[i].IsChecked == true;
                bool show = statusIndex switch
                {
                    1 => owned, 2 => !owned, 3 => verdicts[i] == TraitVerdict.Recommended, 4 => verdicts[i] == TraitVerdict.Discouraged, 5 => verdicts[i] == TraitVerdict.Conflict, _ => true,
                } && (groupFilter.SelectedIndex <= 0 || Equals(groupFilter.SelectedItem, TraitBrowseGroups.Category(i)))
                  && (query.Length == 0 || Fold(PreferredMovesLabels.Display(i) + " " + PreferredMovesLabels.Names[i]).Contains(query));
                rows[i].IsVisible = show; if (show) visible++;
            }
            noMatch.IsVisible = visible == 0;
            count.Text = $"{visible} / {boxes.Length} mục";
        }
        void Order()
        {
            list.Children.Clear();
            var snapshot = draft.PreviewPlayer();
            foreach (int i in Enumerable.Range(0, boxes.Length).OrderBy(i => verdicts[i] switch { TraitVerdict.Conflict => 0, TraitVerdict.Discouraged => 1, TraitVerdict.Recommended => 2, _ => 3 })
                .ThenBy(i => boxes[i].IsChecked == true ? 0 : 1).ThenByDescending(i => TraitAdvice.Fit(snapshot, i) ?? -1).ThenBy(PreferredMovesLabels.Display, StringComparer.CurrentCultureIgnoreCase))
                list.Children.Add(rows[i]);
            list.Children.Add(noMatch);
        }
        void Advise(bool reorder)
        {
            ulong moves = Moves();
            var selectedPosition = (PlayerPosition)position.SelectedItem!;
            var selectedStyle = (TacticalStyle)style.SelectedItem!;
            var snapshot = draft.PreviewPlayer();
            if (role.SelectedItem is RoleDefinition r)
            {
                recommended = TraitAdvice.Recommended(snapshot, r); discouraged = TraitAdvice.Discouraged(snapshot, r, selectedStyle);
                var rating = TacticalScout.Rate(snapshot, r, selectedPosition, selectedStyle);
                fit.Content = new StackPanel { Spacing = 2, Children = {
                    new TextBlock { Text = "Phù hợp với vai trò (ước tính)", FontSize = 12, Foreground = UiKit.TextMuted },
                    new TextBlock { Text = $"{rating.Score:0.0}% · {rating.Grade}", FontSize = 26, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(rating.Score >= 75 ? "#4ADE80" : rating.Score >= 55 ? "#FACC15" : "#F87171") } } };
                var all = r.Primary.Concat(r.Secondary).Distinct().ToArray();
                strengths.Content = Bullets(all.Where(a => snapshot.Attribute(a) >= 15).OrderByDescending(snapshot.Attribute).Take(6).Select(a => $"{AttributeLabel(a)} {snapshot.Attribute(a)}"),
                    "Chưa có thuộc tính nào của vai trò từ 15 trở lên.");
                var weak = r.Primary.Where(a => snapshot.Attribute(a) < 11).OrderBy(snapshot.Attribute).Select(a => $"{AttributeLabel(a)} {snapshot.Attribute(a)}: điểm yếu với vai trò này");
                var conflicts = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) != 0 && TraitAdvice.ConflictsWith(i, moves).Any())
                    .Select(i => $"{PreferredMovesLabels.Display(i)} xung đột với {string.Join(", ", TraitAdvice.ConflictsWith(i, moves).Select(PreferredMovesLabels.Display))}");
                var poor = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) != 0 && (discouraged >> i & 1) != 0 && !TraitAdvice.ConflictsWith(i, moves).Any())
                    .Select(i => TraitAdvice.Fit(snapshot, i) is { } f ? $"{PreferredMovesLabels.Display(i)}: thuộc tính liên quan chỉ đạt {f:0}%" : $"{PreferredMovesLabels.Display(i)}: thói quen bất lợi");
                cautions.Content = Bullets(weak.Concat(conflicts).Concat(poor).Distinct(), "Không có điểm yếu hay thói quen bất lợi đáng kể.");
            }
            else { recommended = discouraged = 0; fit.Content = ScoutText("Vị trí này chưa có vai trò để đánh giá."); strengths.Content = cautions.Content = null; }
            for (int i = 0; i < boxes.Length; i++)
            {
                verdicts[i] = TraitAdvice.Verdict(i, moves, recommended, discouraged);
                var (text, tone) = VerdictTag(verdicts[i]);
                verdictTags[i].IsVisible = text.Length > 0; verdictTags[i].BorderBrush = UiKit.Brush(tone);
                ((TextBlock)verdictTags[i].Child!).Text = text; ((TextBlock)verdictTags[i].Child!).Foreground = UiKit.Brush(tone);
                double? traitFit = TraitAdvice.Fit(snapshot, i);
                fitTexts[i].Text = traitFit is { } f ? $"{f:0}%" : "—";
                fitTexts[i].Foreground = traitFit is { } g ? UiKit.Brush(g >= 75 ? "#4ADE80" : g > 50 ? "#FACC15" : "#F87171") : UiKit.TextMuted;
                ToolTip.SetTip(rows[i], TraitAdvice.Profiles.TryGetValue(i, out var profile) && profile.Basis.Length > 0
                    ? "Độ phù hợp dựa trên: " + string.Join(", ", profile.Basis.Select(a => $"{AttributeLabel(a)} {snapshot.Attribute(a)}"))
                    : "Thói quen không gắn với thuộc tính cụ thể.");
            }
            suggestions.Children.Clear();
            foreach (int i in Enumerable.Range(0, boxes.Length).Where(i => (recommended >> i & 1) != 0 && (moves >> i & 1) == 0))
            {
                int bit = i;
                var add = new Button { Content = $"+ {PreferredMovesLabels.Display(i)}", IsEnabled = session.CanWrite };
                add.Click += (_, _) => boxes[bit].IsChecked = true;
                suggestions.Children.Add(add);
            }
            if (suggestions.Children.Count == 0) suggestions.Children.Add(ScoutText("Đã có đủ thói quen đề xuất cho vai trò này."));
            var added = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) != 0 && (current >> i & 1) == 0).Select(PreferredMovesLabels.Display).ToArray();
            var removed = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) == 0 && (current >> i & 1) != 0).Select(PreferredMovesLabels.Display).ToArray();
            changes.Content = added.Length + removed.Length == 0 ? ScoutText("Chưa thay đổi so với game.")
                : Bullets(added.Select(a => "Thêm: " + a).Concat(removed.Select(r => "Bỏ: " + r)), "");
            for (int index = 0; index < chipButtons.Length; index++)
            {
                int n = index switch { 1 => boxes.Count(b => b.IsChecked == true), 2 => boxes.Count(b => b.IsChecked != true), 3 => verdicts.Count(v => v == TraitVerdict.Recommended),
                    4 => verdicts.Count(v => v == TraitVerdict.Discouraged), 5 => verdicts.Count(v => v == TraitVerdict.Conflict), _ => boxes.Length };
                chipCounts[index].Text = n.ToString(Inv);
                chipButtons[index].Classes.Set("accent", statusIndex == index);
            }
            if (reorder) Order();
            Filter();
        }
        void Changed()
        {
            draft.StagePreferredMoves(current, Moves()); UpdateScalarDraftState(player);
            Advise(false);
        }
        void Roles()
        {
            var roles = TacticalScout.RolesFor((PlayerPosition)position.SelectedItem!).ToArray();
            role.ItemsSource = roles; role.SelectedItem = roles.FirstOrDefault();
        }
        position.SelectionChanged += (_, _) => { Roles(); Advise(true); };
        role.SelectionChanged += (_, _) => Advise(true); style.SelectionChanged += (_, _) => Advise(true);
        search.TextChanged += (_, _) => Filter(); groupFilter.SelectionChanged += (_, _) => Filter();
        var reset = new Button { Content = "Đặt lại bộ lọc", HorizontalAlignment = HorizontalAlignment.Stretch };
        reset.Click += (_, _) => { search.Text = ""; statusIndex = 0; groupFilter.SelectedIndex = 0; Advise(false); };
        var clear = new Button { Content = "Bỏ chọn các mục đang hiện", IsEnabled = session.CanWrite };
        clear.Click += (_, _) => { foreach (int i in Enumerable.Range(0, boxes.Length).Where(i => rows[i].IsVisible)) boxes[i].IsChecked = false; };

        var filters = new StackPanel { Spacing = 12, Margin = new Thickness(12), Children = {
            search, ScoutField("Trạng thái", statusList), ScoutField("Vị trí áp dụng", position), ScoutField("Vai trò", role), ScoutField("Phong cách chơi", style),
            ScoutField("Nhóm thói quen", groupFilter), reset } };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(4, 0, 4, 6) };
        header.Children.Add(count);
        var fitHeader = new TextBlock { Text = "Phù hợp", FontSize = 11.5, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(fitHeader, "Trung bình các thuộc tính liên quan của thói quen, thang 0–100. Rê chuột lên từng dòng để xem chi tiết.");
        Grid.SetColumn(fitHeader, 1); header.Children.Add(fitHeader);
        var results = new StackPanel { Spacing = 10, Children = { ConceptUi.Card("Thói quen thi đấu", new StackPanel { Margin = new Thickness(8), Children = { header, list } }), clear } };
        foreach (var box in boxes) box.IsCheckedChanged += (_, _) => Changed();
        for (int index = 0; index < chipButtons.Length; index++) { int chosen = index; chipButtons[index].Click += (_, _) => { statusIndex = chosen; Advise(false); }; }
        Roles(); Advise(true);
        return new ConceptDashboard { Children = { ConceptUi.Card("Bộ lọc thói quen", filters), results, ConceptUi.Card("Đánh giá & Gợi ý", advice) } };
    }
}
