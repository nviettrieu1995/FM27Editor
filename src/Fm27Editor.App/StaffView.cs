using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

/// <summary>One grid row; columns bind to the plain properties.</summary>
public sealed record StaffRow(StaffRecord Staff, string Name, string Job, string Club, string Nation, int? Age, int CA, int PA)
{
    public string JobDisplay => Loc.S(Job);
    public string SearchName
    {
        get
        {
            if (searchNameSource != Name) { searchNameSource = Name; searchName = MainWindow.Fold(Name); }
            return searchName!;
        }
    }
    string? searchNameSource = Name, searchName = MainWindow.Fold(Name);
}

/// <summary>The panels of a staff member's tabs that still live in the window (contract box, career plans, relationships, languages, knowledge, formations, tendencies, move).</summary>
internal interface IStaffPanels
{
    Control Contract(StaffRecord staff);
    Control CareerPlans(StaffRecord staff);
    Control Relationships(StaffRecord staff);
    Control Languages(StaffRecord staff);
    Control Knowledge(StaffRecord staff);
    Control Formations(StaffRecord staff);
    Control Tendencies(StaffRecord staff);
    Control Move(StaffRecord staff);
    void MassEditStaff(IReadOnlyList<StaffRecord> staff) { }
}

/// <summary>Staff: the list with club and job filters, and a tab per member with attributes, contract, knowledge and the rest.</summary>
internal sealed partial class StaffScreen(IScreenHost host, IStaffPanels panels)
    : EntityScreen<StaffRecord, StaffRow, StaffDraft>(host, "staff", "Staff", "staff", "Search staff name or ID...")
{
    const string AllClubs = "All clubs", AllJobs = "All jobs";
    const string InterestedUnlockable = "unlock:All Players Interested", UnsackableUnlockable = "unlock:Become Unsackable";

    /// <summary>Freeze / Unfreeze, Contract actions, and Mass Edit for every staff member selected in the list.</summary>
    protected override IEnumerable<(string Label, Action<IReadOnlyList<StaffRecord>> Run)> ContextActions()
    {
        if (Host.Backend.SaveChanged) yield break;
        bool writable = Host.Backend.State.Status == ConnectionStatus.Connected && Host.Backend.Session.CanWrite;
        if (writable && Host.Backend.Freezer is { } freezer)
        {
            yield return ("Freeze", targets => Bulk("Freeze", targets, s => freezer.SetStaff(s, FrozenStaff.AllAttributes(s))));
            yield return ("Unfreeze", targets => BulkToggle("Unfreeze", targets, s =>
            {
                if (!freezer.Staff.Any(fs => fs.Id == s.Id)) return false;
                freezer.RemoveStaff(s.Id);
                return true;
            }));
        }
        if (writable)
        {
            yield return (Loc.T("Contract: Renew 4 Years", "Hợp đồng: Gia hạn 4 năm"), targets => BulkContract("Renew for 4 Years", targets, (sc, s, c) =>
            {
                var today = Host.Backend.GameDate ?? Host.Backend.Session.ReadGameDate() ?? throw new InvalidOperationException(Loc.S("No game date"));
                sc.Renew(s, c, 4, today);
            }));
            yield return (Loc.T("Contract: +1 Year", "Hợp đồng: +1 năm"), targets => BulkContract("+1 Year", targets, (sc, s, c) => sc.ShiftExpiry(s, c, 1)));
            yield return (Loc.T("Contract: −1 Year", "Hợp đồng: −1 năm"), targets => BulkContract("−1 Year", targets, (sc, s, c) => sc.ShiftExpiry(s, c, -1)));
            yield return (Loc.T("Contract: Make it Expire", "Hợp đồng: Làm hết hạn"), targets => BulkContract("Make it Expire", targets, (sc, s, c) =>
            {
                var today = Host.Backend.GameDate ?? Host.Backend.Session.ReadGameDate() ?? throw new InvalidOperationException(Loc.S("No game date"));
                sc.Expire(s, c, today);
            }));
        }
        yield return ("Mass Edit…", targets => panels.MassEditStaff(targets));
    }

    void Bulk(string label, IReadOnlyList<StaffRecord> targets, Action<StaffRecord> op)
        => BulkToggle(label, targets, s => { op(s); return true; });

    void BulkToggle(string label, IReadOnlyList<StaffRecord> targets, Func<StaffRecord, bool> op)
    {
        int changed = 0, unchanged = 0;
        var failed = new List<string>();
        using (Host.Backend.Edits.Group("Staff", Loc.S("Bulk Edit"), Loc.S(label)))
            foreach (var s in targets.DistinctBy(x => x.Address))
            {
                try
                {
                    bool did = false;
                    Host.Backend.Edits.Execute(() => did = op(s));
                    if (did) changed++;
                    else unchanged++;
                }
                catch (Exception ex) { failed.Add($"{s.DisplayName}: {UserMessage.For(ex)}"); }
            }
        Host.SetStatus(failed.Count > 0
            ? Loc.F("{0}: {1:N0} ok, {2:N0} failed ({3})", Loc.S(label), changed, failed.Count, string.Join("; ", failed.Take(3)))
            : changed == 0
                ? Loc.F("Nothing changed ({0:N0} checked)", unchanged)
                : Loc.F("{0}: applied to {1:N0} staff", Loc.S(label), changed));
    }

    void BulkContract(string label, IReadOnlyList<StaffRecord> targets, Action<StaffContractAccess, StaffRecord, Fm27Editor.Core.Players.OfferContract> op)
    {
        int done = 0;
        var failed = new List<string>();
        var sc = Host.Backend.Session.StaffContracts;
        using (Host.Backend.Edits.Group("Staff", Loc.S("Bulk Edit"), Loc.S(label)))
        {
            foreach (var s in targets.DistinctBy(x => x.Address))
            {
                try
                {
                    var contract = sc.Read(s) ?? throw new InvalidOperationException(Loc.S("No active contract"));
                    Host.Backend.Edits.Execute("Staff", s.DisplayName, Loc.S(label), () => op(sc, s, contract));
                    done++;
                }
                catch (Exception ex) { failed.Add($"{s.DisplayName}: {UserMessage.For(ex)}"); }
            }
        }
        if (done > 0 && IsDetailShown && Selected is { } current && targets.Any(t => t.Address == current.Address))
            ReloadOpen();
        Host.SetStatus(failed.Count == 0
            ? Loc.F("{0}: applied to {1:N0} staff", Loc.S(label), done)
            : Loc.F("{0}: {1:N0} ok, {2:N0} failed ({3})", Loc.S(label), done, failed.Count, string.Join("; ", failed.Take(3))));
    }
    readonly ComboBox genderFilter = new() { ItemsSource = new[] { "Men", "Women", "All" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 260 };
    readonly ComboBox clubFilter = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox jobFilter = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    bool updatingFilters;
    string sectionKey = "Information";

    Fm27Editor.Core.Offsets.Gender? SelectedGender() => genderFilter.SelectedIndex switch
    {
        0 => Fm27Editor.Core.Offsets.Gender.Men,
        1 => Fm27Editor.Core.Offsets.Gender.Women,
        _ => null,
    };

    /// <summary>Runs when the game connection changes, so undo stacks of batch edits are dropped.</summary>
    public Action? ClearUndo { get; set; }

    protected override bool HasRail => true;

    protected override Control BuildSearchHeader(TextBox searchBox)
    {
        searchBox.Margin = new Thickness(0, 0, 6, 0);
        ToolTip.SetTip(genderFilter, Loc.S("Gender filter"));
        genderFilter.ItemTemplate = new FuncDataTemplate<string>((s, _) => new TextBlock { Text = Loc.S(s) });
        clubFilter.ItemTemplate = new FuncDataTemplate<string>((s, _) => new TextBlock { Text = s == AllClubs ? Loc.S(AllClubs) : s });
        jobFilter.ItemTemplate = new FuncDataTemplate<string>((s, _) => new TextBlock { Text = Loc.S(s) });
        var searchControls = new DockPanel();
        searchControls.Children.Add(searchBox);
        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("104,*,*"), ColumnSpacing = 8 };
        Grid.SetColumn(genderFilter, 0); filters.Children.Add(genderFilter);
        Grid.SetColumn(clubFilter, 1); filters.Children.Add(clubFilter);
        Grid.SetColumn(jobFilter, 2); filters.Children.Add(jobFilter);
        genderFilter.SelectionChanged += (_, _) => { if (!updatingFilters) { PopulateFilters(); Filter(); } };
        clubFilter.SelectionChanged += (_, _) => { if (!updatingFilters) Filter(); };
        jobFilter.SelectionChanged += (_, _) => { if (!updatingFilters) Filter(); };
        ResetFilters();
        return new StackPanel { Spacing = 6, Children = { searchControls, filters } };
    }

    protected override void OnRefreshLanguage()
    {
        ToolTip.SetTip(genderFilter, Loc.S("Gender filter"));
        RefreshFilterCombo(genderFilter);
        RefreshFilterCombo(clubFilter);
        RefreshFilterCombo(jobFilter);
    }

    void RefreshFilterCombo(ComboBox box)
    {
        if (box.ItemsSource is not { } items) return;
        int idx = box.SelectedIndex;
        updatingFilters = true;
        box.ItemsSource = null;
        box.ItemsSource = items;
        box.SelectedIndex = idx;
        updatingFilters = false;
    }

    protected override string FilteredMessage(int shown, int total) =>
        SelectedGender() is { } g && SearchText.Length == 0 && clubFilter.SelectedIndex == 0 && jobFilter.SelectedIndex == 0
            ? Loc.F("{0:N0} of {1:N0} staff shown ({2:N0} hidden by {3} filter)", shown, total, total - shown, Loc.S(g.ToString()))
            : base.FilteredMessage(shown, total);

    protected override void ConfigureColumns(DataGrid grid)
    {
        grid.Columns.Add(new DataGridTextColumn { Header = Loc.S("Name"), Binding = new Binding(nameof(StaffRow.Name)), Width = new DataGridLength(1.5, DataGridLengthUnitType.Star), MinWidth = 130 });
        grid.Columns.Add(new DataGridTextColumn { Header = Loc.S("Job"), Binding = new Binding(nameof(StaffRow.JobDisplay)), Width = new DataGridLength(1.1, DataGridLengthUnitType.Star), MinWidth = 110 });
        grid.Columns.Add(new DataGridTextColumn { Header = Loc.S("Club"), Binding = new Binding(nameof(StaffRow.Club)), Width = new DataGridLength(1.1, DataGridLengthUnitType.Star), MinWidth = 110 });
        grid.Columns.Add(new DataGridTextColumn { Header = Loc.S("Nation"), Binding = new Binding(nameof(StaffRow.Nation)), Width = new DataGridLength(0.9, DataGridLengthUnitType.Star), MinWidth = 95 });
        foreach (var (h, p) in new[] { ("Age", nameof(StaffRow.Age)), ("CA", nameof(StaffRow.CA)), ("PA", nameof(StaffRow.PA)) })
        {
            var col = new DataGridTextColumn { Header = Loc.S(h), Binding = new Binding(p), Width = new DataGridLength(50), MinWidth = 44 };
            col.CellStyleClasses.Add("numeric");
            grid.Columns.Add(col);
        }
    }

    protected override IReadOnlyList<StaffRow> LoadRows(GameSession session, LoadedGameData? data)
    {
        var all = data?.Staff ?? session.Staff.LoadAll();
        var date = data?.GameDate ?? session.ReadGameDate();
        return all
            .Select(s => new StaffRow(s, s.DisplayName, StaffLabels.Job(s.JobCode), s.Club?.DisplayName ?? "", s.Nationality?.DisplayName ?? "",
                date is { } d && s.DateOfBirth is { } b ? d.Year - b.Year - (d < b.AddYears(d.Year - b.Year) ? 1 : 0) : null,
                s.CurrentAbility, s.PotentialAbility))
            .OrderByDescending(r => r.CA)
            .ToList();
    }

    protected override void RowsLoaded() => PopulateFilters();

    protected override void OnReconnected()
    {
        ResetFilters();
        ClearUndo?.Invoke();
    }

    void ResetFilters()
    {
        updatingFilters = true;
        genderFilter.SelectedIndex = 0;
        clubFilter.ItemsSource = new[] { AllClubs }; clubFilter.SelectedIndex = 0;
        jobFilter.ItemsSource = new[] { AllJobs }; jobFilter.SelectedIndex = 0;
        updatingFilters = false;
    }

    void PopulateFilters()
    {
        string? oldClub = clubFilter.SelectedItem as string, oldJob = jobFilter.SelectedItem as string;
        var g = SelectedGender();
        var visible = Rows.Where(r => StaffFilter.MatchesGender(r.Staff, g, excludeWomenClubs: g == Fm27Editor.Core.Offsets.Gender.Men));
        var clubs = new[] { AllClubs }.Concat(visible.Select(r => r.Club).Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase)).ToArray();
        var jobs = new[] { AllJobs }.Concat(visible.Select(r => r.Job).Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase)).ToArray();
        updatingFilters = true;
        clubFilter.ItemsSource = clubs;
        clubFilter.SelectedIndex = Math.Max(0, Array.IndexOf(clubs, oldClub));
        jobFilter.ItemsSource = jobs;
        jobFilter.SelectedIndex = Math.Max(0, Array.IndexOf(jobs, oldJob));
        updatingFilters = false;
    }

    /// <summary>After a member changed club or job: show every club again and rebuild the filter lists.</summary>
    public void RefreshFilters(bool showAllClubs)
    {
        if (showAllClubs) { updatingFilters = true; clubFilter.SelectedIndex = 0; updatingFilters = false; }
        PopulateFilters();
    }

    protected override IReadOnlyList<StaffRow> Apply(IReadOnlyList<StaffRow> rows, string foldedQuery) =>
        StaffFilter.Apply(rows, foldedQuery,
            clubFilter.SelectedItem is string c && c != AllClubs ? c : null,
            jobFilter.SelectedItem is string j && j != AllJobs ? j : null,
            SelectedGender(),
            SelectedGender() == Fm27Editor.Core.Offsets.Gender.Men);

    protected override bool Matches(StaffRow row, string q) =>
        row.SearchName.Contains(q, StringComparison.Ordinal) || row.Staff.Id.ToString(Inv).Contains(q, StringComparison.Ordinal);

    /// <summary>Shows one member from elsewhere (a club's staff list), loading the list first when needed.</summary>
    public async Task ShowAsync(ulong address, int id)
    {
        if (Rows.Count == 0 && Host.Backend.State.Status == ConnectionStatus.Connected) await LoadAsync();
        var row = StaffNavigation.Find(Rows, address, id);
        if (row is null) { Host.SetStatus(Loc.S("Staff member no longer available.")); return; }
        updatingFilters = true; clubFilter.SelectedIndex = 0; jobFilter.SelectedIndex = 0; updatingFilters = false;
        Pick(row.Staff);
        Reveal(r => ReferenceEquals(r, row));
    }

    protected override StaffRecord RecordOf(StaffRow row) => row.Staff;
    protected override ulong AddressOf(StaffRecord record) => record.Address;
    protected override EntityTabIdentity IdentityOf(StaffRecord record) => EntityTabIdentity.Person(record.Id, record.FullName ?? record.DisplayName, record.DateOfBirth);
    protected override string NameOf(StaffRecord record) => record.DisplayName;
    protected override StaffDraft NewDraft() => new();
    protected override bool HasChanges(StaffRecord record, StaffDraft draft) => draft.Changes.Count > 0;
    static ulong ReloadAddress(GameSession session, StaffRecord record) =>
        session.Profile.Staff?.DirectStaffVector == true && record.StaffAddress != 0 ? record.StaffAddress : record.Address;

    protected override StaffRecord? Reload(StaffRecord record)
    {
        var session = Host.Backend.Session;
        return session.Staff.Reload(ReloadAddress(session, record)) is { } fresh && fresh.Id == record.Id ? fresh : null;
    }
    protected override StaffRow Refresh(StaffRow row, StaffRecord fresh) =>
        row with { Staff = fresh, CA = fresh.CurrentAbility, PA = fresh.PotentialAbility, Club = fresh.Club?.DisplayName ?? "", Job = StaffLabels.Job(fresh.JobCode) };

    protected override Func<ulong, int, ChangeLabel?>? LabelsOf(StaffRecord s) => StaffChangeLabels.For(Host.Backend.Session.Profile, s);

    protected override string? Validate(StaffRecord s, StaffDraft draft, out Func<int> write)
    {
        write = () => 0;
        if (!draft.TryParse(out var v, out var error)) return error;
        var w = Host.Backend.Session.StaffWriter;
        bool? interested = v.TryGetValue(InterestedUnlockable, out int interestFlag) ? interestFlag == 1 : null;
        bool? unsackable = v.TryGetValue(UnsackableUnlockable, out int unsackableFlag) ? unsackableFlag == 1 : null;
        var unlockableBaseline = draft.UnlockableBaseline;
        write = () =>
        {
            if (interested.HasValue || unsackable.HasValue)
                w.SetManagerUnlockables(s with { ManagerUnlockables = unlockableBaseline }, interested, unsackable);
            foreach (var (key, value) in v.Where(kv => kv.Key.StartsWith("attr:", StringComparison.Ordinal)))
                { var attribute = Enum.Parse<StaffAttribute>(key[5..]); w.SetAttribute(s, attribute, value); if (Reload(s) is { } written) Host.Backend.AcceptFrozenStaffEdit(written, attribute); }
            foreach (var (key, value) in v.Where(kv => kv.Key.StartsWith("mgr:", StringComparison.Ordinal)))
                w.SetManagerAttribute(s, Enum.Parse<ManagerAttribute>(key[4..]), value);
            foreach (var (key, value) in v.Where(kv => kv.Key.StartsWith("pers:", StringComparison.Ordinal)))
                w.SetPersonality(s, Enum.Parse<StaffPersonality>(key[5..]), value);
            if (v.TryGetValue("caps", out int caps)) w.SetCaps(s, caps);
            if (v.TryGetValue("goals", out int goals)) w.SetGoals(s, goals);
            if (v.TryGetValue("license", out int license)) w.SetLicense(s, (StaffLicense)(sbyte)license);
            foreach (var (key, value) in v.Where(kv => kv.Key.StartsWith("role:", StringComparison.Ordinal)))
                w.SetRole(s, Enum.Parse<StaffRole>(key[5..]), value);
            // Training ratings last, one category at a time on a fresh read: categories share Determination, Authority
            // and Motivating, so each one is planned on what the previous one wrote (FMRTE's "Set to" rule).
            foreach (var (key, half) in v.Where(kv => kv.Key.StartsWith("train:", StringComparison.Ordinal)))
            {
                var fresh = Reload(s) ?? throw new Fm27Editor.Core.Players.StaleObjectException(Loc.S("Staff member is gone"));
                foreach (var change in StaffDetailsMassEdit.Training([fresh], Enum.Parse<TrainingCategory>(key[6..]), Fm27Editor.Core.Players.MassEditMode.Set, half / 2.0, w))
                    StaffDetailsMassEdit.Apply(change, Host.Backend.Session.Staff);
            }
            if (v.ContainsKey("CA") || v.ContainsKey("PA"))
            {
                w.SetAbility(s, v.GetValueOrDefault("CA", s.CurrentAbility), v.GetValueOrDefault("PA", s.PotentialAbility));
                if (Reload(s) is { } withAbility) Host.Backend.AcceptFrozenStaffAbility(withAbility);
            }
            if (v.Keys.Any(k => k.StartsWith("rep:", StringComparison.Ordinal)))
                w.SetReputation(s, v.GetValueOrDefault("rep:Home", s.HomeReputation), v.GetValueOrDefault("rep:Current", s.CurrentReputation),
                    v.GetValueOrDefault("rep:World", s.WorldReputation));
            return v.Count;
        };
        return null;
    }

    protected override void BuildEditor(StaffRecord s, StaffDraft draft, Action changed)
    {
        Action? refreshRca = null;
        Action? syncSectionSaves = null;
        void NotifyChanged() { changed(); syncSectionSaves?.Invoke(); }
        TextBox Box(string key, string original, double width = 48)
        {
            bool isRating20 = key.StartsWith("attr:", StringComparison.Ordinal) || key.StartsWith("pers:", StringComparison.Ordinal) || key.StartsWith("role:", StringComparison.Ordinal);
            var box = new TextBox
            {
                Text = draft.Changes.GetValueOrDefault(key, original),
                Width = isRating20 ? 30 : width, MinWidth = 0,
                Height = isRating20 ? 20 : 24, MinHeight = isRating20 ? 20 : 24,
                CornerRadius = new CornerRadius(3),
                Padding = isRating20 ? new Thickness(2, 0) : new Thickness(5, 0),
                FontSize = 13, FontWeight = isRating20 ? FontWeight.Bold : FontWeight.SemiBold,
                HorizontalContentAlignment = isRating20 ? HorizontalAlignment.Center : HorizontalAlignment.Right,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            void ApplyRatingChrome()
            {
                if (!isRating20) return;
                if (int.TryParse(box.Text, out int v))
                {
                    box.Foreground = MainWindow.RatingColor(v);
                    box.Background = MainWindow.RatingBg(v);
                    box.BorderBrush = MainWindow.RatingBorder(v);
                }
                else box.Foreground = UiKit.TextPrimary;
            }
            ApplyRatingChrome();
            box.TextChanged += (_, _) =>
            {
                if (box.Text == original) draft.Changes.Remove(key); else draft.Changes[key] = box.Text ?? "";
                ApplyRatingChrome();
                NotifyChanged();
                if (isRating20) refreshRca?.Invoke();
            };
            return box;
        }

        static TextBlock Text(string text, string color = "#CBD5E1", bool trim = false)
        {
            var tb = new TextBlock { Text = text, FontSize = 13, Foreground = UiKit.Brush(color), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            if (trim)
            {
                tb.TextWrapping = TextWrapping.NoWrap;
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tb.HorizontalAlignment = HorizontalAlignment.Right;
                tb.MaxWidth = 156;
                if (!string.IsNullOrEmpty(text)) ToolTip.SetTip(tb, text);
            }
            return tb;
        }

        StackPanel Rows(IEnumerable<(string Label, Control Value)> items)
        {
            var stack = new StackPanel { Spacing = 0 };
            int idx = 0;
            foreach (var (label, value) in items)
            {
                var line = new DockPanel { MinHeight = 24, LastChildFill = true };
                DockPanel.SetDock(value, Dock.Right);
                line.Children.Add(value);
                string resolved = Loc.S(label);
                var lbl = Text(resolved);
                lbl.TextWrapping = TextWrapping.NoWrap;
                lbl.TextTrimming = TextTrimming.CharacterEllipsis;
                lbl.Margin = new Thickness(0, 0, 6, 0);
                if (!string.IsNullOrEmpty(resolved)) ToolTip.SetTip(lbl, resolved);
                line.Children.Add(lbl);
                stack.Children.Add(new Border { Background = idx++ % 2 == 1 ? UiKit.SurfaceZebra : Brushes.Transparent, Padding = new Thickness(8, 2, 7, 2), Child = line });
            }
            return stack;
        }

        var badges = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        badges.Children.Add(UiKit.MetaText($"ID {s.Id.ToString(Inv)}"));
        string jobName = StaffLabels.Job(s.JobCode);
        if (!string.IsNullOrEmpty(jobName))
        {
            badges.Children.Add(UiKit.MetaDot());
            badges.Children.Add(UiKit.MetaText(Loc.S(jobName), highlight: true));
        }
        if (s.Club is { } club && !string.IsNullOrEmpty(club.DisplayName))
        {
            badges.Children.Add(UiKit.MetaDot());
            var clubLink = UiKit.MetaLinkButton(club.DisplayName);
            clubLink.Click += async (_, _) =>
            {
                try { await Host.OpenClubAsync(club.Address); }
                catch (Exception ex) { Host.SetStatus(UserMessage.For(ex)); }
            };
            badges.Children.Add(clubLink);
        }
        if (s.Nationality is { } nat && !string.IsNullOrEmpty(nat.DisplayName))
        {
            badges.Children.Add(UiKit.MetaDot());
            var catalogue = Host.NationCatalogue;
            int? natId = catalogue.FirstOrDefault(n => n.Address == nat.Address)?.Id
                ?? catalogue.FirstOrDefault(n => string.Equals(n.Name, nat.DisplayName, StringComparison.OrdinalIgnoreCase))?.Id;
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
                Children = { Host.Graphics.NationFlag(natId, 14), new TextBlock { Text = nat.DisplayName, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center } },
            };
            var natLink = UiKit.MetaLinkButton(content);
            natLink.Click += async (_, _) =>
            {
                try { await Host.OpenNationAsync(nat.Address); }
                catch (Exception ex) { Host.SetStatus(UserMessage.For(ex)); }
            };
            badges.Children.Add(natLink);
        }

        var caDisplay = new TextBlock { Text = s.CurrentAbility.ToString(Inv), FontSize = 16, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#38BDF8"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        var paDisplay = new TextBlock { Text = s.PotentialAbility.ToString(Inv), FontSize = 16, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#C084FC"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        var rcaDisplay = new TextBlock { FontSize = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        refreshRca = () =>
        {
            var attributes = new Dictionary<StaffAttribute, int>();
            var roles = new Dictionary<StaffRole, int>();
            foreach (var (key, text) in draft.Changes)
            {
                if (!int.TryParse(text, System.Globalization.NumberStyles.Integer, Inv, out int value) || value is < 1 or > 20) continue;
                if (key.StartsWith("attr:", StringComparison.Ordinal) && Enum.TryParse<StaffAttribute>(key[5..], out var attribute)) attributes[attribute] = value;
                else if (key.StartsWith("role:", StringComparison.Ordinal) && Enum.TryParse<StaffRole>(key[5..], out var role)) roles[role] = value;
            }
            var result = StaffRcaCalculator.Calculate(s, attributes, roles);
            rcaDisplay.Text = result.Score is { } score ? score.ToString(Inv) : Loc.S("Unavailable");
            rcaDisplay.Foreground = UiKit.Brush(result.Score is null ? "#94A3B8" : "#4ADE80");
            ToolTip.SetTip(rcaDisplay, result.UnavailableReason is { } reason ? Loc.S(reason) : null);
        };
        refreshRca();
        var headerCommands = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { UiKit.StatBox("RCA", rcaDisplay), UiKit.StatBox("CA", caDisplay), UiKit.StatBox("PA", paDisplay) },
        };
        // Freezer: the same Freeze / Unfreeze pair the player tools have; every attribute is frozen at its current value.
        if (Host.Backend.Freezer is { } freezer)
        {
            var freeze = new Button { Content = Loc.S("Freeze") };
            var unfreeze = new Button { Content = Loc.S("Unfreeze") };
            ToolTip.SetTip(freeze, Loc.S("Keeps this staff member's attributes from changing while you play. Edits made here still apply."));
            ToolTip.SetTip(unfreeze, Loc.S("Lets this staff member's attributes change again."));
            freeze.Click += (_, _) =>
            {
                try { Host.Backend.Edits.Execute(() => freezer.SetStaff(s, FrozenStaff.AllAttributes(s))); Host.SetStatus(Loc.F("Frozen: {0}", s.DisplayName)); }
                catch (Exception ex) { Host.SetStatus(Loc.F("Freezer: {0}", UserMessage.For(ex))); }
            };
            unfreeze.Click += (_, _) =>
            {
                try { Host.Backend.Edits.Execute(() => freezer.RemoveStaff(s.Id)); Host.SetStatus(Loc.F("Unfrozen: {0}", s.DisplayName)); }
                catch (Exception ex) { Host.SetStatus(Loc.F("Freezer: {0}", UserMessage.For(ex))); }
            };
            headerCommands.Children.Add(freeze);
            headerCommands.Children.Add(unfreeze);
        }        HeaderHost.Content = UiKit.EntityBanner(s.DisplayName, badges, headerCommands, Host.Graphics.Image("person", s.Id, 72));

        var columns = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200 },
                new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200 },
                new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 200 },
            },
            ColumnSpacing = 8,
        };
        var col = new[] { new StackPanel { Spacing = 10 }, new StackPanel { Spacing = 10 }, new StackPanel { Spacing = 10 } };
        for (int i = 0; i < 3; i++) { Grid.SetColumn(col[i], i); columns.Children.Add(col[i]); }

        var info = new List<(string, Control)>
        {
            (Loc.S("Unique ID"), Text(s.Id.ToString(Inv), "#F1F5F9")),
            (Loc.S("Full Name"), Text(s.FullName ?? "", "#F1F5F9", trim: true)),
            (Loc.S("Born"), Text(DateSetting.Format(s.DateOfBirth), "#F1F5F9")),
        };
        if (s.Caps is { } capsValue) info.Add((Loc.S("Caps"), Box("caps", capsValue.ToString(Inv), 58)));
        if (s.Goals is { } goalsValue) info.Add((Loc.S("Goals"), Box("goals", goalsValue.ToString(Inv), 58)));
        if (s.License is { } licenseValue) info.Add((Loc.S("License"), LicenseBox(licenseValue)));
        info.Add((Loc.S("Home Reputation"), Box("rep:Home", s.HomeReputation.ToString(Inv), 68)));
        info.Add((Loc.S("Current Reputation"), Box("rep:Current", s.CurrentReputation.ToString(Inv), 68)));
        info.Add((Loc.S("World Reputation"), Box("rep:World", s.WorldReputation.ToString(Inv), 68)));
        col[0].Children.Add(UiKit.Card("Information", Rows(info)));

        // FMRTE's licence dropdown; the draft keeps the chosen code like any other field.
        ComboBox LicenseBox(StaffLicense current)
        {
            var options = StaffDetailsMassEdit.Licenses;
            var box = new ComboBox { ItemsSource = options.Select(o => Loc.S(o.Name)).ToList(), Width = 184, Height = 24, MinHeight = 24, FontSize = 12.5, Padding = new Thickness(6, 0) };
            string original = ((int)current).ToString(Inv);
            int at = Array.FindIndex(options, o => ((int)o.Value).ToString(Inv) == draft.Changes.GetValueOrDefault("license", original));
            box.SelectedIndex = at;
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex < 0) return;
                string code = ((int)options[box.SelectedIndex].Value).ToString(Inv);
                if (code == original) draft.Changes.Remove("license"); else draft.Changes["license"] = code;
                NotifyChanged();
            };
            return box;
        }
        col[0].Children.Add(UiKit.Card("Ability", Rows([
            ("CA", Box("CA", s.CurrentAbility.ToString(Inv), 58)),
            ("PA", Box("PA", s.PotentialAbility.ToString(Inv), 58)),
        ])));
        if (s.ManagerAttributes is { } mgr)
            col[0].Children.Add(UiKit.Card("Manager", Rows(StaffLabels.Manager
                .Select(m => (m.Label, (Control)Box($"mgr:{m.Attribute}", mgr[(int)m.Attribute].ToString(Inv), 42))))));
        if (s.Kind.Manager && Host.Backend.Session.Profile.Staff?.ManagerUnlockables is not null && !draft.HasUnlockableChanges)
            draft.UnlockableBaseline = Reload(s)?.ManagerUnlockables;
        if (draft.UnlockableBaseline is { } flags)
        {
            Control Flag(string key, bool original, string tooltip)
            {
                string label = key[(key.IndexOf(':') + 1)..];
                var check = new CheckBox { IsChecked = draft.Changes.GetValueOrDefault(key, original ? "1" : "0") == "1", MinWidth = 0 };
                Avalonia.Automation.AutomationProperties.SetName(check, Loc.S(label));
                ToolTip.SetTip(check, Loc.S(tooltip));
                check.IsCheckedChanged += (_, _) =>
                {
                    bool enabled = check.IsChecked == true;
                    if (enabled == original) draft.Changes.Remove(key);
                    else draft.Changes[key] = enabled ? "1" : "0";
                    NotifyChanged();
                };
                return check;
            }
            var unlockableRows = new List<(string, Control)>
            {
                ("All Players Interested", Flag(InterestedUnlockable, flags.AllPlayersInterested, "Makes players interested in joining this manager's club.")),
                ("Become Unsackable", Flag(UnsackableUnlockable, flags.BecomeUnsackable, "Prevents this manager from being sacked.")),
            };
            col[0].Children.Add(UiKit.Card("Manager Unlockables (Experimental)", Rows(unlockableRows)));
        }
        col[0].Children.Add(UiKit.Card("Personality", Rows(Enum.GetValues<StaffPersonality>()
            .Select(t => (t.ToString(), (Control)Box($"pers:{t}", s.Personality[(int)t].ToString(Inv)))))));

        if (s.Roles is { } roles)
            col[0].Children.Add(UiKit.Card("Roles", Rows(Enum.GetValues<StaffRole>().Where(r => (int)r < roles.Length)
                .Select(r => (StaffDetailsMassEdit.RoleLabel(r), (Control)Box($"role:{r}", roles[(int)r].ToString(Inv)))))));

        int[] placement = [1, 2, 1, 1, 2, 2];
        for (int g = 0; g < StaffLabels.Groups.Length; g++)
        {
            var (title, items) = StaffLabels.Groups[g];
            col[placement[g]].Children.Add(UiKit.Card(title, Rows(items.Select(it => (it.Label, (Control)Box($"attr:{it.Attribute}", s.Attribute(it.Attribute).ToString(Inv)))))));
        }

        var moveHost = new ContentControl();
        var sectionSaves = new List<Button>();
        var trackedSaves = new HashSet<Button>();
        var proxySave = new Button { IsVisible = false, Content = Loc.S("Save changes"), IsEnabled = false, Classes = { "accent" } };
        void SyncSectionSaves()
        {
            proxySave.IsEnabled = sectionSaves.Any(b => b.IsEnabled && b.GetVisualRoot() is null);
            if (IsActive)
                Host.SetUnsaved(HasChanges(s, draft) || sectionSaves.Any(b => b.IsEnabled));
        }
        syncSectionSaves = SyncSectionSaves;
        void RegisterSectionSaves(Control root)
        {
            foreach (var btn in root.GetLogicalDescendants().OfType<Button>())
            {
                if (btn.IsVisible || !SectionHost.IsSaveButton(btn) || !trackedSaves.Add(btn)) continue;
                sectionSaves.Add(btn);
                btn.PropertyChanged += (_, e) => { if (e.Property == InputElement.IsEnabledProperty) SyncSectionSaves(); };
            }
            SyncSectionSaves();
        }
        void EnsureMoveLoaded()
        {
            if (sectionKey == "Move to club" && moveHost.Content is null)
            {
                moveHost.Content = panels.Move(s);
                RegisterSectionSaves(moveHost);
            }
        }

        var sections = new SectionHost.Section[]
        {
            new("Information", "Information", columns),
            new("Contract", "Contract", panels.Contract(s)),
            new("Career Plans", "Career Plans", panels.CareerPlans(s)),
            new("Training Rating", "Training Rating", TrainingRatingCard(s, draft, NotifyChanged)),
            new("Relationships", "Relationships", panels.Relationships(s)),
            new("Languages", "Languages", panels.Languages(s)),
            new("Knowledge", "Knowledge", panels.Knowledge(s)),
            new("Formations", "Formations", panels.Formations(s)),
            new("Tendencies", "Tendencies", panels.Tendencies(s)),
            new("Move to club", "Move to club", moveHost),
        };
        var hostContent = SectionHost.Build("staff", sections, sectionKey, key => { sectionKey = key; EnsureMoveLoaded(); SyncSectionSaves(); }, RailHost, Host.Window);
        foreach (var sec in sections)
            if (sec.BuiltBody is { } built) RegisterSectionSaves(built);
        proxySave.Click += (_, _) =>
        {
            foreach (var btn in sectionSaves.Where(b => b.IsEnabled && b.GetVisualRoot() is null).ToArray())
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SyncSectionSaves();
        };
        EnsureMoveLoaded();
        Editor.Children.Add(hostContent);
        Editor.Children.Add(proxySave);
    }
}

