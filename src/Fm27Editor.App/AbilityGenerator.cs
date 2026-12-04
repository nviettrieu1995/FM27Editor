using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Make Wonderkid folded into the attributes page: set once, then press Random as often as wanted. Each press stages a
/// new plan in the shared draft; nothing is written until Apply. "Like a legend" copies a historical preset's ratings.
/// </summary>
public sealed partial class MainWindow
{
    internal sealed record GeneratorSettings(int MinCa, int MaxCa, int Pa, PlayerPosition Position, string RoleCode, TacticalStyle Style, bool Traits);
    readonly Dictionary<ulong, GeneratorSettings> generatorSettings = [];

    /// <summary>Starts from the player: CA from now up to PA, PA kept, best position and its best role.</summary>
    internal static GeneratorSettings DefaultGenerator(PlayerRecord player)
    {
        int pa = player.PotentialAbility is >= 1 and <= 200 ? Math.Max(player.PotentialAbility, player.CurrentAbility) : player.CurrentAbility;
        var position = Enum.GetValues<PlayerPosition>().OrderByDescending(player.Position).First();
        var role = TacticalScout.RolesFor(position).OrderByDescending(r => RoleScores.Evaluate(r, player)).First();
        return new(Math.Clamp((int)player.CurrentAbility, 1, pa), pa, pa, position, role.Code, TacticalStyle.Balanced, true);
    }

    static string GeneratorSummary(GeneratorSettings s) =>
        $"CA {s.MinCa}–{s.MaxCa} · PA {s.Pa} · {WonderkidRoleGuide.PositionName(s.Position)} · {(RoleScores.All.FirstOrDefault(r => r.Code == s.RoleCode) is { } r ? WonderkidRoleGuide.Name(r) : s.RoleCode)} · {StyleName(s.Style)}{(s.Traits ? Loc.T(" · with traits", " · kèm thói quen") : "")}";

