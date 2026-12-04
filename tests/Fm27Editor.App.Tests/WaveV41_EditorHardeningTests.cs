using System.Collections;
using System.ComponentModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class WaveV41_EditorHardeningTests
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
        typeof(EditorBackend).GetProperty("State")!.SetValue(backend, new ConnectionState(ConnectionStatus.Connected, "Connected (test)"));
    }

    static void SetupGameDate(TestWorld world, DateOnly date)
    {
        var g = world.Profile.GameDate!.Primary;
        const ulong dateObj = 0x4000_0000;
        TestWorld.Set64(world.Memory.Map(TestWorld.ModuleBase + g.RootRva, 8), 0, dateObj);
        var obj = world.Memory.Map(dateObj, 0x800);
        if (g.ObjectVtableRva is { } vt) TestWorld.Set64(obj, 0, TestWorld.ModuleBase + vt);
        TestWorld.Set16(obj, g.DateOffset, (short)date.DayOfYear);
        TestWorld.Set16(obj, g.DateOffset + 2, (short)date.Year);
    }

    static bool WaitUntil(Func<bool> predicate, int timeoutMs = 5000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            bool ok = false;
            AvaloniaTestThread.Run(() =>
            {
                AvaloniaTestThread.RunJobs();
                ok = predicate();
            });
            if (ok) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    [Fact]
    public void UnavailabilityPanel_SaveIsDisabledInitially_AndEmptyDaysMeansPermanentOrUnbounded()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var i = world.Profile.Injuries!;
            var b = world.Profile.Bans!;

            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            const ulong holder = 0x5000_0000, banPtrArray = 0x5000_1000, banRecord = 0x5000_2000;
            Assert.True(world.Memory.TryWrite(world.Profile.PlayerField(player, i.Pointer), BitConverter.GetBytes(holder)));
            var holderBytes = world.Memory.Map(holder, 0x30);
            TestWorld.Set64(holderBytes, b.Vector, banPtrArray);
            TestWorld.Set64(holderBytes, b.Vector + 8, banPtrArray + 8);
            TestWorld.Set64(holderBytes, b.Vector + 16, banPtrArray + 8);
            TestWorld.Set64(world.Memory.Map(banPtrArray, 8), 0, banRecord);
            var rec = world.Memory.Map(banRecord, b.RecordSize);
            BitConverter.GetBytes(-1).CopyTo(rec, b.Item);
            rec[b.Scope] = 25;
            BitConverter.GetBytes((ushort)1).CopyTo(rec, b.Start);
            BitConverter.GetBytes((short)2026).CopyTo(rec, b.Start + 2);
            BitConverter.GetBytes((short)-1).CopyTo(rec, b.Days);
            rec[b.Points] = 0;
            rec[b.Reason] = 2;
            rec[b.Matches] = 3;
            rec[b.Fulfilled] = 0;

            using var session = CreateTestSession(world);
            var main = new MainWindow();
            Window? host = null;
            try
            {
                AttachTestSession(main, session, player);
                var panel = (Control)typeof(MainWindow).GetMethod("UnavailabilityPanel", Private)!.Invoke(main, [player])!;
                host = new Window { Content = panel, Width = 800, Height = 600 };
                host.Show();
                AvaloniaTestThread.RunJobs();

                var save = panel.GetLogicalDescendants().OfType<Button>().Single(btn => Equals(btn.Content, Loc.S("Save")));
                Assert.False(save.IsVisible);
                Assert.False(save.IsEnabled);

                var boxes = panel.GetVisualDescendants().OfType<TextBox>().ToArray();
                var daysBox = boxes.Single(tb => Equals(tb.Watermark, Loc.S("None")));
                Assert.Equal("", daysBox.Text);

                var matchesBox = boxes.Single(tb => tb.Text == "3");
                matchesBox.Text = "4";
                AvaloniaTestThread.RunJobs();
                Assert.True(save.IsEnabled);

                matchesBox.Text = "3";
                AvaloniaTestThread.RunJobs();
                Assert.False(save.IsEnabled);

                // BanEditor.Parse allows empty Days ("None") -> days == -1.
                var hostPanel = new StackPanel();
                var editor = typeof(MainWindow).GetMethod("BanCard", Private)!.Invoke(main,
                    [hostPanel, 25, -1, 2, 0, new DateOnly(2026, 1, 1), -1, 3, 0, null, null])!;
                object?[] parseArgs = [25, 2, null];
                var parsed = editor.GetType().GetMethod("Parse")!.Invoke(editor, parseArgs);
                Assert.NotNull(parsed);
                Assert.Equal(-1, (int)parsed!.GetType().GetProperty("Days")!.GetValue(parsed)!);
            }
            finally
            {
                host?.Close();
                main.Close();
            }
        });
    }

    [Fact]
    public void FreezerRowItem_UpdatesBoundCellTextAndForegroundImmediately()
    {
        AvaloniaTestThread.Run(() =>
        {
            var item = new MainWindow.FreezerRowItem
            {
                Id = 1,
                IsFrozen = false,
                Name = "Test Player",
            };

            var changedProps = new List<string>();
            ((INotifyPropertyChanged)item).PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is not null) changedProps.Add(e.PropertyName);
            };

            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                ItemsSource = new[] { item },
            };
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = Loc.S("Frozen"),
                Width = new DataGridLength(78),
                CellTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<MainWindow.FreezerRowItem>((_, _) =>
                {
                    var tb = new TextBlock();
                    tb.Bind(TextBlock.TextProperty, new Binding(nameof(MainWindow.FreezerRowItem.FrozenText)));
                    tb.Bind(TextBlock.ForegroundProperty, new Binding(nameof(MainWindow.FreezerRowItem.FrozenForeground)));
                    return tb;
                }),
            });

            var host = new Window { Content = grid, Width = 400, Height = 200 };
            try
            {
                host.Show();
                AvaloniaTestThread.RunJobs();
                host.UpdateLayout();

                var cellText = grid.GetVisualDescendants().OfType<DataGridCell>()
                    .SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>())
                    .Single();

                Assert.Equal(Loc.S("False"), cellText.Text);
                Assert.Equal(AppTheme.Brush("#64748B"), cellText.Foreground);

                item.IsFrozen = true;
                AvaloniaTestThread.RunJobs();

                Assert.Contains(nameof(MainWindow.FreezerRowItem.IsFrozen), changedProps);
                Assert.Contains(nameof(MainWindow.FreezerRowItem.FrozenText), changedProps);
                Assert.Contains(nameof(MainWindow.FreezerRowItem.FrozenForeground), changedProps);
                Assert.Equal(Loc.S("True"), cellText.Text);
                Assert.Equal(AppTheme.Brush("#38BDF8"), cellText.Foreground);

                item.IsFrozen = false;
                AvaloniaTestThread.RunJobs();

                Assert.Equal(Loc.S("False"), cellText.Text);
                Assert.Equal(AppTheme.Brush("#64748B"), cellText.Foreground);
            }
            finally { host.Close(); }
        });
    }

    [Fact]
    public void PlayerInformationView_HandlesCorruptedArrivedInCountryWithoutThrowing()
    {
        Assert.Null(SquadComplianceAnalyzer.DecodeArrivedInCountry(0));
        Assert.Null(SquadComplianceAnalyzer.DecodeArrivedInCountry(20251301));
        Assert.Null(SquadComplianceAnalyzer.DecodeArrivedInCountry(20250230));
        Assert.Null(SquadComplianceAnalyzer.DecodeArrivedInCountry(18500101));
        Assert.Equal(new DateOnly(2024, 2, 29), SquadComplianceAnalyzer.DecodeArrivedInCountry(20240229));

        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            SetupGameDate(world, new DateOnly(2026, 12, 3));
            // Write corrupted/zero ArrivedInCountry date bytes at 0x3A8 (day 0, year 0).
            world.Memory.TryWrite(TestWorld.Mainoo + 0x3A8, new byte[4]);

            using var session = CreateTestSession(world);
            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            var main = new MainWindow();
            try
            {
                AttachTestSession(main, session, player);
                var panel = (Control)typeof(MainWindow).GetMethod("InformationPanel", Private)!.Invoke(main, [player])!;
                Assert.NotNull(panel);
            }
            finally { main.Close(); }
        });
    }

    [Fact]
    public void TransferClauseReader_VectoredUsesMethodCompetitionsOverride()
    {
        var world = new TestWorld();
        var k = world.Profile.Club!;
        var t = k.TransferClauses!;
        Assert.False(t.Scan);

        const ulong clubAddr = 0x6000_0000, holderAddr = 0x6000_1000, ptrArray = 0x6000_2000, clauseAddr = 0x6000_3000;
        var clubBytes = world.Memory.Map(clubAddr, 0x200);
        TestWorld.Set64(clubBytes, 0, TestWorld.ModuleBase + k.ClubVtableRva);
        TestWorld.Set64(clubBytes, t.Pointer, holderAddr);

        var holderBytes = world.Memory.Map(holderAddr, 24);
        TestWorld.Set64(holderBytes, 0, ptrArray);
        TestWorld.Set64(holderBytes, 8, ptrArray + 8);
        TestWorld.Set64(holderBytes, 16, ptrArray + 8);
        TestWorld.Set64(world.Memory.Map(ptrArray, 8), 0, clauseAddr);

        var clauseBytes = world.Memory.Map(clauseAddr, 0x38);
        TestWorld.Set64(clauseBytes, 0, TestWorld.ModuleBase + t.CompetitionBonusVtableRva!.Value);
        BitConverter.GetBytes(12345).CopyTo(clauseBytes, 0x08);
        TestWorld.Set16(clauseBytes, 0x10, 1);
        TestWorld.Set16(clauseBytes, 0x12, 2028);
        BitConverter.GetBytes(42).CopyTo(clauseBytes, 0x24);
        BitConverter.GetBytes(500_000).CopyTo(clauseBytes, 0x28);
        TestWorld.Set64(clauseBytes, 0x30, 0);

        var initialComp = new CompetitionInfo(0x7000_0000, "Initial Cup", "IC");
        var overrideComp = new CompetitionInfo(0x7000_1000, "Override League", "OL");

        var reader = new TransferClauseReader(
            world.Memory,
            world.Profile,
            TestWorld.ModuleBase,
            new Dictionary<int, CompetitionInfo> { [42] = initialComp });

        var clauses = reader.Read(clubAddr, new Dictionary<int, CompetitionInfo> { [42] = overrideComp });
        var clause = Assert.Single(clauses);
        Assert.Equal(TransferClauseKind.CompetitionBonus, clause.Kind);
        Assert.Equal(42, clause.CompetitionIndex);
        Assert.Same(overrideComp, clause.Competition);
    }

    [Fact]
    public void RetiringAndFutureGrids_HandleEnterViaTunnelingAndRefreshHeadersOnLanguageChange()
    {
        string tempLangFile = Path.Combine(Path.GetTempPath(), $"fm27-v41-lang-{Guid.NewGuid():N}.txt");
        string? prevOverride = LanguageSetting.SettingPathOverride;
        AppLanguage prevLang = LanguageSetting.Current;
        LanguageSetting.SettingPathOverride = tempLangFile;

        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                using var session = CreateTestSession(world);
                var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;

                var main1 = new MainWindow();
                Window? host1 = null;
                try
                {
                    AttachTestSession(main1, session, player);
                    var playerTabs1 = (IList)typeof(MainWindow).GetField("playerTabs", Private)!.GetValue(main1)!;
                    var retiringView = (Control)typeof(MainWindow).GetMethod("BuildRetiringView", Private)!.Invoke(main1, null)!;
                    var retiringGrid = (DataGrid)typeof(MainWindow).GetField("retiringGrid", Private)!.GetValue(main1)!;
                    var retiringRow = new MainWindow.RetiringRow(player.DisplayName, player.Age, "", "", new DateOnly(2028, 6, 30), player, null);
                    retiringGrid.ItemsSource = new[] { retiringRow };

                    host1 = new Window { Content = retiringView, Width = 800, Height = 500 };
                    host1.Show();
                    AvaloniaTestThread.RunJobs();
                    retiringGrid.SelectedItem = retiringRow;
                    var enter1 = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
                    retiringGrid.RaiseEvent(enter1);
                    Assert.True(enter1.Handled);
                    Assert.Single(playerTabs1);
                }
                finally
                {
                    host1?.Close();
                    main1.Close();
                }

                var main2 = new MainWindow();
                Window? host2 = null;
                try
                {
                    AttachTestSession(main2, session, player);
                    var playerTabs2 = (IList)typeof(MainWindow).GetField("playerTabs", Private)!.GetValue(main2)!;
                    var futureView = (Control)typeof(MainWindow).GetMethod("BuildFutureTransfersView", Private)!.Invoke(main2, null)!;
                    var futureGrid = (DataGrid)typeof(MainWindow).GetField("futureGrid", Private)!.GetValue(main2)!;
                    var proposal = new TransferProposal(0x8000, ProposalType.Transfer, 1, "Club A", "Club B", 1_000_000, 5);
                    var futureRow = new MainWindow.FutureTransferRow(player, new FutureTransfer(proposal, 0x8100, new DateOnly(2027, 7, 1), 0));
                    futureGrid.ItemsSource = new[] { futureRow };

                    host2 = new Window { Content = futureView, Width = 800, Height = 500 };
                    host2.Show();
                    AvaloniaTestThread.RunJobs();

                    LanguageSetting.Set(AppLanguage.Vietnamese);
                    AvaloniaTestThread.RunJobs();
                    var firstHeader = Assert.IsType<TextBlock>(futureGrid.Columns[0].Header);
                    Assert.Equal(Loc.S("Name"), firstHeader.Text);

                    LanguageSetting.Set(AppLanguage.English);
                    AvaloniaTestThread.RunJobs();

                    futureGrid.SelectedItem = futureRow;
                    var enter2 = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
                    futureGrid.RaiseEvent(enter2);
                    Assert.True(enter2.Handled);
                    Assert.Single(playerTabs2);
                }
                finally
                {
                    host2?.Close();
                    main2.Close();
                }
            });
        }
        finally
        {
            AvaloniaTestThread.Run(() => LanguageSetting.Set(prevLang));
            LanguageSetting.SettingPathOverride = prevOverride;
            try { if (File.Exists(tempLangFile)) File.Delete(tempLangFile); } catch (IOException) { }
        }
    }

    [Fact]
    public void SquadGrid_HandlesEnterViaTunnelingStrategy()
    {
        MainWindow? main = null;
        Window? host = null;
        GameSession? session = null;
        DataGrid? squadGrid = null;
        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                session = CreateTestSession(world);
                var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                main = new MainWindow();
                AttachTestSession(main, session, player);

                Func<IReadOnlyList<PlayerRecord>> getSquad = () => [player];
                object?[] args = [getSquad, false, null, null, null];
                var squadPanel = (Control)typeof(MainWindow).GetMethod("BuildSquadGridAndActions", Private)!.Invoke(main, args)!;
                squadGrid = squadPanel.GetVisualDescendants().OfType<DataGrid>().Single();

                host = new Window { Content = squadPanel, Width = 1000, Height = 600 };
                host.Show();
                AvaloniaTestThread.RunJobs();
            });

            Assert.True(WaitUntil(() => squadGrid!.ItemsSource is IEnumerable items && items.Cast<object>().Any()));

            AvaloniaTestThread.Run(() =>
            {
                var playerTabs = (IList)typeof(MainWindow).GetField("playerTabs", Private)!.GetValue(main)!;
                squadGrid!.SelectedItem = squadGrid.ItemsSource!.Cast<object>().First();
                var enter = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
                squadGrid.RaiseEvent(enter);
                Assert.True(enter.Handled);
                Assert.Single(playerTabs);
            });
        }
        finally
        {
            AvaloniaTestThread.Run(() =>
            {
                host?.Close();
                main?.Close();
            });
            session?.Dispose();
        }
    }
}
