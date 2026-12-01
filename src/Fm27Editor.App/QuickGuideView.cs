using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    static string GuideHiddenPath(string key) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", $"guide-hidden-{key}.txt");

    /// <summary>Step-by-step onboarding strip for a screen. Hiding it is remembered per screen; a small link brings it back.</summary>
    internal static Control QuickGuide(string key, string title, params string[] steps)
    {
        bool hidden;
        try { hidden = File.Exists(GuideHiddenPath(key)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { hidden = false; }
        var list = new StackPanel { Spacing = 6 };
        for (int i = 0; i < steps.Length; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*"), ColumnSpacing = 8 };
            row.Children.Add(new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = UiKit.Brush("#1D4ED8"), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = (i + 1).ToString(), FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
            var text = new TextBlock { Text = steps[i], FontSize = 13, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1); row.Children.Add(text);
            list.Children.Add(row);
        }
        var hide = new Button { Content = Loc.T("Got it, hide", "Đã hiểu, ẩn đi"), HorizontalAlignment = HorizontalAlignment.Right };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(hide, 1); header.Children.Add(hide);
        var card = new Border
        {
            Background = UiKit.Brush("#0F2238"), BorderBrush = UiKit.Brush("#1E3A5F"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10),
            Child = new StackPanel { Spacing = 10, Children = { header, list } }, IsVisible = !hidden,
        };
        var reopen = new Button { Content = Loc.T("Show guide", "Xem hướng dẫn"), IsVisible = hidden, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 3), FontSize = 12 };
        void Set(bool hideIt)
        {
            card.IsVisible = !hideIt; reopen.IsVisible = hideIt;
            try
            {
                var path = GuideHiddenPath(key);
                if (hideIt) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, DateTime.Now.ToString("O")); }
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        hide.Click += (_, _) => Set(true);
        reopen.Click += (_, _) => Set(false);
        return new StackPanel { Children = { card, reopen } };
    }
}
