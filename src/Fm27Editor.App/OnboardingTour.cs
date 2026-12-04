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
        (() => tourLoadTarget, Loc.T("Load Game", "Tải dữ liệu Game"),
            Loc.T("Open Football Manager 27, load the save you want to edit, then press this button. The editor reads straight from the running game; no file import needed.", "Mở Football Manager 27, vào save muốn sửa rồi bấm nút này. Editor đọc thẳng từ game đang chạy, không cần nhập file.")),
        (() => moduleBar, Loc.T("Main areas", "Các khu vực chính"),
            Loc.T("Players, Clubs, Nations and Competitions to view and edit data. Squad Builder finds people for each position; Tactics Rating scores your lineup and compares it with a rival.", "Cầu thủ, CLB, Quốc gia, Giải đấu để xem và sửa dữ liệu. Xếp đội hình tìm người cho từng vị trí; Đánh giá chiến thuật chấm điểm đội hình và so với đối thủ.")),
        (() => search, Loc.T("Quick search and filters", "Tìm và lọc nhanh"),
            Loc.T("Type a name, club or nationality in any order. Shortcuts work too, e.g. st u21 ca>140 arsenal. The row below filters by nationality, club, position, age, CA, PA.", "Gõ tên, CLB hay quốc tịch theo thứ tự nào cũng được. Gõ tắt cũng hiểu, ví dụ: st u21 ca>140 arsenal. Hàng bên dưới lọc theo quốc tịch, CLB, vị trí, tuổi, CA, PA.")),
        (() => tourSaveTarget, Loc.T("Save changes to the game", "Lưu thay đổi vào game"),
            Loc.T("Every edit is a draft until you press Save (Ctrl+S) or Apply at the bottom of the player page. Reset drops the draft; Undo… shows what was written.", "Mọi chỉnh sửa chỉ là bản nháp cho tới khi bấm Lưu (Ctrl+S) hoặc Áp dụng ở cuối trang cầu thủ. Đặt lại để bỏ nháp; Hoàn tác… để xem những gì đã ghi.")),
        (() => tourLoadTarget, Loc.T("See the changes in FM", "Xem thay đổi trong FM"),
            Loc.T("Go back to FM and press Continue so the game redraws. Then save in FM. For big changes, save and reload to make sure the game picks everything up. Try it on a spare save first.", "Quay lại FM, bấm Continue để game cập nhật. Sau đó Save trong FM. Sửa nhiều thì Save rồi Load lại cho chắc. Nên thử trên một save phụ trước.")),
    ];

    void ShowTourStep(int index) => ShowTourStepAt(index, direction: 1);

    void ShowTourStepAt(int index, int direction)
    {
        tourFlyout?.Hide();
        var steps = TourSteps();
        int step = direction >= 0 ? 1 : -1;
        while (index >= 0 && index < steps.Length && (steps[index].Target() is not { } candidate || !candidate.IsEffectivelyVisible))
            index += step;
        if (index < 0) return;
        if (index >= steps.Length) { OnboardingDone = true; return; }
        var (target, title, body) = steps[index];
        var anchor = target()!;

        bool hasPrevious = false;
        for (int i = index - 1; i >= 0; i--)
            if (steps[i].Target() is { } prev && prev.IsEffectivelyVisible) { hasPrevious = true; break; }
        bool hasNext = false;
        for (int i = index + 1; i < steps.Length; i++)
            if (steps[i].Target() is { } nxt && nxt.IsEffectivelyVisible) { hasNext = true; break; }

        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < steps.Length; i++)
            dots.Children.Add(new Border
            {
                Width = i == index ? 18 : 7, Height = 7, CornerRadius = new CornerRadius(UiTokens.SpaceXs),
                Background = i == index ? UiKit.Accent : UiKit.BorderControl,
            });
        var skip = new Button { Content = Loc.T("Skip", "Bỏ qua"), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UiKit.TextMuted };
        var back = new Button { Content = Loc.T("Back", "Quay lại"), IsVisible = hasPrevious };
        var next = new Button { Content = !hasNext ? Loc.T("Get started", "Bắt đầu thôi") : Loc.T("Next", "Tiếp theo"), Classes = { "accent" }, MinWidth = 104 };
        bool moving = false;
        skip.Click += (_, _) => { moving = true; OnboardingDone = true; tourFlyout?.Hide(); };
        back.Click += (_, _) => { moving = true; ShowTourStepAt(index - 1, -1); };
        next.Click += (_, _) => { moving = true; ShowTourStepAt(index + 1, 1); };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = UiTokens.SpaceSm, Margin = new Thickness(0, 6, 0, 0) };
        footer.Children.Add(dots);
        Grid.SetColumn(skip, 1); footer.Children.Add(skip); Grid.SetColumn(back, 2); footer.Children.Add(back); Grid.SetColumn(next, 3); footer.Children.Add(next);
        var card = new Border
        {
            Width = 360, Padding = new Thickness(18, UiTokens.SpaceLg), CornerRadius = new CornerRadius(10),
            Background = AppTheme.Brush("#241B42"), BorderBrush = UiKit.Accent, BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = UiTokens.SpaceSm, Children = {
                new TextBlock { Text = Loc.T($"STEP {index + 1} / {steps.Length}", $"BƯỚC {index + 1} / {steps.Length}"), FontSize = UiTokens.FontCaption, FontWeight = FontWeight.Bold, LetterSpacing = 0.6, Foreground = AppTheme.Brush("#A78BFA") },
                new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = body, FontSize = UiTokens.FontControl, LineHeight = 19, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap },
                footer } },
        };
        tourFlyout = new Flyout { Content = card, Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Standard };
        // Clicking outside the card ends the tour for this run without marking it done.
        tourFlyout.Closed += (_, _) => { if (!moving && !hasNext) OnboardingDone = true; };
        tourFlyout.ShowAt(anchor);
    }
}
