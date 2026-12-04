using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Memory;

namespace Fm27Editor.App;

/// <summary>
/// Edit History: every change the editor wrote, grouped by the thing it changed (a club, a player, a nation, a competition,
/// an award...) and, inside that, by save or preset. Each entry and each save can be undone while the game still holds the
/// value the editor wrote.
/// </summary>
public sealed class EditHistoryWindow : Window
{
    const int MaxEntriesShown = 150;

    readonly ChangeJournal journal;
    readonly IEditService edits;
    readonly IProcessMemory memory;
    readonly Action<string> onStatus;
    readonly Action onUndone;
    readonly Func<string, string, bool>? onOpenEntity;
    readonly TextBox search = new() { Watermark = Loc.S("Search changes"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly StackPanel list = new() { Spacing = 8 };
    readonly TextBlock message = new() { Foreground = UiKit.Brush("#94A3B8"), VerticalAlignment = VerticalAlignment.Center };
    readonly HashSet<string> collapsed = [];
    readonly CheckBox pendingOnlyBox = new() { Content = Loc.T("Pending only", "Chưa hoàn tác"), VerticalAlignment = VerticalAlignment.Center };
    string selectedKindFilter = "All";

    public EditHistoryWindow(ChangeJournal journal, IProcessMemory memory, Action<string> onStatus, Action onUndone, IEditService edits,
        Func<string, string, bool>? onOpenEntity = null)
    {
        this.journal = journal;
        this.edits = edits;
        this.memory = memory;
        this.onStatus = onStatus;
        this.onUndone = onUndone;
        this.onOpenEntity = onOpenEntity;
        Title = Loc.S("Edit History");
        Width = 820;
        Height = 640;
        MinWidth = 560;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var clear = new Button { Content = Loc.S("Clear history") };
        clear.Click += (_, _) => journal.Clear();
        var exportBtn = new Button { Content = Loc.T("Export…", "Xuất…"), Margin = new Thickness(0, 0, 8, 0) };
        exportBtn.Click += async (_, _) => await ExportHistoryAsync();
        var undoEverything = new Button { Content = Loc.S("Undo all"), Margin = new Thickness(0, 0, 8, 0) };
        undoEverything.Click += async (_, _) =>
        {
            try
            {
                int pending = journal.Groups.Sum(g => g.Entries.Count(e => !e.Undone));
                if (pending == 0) { Report(Loc.S("Nothing to undo")); return; }
                if (!await ConfirmAsync(Loc.F("Undo all {0:N0} change(s) in the history?", pending))) return;
                int restored = 0, refused = 0;
                foreach (var group in journal.Groups.OrderByDescending(g => g.Time))
                {
                    var (ok, errors) = UndoGroup(group);
                    restored += ok; refused += errors.Count;
                }
                Report(refused > 0
                    ? Loc.F("Undo all: {0:N0} restored, {1:N0} refused (the game changed them since)", restored, refused)
                    : Loc.F("Undo all: {0:N0} restored", restored));
                if (restored > 0) onUndone();
            }
            catch (Exception ex) { Report(UserMessage.For(ex)); }
        };
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(exportBtn, Dock.Right);
        DockPanel.SetDock(undoEverything, Dock.Right);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true, Children = { clear, exportBtn, undoEverything, search } };
        search.Margin = new Thickness(0, 0, 8, 0);

        var pillKeys = new[] { ("All", Loc.T("All", "Tất cả")), ("Player", Loc.S("Player")), ("Club", Loc.S("Club")), ("Staff", Loc.S("Staff")), ("Other", Loc.T("Other", "Khác")) };
        var pillButtons = new List<(string Key, Button Button)>();
        void StylePills()
        {
            foreach (var (k, b) in pillButtons)
            {
                bool active = k == selectedKindFilter;
                b.Background = active ? UiKit.Accent : UiKit.Brush("#181C29");
                b.Foreground = active ? Brushes.White : UiKit.Brush("#CBD5E1");
            }
        }
        var pillsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (k, label) in pillKeys)
        {
            var captured = k;
            var btn = new Button
            {
                Content = label,
                FontSize = 12,
                Padding = new Thickness(10, 2),
                MinHeight = 24,
                Height = 24,
                CornerRadius = new CornerRadius(3),
            };
            btn.Click += (_, _) => { selectedKindFilter = captured; StylePills(); Rebuild(); };
            pillButtons.Add((k, btn));
            pillsPanel.Children.Add(btn);
        }
        StylePills();
        pendingOnlyBox.IsCheckedChanged += (_, _) => Rebuild();
        var filterRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = false };
        DockPanel.SetDock(pillsPanel, Dock.Left);
        DockPanel.SetDock(pendingOnlyBox, Dock.Right);
        filterRow.Children.Add(pillsPanel);
        filterRow.Children.Add(pendingOnlyBox);

