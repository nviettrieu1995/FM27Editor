using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    Control FmBaseLibraryPanel(Action<string> loadLayout)
    {
        var panel = new StackPanel { Spacing = 8 };
        var articles = new ComboBox { MinWidth = 280, ItemsSource = new[] { new CommunityTactic("GYR Tactic Downloads For FM27", FmBaseCatalog.Gyr, null) } };
        var address = new TextBox { Text = FmBaseCatalog.Gyr.AbsoluteUri, Watermark = "Link bài tactics trên FMBase", MinWidth = 420 };
        var refresh = new Button { Content = "Cập nhật bài FM27 từ FMBase" };
        var fetch = new Button { Content = "Đọc danh sách tactics trong bài" };
        var cancel = new Button { Content = "Hủy tải", IsEnabled = false };
        var entries = new ComboBox { ItemsSource = FmBaseCatalog.Examples, MinWidth = 340 };
        var use = new Button { Content = "Dùng sơ đồ để scout", IsEnabled = false };
        var open = new Button { Content = "Xem nguồn trên FMBase" };
        var note = ScoutText("Danh mục mẫu GYR đã đối chiếu tên trên FMBase. Cập nhật để đọc bài mới. Sơ đồ suy từ tên file; role và chỉ dẫn dùng mẫu chỉnh tay, chưa phải giải mã .fmf.");
        panel.Children.Add(new WrapPanel { Children = { articles, refresh } });
        panel.Children.Add(address);
        panel.Children.Add(new WrapPanel { Children = { fetch, cancel, open } });
        panel.Children.Add(new WrapPanel { Children = { entries, use } }); panel.Children.Add(note);
        CancellationTokenSource? pending = null; int version = 0;
        address.PropertyChanged += (_, change) =>
        {
            if (change.Property != TextBox.TextProperty) return;
            pending?.Cancel(); ++version;
            entries.SelectedItem = null; entries.ItemsSource = Array.Empty<CommunityTactic>(); use.IsEnabled = false;
            refresh.IsEnabled = fetch.IsEnabled = true; cancel.IsEnabled = false;
            note.Text = "Nguồn đã đổi. Đọc lại danh sách tactics từ link mới.";
        };
        async Task Load(bool forum)
        {
            pending?.Cancel(); pending?.Dispose(); pending = new(); var token = pending.Token; int request = ++version;
            refresh.IsEnabled = fetch.IsEnabled = false; cancel.IsEnabled = true;
            entries.SelectedItem = null; entries.ItemsSource = Array.Empty<CommunityTactic>(); use.IsEnabled = false;
            note.Text = "Đang đọc nội dung công khai từ FMBase…";
            try
            {
                var uri = forum ? FmBaseCatalog.Forum : new Uri(address.Text ?? "");
                string html = await FmBaseCatalog.FetchAsync(uri, token);
                if (request != version || token.IsCancellationRequested) return;
                var items = forum ? FmBaseCatalog.ParseThreads(html) : FmBaseCatalog.ParseTactics(html, uri);
                if (forum) { articles.ItemsSource = items; articles.SelectedItem = null; }
                else { entries.ItemsSource = items; entries.SelectedItem = null; use.IsEnabled = false; }
                note.Text = items.Count == 0 ? "Không tìm thấy dữ liệu trong HTML công khai. Mở nguồn để kiểm tra; trang có thể yêu cầu đăng nhập hoặc đổi cấu trúc."
                    : forum ? $"Đã đọc {items.Count} bài trong mục FM27 Tactics. Chọn bài rồi đọc danh sách tactics; đây là thứ tự forum, không phải bảng đánh giá hiệu quả."
                    : $"Đã đọc {items.Count} tên file tactics. Chọn tactic để dùng sơ đồ nhận diện; role/chỉ dẫn vẫn cần đối chiếu nguồn.";
            }
            catch (OperationCanceledException) { if (request == version) note.Text = "Đã hủy tải hoặc hết thời gian chờ FMBase."; }
            catch (Exception ex) { if (request == version) note.Text = UserMessage.For(ex); }
            finally { if (request == version) { refresh.IsEnabled = fetch.IsEnabled = true; cancel.IsEnabled = false; } }
        }
        refresh.Click += async (_, _) => await Load(true); fetch.Click += async (_, _) => await Load(false);
        articles.SelectionChanged += (_, _) => { if (articles.SelectedItem is CommunityTactic item) address.Text = item.Source.AbsoluteUri; };
        entries.SelectionChanged += (_, _) =>
        {
            use.IsEnabled = entries.SelectedItem is CommunityTactic { Formation: not null };
            if (entries.SelectedItem is CommunityTactic t) note.Text = $"{t.Title}\nNguồn: {t.Source}\n" + (t.Formation is { } f ? $"Nhận diện sơ đồ {f} từ tên file. Role và phong cách: mẫu chỉnh tay." : "Chưa nhận diện sơ đồ; chọn sơ đồ/role thủ công theo bài viết.");
        };
        use.Click += (_, _) => { if (entries.SelectedItem is CommunityTactic { Formation: { } f }) loadLayout(f); };
        open.Click += (_, _) =>
        {
            try { var uri = entries.SelectedItem is CommunityTactic selected ? selected.Source : new Uri(address.Text ?? ""); FmBaseCatalog.ValidateSource(uri); Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) { note.Text = UserMessage.For(ex); }
        };
        cancel.Click += (_, _) => pending?.Cancel();
        panel.DetachedFromVisualTree += (_, _) => { pending?.Cancel(); ++version; refresh.IsEnabled = fetch.IsEnabled = true; cancel.IsEnabled = false; };
        return UiKit.Card("Thư viện FMBase", panel);
    }
}
