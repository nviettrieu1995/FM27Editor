using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public class TacticsRatingTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static PlayerRecord Player(ulong address, ClubInfo? club = null, Action<byte[]>? customize = null)
    {
        var raw = Enumerable.Repeat((byte)60, 64).ToArray();
        customize?.Invoke(raw);
        return new()
        {
            Address = address, VtableRva = 1, FirstName = "Player", LastName = $"#{address}",
            CurrentAbility = 120, PotentialAbility = 140, Height = 180,
            HomeReputation = 1, CurrentReputation = 1, WorldReputation = 1,
            RawAttributes = raw, AttributeScale = 5,
            Positions = Enumerable.Repeat((byte)20, Enum.GetValues<PlayerPosition>().Length).ToArray(), Personality = new byte[8],
            Contract = club is null ? null : new ContractInfo(0x5000 + address, 1000, DateOnly.FromDateTime(DateTime.Today.AddYears(2)), DateOnly.FromDateTime(DateTime.Today.AddYears(-1)), club),
        };
    }

    [Fact]
    public void EachPlayerFillsOneSlotAndShortSquadsLeaveGaps()
    {
        var formation = ScoutFormations.All[0];
        var squad = Enumerable.Range(1, 5).Select(i => Player((ulong)i)).ToArray();
        var score = MainWindow.RateTactics(squad, formation, TacticalStyle.Balanced);
        Assert.Equal(formation.Slots.Count, score.Picks.Count);
        var used = score.Picks.Where(p => p.Player is not null).Select(p => p.Player!.Address).ToArray();
        Assert.Equal(5, used.Length);
        Assert.Equal(used.Length, used.Distinct().Count());
        Assert.All(score.Picks.Where(p => p.Player is null), p => Assert.Equal(0, p.Score));
        Assert.All(score.Picks, p => Assert.Null(p.Backup)); // nobody left on the bench
    }

    [Fact]
    public void BackupsComeFromOutsideTheXi()
    {
        var formation = ScoutFormations.All[0];
        var squad = Enumerable.Range(1, formation.Slots.Count + 3).Select(i => Player((ulong)i)).ToArray();
        var score = MainWindow.RateTactics(squad, formation, TacticalStyle.Balanced);
        Assert.All(score.Picks, p => Assert.NotNull(p.Player));
        Assert.All(score.Picks, p => Assert.NotNull(p.Backup));
        var starters = score.Picks.Select(p => p.Player!.Address).ToHashSet();
        Assert.All(score.Picks, p => Assert.DoesNotContain(p.BackupPlayer!.Address, starters));
        Assert.Equal(score.Overall, score.Picks.Average(p => p.Score), 6);
    }

    [Fact]
    public void BestRolePerSlotOptimizesRoleAssignmentAndScore()
    {
        var formation = ScoutFormations.All.First(f => f.Name == "4-4-2");
        var squad = Enumerable.Range(1, 12).Select(i => Player((ulong)i, customize: raw =>
        {
            // Make players strong Target Men / Ball-Playing Defenders rather than AF (A) / CD (D)
            raw[(int)PlayerAttribute.Heading] = 95;
            raw[(int)PlayerAttribute.JumpingReach] = 95;
            raw[(int)PlayerAttribute.Strength] = 95;
            raw[(int)PlayerAttribute.Bravery] = 95;
            raw[(int)PlayerAttribute.Passing] = 95;
            raw[(int)PlayerAttribute.Composure] = 95;
            raw[(int)PlayerAttribute.Vision] = 95;
            raw[(int)PlayerAttribute.Dribbling] = 20;
            raw[(int)PlayerAttribute.Finishing] = 25;
            raw[(int)PlayerAttribute.Acceleration] = 25;
        })).ToArray();

        var baseline = MainWindow.RateTactics(squad, formation, TacticalStyle.Balanced, bestRolePerSlot: false);
        var optimized = MainWindow.RateTactics(squad, formation, TacticalStyle.Balanced, bestRolePerSlot: true);

        Assert.True(optimized.Overall > baseline.Overall);
        Assert.Contains(optimized.Picks, p => p.Role.Code != p.Slot.RoleCode);
    }

    [Fact]
    public void HeadlessPanelRendersBestRoleToggleAndCounterAdvisor()
    {
        AvaloniaTestThread.Run(() =>
        {
            var ownClub = new ClubInfo(0x1000, "Own FC", "OWN");
            var rivalClub = new ClubInfo(0x2000, "Rival FC", "RIV");
            var players = Enumerable.Range(1, 13).Select(i => Player((ulong)i, ownClub, r => r[(int)PlayerAttribute.Heading] = 95))
                .Concat(Enumerable.Range(101, 13).Select(i => Player((ulong)i, rivalClub, r => r[(int)PlayerAttribute.Pace] = 35)))
                .ToArray();

            var main = new MainWindow();
            typeof(MainWindow).GetField("rows", Private)!.SetValue(main, players.Cast<object>().ToArray());
            var panel = (Control)typeof(MainWindow).GetMethod("TacticsRatingPanel", Private)!.Invoke(main, null)!;
            var host = new Window { Width = 1280, Height = 960, Content = new ScrollViewer { Content = panel } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs();

                var boxes = panel.GetVisualDescendants().OfType<AutoCompleteBox>().ToArray();
                Assert.Equal(2, boxes.Length);
                boxes[0].SelectedItem = ((System.Collections.IEnumerable)boxes[0].ItemsSource!).Cast<object>().First(c => c.ToString() == "OWN");
                boxes[1].SelectedItem = ((System.Collections.IEnumerable)boxes[1].ItemsSource!).Cast<object>().First(c => c.ToString() == "RIV");
                AvaloniaTestThread.RunJobs(); host.UpdateLayout();

                var toggle = panel.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, Loc.T("Best role per slot", "Tối ưu vai trò từng vị trí")));
                toggle.IsChecked = true;
                AvaloniaTestThread.RunJobs(); host.UpdateLayout();

                var hero = panel.GetVisualDescendants().OfType<Border>().Single(b => b.CornerRadius == new CornerRadius(10) && b.Background is LinearGradientBrush);
                var heroBg = Assert.IsType<LinearGradientBrush>(hero.Background);
                Assert.Equal(2, heroBg.GradientStops.Count);
                Assert.Equal(((ISolidColorBrush)UiKit.Brush("#1E293B")).Color, heroBg.GradientStops[0].Color);
                Assert.Equal(((ISolidColorBrush)UiKit.Brush("#0F2238")).Color, heroBg.GradientStops[1].Color);

                var filledPolygons = panel.GetVisualDescendants().OfType<Polygon>().Where(p => p.Fill is not null).ToArray();
                Assert.Equal(2, filledPolygons.Length);
                Assert.Contains(filledPolygons, p => ReferenceEquals(p.Fill, UiKit.Brush("#4738BDF8")));
                Assert.Contains(filledPolygons, p => ReferenceEquals(p.Fill, UiKit.Brush("#47C084FC")));

                var tabs = panel.GetVisualDescendants().OfType<TabControl>().Single();
                tabs.SelectedIndex = 1; // Head to head
                AvaloniaTestThread.RunJobs(); host.UpdateLayout();

                var applyBtn = panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Loc.T("Apply to my tactic", "Áp dụng cho chiến thuật của tôi")));
                applyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                AvaloniaTestThread.RunJobs(); host.UpdateLayout();

                var texts = panel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
                Assert.Contains(texts, t => t.Contains("OWN"));
                Assert.Contains(texts, t => t.Contains(Loc.T("Counter-tactic advisor", "Tư vấn khắc chế đối thủ"), StringComparison.OrdinalIgnoreCase));
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }

    [Fact]
    public void WonderkidRoleGuide_MapsRegistaAndSegundoVolante()
    {
        var rga = RoleScores.All.Single(r => r.Code == "RGA (S)");
        var vol = RoleScores.All.Single(r => r.Code == "VOL (S)");
        Assert.Equal("Regista", WonderkidRoleGuide.Name(rga));
        Assert.Equal("Segundo Volante", WonderkidRoleGuide.Name(vol));
    }
}
