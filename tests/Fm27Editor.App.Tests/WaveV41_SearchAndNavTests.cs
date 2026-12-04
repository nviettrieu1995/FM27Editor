using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class WaveV41_SearchAndNavTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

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
        typeof(EditorBackend).GetProperty("Edits")!.SetValue(backend, new EditService(session.Writer, session.Players));
        typeof(EditorBackend).GetProperty("State")!.SetValue(backend, new ConnectionState(ConnectionStatus.Connected, "Connected (test)"));
    }

    static PlayerRecord MakePlayer(
        ulong address,
        int id,
        string name,
        short ca = 140,
        string? fullName = null,
        ClubInfo? club = null,
        NationInfo? nation = null)
    {
        var attrs = new byte[Enum.GetValues<PlayerAttribute>().Cast<int>().Max() + 1];
        Array.Fill(attrs, (byte)60);
        var pos = new byte[Enum.GetValues<PlayerPosition>().Cast<int>().Max() + 1];
        pos[(int)PlayerPosition.Striker] = 20;
        var pers = new byte[Enum.GetValues<PersonalityAttribute>().Cast<int>().Max() + 1];
        Array.Fill(pers, (byte)10);
        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = id,
            CommonName = name,
            FullName = fullName ?? name,
            CurrentAbility = ca,
            PotentialAbility = (short)(ca + 10),
            HomeReputation = 5000,
            CurrentReputation = 5000,
            WorldReputation = 5000,
            Height = 180,
            Contract = club is not null ? new ContractInfo(address + 0x100, 1000, null, null, club) : null,
            Nationality = nation,
            RawAttributes = attrs,
            AttributeScale = 5,
            Positions = pos,
            Personality = pers,
        };
    }

    static string? GetTabHeaderText(Border button) =>
        button.Child is StackPanel { Children: [TextBlock text, _] } ? text.Text : null;

    [Fact]
    public void MainGrid_EnterKey_OpensSelectedPlayerViaTunnelHandler()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var main = new MainWindow();
            try
            {
                var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                main.Show();
                AvaloniaTestThread.RunJobs();
                AttachTestSession(main, session, player);
                main.UpdateLayout();

                var grid = (DataGrid)typeof(MainWindow).GetField("grid", Private)!.GetValue(main)!;
                var playerTabs = (IList)typeof(MainWindow).GetField("playerTabs", Private)!.GetValue(main)!;
                var activeButtonField = typeof(MainWindow).GetField("activeEntityButton", Private)!;

                grid.ItemsSource = new[] { player };
                grid.SelectedItem = player;
                main.UpdateLayout();

                var args = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Enter,
                    KeyModifiers = KeyModifiers.None,
                };
                grid.RaiseEvent(args);

                Assert.True(args.Handled);
                Assert.Single(playerTabs);
                var tab = playerTabs[0]!;
                var tabButton = (Border)tab.GetType().GetField("Button")!.GetValue(tab)!;
                Assert.Same(tabButton, activeButtonField.GetValue(main));
            }
            finally
            {
                main.Close();
            }
        });
    }

    [Fact]
    public void PlayerSearchIndex_PreFoldedSearch_MatchesAccentsMultiWordAndId()
    {
        var sesko = MakePlayer(
            1,
            43124203,
            "Bruno Šeško",
            ca: 165,
            club: new ClubInfo(10, "RB Leipzig", "RBL"),
            nation: new NationInfo(20, "Slovenia", "SVN", 1));
        var morata = MakePlayer(
            2,
            19023456,
            "Álvaro Morata",
            ca: 155,
            club: new ClubInfo(11, "AC Milan", "MIL"),
            nation: new NationInfo(21, "España", "ESP", 2));
        var hai = MakePlayer(
            3,
            77001122,
            "Nguyễn Quang Hải",
            ca: 135,
            club: new ClubInfo(12, "Công An Hà Nội", "CAHN"),
            nation: new NationInfo(22, "Việt Nam", "VIE", 3));

        IReadOnlyList<object> source = [sesko, morata, hai];
        var index = new PlayerSearchIndex();
        var module = new PlayersModule();
        var sort = new PlayerSortSpec();

        Assert.Equal([sesko], index.Filter(source, module, new PlayerFilter { NameQuery = "sesko" }, sort));
        Assert.Equal([morata], index.Filter(source, module, new PlayerFilter { NameQuery = "alvaro" }, sort));
        Assert.Equal([hai], index.Filter(source, module, new PlayerFilter { NameQuery = "quang hai" }, sort));
        Assert.Equal([hai], index.Filter(source, module, new PlayerFilter { NameQuery = "nguyen viet nam" }, sort));
        Assert.Equal([hai], index.Filter(source, module, new PlayerFilter { NameQuery = "770011" }, sort));
        Assert.Equal([sesko], index.Filter(source, module, new PlayerFilter { NameQuery = "43124203" }, sort));
        Assert.Equal([hai], index.Filter(source, module, new PlayerFilter { Club = "ha noi" }, sort));
        Assert.Equal([morata], index.Filter(source, module, new PlayerFilter { Nationality = "espana" }, sort));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            index.Filter(source, module, new PlayerFilter { NameQuery = "alvaro" }, sort, cts.Token));
    }

    [Fact]
    public void UnifiedSearch_PreFoldedIndex_MatchesAccentsIdsAndRespectsCancellation()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            try
            {
                var rodriguez = MakePlayer(
                    100,
                    112233,
                    "Álvaro Rodríguez",
                    ca: 150,
                    club: new ClubInfo(200, "Getafe CF", "GET"),
                    nation: new NationInfo(300, "Uruguay", "URU", 4));
                var atletico = new ClubEntry(400, 1687, "Atlético de Madrid", "Atléti", 500, []);

                typeof(MainWindow).GetField("rows", Private)!.SetValue(main, new object[] { rodriguez });
                typeof(MainWindow).GetField("unifiedClubs", Private)!.SetValue(main, new[] { atletico });

                var playerHits = main.SearchUnifiedForTest("alvaro");
                var playerHit = Assert.Single(playerHits);
                Assert.Equal("PLAYER", playerHit.Kind);
                Assert.Equal("Álvaro Rodríguez", playerHit.Name);

                var clubHits = main.SearchUnifiedForTest("atletico");
                var clubHit = Assert.Single(clubHits);
                Assert.Equal("CLUB", clubHit.Kind);
                Assert.Equal("Atlético de Madrid", clubHit.Name);

                var idHits = main.SearchUnifiedForTest("1687");
                var idHit = Assert.Single(idHits);
                Assert.Equal("CLUB", idHit.Kind);
                Assert.Equal(1014, idHit.TotalScore);

                using var cts = new CancellationTokenSource();
                cts.Cancel();
                Assert.Throws<OperationCanceledException>(() => main.SearchUnifiedForTest("atletico", cts.Token));
            }
            finally
            {
                main.Close();
            }
        });
    }

    [Fact]
    public void OnSectionEdited_FalseClearsDirtyStarOnlyWhenNoOtherDraftRemains()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var main = new MainWindow();
            try
            {
                var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                main.Show();
                AvaloniaTestThread.RunJobs();
                AttachTestSession(main, session, player);
                main.UpdateLayout();

                typeof(MainWindow).GetMethod("ShowDetailTab", Private)!.Invoke(main, [player]);
                var playerTabs = (IList)typeof(MainWindow).GetField("playerTabs", Private)!.GetValue(main)!;
                var tab = Assert.Single(playerTabs.Cast<object>());
                var tabType = tab.GetType();
                var dirtyField = tabType.GetField("Dirty")!;
                var tabButton = (Border)tabType.GetField("Button")!.GetValue(tab)!;
                var onSectionEdited = typeof(MainWindow).GetMethod("OnSectionEdited", Private)!;

                onSectionEdited.Invoke(main, ["player", true]);
                Assert.True((bool)dirtyField.GetValue(tab)!);
                Assert.EndsWith(" *", GetTabHeaderText(tabButton), StringComparison.Ordinal);

                onSectionEdited.Invoke(main, ["player", false]);
                Assert.False((bool)dirtyField.GetValue(tab)!);
                Assert.DoesNotContain("*", GetTabHeaderText(tabButton) ?? "", StringComparison.Ordinal);

                // When a draft still has pending changes, clearing one section must NOT falsely clear the tab star.
                var drafts = (Dictionary<ulong, PlayerDraft>)typeof(MainWindow).GetField("drafts", Private)!.GetValue(main)!;
                var caField = PlayerFields.All.Single(f => f.Id == "CA");
                drafts[player.Address].Stage(caField, player.CurrentAbility + 5);
                onSectionEdited.Invoke(main, ["player", true]);
                onSectionEdited.Invoke(main, ["player", false]);

                Assert.True((bool)dirtyField.GetValue(tab)!);
                Assert.EndsWith(" *", GetTabHeaderText(tabButton), StringComparison.Ordinal);
            }
            finally
            {
                main.Close();
            }
        });
    }

    [Fact]
    public async Task EntityTabNavigation_AltLeftRightAndContextMenuActionsWorkCleanly()
    {
        var world = new TestWorld();
        using var session = CreateTestSession(world);
        MainWindow? main = null;
        Task? closeOthersTask = null;
        Border b2 = null!;
        IList playerTabs = null!;
        FieldInfo activeButtonField = null!;

        AvaloniaTestThread.Run(() =>
        {
            var p1 = MakePlayer(0x1001, 101, "Alpha One", ca: 150);
            var p2 = MakePlayer(0x1002, 102, "Bravo Two", ca: 160);
            var p3 = MakePlayer(0x1003, 103, "Charlie Three", ca: 170);

            main = new MainWindow();
            main.Show();
            AvaloniaTestThread.RunJobs();
            AttachTestSession(main, session, p1, p2, p3);
            main.UpdateLayout();

            var showDetail = typeof(MainWindow).GetMethod("ShowDetailTab", Private)!;
            showDetail.Invoke(main, [p1]);
            showDetail.Invoke(main, [p2]);
            showDetail.Invoke(main, [p3]);

            playerTabs = (IList)typeof(MainWindow).GetField("playerTabs", Private)!.GetValue(main)!;
            activeButtonField = typeof(MainWindow).GetField("activeEntityButton", Private)!;
            var backBtn = (Button)typeof(MainWindow).GetField("navBackButton", Private)!.GetValue(main)!;
            var fwdBtn = (Button)typeof(MainWindow).GetField("navForwardButton", Private)!.GetValue(main)!;

            Border ButtonOf(int index)
            {
                var tab = playerTabs[index]!;
                return (Border)tab.GetType().GetField("Button")!.GetValue(tab)!;
            }

            var b1 = ButtonOf(0);
            b2 = ButtonOf(1);
            var b3 = ButtonOf(2);

            Assert.Same(b3, activeButtonField.GetValue(main));
            Assert.True(backBtn.IsEnabled);
            Assert.False(fwdBtn.IsEnabled);

            main.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left, KeyModifiers = KeyModifiers.Alt });
            Assert.Same(b2, activeButtonField.GetValue(main));
            Assert.True(backBtn.IsEnabled);
            Assert.True(fwdBtn.IsEnabled);

            main.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left, KeyModifiers = KeyModifiers.Alt });
            Assert.Same(b1, activeButtonField.GetValue(main));
            Assert.False(backBtn.IsEnabled);
            Assert.True(fwdBtn.IsEnabled);

            main.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Alt });
            Assert.Same(b2, activeButtonField.GetValue(main));

            // Plain Left arrow without Alt on a TextBox must not navigate tabs.
            var searchBox = (TextBox)typeof(MainWindow).GetField("search", Private)!.GetValue(main)!;
            searchBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left, KeyModifiers = KeyModifiers.None });
            Assert.Same(b2, activeButtonField.GetValue(main));

            // ContextMenu on tab chip includes Close, Close Others, Close Unmodified, Copy ID.
            Assert.NotNull(b2.ContextMenu);
            var headers = b2.ContextMenu.Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).ToArray();
            Assert.Contains(Loc.T("Close", "Đóng"), headers);
            Assert.Contains(Loc.T("Close Others", "Đóng các tab khác"), headers);
            Assert.Contains(Loc.T("Close Unmodified", "Đóng tab chưa sửa"), headers);
            Assert.Contains(Loc.T("Copy ID", "Sao chép ID"), headers);

            // Close Unmodified keeps dirty tab b2 and prunes closed tabs from history.
            var tab2 = playerTabs[1]!;
            tab2.GetType().GetField("Dirty")!.SetValue(tab2, true);
            main.CloseUnmodifiedEntityTabs();

            Assert.Single(playerTabs);
            Assert.Same(b2, activeButtonField.GetValue(main));
            Assert.False(backBtn.IsEnabled);
            Assert.False(fwdBtn.IsEnabled);

            // Re-open clean tabs and verify Close Others keeps only the target tab.
            showDetail.Invoke(main, [p1]);
            showDetail.Invoke(main, [p3]);
            Assert.Equal(3, playerTabs.Count);
            closeOthersTask = main.CloseOtherEntityTabsAsync(b2);
        });

        try
        {
            await closeOthersTask!.WaitAsync(TimeSpan.FromSeconds(10));
            AvaloniaTestThread.Run(() =>
            {
                Assert.Single(playerTabs);
                Assert.Same(b2, activeButtonField.GetValue(main));
            });
        }
        finally
        {
            if (main is not null)
                AvaloniaTestThread.Run(() => main.Close());
        }
    }

    [Fact]
    public void GameDateBadge_UsesDateSettingFormatInsteadOfFixedMonthPattern()
    {
        var sample = new DateOnly(2026, 7, 15);
        Assert.Equal(sample.ToString(DateSetting.Pattern, System.Globalization.CultureInfo.InvariantCulture), DateSetting.Format(sample));
    }
}
