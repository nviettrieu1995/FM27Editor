using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class RedesignNavigationTests
{
    [Fact] public void FailedSubpageSaveStopsBeforePrimaryAndKeepsTheLiveDraftControls()
    {
        AvaloniaTestThread.Run(() =>
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var main = new MainWindow();
            var world = new TestWorld();
            var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
            var draft = new PlayerDraft(player);
            var drafts = (Dictionary<ulong, PlayerDraft>)typeof(MainWindow).GetField("drafts", flags)!.GetValue(main)!;
            drafts[player.Address] = draft;
            var primary = new Button { IsVisible = false, Content = "Save changes", IsEnabled = true };
            var invalid = new Button { IsVisible = false, Content = "Save changes", IsEnabled = true };
            var input = new TextBox { Text = "invalid pending input" };
            var page = new StackPanel { Children = { primary, invalid, input } };
            var bodyHost = (ContentControl)typeof(MainWindow).GetField("bodyHost", flags)!.GetValue(main)!;
            bodyHost.Content = page;
            var tabType = typeof(MainWindow).GetNestedType("PlayerTab", System.Reflection.BindingFlags.NonPublic)!;
            var tab = Activator.CreateInstance(tabType, true)!;
            tabType.GetField("Root")!.SetValue(tab, page); tabType.GetField("Save")!.SetValue(tab, primary);
            tabType.GetField("Dirty")!.SetValue(tab, true);
            var button = new Border(); tabType.GetField("Button")!.SetValue(tab, button);
            typeof(MainWindow).GetField("activeEntityButton", flags)!.SetValue(main, button);
            ((System.Collections.IList)typeof(MainWindow).GetField("playerTabs", flags)!.GetValue(main)!).Add(tab);
            int primaryAttempts = 0;
            primary.Click += (_, _) => { primaryAttempts++; drafts.Remove(player.Address); typeof(MainWindow).GetMethod("RenderEditor", flags)!.Invoke(main, null); };
            int attempts = 0; invalid.Click += (_, _) => attempts++;
            try
            {
                main.Show(); main.UpdateLayout();
                typeof(MainWindow).GetMethod("SaveCurrentEntity", flags)!.Invoke(main, null);
                Assert.Equal(1, attempts);
                Assert.Equal(0, primaryAttempts);
                Assert.Same(page, bodyHost.Content);
                Assert.Equal("invalid pending input", input.Text);
                Assert.True((bool)tabType.GetField("Dirty")!.GetValue(tab)!);
                Assert.True(invalid.IsEnabled);
                Assert.Same(draft, drafts[player.Address]);
                var field = PlayerFields.All.Single(f => f.Id == "CA");
                draft.Stage(field, 111);
                Assert.Equal(111, drafts[player.Address].Value(field));
            }
            finally { main.Close(); }
        });
    }

    [Fact] public void ExistingDeepLinksResolveToTheNewPlayerGroups()
    {
        Assert.Equal("Information", MainWindow.PlayerGroupKey("Positions"));
        Assert.Equal("Information", MainWindow.PlayerGroupKey("Injury"));
        // Owner 01-12-2026: Make Wonderkid lives on the attributes page; traits are an information page; six reference tabs.
        Assert.Equal("Information", MainWindow.PlayerGroupKey("Make Wonderkid"));
        Assert.Equal(new[] { "Ability", "Attributes" }, MainWindow.InformationPath("Make Wonderkid"));
        Assert.Equal("Analysis", MainWindow.PlayerGroupKey("Potential Scout"));
        Assert.Equal("Information", MainWindow.PlayerGroupKey("Preferred Moves"));
        Assert.Equal(new[] { "Traits" }, MainWindow.InformationPath("Preferred Moves"));
        Assert.Equal(new[] { "Tổng quan", "Năng lực & Thuộc tính", "Thói quen thi đấu", "Trạng thái thi đấu", "Hồ sơ & Quan hệ", "Hợp đồng & Chuyển nhượng" }, MainWindow.InformationPages);
    }

    [Fact] public void TopbarContainsSixGroupsAndClubsExposeTheirChildModules()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            try
            {
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var top = (WrapPanel)typeof(MainWindow).GetField("moduleBar", flags)!.GetValue(main)!;
                Assert.Equal(6, top.Children.Count);
                top.Children.OfType<Button>().ElementAt(1).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var children = (WrapPanel)typeof(MainWindow).GetField("moduleChildren", flags)!.GetValue(main)!;
                Assert.Equal(3, children.Children.Count);
                Assert.True(children.IsVisible);
                // Owner 01-12-2026: single-module groups (Players, Squad Builder) show no second row.
                top.Children.OfType<Button>().ElementAt(4).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(children.IsVisible);
            }
            finally { main.Close(); }
        });
    }

    [Fact] public void SixGroupsCoverAllModulesAndShareTheInjuryDirectory()
    {
        // Owner 01-12-2026: Squad Builder beside Competitions, then Tactics Rating.
        Assert.Equal(new[] { "Players", "Clubs", "Nations", "Competitions", "Squad Builder", "Tactics Rating" }, WorkspaceNavigation.Groups.Select(g => g.Title));
        Assert.Equal(new[] { "Clubs", "Staff", "Injuries" }, WorkspaceNavigation.Groups[1].Modules);
        Assert.Equal(new[] { "Nations", "Stadiums", "Cities" }, WorkspaceNavigation.Groups[2].Modules);
        Assert.Equal(new[] { "Competitions", "Awards", "Referees", "Injuries" }, WorkspaceNavigation.Groups[3].Modules);
        Assert.Equal(new[] { "Players" }, WorkspaceNavigation.Groups[0].Modules);
        Assert.Equal(new[] { "Squad Builder" }, WorkspaceNavigation.Groups[4].Modules);
    }

    [Fact] public void MinitabsBuildLazilyAndKeepHiddenDraftControlsMountedForGlobalSave()
    {
        AvaloniaTestThread.Run(() =>
        {
            int built = 0;
            var save = new Button { Content = "Save changes", IsEnabled = true };
            var tabs = WorkspaceTabs.Create(new[] {
                new WorkspaceTabs.Page("First", () => { built++; return save; }),
                new WorkspaceTabs.Page("Second", () => { built++; return new TextBox(); }) });
            var host = new Window { Content = tabs, Width = 900, Height = 600 };
            try
            {
                host.Show(); host.UpdateLayout();
                Assert.Equal(1, built);
                var second = tabs.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Second"));
                second.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); host.UpdateLayout();
                Assert.Equal(2, built);
                Assert.Contains(save, tabs.GetVisualDescendants());
                Assert.False(save.IsEffectivelyVisible);
            }
            finally { host.Close(); }
        });
    }
}
