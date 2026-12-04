using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Fm27Editor.Core.Community;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

/// <summary>Shared tactics inside Tactics Rating: browse, post with a nickname, discuss, and rate any post against your squad.</summary>
public sealed partial class MainWindow
{
    CommunityClient? community;
    CommunityClient Community => community ??= CommunityClient.CreateDefault(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "community.json"));

    static string StyleLabel(string style) => Enum.TryParse<TacticalStyle>(style, out var s) ? StyleName(s) : style;

    static string FormatCommunityDate(DateTimeOffset timestamp) =>
        DateSetting.Format(DateOnly.FromDateTime(timestamp.ToLocalTime().DateTime));

    static string FormatCommunityDateTime(DateTimeOffset timestamp)
    {
        var local = timestamp.ToLocalTime();
        return $"{DateSetting.Format(DateOnly.FromDateTime(local.DateTime))} {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    static string FormatCommunityError(Exception ex) => ex switch
    {
        CommunityException cex => cex.Kind switch
        {
            CommunityErrorKind.Network => Loc.T($"Couldn't reach the community: {UserMessage.For(ex)}", $"Không kết nối được cộng đồng: {UserMessage.For(ex)}"),
            CommunityErrorKind.Timeout => Loc.T("Community request timed out. Try again.", "Kết nối cộng đồng bị quá thời gian. Hãy thử lại."),
            CommunityErrorKind.AnonymousDisabled => Loc.T("Firebase anonymous sign-in is disabled (Authentication → Sign-in method → Anonymous).", "Firebase chưa bật đăng nhập ẩn danh (Authentication → Sign-in method → Anonymous)."),
            CommunityErrorKind.Forbidden => Loc.T("Firestore rejected the action (check Firestore rules or author permissions).", "Firestore từ chối thao tác (kiểm tra luật Firestore hoặc quyền tác giả)."),
            CommunityErrorKind.NotFound => Loc.T("Community database or item was not found.", "Chưa có cơ sở dữ liệu Firestore hoặc không tìm thấy mục này."),
            CommunityErrorKind.InvalidPayload => Loc.T("The attached .fmf file data is invalid or corrupted.", "Dữ liệu file .fmf đính kèm không hợp lệ hoặc bị hỏng."),
            CommunityErrorKind.InvalidResponse => Loc.T("Unexpected response from the community server.", "Máy chủ cộng đồng trả về dữ liệu không hợp lệ."),
            _ => Loc.T($"Community error ({(int)cex.Status}): {cex.Detail}", $"Lỗi cộng đồng ({(int)cex.Status}): {cex.Detail}"),
        },
        ArgumentException => ex.Message,
        _ => UserMessage.For(ex),
    };

    Control CommunityTacticsPanel(Action<string, TacticalStyle> rateWithMine)
    {
        var message = new TextBlock { FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap };
        var nickname = new TextBox { Watermark = Loc.T("Your nickname", "Biệt danh của bạn"), Width = 200, Height = UiTokens.ControlCompact, MaxLength = CommunityLimits.Nickname, Text = Community.Nickname };
        void SyncNickname() { if (nickname.Text?.Trim() is { } n && n != Community.Nickname) Community.Nickname = n; }
        nickname.LostFocus += (_, _) => SyncNickname();
        var post = new Button { Content = Loc.T("Post a tactic…", "Đăng chiến thuật…"), Height = UiTokens.ControlCompact, Classes = { "accent" } };
        var refresh = new Button { Content = Loc.T("Refresh", "Làm mới"), Height = UiTokens.ControlCompact };

        var searchBox = new TextBox { Watermark = Loc.T("Search title, author, notes…", "Tìm tên, tác giả, mô tả…"), Width = 220, Height = UiTokens.ControlCompact };
        var formationFilter = new ComboBox
        {
            ItemsSource = new[] { Loc.T("All formations", "Mọi sơ đồ") }.Concat(ScoutFormations.All.Select(f => f.Name)).ToArray(),
            SelectedIndex = 0,
            MinWidth = 140,
            Height = UiTokens.ControlCompact,
        };
        var styleFilter = new ComboBox
        {
            ItemsSource = new object[] { Loc.T("All styles", "Mọi lối đá") }.Concat(Enum.GetValues<TacticalStyle>().Cast<object>()).ToArray(),
            SelectedIndex = 0,
            MinWidth = 170,
            Height = UiTokens.ControlCompact,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<object>((v, _) =>
                new TextBlock { Text = v is TacticalStyle s ? StyleName(s) : v?.ToString() ?? "" }),
        };
        var onlyWithFmf = new CheckBox { Content = Loc.T("With .fmf", "Có file .fmf"), FontSize = UiTokens.FontBody, VerticalAlignment = VerticalAlignment.Center };
        var onlyMine = new CheckBox { Content = Loc.T("My posts", "Bài của tôi"), FontSize = UiTokens.FontBody, VerticalAlignment = VerticalAlignment.Center };

        var list = new ListBox { MinHeight = 360, MaxHeight = 520 };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SharedTactic>((t, _) => t is null ? new TextBlock() : new StackPanel { Spacing = UiTokens.SpaceXs, Margin = new Thickness(UiTokens.SpaceXs), Children = {
            new TextBlock { Text = t.Title, FontSize = UiTokens.FontSection, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = $"{t.Nickname} · {t.Formation} · {StyleLabel(t.Style)} · {FormatCommunityDate(t.CreatedAt)}", FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis } } });
        var detail = new ContentControl { Content = ScreenLayout.Empty(Loc.T("Pick a tactic", "Chọn một chiến thuật"), Loc.T("Read the description, rate it against your team and discuss it.", "Đọc mô tả, chấm thử với đội của bạn và bàn luận.")) };

        IReadOnlyList<SharedTactic> allTactics = [];
        bool hasLoaded = false;
        bool restoringSelection = false;
        string? activeTacticId = null;
        int showVersion = 0;
        CancellationTokenSource? showCts = null;

        void ApplyFilter(bool updateMessage = true)
        {
            string? selectedId = (list.SelectedItem as SharedTactic)?.Id ?? activeTacticId;
            string? formation = formationFilter.SelectedIndex > 0 ? formationFilter.SelectedItem as string : null;
            string? style = styleFilter.SelectedItem is TacticalStyle s ? s.ToString() : null;
            bool fmfOnly = onlyWithFmf.IsChecked == true;
            bool mineOnly = onlyMine.IsChecked == true;
            string? uid = mineOnly ? (Community.Uid ?? "\0") : null;
            var filtered = CommunityClient.FilterTactics(allTactics, searchBox.Text, formation, style, fmfOnly, uid);
            restoringSelection = true;
            try
            {
                list.ItemsSource = filtered;
                if (selectedId is not null && filtered.FirstOrDefault(t => t.Id == selectedId) is { } match)
                    list.SelectedItem = match;
            }
            finally { restoringSelection = false; }
            if (updateMessage && hasLoaded)
            {
                message.Text = allTactics.Count == 0
                    ? Loc.T("No tactics yet. Be the first to post one.", "Chưa có chiến thuật nào. Đăng cái đầu tiên đi!")
                    : filtered.Count == allTactics.Count
                        ? Loc.T($"{allTactics.Count} tactic(s) · newest first", $"{allTactics.Count} chiến thuật · mới nhất lên đầu")
                        : Loc.T($"{filtered.Count} of {allTactics.Count} tactic(s) · newest first", $"Hiện {filtered.Count}/{allTactics.Count} chiến thuật · mới nhất lên đầu");
            }
        }

        searchBox.TextChanged += (_, _) => ApplyFilter();
        formationFilter.SelectionChanged += (_, _) => ApplyFilter();
        styleFilter.SelectionChanged += (_, _) => ApplyFilter();
        onlyWithFmf.IsCheckedChanged += (_, _) => ApplyFilter();
        onlyMine.IsCheckedChanged += async (_, _) =>
        {
            if (onlyMine.IsChecked == true && string.IsNullOrEmpty(Community.Uid))
            {
                try { await Community.EnsureSignedInAsync(); }
                catch (Exception ex) { message.Text = FormatCommunityError(ex); }
            }
            ApplyFilter();
        };

        async Task LoadAsync()
        {
            refresh.IsEnabled = false; message.Text = Loc.T("Loading community tactics…", "Đang tải chiến thuật cộng đồng…");
            try
            {
                allTactics = await Community.ListTacticsAsync();
                hasLoaded = true;
                ApplyFilter(updateMessage: true);
            }
            catch (Exception ex)
            {
                hasLoaded = false;
                message.Text = FormatCommunityError(ex);
            }
            finally { refresh.IsEnabled = true; }
        }

        async Task ShowAsync(SharedTactic tactic)
        {
            showCts?.Cancel();
            showCts?.Dispose();
            showCts = new CancellationTokenSource();
            var ct = showCts.Token;
            activeTacticId = tactic.Id;
            int request = ++showVersion;
            int commentsVersion = 0;

            var comments = new StackPanel { Spacing = UiTokens.SpaceSm };
            var input = new TextBox { Watermark = Loc.T("Write a comment or feedback on the rating…", "Viết bình luận hoặc góp ý cách chấm điểm…"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, FontSize = UiTokens.FontControl, MaxLength = CommunityLimits.Comment };
            var kind = new ComboBox { ItemsSource = new[] { Loc.T("Comment", "Bình luận"), Loc.T("Rating feedback", "Góp ý chấm điểm") }, SelectedIndex = 0, MinWidth = 200, Height = UiTokens.ControlCompact };
            var send = new Button { Content = Loc.T("Send", "Gửi"), Height = UiTokens.ControlCompact, Classes = { "accent" } };
            var rate = new Button { Content = Loc.T("Rate with my team", "Chấm với đội của tôi"), Height = UiTokens.ControlCompact, Classes = { "accent" } };
            var download = new Button { Content = Loc.T($"Download {tactic.FmfName}", $"Tải file {tactic.FmfName}"), Height = UiTokens.ControlCompact, IsVisible = tactic.FmfName is not null };
            var delete = new Button { Content = Loc.T("Delete my post", "Xóa bài của tôi"), Height = UiTokens.ControlCompact, IsVisible = !string.IsNullOrEmpty(Community.Uid) && tactic.AuthorUid == Community.Uid };
            var known = ScoutFormations.All.Any(f => f.Name == tactic.Formation) && Enum.TryParse<TacticalStyle>(tactic.Style, out _);
            rate.IsEnabled = known;
            ToolTip.SetTip(rate, known ? Loc.T("Sets this formation and style for your team in the rating above.", "Đặt sơ đồ và lối đá này cho đội của bạn ở phần chấm điểm bên trên.") : Loc.T("This formation isn't in the rating tool yet.", "Sơ đồ này chưa có trong bộ chấm điểm."));

            async Task LoadCommentsAsync()
            {
                int commentRequest = ++commentsVersion;
                comments.Children.Clear();
                comments.Children.Add(new TextBlock { Text = Loc.T("Loading discussion…", "Đang tải bình luận…"), Foreground = UiKit.TextMuted });
                try
                {
                    var all = await Community.ListCommentsAsync(tactic.Id, ct);
                    if (request != showVersion || commentRequest != commentsVersion || ct.IsCancellationRequested) return;
                    comments.Children.Clear();
                    foreach (var c in all)
                    {
                        bool rating = c.Kind == "rating";
                        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceSm, Children = {
                            new TextBlock { Text = c.Nickname, FontSize = UiTokens.FontControl, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary },
                            new TextBlock { Text = FormatCommunityDateTime(c.CreatedAt), FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center } } };
                        if (rating) head.Children.Add(new Border { Padding = new Thickness(UiTokens.SpaceXs, 2), CornerRadius = new CornerRadius(4), BorderBrush = UiKit.Brush("#FACC15"), BorderThickness = new Thickness(1),
                            Child = new TextBlock { Text = Loc.T("Rating feedback", "Góp ý chấm điểm"), FontSize = UiTokens.FontCaption, Foreground = UiKit.Brush("#FACC15") } });
                        if (c.AuthorUid == Community.Uid)
                        {
                            var remove = new Button { Content = Loc.T("Delete", "Xóa"), Padding = new Thickness(UiTokens.SpaceSm, 0), Height = 22, MinHeight = 22, FontSize = UiTokens.FontCaption };
                            var id = c.Id;
                            remove.Click += async (_, _) =>
                            {
                                remove.IsEnabled = false;
                                try
                                {
                                    await Community.DeleteAsync($"tactics/{tactic.Id}/comments/{id}");
                                    await LoadCommentsAsync();
                                }
                                catch (Exception ex) { message.Text = FormatCommunityError(ex); }
                                finally { remove.IsEnabled = true; }
                            };
                            head.Children.Add(remove);
                        }
                        comments.Children.Add(new Border { BorderBrush = UiKit.Brush(rating ? "#FACC15" : "#35617A"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs),
                            Child = new StackPanel { Spacing = UiTokens.SpaceXs, Children = { head, new TextBlock { Text = c.Text, FontSize = UiTokens.FontBody, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary } } } });
                    }
                    if (all.Count == 0) comments.Children.Add(new TextBlock { Text = Loc.T("No comments yet.", "Chưa có bình luận nào."), Foreground = UiKit.TextMuted });
                }
                catch (OperationCanceledException) when (request != showVersion || ct.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    if (request != showVersion || commentRequest != commentsVersion || ct.IsCancellationRequested) return;
                    comments.Children.Clear();
                    comments.Children.Add(new TextBlock { Text = FormatCommunityError(ex), Foreground = UiKit.Brush("#F87171"), TextWrapping = TextWrapping.Wrap });
                }
            }

            send.Click += async (_, _) =>
            {
                SyncNickname();
                if (string.IsNullOrWhiteSpace(Community.Nickname)) { message.Text = Loc.T("Enter a nickname before commenting.", "Nhập nickname rồi hãy bình luận."); nickname.Focus(); return; }
                string text = input.Text ?? "";
                if (string.IsNullOrWhiteSpace(text)) { message.Text = Loc.T("Enter a comment first.", "Nhập nội dung bình luận trước."); input.Focus(); return; }
                if (text.Trim().Length > CommunityLimits.Comment) { message.Text = Loc.T($"Comment must be at most {CommunityLimits.Comment} characters.", $"Bình luận tối đa {CommunityLimits.Comment} ký tự."); return; }
                send.IsEnabled = false;
                try { await Community.AddCommentAsync(tactic.Id, text, kind.SelectedIndex == 1 ? "rating" : "comment"); input.Text = ""; await LoadCommentsAsync(); message.Text = Loc.T("Sent.", "Đã gửi."); }
                catch (Exception ex) { message.Text = FormatCommunityError(ex); }
                finally { send.IsEnabled = true; }
            };
            rate.Click += (_, _) => { if (Enum.TryParse<TacticalStyle>(tactic.Style, out var s)) rateWithMine(tactic.Formation, s); message.Text = Loc.T($"Applied {tactic.Formation} · {StyleLabel(tactic.Style)} to your team in the rating.", $"Đã đặt {tactic.Formation} · {StyleLabel(tactic.Style)} cho đội của bạn ở phần chấm điểm."); };
            download.Click += async (_, _) =>
            {
                download.IsEnabled = false;
                try
                {
                    var bytes = await Community.DownloadFmfAsync(tactic.Id);
                    if (bytes is null) { message.Text = Loc.T("This tactic has no file attached.", "Chiến thuật này không kèm file."); return; }
                    var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = tactic.FmfName, DefaultExtension = "fmf" });
                    if (file is null) return;
                    await using var stream = await file.OpenWriteAsync(); await stream.WriteAsync(bytes);
                    message.Text = Loc.T("File saved. Copy it into FM's tactics folder to use it in game.", "Đã lưu file. Chép vào thư mục tactics của FM là dùng được trong game.");
                }
                catch (Exception ex) { message.Text = FormatCommunityError(ex); }
                finally { download.IsEnabled = true; }
            };
            bool confirmingDelete = false;
            delete.Click += async (_, _) =>
            {
                if (!confirmingDelete)
                {
                    confirmingDelete = true;
                    delete.Content = Loc.T("Click again to confirm delete", "Bấm lần nữa để xác nhận xóa");
                    delete.Foreground = UiKit.Brush("#F87171");
                    return;
                }
                int deleteRequest = showVersion;
                delete.IsEnabled = false;
                try
                {
                    await Community.DeleteAsync($"tactics/{tactic.Id}");
                    if (deleteRequest == showVersion)
                        detail.Content = ScreenLayout.Empty(Loc.T("Deleted", "Đã xóa"), Loc.T("Your post was deleted.", "Đã xóa bài của bạn."));
                    await LoadAsync();
                }
                catch (Exception ex)
                {
                    confirmingDelete = false;
                    delete.Content = Loc.T("Delete my post", "Xóa bài của tôi");
                    delete.Foreground = UiKit.TextPrimary;
                    message.Text = FormatCommunityError(ex);
                }
                finally { delete.IsEnabled = true; }
            };

            detail.Content = new StackPanel { Spacing = UiTokens.SpaceMd, Children = {
                new TextBlock { Text = tactic.Title, FontSize = UiTokens.FontTitle, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = $"{tactic.Nickname} · {tactic.Formation} · {StyleLabel(tactic.Style)} · {FormatCommunityDateTime(tactic.CreatedAt)}", FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted },
                new TextBlock { Text = tactic.Description.Length > 0 ? tactic.Description : Loc.T("No description.", "Không có mô tả."), FontSize = UiTokens.FontBody, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary, LineHeight = 19 },
                new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Children = { rate, download, delete } },
                new TextBlock { Text = Loc.T("Discussion", "Bàn luận"), FontSize = UiTokens.FontSection, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, Margin = new Thickness(0, UiTokens.SpaceSm, 0, 0) },
                comments,
                input,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceSm, Children = { kind, send } } } };
            try
            {
                await Community.EnsureSignedInAsync(ct);
                if (request != showVersion || ct.IsCancellationRequested) return;
                delete.IsVisible = tactic.AuthorUid == Community.Uid;
            }
            catch (OperationCanceledException) when (request != showVersion || ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                if (request != showVersion || ct.IsCancellationRequested) return;
                message.Text = FormatCommunityError(ex);
            }
            await LoadCommentsAsync();
        }

        list.SelectionChanged += async (_, _) =>
        {
            if (restoringSelection) return;
            if (list.SelectedItem is SharedTactic t && t.Id != activeTacticId) await ShowAsync(t);
        };
        refresh.Click += async (_, _) => await LoadAsync();
        post.Click += async (_, _) =>
        {
            SyncNickname();
            if (string.IsNullOrWhiteSpace(Community.Nickname)) { message.Text = Loc.T("Enter a nickname before posting.", "Nhập nickname rồi hãy đăng."); nickname.Focus(); return; }
            if (await PublishTacticDialogAsync() is { })
            {
                await LoadAsync();
                message.Text = $"{Loc.T("Tactic posted.", "Đã đăng chiến thuật.")} · {message.Text}";
            }
        };

        var header = new WrapPanel { ItemSpacing = UiTokens.SpaceMd, LineSpacing = UiTokens.SpaceSm, Children = { ScoutField(Loc.T("Nickname", "Biệt danh"), nickname), post, refresh } };
        foreach (var b in new Control[] { post, refresh })
        {
            b.VerticalAlignment = VerticalAlignment.Bottom;
            b.Margin = new Thickness(0, 0, 0, UiTokens.SpaceSm);
        }
        var filterStrip = new WrapPanel { ItemSpacing = UiTokens.SpaceMd, LineSpacing = UiTokens.SpaceSm, Children = { searchBox, formationFilter, styleFilter, onlyWithFmf, onlyMine } };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*"), ColumnSpacing = UiTokens.SpaceLg };
        body.Children.Add(list); Grid.SetColumn(detail, 1); body.Children.Add(detail);
        var root = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd), Children = { header, filterStrip, message, body,
            ScoutText(Loc.T("Everyone can read tactics and comments. Only a nickname is stored; no account needed. You can only delete your own posts.", "Ai cũng đọc được chiến thuật và bình luận. Chỉ lưu nickname, không cần tài khoản. Bạn chỉ xóa được bài của mình.")) } };
        root.AttachedToVisualTree += async (_, _) => { if (list.ItemsSource is null) await LoadAsync(); };
        root.DetachedFromVisualTree += (_, _) => { showCts?.Cancel(); showCts?.Dispose(); showCts = null; ++showVersion; };
        return ConceptUi.Card(Loc.T("Community tactics", "Chiến thuật cộng đồng"), root);
    }

    async Task<string?> PublishTacticDialogAsync()
    {
        var title = new TextBox { Watermark = Loc.T("e.g. 4-2-3-1 wing press", "Ví dụ: 4-2-3-1 pressing biên"), Height = UiTokens.ControlCompact, MaxLength = CommunityLimits.Title };
        var formation = new ComboBox { ItemsSource = ScoutFormations.All.Select(f => f.Name).ToArray(), SelectedIndex = 0, MinWidth = 160, Height = UiTokens.ControlCompact };
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 220, Height = UiTokens.ControlCompact };
        style.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticalStyle>((s, _) => new TextBlock { Text = StyleName(s) });
        var description = new TextBox { Watermark = Loc.T("How it works, what each position does, when to use it…", "Cách vận hành, nhiệm vụ từng vị trí, dùng khi nào…"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, FontSize = UiTokens.FontControl, MaxLength = CommunityLimits.Description };
        string? fileName = null; byte[]? fileBytes = null;
        var fileLabel = new TextBlock { Text = Loc.T("No file chosen (optional)", "Chưa chọn file (không bắt buộc)"), FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        var pick = new Button { Content = Loc.T("Choose .fmf file…", "Chọn file .fmf…"), Height = UiTokens.ControlCompact };
        var error = new TextBlock { FontSize = UiTokens.FontBody, Foreground = UiKit.Brush("#F87171"), TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var ok = new Button { Content = Loc.T("Post", "Đăng"), Classes = { "accent" }, MinWidth = 90, Height = UiTokens.ControlCompact }; var cancel = new Button { Content = Loc.T("Cancel", "Hủy"), Height = UiTokens.ControlCompact };
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), RowSpacing = UiTokens.SpaceMd, ColumnSpacing = UiTokens.SpaceMd };
        void Row(string label, Control value)
        {
            int r = form.RowDefinitions.Count; form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, r); Grid.SetRow(value, r); Grid.SetColumn(value, 1); form.Children.Add(text); form.Children.Add(value);
        }
        Row(Loc.T("Tactic name", "Tên chiến thuật"), title); Row(Loc.T("Formation", "Sơ đồ"), formation); Row(Loc.T("Style", "Lối đá"), style); Row(Loc.T("Description", "Mô tả"), description);
        Row("File", new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceMd, Children = { pick, fileLabel } });
        var dialog = new Window { Title = Loc.T("Post a tactic to the community", "Đăng chiến thuật lên cộng đồng"), Width = 560, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = UiKit.Brush("#141020"),
            Content = new StackPanel { Margin = new Thickness(UiTokens.SpaceLg), Spacing = UiTokens.SpaceMd, Children = { form, error,
                new TextBlock { Text = Loc.T($"Posting as {Community.Nickname}. Everyone will see it and can comment; it can't be edited afterwards, only deleted.", $"Đăng dưới tên {Community.Nickname}. Mọi người sẽ thấy và bình luận được; đăng rồi thì không sửa được, chỉ xóa."), FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceSm, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } } } } };
        pick.Click += async (_, _) =>
        {
            pick.IsEnabled = false;
            try
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("FM tactic") { Patterns = ["*.fmf"] }] });
                if (files.Count == 0) return;
                await using var stream = await files[0].OpenReadAsync(); using var buffer = new MemoryStream(); await stream.CopyToAsync(buffer);
                if (buffer.Length > CommunityLimits.FmfBytes) { error.Text = Loc.T($"File too large (max {CommunityLimits.FmfBytes / 1000} KB).", $"File quá lớn (tối đa {CommunityLimits.FmfBytes / 1000} KB)."); error.IsVisible = true; return; }
                fileBytes = buffer.ToArray(); fileName = files[0].Name; fileLabel.Text = $"{fileName} · {fileBytes.Length / 1024.0:0.#} KB"; fileLabel.Foreground = UiKit.TextPrimary;
                error.IsVisible = false;
            }
            catch (Exception ex) { error.Text = FormatCommunityError(ex); error.IsVisible = true; }
            finally { pick.IsEnabled = true; }
        };
        string? result = null;
        cancel.Click += (_, _) => dialog.Close();
        ok.Click += async (_, _) =>
        {
            ok.IsEnabled = false; error.IsVisible = false;
            try
            {
                string titleText = title.Text ?? "";
                string descText = description.Text ?? "";
                if (string.IsNullOrWhiteSpace(titleText)) throw new ArgumentException(Loc.T("Tactic name cannot be empty.", "Tên chiến thuật không được để trống."));
                if (titleText.Trim().Length > CommunityLimits.Title) throw new ArgumentException(Loc.T($"Tactic name must be at most {CommunityLimits.Title} characters.", $"Tên chiến thuật tối đa {CommunityLimits.Title} ký tự."));
                if (descText.Length > CommunityLimits.Description) throw new ArgumentException(Loc.T($"Description must be at most {CommunityLimits.Description} characters.", $"Mô tả tối đa {CommunityLimits.Description} ký tự."));
                result = await Community.PublishTacticAsync(titleText, (string)formation.SelectedItem!, ((TacticalStyle)style.SelectedItem!).ToString(), descText, fileName, fileBytes);
                dialog.Close();
            }
            catch (Exception ex) { error.Text = FormatCommunityError(ex); error.IsVisible = true; }
            finally { ok.IsEnabled = true; }
        };
        await dialog.ShowDialog(this);
        return result;
    }
}
