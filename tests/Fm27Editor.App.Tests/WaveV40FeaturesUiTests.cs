using System.Collections;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class WaveV40FeaturesUiTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static readonly DateOnly Today = new(2026, 12, 3);

    static GameSession CreateTestSession(TestWorld world)
    {
        var ctor = typeof(GameSession).GetConstructors(Private).Single();
        return (GameSession)ctor.Invoke([world.Memory, new GameProcess(1, TestWorld.ModuleBase, 0x100000, "27", null), world.Profile, false]);
    }

    static void AttachTestSession(MainWindow main, GameSession session, params PlayerRecord[] players)
    {
        typeof(MainWindow).GetField("rows", Private)!.SetValue(main, players.Cast<object>().ToArray());
        typeof(MainWindow).GetField("nationCatalogue", Private)!.SetValue(main, Array.Empty<Fm27Editor.Core.Nations.NationRecord>());
        var backend = (EditorBackend)typeof(MainWindow).GetField("backend", Private)!.GetValue(main)!;
        typeof(EditorBackend).GetField("session", Private)!.SetValue(backend, session);
        typeof(EditorBackend).GetProperty("State")!.SetValue(backend, new ConnectionState(ConnectionStatus.Connected, "Connected (test)"));
    }

    static PlayerRecord MakePlayer(
        ulong address,
        int id,
        string name,
        short ca,
        short pa,
        int age,
        int attr,
        int wage,
        ClubInfo? club = null,
        PlayerPosition primaryPos = PlayerPosition.Striker,
        DateOnly? contractExpires = null,
        ulong? playingTeamAddress = null)
    {
        var raw = Enumerable.Repeat((byte)(attr * 5), 64).ToArray();
        var positions = Enumerable.Repeat((byte)5, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)primaryPos] = 20;
        var personality = Enumerable.Repeat((byte)14, Enum.GetValues<PersonalityAttribute>().Length).ToArray();
        var dob = Today.AddYears(-age).AddDays(-15);

        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = id,
            FirstName = name,
            LastName = $"#{id}",
            DateOfBirth = dob,
            GameDate = Today,
            CurrentAbility = ca,
            PotentialAbility = pa,
            Height = 180,
            HomeReputation = 6000,
            CurrentReputation = 6000,
            WorldReputation = 6000,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = personality,
            AskingPrice = 15_000_000,
            Contract = club is null ? null : new ContractInfo(address + 0x500, wage, contractExpires ?? Today.AddYears(2), Today.AddYears(-1), club),
            PlayingTeamAddress = playingTeamAddress ?? club?.Address,
            ContractTeamAddress = club?.Address,
        };
    }

    static PlayerRecord[] MakeElevenSquad(ulong baseAddr, ClubInfo club, int baseAge = 24, short ca = 145)
    {
        PlayerPosition[] layout =
        [
            PlayerPosition.Goalkeeper,
            PlayerPosition.DefenderRight,
            PlayerPosition.DefenderCentral,
            PlayerPosition.DefenderCentral,
            PlayerPosition.DefenderLeft,
            PlayerPosition.MidfielderCentral,
            PlayerPosition.MidfielderCentral,
            PlayerPosition.AttackingMidRight,
            PlayerPosition.AttackingMidCentral,
            PlayerPosition.AttackingMidLeft,
            PlayerPosition.Striker,
        ];
        return layout.Select((pos, idx) => MakePlayer(
            baseAddr + (ulong)(idx * 0x100),
            93000 + idx,
            $"Slot{idx}",
            ca,
            (short)Math.Min(200, ca + 15),
            baseAge + (idx == 0 ? 4 : 0),
            15,
            25_000,
            club,
            pos)).ToArray();
    }

    [Fact]
    public void Wave40_DevelopmentForecast_RendersCleanly()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var clubInfo = new ClubInfo(0x5000_1000, "Test FC", "TFC");
            var starter = MakePlayer(0x4101, 94001, "Starter", 142, 175, 20, 15, 28_000, clubInfo);

            var main = new MainWindow();
            Window? devHost = null;
            try
            {
                main.Show();
                AvaloniaTestThread.RunJobs();
                AttachTestSession(main, session, starter);

                // DevelopmentForecastPanel + Ledger & Snapshot Now button
                var devMethod = typeof(MainWindow).GetMethod("DevelopmentForecastPanel", Private)!;
                var devPanel = (Control)devMethod.Invoke(main, [starter, new PlayerDraft(starter)])!;
                devHost = new Window { Content = new ScrollViewer { Content = devPanel }, Width = 1040, Height = 760 };
                devHost.Show();
                AvaloniaTestThread.RunJobs();
                Assert.Contains(devPanel.GetVisualDescendants().OfType<Button>(), b => b.Content?.ToString() is "Snapshot Now" or "Lưu mốc ngay");
            }
            finally
            {
                devHost?.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void Wave40_TacticsRating_PreservesSingleFourTabControl()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var ownClub = new ClubInfo(0x5000_3000, "Home United", "HMU");
            var rivalClub = new ClubInfo(0x5000_4000, "Away Athletic", "AWA");
            var ownSquad = MakeElevenSquad(0x6100, ownClub, baseAge: 28, ca: 152);
            var rivalSquad = MakeElevenSquad(0x7100, rivalClub, baseAge: 25, ca: 146);

            var main = new MainWindow();
            Window? tacticsHost = null;
            try
            {
                main.Show();
                AvaloniaTestThread.RunJobs();
                AttachTestSession(main, session, ownSquad.Concat(rivalSquad).ToArray());

                // TacticsRatingPanel keeps exactly 1 TabControl with 4 tabs (Overview, Head to head, Improvements, Lineup details)
                var tacticsMethod = typeof(MainWindow).GetMethod("TacticsRatingPanel", Private)!;
                var tacticsPanel = (Control)tacticsMethod.Invoke(main, null)!;
                tacticsHost = new Window { Content = new ScrollViewer { Content = tacticsPanel }, Width = 1200, Height = 800 };
                tacticsHost.Show();
                AvaloniaTestThread.RunJobs();

                var boxes = tacticsPanel.GetVisualDescendants().OfType<AutoCompleteBox>().ToArray();
                Assert.Equal(2, boxes.Length);
                boxes[0].SelectedItem = ((IEnumerable)boxes[0].ItemsSource!).Cast<object>().First(c => c.ToString() == "HMU");
                boxes[1].SelectedItem = ((IEnumerable)boxes[1].ItemsSource!).Cast<object>().First(c => c.ToString() == "AWA");
                AvaloniaTestThread.RunJobs();
                tacticsHost.UpdateLayout();

                var tabControl = Assert.Single(tacticsPanel.GetVisualDescendants().OfType<TabControl>());
                Assert.Equal(4, tabControl.ItemsSource!.Cast<object>().Count());
            }
            finally
            {
                tacticsHost?.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void Wave40_Shortlists_And_ScoutExport_WorkCleanly()
    {
        var tempShortlistPath = Path.Combine(Path.GetTempPath(), $"fm27-v40-shortlists-{Guid.NewGuid():N}.json");
        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                using var session = CreateTestSession(world);
                var clubInfo = new ClubInfo(0x5000_5000, "Infra FC", "IFC");
                var p1 = MakePlayer(0x8101, 95001, "StarOne", 160, 175, 22, 16, 40_000, clubInfo);
                var p2 = MakePlayer(0x8102, 95002, "StarTwo", 150, 180, 19, 15, 20_000, clubInfo);

                var main = new MainWindow();
                Window? favHost = null;
                Window? scoutHost = null;
                try
                {
                    main.Show();
                    AvaloniaTestThread.RunJobs();
                    AttachTestSession(main, session, p1, p2);

                    // 1. FavoritesWindow with isolated ShortlistStore
                    var store = ShortlistStore.Open(tempShortlistPath);
                    store.AddPlayer(store.GetDefaultBucket().Id, p1.Id!.Value, "Top target", ["wonderkid"]);
                    var favWin = new FavoritesWindow([p1, p2], _ => { }, null, store);
                    favHost = favWin;
                    favWin.Show();
                    AvaloniaTestThread.RunJobs();
                    var favGrid = Assert.Single(favWin.GetVisualDescendants().OfType<DataGrid>());
                    Assert.Single(((ICollection)favGrid.ItemsSource!));

                    // 2. ShortlistMatrixWindow with bucket selector & export buttons
                    main.OpenShortlistMatrixWindow([p1, p2]);
                    AvaloniaTestThread.RunJobs();
                    var matrixWin = typeof(MainWindow).GetField("shortlistMatrixWindow", Private)!.GetValue(main) as Window;
                    Assert.NotNull(matrixWin);
                    Assert.Contains(matrixWin!.GetVisualDescendants().OfType<Button>(),
                        b => b.Content?.ToString()?.Contains("CSV", StringComparison.OrdinalIgnoreCase) == true);
                    matrixWin.Close();
                    AvaloniaTestThread.RunJobs();

                    // 3. ScoutReportPanel with Add to Shortlist / Export Report buttons
                    var scoutMethod = typeof(MainWindow).GetMethod("ScoutReportPanel", Private)!;
                    var scoutPanel = (Control)scoutMethod.Invoke(main, [p1, new PlayerDraft(p1)])!;
                    scoutHost = new Window { Content = new ScrollViewer { Content = scoutPanel }, Width = 1120, Height = 760 };
                    scoutHost.Show();
                    AvaloniaTestThread.RunJobs();
                    Assert.Contains(scoutPanel.GetVisualDescendants().OfType<Button>(),
                        b => b.Content?.ToString()?.Contains("Export", StringComparison.OrdinalIgnoreCase) == true
                          || b.Content?.ToString()?.Contains("Xuất", StringComparison.OrdinalIgnoreCase) == true);
                }
                finally
                {
                    scoutHost?.Close();
                    if (favHost is not null) favHost.Close();
                    main.Close();
                    AvaloniaTestThread.RunJobs();
                }
            });
        }
        finally
        {
            if (File.Exists(tempShortlistPath)) File.Delete(tempShortlistPath);
        }
    }
}
