using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    internal Window? shortcutsWindow;

    internal void ShowShortcutsDialog()
    {
        if (shortcutsWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }

        var content = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
        var closeBtn = new Button
        {
            Classes = { "accent" },
            MinWidth = 88,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var window = new Window
        {
            Width = 720,
            Height = 620,
            MinWidth = 560,
            MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = UiKit.WindowBg,
        };

        void AddSection(string title, IReadOnlyList<(string Key, string Description)> rows)
        {
            var stack = new StackPanel { Spacing = 0 };
            for (int i = 0; i < rows.Count; i++)
            {
                var (key, desc) = rows[i];
                var pill = new Border
                {
                    Background = UiKit.SurfaceInput,
                    BorderBrush = UiKit.BorderControl,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(8, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = key,
                        FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"),
                        FontSize = 12,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = UiKit.Brush("#E2E8F0"),
                    },
                };
                var descText = new TextBlock
                {
                    Text = desc,
                    FontSize = 13,
                    Foreground = UiKit.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("195,*"), ColumnSpacing = 12, MinHeight = 28 };
                Grid.SetColumn(pill, 0); pill.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(descText, 1);
                grid.Children.Add(pill);
                grid.Children.Add(descText);
                stack.Children.Add(new Border
                {
                    Background = i % 2 == 1 ? UiKit.SurfaceZebra : Brushes.Transparent,
                    Padding = new Thickness(10, 4),
                    Child = grid,
                });
            }
            content.Children.Add(UiKit.Card(title, stack));
        }

        void Rebuild()
        {
            window.Title = Loc.T("Keyboard Shortcuts & Query Syntax", "Phím tắt & Cú pháp tìm kiếm");
            closeBtn.Content = Loc.S("Close");
            content.Children.Clear();

            AddSection(Loc.T("Global & Navigation Shortcuts", "Phím tắt điều hướng & chỉnh sửa"),
            [
                (Shortcuts.Label("Ctrl+K"), Loc.T("Universal search (type > for quick commands)", "Tìm kiếm toàn cục (gõ > để mở lệnh nhanh)")),
                (Shortcuts.Label("Ctrl+S"), Loc.T("Save / Apply changes on the open tab", "Lưu / Áp dụng thay đổi trên tab đang mở")),
                (Shortcuts.Label("Ctrl+R"), Loc.T("Reload current list or open entity", "Tải lại danh sách hoặc mục đang mở")),
                (Shortcuts.Label("Ctrl+M"), Loc.T("Open Mass Edit", "Mở Chỉnh sửa hàng loạt (Mass Edit)")),
                (Shortcuts.Label("Ctrl+F"), Loc.T("Focus quick search on Players list", "Nhảy tới ô tìm nhanh ở bảng Cầu thủ")),
                (Shortcuts.Label("Ctrl+W"), Loc.T("Close the active entity tab", "Đóng tab đang mở")),
                ("Ctrl+Tab / Ctrl+Shift+Tab", Loc.T("Cycle to next / previous open tab", "Chuyển sang tab tiếp theo / trước đó")),
                (Shortcuts.Label("Ctrl+1 .. Ctrl+9"), Loc.T("Jump directly to open tab 1–9", "Nhảy thẳng tới tab đang mở số 1–9")),
                ("Alt+Left / Alt+Right", Loc.T("Navigate backward / forward in tab history", "Quay lại / Tiến tới trong lịch sử tab")),
                (Shortcuts.Label("Ctrl+/"), Loc.T("Open this shortcuts & query guide", "Mở bảng tra cứu phím tắt & cú pháp này")),
                ("F1", Loc.T("Replay first-run tour", "Xem lại hướng dẫn nhanh")),
            ]);

            AddSection(Loc.T("Player Search Query Syntax", "Cú pháp tìm nhanh cầu thủ (ô Search)"),
            [
                ("st, cf, amc, mc, dm, dc, gk, fb…", Loc.T("Filter by natural position code (e.g. st u21)", "Lọc theo mã vị trí (ví dụ: st u21)")),
                ("u21, u19, u23", Loc.T("Maximum age shortcut (age <= 21)", "Lọc nhanh cầu thủ trẻ (tuổi <= N)")),
                ("ca>150  pa>=170  age<=22", Loc.T("Comparisons (>, >=, <, <=, =) on ca, pa, age / tuoi", "So sánh (>, >=, <, <=, =) cho ca, pa, age / tuổi")),
                ("ca140-165  pa160-190", Loc.T("Inclusive ranges for CA, PA, or age", "Khoảng giá trị cho CA, PA hoặc tuổi")),
                ("st u21 pa>=160 arsenal", Loc.T("Combine position, ranges, club, nation, name or ID", "Kết hợp vị trí, chỉ số, CLB, quốc tịch, tên hoặc ID")),
            ]);

            AddSection(Loc.T("Command Mode (Ctrl+K then >)", "Chế độ lệnh nhanh (Ctrl+K rồi gõ >)"),
            [
                ("> mass edit · > freezer · > history", Loc.T("Open Mass Edit, Freezer Manager, or Edit History", "Mở Mass Edit, Đóng băng hoặc Lịch sử chỉnh sửa")),
                ("> youth radar · > gameplay tools", Loc.T("Open Youth Intake Radar or Gameplay Tools", "Mở Radar lứa trẻ hoặc Công cụ Gameplay")),
                ("> players · > clubs · > staff …", Loc.T("Switch directly to any module list", "Chuyển thẳng sang bất kỳ danh sách module nào")),
                ("> settings · > tour · > save · > reload", Loc.T("Open Settings, Tour, Save active tab, or Reload", "Mở Cài đặt, Hướng dẫn, Lưu tab hoặc Tải lại")),
            ]);
        }

        Rebuild();
        closeBtn.Click += (_, _) => window.Close();

        var footer = new Border
        {
            Background = UiKit.Surface,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10),
            Child = closeBtn,
        };
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });
        window.Content = root;
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) { window.Close(); e.Handled = true; } };
        LanguageSetting.Changed += Rebuild;
        shortcutsWindow = window;
        window.Closed += (_, _) =>
        {
            LanguageSetting.Changed -= Rebuild;
            if (ReferenceEquals(shortcutsWindow, window)) shortcutsWindow = null;
        };
        window.Show(this);
    }
}
