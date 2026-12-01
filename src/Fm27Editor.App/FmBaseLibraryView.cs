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
        var address = new TextBox { Text = FmBaseCatalog.Gyr.AbsoluteUri, Watermark = Loc.T("FMBase tactics thread link", "Link bài chiến thuật trên FMBase"), MinWidth = 420 };
        var refresh = new Button { Content = Loc.T("Update FM27 threads from FMBase", "Cập nhật bài FM27 từ FMBase") };
        var fetch = new Button { Content = Loc.T("Read tactics in the thread", "Đọc danh sách chiến thuật trong bài") };
        var cancel = new Button { Content = Loc.T("Cancel download", "Hủy tải"), IsEnabled = false };
        var entries = new ComboBox { ItemsSource = FmBaseCatalog.Examples, MinWidth = 340 };
        var use = new Button { Content = Loc.T("Use formation for scouting", "Dùng sơ đồ này để tìm người"), IsEnabled = false };
        var open = new Button { Content = Loc.T("View source on FMBase", "Xem nguồn trên FMBase") };
        var note = ScoutText(Loc.T("GYR sample list with names checked against FMBase. Update to read new threads. The formation is guessed from the file name; roles and instructions use a hand-made template, not a decoded .fmf.", "Danh sách mẫu GYR, tên đã đối chiếu với FMBase. Bấm cập nhật để đọc bài mới. Sơ đồ đoán từ tên file; vai trò và chỉ đạo dùng mẫu làm tay, chưa đọc trực tiếp file .fmf."));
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
            note.Text = Loc.T("Source changed. Read the tactics list again from the new link.", "Nguồn đã đổi. Đọc lại danh sách chiến thuật từ link mới.");
        };
        async Task Load(bool forum)
        {
            pending?.Cancel(); pending?.Dispose(); pending = new(); var token = pending.Token; int request = ++version;
            refresh.IsEnabled = fetch.IsEnabled = false; cancel.IsEnabled = true;
            entries.SelectedItem = null; entries.ItemsSource = Array.Empty<CommunityTactic>(); use.IsEnabled = false;
            note.Text = Loc.T("Reading public content from FMBase…", "Đang đọc nội dung công khai từ FMBase…");
            try
            {
                var uri = forum ? FmBaseCatalog.Forum : new Uri(address.Text ?? "");
                string html = await FmBaseCatalog.FetchAsync(uri, token);
                if (request != version || token.IsCancellationRequested) return;
                var items = forum ? FmBaseCatalog.ParseThreads(html) : FmBaseCatalog.ParseTactics(html, uri);
                if (forum) { articles.ItemsSource = items; articles.SelectedItem = null; }
                else { entries.ItemsSource = items; entries.SelectedItem = null; use.IsEnabled = false; }
                note.Text = items.Count == 0 ? Loc.T("No data found in the public HTML. Open the source to check; the page may need a login or its layout changed.", "Không tìm thấy dữ liệu trong trang công khai. Mở nguồn để kiểm tra; có thể trang đòi đăng nhập hoặc đã đổi bố cục.")
                    : forum ? Loc.T($"Read {items.Count} threads in FM27 Tactics. Pick one, then read its tactics; this is forum order, not a ranking.", $"Đã đọc {items.Count} bài trong mục FM27 Tactics. Chọn bài rồi đọc danh sách chiến thuật; đây là thứ tự trên forum, không phải bảng xếp hạng.")
                    : Loc.T($"Read {items.Count} tactic file names. Pick one to use the detected formation; roles/instructions still need checking against the source.", $"Đã đọc {items.Count} tên file chiến thuật. Chọn một cái để dùng sơ đồ nhận ra được; vai trò/chỉ đạo vẫn cần đối chiếu với bài gốc.");
            }
            catch (OperationCanceledException) { if (request == version) note.Text = Loc.T("Download cancelled or FMBase timed out.", "Đã hủy tải hoặc FMBase phản hồi quá lâu."); }
            catch (Exception ex) { if (request == version) note.Text = UserMessage.For(ex); }
            finally { if (request == version) { refresh.IsEnabled = fetch.IsEnabled = true; cancel.IsEnabled = false; } }
        }
        refresh.Click += async (_, _) => await Load(true); fetch.Click += async (_, _) => await Load(false);
        articles.SelectionChanged += (_, _) => { if (articles.SelectedItem is CommunityTactic item) address.Text = item.Source.AbsoluteUri; };
        entries.SelectionChanged += (_, _) =>
        {
            use.IsEnabled = entries.SelectedItem is CommunityTactic { Formation: not null };
            if (entries.SelectedItem is CommunityTactic t) note.Text = Loc.T($"{t.Title}\nSource: {t.Source}\n", $"{t.Title}\nNguồn: {t.Source}\n") + (t.Formation is { } f ? Loc.T($"Detected formation {f} from the file name. Roles and style: hand-made template.", $"Nhận ra sơ đồ {f} từ tên file. Vai trò và lối đá: mẫu làm tay.") : Loc.T("Formation not detected; pick formation/roles by hand from the thread.", "Chưa nhận ra sơ đồ; tự chọn sơ đồ/vai trò theo bài viết."));
        };
        use.Click += (_, _) => { if (entries.SelectedItem is CommunityTactic { Formation: { } f }) loadLayout(f); };
        open.Click += (_, _) =>
        {
            try { var uri = entries.SelectedItem is CommunityTactic selected ? selected.Source : new Uri(address.Text ?? ""); FmBaseCatalog.ValidateSource(uri); Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) { note.Text = UserMessage.For(ex); }
        };
        cancel.Click += (_, _) => pending?.Cancel();
        panel.DetachedFromVisualTree += (_, _) => { pending?.Cancel(); ++version; refresh.IsEnabled = fetch.IsEnabled = true; cancel.IsEnabled = false; };
        return UiKit.Card(Loc.T("FMBase library", "Thư viện FMBase"), panel);
    }
}
