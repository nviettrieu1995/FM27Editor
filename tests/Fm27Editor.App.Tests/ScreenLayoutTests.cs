using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Fm27Editor.App.Tests;

public class ScreenLayoutTests
{
    [Fact] public void EmptyFormColumnDoesNotReserveHalfTheScreen()
    {
        AvaloniaTestThread.Run(() =>
        {
            var card = new Border { Height = 80 };
            var panel = new AdaptiveColumns { MaximumColumns = 2, Children = { card, new StackPanel() } };
            panel.Measure(new Size(800, double.PositiveInfinity)); panel.Arrange(new Rect(0, 0, 800, panel.DesiredSize.Height));
            Assert.Equal(800, card.Bounds.Width);
        });
    }

    [Fact] public void TraitCategoriesSeparatePassingFromCareerFlags()
    {
        Assert.Equal("Chuyền bóng & Phối hợp", TraitBrowseGroups.Category(7));
        Assert.Equal("Chuyền bóng & Phối hợp", TraitBrowseGroups.Category(22));
        Assert.Equal("Sự nghiệp", TraitBrowseGroups.Category(48));
        Assert.Equal("Sự nghiệp", TraitBrowseGroups.Category(49));
        Assert.All(Enumerable.Range(0, 61), bit => Assert.False(string.IsNullOrWhiteSpace(TraitBrowseGroups.Category(bit))));
    }

    [Fact] public void FailedMiniPageCanRetryWithoutDroppingAnExistingDraftPage()
    {
        AvaloniaTestThread.Run(() =>
        {
            var input = new TextBox { Text = "pending edit" }; bool fail = true;
            var tabs = WorkspaceTabs.Create(new[] {
                new WorkspaceTabs.Page("Draft", () => input),
                new WorkspaceTabs.Page("Read", () => fail ? throw new InvalidOperationException("test read failed") : new TextBlock { Text = "loaded" }) });
            var host = new Window { Content = tabs, Width = 900, Height = 600 };
            try
            {
                host.Show(); host.UpdateLayout();
                tabs.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Read")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); host.UpdateLayout();
                Assert.Contains(input, tabs.GetVisualDescendants()); Assert.Equal("pending edit", input.Text);
                fail = false;
                tabs.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Thử lại")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); host.UpdateLayout();
                Assert.Contains(tabs.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "loaded");
            }
            finally { host.Close(); }
        });
    }

    [Fact] public void NarrowLayoutReflowsWithoutReplacingInputsOrLosingTypedDrafts()
    {
        AvaloniaTestThread.Run(() =>
        {
            var input = new TextBox { Text = "pending edit", Height = 50 };
            var other = new Border { Height = 80 };
            var panel = new AdaptiveColumns { MinimumColumnWidth = 250, MaximumColumns = 2, Children = { input, other } };
            panel.Measure(new Size(800, double.PositiveInfinity)); panel.Arrange(new Rect(0, 0, 800, panel.DesiredSize.Height));
            Assert.True(other.Bounds.X > input.Bounds.X);
            panel.Measure(new Size(400, double.PositiveInfinity)); panel.Arrange(new Rect(0, 0, 400, panel.DesiredSize.Height));
            Assert.True(other.Bounds.Y >= input.Bounds.Bottom);
            Assert.All(panel.Children, c => Assert.InRange(c.Bounds.Right, 0, 400));
            Assert.Equal("pending edit", input.Text); Assert.Same(input, panel.Children[0]);
        });
    }
}
