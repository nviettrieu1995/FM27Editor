using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public class UiTokensAndLayoutTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static PlayerRecord Player(ulong address, ClubInfo? club = null) => new()
    {
        Address = address,
        VtableRva = 1,
        FirstName = "Player",
        LastName = $"#{address}",
        CurrentAbility = 120,
        PotentialAbility = 140,
        Height = 180,
        HomeReputation = 1,
        CurrentReputation = 1,
        WorldReputation = 1,
        RawAttributes = Enumerable.Repeat((byte)60, 64).ToArray(),
        AttributeScale = 5,
        Positions = Enumerable.Repeat((byte)20, Enum.GetValues<PlayerPosition>().Length).ToArray(),
        Personality = new byte[8],
        Contract = club is null ? null : new ContractInfo(0x5000 + address, 1000, DateOnly.FromDateTime(DateTime.Today.AddYears(2)), DateOnly.FromDateTime(DateTime.Today.AddYears(-1)), club),
    };

    [Fact]
    public void UiTokensScaleAndGridAreOrdered()
    {
        Assert.True(UiTokens.FontCaption < UiTokens.FontBody);
        Assert.True(UiTokens.FontBody < UiTokens.FontControl);
        Assert.True(UiTokens.FontControl < UiTokens.FontSection);
        Assert.True(UiTokens.FontSection < UiTokens.FontTitle);

        double[] spacings = [UiTokens.SpaceXs, UiTokens.SpaceSm, UiTokens.SpaceMd, UiTokens.SpaceLg, UiTokens.SpaceXl];
        for (int i = 0; i < spacings.Length; i++)
        {
            Assert.Equal(0, spacings[i] % 4.0);
            if (i > 0) Assert.True(spacings[i - 1] < spacings[i]);
        }

        Assert.Equal(28.0, UiTokens.ControlCompact);
        Assert.Equal(32.0, UiTokens.ControlRegular);
        Assert.Equal(0, UiTokens.ControlCompact % 4.0);
        Assert.Equal(0, UiTokens.ControlRegular % 4.0);
        Assert.True(UiTokens.ControlCompact < UiTokens.ControlRegular);
    }

    [Fact]
    public void TacticsRatingPanelTogglesSetupVisibility()
    {
        AvaloniaTestThread.Run(() =>
        {
            var ownClub = new ClubInfo(0x1000, "Own FC", "OWN");
            var players = Enumerable.Range(1, 12).Select(i => Player((ulong)i, ownClub)).ToArray();

            var main = new MainWindow();
            typeof(MainWindow).GetField("rows", Private)!.SetValue(main, players.Cast<object>().ToArray());
            var panel = (Control)typeof(MainWindow).GetMethod("TacticsRatingPanel", Private)!.Invoke(main, null)!;
            var host = new Window { Width = 1000, Height = 900, Content = new ScrollViewer { Content = panel } };
            try
            {
                host.Show();
                AvaloniaTestThread.RunJobs();
                host.UpdateLayout();

                var hideLabel = Loc.T("Hide setup", "Ẩn thiết lập");
                var showLabel = Loc.T("Show setup", "Hiện thiết lập");
                var toggle = panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, hideLabel));
                Assert.Equal(UiTokens.ControlCompact, toggle.Height);

                var steps = panel.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "TacticsSetupSteps");
                var rootStack = Assert.IsType<StackPanel>(panel);
                var resultControl = rootStack.Children[^1];
                Assert.True(steps.IsVisible);
                double expandedStepsHeight = steps.Bounds.Height;
                double expandedPanelHeight = panel.DesiredSize.Height;
                double expandedResultY = resultControl.TranslatePoint(default, panel)!.Value.Y;
                Assert.True(expandedStepsHeight > 0);
                Assert.Equal(3, steps.Children.Count);
                Assert.All(steps.Children, step => Assert.True(step.IsEffectivelyVisible));

                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                AvaloniaTestThread.RunJobs();
                host.UpdateLayout();

                Assert.Equal(showLabel, toggle.Content);
                Assert.False(steps.IsVisible);
                Assert.Equal(0, steps.DesiredSize.Height);
                Assert.True(panel.DesiredSize.Height < expandedPanelHeight);
                Assert.True(resultControl.TranslatePoint(default, panel)!.Value.Y < expandedResultY);
                Assert.All(steps.Children, step => Assert.False(step.IsEffectivelyVisible));

                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                AvaloniaTestThread.RunJobs();
                host.UpdateLayout();

                Assert.Equal(hideLabel, toggle.Content);
                Assert.True(steps.IsVisible);
                Assert.True(steps.Bounds.Height > 0);
                Assert.Equal(expandedPanelHeight, panel.DesiredSize.Height, 1.0);
                Assert.Equal(expandedResultY, resultControl.TranslatePoint(default, panel)!.Value.Y, 1.0);
                Assert.All(steps.Children, step => Assert.True(step.IsEffectivelyVisible));
            }
            finally
            {
                host.Close();
                main.Close();
                AvaloniaTestThread.RunJobs();
            }
        });
    }
}
