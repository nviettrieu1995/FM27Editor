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
        var note = ScoutText("Lưu bài/video cùng phiên bản và sơ đồ đã đối chiếu. Role/chỉ dẫn vẫn chọn tay.");
        try { saved.AddRange(TacticReferences.Read(path)); } catch (Exception ex) { note.Text = UserMessage.For(ex); }
        var entries = new ComboBox { ItemsSource = TacticReferences.Sources.Concat(saved).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticReference>((item, _) => new TextBlock { Text = item is null ? "" : $"{item.Title} · {item.GameVersion}", TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }) };
        var title = new TextBox { Watermark = "Tên bài / video" };
        var url = new TextBox { Watermark = "Link HTTPS · FMBase / Reddit / YouTube" };
        var version = new TextBox { Watermark = "Phiên bản / patch ghi trong nguồn" };
        var layout = new ComboBox { ItemsSource = new[] { "Chưa xác minh sơ đồ" }.Concat(ScoutFormations.All.Select(f => f.Name)).ToArray(), SelectedIndex = 0 };
        var open = new Button { Content = "Mở nguồn", IsEnabled = false };
        var use = new Button { Content = "Dùng sơ đồ đã đối chiếu", IsEnabled = false };
        var save = new Button { Content = "Lưu tài liệu" };
        entries.SelectionChanged += (_, _) => {
            if (entries.SelectedItem is not TacticReference item) { open.IsEnabled = use.IsEnabled = false; return; }
            title.Text = item.Title; url.Text = item.Url; version.Text = item.GameVersion;
            layout.SelectedItem = item.Formation ?? "Chưa xác minh sơ đồ";
            open.IsEnabled = true; use.IsEnabled = ScoutFormations.All.Any(s => s.Name == item.Formation);
            note.Text = $"Nguồn: {item.Url}\n{item.GameVersion} · Sơ đồ: {item.Formation ?? "chưa đối chiếu"}. Role/chỉ dẫn vẫn chọn tay.";
        };
        open.Click += (_, _) => { try { if (entries.SelectedItem is TacticReference item) Process.Start(new ProcessStartInfo(TacticReferences.Validate(item.Url).AbsoluteUri) { UseShellExecute = true }); } catch (Exception ex) { note.Text = UserMessage.For(ex); } };
        use.Click += (_, _) => { if (entries.SelectedItem is TacticReference { Formation: {} f } && ScoutFormations.All.Any(s => s.Name == f)) loadLayout(f); };
        save.Click += (_, _) => {
            try {
                var uri = TacticReferences.Validate(url.Text ?? "");
                if (string.IsNullOrWhiteSpace(title.Text)) throw new ArgumentException("Nhập tên tài liệu.");
                var item = new TacticReference(title.Text.Trim(), uri.AbsoluteUri, string.IsNullOrWhiteSpace(version.Text) ? "Chưa xác minh phiên bản" : version.Text.Trim(), layout.SelectedIndex > 0 ? layout.SelectedItem as string : null);
                var next = saved.Where(s => s.Url != item.Url).Append(item).ToList();
                TacticReferences.Save(path, next); saved = next;
                entries.ItemsSource = TacticReferences.Sources.Concat(saved).GroupBy(s => s.Url).Select(g => g.Last()).ToArray(); entries.SelectedItem = item;
                note.Text = "Đã lưu tài liệu trên máy. Sơ đồ do bạn đối chiếu; chưa nhập tactics vào save.";
            } catch (Exception ex) { note.Text = UserMessage.For(ex); }
        };
        return ConceptUi.Card("Tài liệu cộng đồng · FMBase / Reddit / YouTube", new StackPanel { Spacing = 10, Children = {
            entries, new WrapPanel { ItemSpacing = 8, Children = { open, use } },
            new Expander { Header = "Thêm / cập nhật tài liệu", Content = new StackPanel { Spacing = 8, Children = { title, url, version, layout, save } } }, note } });
    }
}
