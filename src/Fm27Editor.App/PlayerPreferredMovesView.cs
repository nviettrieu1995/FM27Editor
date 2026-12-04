using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    internal static string[] TraitStatusFilters => [Loc.T("All", "Tất cả"), Loc.T("Owned", "Đang có"), Loc.T("Not owned", "Chưa có"), Loc.T("Suggested", "Nên học"), Loc.T("Should remove", "Nên bỏ"), Loc.T("Conflicts", "Xung đột")];
    static (string Text, string Tone) VerdictTag(TraitVerdict verdict) => verdict switch
    {
        TraitVerdict.Recommended => (Loc.T("Suggested", "Nên học"), "#4ADE80"),
        TraitVerdict.Discouraged => (Loc.T("Should remove", "Nên bỏ"), "#FACC15"),
        TraitVerdict.Conflict => (Loc.T("Conflicts", "Xung đột"), "#F87171"),
        _ => ("", "#94A3B8"),
    };
    static Border TagPill(string text, string tone) => new()
    {
        Padding = new Thickness(UiTokens.SpaceSm, UiTokens.SpaceXs), CornerRadius = new CornerRadius(5), BorderBrush = UiKit.Brush(tone), BorderThickness = new Thickness(1),
        IsVisible = text.Length > 0, VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = UiTokens.FontCaption, Foreground = UiKit.Brush(tone) },
    };

    Control PreferredMovesPanel(PlayerRecord player)
    {
        var session = backend.Session;
        var access = new PreferredMovesAccess(session.Memory, session.Profile, session.Game.ModuleBase);
        if (access.Read(player) is not { } current) return ScreenLayout.Empty(Loc.T("Preferred moves couldn't be read", "Chưa đọc được thói quen thi đấu"), Loc.T("Reload game data to check this player. No value was replaced with a default.", "Tải lại dữ liệu Game để kiểm tra cầu thủ này. Không có giá trị nào bị thay bằng mặc định."));
        if (!drafts.TryGetValue(player.Address, out var draft)) drafts[player.Address] = draft = new PlayerDraft(player);
        if (draft.Legend is not null) return ScreenLayout.Empty(Loc.T("Legend draft in progress", "Đang có bản nháp huyền thoại"), Loc.T("Save or drop the legend draft before editing preferred moves.", "Lưu hoặc bỏ bản nháp huyền thoại trước khi sửa thói quen."));
        ulong displayed = draft.WonderkidTraits?.Value ?? current;

        // Filters
        var search = new TextBox { Watermark = Loc.T("Search preferred moves…", "Tìm thói quen…"), HorizontalAlignment = HorizontalAlignment.Stretch, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        int statusIndex = 0;
        var positions = Enum.GetValues<PlayerPosition>();
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.OrderByDescending(player.Position).First(), HorizontalAlignment = HorizontalAlignment.Stretch, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        var role = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, HorizontalAlignment = HorizontalAlignment.Stretch, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        var groupFilter = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(style);
        role.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleDefinition>((r, _) => new TextBlock { Text = r is null ? "" : $"{WonderkidRoleGuide.Name(r)} · {r.Code}", TextTrimming = TextTrimming.CharacterEllipsis });

        // Rows
        var boxes = new CheckBox[PreferredMovesAccess.Count];
        var rows = new Grid[boxes.Length];
        var verdictTags = new Border[boxes.Length];
        var list = new StackPanel { Spacing = 2 };
        var noMatch = ScreenLayout.Empty(Loc.T("No preferred moves found", "Không tìm thấy thói quen nào"), Loc.T("Try another keyword or reset the filters.", "Thử từ khóa khác hoặc đặt lại bộ lọc.")); noMatch.IsVisible = false;
        var count = ScoutText("");
        // Status filters live in the filter card; built once and only relabelled, so keyboard focus survives.
        var statusList = new StackPanel { Spacing = UiTokens.SpaceXs };
        var chipCounts = new TextBlock[TraitStatusFilters.Length];
        var chipButtons = TraitStatusFilters.Select((_, index) =>
        {
            chipCounts[index] = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextMuted };
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            body.Children.Add(new TextBlock { Text = TraitStatusFilters[index], VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(chipCounts[index], 1); body.Children.Add(chipCounts[index]);
            var chip = new Button
            {
                Content = body,
                Height = UiTokens.ControlCompact,
                MinHeight = UiTokens.ControlCompact,
                Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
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
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,96,48"), ColumnSpacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceXs, 2) };
            fitTexts[i] = new TextBlock { FontSize = UiTokens.FontBody, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(fitTexts[i], 3); row.Children.Add(fitTexts[i]);
            row.Children.Add(boxes[i]);
            var category = TagPill(TraitBrowseGroups.Category(i), "#65B4FF"); Grid.SetColumn(category, 1); row.Children.Add(category);
            Grid.SetColumn(verdictTags[i], 2); verdictTags[i].HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(verdictTags[i]);
            rows[i] = row;
        }
        groupFilter.ItemsSource = new[] { Loc.T("All groups", "Tất cả nhóm") }.Concat(Enumerable.Range(0, boxes.Length).Select(TraitBrowseGroups.Category).Distinct()).ToArray(); groupFilter.SelectedIndex = 0;

        // Advice
        var fit = new ContentControl(); var strengths = new ContentControl(); var suggestions = new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm };
        var cautions = new ContentControl(); var changes = new ContentControl();
        Control Section(string title, Control body) => new StackPanel { Spacing = UiTokens.SpaceSm, Children = { new TextBlock { Text = title, FontSize = UiTokens.FontControl, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary }, body } };
        Control Bullets(IEnumerable<string> items, string none)
        {
            var panel = new StackPanel { Spacing = UiTokens.SpaceXs };
            foreach (var item in items) panel.Children.Add(new TextBlock { Text = "• " + item, FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap });
            if (panel.Children.Count == 0) panel.Children.Add(ScoutText(none));
            return panel;
        }
        var advice = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd), Children = {
            fit, Section(Loc.T("Strengths", "Điểm mạnh"), strengths), Section(Loc.T("Worth adding", "Nên học thêm"), suggestions), Section(Loc.T("Watch out", "Cần lưu ý"), cautions), Section(Loc.T("Changes in the draft", "Thay đổi trong bản nháp"), changes),
            ScoutText(Loc.T("Suggested, should-remove and fit % come from each move's related attributes and the role group (the tool's own rule), not the game's judgement. The role is picked by hand because the tool can't read the tactic used in the save yet.", "Nên học, nên bỏ và % phù hợp được tính từ các chỉ số liên quan của từng thói quen và nhóm vai trò (quy ước của tool), không phải đánh giá của game. Vai trò phải chọn tay vì tool chưa đọc được chiến thuật đang dùng trong save.")) } };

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
            count.Text = Loc.T($"{visible} / {boxes.Length} items", $"{visible} / {boxes.Length} mục");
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
                    new TextBlock { Text = Loc.T("Role fit (estimate)", "Độ hợp vai trò (ước tính)"), FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted },
                    new TextBlock { Text = $"{rating.Score:0.0}% · {rating.Grade}", FontSize = 26, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(rating.Score >= 75 ? "#4ADE80" : rating.Score >= 55 ? "#FACC15" : "#F87171") } } };
                var all = r.Primary.Concat(r.Secondary).Distinct().ToArray();
                strengths.Content = Bullets(all.Where(a => snapshot.Attribute(a) >= 15).OrderByDescending(snapshot.Attribute).Take(6).Select(a => $"{AttributeLabel(a)} {snapshot.Attribute(a)}"),
                    Loc.T("No role attribute is 15 or higher yet.", "Chưa có chỉ số nào của vai trò này đạt từ 15 trở lên."));
                var weak = r.Primary.Where(a => snapshot.Attribute(a) < 11).OrderBy(snapshot.Attribute).Select(a => Loc.T($"{AttributeLabel(a)} {snapshot.Attribute(a)}: weak for this role", $"{AttributeLabel(a)} {snapshot.Attribute(a)}: điểm yếu ở vai trò này"));
                var conflicts = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) != 0 && TraitAdvice.ConflictsWith(i, moves).Any())
                    .Select(i => Loc.F(Loc.T("{0} clashes with {1}", "{0} kỵ với {1}"), PreferredMovesLabels.Display(i), string.Join(", ", TraitAdvice.ConflictsWith(i, moves).Select(PreferredMovesLabels.Display))));
                var poor = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) != 0 && (discouraged >> i & 1) != 0 && !TraitAdvice.ConflictsWith(i, moves).Any())
                    .Select(i => TraitAdvice.Fit(snapshot, i) is { } f ? Loc.T($"{PreferredMovesLabels.Display(i)}: related attributes only reach {f:0}%", $"{PreferredMovesLabels.Display(i)}: chỉ số liên quan mới đạt {f:0}%") : Loc.T($"{PreferredMovesLabels.Display(i)}: unhelpful move", $"{PreferredMovesLabels.Display(i)}: thói quen gây bất lợi"));
                cautions.Content = Bullets(weak.Concat(conflicts).Concat(poor).Distinct(), Loc.T("No notable weakness or unhelpful moves.", "Không có điểm yếu hay thói quen bất lợi đáng kể."));
            }
            else { recommended = discouraged = 0; fit.Content = ScoutText(Loc.T("No roles to rate for this position yet.", "Vị trí này chưa có vai trò để chấm.")); strengths.Content = cautions.Content = null; }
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
                    ? Loc.T("Fit based on: ", "Độ hợp dựa trên:") + string.Join(", ", profile.Basis.Select(a => $"{AttributeLabel(a)} {snapshot.Attribute(a)}"))
                    : Loc.T("This move isn't tied to specific attributes.", "Thói quen này không gắn với chỉ số cụ thể nào."));
            }
            suggestions.Children.Clear();
            foreach (int i in Enumerable.Range(0, boxes.Length).Where(i => (recommended >> i & 1) != 0 && (moves >> i & 1) == 0))
            {
                int bit = i;
                var add = new Button
                {
                    Content = $"+ {PreferredMovesLabels.Display(i)}",
                    Height = UiTokens.ControlCompact,
                    MinHeight = UiTokens.ControlCompact,
                    Padding = new Thickness(UiTokens.SpaceSm, UiTokens.SpaceXs),
                    IsEnabled = session.CanWrite,
                };
                add.Click += (_, _) => boxes[bit].IsChecked = true;
                suggestions.Children.Add(add);
            }
            if (suggestions.Children.Count == 0) suggestions.Children.Add(ScoutText(Loc.T("Already has all suggested moves for this role.", "Đã có đủ các thói quen nên có cho vai trò này.")));
            var added = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) != 0 && (current >> i & 1) == 0).Select(PreferredMovesLabels.Display).ToArray();
            var removed = Enumerable.Range(0, boxes.Length).Where(i => (moves >> i & 1) == 0 && (current >> i & 1) != 0).Select(PreferredMovesLabels.Display).ToArray();
            changes.Content = added.Length + removed.Length == 0 ? ScoutText(Loc.T("No change from the game.", "Chưa có gì khác so với game."))
                : Bullets(added.Select(a => Loc.T("Add: ", "Thêm:") + a).Concat(removed.Select(r => Loc.T("Remove: ", "Bỏ:") + r)), "");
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
        search.KeyDown += (_, e) => { if (e.Key == Key.Escape) { search.Text = ""; e.Handled = true; } };
        var reset = new Button
        {
            Content = Loc.T("Reset filters", "Đặt lại bộ lọc"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        reset.Click += (_, _) => { search.Text = ""; statusIndex = 0; groupFilter.SelectedIndex = 0; Advise(false); };
        var clear = new Button
        {
            Content = Loc.T("Untick visible items", "Bỏ chọn các mục đang hiện"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs),
            IsEnabled = session.CanWrite,
        };
        clear.Click += (_, _) => { foreach (int i in Enumerable.Range(0, boxes.Length).Where(i => rows[i].IsVisible)) boxes[i].IsChecked = false; };

        var filters = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd), Children = {
            search, ScoutField(Loc.T("Status", "Trạng thái"), statusList), ScoutField(Loc.T("Position", "Vị trí"), position), ScoutField(Loc.T("Role", "Vai trò"), role), ScoutField(Loc.T("Play style", "Lối đá"), style),
            ScoutField(Loc.T("Move group", "Nhóm thói quen"), groupFilter), reset } };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(UiTokens.SpaceXs, 0, UiTokens.SpaceXs, UiTokens.SpaceSm) };
        header.Children.Add(count);
        var fitHeader = new TextBlock { Text = Loc.T("Fit", "Độ hợp"), FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(fitHeader, Loc.T("Average of the move's related attributes, on a 0–100 scale. Hover a row for details.", "Trung bình các chỉ số liên quan của thói quen, thang 0–100. Rê chuột lên từng dòng để xem chi tiết."));
        Grid.SetColumn(fitHeader, 1); header.Children.Add(fitHeader);
        var listScroll = new ScrollViewer
        {
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = list,
        };
        var resultsTitle = Loc.T("Preferred moves", "Thói quen thi đấu");
        var results = UiKit.Card(
            resultsTitle,
            new StackPanel { Margin = new Thickness(UiTokens.SpaceSm), Children = { header, listScroll } },
            customTitle: new TextBlock { Text = resultsTitle, FontSize = UiTokens.FontSection, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center },
            rightHeader: clear);
        foreach (var box in boxes) box.IsCheckedChanged += (_, _) => Changed();
        for (int index = 0; index < chipButtons.Length; index++) { int chosen = index; chipButtons[index].Click += (_, _) => { statusIndex = chosen; Advise(false); }; }
        Roles(); Advise(true);
        return new ConceptDashboard { Children = { ConceptUi.Card(Loc.T("Move filters", "Bộ lọc thói quen"), filters), results, ConceptUi.Card(Loc.T("Assessment & tips", "Đánh giá & Gợi ý"), advice) } };
    }
}
