using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Fm27Editor.App;

/// <summary>
/// First-run tour: one card at a time, placed beside the control it explains, with Back, Next and Skip.
/// Runs once per machine (F1 replays it). Only the real app starts it automatically; tests never do.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Set by Program.Main so headless tests and tools never see the tour.</summary>
    internal static bool OnboardingAutoStart { get; set; }
    Control? tourLoadTarget, tourSaveTarget;
    Flyout? tourFlyout;

    static string OnboardingPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "onboarding-done.txt");
    static bool OnboardingDone
    {
        get { try { return File.Exists(OnboardingPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; } }
        set
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(OnboardingPath)!); if (value) File.WriteAllText(OnboardingPath, DateTime.Now.ToString("O")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    void HookOnboarding()
    {
        Opened += (_, _) => { if (OnboardingAutoStart && !OnboardingDone) Dispatcher.UIThread.Post(() => ShowTourStep(0), DispatcherPriority.Background); };
        KeyDown += (_, e) => { if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None) { ShowTourStep(0); e.Handled = true; } };
    }

    (Func<Control?> Target, string Title, string Body)[] TourSteps() =>
    [
        (() => tourLoadTarget, "Tải dữ liệu Game",
            "Mở Football Manager 27 và tải save bạn muốn sửa, rồi bấm nút này. Editor đọc dữ liệu trực tiếp từ game đang chạy; không cần nhập file."),
        (() => moduleBar, "Các khu vực chính",
            "Cầu thủ, Câu lạc bộ, Quốc gia, Giải đấu để xem và sửa dữ liệu. Squad Builder tìm người cho từng vị trí; Tactics Rating chấm điểm đội hình và so với đối thủ."),
        (() => search, "Tìm và lọc nhanh",
            "Gõ tên, CLB hoặc quốc tịch theo thứ tự bất kỳ. Có cú pháp nhanh, ví dụ: st u21 ca>140 arsenal. Hàng bên dưới lọc theo quốc tịch, CLB, vị trí, tuổi, CA, PA."),
        (() => tourSaveTarget, "Lưu thay đổi vào game",
            "Mọi chỉnh sửa là bản nháp cho tới khi bấm Lưu (Ctrl+S) hoặc Áp dụng ở cuối trang cầu thủ. Đặt lại để bỏ bản nháp; Hoàn tác… để xem lịch sử đã ghi."),
        (() => tourLoadTarget, "Xem thay đổi trong FM",
            "Quay lại FM và bấm Continue để game vẽ lại. Sau đó Save game trong FM. Với thay đổi lớn, Save rồi Load lại save để chắc chắn game nhận đủ. Nên thử trên một save phụ trước."),
    ];

    void ShowTourStep(int index)
    {
        tourFlyout?.Hide();
        var steps = TourSteps();
        if (index >= steps.Length) { OnboardingDone = true; return; }
        var (target, title, body) = steps[index];
        if (target() is not { } anchor || !anchor.IsEffectivelyVisible) { ShowTourStep(index + 1); return; }

        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < steps.Length; i++)
            dots.Children.Add(new Border { Width = i == index ? 18 : 7, Height = 7, CornerRadius = new CornerRadius(4), Background = UiKit.Brush(i == index ? "#0866FF" : "#35617A") });
        var skip = new Button { Content = "Bỏ qua", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UiKit.TextMuted };
        var back = new Button { Content = "Quay lại", IsVisible = index > 0 };
        var next = new Button { Content = index == steps.Length - 1 ? "Bắt đầu dùng" : "Tiếp theo", Classes = { "accent" }, MinWidth = 104 };
        bool moving = false;
        skip.Click += (_, _) => { moving = true; OnboardingDone = true; tourFlyout?.Hide(); };
        back.Click += (_, _) => { moving = true; ShowTourStep(index - 1); };
        next.Click += (_, _) => { moving = true; ShowTourStep(index + 1); };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        footer.Children.Add(dots);
        Grid.SetColumn(skip, 1); footer.Children.Add(skip); Grid.SetColumn(back, 2); footer.Children.Add(back); Grid.SetColumn(next, 3); footer.Children.Add(next);
        var card = new Border
        {
            Width = 360, Padding = new Thickness(18, 16), CornerRadius = new CornerRadius(10), Background = UiKit.Brush("#0A2842"), BorderBrush = UiKit.Brush("#0866FF"), BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 8, Children = {
                new TextBlock { Text = $"BƯỚC {index + 1} / {steps.Length}", FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 0.6, Foreground = UiKit.Brush("#65B4FF") },
                new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = body, FontSize = 13, LineHeight = 19, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap },
                footer } },
        };
        tourFlyout = new Flyout { Content = card, Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Standard };
        // Clicking outside the card ends the tour for this run without marking it done.
        tourFlyout.Closed += (_, _) => { if (!moving && index == steps.Length - 1) OnboardingDone = true; };
        tourFlyout.ShowAt(anchor);
    }
}
