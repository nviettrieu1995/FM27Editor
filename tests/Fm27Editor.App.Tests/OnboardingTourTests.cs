using System.Reflection;
using Avalonia.Controls;

namespace Fm27Editor.App.Tests;

public class OnboardingTourTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void TourHasFiveAnchoredStepsAndNeverStartsInTests()
    {
        Assert.False(MainWindow.OnboardingAutoStart);
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow { Width = 1400, Height = 800 };
            try
            {
                main.Show(); AvaloniaTestThread.RunJobs();
                var steps = (Array)typeof(MainWindow).GetMethod("TourSteps", Private)!.Invoke(main, null)!;
                Assert.Equal(5, steps.Length);
                foreach (var step in steps)
                {
                    var target = (Func<Control?>)step.GetType().GetField("Item1")!.GetValue(step)!;
                    Assert.NotNull(target());
                }
                Assert.Null(typeof(MainWindow).GetField("tourFlyout", Private)!.GetValue(main));
                typeof(MainWindow).GetMethod("ShowTourStep", Private)!.Invoke(main, [0]);
                Assert.NotNull(typeof(MainWindow).GetField("tourFlyout", Private)!.GetValue(main));
            }
            finally { main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }
}
