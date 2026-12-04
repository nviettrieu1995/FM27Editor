using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using Fm27Editor.Core.Staff;
using Fm27Editor.Core.Stadiums;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class WaveA_MassEditAndStaffTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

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

    static PlayerRecord MakePlayer(ulong address, int id, string name, Gender gender = Gender.Men, ClubInfo? club = null)
    {
        var raw = Enumerable.Repeat((byte)70, 64).ToArray();
        var positions = Enumerable.Repeat((byte)20, Enum.GetValues<PlayerPosition>().Length).ToArray();
        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = id,
            FirstName = name,
            LastName = $"#{id}",
            CurrentAbility = 150,
            PotentialAbility = 175,
            Height = 178,
            HomeReputation = 5000,
            CurrentReputation = 5000,
            WorldReputation = 5000,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = Enumerable.Repeat((byte)14, Enum.GetValues<PersonalityAttribute>().Length).ToArray(),
            Gender = gender,
            Contract = club is null ? null : new ContractInfo(address + 0x400, 1000, null, null, club),
        };
    }

    static StaffRecord MakeStaff(ulong addr, int id, string first, string last, short job, short ca, bool manager = false) => new()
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
        Kind = new StaffKind(0, 0, 0, null, manager),
    };

    [Fact]
    public void StaffFilterPanel_FilterCount_IncludesTrainingInputs()
    {
        AvaloniaTestThread.Run(() =>
        {
            var panel = new StaffFilterPanel([], new DateOnly(2026, 12, 3));
            var genderCombo = (ComboBox)typeof(StaffFilterPanel).GetField("genderCombo", Private)!.GetValue(panel)!;
            genderCombo.SelectedIndex = 2; // All
            Assert.Equal(0, panel.FilterCount());

            var trainingInputs = (List<(TrainingCategory Category, TextBox Min, TextBox Max)>)
                typeof(StaffFilterPanel).GetField("trainingInputs", Private)!.GetValue(panel)!;
            Assert.NotEmpty(trainingInputs);

            trainingInputs[0].Min.Text = "3.5";
            Assert.Equal(1, panel.FilterCount());

            trainingInputs[0].Max.Text = "5.0";
            Assert.Equal(1, panel.FilterCount());

            trainingInputs[1].Max.Text = "4.0";
            Assert.Equal(2, panel.FilterCount());

            panel.Clear();
            genderCombo.SelectedIndex = 2;
            Assert.Equal(0, panel.FilterCount());
        });
    }

    [Fact]
    public void PlayerProposalsView_OfferContractWageNumericEquality_DoesNotFalseDirty()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            try
            {
                var offer = new OfferContract(0x1000, 1, false, 5000, (int)ContractType.FullTime, false,
                    new DateOnly(2026, 7, 1), new DateOnly(2029, 6, 30), "");
                var boxMethod = typeof(MainWindow).GetMethod("OfferContractBox", Private)!;
                object?[] args = [offer, (Action)(() => { }), null];
                var editor = boxMethod.Invoke(main, args)!;
                var editorType = editor.GetType();
                var wages = (TextBox)editorType.GetField("Wages")!.GetValue(editor)!;
                var changedMethod = editorType.GetMethod("Changed")!;

                Assert.Equal("5,000", wages.Text);
                Assert.False((bool)changedMethod.Invoke(editor, null)!);

                wages.Text = "5000";
                Assert.False((bool)changedMethod.Invoke(editor, null)!);

                wages.Text = "5001";
                Assert.True((bool)changedMethod.Invoke(editor, null)!);

                wages.Text = "invalid";
                Assert.True((bool)changedMethod.Invoke(editor, null)!);
            }
            finally
            {
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void MassEditWindow_MatchCaToPaAndPresets_DoNotLeakAcrossPlayerAndCoach()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var main = new MainWindow();
            AttachTestSession(main, session);
            var massEdit = new MassEditWindow(main);
            try
            {
                var apply = (Button)typeof(MassEditWindow).GetField("apply", Private)!.GetValue(massEdit)!;
                var playerMatch = (CheckBox)typeof(MassEditWindow).GetField("playerMatchCaToPa", Private)!.GetValue(massEdit)!;
                var coachMatch = (CheckBox)typeof(MassEditWindow).GetField("coachMatchCaToPa", Private)!.GetValue(massEdit)!;
                var snap = typeof(MassEditWindow).GetMethod("SnapshotPlanInputs", Private)!;
                var planPlayerMatch = typeof(MassEditWindow).GetField("planPlayerMatchCaToPa", Private)!;
                var planCoachMatch = typeof(MassEditWindow).GetField("planCoachMatchCaToPa", Private)!;
                var planPresetAll = typeof(MassEditWindow).GetField("planPresetAll", Private)!;

                Assert.False(apply.IsEnabled);

                playerMatch.IsChecked = true;
                Assert.True(apply.IsEnabled);
                snap.Invoke(massEdit, null);
                Assert.True((bool)planPlayerMatch.GetValue(massEdit)!);
                Assert.False((bool)planCoachMatch.GetValue(massEdit)!);
                Assert.False((bool)planPresetAll.GetValue(massEdit)!);

                playerMatch.IsChecked = false;
                Assert.False(apply.IsEnabled);

                coachMatch.IsChecked = true;
                Assert.True(apply.IsEnabled);
                snap.Invoke(massEdit, null);
                Assert.False((bool)planPlayerMatch.GetValue(massEdit)!);
                Assert.True((bool)planCoachMatch.GetValue(massEdit)!);
                Assert.False((bool)planPresetAll.GetValue(massEdit)!);
            }
            finally
            {
                massEdit.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void MassEditPlanOthers_MoneyFormatsClubMoneyOnly_NotStadiumFields()
    {
        var kindType = typeof(MassEditWindow).GetNestedType("Kind", BindingFlags.NonPublic)!;
        var fieldInputType = typeof(MassEditWindow).GetNestedType("FieldInput", BindingFlags.NonPublic)!;
        var moneyMethod = typeof(MassEditWindow).GetMethod("Money", PrivateStatic)!;

        var clubKind = Enum.Parse(kindType, "ClubField");
        var stadiumKind = Enum.Parse(kindType, "StadiumField");
        var clubInput = Activator.CreateInstance(fieldInputType, clubKind, (int)ClubField.Balance, "Balance", 0L, 1_000_000L, 1, 50_000L)!;
        var stadiumInput = Activator.CreateInstance(fieldInputType, stadiumKind, (int)StadiumField.Capacity, "Capacity", 0L, 1_000_000L, 1, 50_000L)!;

        Assert.Equal(CurrencySetting.Format(50_000L), moneyMethod.Invoke(null, [clubInput, 50_000L]));
        Assert.Equal(50_000L, moneyMethod.Invoke(null, [stadiumInput, 50_000L]));
    }

    [Fact]
    public void StaffListView_EnterKeyUsesTunnelAndHandlesSelectedStaffRow()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var main = new MainWindow();
            AttachTestSession(main, session);
            var staff = MakeStaff(0x8001, 1, "Alex", "Ferguson", 16, 190, manager: true);
            var staffScreen = typeof(MainWindow).GetField("staffScreen", Private)!.GetValue(main)!;
            var row = new StaffRow(staff, staff.DisplayName, "Manager", "Test FC", "Scotland", 46, 190, 195);
            typeof(EntityScreen<StaffRecord, StaffRow, StaffDraft>).GetProperty("Rows")!.SetValue(staffScreen, new[] { row });

            var listRow = new StaffListRow(staff, "Manager", "Test FC", "Scotland", 46, 190, 195, "");
            var scope = new ClubStaffScope(session);
            var table = (Control)typeof(MainWindow).GetMethod("BuildStaffTable", Private)!
                .Invoke(main, [new[] { listRow }, scope, (Action)(() => { }), null])!;
            var host = new Window { Width = 1000, Height = 600, Content = table };
            try
            {
                host.Show();
                AvaloniaTestThread.RunJobs();

                var grid = table.GetVisualDescendants().OfType<DataGrid>().Single();
                grid.SelectedIndex = 0;
                grid.Focus();
                AvaloniaTestThread.RunJobs();

                var enter = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
                grid.RaiseEvent(enter);
                AvaloniaTestThread.RunJobs();

                Assert.True(enter.Handled);
            }
            finally
            {
                host.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }

    [Fact]
    public void PlayerComparisonView_AllowsWomenPlayers_AndUsesThemeAwareRadarBrushes()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            using var session = CreateTestSession(world);
            var womenClub = new ClubInfo(0x5000_0002, "Arsenal Women", "ARS", Gender.Women);
            var womanA = MakePlayer(0x2001, 50001, "Beth Mead", Gender.Women, womenClub);
            var womanB = MakePlayer(0x2002, 50002, "Leah Williamson", Gender.Women, womenClub);

            var main = new MainWindow();
            AttachTestSession(main, session, womanA, womanB);
            Window? host = null;
            try
            {
                typeof(MainWindow).GetField("compareWith", Private)!.SetValue(main, womanB.Address);
                var panel = (Control)typeof(MainWindow).GetMethod("ComparisonPanel", Private)!.Invoke(main, [womanA])!;
                host = new Window { Width = 1100, Height = 820, Content = new ScrollViewer { Content = panel } };
                host.Show();
                AvaloniaTestThread.RunJobs();

                var polygons = panel.GetVisualDescendants().OfType<Polygon>().ToArray();
                Assert.Contains(polygons, p => ReferenceEquals(p.Fill, UiKit.Brush("#2EF59E0B")));
                Assert.Contains(polygons, p => ReferenceEquals(p.Fill, UiKit.Brush("#2E22D3EE")));
                Assert.Contains(panel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == womanA.DisplayName);
                Assert.Contains(panel.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, womanB.DisplayName + "  ▾"));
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
    public void PlayerActionsView_ToolSections_UsesLocalizedTitleInsteadOfHardcodedChung()
    {
        AvaloniaTestThread.Run(() =>
        {
            var stack = new StackPanel();
            stack.Children.Add(new Button { Content = "Heal" });
            var result = (Control)typeof(MainWindow).GetMethod("ToolSections", PrivateStatic)!.Invoke(null, [stack])!;
            var labels = result.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("General", labels);
            Assert.DoesNotContain("Chung", labels);
        });
    }

    [Fact]
    public void StaffView_ReloadAddress_PreservesDirectStaffVectorVsPersonAddress()
    {
        var steamWorld = new TestWorld();
        using var steamSession = CreateTestSession(steamWorld);
        var staff = MakeStaff(0x1000_0000, 123, "Test", "Coach", 2, 140);

        var reloadAddrMethod = typeof(StaffScreen).GetMethod("ReloadAddress", PrivateStatic)!;
        Assert.Equal(staff.Address, (ulong)reloadAddrMethod.Invoke(null, [steamSession, staff])!);

        var gamePassProfile = GameSession.BuiltInProfiles().Single(p => p.Build == "27.0.0+2493426 Game Pass");
        var gpCtor = typeof(GameSession).GetConstructors(Private).Single();
        using var gpSession = (GameSession)gpCtor.Invoke([steamWorld.Memory, new GameProcess(1, TestWorld.ModuleBase, 0x100000, "27", null), gamePassProfile, false]);
        Assert.Equal(staff.StaffAddress, (ulong)reloadAddrMethod.Invoke(null, [gpSession, staff])!);
    }
}
