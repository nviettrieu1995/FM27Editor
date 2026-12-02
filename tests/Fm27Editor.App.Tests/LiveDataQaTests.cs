using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

/// <summary>
/// Read-only checks against the running game. Runs only with FM27_LIVE_QA=1 (and FM27_OFFSETS pointing at the profiles);
/// otherwise each test returns at once, so CI and normal runs are unaffected.
/// </summary>
public class LiveDataQaTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static bool Enabled => Environment.GetEnvironmentVariable("FM27_LIVE_QA") == "1";
    static string Output => Environment.GetEnvironmentVariable("FM27_SCOUT_PREVIEW_DIR") ?? Path.GetTempPath();

    static (MainWindow Main, PlayerRecord[] Players) Load()
    {
        var session = GameSession.Attach(GameSession.LoadProfiles(Environment.GetEnvironmentVariable("FM27_OFFSETS")!), writable: false);
        var date = session.ReadGameDate();
        var players = session.Players.LoadAll().ToArray();
        foreach (var p in players) p.GameDate = date;
        var main = new MainWindow();
        typeof(MainWindow).GetField("rows", Private)!.SetValue(main, players.Cast<object>().ToArray());
        return (main, players);
    }

    static void Capture(Window host, int width, int height, string name)
    {
        Directory.CreateDirectory(Output);
        using var image = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        image.Render(host); image.Save(Path.Combine(Output, name));
    }

    static void Pick(AutoCompleteBox box, string club) =>
        box.SelectedItem = ((System.Collections.IEnumerable)box.ItemsSource!).Cast<object>().First(c => c.ToString() == club);

    [Fact]
    public void TacticsRatingRatesTwoRealClubs()
    {
        if (!Enabled) return;
        AvaloniaTestThread.Run(() =>
        {
            var (main, _) = Load();
            var panel = (Control)typeof(MainWindow).GetMethod("TacticsRatingPanel", Private)!.Invoke(main, null)!;
            var host = new Window { Width = 1600, Height = 1500, Content = new ScrollViewer { Content = panel } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs();
                var boxes = panel.GetVisualDescendants().OfType<AutoCompleteBox>().ToArray();
                var watch = Stopwatch.StartNew();
                Pick(boxes[0], "Man Utd"); Pick(boxes[1], "Real Madrid");
                AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                var texts = panel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
                Assert.Contains(texts, t => t.StartsWith("Man Utd ") && t.Contains(" – ") && t.EndsWith("Real Madrid"));
                Assert.DoesNotContain(texts, t => t == "Missing player");
                Assert.True(watch.ElapsedMilliseconds < 3000, $"rating took {watch.ElapsedMilliseconds} ms");
                Capture(host, 1600, 1500, "live-tactics-rating.png");
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }

    [Fact]
    public void SquadBuilderAutoFillsAndSuggestsUpgrades()
    {
        if (!Enabled) return;
        Control? panel = null; Window? host = null; MainWindow? main = null;
        static Button Find(Control root, string text) => root.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text);
        AvaloniaTestThread.Run(() =>
        {
            (main, _) = Load();
            panel = (Control)typeof(MainWindow).GetMethod("SquadBuilderPanel", Private)!.Invoke(main, [null])!;
            host = new Window { Width = 1600, Height = 1500, Content = new ScrollViewer { Content = panel } };
            host.Show(); host.UpdateLayout();
            Pick(panel.GetVisualDescendants().OfType<AutoCompleteBox>().First(), "Man Utd");
            AvaloniaTestThread.RunJobs();
            Find(panel, "Auto-pick strongest XI").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestThread.RunJobs(); host.UpdateLayout();
            var texts = panel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
            Assert.Contains(texts, t => t.StartsWith("Đã xếp 11/11"));
            Find(panel, "Suggest upgrades for weak spots").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        try
        {
            bool done = false; var wait = Stopwatch.StartNew();
            while (!done && wait.ElapsedMilliseconds < 30000)
            {
                AvaloniaTestThread.Run(() => done = panel!.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith("Tìm ngoài CLB") == true));
                if (!done) Thread.Sleep(100);
            }
            Assert.True(done, "upgrade suggestions never finished");
            AvaloniaTestThread.Run(() => { host!.UpdateLayout(); Capture(host, 1600, 1500, "live-squad-autofill.png"); });
        }
        finally { AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); }); }
    }

    [Fact]
    public void SquadBuilderFiltersRealCandidates()
    {
        if (!Enabled) return;
        Control? panel = null; Window? host = null; MainWindow? main = null; DataGrid? grid = null;
        AvaloniaTestThread.Run(() =>
        {
            (main, _) = Load();
            panel = (Control)typeof(MainWindow).GetMethod("SquadBuilderPanel", Private)!.Invoke(main, [null])!;
            host = new Window { Width = 1600, Height = 1200, Content = new ScrollViewer { Content = panel } };
            host.Show(); host.UpdateLayout();
            var striker = panel.GetVisualDescendants().OfType<Canvas>().SelectMany(c => c.Children.OfType<Button>()).First(b => b.Content is TextBlock { Text: { } t } && t.StartsWith("ST\n"));
            striker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); host.UpdateLayout();
            grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
            var maxAge = panel.GetVisualDescendants().OfType<NumericUpDown>().First(n => n.Watermark == "max");
            maxAge.Value = 21;
        });
        try
        {
            object[]? rows = null; var wait = Stopwatch.StartNew();
            while (wait.ElapsedMilliseconds < 20000)
            {
                AvaloniaTestThread.Run(() => rows = (grid!.ItemsSource as System.Collections.IEnumerable)?.Cast<object>().ToArray());
                if (rows is { Length: > 0 }) break;
                Thread.Sleep(50);
            }
            Assert.NotNull(rows); Assert.NotEmpty(rows!);
            foreach (var row in rows!)
            {
                var age = row.GetType().GetProperty("Age")!.GetValue(row) as string;
                Assert.True(int.TryParse(age, out int a) && a <= 21, $"candidate age {age} breaks the ≤21 filter");
            }
            AvaloniaTestThread.Run(() =>
            {
                grid!.SelectedIndex = 0; AvaloniaTestThread.RunJobs(); host!.UpdateLayout();
                Capture(host, 1600, 1200, "live-squad-builder.png");
            });
        }
        finally { AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); }); }
    }

    [Fact]
    public void ScoutReportForARealPlayer()
    {
        if (!Enabled) return;
        AvaloniaTestThread.Run(() =>
        {
            var (main, players) = Load();
            var mbappe = players.First(p => p.DisplayName == "Kylian Mbappé");
            var watch = Stopwatch.StartNew();
            var report = (Control)typeof(MainWindow).GetMethod("ScoutReportPanel", Private)!.Invoke(main, [mbappe, new PlayerDraft(mbappe)])!;
            var host = new Window { Width = 1600, Height = 1400, Content = new ScrollViewer { Content = report } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();
                Assert.True(watch.ElapsedMilliseconds < 5000, $"report took {watch.ElapsedMilliseconds} ms");
                var texts = report.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
                Assert.Contains(texts, t => t.StartsWith("★ "));
                Capture(host, 1600, 1400, "live-scout-report.png");
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }

    [Fact]
    public void HeadCoachPreferredFormationsReadForRealClubs()
    {
        if (!Enabled) return;
        var session = GameSession.Attach(GameSession.LoadProfiles(Environment.GetEnvironmentVariable("FM27_OFFSETS")!), writable: false);
        var staff = session.Staff.LoadAll();
        foreach (var clubName in new[] { "Man Utd", "Real Madrid" })
        {
            var club = staff.First(s => s.JobCode == 16 && s.TeamName == clubName).Club!;
            var coach = Fm27Editor.Core.Staff.StaffFormations.FirstTeamCoach(staff, club.Address, clubName);
            Assert.NotNull(coach);
            Assert.Equal(clubName, coach!.TeamName);
            var codes = session.StaffFormations.Read(coach);
            var name = Fm27Editor.Core.Staff.StaffFormations.Codes.FirstOrDefault(c => c.Code == codes[0]).Name;
            Console.WriteLine($"{clubName}: {coach.DisplayName} preferred={name} -> {(name is null ? "?" : ScoutFormations.FromFmName(name)?.Formation.Name)}");
            Assert.NotNull(name);
            var read = Fm27Editor.Core.Staff.CoachTactics.Infer(coach, session.StaffTendencies.Read(coach));
            Console.WriteLine($"  style={read.Style}; " + string.Join("; ", read.Instructions.Select(i => $"{i.En} {i.Strength}")) + " | roles: " + string.Join("; ", read.Roles.Select(r => r.En)));
            Assert.NotNull(ScoutFormations.FromFmName(name!));
        }
    }
}
