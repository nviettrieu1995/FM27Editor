using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

/// <summary>
/// Full-window screenshots for the README, from the running game (read-only). Runs only with FM27_LIVE_QA=1 and
/// FM27_SCREENSHOT_DIR; asserts nothing beyond the pages opening.
/// </summary>
public class LiveScreenshotTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void CaptureMainScreens()
    {
        string? output = Environment.GetEnvironmentVariable("FM27_SCREENSHOT_DIR");
        if (Environment.GetEnvironmentVariable("FM27_LIVE_QA") != "1" || string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        bool vi = Environment.GetEnvironmentVariable("FM27_QA_LANG") == "vi";
        if (vi) Fm27Editor.Core.Settings.LanguageSetting.Set(Fm27Editor.Core.Settings.AppLanguage.Vietnamese);
        try { AvaloniaTestThread.Run(() =>
        {
            var session = GameSession.Attach(GameSession.LoadProfiles(Environment.GetEnvironmentVariable("FM27_OFFSETS")!), writable: false);
            var date = session.ReadGameDate();
            var players = session.Players.LoadAll().ToArray();
            foreach (var p in players) p.GameDate = date;
            RegenIds.Current = RegenIds.FirstCreatedId(players.Where(p => p.Id is not null).Select(p => p.Id!.Value));
            var main = new MainWindow { Width = 1600, Height = 1000 };
            typeof(MainWindow).GetField("rows", Private)!.SetValue(main, players.Cast<object>().ToArray());
            // Read-only session: pages that query the game (transfers, history) read it; nothing is written.
            var backend = (EditorBackend)typeof(MainWindow).GetField("backend", Private)!.GetValue(main)!;
            typeof(EditorBackend).GetField("session", Private)!.SetValue(backend, session);
            typeof(EditorBackend).GetProperty("State")!.SetValue(backend, new ConnectionState(ConnectionStatus.Connected, "Connected (read-only)"));
            var loaded = new LoadedGameData(session);
            typeof(LoadedGameData).GetProperty("Staff", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.SetValue(loaded, session.Staff.LoadAll());
            typeof(EditorBackend).GetProperty("Data", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.SetValue(backend, loaded);
            // Use the app's own filter path so the empty-state overlay and status are updated like a real load.
            var filtering = (Task)typeof(MainWindow).GetMethod("FilterInternal", Private)!.Invoke(main, [false, true])!;
            while (!filtering.IsCompleted) AvaloniaTestThread.RunJobs();
            void Shot(string name)
            {
                AvaloniaTestThread.RunJobs(); main.UpdateLayout(); AvaloniaTestThread.RunJobs();
                using var image = new RenderTargetBitmap(new PixelSize(1600, 1000), new Vector(96, 96));
                image.Render(main); image.Save(Path.Combine(output, name));
            }
            try
            {
                main.Show();
                Shot("01-player-list.png");
                var star = players.First(p => p.DisplayName == "Kylian Mbappé");
                typeof(MainWindow).GetMethod("ShowDetailTab", Private)!.Invoke(main, [star]);
                Shot("02-player-overview.png");
                var navigate = typeof(MainWindow).GetMethod("NavigatePlayerSection", Private)!;
                foreach (var (section, file) in new[] { ("Attributes", "03-attributes.png"), ("Preferred Moves", "04-traits.png"),
                    ("Scout Report", "05-scout-report.png"), ("Development Forecast", "06-development.png"), ("Potential Scout", "07-potential.png") })
                { navigate.Invoke(main, [section]); Shot(file); }
                typeof(MainWindow).GetField("compareWith", Private)!.SetValue(main, players.First(p => p.DisplayName != star.DisplayName && p.CurrentAbility > 150).Address);
                foreach (var (section, file) in new[] { ("Personal", "07a-personal.png"), ("Comparison", "07b-comparison.png") })
                { navigate.Invoke(main, [section]); Shot(file); }
                var show = typeof(MainWindow).GetMethod("ShowModule", Private)!;
                show.Invoke(main, ["Squad Builder"]); Shot("08-squad-builder.png");
                if (Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<Button>().FirstOrDefault(b => b.Content is string s && (s.StartsWith("Auto-pick") || s.StartsWith("Tự xếp"))) is { } autoPick)
                {
                    if (Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<Button>().FirstOrDefault(b => b.Content is string s && (s == "My team" || s == "Đội của tôi")) is { } mine)
                    { mine.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); AvaloniaTestThread.RunJobs(); }
                    if (Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<AutoCompleteBox>().FirstOrDefault() is { } clubBox)
                    { clubBox.Text = "Milan"; clubBox.SelectedItem = (clubBox.ItemsSource ?? Array.Empty<object>()).Cast<object>().FirstOrDefault(o => o.ToString() == "Milan"); AvaloniaTestThread.RunJobs(); }
                    autoPick.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Shot("08b-squad-builder-filled.png"); }
                show.Invoke(main, ["Tactics Rating"]); Shot("09-tactics-rating.png");
                {
                    var ratingBoxes = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<AutoCompleteBox>().Where(b => b.IsEffectivelyVisible).ToArray();
                    foreach (var (box, name) in ratingBoxes.TakeLast(2).Zip(new[] { "Milan", "Real Madrid" }))
                    { box.Text = name; box.SelectedItem = (box.ItemsSource ?? Array.Empty<object>()).Cast<object>().FirstOrDefault(o => o.ToString() == name); AvaloniaTestThread.RunJobs(); }
                    Shot("09b-tactics-rating-rival.png");
                }
                if (Environment.GetEnvironmentVariable("FM27_QA_ALL") == "1")
                {
                    var roots = (System.Collections.IDictionary)typeof(MainWindow).GetField("moduleRoots", Private)!.GetValue(main)!;
                    int n = 10;
                    foreach (var key in roots.Keys.Cast<string>().ToArray())
                    { show.Invoke(main, [key]); Shot($"{n++:00}-module-{key.Replace(' ', '-').ToLowerInvariant()}.png"); }
                }
            }
            finally { main.Close(); AvaloniaTestThread.RunJobs(); }
        }); }
        finally { Fm27Editor.Core.Settings.LanguageSetting.Set(Fm27Editor.Core.Settings.AppLanguage.English); }
    }
}
