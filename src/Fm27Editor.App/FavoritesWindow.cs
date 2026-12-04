using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

/// <summary>
/// Multi-shortlist organizer window: manages named shortlist buckets, imports legacy starred players into the default
/// <c>Starred</c> list, edits per-player notes &amp; tags inline, moves players between lists, and launches the Shortlist Matrix.
/// </summary>
sealed class FavoritesWindow : Window
{
    sealed record BucketChoice(ShortlistBucket Bucket)
    {
        public string Id => Bucket.Id;
        public override string ToString() => $"{Bucket.Name} ({Bucket.Entries.Count})";
    }

    sealed record ShortlistRow(
        PlayerRecord Player,
        ShortlistItem Entry,
        string Name,
        int AgeValue,
        string AgeText,
        int Ca,
        int Pa,
        string Position,
        string Club,
        string Nationality,
        long AskingPriceValue,
        string AskingPriceText,
        string TagsText,
        string NoteText);

    readonly IReadOnlyList<PlayerRecord> all;
    readonly Dictionary<int, PlayerRecord> byId;
    readonly ShortlistStore store;
    readonly Action<IReadOnlyList<PlayerRecord>>? compareMatrix;

    readonly DataGrid grid = ToolGrid.Create();
    readonly ComboBox bucketBox = new() { MinWidth = 210, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
    readonly Button newListBtn = new() { Content = Loc.T("+ New List", "+ Tạo mới"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, Padding = new Thickness(10, 0) };
    readonly Button renameBtn = new() { Content = Loc.T("Rename", "Đổi tên"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, Padding = new Thickness(10, 0) };
    readonly Button deleteBtn = new() { Content = Loc.T("Delete", "Xóa"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, Padding = new Thickness(10, 0) };

    readonly TextBlock editorTargetLabel = new() { FontSize = UiTokens.FontBody, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox noteBox = new() { Watermark = Loc.T("Scouting note…", "Ghi chú trinh sát…"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
    readonly TextBox tagsBox = new() { Watermark = Loc.T("Tags (comma-separated, e.g. wonderkid, priority)", "Thẻ (cách nhau dấu phẩy, vd: wonderkid, ưu tiên)"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
    readonly Button saveMetaBtn = new() { Content = Loc.T("Save Note & Tags", "Lưu ghi chú & thẻ"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, Padding = new Thickness(12, 0), IsEnabled = false };

    readonly ComboBox moveTargetBox = new() { MinWidth = 170, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
    readonly Button moveBtn = new() { Content = Loc.T("Move to List", "Chuyển danh sách"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, IsEnabled = false, Padding = new Thickness(10, 0) };
    readonly Button compare = new() { Content = Loc.T("Compare in Matrix", "So sánh Ma trận"), IsEnabled = false, Classes = { "accent" }, MinWidth = 136, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly Button remove = new() { Content = Loc.S("Remove"), IsEnabled = false, MinWidth = 84, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly TextBlock count = new() { Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
    readonly TextBlock feedbackLabel = new() { Foreground = UiKit.Brush("#F87171"), VerticalAlignment = VerticalAlignment.Center, FontSize = UiTokens.FontCaption, IsVisible = false };
    readonly ContentControl emptyState;

    string activeBucketId;
    bool suppressEvents;
    bool suppressStoreChanged;

    public FavoritesWindow(
        IReadOnlyList<PlayerRecord> players,
        Action<PlayerRecord> open,
        Action<IReadOnlyList<PlayerRecord>>? compareMatrix = null,
        ShortlistStore? shortlistStore = null,
        Action<DataGrid, Func<object?, PlayerRecord?>, Action?>? attachContextMenu = null)
    {
        all = players;
        this.compareMatrix = compareMatrix;
        store = shortlistStore ?? ShortlistStore.Shared;
        byId = players
            .Where(p => p.Id is not null)
            .GroupBy(p => p.Id!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        Title = Loc.T("Shortlists & Favourites", "Danh sách & Yêu thích");
        Width = 980;
        Height = 580;
        MinWidth = 680;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiKit.WindowBg;

        SyncFavoriteStoreIntoDefaultBucket();
        activeBucketId = store.GetDefaultBucket().Id;

        string colTags = Loc.T("Tags", "Thẻ");
        string colNote = Loc.T("Note", "Ghi chú");

        grid.RowHeight = 28;
        grid.Columns.Add(ToolGrid.StarText<ShortlistRow>("Name", r => r.Name, 1.8, 140, Loc.T("Player name", "Tên cầu thủ"), foreground: "#F8FAFC", bold: true));
        grid.Columns.Add(ToolGrid.Number<ShortlistRow>("Age", r => r.AgeText, 50, Loc.T("Age", "Tuổi")));
        grid.Columns.Add(ToolGrid.Number<ShortlistRow>("CA", r => r.Ca.ToString(CultureInfo.InvariantCulture), 50, Loc.T("Current Ability", "Năng lực hiện tại")));
        grid.Columns.Add(ToolGrid.Number<ShortlistRow>("PA", r => r.Pa.ToString(CultureInfo.InvariantCulture), 50, Loc.T("Potential Ability", "Tiềm năng")));
        grid.Columns.Add(ToolGrid.Text<ShortlistRow>("Position", r => r.Position, 105, Loc.T("Natural and accomplished positions", "Vị trí sở trường và đá tốt")));
        grid.Columns.Add(ToolGrid.StarText<ShortlistRow>("Club", r => r.Club, 1.2, 110, Loc.T("Current club", "CLB hiện tại")));
        grid.Columns.Add(ToolGrid.Text<ShortlistRow>("Nationality", r => r.Nationality, 105, Loc.T("Nationality", "Quốc tịch")));
        grid.Columns.Add(ToolGrid.Number<ShortlistRow>("Asking Price", r => r.AskingPriceText, 110, Loc.T("Asking price", "Giá đòi")));
        grid.Columns.Add(ToolGrid.StarText<ShortlistRow>(colTags, r => r.TagsText, 1.1, 95, Loc.T("Shortlist tags", "Thẻ phân loại"), foreground: "#C4B5FD"));
        grid.Columns.Add(ToolGrid.StarText<ShortlistRow>(colNote, r => r.NoteText, 1.5, 120, Loc.T("Scouting note", "Ghi chú trinh sát"), foreground: "#94A3B8"));

        ToolGrid.EnableSort(grid, new Dictionary<string, Func<ShortlistRow, IComparable?>>
        {
            ["Name"] = r => r.Name,
            ["Age"] = r => r.AgeValue,
            ["CA"] = r => r.Ca,
            ["PA"] = r => r.Pa,
            ["Position"] = r => r.Position,
            ["Club"] = r => r.Club,
            ["Nationality"] = r => r.Nationality,
            ["Asking Price"] = r => r.AskingPriceValue,
            [colTags] = r => r.TagsText,
            [colNote] = r => r.NoteText,
        });

        grid.SelectionChanged += (_, _) => UpdateSelectionState();
        grid.DoubleTapped += (_, e) =>
        {
            if (!UiKit.OnRow(e) || grid.SelectedItem is not ShortlistRow row) return;
            Close();
            open(row.Player);
        };
        grid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && grid.SelectedItem is ShortlistRow row)
            {
                Close();
                open(row.Player);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        if (attachContextMenu is not null)
        {
            attachContextMenu(grid, item => (item as ShortlistRow)?.Player, Refill);
        }
        else
        {
            var fallbackMenu = new ContextMenu();
            fallbackMenu.Opening += (_, e) =>
            {
                fallbackMenu.Items.Clear();
                var selected = SelectedRows();
                if (selected.Count == 0) { e.Cancel = true; return; }
                var openItem = new MenuItem { Header = Loc.S("Open Player"), IsEnabled = selected.Count == 1 };
                openItem.Click += (_, _) =>
                {
                    if (selected.Count == 1)
                    {
                        Close();
                        open(selected[0].Player);
                    }
                };
                var removeItem = new MenuItem { Header = Loc.S("Remove") };
                removeItem.Click += (_, _) => RemoveSelectedFromActive();
                fallbackMenu.Items.Add(openItem);
                fallbackMenu.Items.Add(removeItem);
            };
            grid.ContextMenu = fallbackMenu;
        }

        bucketBox.SelectionChanged += (_, _) =>
        {
            if (suppressEvents || bucketBox.SelectedItem is not BucketChoice choice) return;
            activeBucketId = choice.Id;
            ClearStatus();
            Refill();
        };

        newListBtn.Click += async (_, _) =>
        {
            try { await CreateNewBucketAsync(); }
            catch (Exception ex) { ShowStatus(UserMessage.For(ex), isError: true); }
        };
        renameBtn.Click += async (_, _) =>
        {
            try { await RenameActiveBucketAsync(); }
            catch (Exception ex) { ShowStatus(UserMessage.For(ex), isError: true); }
        };
        deleteBtn.Click += async (_, _) =>
        {
            try { await DeleteActiveBucketAsync(); }
            catch (Exception ex) { ShowStatus(UserMessage.For(ex), isError: true); }
        };

        saveMetaBtn.Click += (_, _) => CommitNoteAndTags();
        noteBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitNoteAndTags();
                e.Handled = true;
            }
        };
        tagsBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitNoteAndTags();
                e.Handled = true;
            }
        };

        moveBtn.Click += (_, _) => MoveSelectedToTarget();
        remove.Click += (_, _) => RemoveSelectedFromActive();
        compare.Click += (_, _) => OpenMatrixForActiveBucket();

        store.Changed += OnStoreChanged;
        FavoriteStore.Changed += OnFavoriteStoreChanged;
        Closed += (_, _) =>
        {
            store.Changed -= OnStoreChanged;
            FavoriteStore.Changed -= OnFavoriteStoreChanged;
        };

        var topBar = new Border
        {
            Background = UiKit.Surface,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 8),
            Child = new WrapPanel
            {
                ItemSpacing = 8,
                LineSpacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = Loc.T("Shortlist:", "Danh sách:"),
                        Foreground = UiKit.TextSecondary,
                        FontWeight = FontWeight.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                    bucketBox,
                    newListBtn,
                    renameBtn,
                    deleteBtn,
                },
            },
        };

        var editorGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("1.4*,1.2*,Auto"),
            ColumnSpacing = 8,
        };
        Grid.SetColumn(noteBox, 0);
        Grid.SetColumn(tagsBox, 1);
        Grid.SetColumn(saveMetaBtn, 2);
        editorGrid.Children.Add(noteBox);
        editorGrid.Children.Add(tagsBox);
        editorGrid.Children.Add(saveMetaBtn);

        var editorPanel = new Border
        {
            Background = UiKit.SurfaceAlt,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 1, 0, 1),
            Padding = new Thickness(12, 8),
            Child = new StackPanel
            {
                Spacing = 6,
                Children = { editorTargetLabel, editorGrid },
            },
        };

        var moveGroup = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = Loc.T("Move to:", "Chuyển sang:"),
                    Foreground = UiKit.TextMuted,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                moveTargetBox,
                moveBtn,
            },
        };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { moveGroup, compare, remove },
        };
        var footerLeft = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { count, feedbackLabel },
        };
        var footer = new DockPanel { Margin = new Thickness(12, 8) };
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        footer.Children.Add(footerLeft);

        var bottomStack = new StackPanel
        {
            Children = { editorPanel, footer },
        };

        var tableHost = ScreenLayout.TableState(grid, out emptyState);
        emptyState.IsVisible = false;

        var root = new DockPanel();
        DockPanel.SetDock(topBar, Dock.Top);
        DockPanel.SetDock(bottomStack, Dock.Bottom);
        root.Children.Add(topBar);
        root.Children.Add(bottomStack);
        root.Children.Add(tableHost);
        Content = root;

        Refill();
    }

    void ShowStatus(string message, bool isError = false)
    {
        feedbackLabel.Text = message;
        feedbackLabel.Foreground = UiKit.Brush(isError ? "#F87171" : "#34D399");
        feedbackLabel.IsVisible = !string.IsNullOrEmpty(message);
    }

    void ClearStatus() => feedbackLabel.IsVisible = false;

    void RunStoreMutation(Action mutation)
    {
        suppressStoreChanged = true;
        try { mutation(); }
        finally { suppressStoreChanged = false; }
    }

    void OnStoreChanged()
    {
        if (!suppressStoreChanged)
            Dispatcher.UIThread.Post(Refill);
    }

    void OnFavoriteStoreChanged()
    {
        var defaultBucket = store.GetDefaultBucket();
        var missing = all
            .Where(p => p.Id is { } id && FavoriteStore.Contains(id) && !store.ContainsPlayer(defaultBucket.Id, id))
            .Select(p => p.Id!.Value)
            .ToArray();
        if (missing.Length > 0)
            store.ImportIds(defaultBucket.Id, missing);
        else
            Dispatcher.UIThread.Post(Refill);
    }

    void SyncFavoriteStoreIntoDefaultBucket()
    {
        var defaultBucket = store.GetDefaultBucket();
        var existing = defaultBucket.Entries.Select(e => e.PlayerId).ToHashSet();
        var missingIds = all
            .Where(p => p.Id is { } id && FavoriteStore.Contains(id) && !existing.Contains(id))
            .Select(p => p.Id!.Value)
            .ToArray();
        if (missingIds.Length > 0)
            store.ImportIds(defaultBucket.Id, missingIds);
    }

    public void Refill()
    {
        var buckets = store.ListBuckets();
        if (buckets.All(b => !string.Equals(b.Id, activeBucketId, StringComparison.Ordinal)))
            activeBucketId = buckets[0].Id;

        int? selectedPlayerId = (grid.SelectedItem as ShortlistRow)?.Player.Id;

        suppressEvents = true;
        try
        {
            var choices = buckets.Select(b => new BucketChoice(b)).ToArray();
            bucketBox.ItemsSource = choices;
            bucketBox.SelectedItem = choices.FirstOrDefault(c => string.Equals(c.Id, activeBucketId, StringComparison.Ordinal));
            deleteBtn.IsEnabled = buckets.Count > 1 && !string.Equals(activeBucketId, ShortlistStore.DefaultBucketId, StringComparison.Ordinal);

            var otherChoices = choices
                .Where(c => !string.Equals(c.Id, activeBucketId, StringComparison.Ordinal))
                .ToArray();
            moveTargetBox.ItemsSource = otherChoices;
            moveTargetBox.SelectedIndex = otherChoices.Length > 0 ? 0 : -1;
            moveTargetBox.IsEnabled = otherChoices.Length > 0;
        }
        finally
        {
            suppressEvents = false;
        }

        var activeBucket = buckets.First(b => string.Equals(b.Id, activeBucketId, StringComparison.Ordinal));
        var rows = new List<ShortlistRow>();
        foreach (var entry in activeBucket.Entries)
        {
            if (!byId.TryGetValue(entry.PlayerId, out var player)) continue;
            int ageVal = player.Age ?? -1;
            string ageText = player.Age?.ToString(CultureInfo.InvariantCulture) ?? "—";
            long askVal = player.DisplayAskingPrice ?? -1;
            string askText = player.DisplayAskingPrice is { } price ? CurrencySetting.Format(price) : "—";
            string tagsText = entry.Tags.Count > 0 ? string.Join(", ", entry.Tags) : "";
            string noteText = entry.Note ?? "";

            rows.Add(new ShortlistRow(
                player,
                entry,
                player.DisplayName,
                ageVal,
                ageText,
                player.CurrentAbility,
                player.PotentialAbility,
                player.PositionSummary,
                player.ClubName,
                player.NationalityName,
                askVal,
                askText,
                tagsText,
                noteText));
        }

        var ordered = rows.OrderByDescending(r => r.Ca).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
        ToolGrid.SetItems(grid, ordered);

        if (selectedPlayerId is { } selId)
        {
            var match = ordered.FirstOrDefault(r => r.Player.Id == selId);
            if (match is not null)
                grid.SelectedItem = match;
        }

        int n = ordered.Count;
        count.Text = n == 1 ? Loc.S("1 player") : Loc.F("{0} players", n);
        compare.IsEnabled = n >= 1;

        if (n == 0)
        {
            emptyState.IsVisible = true;
            emptyState.Content = ScreenLayout.Empty(
                Loc.T("No players in this shortlist", "Chưa có cầu thủ nào trong danh sách này"),
                string.Equals(activeBucketId, ShortlistStore.DefaultBucketId, StringComparison.Ordinal)
                    ? Loc.T("Star a player on his profile page or use 'Add to Shortlist…' in Scout Report.", "Đánh dấu sao ở trang cầu thủ hoặc dùng 'Thêm vào danh sách…' trong Báo cáo trinh sát.")
                    : Loc.T("Use 'Add to Shortlist…' in Scout Report or move players from another list.", "Dùng 'Thêm vào danh sách…' trong Báo cáo trinh sát hoặc chuyển cầu thủ từ danh sách khác."));
        }
        else
        {
            emptyState.IsVisible = false;
        }

        UpdateSelectionState();
    }

    List<ShortlistRow> SelectedRows()
    {
        var chosen = grid.SelectedItems.OfType<ShortlistRow>().ToList();
        if (chosen.Count == 0 && grid.SelectedItem is ShortlistRow single)
            chosen.Add(single);
        return chosen;
    }

    void UpdateSelectionState()
    {
        var selected = SelectedRows();
        bool hasAny = selected.Count > 0;
        remove.IsEnabled = hasAny;
        moveBtn.IsEnabled = hasAny && moveTargetBox.SelectedItem is BucketChoice;

        if (selected.Count == 1)
        {
            var row = selected[0];
            editorTargetLabel.Text = Loc.T($"Notes & Tags — {row.Name}", $"Ghi chú & Thẻ — {row.Name}");
            noteBox.Text = row.Entry.Note ?? "";
            tagsBox.Text = row.Entry.Tags.Count > 0 ? string.Join(", ", row.Entry.Tags) : "";
            noteBox.IsEnabled = true;
            tagsBox.IsEnabled = true;
            saveMetaBtn.IsEnabled = true;
        }
        else
        {
            editorTargetLabel.Text = selected.Count > 1
                ? Loc.T($"{selected.Count} players selected (select 1 player to edit notes & tags)", $"Đã chọn {selected.Count} cầu thủ (chọn 1 cầu thủ để sửa ghi chú & thẻ)")
                : Loc.T("Select a player to edit note & tags", "Chọn một cầu thủ để sửa ghi chú & thẻ");
            noteBox.Text = "";
            tagsBox.Text = "";
            noteBox.IsEnabled = false;
            tagsBox.IsEnabled = false;
            saveMetaBtn.IsEnabled = false;
        }
    }

    void CommitNoteAndTags()
    {
        if (SelectedRows() is not [{ Player.Id: { } id }]) return;
        var parsedTags = (tagsBox.Text ?? "")
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        RunStoreMutation(() => store.SetNoteAndTags(activeBucketId, id, noteBox.Text, parsedTags));
        ClearStatus();
        Refill();
    }

    void MoveSelectedToTarget()
    {
        if (moveTargetBox.SelectedItem is not BucketChoice target) return;
        var ids = SelectedRows()
            .Where(r => r.Player.Id is not null)
            .Select(r => r.Player.Id!.Value)
            .Distinct()
            .ToArray();
        if (ids.Length == 0) return;

        bool fromDefault = string.Equals(activeBucketId, ShortlistStore.DefaultBucketId, StringComparison.Ordinal);
        RunStoreMutation(() => store.MovePlayers(activeBucketId, target.Id, ids));
        if (fromDefault)
            FavoriteStore.SetMany(ids, false);
        ClearStatus();
        Refill();
    }

    void RemoveSelectedFromActive()
    {
        var ids = SelectedRows()
            .Where(r => r.Player.Id is not null)
            .Select(r => r.Player.Id!.Value)
            .Distinct()
            .ToArray();
        if (ids.Length == 0) return;

        bool isDefault = string.Equals(activeBucketId, ShortlistStore.DefaultBucketId, StringComparison.Ordinal);
        RunStoreMutation(() => store.RemovePlayers(activeBucketId, ids));
        if (isDefault)
            FavoriteStore.SetMany(ids, false);
        ClearStatus();
        Refill();
    }

    void OpenMatrixForActiveBucket()
    {
        var selected = SelectedRows().Select(r => r.Player).DistinctBy(p => p.Address).ToList();
        var current = (grid.ItemsSource as IEnumerable<ShortlistRow>)?.Select(r => r.Player).ToList() ?? [];
        var targets = selected.Count >= ShortlistMatrix.MinPlayers ? selected : current;
        if (targets.Count == 0) return;

        if (compareMatrix is not null)
        {
            compareMatrix(targets);
            return;
        }
        if (Owner is MainWindow main)
        {
            main.OpenShortlistMatrixWindow(
                targets,
                position: null,
                role: null,
                style: TacticalStyle.Balanced,
                initialBucketId: selected.Count >= ShortlistMatrix.MinPlayers ? null : activeBucketId);
        }
    }

    async Task CreateNewBucketAsync()
    {
        string? name = await PromptTextAsync(
            Loc.T("New Shortlist", "Tạo danh sách mới"),
            Loc.T("Enter a name for the new shortlist bucket:", "Nhập tên cho danh sách mới:"),
            "");
        if (string.IsNullOrWhiteSpace(name)) return;
        ShortlistBucket? created = null;
        RunStoreMutation(() => created = store.CreateBucket(name));
        if (created is not null)
            activeBucketId = created.Id;
        ClearStatus();
        Refill();
    }

    async Task RenameActiveBucketAsync()
    {
        var current = store.GetBucket(activeBucketId);
        if (current is null) return;
        string? name = await PromptTextAsync(
            Loc.T("Rename Shortlist", "Đổi tên danh sách"),
            Loc.T("Enter a new name for this shortlist:", "Nhập tên mới cho danh sách này:"),
            current.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        RunStoreMutation(() => store.RenameBucket(activeBucketId, name));
        ClearStatus();
        Refill();
    }

    async Task DeleteActiveBucketAsync()
    {
        if (store.ListBuckets().Count <= 1 || string.Equals(activeBucketId, ShortlistStore.DefaultBucketId, StringComparison.Ordinal))
            return;
        var current = store.GetBucket(activeBucketId);
        if (current is null) return;

        if (current.Entries.Count > 0)
        {
            bool confirmed = await ConfirmAsync(
                Loc.T("Delete Shortlist", "Xóa danh sách"),
                Loc.T($"Delete '{current.Name}' ({current.Entries.Count} players)?", $"Xóa '{current.Name}' ({current.Entries.Count} cầu thủ)?"));
            if (!confirmed) return;
        }

        bool deleted = false;
        RunStoreMutation(() => deleted = store.DeleteBucket(activeBucketId));
        if (!deleted)
            ShowStatus(Loc.T("The default Starred shortlist cannot be deleted.", "Không thể xóa danh sách Yêu thích mặc định."), isError: true);
        else
            ClearStatus();
        Refill();
    }

    async Task<string?> PromptTextAsync(string title, string prompt, string initialValue)
    {
        var input = new TextBox { Text = initialValue, MinWidth = 300 };
        var ok = new Button { Content = Loc.S("OK"), Classes = { "accent" }, MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Loc.S("Cancel"), MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };

        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = UiKit.WindowBg,
        };

        ok.Click += (_, _) => dialog.Close(input.Text);
        cancel.Click += (_, _) => dialog.Close(null);
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { dialog.Close(input.Text); e.Handled = true; }
            else if (e.Key == Key.Escape) { dialog.Close(null); e.Handled = true; }
        };

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = prompt, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap },
                input,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, ok },
                },
            },
        };
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return await dialog.ShowDialog<string?>(this);
    }

    async Task<bool> ConfirmAsync(string title, string message)
    {
        var yes = new Button { Content = Loc.T("Delete", "Xóa"), Classes = { "accent" }, MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
        var no = new Button { Content = Loc.S("Cancel"), MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = UiKit.WindowBg,
        };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = message, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { no, yes },
                },
            },
        };
        return await dialog.ShowDialog<bool?>(this) == true;
    }
}
