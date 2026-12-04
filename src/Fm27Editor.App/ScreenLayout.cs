using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Templates;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

internal static class ScreenLayout
{
    public static Control TableState(Control table, out ContentControl state)
    {
        state = new ContentControl { IsHitTestVisible = false, Margin = new Thickness(12, 42, 12, 0), VerticalAlignment = VerticalAlignment.Top,
            Content = Empty(Loc.T("No comparison yet", "Chưa có gì để so"), Loc.T("Pick a position/role, then press Compare.", "Chọn vị trí/vai trò rồi bấm So sánh để xem kết quả.")) };
        return new Grid { Children = { table, state } };
    }
    public static void ScoutPicker(ComboBox box)
    {
        string Label(object? item) => item switch {
            PlayerPosition p => WonderkidRoleGuide.PositionName(p),
            TacticalStyle.Balanced => Loc.T("Balanced", "Cân bằng"), TacticalStyle.Possession => Loc.T("Possession", "Kiểm soát bóng"),
            TacticalStyle.HighPress => Loc.T("High press", "Pressing tầm cao"), TacticalStyle.CounterAttack => Loc.T("Counter-attack", "Phản công"),
            string code when RoleScores.All.FirstOrDefault(r => r.Code == code) is { } role => $"{WonderkidRoleGuide.Name(role)} · {code}",
            _ => item?.ToString() ?? "",
        };
        box.ItemTemplate = new FuncDataTemplate<object>((value, _) => new TextBlock { Text = Label(value), TextTrimming = TextTrimming.CharacterEllipsis });
        box.SelectionChanged += (_, _) => ToolTip.SetTip(box, Label(box.SelectedItem));
        ToolTip.SetTip(box, Label(box.SelectedItem)); box.MaxDropDownHeight = 360;
    }
    public static Control Cards(IEnumerable<Control> cards, double minimumWidth = 310)
    {
        var panel = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = minimumWidth, Gap = 14 };
        foreach (var card in cards) { card.VerticalAlignment = VerticalAlignment.Top; panel.Children.Add(card); }
        return panel;
    }
    public static Control Heading(string title, string? detail = null)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 2, 0, 14) };
        panel.Children.Add(new TextBlock { Text = Loc.S(title), FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(detail)) panel.Children.Add(new TextBlock { Text = Loc.S(detail), FontSize = 12, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap });
        return panel;
    }
    public static Control HeadingBound(string titleKey)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 2, 0, 14) };
        panel.Children.Add(Loc.BindText(new TextBlock { FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap }, titleKey));
        return panel;
    }
    public static Control Empty(string title, string detail) => new Border
    {
        BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), Padding = new Thickness(20),
        Child = Heading(title, detail), HorizontalAlignment = HorizontalAlignment.Stretch,
    };
    public static Control Inset(Control body) => new Border { Padding = new Thickness(12), Child = body };
    public static Control Facts(IEnumerable<(string Label, string Value)> facts)
    {
        var panel = new StackPanel { Spacing = 0, Margin = new Thickness(10) };
        foreach (var (label, value) in facts)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(0, 5) };
            row.Children.Add(new TextBlock { Text = Loc.S(label), FontSize = 12, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap });
            var text = new TextBlock { Text = value, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap, MaxWidth = 170 };
            Grid.SetColumn(text, 1); row.Children.Add(text); panel.Children.Add(row);
        }
        return panel;
    }
}