internal sealed partial class StaffScreen
{
    /// <summary>
    /// FMRTE's Training Rating tab: the eleven categories in stars (0-5, half steps), worked out from the coach's attributes
    /// the way FMRTE does (<see cref="TrainingRatings"/>). Each one is a slider; saving sets every attribute in that
    /// category's formula to stars × 4, as FMRTE does.
    /// </summary>
    static Control TrainingRatingCard(StaffRecord s, StaffDraft draft, Action changed)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var rows = Enum.GetValues<TrainingCategory>().Select(c =>
        {
            string key = $"train:{c}";
            int original = (int)Math.Round(TrainingRatings.Stars(s, c) * 2);
            int shown = draft.Changes.TryGetValue(key, out var text) && int.TryParse(text, inv, out int staged) ? staged : original;
            var slider = new StarSlider(shown / 2.0) { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(12, 0, 10, 0) };
            var number = new TextBlock
            {
                Width = 30, FontSize = 13, FontWeight = FontWeight.Bold, TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            void Show(int half)
            {
                number.Text = (half / 2.0).ToString("0.0", inv);
                number.Foreground = half == original ? MainWindow.RatingColor(half * 2) : UiKit.Brush("#F1F5F9");
            }
            Show(shown);
            slider.ValueChanged += v =>
            {
                int half = (int)Math.Round(v * 2);
                if (half == original) draft.Changes.Remove(key); else draft.Changes[key] = half.ToString(inv);
                Show(half);
                changed();
            };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*,Auto"), MinHeight = 28 };
            var label = new TextBlock { Text = Loc.S(TrainingRatings.Label(c)), FontSize = 13, Foreground = UiKit.Brush("#CBD5E1"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(slider, 1); Grid.SetColumn(number, 2);
            line.Children.Add(label); line.Children.Add(slider); line.Children.Add(number);
            return (Control)line;
        });
        var card = MainWindow.AttributeCard("Training Rating", rows, rightHeader: UiKit.InfoBadge(Loc.S("How good this coach is at training each area, from 0 to 5 stars, based on his attributes. " +
            "Changing a rating changes the attributes behind it, so other ratings can move too.")));
        card.MaxWidth = 720;
        card.HorizontalAlignment = HorizontalAlignment.Left;
        return card;
    }
}

public sealed partial class MainWindow : IStaffPanels
{
    StaffScreen staffScreen = null!;
    IReadOnlyList<StaffRow> staffRows => staffScreen.Rows;
    Task LoadStaffAsync() => staffScreen.LoadAsync();
    void RenderStaffEditor() => staffScreen.Reopen();
    void OpenClubStaff(StaffRecord staff) => _ = staffScreen.ShowAsync(staff.Address, staff.Id);
    void PickStaff(StaffRecord staff) => staffScreen.Pick(staff);

    Control IStaffPanels.Contract(StaffRecord s) => StaffContractPanel(s);
    Control IStaffPanels.CareerPlans(StaffRecord s) => CareerPlansPanel(backend.Session.Owner(s), RenderStaffEditor);
    Control IStaffPanels.Relationships(StaffRecord s) => RelationshipsPanel(backend.Session.Owner(s), RenderStaffEditor, "Staff");
    Control IStaffPanels.Languages(StaffRecord s) => LanguagesPanel(backend.Session.Owner(s), RenderStaffEditor, "Staff");
    Control IStaffPanels.Knowledge(StaffRecord s) => StaffKnowledgePanel(s);
    Control IStaffPanels.Formations(StaffRecord s) => StaffFormationsPanel(s);
    Control IStaffPanels.Tendencies(StaffRecord s) => StaffTendenciesPanel(s);
    Control IStaffPanels.Move(StaffRecord s) => StaffMovePanel(s);
    void IStaffPanels.MassEditStaff(IReadOnlyList<StaffRecord> staff) => OpenMassEditForStaff(staff);

    /// <summary>
    /// FMRTE 27's staff Contract tab (Type, Wages, Started, Expires, On Rolling Contract). A person with both a club and a national
    /// contract gets one tab for each; Renew and the year buttons live in the Staff lists of the club and the nation, not here.
    /// </summary>
    Control StaffContractPanel(StaffRecord s)
    {
        var session = backend.Session;
        var clubContract = session.StaffContracts.Read(s);
        var nationalContract = session.NationStaffContracts.Read(s);
        var save = new Button { IsVisible = false, Content = Loc.S("Save contract"), IsEnabled = false, Classes = { "accent" } };
        var editors = new List<(string Title, OfferContractEditor Editor, Action<Fm27Editor.Core.Players.OfferContractFields> Write)>();
        void UpdateDirty() => save.IsEnabled = editors.Any(e => e.Editor.Changed());

        var pages = new List<(string TabTitle, Control Page)>();
        if (clubContract is not null)
            pages.Add((Loc.S("Club"), BuildContractCard("Club Contract", clubContract, fields => session.StaffContracts.Set(s, clubContract, fields))));
        if (nationalContract is not null)
            pages.Add((Loc.S("National"), BuildContractCard("National Contract", nationalContract, fields => session.NationStaffContracts.Set(s, nationalContract, fields))));
        if (pages.Count == 0) return new StackPanel();

        Control BuildContractCard(string title, Fm27Editor.Core.Players.OfferContract contract, Action<Fm27Editor.Core.Players.OfferContractFields> write)
        {
            var editor = OfferContractBox(contract, UpdateDirty, out var view);
            view.Margin = new Thickness(12, 10);
            editors.Add((title, editor, write));
            return UiKit.Card(title, view);
        }

        save.Click += (_, _) =>
        {
            var dirty = editors.Where(e => e.Editor.Changed()).ToList();
            if (dirty.Count == 0) return;
            var parsed = new List<(string Title, Fm27Editor.Core.Players.OfferContractFields Fields, Action<Fm27Editor.Core.Players.OfferContractFields> Write)>();
            foreach (var (title, editor, write) in dirty)
            {
                if (editor.Parse() is not { } fields)
                {
                    status.Text = Loc.F("Contract: enter wages of 0 or more and dates like {0}, expiry after start", DateSetting.Hint);
                    return;
                }
                parsed.Add((title, fields, write));
            }
            try
            {
                if (parsed.Count == 1)
                {
                    var (title, fields, write) = parsed[0];
                    backend.Edits.Execute("Staff", s.DisplayName, title, () => write(fields));
                    status.Text = Loc.F("Saved {0}'s {1}. Continue in FM to see updates.", s.DisplayName, Loc.S(title).ToLowerInvariant());
                }
                else
                {
                    using (backend.Edits.Group("Staff", s.DisplayName, "Contract"))
                        foreach (var (title, fields, write) in parsed)
                            backend.Edits.Execute("Staff", s.DisplayName, title, () => write(fields));
                    status.Text = Loc.F("Saved {0}'s contract changes. Continue in FM to see updates.", s.DisplayName);
                }
                RenderStaffEditor();
            }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };

        var outer = new StackPanel { Spacing = 10, MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
        if (pages.Count == 1)
        {
            outer.Children.Add(pages[0].Page);
        }
        else
        {
            // Keep every contract tab mounted in the tree so switching tabs never drops dirty state or skips Ctrl+S.
            var pageHost = new Grid();
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
            var buttons = new List<Button>();
            for (int i = 0; i < pages.Count; i++)
            {
                var (tabTitle, page) = pages[i];
                page.IsVisible = i == 0;
                pageHost.Children.Add(page);
                var button = new Button { Content = tabTitle };
                button.Click += (_, _) =>
                {
                    for (int j = 0; j < pages.Count; j++) pages[j].Page.IsVisible = ReferenceEquals(pages[j].Page, page);
                    foreach (var b in buttons) b.Classes.Set("accent", ReferenceEquals(b, button));
                };
                buttons.Add(button);
                strip.Children.Add(button);
            }
            buttons[0].Classes.Add("accent");
            outer.Children.Add(strip);
            outer.Children.Add(pageHost);
        }
        outer.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save } });
        return outer;
    }
}