        var headerArea = new StackPanel { Children = { top, filterRow } };

        var close = new Button { Content = Loc.S("Close"), Classes = { "accent" } };
        close.Click += (_, _) => Close();
        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(message);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(headerArea, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(headerArea);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Content = root;

        search.TextChanged += (_, _) => Rebuild();
        void OnChanged() => Dispatcher.UIThread.Post(Rebuild);
        journal.Changed += OnChanged;
        Closed += (_, _) => journal.Changed -= OnChanged;
        Rebuild();
    }

    static bool MatchesKindFilter(string kind, string filterKey) => filterKey switch
    {
        "All" => true,
        "Player" => kind.Equals("Player", StringComparison.OrdinalIgnoreCase) || kind.Equals("Players", StringComparison.OrdinalIgnoreCase),
        "Club" => kind.Equals("Club", StringComparison.OrdinalIgnoreCase) || kind.Equals("Clubs", StringComparison.OrdinalIgnoreCase),
        "Staff" => kind.Equals("Staff", StringComparison.OrdinalIgnoreCase),
        _ => !(kind.Equals("Player", StringComparison.OrdinalIgnoreCase)
            || kind.Equals("Players", StringComparison.OrdinalIgnoreCase)
            || kind.Equals("Club", StringComparison.OrdinalIgnoreCase)
            || kind.Equals("Clubs", StringComparison.OrdinalIgnoreCase)
            || kind.Equals("Staff", StringComparison.OrdinalIgnoreCase)),
    };

    static string Time(DateTimeOffset t) => t.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    static bool MatchesGroupHeader(ChangeGroup g, string q) =>
        g.Kind.Contains(q, StringComparison.OrdinalIgnoreCase) || Loc.S(g.Kind).Contains(q, StringComparison.OrdinalIgnoreCase)
        || g.Entity.Contains(q, StringComparison.OrdinalIgnoreCase)
        || g.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || Loc.S(g.Title).Contains(q, StringComparison.OrdinalIgnoreCase);

    static bool MatchesEntry(ChangeGroup g, ChangeEntry e, string q, bool pendingOnly) =>
        (!pendingOnly || !e.Undone)
        && (q.Length == 0 || MatchesGroupHeader(g, q)
            || e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || Loc.S(e.Name).Contains(q, StringComparison.OrdinalIgnoreCase));

