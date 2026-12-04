using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>The always-visible filter row above the player list. It edits the same active filters as the advanced dialog.</summary>
public sealed partial class MainWindow
{
    sealed record ShortlistOption(string? Id, string Label)
    {
        public override string ToString() => Label;
    }

    readonly AutoCompleteBox quickNation = new() { Watermark = Loc.T("All", "Tất cả"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 150, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
    readonly AutoCompleteBox quickClub = new() { Watermark = Loc.T("All", "Tất cả"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 170, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
    readonly ComboBox quickPosition = new() { MinWidth = 160, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
    readonly ComboBox quickShortlist = new() { MinWidth = 155, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
    readonly NumericUpDown quickMinAge = Bound("From", "Từ", 14, 50), quickMaxAge = Bound("To", "Đến", 14, 50);
    readonly NumericUpDown quickMinCa = Bound("From", "Từ", 1, 200), quickMaxCa = Bound("To", "Đến", 1, 200);
    readonly NumericUpDown quickMinPa = Bound("From", "Từ", 1, 200), quickMaxPa = Bound("To", "Đến", 1, 200);
    bool syncingQuick;
    IReadOnlyList<object>? quickNamesSource;
    CancellationTokenSource? quickRangeDebounceCts;
    int quickRangeVersion;

    static NumericUpDown Bound(string en, string vi, int min, int max)
    {
        var box = new NumericUpDown
        {
            Minimum = min, Maximum = max, Value = null, ShowButtonSpinner = false, Width = 58, Increment = 1,
            Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody,
            FormatString = "0", HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        return Loc.Bind(box, () => box.Watermark = Loc.T(en, vi));
    }

    void CancelQuickRangeDebounce()
    {
        quickRangeVersion++;
        var cts = Interlocked.Exchange(ref quickRangeDebounceCts, null);
        if (cts is null) return;
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    async void ScheduleQuickRangeFilter(Action apply)
    {
        CancelQuickRangeDebounce();
        int version = quickRangeVersion;
        var cts = new CancellationTokenSource();
        quickRangeDebounceCts = cts;
        var token = cts.Token;
        try
        {
            await Task.Delay(150, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (version != quickRangeVersion || syncingQuick) return;
                apply();
            });
        }
        catch (OperationCanceledException) { }
        finally
        {
            Interlocked.CompareExchange(ref quickRangeDebounceCts, null, cts);
            cts.Dispose();
        }
    }

    Control BuildQuickFilterRow(out Button advanced, out Button reset)
    {
        foreach (var box in new[] { quickNation, quickClub })
        {
            box.Background = UiKit.SurfaceInput;
            box.BorderBrush = UiKit.BorderControl;
            Loc.Bind(box, () => box.Watermark = Loc.T("All", "Tất cả"));
        }
        quickPosition.ItemsSource = new object[] { Loc.T("All positions", "Tất cả vị trí") }.Concat(Enum.GetValues<PlayerPosition>().Cast<object>()).ToArray();
        quickPosition.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<object>((v, _) => new TextBlock { Text = v is PlayerPosition p ? WonderkidRoleGuide.PositionName(p) : v?.ToString() ?? "" });
        quickPosition.SelectedIndex = 0;

        void Changed() { if (syncingQuick) return; activePresetName = null; RefreshQuickPresetCombo(); RenderAttrChips(); Filter(); }
        void Names()
        {
            // Names come from the loaded rows, refreshed whenever the active player list reference changes.
            if (ReferenceEquals(quickNamesSource, rows)) return;
            quickNamesSource = rows;
            var players = rows.OfType<PlayerRecord>().ToArray();
            quickNation.ItemsSource = players.Select(p => p.NationalityName).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            quickClub.ItemsSource = players.Select(p => p.ClubName).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        void Text(AutoCompleteBox box, Func<string?> get, Action<string?> set)
        {
            box.GotFocus += (_, _) => Names();
            void Commit()
            {
                if (syncingQuick) return;
                string? value = string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();
                if (string.Equals(value, get(), StringComparison.Ordinal)) return;
                set(value);
                Changed();
            }
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is not null) Commit(); };
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape)
                {
                    bool had = !string.IsNullOrEmpty(box.Text) || box.SelectedItem is not null;
                    box.Text = "";
                    box.SelectedItem = null;
                    if (had) { set(null); Changed(); }
                    e.Handled = true;
                }
            };
        }
        Text(quickNation, () => activeNationality, v => activeNationality = v);
        Text(quickClub, () => activeClub, v => activeClub = v);
        quickPosition.SelectionChanged += (_, _) =>
        {
            if (syncingQuick || quickPosition.SelectedIndex < 0) return;
            activePositions.Clear(); activePositionThresholds.Clear(); activePositionRanges.Clear();
            if (quickPosition.SelectedItem is PlayerPosition p) activePositions.Add(p);
            Changed();
        };
        RefreshQuickShortlists();
        quickShortlist.SelectionChanged += (_, _) =>
        {
            if (syncingQuick) return;
            activeShortlistId = (quickShortlist.SelectedItem as ShortlistOption)?.Id;
            Changed();
        };
        void Range(NumericUpDown box, Action<int?> set) => box.ValueChanged += (_, e) =>
        {
            if (syncingQuick) return;
            set(e.NewValue is { } v ? (int)v : null);
            ScheduleQuickRangeFilter(Changed);
        };
        Range(quickMinAge, v => activeMinAge = v); Range(quickMaxAge, v => activeMaxAge = v);
        Range(quickMinCa, v => activeMinCa = v); Range(quickMaxCa, v => activeMaxCa = v);
        Range(quickMinPa, v => activeMinPa = v); Range(quickMaxPa, v => activeMaxPa = v);

        static Control Field(Func<string> label, Control input)
        {
            var tb = new TextBlock { FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted };
            Loc.Bind(tb, () => tb.Text = label());
            return new StackPanel { Spacing = UiTokens.SpaceXs, Children = { tb, input } };
        }
        static Control Pair(Func<string> label, NumericUpDown from, NumericUpDown to) => Field(label, new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceXs, Children = {
            from, new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextMuted }, to } });
        var advBtn = new Button { Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
        Loc.Bind(advBtn, () =>
        {
            advBtn.Content = Loc.T("Advanced filter…", "Lọc nâng cao…");
            ToolTip.SetTip(advBtn, Loc.T("Attributes, contract, preferred moves, relationships… and saved filter presets", "Chỉ số, hợp đồng, thói quen, quan hệ… và lưu bộ lọc mẫu"));
        });
        advBtn.Click += (_, _) => _ = OpenAttributeFilterDialogAsync();
        advanced = advBtn;
        var rstBtn = new Button { Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontBody };
        Loc.Bind(rstBtn, () =>
        {
            rstBtn.Content = Loc.T("Reset", "Đặt lại");
            ToolTip.SetTip(rstBtn, Loc.T("Clear search and all filters", "Xóa ô tìm kiếm và mọi bộ lọc"));
        });
        rstBtn.Click += (_, _) => resetFiltersButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        reset = rstBtn;
        var wrap = new WrapPanel { ItemSpacing = UiTokens.SpaceMd, LineSpacing = UiTokens.SpaceSm, Children = {
            Field(() => Loc.T("Nationality", "Quốc tịch"), quickNation), Field(() => Loc.S("Club"), quickClub), Field(() => Loc.T("Position", "Vị trí"), quickPosition),
            Field(() => Loc.T("Shortlist", "Danh sách"), quickShortlist),
            Pair(() => Loc.T("Age", "Tuổi"), quickMinAge, quickMaxAge), Pair(() => "CA", quickMinCa, quickMaxCa), Pair(() => "PA", quickMinPa, quickMaxPa) } };
        void OnShortlistsChanged() => Dispatcher.UIThread.Post(() =>
        {
            bool wasFiltering = activeShortlistId is not null;
            RefreshQuickShortlists();
            if (wasFiltering && !suppressFilterEvents) { RenderAttrChips(); Filter(); }
        });
        wrap.AttachedToVisualTree += (_, _) =>
        {
            ShortlistStore.Shared.Changed -= OnShortlistsChanged;
            ShortlistStore.Shared.Changed += OnShortlistsChanged;
            bool hadFilter = activeShortlistId is not null;
            RefreshQuickShortlists();
            if (hadFilter && activeShortlistId is null && !suppressFilterEvents) { RenderAttrChips(); Filter(); }
        };
        wrap.DetachedFromVisualTree += (_, _) =>
        {
            ShortlistStore.Shared.Changed -= OnShortlistsChanged;
            CancelQuickRangeDebounce();
        };
        return wrap;
    }

    void RefreshQuickFilterLocalization()
    {
        bool prev = syncingQuick;
        syncingQuick = true;
        try
        {
            int posIdx = quickPosition.SelectedIndex;
            quickPosition.ItemsSource = new object[] { Loc.T("All positions", "Tất cả vị trí") }.Concat(Enum.GetValues<PlayerPosition>().Cast<object>()).ToArray();
            quickPosition.SelectedIndex = posIdx;
            quickPosition.PlaceholderText = posIdx < 0 ? Loc.T("Multiple conditions", "Nhiều điều kiện") : null;
        }
        finally { syncingQuick = prev; }
        RefreshQuickShortlists();
    }

    void RefreshQuickShortlists()
    {
        bool prev = syncingQuick;
        syncingQuick = true;
        try
        {
            var options = new List<ShortlistOption> { new(null, Loc.T("All shortlists", "Mọi danh sách")) };
            foreach (var bucket in ShortlistStore.Shared.ListBuckets())
                options.Add(new(bucket.Id, $"{Loc.S(bucket.Name)} ({bucket.Entries.Count})"));
            quickShortlist.ItemsSource = options;
            var match = activeShortlistId is null ? options[0] : options.FirstOrDefault(o => o.Id == activeShortlistId);
            if (match is null)
            {
                activeShortlistId = null;
                match = options[0];
            }
            quickShortlist.SelectedItem = match;
        }
        finally { syncingQuick = prev; }
    }

    /// <summary>Shows the active filters in the row after a preset, the advanced dialog, a chip removal or Reset changed them.</summary>
    void SyncQuickFilters()
    {
        CancelQuickRangeDebounce();
        syncingQuick = true;
        try
        {
            // A box being typed in keeps its text; it commits on Enter, a pick or leaving the box.
            if (!quickNation.IsKeyboardFocusWithin && !string.Equals(quickNation.Text?.Trim() ?? "", activeNationality ?? "", StringComparison.Ordinal)) quickNation.Text = activeNationality ?? "";
            if (!quickClub.IsKeyboardFocusWithin && !string.Equals(quickClub.Text?.Trim() ?? "", activeClub ?? "", StringComparison.Ordinal)) quickClub.Text = activeClub ?? "";
            bool simplePosition = activePositionThresholds.Count == 0 && activePositionRanges.Count == 0;
            quickPosition.SelectedIndex = !simplePosition || activePositions.Count > 1 ? -1 : activePositions.Count == 1 ? 1 + (int)activePositions[0] : 0;
            quickPosition.PlaceholderText = quickPosition.SelectedIndex < 0 ? Loc.T("Multiple conditions", "Nhiều điều kiện") : null;
            if (quickShortlist.ItemsSource is IEnumerable<ShortlistOption> slOptions)
                quickShortlist.SelectedItem = slOptions.FirstOrDefault(o => o.Id == activeShortlistId) ?? slOptions.FirstOrDefault();
            static void Set(NumericUpDown box, int? value) { if (box.Value != value) box.Value = value; }
            Set(quickMinAge, activeMinAge); Set(quickMaxAge, activeMaxAge);
            Set(quickMinCa, activeMinCa); Set(quickMaxCa, activeMaxCa);
            Set(quickMinPa, activeMinPa); Set(quickMaxPa, activeMaxPa);
        }
        finally { syncingQuick = false; }
    }

    internal string? ActiveShortlistIdForTest => activeShortlistId;
    internal void SetShortlistFilterForTest(string? id) { activeShortlistId = id; RefreshQuickShortlists(); }
    internal ComboBox QuickPresetComboForTest => quickPresetCombo;
}
