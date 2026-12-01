using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    readonly ContentControl playerEmptyState = new()
    {
        IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 48, 14, 0),
        Content = ScreenLayout.Empty("Chưa có dữ liệu cầu thủ", "Bấm Tải dữ liệu Game sau khi mở save trong FM."),
    };
    internal static readonly (string Key, string Title, string[] Sections)[] PlayerGroups = [
        ("Information", "Thông tin chung", ["Information", "Attributes", "Make Wonderkid", "Positions", "Hidden", "Personal", "Injury", "Unavailability", "Preferred Moves", "Contract", "Move to club", "Future Transfer", "Transfer Proposals", "Swap Player", "Work Permit", "Promises", "Relationships", "Languages", "Career Plans", "Notes"]),
        ("Analysis", "Phân tích & Tuyển trạch", ["Scout Report", "Role Scores", "Potential Scout", "Comparison"]),
        ("Development", "Phát triển cầu thủ", ["Development Forecast"]),
        ("Management", "Quản lý nâng cao", ["Actions", "Clone Center", "Swap National Call Up"]),
    ];
    internal static string PlayerGroupKey(string key) => PlayerGroups.FirstOrDefault(g => g.Sections.Contains(key)).Key ?? key;

    List<SectionHost.Section> GroupPlayerSections(List<SectionHost.Section> sections, string? requested)
    {
        var grouped = new List<SectionHost.Section>();
        foreach (var group in PlayerGroups)
        {
            var children = group.Sections.Where(key => key != "Positions").Select(key => sections.FirstOrDefault(s => s.Key == key)).OfType<SectionHost.Section>().ToArray();
            if (children.Length == 0) continue;
            if (group.Key == "Information") { grouped.Add(new(group.Key, group.Title, () => children[0].Body)); continue; }
            // A re-render (after picking a comparison player, a save…) keeps the child tab that was open.
            int start = Array.FindIndex(children, s => s.Key == requested);
            if (start < 0) start = groupPage.GetValueOrDefault(group.Key);
            string key = group.Key;
            grouped.Add(new(group.Key, group.Title, () => WorkspaceTabs.Create(children.Select(s => new WorkspaceTabs.Page(s.Title, () => s.Body, s.Key)).ToArray(),
                Math.Clamp(start, 0, children.Length - 1), index => groupPage[key] = index, underline: true)));
        }
        return grouped;
    }
    readonly Dictionary<string, int> groupPage = [];
    /// <summary>Second-level tab per information page, kept when the page is rebuilt after Apply, Random or a legend.</summary>
    readonly Dictionary<string, int> subPage = [];

    /// <summary>Nationality, international record (staged like other scalars) and the existing work-permit editor.</summary>
    Control NationalityRegistrationPage(PlayerRecord player, Control workPermit)
    {
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*"), RowSpacing = 8, ColumnSpacing = 12, Margin = new Thickness(14, 12) };
        void Row(string label, Control value)
        {
            int r = form.RowDefinitions.Count; form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, FontSize = 12.5, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, r); Grid.SetRow(value, r); Grid.SetColumn(value, 1);
            value.HorizontalAlignment = HorizontalAlignment.Left;
            form.Children.Add(text); form.Children.Add(value);
        }
        Row("Quốc tịch", new TextBlock { Text = player.NationalityName.Length > 0 ? player.NationalityName : "Chưa xác định", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary });
        IReadOnlyDictionary<PlayerField, long> values = new Dictionary<PlayerField, long>();
        if (backend.State.Status == ConnectionStatus.Connected) try { values = backend.Session.PlayerFields.ReadAll(player); } catch (Exception) { }
        foreach (var (field, label) in new[] { (PlayerField.Caps, "Số trận quốc tế"), (PlayerField.InternationalGoals, "Bàn thắng quốc tế"), (PlayerField.SubCaps, "Số trận đội trẻ"), (PlayerField.SubGoals, "Bàn thắng đội trẻ") })
        {
            var d = SquadScalarDefinitions.Descriptors.First(x => x.Field == field);
            if (!values.TryGetValue(field, out long before)) { Row(label, new TextBlock { Text = "Chưa đọc được", FontSize = 12.5, Foreground = UiKit.TextMuted }); continue; }
            long current = playerScalarDrafts.GetValueOrDefault(player.Address)?.TryGetValue(field, out var pending) == true ? pending.Value : before;
            var number = new NumericUpDown { Minimum = d.Min, Maximum = d.Max, Value = current, Width = 110, ShowButtonSpinner = false, IsReadOnly = !backend.Session.CanWrite, HorizontalContentAlignment = HorizontalAlignment.Center };
            number.ValueChanged += (_, e) => { if (!updating && e.NewValue is { } v) StageScalarChange(player, field, before, (long)v); };
            scalarInputs[(player.Address, field)] = number;
            Row(label, number);
        }
        var permit = new StackPanel { Spacing = 8, Margin = new Thickness(12), Children = {
            ScoutText("Các quốc gia đã cấp hoặc từ chối giấy phép lao động cho cầu thủ. Danh sách trống nghĩa là game không lưu giấy phép nào cho cầu thủ này."), workPermit } };
        return new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 380, Gap = 16, Children = {
            ConceptUi.Card("Quốc tịch & Đội tuyển", form), ConceptUi.Card("Giấy phép lao động", permit) } };
    }

    readonly Dictionary<ulong, int> informationPage = [];
    internal static readonly string[] InformationPages = ["Tổng quan", "Năng lực & Thuộc tính", "Thói quen thi đấu", "Trạng thái thi đấu", "Hồ sơ & Quan hệ", "Hợp đồng & Chuyển nhượng"];
    internal static string[] InformationPath(string key) => key switch
    {
        "Attributes" or "Make Wonderkid" => ["Ability", "Attributes"], "Positions" => ["Ability", "Positions"], "Hidden" => ["Ability", "Hidden"],
        "Preferred Moves" => ["Traits"], "Injury" or "Unavailability" => ["Condition"],
        "Personal" => ["Profile", "Personal"], "Notes" => ["Profile", "Career Plans"],
        "Languages" or "Relationships" or "Career Plans" or "Work Permit" => ["Profile", key],
        "Contract" or "Move to club" or "Future Transfer" or "Transfer Proposals" or "Swap Player" or "Promises" => ["Transfers", key],
        _ => ["Overview"],
    };

    Control InformationWorkspace(PlayerRecord player, PlayerDraft draft, string? requested = null, Func<string, Control?>? nativeSection = null)
    {
        var originalOverview = (Grid)InformationSection(player);
        var personalColumn = originalOverview.Children.OfType<StackPanel>().Single(c => Grid.GetColumn(c) == 0);
        var personalEditor = personalColumn.Children[0]; personalColumn.Children.Remove(personalEditor);
        personalEditor.Width = double.NaN; personalEditor.MaxWidth = 580;
        // The overview shows read-only highlights; the one set of attribute editors lives on the attributes page.
        var overviewPage = ConceptPlayerOverview(player, draft, () => NavigatePlayerSection("Personal"));
        var attributeColumns = originalOverview.Children.OfType<StackPanel>().Where(c => Grid.GetColumn(c) > 0).ToArray();
        var attributes = new AdaptiveColumns { MaximumColumns = 3, MinimumColumnWidth = 240, Gap = 18 };
        var hidden = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 280, Gap = 18 };
        foreach (var column in attributeColumns)
        {
            if (column.Children.Count >= 2)
            {
                var extra = column.Children[1]; column.Children.Remove(extra);
                hidden.Children.Add(extra);
            }
            originalOverview.Children.Remove(column); attributes.Children.Add(column);
        }
        Control Native(string key) => nativeSection?.Invoke(key) ?? ScreenLayout.Empty("Chưa có dữ liệu", "Mục này chưa có dữ liệu trong phiên hiện tại.");
        Control NativeTabs(params (string Key, string Title)[] items) => WorkspaceTabs.Create(items
            .Where(i => i.Key == "Future Transfer" ? HasFutureTransfer(player)
                : i.Key != "Transfer Proposals" || HasTransferProposals(player))
            .Select(i => new WorkspaceTabs.Page(i.Title, () => Native(i.Key), i.Key)).ToArray(), subPage.GetValueOrDefault("Transfers"), i => subPage["Transfers"] = i, underline: true);
        var pages = new WorkspaceTabs.Page[] {
            new(InformationPages[0], () => overviewPage, "Overview"),
            new(InformationPages[1], () => WorkspaceTabs.Create(new[] {
                new WorkspaceTabs.Page("Thuộc tính", () => new StackPanel { Spacing = 14, Children = { AbilityGeneratorBar(player, draft), attributes } }, "Attributes"),
                new WorkspaceTabs.Page("Chỉ số ẩn & Tính cách", () => new StackPanel { Children = { ScreenLayout.Heading("Chỉ số ẩn & Tính cách", "Tính cách hiện tại: " + Loc.S(ScoutingMetrics.Personality(player).Name)), hidden } }, "Hidden"),
                new WorkspaceTabs.Page("Vị trí & Vai trò", () => new StackPanel { Children = { ScreenLayout.Heading("Vị trí & Vai trò", "Độ quen vị trí dùng thang 1–20; điểm role là đánh giá riêng."), CreatePitch(player, draft) } }, "Positions") }, subPage.GetValueOrDefault("Ability"), i => subPage["Ability"] = i, underline: true), "Ability"),
            new(InformationPages[2], () => Native("Preferred Moves"), "Traits"),
            new(InformationPages[3], () => PlayerConditionWorkspace(player), "Condition"),
            new(InformationPages[4], () => WorkspaceTabs.Create(new[] {
                new WorkspaceTabs.Page("Cá nhân", () => personalEditor, "Personal"),
                new WorkspaceTabs.Page("Quốc tịch & Đăng ký", () => NationalityRegistrationPage(player, Native("Work Permit")), "Work Permit"),
                new WorkspaceTabs.Page("Ngôn ngữ", () => Native("Languages"), "Languages"),
                new WorkspaceTabs.Page("Quan hệ", () => Native("Relationships"), "Relationships"),
                new WorkspaceTabs.Page("Sự nghiệp", () => new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 380, Gap = 14, Children = {
                    Native("Career Plans"), ConceptUi.Card("Ghi chú nội bộ", ScreenLayout.Inset(PlayerNotesWorkspace(player))) } }, "Career Plans") }, subPage.GetValueOrDefault("Profile"), i => subPage["Profile"] = i, underline: true), "Profile"),
            new(InformationPages[5], () => NativeTabs(("Contract", "Hợp đồng"), ("Move to club", "Chuyển CLB"),
                ("Future Transfer", "Chuyển nhượng đã hẹn"), ("Transfer Proposals", "Đề nghị chuyển nhượng"),
                ("Swap Player", "Trao đổi cầu thủ"), ("Promises", "Lời hứa")), "Transfers"),
        };
        var result = WorkspaceTabs.Create(pages, informationPage.GetValueOrDefault(player.Address), index => informationPage[player.Address] = index);
        if (requested is not null) WorkspaceTabs.TrySelectPath(result, InformationPath(requested));
        return result;
    }

    static readonly (PlayerField Field, string Label, string Note)[] ConditionRows = [
        (PlayerField.Condition, "Thể lực (Condition)", "10.000 = 100%"),
        (PlayerField.MatchSharpness, "Cảm giác bóng (Match Sharpness)", "10.000 = 100%"),
        (PlayerField.Jadedness, "Mệt mỏi tích lũy (Jadedness)", "Càng thấp càng tốt"),
        (PlayerField.Morale, "Tinh thần (Morale)", "Ảnh hưởng phong độ"),
    ];
    internal static string ConditionDisplay(PlayerField field, long value) => field switch
    {
        PlayerField.Condition or PlayerField.MatchSharpness => $"{value / 100.0:0.##}%",
        PlayerField.Morale => $"{value}/20",
        _ => value.ToString("N0", Loc.FormatCulture),
    };
    static IBrush ConditionTone(PlayerField field, long value) => UiKit.Brush(field switch
    {
        PlayerField.Condition or PlayerField.MatchSharpness => value >= 9000 ? "#4ADE80" : value >= 7500 ? "#FACC15" : "#F87171",
        PlayerField.Morale => value >= 15 ? "#4ADE80" : value >= 10 ? "#FACC15" : "#F87171",
        _ => "#E2E8F0",
    });

    /// <summary>Draft values the quick actions set: condition and sharpness full, no jadedness, top morale.</summary>
    internal static long RestoredValue(PlayerScalarDescriptor d) => d.Field == PlayerField.Jadedness ? 0 : d.Max;

    Control PlayerConditionWorkspace(PlayerRecord player)
    {
        if (backend.State.Status != ConnectionStatus.Connected) return ScoutText("Tải dữ liệu Game để xem tình trạng.");
        var values = backend.Session.PlayerFields.ReadAll(player);
        bool canWrite = backend.Session.CanWrite;

        // Values table: one row per readable field.
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,110,90,110,1.4*"), ColumnSpacing = 12, RowSpacing = 8, Margin = new Thickness(12) };
        int row = 0;
        void Cell(Control control, int column) { Grid.SetRow(control, row); Grid.SetColumn(control, column); table.Children.Add(control); }
        table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        foreach (var (title, column) in new[] { ("Chỉ số", 0), ("Giá trị (game)", 1), ("Hiển thị", 2), ("Phạm vi", 3), ("Ghi chú", 4) })
            Cell(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextMuted }, column);
        var known = new List<PlayerScalarDescriptor>();
        foreach (var (field, label, note) in ConditionRows)
        {
            var d = SquadScalarDefinitions.Descriptors.First(x => x.Field == field);
            if (!values.TryGetValue(field, out long before)) continue;
            known.Add(d);
            long current = playerScalarDrafts.GetValueOrDefault(player.Address)?.TryGetValue(field, out var pending) == true ? pending.Value : before;
            row++; table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var number = new NumericUpDown { Minimum = d.Min, Maximum = d.Max, Value = current, ShowButtonSpinner = false, IsReadOnly = !canWrite,
                FontSize = 14, FontWeight = FontWeight.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 32 };
            var shown = new TextBlock { Text = ConditionDisplay(field, current), FontSize = 14, FontWeight = FontWeight.Bold, Foreground = ConditionTone(field, current), VerticalAlignment = VerticalAlignment.Center };
            number.ValueChanged += (_, e) =>
            {
                if (e.NewValue is not { } v) return;
                shown.Text = ConditionDisplay(field, (long)v); shown.Foreground = ConditionTone(field, (long)v);
                if (!updating) StageScalarChange(player, field, before, (long)v);
            };
            scalarInputs[(player.Address, field)] = number;
            Cell(new TextBlock { Text = label, FontSize = 13, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }, 0);
            Cell(number, 1); Cell(shown, 2);
            Cell(new TextBlock { Text = $"{d.Min:N0} – {d.Max:N0}", FontSize = 12.5, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, 3);
            Cell(new TextBlock { Text = note, FontSize = 12, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }, 4);
        }
        Control valuesBody = known.Count > 0 ? table : ScreenLayout.Empty("Chưa đọc được chỉ số", "Bản game này chưa có bộ đọc cho các chỉ số thể trạng.");
        var valuesCard = ConceptUi.Card("Thể trạng & Phong độ", valuesBody);

        // Quick actions only stage drafts; Apply writes them.
        void Stage(params PlayerField[] fields)
        {
            foreach (var d in known.Where(d => fields.Contains(d.Field)))
                SetScalarDraft(player, d.Field, values[d.Field], RestoredValue(d));
            status.Text = "Đã đưa vào bản nháp. Bấm Áp dụng để ghi vào game.";
        }
        Button Quick(string title, string detail, string accent, PlayerField[] fields)
        {
            var button = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), MinHeight = 0, Height = double.NaN,
                IsEnabled = canWrite && fields.Any(f => known.Any(d => d.Field == f)),
                Content = new Border { BorderBrush = UiKit.Brush(accent), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 9),
                    Child = new StackPanel { Spacing = 3, Children = {
                        new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary },
                        new TextBlock { Text = detail, FontSize = 12, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap } } } } };
            button.Click += (_, _) => Stage(fields);
            return button;
        }
        var quick = new StackPanel { Spacing = 8, Margin = new Thickness(12), Children = {
            Quick("Phục hồi thể trạng", "Thể lực & cảm giác bóng 100% · mệt mỏi 0", "#4ADE80", [PlayerField.Condition, PlayerField.MatchSharpness, PlayerField.Jadedness]),
            Quick("Khích lệ tinh thần", "Tinh thần 20/20", "#FACC15", [PlayerField.Morale]),
            Quick("Phục hồi toàn diện", "Cả hai thao tác trên. Chấn thương và án không thể thi đấu xử lý ở bên dưới", "#38BDF8", [PlayerField.Condition, PlayerField.MatchSharpness, PlayerField.Jadedness, PlayerField.Morale]),
            ScoutText("Thao tác chỉ đưa vào bản nháp. Bấm Áp dụng để ghi vào game.") } };
        var quickCard = ConceptUi.Card("Thao tác nhanh", quick);

        var top = new Grid { ColumnSpacing = 14, RowSpacing = 14 };
        top.Children.Add(valuesCard); top.Children.Add(quickCard);
        bool? wideBefore = null;
        void Reflow(double width)
        {
            bool wide = width >= 900;
            if (wide == wideBefore) return; wideBefore = wide;
            top.ColumnDefinitions = new ColumnDefinitions(wide ? "1.7*,*" : "*");
            top.RowDefinitions = new RowDefinitions(wide ? "Auto" : "Auto,Auto");
            Grid.SetColumn(quickCard, wide ? 1 : 0); Grid.SetRow(quickCard, wide ? 0 : 1);
        }
        top.SizeChanged += (_, _) => Reflow(top.Bounds.Width); Reflow(1100);

        var lists = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 420, Gap = 14, Children = {
            ConceptUi.Card("Chấn thương", ScreenLayout.Inset(InjuryPanel(player))),
            ConceptUi.Card("Không thể thi đấu & án phạt", ScreenLayout.Inset(UnavailabilityPanel(player))) } };
        return new StackPanel { Spacing = 14, Children = { top, lists } };
    }

    readonly Dictionary<int, string> noteDrafts = [];
    static string NotePath(int id) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "notes", $"{id}.txt");
    Control PlayerNotesWorkspace(PlayerRecord player)
    {
        if (player.Id is not { } id) return ScoutText("Chưa có ID cầu thủ để lưu ghi chú.");
        string before;
        try { before = File.Exists(NotePath(id)) ? File.ReadAllText(NotePath(id)) : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ScoutText(UserMessage.For(ex)); }
        var input = new TextBox { Text = noteDrafts.GetValueOrDefault(id, before), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 260, Watermark = "Ghi chú tuyển trạch của bạn…" };
        input.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            if (input.Text == before) noteDrafts.Remove(id); else noteDrafts[id] = input.Text ?? "";
            MarkSection(player, "Information", noteDrafts.ContainsKey(id)); UpdateScalarDraftState(player);
        };
        string Count() => $"{input.Text?.Length ?? 0:N0} ký tự · lưu trên máy theo ID cầu thủ khi Áp dụng, không ghi vào save FM";
        var count = ScoutText(Count());
        input.TextChanged += (_, _) => count.Text = Count();
        return new StackPanel { Spacing = 8, Children = { input, count } };
    }
    void SavePlayerNote()
    {
        if (selected?.Id is not { } id || !noteDrafts.TryGetValue(id, out var text)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(NotePath(id))!);
        File.WriteAllText(NotePath(id), text); noteDrafts.Remove(id);
        status.Text = "Đã lưu ghi chú trên máy.";
    }
}
