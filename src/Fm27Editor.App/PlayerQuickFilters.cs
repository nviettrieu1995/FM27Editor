using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>The always-visible filter row above the player list. It edits the same active filters as the advanced dialog.</summary>
public sealed partial class MainWindow
{
    readonly AutoCompleteBox quickNation = new() { Watermark = Loc.T("All", "Tất cả"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 150 };
    readonly AutoCompleteBox quickClub = new() { Watermark = Loc.T("All", "Tất cả"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 170 };
    readonly ComboBox quickPosition = new() { MinWidth = 160 };
    readonly NumericUpDown quickMinAge = Bound(Loc.T("From", "Từ"), 14, 50), quickMaxAge = Bound(Loc.T("To", "Đến"), 14, 50);
    readonly NumericUpDown quickMinCa = Bound(Loc.T("From", "Từ"), 1, 200), quickMaxCa = Bound(Loc.T("To", "Đến"), 1, 200);
    readonly NumericUpDown quickMinPa = Bound(Loc.T("From", "Từ"), 1, 200), quickMaxPa = Bound(Loc.T("To", "Đến"), 1, 200);
    bool syncingQuick;
    int quickNamesFor = -1;

    static NumericUpDown Bound(string hint, int min, int max) => new()
    {
        Minimum = min, Maximum = max, Value = null, Watermark = hint, ShowButtonSpinner = false, Width = 58, Increment = 1,
        FormatString = "0", HorizontalContentAlignment = HorizontalAlignment.Center,
    };

    Control BuildQuickFilterRow(out Button advanced, out Button reset)
    {
        foreach (var box in new[] { quickNation, quickClub }) { box.Background = UiKit.SurfaceInput; box.BorderBrush = UiKit.BorderControl; }
        quickPosition.ItemsSource = new object[] { Loc.T("All positions", "Tất cả vị trí") }.Concat(Enum.GetValues<PlayerPosition>().Cast<object>()).ToArray();
        quickPosition.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<object>((v, _) => new TextBlock { Text = v is PlayerPosition p ? WonderkidRoleGuide.PositionName(p) : v?.ToString() ?? "" });
        quickPosition.SelectedIndex = 0;

        void Changed() { if (syncingQuick) return; activePresetName = null; RefreshQuickPresetCombo(); RenderAttrChips(); Filter(); }
        void Names()
        {
            // Names come from the loaded rows, refreshed when a different save is loaded.
            if (quickNamesFor == rows.Count) return; quickNamesFor = rows.Count;
            var players = rows.OfType<PlayerRecord>().ToArray();
            quickNation.ItemsSource = players.Select(p => p.NationalityName).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            quickClub.ItemsSource = players.Select(p => p.ClubName).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        void Text(AutoCompleteBox box, Action<string?> set)
        {
            box.GotFocus += (_, _) => Names();
            void Commit() { if (syncingQuick) return; string? value = string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim(); set(value); Changed(); }
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is not null) Commit(); };
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Commit(); };
        }
        Text(quickNation, v => activeNationality = v);
        Text(quickClub, v => activeClub = v);
        quickPosition.SelectionChanged += (_, _) =>
        {
            if (syncingQuick || quickPosition.SelectedIndex < 0) return;
            activePositions.Clear(); activePositionThresholds.Clear(); activePositionRanges.Clear();
            if (quickPosition.SelectedItem is PlayerPosition p) activePositions.Add(p);
            Changed();
        };
        void Range(NumericUpDown box, Action<int?> set) => box.ValueChanged += (_, e) => { if (!syncingQuick) { set(e.NewValue is { } v ? (int)v : null); Changed(); } };
        Range(quickMinAge, v => activeMinAge = v); Range(quickMaxAge, v => activeMaxAge = v);
        Range(quickMinCa, v => activeMinCa = v); Range(quickMaxCa, v => activeMaxCa = v);
        Range(quickMinPa, v => activeMinPa = v); Range(quickMaxPa, v => activeMaxPa = v);

        Control Field(string label, Control input) => new StackPanel { Spacing = 3, Children = { new TextBlock { Text = label, FontSize = 11.5, Foreground = UiKit.TextMuted }, input } };
        Control Pair(string label, NumericUpDown from, NumericUpDown to) => Field(label, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = {
            from, new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextMuted }, to } });
        advanced = new Button { Content = Loc.T("Advanced filter…", "Lọc nâng cao…") };
        ToolTip.SetTip(advanced, Loc.T("Attributes, contract, preferred moves, relationships… and saved filter presets", "Chỉ số, hợp đồng, thói quen, quan hệ… và lưu bộ lọc mẫu"));
        advanced.Click += (_, _) => _ = OpenAttributeFilterDialogAsync();
        reset = new Button { Content = Loc.T("Reset", "Đặt lại") };
        ToolTip.SetTip(reset, Loc.T("Clear search and all filters", "Xóa ô tìm kiếm và mọi bộ lọc"));
        reset.Click += (_, _) => resetFiltersButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        return new WrapPanel { ItemSpacing = 12, LineSpacing = 8, Children = {
            Field(Loc.T("Nationality", "Quốc tịch"), quickNation), Field(Loc.S("Club"), quickClub), Field(Loc.T("Position", "Vị trí"), quickPosition),
            Pair(Loc.T("Age", "Tuổi"), quickMinAge, quickMaxAge), Pair("CA", quickMinCa, quickMaxCa), Pair("PA", quickMinPa, quickMaxPa) } };
    }

    /// <summary>Shows the active filters in the row after a preset, the advanced dialog, a chip removal or Reset changed them.</summary>
    void SyncQuickFilters()
    {
        syncingQuick = true;
        try
        {
            // A box being typed in keeps its text; it commits on Enter, a pick or leaving the box.
            if (!quickNation.IsKeyboardFocusWithin && !string.Equals(quickNation.Text?.Trim() ?? "", activeNationality ?? "", StringComparison.Ordinal)) quickNation.Text = activeNationality ?? "";
            if (!quickClub.IsKeyboardFocusWithin && !string.Equals(quickClub.Text?.Trim() ?? "", activeClub ?? "", StringComparison.Ordinal)) quickClub.Text = activeClub ?? "";
            bool simplePosition = activePositionThresholds.Count == 0 && activePositionRanges.Count == 0;
            quickPosition.SelectedIndex = !simplePosition || activePositions.Count > 1 ? -1 : activePositions.Count == 1 ? 1 + (int)activePositions[0] : 0;
            quickPosition.PlaceholderText = quickPosition.SelectedIndex < 0 ? Loc.T("Multiple conditions", "Nhiều điều kiện") : null;
            static void Set(NumericUpDown box, int? value) { if (box.Value != value) box.Value = value; }
            Set(quickMinAge, activeMinAge); Set(quickMaxAge, activeMaxAge);
            Set(quickMinCa, activeMinCa); Set(quickMaxCa, activeMaxCa);
            Set(quickMinPa, activeMinPa); Set(quickMaxPa, activeMaxPa);
        }
        finally { syncingQuick = false; }
    }
}
