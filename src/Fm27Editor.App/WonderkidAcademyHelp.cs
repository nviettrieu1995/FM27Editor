using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Fm27Editor.App;

/// <summary>
/// "How to use" for the Wonderkid Academy in Gameplay Tools, written for players. One level is active at
/// a time, adding a wider entry drops the narrower ones it covers, Every regen clears the lists, Clear on the last entry
/// turns it off, settings apply at once, and it lasts until the game exits.
/// </summary>
internal static class WonderkidAcademyHelp
{
    static Window? open;

    public static void Show(Window owner)
    {
        if (open is { } w) { w.Activate(); return; }

        TextBlock Para(string text) => new()
        {
            Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.Brush("#CBD5E1"), LineHeight = 19,
        };

        Control Rows(params (string Term, string Text)[] rows)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*") };
            for (int i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var term = new TextBlock
                {
                    Text = rows[i].Term, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush("#F1F5F9"),
                    Margin = new Thickness(8, 5, 8, 5), TextWrapping = TextWrapping.Wrap,
                };
                var text = Para(rows[i].Text);
                text.Margin = new Thickness(0, 5, 8, 5);
                var band = new Border { Background = i % 2 == 1 ? UiKit.SurfaceZebra : Brushes.Transparent };
                Grid.SetRow(band, i); Grid.SetColumnSpan(band, 2);
                Grid.SetRow(term, i);
                Grid.SetRow(text, i); Grid.SetColumn(text, 1);
                grid.Children.Add(band); grid.Children.Add(term); grid.Children.Add(text);
            }
            return grid;
        }

        // Numbered badges make the order the first thing read.
        Control Steps(params string[] steps)
        {
            var list = new StackPanel { Spacing = 8 };
            for (int i = 0; i < steps.Length; i++)
            {
                var badge = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = UiKit.Brush("#0866FF"), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = (i + 1).ToString(), FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#F8FAFC"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                var text = Para(steps[i]); text.VerticalAlignment = VerticalAlignment.Center;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12, Children = { badge } };
                Grid.SetColumn(text, 1); row.Children.Add(text); list.Children.Add(row);
            }
            return list;
        }
        Control Callout(params string[] points)
        {
            var list = new StackPanel { Spacing = 4 };
            foreach (var point in points) list.Children.Add(Para("• " + point));
            return new Border { Background = UiKit.Brush("#2A2410"), BorderBrush = UiKit.Brush("#FACC15"), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10), Child = list };
        }

        Control Section(string title, params Control[] body)
        {
            var stack = new StackPanel { Spacing = 6, Margin = new Thickness(10, 8) };
            foreach (var b in body) stack.Children.Add(b);
            return UiKit.Card(title, stack);
        }

        var content = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
        content.Children.Add(new StackPanel { Spacing = 4, Children = {
            new TextBlock { Text = Loc.S("Wonderkid Academy"), FontSize = 20, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#F1F5F9") },
            Para(Loc.S("Wonderkid Academy changes the young players the game creates from now on, such as youth intakes. Each new youngster gets a random potential (PA) inside the range you choose. Players who already exist are never changed.")) } });
        content.Children.Add(Section("How to use",
            Steps(Loc.S("Set the PA range and Wonderkid %."),
                  Loc.S("Choose a level in Applies to."),
                  Loc.S("Click the box, pick a club, nation or continent, and press Add. For Every regen, just press Add."),
                  Loc.S("Check the Active line, then keep playing: the next youth intakes use it."))));
        content.Children.Add(Callout(
            Loc.S("Only one level works at a time. The level you last added to is the active one and replaces the previous level; the Active line shows which. Each level takes up to 32 entries."),
            Loc.S("It keeps working after you close the editor, until you exit the game. It is not kept in your save: set it up again after restarting the game.")));
        content.Children.Add(Section("Settings",
            Rows((Loc.S("PA … to …"), Loc.S("The range the new potential is picked from. It is never below the youngster's current ability and never above 200.")),
                 (Loc.S("Wonderkid %"), Loc.S("The chance, 0 to 100, that a youngster also starts with a higher current ability, part of the way to his new potential. 0 changes only the potential."))),
            Para(Loc.S("Changing these numbers updates the active setting straight away."))));
        content.Children.Add(Section("Levels",
            Rows((Loc.S("Every regen"), Loc.S("Every new youngster in the game.")),
                 (Loc.S("Continents"), Loc.S("Youngsters of clubs from the continents you add.")),
                 (Loc.S("Nations"), Loc.S("Youngsters of clubs from the nations you add.")),
                 (Loc.S("Clubs"), Loc.S("Youngsters of the clubs you add."))),
            Para(Loc.S("A wider choice removes the narrower ones it already covers: adding a nation removes its clubs, adding a continent removes its nations and their clubs, and choosing Every regen empties all the lists."))));
        content.Children.Add(Section("Turning it off",
            Rows((Loc.S("Clear"), Loc.S("Removes that entry. Clearing the last entry, or Every regen, turns Wonderkid Academy off.")),
                 (Loc.S("Undo"), Loc.S("Takes back your last change (up to 20).")))));

        var close = new Button { Content = Loc.S("Close"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 16, 12), Padding = new Thickness(16, 0), Height = 28, MinHeight = 28 };
        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

        var window = new Window
        {
            Title = Loc.S("Wonderkid Academy: How to use"), Width = 620, Height = 680, MinWidth = 480, MinHeight = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = root, Background = UiKit.Brush("#141020"),
        };
        close.Click += (_, _) => window.Close();
        window.Closed += (_, _) => open = null;
        open = window;
        window.Show(owner);
    }
}
