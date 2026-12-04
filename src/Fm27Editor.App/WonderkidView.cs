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
    static TextBlock ScoutText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary, Margin = new Thickness(0, UiTokens.SpaceXs) };
    static NumericUpDown ScoutNumber(int min, int max, int value) => new() { Minimum = min, Maximum = max, Value = value, Width = 85, ShowButtonSpinner = false };
    static Control ScoutField(string name, Control input) => new StackPanel { Spacing = UiTokens.SpaceXs, Margin = new Thickness(0, 0, UiTokens.SpaceMd, UiTokens.SpaceSm), Children = { new TextBlock { Text = name, FontSize = 12, Foreground = UiKit.TextMuted }, input } };
    static void ScoutColumn(DataGrid grid, string label, string binding, double width = 90) =>
        grid.Columns.Add(new DataGridTextColumn { Header = label, Binding = new Binding(binding), Width = new DataGridLength(width) });

    Control WonderkidPanel(PlayerRecord player, PlayerDraft draft)
    {
        var current = draft.PreviewPlayer();
        var panel = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
        panel.Children.Add(ScreenLayout.Heading("Make Wonderkid", Loc.T("1. Pick budget and role   →   2. Preview   →   3. Put in draft", "1. Chọn ngân sách và vai trò   →   2. Xem trước   →   3. Đưa vào bản nháp")));
        var settings = WonderkidSettingsStore.Load();
        var level = new ComboBox { ItemsSource = Enum.GetValues<BuffLevel>(), SelectedItem = BuffLevel.Normal, MinWidth = 115 };
        var low = ScoutNumber(1, 200, settings[BuffLevel.Normal].Minimum);
        var high = ScoutNumber(1, 200, settings[BuffLevel.Normal].Maximum);
        var pa = ScoutNumber(1, 200, current.PotentialAbility is >= 1 and <= 200 ? current.PotentialAbility : 180);
        var positions = WonderkidRoleGuide.Positions(current);
        var position = new ComboBox { ItemsSource = positions, SelectedItem = positions.FirstOrDefault(), MinWidth = 290 };
        var duty = new ComboBox { ItemsSource = new[] { Loc.T("All duties", "Tất cả nhiệm vụ"), Loc.T("Attack", "Tấn công"), Loc.T("Support", "Hỗ trợ"), Loc.T("Defence", "Phòng ngự"), Loc.T("Cover", "Bọc lót"), Loc.T("Stopper", "Dâng lên dập") }, SelectedIndex = 0, MinWidth = 150 };
        var tacticalStyle = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 155 };
        ScreenLayout.ScoutPicker(tacticalStyle);
        var role = new ComboBox { MinWidth = 420, MaxWidth = 640 };
        var roleExplanation = ScoutText("");
        var suggestedTraits = ScoutText("");
        void ExplainRole()
        {
            if (position.SelectedItem is not WonderkidPositionOption pos || role.SelectedItem is not WonderkidRoleOption chosen) { roleExplanation.Text = Loc.T("No role matches this duty filter.", "Không có vai trò nào khớp với nhiệm vụ đã lọc."); suggestedTraits.Text = ""; return; }
            roleExplanation.Text = WonderkidRoleGuide.Explain(current, chosen.Definition, pos.Position, (TacticalStyle)tacticalStyle.SelectedItem!);
            var attrs = Enum.GetValues<PlayerAttribute>().ToDictionary(a => a, current.Attribute);
            ulong suggestions = WonderkidGenerator.Traits(0, chosen.Definition, pos.Position, attrs);
            suggestedTraits.Text = Loc.T("Suggested moves for the role and current attributes: ", "Thói quen gợi ý theo vai trò và chỉ số hiện tại: ") + string.Join(", ", Enumerable.Range(0, PreferredMovesAccess.Count).Where(i => (suggestions & (1UL << i)) != 0).Select(PreferredMovesLabels.Display)) + Loc.T(". A random set will recalculate from the new attributes.", ". Bản random sẽ tính lại theo chỉ số mới.");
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
        var traits = new CheckBox { Content = Loc.T("Add role-based preferred moves", "Thêm thói quen hợp vai trò"), IsChecked = true, IsEnabled = player.PreferredMoveBits is not null };
        var form = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var c in new[] { ScoutField(Loc.T("Boost level", "Mức buff"), level), ScoutField(Loc.T("CA from", "CA từ"), low), ScoutField(Loc.T("CA to", "CA đến"), high), ScoutField(Loc.T("PA ceiling", "Trần PA"), pa) })
            form.Children.Add(c);
        panel.Children.Add(form);
        panel.Children.Add(new WrapPanel { Children = { ScoutField(Loc.T("Natural position / familiarity", "Vị trí sở trường / độ quen"), position), ScoutField(Loc.T("Duty", "Nhiệm vụ"), duty), ScoutField(Loc.T("Reference tactic style", "Lối đá tham khảo"), tacticalStyle) } });
        panel.Children.Add(ScoutField(Loc.T("Roles — sorted by current fit", "Vai trò — xếp theo độ hợp hiện tại"), role));
        panel.Children.Add(new Expander { Header = Loc.T("See how it works, the attributes and suggested moves", "Xem cách vận hành, chỉ số và thói quen gợi ý"), HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = UiTokens.SpaceSm, Children = { UiKit.Card("How it works and the attributes", roleExplanation), suggestedTraits } } });
        panel.Children.Add(traits);
        panel.Children.Add(ScoutText(Loc.T("Max CA is capped by PA. Attributes are balanced to the estimated RCA; age, positions and feet stay the same. Pick a role that fits the position. Only Save on the toolbar writes to the game.", "CA tối đa không vượt PA. Chỉ số được cân theo RCA ước tính; giữ nguyên tuổi, vị trí và hai chân. Chọn vai trò hợp với vị trí. Chỉ khi bấm Lưu trên thanh công cụ mới ghi vào game.")));
        var message = ScoutText(""); panel.Children.Add(message);
        var preview = ToolGrid.Create(); preview.Height = 340;
        ScoutColumn(preview, Loc.T("Attribute", "Chỉ số"), "Attribute", 220); ScoutColumn(preview, Loc.T("Now", "Hiện tại"), "Before"); ScoutColumn(preview, Loc.T("Projected", "Dự kiến"), "After");
        var traitText = ScoutText("");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceSm };
        var generate = new Button { Content = Loc.T("Random / preview", "Random / xem trước") };
        var stage = new Button { Content = Loc.T("Put in draft", "Đưa vào bản nháp"), IsEnabled = false, Classes = { "accent" } };
        var saveSettings = new Button { Content = Loc.T("Save CA range for this level", "Lưu khoảng CA cho mức này") };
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
                settings[(BuffLevel)level.SelectedItem!] = band; WonderkidSettingsStore.Save(settings); message.Text = Loc.T("Settings saved.", "Đã lưu thiết lập.");
            }
            catch (Exception ex) { message.Text = UserMessage.For(ex); }
        };
        generate.Click += (_, _) =>
        {
            try
            {
                Invalidate();
                if (position.SelectedItem is not WonderkidPositionOption pos || role.SelectedItem is not WonderkidRoleOption chosen) throw new InvalidOperationException(Loc.T("Pick a position and role.", "Chọn vị trí và vai trò."));
                var definition = chosen.Definition;
                var snapshot = draft.PreviewPlayer();
                plan = WonderkidGenerator.Generate(snapshot, definition, pos.Position, new((int)(low.Value ?? 0), (int)(high.Value ?? 0)), (int)(pa.Value ?? 0), Random.Shared.Next(), (TacticalStyle)tacticalStyle.SelectedItem!, draft.Original);
                previewRevision = draft.Revision;
                message.Text = $"CA {snapshot.CurrentAbility} → {plan.CurrentAbility} | PA {snapshot.PotentialAbility} → {plan.PotentialAbility} | RCA {plan.RecommendedAbility}\n{plan.Signature}";
                preview.ItemsSource = plan.Attributes.Select(a => new WonderkidAttributeRow(ScoutingLabels.Attribute(a.Key), snapshot.Attribute(a.Key), a.Value)).ToArray();
                traitText.Text = traits.IsChecked == true ? Loc.T("Projected moves: ", "Thói quen dự kiến:") + string.Join(", ", Enumerable.Range(0, PreferredMovesAccess.Count).Where(i => (plan.PreferredMoves & (1UL << i)) != 0).Select(PreferredMovesLabels.Display)) : Loc.T("Moves unchanged.", "Giữ nguyên thói quen.");
                stage.IsEnabled = true;
            }
            catch (Exception ex) { message.Text = UserMessage.For(ex); }
        };
        stage.Click += (_, _) =>
        {
            try
            {
                if (plan is null || selected?.Address != player.Address || drafts.GetValueOrDefault(player.Address) != draft) return;
                if (previewRevision != draft.Revision) throw new InvalidOperationException(Loc.T("The draft changed. Regenerate the preview before applying.", "Bản nháp đã đổi. Bấm tạo lại bản xem trước rồi hãy áp dụng."));
                draft.StageWonderkid(plan, traits.IsChecked == true ? player.PreferredMoveBits : null);
                MarkSection(player, "Make Wonderkid", true); pendingSection = "Information"; RenderEditor();
                status.Text = Loc.T("Wonderkid is in the draft. Press Save to apply.", "Wonderkid đã vào bản nháp. Bấm Lưu để ghi.");
            }
            catch (Exception ex) { message.Text = UserMessage.For(ex); }
        };
        actions.Children.Add(generate); actions.Children.Add(stage); actions.Children.Add(saveSettings);
        panel.Children.Add(actions); panel.Children.Add(preview); panel.Children.Add(traitText);
        return panel;
    }
}
