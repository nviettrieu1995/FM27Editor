using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fm27Editor.App;

/// <summary>Lazy pages remain mounted when hidden, so global Save still finds their pending controls.</summary>
internal static class WorkspaceTabs
{
    sealed record Navigation(IReadOnlyList<Page> Pages, Action<int> Select, Func<int, Control?> Body);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Navigation> NavigationByRoot = new();
    internal static bool TrySelect(Control root, int index)
    {
        if (!NavigationByRoot.TryGetValue(root, out var navigation) || index < 0 || index >= navigation.Pages.Count) return false;
        navigation.Select(index); return true;
    }
    internal static bool TrySelect(Control root, string title)
    {
        if (!NavigationByRoot.TryGetValue(root, out var navigation)) return false;
        int index = navigation.Pages.ToList().FindIndex(p => p.Title == title || p.Key == title);
        return index >= 0 && TrySelect(root, index);
    }
    internal static bool TrySelectPath(Control root, params string[] path)
    {
        foreach (string key in path)
        {
            if (!NavigationByRoot.TryGetValue(root, out var navigation)) return false;
            int index = navigation.Pages.ToList().FindIndex(p => p.Key == key || p.Title == key);
            if (index < 0) return false;
            navigation.Select(index);
            if (navigation.Body(index) is not { } body) return false;
            root = body;
        }
        return true;
    }
    internal sealed record Page(string Title, Func<Control> Build, string? Key = null);
    /// <summary><paramref name="underline"/> draws second-level tabs as text with an accent underline, under a hairline.</summary>
    public static Control Create(IReadOnlyList<Page> pages, int selected = 0, Action<int>? changed = null, bool underline = false)
    {
        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var top = underline ? (Control)new Border { BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 12), Child = bar } : bar;
        if (underline) bar.Margin = new Thickness(0);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var body = new Grid(); root.Children.Add(body);
        var hosts = pages.Select(_ => new ContentControl { IsVisible = false, HorizontalContentAlignment = HorizontalAlignment.Stretch }).ToArray();
        var buttons = new List<Button>();
        foreach (var host in hosts) body.Children.Add(host);
        void Select(int index)
        {
            index = Math.Clamp(index, 0, pages.Count - 1);
            for (int i = 0; i < hosts.Length; i++)
            {
                bool active = i == index;
                hosts[i].IsVisible = active;
                buttons[i].Background = active && !underline ? ConceptUi.Active : Brushes.Transparent;
                buttons[i].BorderBrush = active ? UiKit.Accent : Brushes.Transparent;
                buttons[i].Foreground = active ? underline ? UiKit.Brush("#65B4FF") : UiKit.TextPrimary : UiKit.TextMuted;
            }
            if (hosts[index].Content is null)
            {
                try { hosts[index].Content = pages[index].Build(); }
                catch (Exception ex)
                {
                    var retry = new Button { Content = Loc.T("Retry", "Thử lại"), HorizontalAlignment = HorizontalAlignment.Left };
                    retry.Click += (_, _) => { hosts[index].Content = null; Select(index); };
                    hosts[index].Content = new StackPanel { Spacing = 10, Children = { ScreenLayout.Empty(Loc.T("Couldn't open this section", "Không mở được mục này"), UserMessage.For(ex)), retry } };
                }
            }
            changed?.Invoke(index);
        }
        for (int i = 0; i < pages.Count; i++)
        {
            int index = i;
            var button = Loc.BindContent(new Button { Padding = new Thickness(16, 8), MinHeight = 36, Margin = new Thickness(0, 0, 4, 0),
                CornerRadius = new CornerRadius(underline ? 0 : 6), BorderThickness = new Thickness(0, 0, 0, underline ? 3 : 2) }, pages[i].Title);
            if (underline) button.FontSize = 14;
            button.Click += (_, _) => Select(index); buttons.Add(button); bar.Children.Add(button);
        }
        NavigationByRoot.Add(root, new Navigation(pages, Select, index => hosts[index].Content as Control));
        if (pages.Count > 0) Select(selected);
        return root;
    }
}
