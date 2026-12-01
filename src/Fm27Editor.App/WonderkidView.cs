using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record WonderkidAttributeRow(string Attribute, int Before, int After);
    static TextBlock ScoutText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary, Margin = new Thickness(0, 4) };
    static NumericUpDown ScoutNumber(int min, int max, int value) => new() { Minimum = min, Maximum = max, Value = value, Width = 85, ShowButtonSpinner = false };
    static Control ScoutField(string name, Control input) => new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 12, 8), Children = { new TextBlock { Text = name, FontSize = 12, Foreground = UiKit.TextMuted }, input } };
    static void ScoutColumn(DataGrid grid, string label, string binding, double width = 90) =>
        grid.Columns.Add(new DataGridTextColumn { Header = label, Binding = new Binding(binding), Width = new DataGridLength(width) });

    Control WonderkidPanel(PlayerRecord player, PlayerDraft draft)
    {
        var current = draft.PreviewPlayer();
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        panel.Children.Add(ScreenLayout.Heading("Make Wonderkid", "1. Chọn ngân sách và vai trò   →   2. Xem phương án   →   3. Đưa vào bản nháp"));
        var settings = WonderkidSettingsStore.Load();
        var level = new ComboBox { ItemsSource = Enum.GetValues<BuffLevel>(), SelectedItem = BuffLevel.Normal, MinWidth = 115 };
        var low = ScoutNumber(1, 200, settings[BuffLevel.Normal].Minimum);
        var high = ScoutNumber(1, 200, settings[BuffLevel.Normal].Maximum);
        var pa = ScoutNumber(1, 200, current.PotentialAbility is >= 1 and <= 200 ? current.PotentialAbility : 180);
        var positions = WonderkidRoleGuide.Positions(current);
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.FirstOrDefault(), MinWidth = 290 };
        var duty = new ComboBox { ItemsSource = new[] { "Tất cả nhiệm vụ", "Tấn công", "Hỗ trợ", "Phòng ngự", "Bọc lót", "Dập" }, SelectedIndex = 0, MinWidth = 150 };
        var tacticalStyle = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 155 };
        ScreenLayout.ScoutPicker(tacticalStyle);
        var role = new ComboBox { MinWidth = 420, MaxWidth = 640 };
        var roleExplanation = ScoutText("");
        var suggestedTraits = ScoutText("");
        void ExplainRole()
        {
            if (position.SelectedItem is not WonderkidPositionOption pos || role.SelectedItem is not WonderkidRoleOption chosen) { roleExplanation.Text = "Không có role phù hợp bộ lọc nhiệm vụ này."; suggestedTraits.Text = ""; return; }
            roleExplanation.Text = WonderkidRoleGuide.Explain(current, chosen.Definition, pos.Position, (TacticalStyle)tacticalStyle.SelectedItem!);
            var attrs = Enum.GetValues<PlayerAttribute>().ToDictionary(a => a, current.Attribute);
            ulong suggestions = WonderkidGenerator.Traits(0, chosen.Definition, pos.Position, attrs);
            suggestedTraits.Text = "Traits gợi ý theo role và chỉ số hiện tại: " + string.Join(", ", Enumerable.Range(0, PreferredMovesAccess.Count).Where(i => (suggestions & (1UL << i)) != 0).Select(PreferredMovesLabels.Display)) + ". Phương án random sẽ tính lại theo thuộc tính mới.";
        }
        void RefreshRoles()
        {
            if (position.SelectedItem is not WonderkidPositionOption pos) return;
            var available = TacticalScout.RolesFor(pos.Position).Where(r => duty.SelectedIndex == 0 || WonderkidRoleGuide.Duty(r) == (string)duty.SelectedItem!)
                .Select(r => new WonderkidRoleOption(r, TacticalScout.Rate(current, r, pos.Position, (TacticalStyle)tacticalStyle.SelectedItem!).Score)).OrderByDescending(r => r.Score).ToArray();
            role.ItemsSource = available;
            role.SelectedItem = available.FirstOrDefault(); ExplainRole();
        }
        RefreshRoles();
        var traits = new CheckBox { Content = "Phối traits theo vai trò", IsChecked = true, IsEnabled = player.PreferredMoveBits is not null };
        var form = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var c in new[] { ScoutField("Mức buff", level), ScoutField("CA từ", low), ScoutField("CA đến", high), ScoutField("Trần PA", pa) })
        { c.Margin = new Thickness(0, 0, 12, 0); form.Children.Add(c); }
        panel.Children.Add(form);
        panel.Children.Add(new WrapPanel { Children = { ScoutField("Vị trí sở trường / độ quen", position), ScoutField("Nhiệm vụ", duty), ScoutField("Phong cách tactics tham chiếu", tacticalStyle) } });
        panel.Children.Add(ScoutField("Vai trò — sắp theo mức phù hợp hiện tại", role));
        panel.Children.Add(new Expander { Header = "Xem cách vận hành, chỉ số và traits gợi ý", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = 8, Children = { UiKit.Card("Cách vận hành và bộ thuộc tính", roleExplanation), suggestedTraits } } });
        panel.Children.Add(traits);
        panel.Children.Add(ScoutText("CA tối đa bị giới hạn bởi PA. Thuộc tính được cân theo RCA ước tính; giữ nguyên tuổi, vị trí và hai chân. Chọn role phù hợp vị trí. Save trên thanh công cụ mới ghi vào game."));
        var message = ScoutText(""); panel.Children.Add(message);
        var preview = ToolGrid.Create(); preview.Height = 340;
        ScoutColumn(preview, "Thuộc tính", "Attribute", 220); ScoutColumn(preview, "Hiện tại", "Before"); ScoutColumn(preview, "Dự kiến", "After");
        var traitText = ScoutText("");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var generate = new Button { Content = "Random / xem trước" };
        var stage = new Button { Content = "Đưa vào bản nháp", IsEnabled = false, Classes = { "accent" } };
        var saveSettings = new Button { Content = "Lưu khoảng CA cho mức này" };
        WonderkidPlan? plan = null;
        int previewRevision = -1;
        void Invalidate() { plan = null; stage.IsEnabled = false; preview.ItemsSource = null; traitText.Text = ""; }
        level.SelectionChanged += (_, _) =>
        {
            if (level.SelectedItem is BuffLevel l) { low.Value = settings[l].Minimum; high.Value = settings[l].Maximum; Invalidate(); }
        };
        low.ValueChanged += (_, _) => Invalidate(); high.ValueChanged += (_, _) => Invalidate(); pa.ValueChanged += (_, _) => Invalidate();
        role.SelectionChanged += (_, _) => { ExplainRole(); Invalidate(); }; position.SelectionChanged += (_, _) => { RefreshRoles(); Invalidate(); }; traits.IsCheckedChanged += (_, _) => Invalidate();
        duty.SelectionChanged += (_, _) => { RefreshRoles(); Invalidate(); }; tacticalStyle.SelectionChanged += (_, _) => { RefreshRoles(); Invalidate(); };
        saveSettings.Click += (_, _) =>
        {
            try
            {
                var band = new AbilityBand((int)(low.Value ?? 0), (int)(high.Value ?? 0)); band.Validate();
                settings[(BuffLevel)level.SelectedItem!] = band; WonderkidSettingsStore.Save(settings); message.Text = "Đã lưu settings.";
            }
            catch (Exception ex) { message.Text = UserMessage.For(ex); }
        };
        generate.Click += (_, _) =>
        {
            try
            {
                Invalidate();
                if (position.SelectedItem is not WonderkidPositionOption pos || role.SelectedItem is not WonderkidRoleOption chosen) throw new InvalidOperationException("Chọn vị trí và vai trò.");
                var definition = chosen.Definition;
                var snapshot = draft.PreviewPlayer();
                plan = WonderkidGenerator.Generate(snapshot, definition, pos.Position, new((int)(low.Value ?? 0), (int)(high.Value ?? 0)), (int)(pa.Value ?? 0), Random.Shared.Next(), (TacticalStyle)tacticalStyle.SelectedItem!, draft.Original);
                previewRevision = draft.Revision;
                message.Text = $"CA {snapshot.CurrentAbility} → {plan.CurrentAbility} | PA {snapshot.PotentialAbility} → {plan.PotentialAbility} | RCA {plan.RecommendedAbility}\n{plan.Signature}";
                preview.ItemsSource = plan.Attributes.Select(a => new WonderkidAttributeRow(ScoutingLabels.Attribute(a.Key), snapshot.Attribute(a.Key), a.Value)).ToArray();
                traitText.Text = traits.IsChecked == true ? "Traits dự kiến: " + string.Join(", ", Enumerable.Range(0, PreferredMovesAccess.Count).Where(i => (plan.PreferredMoves & (1UL << i)) != 0).Select(PreferredMovesLabels.Display)) : "Giữ nguyên traits.";
                stage.IsEnabled = true;
            }
            catch (Exception ex) { message.Text = UserMessage.For(ex); }
        };
        stage.Click += (_, _) =>
        {
            try
            {
                if (plan is null || selected?.Address != player.Address || drafts.GetValueOrDefault(player.Address) != draft) return;
                if (previewRevision != draft.Revision) throw new InvalidOperationException("Bản nháp đã thay đổi. Bấm tạo lại preview trước khi áp dụng.");
                draft.StageWonderkid(plan, traits.IsChecked == true ? player.PreferredMoveBits : null);
                MarkSection(player, "Make Wonderkid", true); pendingSection = "Information"; RenderEditor();
                status.Text = "Wonderkid đã vào bản nháp. Bấm Save để áp dụng.";
            }
            catch (Exception ex) { message.Text = UserMessage.For(ex); }
        };
        actions.Children.Add(generate); actions.Children.Add(stage); actions.Children.Add(saveSettings);
        panel.Children.Add(actions); panel.Children.Add(preview); panel.Children.Add(traitText);
        return panel;
    }
}
