using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

internal static class ConceptUi
{
    public static IBrush Surface(string top = "#21172F", string bottom = "#120E1E")
    {
        var a = new GradientStop { Offset = 0 }; var b = new GradientStop { Offset = 1 };
        a.Bind(GradientStop.ColorProperty, new Binding("Color") { Source = UiKit.Brush(top) });
        b.Bind(GradientStop.ColorProperty, new Binding("Color") { Source = UiKit.Brush(bottom) });
        return new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = { a, b } };
    }
    public static IBrush Active => Surface("#A229FF", "#6900EF");
    public static Border Card(string title, Control body)
    {
        var label = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary };
        return UiKit.Card(title, body, customTitle: label);
    }
    public static Button EditableCard(string title, Control body, Action edit)
    {
        var card = Card(title, body);
        var pencil = new Avalonia.Controls.Shapes.Path {
            Data = Geometry.Parse("M3,17 L3,21 L7,21 L20,8 L16,4 Z M14,6 L18,10"),
            Stroke = UiKit.TextPrimary, StrokeThickness = 1.6, Width = 17, Height = 17,
            Stretch = Stretch.Uniform, Opacity = 0, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, 10) };
        var button = new Button { Content = new Grid { Children = { card, pencil } },
            Height = double.NaN, MinHeight = 0, VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(button, Loc.T($"Edit {title}", $"Sửa {title}"));
        ToolTip.SetTip(button, Loc.T($"Edit {title} · Enter or Space", $"Sửa {title} · Enter hoặc Space"));
        void Refresh() { bool active = button.IsPointerOver || button.IsKeyboardFocusWithin; pencil.Opacity = active ? 1 : 0; card.BorderBrush = active ? UiKit.Brush("#9F3FFF") : UiKit.BorderSubtle; }
        button.PointerEntered += (_, _) => Refresh(); button.PointerExited += (_, _) => Refresh();
        button.GotFocus += (_, _) => Refresh(); button.LostFocus += (_, _) => Refresh();
        button.Click += (_, _) => edit();
        return button;
    }
    /// <summary>RCA, CA and PA each keep one colour on the tile, its number and its border.</summary>
    public static (string Accent, string Fill, string Border) MetricTone(string label) => label switch
    {
        "RCA" => ("#4ADE80", "#0D2A1C", "#1F5A37"),
        "CA" => ("#38BDF8", "#0A2340", "#1C4F7A"),
        _ => ("#C084FC", "#24123A", "#4D2D73"),
    };
    public static Border Metric(string label, Control value)
    {
        var (accent, fill, border) = MetricTone(label);
        value.VerticalAlignment = VerticalAlignment.Center;
        value.HorizontalAlignment = HorizontalAlignment.Center;
        if (value is TextBlock text) { text.FontSize = 26; text.FontWeight = FontWeight.Bold; text.Foreground = UiKit.Brush(accent); }
        if (value is NumericUpDown number)
        {
            number.ShowButtonSpinner = false;
            // Keep NumericUpDown's parsing/commit logic, with only its required text template part.
            // Fluent's spinner chrome otherwise overlaps this compact metric under desktop styles.
            number.Template = new Avalonia.Controls.Templates.FuncControlTemplate<NumericUpDown>((owner, scope) => {
                var input = new TextBox { Name = "PART_TextBox", Height = 36, MinHeight = 36,
                    Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                    FontSize = 25, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(accent),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
                input.Bind(TextBox.IsReadOnlyProperty, new Binding(nameof(NumericUpDown.IsReadOnly)) { Source = owner });
                scope.Register("PART_TextBox", input); return input;
            });
            number.Width = 64; number.Height = 36; number.MinHeight = 36;
            number.Padding = new Thickness(0); number.HorizontalContentAlignment = HorizontalAlignment.Center;
            number.Styles.Add(new Style(x => x.OfType<TextBox>()) { Setters = {
                new Setter(TextBox.FontSizeProperty, 25.0), new Setter(TextBox.FontWeightProperty, FontWeight.Bold),
                new Setter(TextBox.ForegroundProperty, UiKit.Brush(accent)), new Setter(TextBox.PaddingProperty, new Thickness(0)),
                new Setter(TextBox.HorizontalContentAlignmentProperty, HorizontalAlignment.Center) } });
        }
        return new Border { Width = 84, MinHeight = 76, Padding = new Thickness(6, 8), CornerRadius = new CornerRadius(8),
            Background = UiKit.Brush(fill), BorderBrush = UiKit.Brush(border), BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 5, Children = {
                new TextBlock { Text = label, FontSize = 12, Foreground = UiKit.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center }, value } } };
    }
    /// <summary>A percentage ring; an unknown value draws only the track.</summary>
    public static Control Ring(string label, double? percent, string accent)
    {
        const double size = 64;
        var track = new Avalonia.Controls.Shapes.Ellipse { Width = size, Height = size, Stroke = UiKit.BorderControl, StrokeThickness = 6 };
        var arc = new Avalonia.Controls.Shapes.Arc { Width = size, Height = size, StartAngle = -90, SweepAngle = 3.6 * Math.Clamp(percent ?? 0, 0, 100),
            Stroke = UiKit.Brush(accent), StrokeThickness = 6, StrokeLineCap = PenLineCap.Round, IsVisible = percent is > 0 };
        var value = new TextBlock { Text = percent is { } p ? $"{p:0}%" : "—", FontSize = 20, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(accent), VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = {
            new TextBlock { Text = label, FontSize = 12, Foreground = UiKit.TextSecondary }, value } };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new Grid { Children = { track, arc } }, text } };
        return row;
    }
    /// <summary>A thin vertical rule between facts in a header row.</summary>
    public static Control Divider() => new Border { Width = 1, Margin = new Thickness(4, 4), Background = UiKit.BorderSubtle, VerticalAlignment = VerticalAlignment.Stretch };
    public static Control Icon(string key)
    {
        string path = key switch {
            "Information" => "M8,8 A4,4 0 1 0 16,8 A4,4 0 1 0 8,8 M4,21 V18 C4,13 20,13 20,18 V21 Z",
            "Analysis" => "M3,21 V4 M3,21 H22 M7,17 V12 H11 V17 M14,17 V7 H18 V17",
            "Style" => "M4,4 L19,10 L5,20 M4,4 L5,20 M19,10 L20,21",
            "Development" => "M3,20 L10,13 L14,16 L21,5 M15,5 H21 V11",
            "Contract" => "M5,2 H15 L20,7 V22 H5 Z M15,2 V7 H20 M8,11 H16 M8,15 H16 M8,19 H13",
            _ => "M4,7 H20 M4,17 H20 M8,3 V11 M16,13 V21",
        };
        return new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), Stroke = UiKit.TextSecondary, StrokeThickness = 1.5,
            Width = 19, Height = 19, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
    }
    public static Control FamiliarityPitch(byte[] positions, double width = 156, double height = 192)
    {
        var pitch = PitchSurface.Create(width, height);
        foreach (var position in PitchLayout.Positions)
        {
            int value = positions[(int)position.Position];
            var dot = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(value >= 15 ? 2 : 1),
                BorderBrush = UiKit.Brush(value >= 15 ? "#54FF80" : "#718077"), Background = UiKit.Brush(value >= 15 ? "#149A3E" : "#153B2A") };
            ToolTip.SetTip(dot, $"{WonderkidRoleGuide.PositionName(position.Position)} · {value}/20");
            Canvas.SetLeft(dot, position.X * width - 7.5); Canvas.SetTop(dot, position.Y * height - 7.5); pitch.Children.Add(dot);
        }
        return new Border { Child = pitch, CornerRadius = new CornerRadius(6), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };
    }
}
