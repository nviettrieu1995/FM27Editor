using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Competitions;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class Wave3FeaturesUiTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static readonly DateOnly Today = new(2026, 12, 3);
    static readonly RoleDefinition StrikerRole = RoleScores.All.Single(r => r.Code == "AF (A)");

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

    static PlayerRecord MakePlayer(ulong address, int id, string name, short ca, short pa, int attr, int wage, ClubInfo? club = null, DateOnly? contractExpires = null)
    {
        var raw = Enumerable.Repeat((byte)(attr * 5), 64).ToArray();
        var positions = Enumerable.Repeat((byte)1, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)PlayerPosition.Striker] = 20;
        var personality = Enumerable.Repeat((byte)14, Enum.GetValues<PersonalityAttribute>().Length).ToArray();

        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = id,
            FirstName = name,
            LastName = "Test",
            CurrentAbility = ca,
            PotentialAbility = pa,
            Height = 182,
            HomeReputation = 120,
            CurrentReputation = 120,
            WorldReputation = 120,
            DateOfBirth = new DateOnly(2002, 4, 15),
            Gender = Gender.Men,
            Contract = club is null ? null : new ContractInfo(address + 0x100, wage, contractExpires ?? Today.AddYears(2), Today.AddYears(-1), club),
            GameDate = Today,
            AskingPrice = 15_000_000,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = personality,
        };
    }

    static StaffRecord MakeStaff(ulong addr, int id, string first, string last, short job, short ca) => new()
    {
        Address = addr,
        StaffAddress = addr + 0x1000,
        Id = id,
        FirstName = first,
        LastName = last,
        JobCode = job,
        CurrentAbility = ca,
        PotentialAbility = (short)Math.Min(200, ca + 10),
        DateOfBirth = new DateOnly(1980, 6, 15),
        Nationality = new NationInfo(796, "England", "England"),
        Attributes = Enumerable.Repeat((byte)14, Enum.GetValues<StaffAttribute>().Length).ToArray(),
        Personality = Enumerable.Repeat((byte)12, Enum.GetValues<StaffPersonality>().Length).ToArray(),
        Kind = new StaffKind(0, 0, 0, null, false),
    };

    [Fact]
    public void ShortlistMatrixPanelAndWindow_RenderSideBySideComparison()
    {
        AvaloniaTestThread.Run(() =>
        {
            var clubA = new ClubInfo(0x5000, "Alpha FC", "AFC");
            var clubB = new ClubInfo(0x5001, "Beta FC", "BFC");
            var p1 = MakePlayer(0x1001, 90001, "Alpha", 155, 175, 16, 45_000, clubA);
            var p2 = MakePlayer(0x1002, 90002, "Beta", 142, 165, 14, 25_000, clubB);
            var p3 = MakePlayer(0x1003, 90003, "Gamma", 148, 170, 15, 35_000, clubA);

            var main = new MainWindow();
            Window? host = null;
            try
            {
                main.Show();
                AvaloniaTestThread.RunJobs();

                var panel = main.BuildShortlistMatrixPanel([p1, p2, p3], PlayerPosition.Striker, StrikerRole, TacticalStyle.HighPress);
                host = new Window { Content = panel, Width = 1180, Height = 760 };
                host.Show();
                AvaloniaTestThread.RunJobs();

                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                // 1 Metric column + 3 player columns
                Assert.Equal(4, grid.Columns.Count);
                Assert.NotNull(grid.ItemsSource);
                var openButtons = panel.GetVisualDescendants().OfType<Button>().Where(b => Equals(b.Content, Loc.T("Open", "Mở"))).ToArray();
                Assert.Equal(3, openButtons.Length);

                // Also smoke-test OpenShortlistMatrixWindow lifecycle
                main.OpenShortlistMatrixWindow([p1, p2]);
                AvaloniaTestThread.RunJobs();
                var popup = typeof(MainWindow).GetField("shortlistMatrixWindow", Private)!.GetValue(main) as Window;
                Assert.NotNull(popup);
                popup!.Close();
                AvaloniaTestThread.RunJobs();
            }
            finally
            {
                host?.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void FavoritesWindow_EnablesCompareInMatrixWithTwoOrMoreFavorites()
    {
        AvaloniaTestThread.Run(() =>
        {
            var club = new ClubInfo(0x5000, "Fav FC", "FFC");
            var p1 = MakePlayer(0x2001, 990001, "FavOne", 150, 170, 15, 30_000, club);
            var p2 = MakePlayer(0x2002, 990002, "FavTwo", 145, 165, 14, 20_000, club);

            bool had1 = FavoriteStore.Contains(p1.Id);
            bool had2 = FavoriteStore.Contains(p2.Id);
            IReadOnlyList<PlayerRecord>? compared = null;
            FavoritesWindow? win = null;

            try
            {
                FavoriteStore.Set(p1.Id!.Value, true);
                FavoriteStore.Set(p2.Id!.Value, true);

                win = new FavoritesWindow([p1, p2], _ => { }, list => compared = list);
                win.Show();
                AvaloniaTestThread.RunJobs();

                var compareBtn = win.GetVisualDescendants().OfType<Button>()
                    .Single(b => Equals(b.Content, Loc.T("Compare in Matrix", "So sánh Ma trận")));
                Assert.True(compareBtn.IsEnabled);

                compareBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.NotNull(compared);
                Assert.Equal(2, compared!.Count);
            }
            finally
            {
                win?.Close();
                FavoriteStore.Set(p1.Id!.Value, had1);
                FavoriteStore.Set(p2.Id!.Value, had2);
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void CompetitionEfficiencyView_RendersMoneyballLeagueTable()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var clubA = new ClubInfo(0x6000_0001, "Club Alpha", "ALP");
            var clubB = new ClubInfo(0x6000_0002, "Club Beta", "BET");
            var p1 = MakePlayer(0x3001, 91001, "StarA", 160, 175, 16, 40_000, clubA);
            var p2 = MakePlayer(0x3002, 91002, "StarB", 145, 160, 14, 25_000, clubB);

            var main = new MainWindow();
            Window? host = null;
            try
            {
                AttachTestSession(main, session, p1, p2);
                typeof(MainWindow).GetField("clubCache", Private)!.SetValue(main, new ClubEntry[]
                {
                    new(clubA.Address, 1, clubA.Name, clubA.ShortName, 0, []),
                    new(clubB.Address, 2, clubB.Name, clubB.ShortName, 0, []),
                });

                var comp = new CompetitionRecord(0x7000_0001, 0, 11, "Premier League", "PL", 190, 0, 0, 0, 0, null, null);
                var standings = new CompetitionStanding[]
                {
                    new(1, 0xA1, 0xB1, clubA.Address, 1, 40, 15, 52, 22, 16, 4, 2),
                    new(2, 0xA2, 0xB2, clubB.Address, 2, 32, 22, 40, 22, 12, 4, 6),
                };

                var view = main.BuildCompetitionEfficiencyView(comp, standings);
                host = new Window { Content = view, Width = 1120, Height = 720 };
                host.Show();
                AvaloniaTestThread.RunJobs();
                for (int i = 0; i < 60 && !view.GetVisualDescendants().OfType<DataGrid>().Any(); i++)
                {
                    Thread.Sleep(15);
                    AvaloniaTestThread.RunJobs();
                }

                var grid = view.GetVisualDescendants().OfType<DataGrid>().Single();
                Assert.NotNull(grid.ItemsSource);
                Assert.Equal(2, ((System.Collections.ICollection)grid.ItemsSource).Count);
            }
            finally
            {
                host?.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void Wave3A_RecruitmentRadar_StaffAuditor_And_YouthIntakeRadar_ConstructCleanly()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var clubInfo = new ClubInfo(0x5000_0000, "Test FC", "TFC");
            var player = MakePlayer(0x4001, 92001, "Starter", 145, 165, 15, 30_000, clubInfo);
            var candidate = MakePlayer(0x4002, 92002, "Target", 155, 175, 16, 25_000, new ClubInfo(0x5000_0001, "Rival FC", "RFC"));

            var main = new MainWindow();
            Window? radarHost = null;
            Window? auditorHost = null;
            try
            {
                AttachTestSession(main, session, player, candidate);
                main.Show();
                AvaloniaTestThread.RunJobs();

                // 1. RecruitmentRadarView
                var buildRadar = typeof(MainWindow).GetMethod("BuildRecruitmentRadarPanel", Private)!;
                var radarPanel = (Control)buildRadar.Invoke(main, [clubInfo, player, PlayerPosition.Striker, StrikerRole, TacticalStyle.Balanced, null])!;
                radarHost = new Window { Content = radarPanel, Width = 1180, Height = 740 };
                radarHost.Show();
                AvaloniaTestThread.RunJobs();
                Assert.Single(radarPanel.GetVisualDescendants().OfType<DataGrid>());

                // 2. StaffAuditorView
                var clubEntry = new ClubEntry(clubInfo.Address, 1, clubInfo.Name, clubInfo.ShortName, 0, []);
                var clubStaff = new StaffRecord[]
                {
                    MakeStaff(0x8001, 1, "Coach", "One", 16, 150),
                    MakeStaff(0x8002, 2, "Scout", "Two", 64, 145),
                };
                var buildAuditor = typeof(MainWindow).GetMethod("BuildClubStaffAuditorView", Private)!;
                var auditorPanel = (Control)buildAuditor.Invoke(main, [clubEntry, clubStaff])!;
                auditorHost = new Window { Content = auditorPanel, Width = 1120, Height = 740 };
                auditorHost.Show();
                AvaloniaTestThread.RunJobs();
                for (int i = 0; i < 60 && auditorPanel.GetVisualDescendants().OfType<DataGrid>().Count() < 2; i++)
                {
                    Thread.Sleep(15);
                    AvaloniaTestThread.RunJobs();
                }
                Assert.True(auditorPanel.GetVisualDescendants().OfType<DataGrid>().Count() >= 2);

                // 3. YouthIntakeRadarWindow
                var openIntake = typeof(MainWindow).GetMethod("OpenYouthIntakeRadarWindow", Private)!;
                openIntake.Invoke(main, null);
                AvaloniaTestThread.RunJobs();
                var intakeWin = typeof(MainWindow).GetField("youthIntakeRadarWindow", Private)!.GetValue(main) as Window;
                Assert.NotNull(intakeWin);
                intakeWin!.Close();
                AvaloniaTestThread.RunJobs();
            }
            finally
            {
                radarHost?.Close();
                auditorHost?.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void Wave3B_Compliance_Medical_And_ClubRisk_ConstructCleanly()
    {
        Window? complianceHost = null;
        Window? medicalHost = null;
        Window? riskHost = null;
        MainWindow? main = null;
        Control? riskView = null;
        GameSession? session = null;
        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                session = CreateTestSession(world);
                var clubInfo = new ClubInfo(0x5000_0000, "Test FC", "TFC");
                var clubEntry = new ClubEntry(clubInfo.Address, 1, clubInfo.Name, clubInfo.ShortName, 0, []);
                var expiring = MakePlayer(0x4002, 93002, "Expiring", 90, 110, 10, 250_000, new ClubInfo(clubInfo.Address, clubInfo.Name, clubInfo.ShortName), new DateOnly(2026, 7, 15));
                var firstTeam = new PlayerRecord[]
                {
                    MakePlayer(0x4001, 93001, "Starter", 145, 165, 15, 30_000, clubInfo),
                    expiring,
                };
                var reserves = new PlayerRecord[]
                {
                    MakePlayer(0x4003, 93003, "YouthCover", 115, 160, 13, 2_000, clubInfo),
                };

                main = new MainWindow();
                main.Show();
                AvaloniaTestThread.RunJobs();
                AttachTestSession(main, session, firstTeam.Concat(reserves).ToArray());

                var buildCompliance = typeof(MainWindow).GetMethod("BuildClubComplianceView", Private)!;
                var complianceView = (Control)buildCompliance.Invoke(main, [clubEntry, firstTeam])!;
                complianceHost = new Window { Content = complianceView, Width = 1140, Height = 760 };
                complianceHost.Show();
                AvaloniaTestThread.RunJobs();
                Assert.NotEmpty(complianceView.GetVisualDescendants().OfType<DataGrid>());

                var buildMedical = typeof(MainWindow).GetMethod("BuildClubMedicalView", Private)!;
                var medicalView = (Control)buildMedical.Invoke(main, [clubEntry, firstTeam, reserves])!;
                medicalHost = new Window { Content = medicalView, Width = 1140, Height = 760 };
                medicalHost.Show();
                AvaloniaTestThread.RunJobs();
                Assert.True(medicalView.GetVisualDescendants().OfType<DataGrid>().Count() >= 2);

                riskView = main.BuildClubRiskView(clubEntry, firstTeam);
                riskHost = new Window { Content = riskView, Width = 1140, Height = 760 };
                riskHost.Show();
                AvaloniaTestThread.RunJobs();
            });

            var wait = System.Diagnostics.Stopwatch.StartNew();
            bool riskReady = false;
            while (!riskReady && wait.ElapsedMilliseconds < 5000)
            {
                AvaloniaTestThread.Run(() =>
                {
                    AvaloniaTestThread.RunJobs();
                    riskReady = riskView!.GetVisualDescendants().OfType<DataGrid>().Any();
                });
                if (!riskReady) Thread.Sleep(15);
            }
            Assert.True(riskReady, "ClubRiskView did not finish async loading within 5s.");
        }
        finally
        {
            AvaloniaTestThread.Run(() =>
            {
                complianceHost?.Close();
                medicalHost?.Close();
                riskHost?.Close();
                main?.Close();
                session?.Dispose();
                AvaloniaTestThread.RunJobs();
            });
        }
    }
}
