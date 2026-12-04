using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>The player page's footer: draft state, then Undo (edit history), Reset (drop this player's drafts) and Apply (the one Save).</summary>
public sealed partial class MainWindow
{
    sealed record ActionBarParts(Avalonia.Controls.Shapes.Ellipse Dot, TextBlock Text, Button Reset, Button Apply);
    readonly Dictionary<(ulong Player, PlayerField Field), NumericUpDown> scalarInputs = [];
    int lastDraftCount;

    /// <summary>Stages a scalar and shows it in the condition page's input when that page is already built.</summary>
    void SetScalarDraft(PlayerRecord player, PlayerField field, long before, long value)
    {
        if (scalarInputs.TryGetValue((player.Address, field), out var input) && input.Value != value)
        {
            updating = true;
            try { input.Value = value; } finally { updating = false; }
        }
        StageScalarChange(player, field, before, value);
    }

    Control PlayerActionBar(PlayerRecord player, bool dirty)
    {
        var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
        var undo = new Button { Content = Loc.T("Undo…", "Hoàn tác…"), MinHeight = 34, Padding = new Thickness(16, 6), IsEnabled = backend.State.Status == ConnectionStatus.Connected };
        ToolTip.SetTip(undo, Loc.T("Open edit history to undo changes already written to the game. Use Reset for changes not applied yet.", "Mở lịch sử để hoàn tác những thay đổi đã ghi vào game. Thay đổi chưa áp dụng thì dùng Đặt lại."));
        undo.Click += async (_, _) =>
        {
            try { await ShowEditHistoryAsync(); }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        var reset = new Button { Content = Loc.T("Reset", "Đặt lại"), MinHeight = 34, Padding = new Thickness(16, 6) };
        ToolTip.SetTip(reset, Loc.T("Drop all unsaved changes for this player (asks first).", "Bỏ mọi thay đổi chưa lưu của cầu thủ này (có hỏi lại)."));
        reset.Click += async (_, _) =>
        {
            try
            {
                // Same choice as leaving a dirty tab: save, discard or keep editing.
                switch (await UnsavedDialog.Ask(this))
                {
                    case 0: SaveCurrentEntity(); break;
                    case 1: ResetPlayerDrafts(player); break;
                }
            }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        var apply = new Button { Content = Loc.T("Apply", "Áp dụng"), MinHeight = 34, Padding = new Thickness(20, 6), Classes = { "accent" } };
        ToolTip.SetTip(apply, Loc.T("Write the changes to the game (Ctrl+S).", "Ghi thay đổi vào game (Ctrl+S)."));
        apply.Click += (_, _) => SaveCurrentEntity();
        var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { dot, text } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { undo, reset, apply } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(state); Grid.SetColumn(buttons, 1); grid.Children.Add(buttons);
        var parts = new ActionBarParts(dot, text, reset, apply);
        ShowActionBar(parts, dirty);
        return new Border { Tag = parts, Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(14, 8), Child = grid };
    }

    /// <summary>Repaints the active player tab's footer.</summary>
    void RefreshActionBar(bool dirty)
    {
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is { Sticky.Content: Border { Tag: ActionBarParts parts } })
            ShowActionBar(parts, dirty);
    }

    void ShowActionBar(ActionBarParts parts, bool dirty)
    {
        parts.Text.Text = !dirty ? Loc.T("No unsaved changes", "Không có thay đổi chưa lưu") : lastDraftCount > 0 ? Loc.T($"Changes pending ({lastDraftCount})", $"Có thay đổi ({lastDraftCount})") : Loc.T("Unsaved changes", "Có thay đổi chưa lưu");
        parts.Dot.Fill = UiKit.Brush(dirty ? "#F59E0B" : "#4ADE80");
        parts.Reset.IsEnabled = parts.Apply.IsEnabled = dirty;
    }

    void ResetPlayerDrafts(PlayerRecord player)
    {
        if (playerTabs.FirstOrDefault(t => ReferenceEquals(t.Button, activeEntityButton)) is not { } tab) return;
        DropTabDrafts(tab, null);
        foreach (var key in contractDrafts.Where(c => c.Value.Player.Address == player.Address).Select(c => c.Key).ToArray()) contractDrafts.Remove(key);
        SetActiveTabDirty(false);
        RenderEditor();
        status.Text = Loc.T("Unsaved changes dropped.", "Đã bỏ các thay đổi chưa lưu.");
    }
}
