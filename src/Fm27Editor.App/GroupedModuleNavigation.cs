using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    readonly WrapPanel moduleChildren = new();
    readonly Dictionary<string, Button> groupButtons = [];
    string navigationGroup = "Players";

    Control BuildModuleNavigation()
    {
        foreach (var group in WorkspaceNavigation.Groups)
        {
            var button = Loc.BindContent(new Button { Padding = new Thickness(16, 5), Margin = new Thickness(0, 0, 5, 0), MinHeight = 31 }, group.Title);
            button.Click += (_, _) => { navigationGroup = group.Title; ShowModule(group.Modules[0]); };
            groupButtons[group.Title] = button; moduleBar.Children.Add(button);
        }
        return new StackPanel { Spacing = 4, Margin = new Thickness(214, 0, 0, 0), Children = { moduleBar, moduleChildren } };
    }

    void RefreshModuleGroups()
    {
        var group = WorkspaceNavigation.Groups.First(g => g.Title == navigationGroup);
        if (activeModule is { } current && !group.Modules.Contains(current))
        {
            group = WorkspaceNavigation.Groups.FirstOrDefault(g => g.Modules.Contains(current)) ?? group;
            navigationGroup = group.Title;
        }
        foreach (var (title, button) in groupButtons)
        {
            bool active = title == group.Title;
            button.Background = active ? ConceptUi.Active : Brushes.Transparent;
            button.BorderBrush = active ? UiKit.AccentBorder : Brushes.Transparent;
            button.Foreground = active ? UiKit.TextPrimary : UiKit.TextSecondary;
        }
        moduleChildren.Children.Clear();
        // A group with one module needs no second row.
        moduleChildren.IsVisible = activeEntityButton is null && group.Modules.Length > 1;
        foreach (var name in group.Modules)
            if (moduleButtons.TryGetValue(name, out var button)) moduleChildren.Children.Add(button);
    }
}
