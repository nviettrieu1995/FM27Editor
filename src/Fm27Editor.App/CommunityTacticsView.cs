using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Fm27Editor.Core.Community;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>Shared tactics inside Tactics Rating: browse, post with a nickname, discuss, and rate any post against your squad.</summary>
public sealed partial class MainWindow
{
    CommunityClient? community;
    CommunityClient Community => community ??= CommunityClient.CreateDefault(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "community.json"));

    static string StyleLabel(string style) => Enum.TryParse<TacticalStyle>(style, out var s) ? StyleName(s) : style;

    Control CommunityTacticsPanel(Action<string, TacticalStyle> rateWithMine)
    {
        var message = new TextBlock { FontSize = 12.5, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap };
        var nickname = new TextBox { Watermark = Loc.T("Your nickname", "Biệt danh của bạn"), Width = 200, MaxLength = CommunityLimits.Nickname, Text = Community.Nickname };
        nickname.LostFocus += (_, _) => { if (nickname.Text?.Trim() is { } n && n != Community.Nickname) Community.Nickname = n; };
        var post = new Button { Content = Loc.T("Post a tactic…", "Đăng chiến thuật…"), Classes = { "accent" } };
        var refresh = new Button { Content = Loc.T("Refresh", "Làm mới") };
        var list = new ListBox { MinHeight = 360, MaxHeight = 520 };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SharedTactic>((t, _) => t is null ? new TextBlock() : new StackPanel { Spacing = 2, Margin = new Thickness(2, 4), Children = {
            new TextBlock { Text = t.Title, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = $"{t.Nickname} · {t.Formation} · {StyleLabel(t.Style)} · {t.CreatedAt.ToLocalTime():dd/MM/yyyy}", FontSize = 11.5, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis } } });
        var detail = new ContentControl { Content = ScreenLayout.Empty(Loc.T("Pick a tactic", "Chọn một chiến thuật"), Loc.T("Read the description, rate it against your team and discuss it.", "Đọc mô tả, chấm thử với đội của bạn và bàn luận.")) };

        async Task LoadAsync()
        {
            refresh.IsEnabled = false; message.Text = Loc.T("Loading community tactics…", "Đang tải chiến thuật cộng đồng…");
            try
            {
                var tactics = await Community.ListTacticsAsync();
                list.ItemsSource = tactics;
                message.Text = tactics.Count == 0 ? Loc.T("No tactics yet. Be the first to post one.", "Chưa có chiến thuật nào. Đăng cái đầu tiên đi!") : Loc.T($"{tactics.Count} tactic(s) · newest first", $"{tactics.Count} chiến thuật · mới nhất lên đầu");
            }
            catch (Exception ex) { message.Text = ex is CommunityException ? ex.Message : Loc.T($"Couldn't reach the community: {UserMessage.For(ex)}", $"Không kết nối được cộng đồng: {UserMessage.For(ex)}"); }
            finally { refresh.IsEnabled = true; }
        }

        async Task ShowAsync(SharedTactic tactic)
        {
            var comments = new StackPanel { Spacing = 8 };
            var input = new TextBox { Watermark = Loc.T("Write a comment or feedback on the rating…", "Viết bình luận hoặc góp ý cách chấm điểm…"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, MaxLength = CommunityLimits.Comment };
            var kind = new ComboBox { ItemsSource = new[] { Loc.T("Comment", "Bình luận"), Loc.T("Rating feedback", "Góp ý chấm điểm") }, SelectedIndex = 0, MinWidth = 200 };
            var send = new Button { Content = Loc.T("Send", "Gửi"), Classes = { "accent" } };
            var rate = new Button { Content = Loc.T("Rate with my team", "Chấm với đội của tôi"), Classes = { "accent" } };
            var download = new Button { Content = Loc.T($"Download {tactic.FmfName}", $"Tải file {tactic.FmfName}"), IsVisible = tactic.FmfName is not null };
            var delete = new Button { Content = Loc.T("Delete my post", "Xóa bài của tôi"), IsVisible = false };
            var known = ScoutFormations.All.Any(f => f.Name == tactic.Formation) && Enum.TryParse<TacticalStyle>(tactic.Style, out _);
            rate.IsEnabled = known;
            ToolTip.SetTip(rate, known ? Loc.T("Sets this formation and style for your team in the rating above.", "Đặt sơ đồ và lối đá này cho đội của bạn ở phần chấm điểm bên trên.") : Loc.T("This formation isn't in the rating tool yet.", "Sơ đồ này chưa có trong bộ chấm điểm."));

            async Task LoadCommentsAsync()
            {
                comments.Children.Clear();
                try
                {
                    var all = await Community.ListCommentsAsync(tactic.Id);
                    foreach (var c in all)
                    {
                        bool rating = c.Kind == "rating";
                        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = {
                            new TextBlock { Text = c.Nickname, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary },
                            new TextBlock { Text = c.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), FontSize = 11.5, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center } } };
                        if (rating) head.Children.Add(new Border { Padding = new Thickness(6, 1), CornerRadius = new CornerRadius(4), BorderBrush = UiKit.Brush("#FACC15"), BorderThickness = new Thickness(1),
                            Child = new TextBlock { Text = Loc.T("Rating feedback", "Góp ý chấm điểm"), FontSize = 11, Foreground = UiKit.Brush("#FACC15") } });
                        if (c.AuthorUid == Community.Uid)
                        {
                            var remove = new Button { Content = Loc.T("Delete", "Xóa"), Padding = new Thickness(6, 0), MinHeight = 22, FontSize = 11 };
                            var id = c.Id; remove.Click += async (_, _) => { try { await Community.DeleteAsync($"tactics/{tactic.Id}/comments/{id}"); await LoadCommentsAsync(); } catch (Exception ex) { message.Text = ex.Message; } };
                            head.Children.Add(remove);
                        }
                        comments.Children.Add(new Border { BorderBrush = UiKit.Brush(rating ? "#FACC15" : "#35617A"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 4),
                            Child = new StackPanel { Spacing = 3, Children = { head, new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary } } } });
                    }
                    if (all.Count == 0) comments.Children.Add(new TextBlock { Text = Loc.T("No comments yet.", "Chưa có bình luận nào."), Foreground = UiKit.TextMuted });
                }
                catch (Exception ex) { comments.Children.Add(new TextBlock { Text = ex.Message, Foreground = UiKit.Brush("#F87171"), TextWrapping = TextWrapping.Wrap }); }
            }

            send.Click += async (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(Community.Nickname)) { message.Text = Loc.T("Enter a nickname before commenting.", "Nhập nickname rồi hãy bình luận."); nickname.Focus(); return; }
                send.IsEnabled = false;
                try { await Community.AddCommentAsync(tactic.Id, input.Text ?? "", kind.SelectedIndex == 1 ? "rating" : "comment"); input.Text = ""; await LoadCommentsAsync(); message.Text = Loc.T("Sent.", "Đã gửi."); }
                catch (Exception ex) { message.Text = ex is ArgumentException or CommunityException ? ex.Message : UserMessage.For(ex); }
                finally { send.IsEnabled = true; }
            };
            rate.Click += (_, _) => { if (Enum.TryParse<TacticalStyle>(tactic.Style, out var s)) rateWithMine(tactic.Formation, s); message.Text = Loc.T($"Applied {tactic.Formation} · {StyleLabel(tactic.Style)} to your team in the rating.", $"Đã đặt {tactic.Formation} · {StyleLabel(tactic.Style)} cho đội của bạn ở phần chấm điểm."); };
            download.Click += async (_, _) =>
            {
                try
                {
                    var bytes = await Community.DownloadFmfAsync(tactic.Id);
                    if (bytes is null) { message.Text = Loc.T("This tactic has no file attached.", "Chiến thuật này không kèm file."); return; }
                    var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = tactic.FmfName, DefaultExtension = "fmf" });
                    if (file is null) return;
                    await using var stream = await file.OpenWriteAsync(); await stream.WriteAsync(bytes);
                    message.Text = Loc.T("File saved. Copy it into FM's tactics folder to use it in game.", "Đã lưu file. Chép vào thư mục tactics của FM là dùng được trong game.");
                }
                catch (Exception ex) { message.Text = ex is CommunityException ? ex.Message : UserMessage.For(ex); }
            };
            delete.Click += async (_, _) =>
            {
                try { await Community.DeleteAsync($"tactics/{tactic.Id}"); detail.Content = ScreenLayout.Empty(Loc.T("Deleted", "Đã xóa"), Loc.T("Your post was deleted.", "Đã xóa bài của bạn.")); await LoadAsync(); }
                catch (Exception ex) { message.Text = ex.Message; }
            };

            detail.Content = new StackPanel { Spacing = 12, Children = {
                new TextBlock { Text = tactic.Title, FontSize = 18, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = $"{tactic.Nickname} · {tactic.Formation} · {StyleLabel(tactic.Style)} · {tactic.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}", FontSize = 12.5, Foreground = UiKit.TextMuted },
                new TextBlock { Text = tactic.Description.Length > 0 ? tactic.Description : Loc.T("No description.", "Không có mô tả."), TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary, LineHeight = 19 },
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { rate, download, delete } },
                new TextBlock { Text = Loc.T("Discussion", "Bàn luận"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, Margin = new Thickness(0, 6, 0, 0) },
                comments,
                input,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { kind, send } } } };
            try { await Community.EnsureSignedInAsync(); delete.IsVisible = tactic.AuthorUid == Community.Uid; } catch (Exception) { }
            await LoadCommentsAsync();
        }

        list.SelectionChanged += async (_, _) => { if (list.SelectedItem is SharedTactic t) await ShowAsync(t); };
        refresh.Click += async (_, _) => await LoadAsync();
        post.Click += async (_, _) =>
        {
            if (nickname.Text?.Trim() is { Length: > 0 } n) Community.Nickname = n;
            if (string.IsNullOrWhiteSpace(Community.Nickname)) { message.Text = Loc.T("Enter a nickname before posting.", "Nhập nickname rồi hãy đăng."); nickname.Focus(); return; }
            if (await PublishTacticDialogAsync() is { } id) { message.Text = Loc.T("Tactic posted.", "Đã đăng chiến thuật."); await LoadAsync(); }
        };

        var header = new WrapPanel { ItemSpacing = 10, LineSpacing = 8, Children = { ScoutField("Nickname", nickname), post, refresh } };
        foreach (var b in new Control[] { post, refresh }) b.VerticalAlignment = VerticalAlignment.Bottom;
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*"), ColumnSpacing = 16 };
        body.Children.Add(list); Grid.SetColumn(detail, 1); body.Children.Add(detail);
        var root = new StackPanel { Spacing = 12, Margin = new Thickness(14), Children = { header, message, body,
            ScoutText(Loc.T("Everyone can read tactics and comments. Only a nickname is stored; no account needed. You can only delete your own posts.", "Ai cũng đọc được chiến thuật và bình luận. Chỉ lưu nickname, không cần tài khoản. Bạn chỉ xóa được bài của mình.")) } };
        root.AttachedToVisualTree += async (_, _) => { if (list.ItemsSource is null) await LoadAsync(); };
        return ConceptUi.Card(Loc.T("Community tactics", "Chiến thuật cộng đồng"), root);
    }

    async Task<string?> PublishTacticDialogAsync()
    {
        var title = new TextBox { Watermark = Loc.T("e.g. 4-2-3-1 wing press", "Ví dụ: 4-2-3-1 pressing biên"), MaxLength = CommunityLimits.Title };
        var formation = new ComboBox { ItemsSource = ScoutFormations.All.Select(f => f.Name).ToArray(), SelectedIndex = 0, MinWidth = 160 };
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 220 };
        style.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticalStyle>((s, _) => new TextBlock { Text = StyleName(s) });
        var description = new TextBox { Watermark = Loc.T("How it works, what each position does, when to use it…", "Cách vận hành, nhiệm vụ từng vị trí, dùng khi nào…"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, MaxLength = CommunityLimits.Description };
        string? fileName = null; byte[]? fileBytes = null;
        var fileLabel = new TextBlock { Text = Loc.T("No file chosen (optional)", "Chưa chọn file (không bắt buộc)"), Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        var pick = new Button { Content = Loc.T("Choose .fmf file…", "Chọn file .fmf…") };
        var error = new TextBlock { Foreground = UiKit.Brush("#F87171"), TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var ok = new Button { Content = Loc.T("Post", "Đăng"), Classes = { "accent" }, MinWidth = 90 }; var cancel = new Button { Content = Loc.T("Cancel", "Hủy") };
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), RowSpacing = 10, ColumnSpacing = 12 };
        void Row(string label, Control value)
        {
            int r = form.RowDefinitions.Count; form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, r); Grid.SetRow(value, r); Grid.SetColumn(value, 1); form.Children.Add(text); form.Children.Add(value);
        }
        Row(Loc.T("Tactic name", "Tên chiến thuật"), title); Row(Loc.T("Formation", "Sơ đồ"), formation); Row(Loc.T("Style", "Lối đá"), style); Row(Loc.T("Description", "Mô tả"), description);
        Row("File", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { pick, fileLabel } });
        var dialog = new Window { Title = Loc.T("Post a tactic to the community", "Đăng chiến thuật lên cộng đồng"), Width = 560, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = UiKit.Brush("#141020"),
            Content = new StackPanel { Margin = new Thickness(18), Spacing = 14, Children = { form, error,
                new TextBlock { Text = Loc.T($"Posting as {Community.Nickname}. Everyone will see it and can comment; it can't be edited afterwards, only deleted.", $"Đăng dưới tên {Community.Nickname}. Mọi người sẽ thấy và bình luận được; đăng rồi thì không sửa được, chỉ xóa."), FontSize = 12, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } } } } };
        pick.Click += async (_, _) =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("FM tactic") { Patterns = ["*.fmf"] }] });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync(); using var buffer = new MemoryStream(); await stream.CopyToAsync(buffer);
            if (buffer.Length > CommunityLimits.FmfBytes) { error.Text = Loc.T($"File too large (max {CommunityLimits.FmfBytes / 1000} KB).", $"File quá lớn (tối đa {CommunityLimits.FmfBytes / 1000} KB)."); error.IsVisible = true; return; }
            fileBytes = buffer.ToArray(); fileName = files[0].Name; fileLabel.Text = $"{fileName} · {fileBytes.Length / 1024.0:0.#} KB"; fileLabel.Foreground = UiKit.TextPrimary;
        };
        string? result = null;
        cancel.Click += (_, _) => dialog.Close();
        ok.Click += async (_, _) =>
        {
            ok.IsEnabled = false; error.IsVisible = false;
            try
            {
                result = await Community.PublishTacticAsync(title.Text ?? "", (string)formation.SelectedItem!, ((TacticalStyle)style.SelectedItem!).ToString(), description.Text ?? "", fileName, fileBytes);
                dialog.Close();
            }
            catch (Exception ex) { error.Text = ex is ArgumentException or CommunityException ? ex.Message : UserMessage.For(ex); error.IsVisible = true; }
            finally { ok.IsEnabled = true; }
        };
        await dialog.ShowDialog(this);
        return result;
    }
}
