using Avalonia;
using Avalonia.Controls;

namespace Fm27Editor.App;

/// <summary>Reference composition: profile / attributes / scouting, with explicit compact layouts.</summary>
internal sealed class ConceptDashboard : Panel
{
    const double Gap = UiTokens.SpaceMd;
    /// <summary>Cards that share a row take the row's height.</summary>
    public bool EqualHeights { get; init; }
    double ChildHeight(Control child, double row) => EqualHeights ? row : child.DesiredSize.Height;
    (double Left, double Centre, double Right, int Mode) Layout(double width)
    {
        width = Math.Max(0, width);
        if (width >= 1200)
        {
            double left = Math.Clamp(width * 0.22, 240, 320);
            double right = Math.Clamp(width * 0.31, 330, 480);
            return (left, Math.Max(0, width - left - right - Gap * 2), right, 3);
        }
        if (width >= 950)
        {
            double left = Math.Clamp(width * 0.28, 250, 320);
            return (left, Math.Max(0, width - left - Gap), width, 2);
        }
        return (width, width, width, 1);
    }
    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsFinite(available.Width) ? available.Width : 1440;
        var (left, centre, right, mode) = Layout(width);
        if (Children.Count != 3) return new Size(width, 0);
        Children[0].Measure(new Size(left, double.PositiveInfinity)); Children[1].Measure(new Size(centre, double.PositiveInfinity)); Children[2].Measure(new Size(right, double.PositiveInfinity));
        double height = mode == 3 ? Children.Max(c => c.DesiredSize.Height)
            : mode == 2 ? Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height) + Gap + Children[2].DesiredSize.Height
            : Children.Sum(c => c.DesiredSize.Height) + Gap * 2;
        return new Size(width, height);
    }
    protected override Size ArrangeOverride(Size final)
    {
        if (Children.Count != 3) return final;
        var (left, centre, right, mode) = Layout(final.Width);
        double top = Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height);
        if (mode == 3)
        {
            double row = Children.Max(c => c.DesiredSize.Height);
            Children[0].Arrange(new Rect(0, 0, left, ChildHeight(Children[0], row)));
            Children[1].Arrange(new Rect(left + Gap, 0, centre, ChildHeight(Children[1], row)));
            Children[2].Arrange(new Rect(left + centre + Gap * 2, 0, right, ChildHeight(Children[2], row)));
        }
        else if (mode == 2)
        {
            Children[0].Arrange(new Rect(0, 0, left, ChildHeight(Children[0], top)));
            Children[1].Arrange(new Rect(left + Gap, 0, centre, ChildHeight(Children[1], top)));
            Children[2].Arrange(new Rect(0, top + Gap, right, Children[2].DesiredSize.Height));
        }
        else
        {
            double y = 0;
            foreach (int index in new[] { 1, 0, 2 }) { var child = Children[index]; child.Arrange(new Rect(0, y, final.Width, child.DesiredSize.Height)); y += child.DesiredSize.Height + Gap; }
        }
        return final;
    }
}