    Control AbilityGeneratorBar(PlayerRecord player, PlayerDraft draft)
    {
        var settings = generatorSettings.GetValueOrDefault(player.Address) ?? DefaultGenerator(player);
        bool canWrite = backend.State.Status == ConnectionStatus.Connected && backend.Session.CanWrite;
        var summary = new TextBlock { Text = GeneratorSummary(settings), FontSize = 12.5, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var random = new Button { Content = Loc.T("Random", "Ngẫu nhiên"), Classes = { "accent" }, MinWidth = 96, IsEnabled = canWrite };
        ToolTip.SetTip(random, Loc.T("Builds a new set of attributes from your settings and puts it in the draft. Press again for another set; nothing is written until Apply.", "Tạo bộ chỉ số mới theo thiết lập rồi đưa vào bản nháp. Bấm lần nữa để ra bộ khác; chỉ ghi vào game khi bấm Áp dụng."));
        random.Click += (_, _) => RandomAbilities(player, draft, settings);
        var setup = new Button { Content = Loc.T("Settings…", "Thiết lập…") };
        setup.Click += async (_, _) =>
        {
            try
            {
                if (await EditGeneratorAsync(player, settings) is not { } chosen) return;
                settings = chosen; generatorSettings[player.Address] = chosen; summary.Text = GeneratorSummary(chosen);
            }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        var legend = new Button { Content = Loc.T("Like a legend…", "Giống huyền thoại…"), IsEnabled = canWrite };
        ToolTip.SetTip(legend, Loc.T("Copies a legend's attributes, positions, personality, CA/PA and preferred moves. Height and appearance stay the same.", "Chép chỉ số, vị trí, tính cách, CA/PA và thói quen thi đấu của một huyền thoại. Chiều cao và ngoại hình giữ nguyên."));
        legend.Click += async (_, _) =>
        {
            try { await PickLegendAsync(player, draft); }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), ColumnSpacing = 10 };
        var title = new TextBlock { Text = Loc.T("Generate", "Tạo chỉ số"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(title);
        Grid.SetColumn(summary, 1); row.Children.Add(summary);
        Grid.SetColumn(setup, 2); row.Children.Add(setup);
        Grid.SetColumn(legend, 3); row.Children.Add(legend);
        Grid.SetColumn(random, 4); row.Children.Add(random);
        var body = new StackPanel { Spacing = 6, Children = { row } };
        if (draft.Legend is { } pending)
        {
            var clear = new Button { Content = Loc.T("Drop legend", "Bỏ huyền thoại"), Padding = new Thickness(8, 2) };
            clear.Click += (_, _) => StageLegend(player, draft, null);
            body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = {
                new TextBlock { Text = Loc.T($"Following legend: {pending.Name} (CA {pending.CurrentAbility} / PA {pending.PotentialAbility})", $"Đang theo huyền thoại: {pending.Name} (CA {pending.CurrentAbility} / PA {pending.PotentialAbility})"), FontSize = 12.5, Foreground = UiKit.Brush("#C084FC"), VerticalAlignment = VerticalAlignment.Center }, clear } });
        }
        return new Border { Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Child = body };
    }

    void RandomAbilities(PlayerRecord player, PlayerDraft draft, GeneratorSettings s)
    {
        try
        {
            if (draft.Legend is not null) draft.SetLegend(null);
            var role = RoleScores.All.Single(r => r.Code == s.RoleCode);
            var snapshot = draft.PreviewPlayer();
            var plan = WonderkidGenerator.Generate(snapshot, role, s.Position, new(s.MinCa, s.MaxCa), s.Pa, Random.Shared.Next(), s.Style, draft.Original);
            draft.StageWonderkid(plan, s.Traits ? player.PreferredMoveBits : null);
            MarkSection(player, "Information", true); pendingSection = "Attributes"; RenderEditor();
            status.Text = Loc.T($"New set: CA {plan.CurrentAbility} · PA {plan.PotentialAbility} · RCA {plan.RecommendedAbility}. Press Random for another, Apply to write.", $"Bộ mới: CA {plan.CurrentAbility} · PA {plan.PotentialAbility} · RCA {plan.RecommendedAbility}. Bấm Random để đổi, Áp dụng để ghi.");
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    void StageLegend(PlayerRecord player, PlayerDraft draft, PlayerLegend? legend)
    {
        if (selected?.Address != player.Address || !drafts.TryGetValue(player.Address, out var current) || !ReferenceEquals(current, draft)) return;
        try
        {
            draft.SetLegend(legend);
            MarkSection(player, "Information", draft.Count > 0); pendingSection = "Attributes"; RenderEditor();
            status.Text = legend is null ? Loc.T("Legend removed from the draft.", "Đã bỏ huyền thoại khỏi bản nháp.") : Loc.T($"Picked {legend.Name}. Press Apply to write.", $"Đã chọn {legend.Name}. Bấm Áp dụng để ghi.");
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    async Task PickLegendAsync(PlayerRecord player, PlayerDraft draft)
    {
        var presets = PlayerLegends.All;
        var groups = presets.Select(p => p.Group).Distinct().ToArray();
        var labels = new[] { Loc.S("All position groups") }.Concat(groups.Select(Loc.S)).ToArray();
        var preset = await PickerDialog.ShowGrouped<PlayerLegend>(this, Loc.T("Like a legend", "Giống huyền thoại"), labels, (query, group) =>
            presets.Where(p => group == 0 || p.Group == groups[group - 1])
                .Select(p => (Preset: p, Score: PickerSearch.Score(query, p.Name, id: p.Id)))
                .Where(p => p.Score >= 0).OrderByDescending(p => p.Score).ThenBy(p => p.Preset.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => (LegendLabel(p.Preset), p.Preset)).ToArray(), Loc.T("Search legends…", "Tìm huyền thoại…"), Loc.T("Choose", "Chọn"));
        if (preset is not null)
        {
            StageLegend(player, draft, preset);
        }
    }

    async Task<GeneratorSettings?> EditGeneratorAsync(PlayerRecord player, GeneratorSettings current)
    {
        NumericUpDown Number(int value) => new() { Minimum = 1, Maximum = 200, Value = value, Width = 90, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Center };
        var minCa = Number(current.MinCa); var maxCa = Number(current.MaxCa); var pa = Number(current.Pa);
        var positions = Enum.GetValues<PlayerPosition>();
        var position = new ComboBox { ItemsSource = positions, SelectedItem = current.Position, MinWidth = 260 };
        var role = new ComboBox { MinWidth = 260 };
        role.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RoleDefinition>((r, _) => new TextBlock { Text = r is null ? "" : $"{WonderkidRoleGuide.Name(r)} · {r.Code}" });
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = current.Style, MinWidth = 260 };
        ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(style);
        var traits = new CheckBox { Content = Loc.T("Add role-based preferred moves", "Thêm thói quen hợp vai trò"), IsChecked = current.Traits };
        void Roles(string? keep)
        {
            var list = TacticalScout.RolesFor((PlayerPosition)position.SelectedItem!).ToArray();
            role.ItemsSource = list; role.SelectedItem = list.FirstOrDefault(r => r.Code == keep) ?? list.OrderByDescending(r => RoleScores.Evaluate(r, player)).FirstOrDefault();
        }
        Roles(current.RoleCode);
        position.SelectionChanged += (_, _) => Roles(null);
        var error = new TextBlock { Foreground = UiKit.Brush("#F87171"), TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*"), RowSpacing = 10, ColumnSpacing = 12 };
        void Row(string label, Control value)
        {
            int r = form.RowDefinitions.Count; form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextSecondary };
            Grid.SetRow(text, r); Grid.SetRow(value, r); Grid.SetColumn(value, 1); value.HorizontalAlignment = HorizontalAlignment.Left;
            form.Children.Add(text); form.Children.Add(value);
        }
        Row(Loc.T("CA from – to", "CA từ – đến"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { minCa, new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center }, maxCa } });
        Row("PA", pa);
        Row(Loc.T("Position", "Vị trí"), position); Row(Loc.T("Role", "Vai trò"), role); Row(Loc.T("Style", "Lối đá"), style); Row("", traits);
        var ok = new Button { Content = Loc.T("Save settings", "Lưu thiết lập"), Classes = { "accent" } }; var cancel = new Button { Content = Loc.T("Cancel", "Hủy") };
        var reset = new Button { Content = Loc.T("Default", "Mặc định") };
        var dialog = new Window { Title = Loc.T("Generator settings", "Thiết lập tạo chỉ số"), Width = 480, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = UiKit.Brush("#141020"),
            Content = new StackPanel { Margin = new Thickness(18), Spacing = 14, Children = { form, error,
                new TextBlock { Text = Loc.T("By default PA stays as it is. Max CA can't go above PA.", "Mặc định giữ nguyên PA. CA tối đa không được cao hơn PA."), FontSize = 12, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { reset, cancel, ok } } } } };
        GeneratorSettings? result = null;
        reset.Click += (_, _) => { var d = DefaultGenerator(player); minCa.Value = d.MinCa; maxCa.Value = d.MaxCa; pa.Value = d.Pa; position.SelectedItem = d.Position; Roles(d.RoleCode); style.SelectedItem = d.Style; traits.IsChecked = d.Traits; };
        cancel.Click += (_, _) => dialog.Close();
        ok.Click += (_, _) =>
        {
            int lo = (int)(minCa.Value ?? 0), hi = (int)(maxCa.Value ?? 0), p = (int)(pa.Value ?? 0);
            string? problem = lo > hi ? Loc.T("\"CA from\" must be less than or equal to \"CA to\".", "CA \"từ\" phải nhỏ hơn hoặc bằng CA \"đến\".") : hi > p ? Loc.T("\"CA to\" can't be above PA.", "CA \"đến\" không được cao hơn PA.") : role.SelectedItem is null ? Loc.T("Choose a role.", "Chọn vai trò.") : null;
            if (problem is not null) { error.Text = problem; error.IsVisible = true; return; }
            result = new(lo, hi, p, (PlayerPosition)position.SelectedItem!, ((RoleDefinition)role.SelectedItem!).Code, (TacticalStyle)style.SelectedItem!, traits.IsChecked == true);
            dialog.Close();
        };
        await dialog.ShowDialog(this);
        return result;
    }
}
