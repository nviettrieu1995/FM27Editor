using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Fm27Editor.App.Tests;

public class ConceptLayoutTests
{
    [Fact] public void EditableSummaryIsKeyboardFocusableAndInvokesItsExistingEditor()
    {
        AvaloniaTestThread.Run(() => {
            int edits = 0;
            var button = ConceptUi.EditableCard("Thông tin cá nhân", new TextBlock { Text = "pending snapshot" }, () => edits++);
            Assert.True(button.Focusable);
            Assert.Equal("Chỉnh sửa Thông tin cá nhân", Avalonia.Automation.AutomationProperties.GetName(button));
            var host = new Window { Content = new StackPanel { Children = { button } }, Width = 500, Height = 400 };
            try {
                host.Show(); host.UpdateLayout();
                Assert.True(button.Bounds.Height > 40, "Editable cards must not inherit the global 24px button height.");
                Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "pending snapshot" && t.Bounds.Height > 0);
            } finally { host.Close(); }
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, edits);
        });
    }
    [Fact] public void AbilityTileHasEnoughTextSpaceForThreeDigits()
    {
        AvaloniaTestThread.Run(() =>
        {
            var number = new NumericUpDown { Value = 200, Maximum = 200, ShowButtonSpinner = false, Classes = { "borderless" } };
            var host = new Window { Content = ConceptUi.Metric("CA", number), Width = 400, Height = 220 };
            try
            {
                host.Show(); host.UpdateLayout();
                var input = number.GetVisualDescendants().OfType<TextBox>().Single();
                var glyphs = new TextBlock { Text = "200", FontFamily = input.FontFamily, FontSize = input.FontSize, FontWeight = input.FontWeight };
                glyphs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(input.Bounds.Width - input.Padding.Left - input.Padding.Right >= glyphs.DesiredSize.Width + 1);
                Assert.Empty(number.GetVisualDescendants().OfType<ButtonSpinner>());
                input.Text = "180";
                number.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
                Assert.Equal(180m, number.Value);
            }
            finally { host.Close(); }
        });
    }

    [Fact] public void ShortcutNavigationReusesTheExistingLocalDraftEditor()
    {
        AvaloniaTestThread.Run(() =>
        {
            var owner = new object(); var input = new TextBox { Text = "pending local field" };
            var info = WorkspaceTabs.Create(new[] { new WorkspaceTabs.Page("Overview", () => input) });
            var analysis = WorkspaceTabs.Create(new[] { new WorkspaceTabs.Page("Role Scores", () => new TextBlock()), new WorkspaceTabs.Page("Potential Scout", () => new TextBlock { Text = "comparison" }) });
            var rail = new ContentControl();
            var body = SectionHost.Build("player", new[] { new SectionHost.Section("Information", "Information", info), new SectionHost.Section("Analysis", "Analysis", analysis) }, "Information", railHost: rail, owner: owner);
            var host = new Window { Content = new StackPanel { Children = { rail, body } }, Width = 1000, Height = 700 };
            try
            {
                host.Show(); host.UpdateLayout();
                Assert.True(WorkspaceTabs.TrySelect(SectionHost.Navigate("player", "Analysis")!, "Potential Scout"));
                Assert.True(WorkspaceTabs.TrySelect(SectionHost.Navigate("player", "Information")!, 0)); host.UpdateLayout();
                Assert.Equal("pending local field", input.Text); Assert.Contains(input, body.GetVisualDescendants());
            }
            finally { host.Close(); SectionHost.Release(owner); }
        });
    }

    [Fact] public void DashboardKeepsReferenceColumnsWideAndRetainsInputsWhenNarrow()
    {
        AvaloniaTestThread.Run(() =>
        {
            var left = new TextBox { Text = "pending", Height = 200 };
            var centre = new Border { Height = 400 }; var right = new Border { Height = 300 };
            var panel = new ConceptDashboard { Children = { left, centre, right } };
            void Size(double width) { panel.Measure(new Size(width, double.PositiveInfinity)); panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height)); }
            Size(1500);
            Assert.True(centre.Bounds.X >= left.Bounds.Right); Assert.True(right.Bounds.X >= centre.Bounds.Right);
            Size(1000); Assert.True(right.Bounds.Y >= Math.Max(left.Bounds.Bottom, centre.Bounds.Bottom));
            Size(650); Assert.Equal(0, centre.Bounds.Y); Assert.All(panel.Children, c => Assert.InRange(c.Bounds.Right, 0, 650));
            Assert.Same(left, panel.Children[0]); Assert.Equal("pending", left.Text);
        });
    }
}
