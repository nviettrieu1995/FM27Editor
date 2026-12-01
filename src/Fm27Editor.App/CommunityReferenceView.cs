using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using Fm27Editor.Core.Players;
namespace Fm27Editor.App;
public sealed partial class MainWindow
{
    Control CommunityReferencePanel(Action<string> loadLayout)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FM27Editor", "tactic-references.json");
        var saved = new List<TacticReference>();
        var note = ScoutText(Loc.T("Save articles/videos with the version and formation you checked. Roles and instructions are still picked by hand.", "Lưu bài viết/video kèm phiên bản và sơ đồ bạn đã đối chiếu. Vai trò và chỉ đạo vẫn tự chọn tay."));
        try { saved.AddRange(TacticReferences.Read(path)); } catch (Exception ex) { note.Text = UserMessage.For(ex); }
        var entries = new ComboBox { ItemsSource = TacticReferences.Sources.Concat(saved).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticReference>((item, _) => new TextBlock { Text = item is null ? "" : $"{item.Title} · {item.GameVersion}", TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }) };
        var title = new TextBox { Watermark = Loc.T("Article / video title", "Tên bài / video") };
        var url = new TextBox { Watermark = "Link HTTPS · FMBase / Reddit / YouTube" };
        var version = new TextBox { Watermark = Loc.T("Version / patch stated in the source", "Phiên bản / patch ghi trong nguồn") };
        var layout = new ComboBox { ItemsSource = new[] { Loc.T("Formation not verified", "Chưa kiểm sơ đồ") }.Concat(ScoutFormations.All.Select(f => f.Name)).ToArray(), SelectedIndex = 0 };
        var open = new Button { Content = Loc.T("Open source", "Mở nguồn"), IsEnabled = false };
        var use = new Button { Content = Loc.T("Use the checked formation", "Dùng sơ đồ đã đối chiếu"), IsEnabled = false };
        var save = new Button { Content = Loc.T("Save reference", "Lưu tài liệu") };
        entries.SelectionChanged += (_, _) => {
            if (entries.SelectedItem is not TacticReference item) { open.IsEnabled = use.IsEnabled = false; return; }
            title.Text = item.Title; url.Text = item.Url; version.Text = item.GameVersion;
            layout.SelectedItem = item.Formation ?? Loc.T("Formation not verified", "Chưa kiểm sơ đồ");
            open.IsEnabled = true; use.IsEnabled = ScoutFormations.All.Any(s => s.Name == item.Formation);
            note.Text = Loc.T($"Source: {item.Url}\n{item.GameVersion} · Formation: {item.Formation ?? "not checked"}. Roles and instructions are still picked by hand.", $"Nguồn: {item.Url}\n{item.GameVersion} · Sơ đồ: {item.Formation ?? "chưa đối chiếu"}. Vai trò và chỉ đạo vẫn phải tự chọn.");
        };
        open.Click += (_, _) => { try { if (entries.SelectedItem is TacticReference item) Process.Start(new ProcessStartInfo(TacticReferences.Validate(item.Url).AbsoluteUri) { UseShellExecute = true }); } catch (Exception ex) { note.Text = UserMessage.For(ex); } };
        use.Click += (_, _) => { if (entries.SelectedItem is TacticReference { Formation: {} f } && ScoutFormations.All.Any(s => s.Name == f)) loadLayout(f); };
        save.Click += (_, _) => {
            try {
                var uri = TacticReferences.Validate(url.Text ?? "");
                if (string.IsNullOrWhiteSpace(title.Text)) throw new ArgumentException(Loc.T("Enter a title.", "Nhập tên tài liệu."));
                var item = new TacticReference(title.Text.Trim(), uri.AbsoluteUri, string.IsNullOrWhiteSpace(version.Text) ? Loc.T("Version not verified", "Chưa kiểm phiên bản") : version.Text.Trim(), layout.SelectedIndex > 0 ? layout.SelectedItem as string : null);
                var next = saved.Where(s => s.Url != item.Url).Append(item).ToList();
                TacticReferences.Save(path, next); saved = next;
                entries.ItemsSource = TacticReferences.Sources.Concat(saved).GroupBy(s => s.Url).Select(g => g.Last()).ToArray(); entries.SelectedItem = item;
                note.Text = Loc.T("Saved on this computer. You checked the formation yourself; no tactic was imported into the save.", "Đã lưu trên máy. Sơ đồ do bạn tự đối chiếu; chưa đưa chiến thuật nào vào save.");
            } catch (Exception ex) { note.Text = UserMessage.For(ex); }
        };
        return ConceptUi.Card(Loc.T("Community references · FMBase / Reddit / YouTube", "Tài liệu cộng đồng · FMBase / Reddit / YouTube"), new StackPanel { Spacing = 10, Children = {
            entries, new WrapPanel { ItemSpacing = 8, Children = { open, use } },
            new Expander { Header = Loc.T("Add / update reference", "Thêm / cập nhật tài liệu"), Content = new StackPanel { Spacing = 8, Children = { title, url, version, layout, save } } }, note } });
    }
}