    internal List<ChangeGroup> FilteredGroups(string q, bool pendingOnly) =>
        journal.Groups
            .Where(g => MatchesKindFilter(g.Kind, selectedKindFilter))
            .Where(g => !pendingOnly || g.Entries.Any(e => !e.Undone))
            .Where(g => q.Length == 0 || MatchesGroupHeader(g, q) || g.Entries.Any(e => (!pendingOnly || !e.Undone) && (e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || Loc.S(e.Name).Contains(q, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(g => g.Time)
            .ToList();

    void Rebuild()
    {
        list.Children.Clear();
        string q = search.Text?.Trim() ?? "";
        bool pendingOnly = pendingOnlyBox.IsChecked == true;
        bool Matches(ChangeGroup g, ChangeEntry? e = null) => e is null
            ? q.Length == 0 || MatchesGroupHeader(g, q) || g.Entries.Any(x => (!pendingOnly || !x.Undone) && (x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || Loc.S(x.Name).Contains(q, StringComparison.OrdinalIgnoreCase)))
            : MatchesEntry(g, e, q, pendingOnly);

        var groups = FilteredGroups(q, pendingOnly);
        int visibleEntryCount = groups.Sum(g => g.Entries.Count(e => MatchesEntry(g, e, q, pendingOnly)));
        message.Text = groups.Count == 0 ? "" : Loc.F("{0:N0} change(s) in {1} save(s)", visibleEntryCount, groups.Count);
        foreach (var entity in groups.GroupBy(g => (g.Kind, g.Entity)).OrderByDescending(e => e.Max(g => g.Time)))
            list.Children.Add(EntityBlock(entity.Key.Kind, entity.Key.Entity, entity.ToList(), q, pendingOnly, Matches));
    }

    async Task ExportHistoryAsync()
    {
        try
        {
            string q = search.Text?.Trim() ?? "";
            bool pendingOnly = pendingOnlyBox.IsChecked == true;
            var groups = FilteredGroups(q, pendingOnly);
            if (groups.Count == 0) { Report(Loc.T("Nothing to export", "Không có mục nào để xuất")); return; }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.T("Export Edit History", "Xuất lịch sử chỉnh sửa"),
                SuggestedFileName = $"fm27-edits-{DateTime.Now:yyyyMMdd-HHmm}.md",
                DefaultExtension = "md",
                FileTypeChoices =
                [
                    new FilePickerFileType("Markdown") { Patterns = ["*.md"] },
                    new FilePickerFileType("CSV") { Patterns = ["*.csv"] },
                ],
            });
            if (file is null) return;
            bool csv = file.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
            string content = FormatExport(groups, csv, pendingOnly, q);
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            await writer.WriteAsync(content);
            Report(Loc.T($"Exported {groups.Count} group(s)", $"Đã xuất {groups.Count} nhóm chỉnh sửa"));
        }
        catch (Exception ex) { Report(UserMessage.For(ex)); }
    }

    internal static string FormatExport(IEnumerable<ChangeGroup> groups, bool csv, bool pendingOnly = false, string? query = null)
    {
        string q = query?.Trim() ?? "";
        var sb = new StringBuilder();
        if (csv)
        {
            static string CsvEscape(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
            sb.AppendLine("Time,Kind,Entity,Title,Field,Before,After,Undone");
            foreach (var g in groups)
            {
                foreach (var e in g.Entries)
                {
                    if (!MatchesEntry(g, e, q, pendingOnly)) continue;
                    sb.AppendLine(string.Join(",",
                        CsvEscape(g.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
                        CsvEscape(g.Kind),
                        CsvEscape(g.Entity),
                        CsvEscape(g.Title),
                        CsvEscape(e.Name),
                        CsvEscape(e.BeforeText),
                        CsvEscape(e.AfterText),
                        e.Undone ? "true" : "false"));
                }
            }
            return sb.ToString();
        }

        sb.AppendLine("# FM27 Editor — Session Edit Changelog");
        sb.AppendLine();
        foreach (var entity in groups.GroupBy(g => (g.Kind, g.Entity)))
        {
            var entityGroups = new List<(ChangeGroup Group, ChangeEntry[] Entries)>();
            foreach (var g in entity)
            {
                var entries = g.Entries.Where(e => MatchesEntry(g, e, q, pendingOnly)).ToArray();
                if (entries.Length > 0) entityGroups.Add((g, entries));
            }
            if (entityGroups.Count == 0) continue;
            sb.AppendLine($"## [{entity.Key.Kind}] {entity.Key.Entity}");
            foreach (var (g, entries) in entityGroups)
            {
                sb.AppendLine($"- **{g.Time.ToLocalTime():HH:mm}** · {g.Title} ({entries.Length})");
                foreach (var e in entries)
                {
                    string status = e.Undone ? " *(undone)*" : "";
                    sb.AppendLine($"  - `{e.Name}`: {e.BeforeText} -> {e.AfterText}{status}");
                }
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    Control EntityBlock(string kind, string entity, List<ChangeGroup> groups, string q, bool pendingOnly, Func<ChangeGroup, ChangeEntry?, bool> matches)
    {
        string key = kind + "\u0001" + entity;
        var body = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0), IsVisible = !collapsed.Contains(key) };
        foreach (var group in groups) body.Children.Add(GroupBlock(group, q, pendingOnly, matches));

        var toggle = new Button
        {
            Content = $"{(body.IsVisible ? "⌄" : "›")}  {Loc.S(entity)}",
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 2),
        };
        toggle.Click += (_, _) => { if (!collapsed.Remove(key)) collapsed.Add(key); Rebuild(); };
        int entryCount = groups.Sum(g => g.Entries.Count(e => MatchesEntry(g, e, q, pendingOnly)));
        var badge = new TextBlock
        {
            Text = Loc.F("{0} · {1:N0} change(s)", Loc.S(kind), entryCount),
            Foreground = UiKit.Brush("#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        var header = new DockPanel { LastChildFill = false };
        var leftHeader = new StackPanel { Orientation = Orientation.Horizontal, Children = { toggle, badge } };
        DockPanel.SetDock(leftHeader, Dock.Left);
        header.Children.Add(leftHeader);
        if (onOpenEntity is not null && kind is "Player" or "Club" or "Staff")
        {
            var openBtn = new Button
            {
                Content = Loc.T("Open", "Mở"),
                FontSize = 11.5,
                Padding = new Thickness(8, 1),
                MinHeight = 22,
                Height = 22,
                VerticalAlignment = VerticalAlignment.Center,
            };
            openBtn.Click += (_, _) =>
            {
                if (!onOpenEntity(kind, entity))
                    Report(Loc.T($"Could not locate {entity}", $"Không tìm thấy {entity}"));
            };
            DockPanel.SetDock(openBtn, Dock.Right);
            header.Children.Add(openBtn);
        }
        return new Border
        {
            Background = UiKit.SurfaceAlt,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = new StackPanel { Children = { header, body } },
        };
    }

    Control GroupBlock(ChangeGroup group, string q, bool pendingOnly, Func<ChangeGroup, ChangeEntry?, bool> matches)
    {
        var undoAll = new Button { Content = group.FullyUndone ? Loc.S("Undone") : Loc.S("Undo all"), IsEnabled = !group.FullyUndone };
        undoAll.Click += (_, _) =>
        {
            var (restored, errors) = UndoGroup(group);
            string groupTitle = Loc.S(group.Title);
            string groupEntity = Loc.S(group.Entity);
            Report(errors.Count > 0
                ? Loc.F("Undo {0} ({1}): {2} restored, {3} refused ({4})", groupTitle, groupEntity, restored, errors.Count, errors[0])
                : Loc.F("Undo {0} ({1}): {2} restored", groupTitle, groupEntity, restored));
            if (restored > 0) onUndone();
        };
        var title = new TextBlock
        {
            Text = $"{Time(group.Time)}  ·  {Loc.S(group.Entity)}  ·  {Loc.S(group.Title)}  ·  {group.Entries.Count:N0}",
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = true };
        DockPanel.SetDock(undoAll, Dock.Right);
        head.Children.Add(undoAll);
        head.Children.Add(title);

        var rows = new StackPanel { Spacing = 3 };
        var shown = group.Entries.Where(e => (!pendingOnly || !e.Undone) && (matches(group, e) || q.Length == 0 || group.Entity.Contains(q, StringComparison.OrdinalIgnoreCase)
            || group.Kind.Contains(q, StringComparison.OrdinalIgnoreCase) || Loc.S(group.Kind).Contains(q, StringComparison.OrdinalIgnoreCase)
            || group.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || Loc.S(group.Title).Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var entry in shown.Take(MaxEntriesShown)) rows.Children.Add(EntryRow(entry));
        if (shown.Count > MaxEntriesShown)
            rows.Children.Add(new TextBlock { Text = Loc.F("… {0:N0} more; Undo all restores every one", shown.Count - MaxEntriesShown), Foreground = UiKit.Brush("#94A3B8") });

        return new Border
        {
            Background = UiKit.WindowBg,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = new StackPanel { Children = { head, rows } },
        };
    }

    (int Restored, List<string> Errors) UndoGroup(ChangeGroup group)
    {
        try
        {
            (int Restored, List<string> Errors) result = (0, []);
            edits.ExecuteUnrecorded(() => result = journal.Undo(group, memory));
            return result;
        }
        catch (Exception ex) { return (0, [UserMessage.For(ex)]); }
    }

    bool UndoEntry(ChangeEntry entry, out string? error)
    {
        string? reason = null;
        bool restored = false;
        try { edits.ExecuteUnrecorded(() => restored = journal.Undo(entry, memory, out reason)); }
        catch (Exception ex) { reason = UserMessage.For(ex); }
        error = reason;
        return restored;
    }

    Control EntryRow(ChangeEntry entry)
    {
        var undo = new Button { Content = entry.Undone ? Loc.S("Undone") : Loc.S("Undo"), IsEnabled = !entry.Undone, MinWidth = 64 };
        undo.Click += (_, _) =>
        {
            if (UndoEntry(entry, out var error)) { Report(Loc.F("Restored {0} to {1}", Loc.S(entry.Name), entry.BeforeText)); onUndone(); }
            else Report(Loc.F("Cannot undo {0}: {1}", Loc.S(entry.Name), error ?? ""));
        };
        var name = new TextBlock { Text = Loc.S(entry.Name), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var values = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = entry.BeforeText, Foreground = UiKit.Brush("#7E8BA3"), TextDecorations = TextDecorations.Strikethrough },
                new TextBlock { Text = "→", Foreground = UiKit.Brush("#7E8BA3") },
                new TextBlock { Text = entry.AfterText },
            },
        };
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(undo, Dock.Right);
        row.Children.Add(undo);
        row.Children.Add(new StackPanel { Children = { name, values } });
        return row;
    }

    async Task<bool> ConfirmAsync(string question)
    {
        var dialog = new Window
        {
            Title = Loc.S("Confirm"), Width = 360, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        var yes = new Button { Content = Loc.S("Yes"), MinWidth = 72, Classes = { "accent" } };
        var no = new Button { Content = Loc.S("No"), MinWidth = 72 };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 14,
            Children =
            {
                new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
            },
        };
        return await dialog.ShowDialog<bool>(this);
    }

    void Report(string text)
    {
        message.Text = text;
        onStatus(text);
    }
}
