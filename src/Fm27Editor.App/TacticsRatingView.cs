using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

/// <summary>
/// Tactics Rating: the best XI a club can field in a chosen formation and style, rated by line, style fit and depth, and set
/// beside an opponent. Formation and style are chosen by hand because the save's active formation and roles are not read.
/// </summary>
public sealed partial class MainWindow
{
    readonly ContentControl tacticsRatingModule = new();
    IReadOnlyList<object>? tacticsRatingRows;
    LoadedGameData? tacticsRatingData;

    internal sealed record SlotPick(ScoutSlot Slot, RoleDefinition Role, PlayerRecord? Player, double Score, double? Backup, PlayerRecord? BackupPlayer = null);
    internal sealed record TacticsScore(IReadOnlyList<SlotPick> Picks, double Defence, double Midfield, double Attack, double Overall, double StyleFit, double Depth);

    static string Line(PlayerPosition p) => p switch
    {
        PlayerPosition.Goalkeeper or PlayerPosition.DefenderLeft or PlayerPosition.DefenderCentral or PlayerPosition.DefenderRight or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight => "D",
        PlayerPosition.DefensiveMidfielder or PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderCentral or PlayerPosition.MidfielderRight => "M",
        _ => "A",
    };

    /// <summary>
    /// Greedy best XI: slots are filled in the order that leaves the fewest good options, each with the highest-rated unused
    /// player; the backup is the best player left for that slot. Unfilled slots score 0.
    /// </summary>
    internal static TacticsScore RateTactics(IReadOnlyList<PlayerRecord> squad, ScoutFormation formation, TacticalStyle style) =>
        RateTactics(squad, formation, style, bestRolePerSlot: false);

    internal static TacticsScore RateTactics(IReadOnlyList<PlayerRecord> squad, ScoutFormation formation, TacticalStyle style, bool bestRolePerSlot)
    {
        var used = new HashSet<ulong>();
        var scored = formation.Slots.Select(slot =>
        {
            var defaultRole = RoleScores.All.Single(r => r.Code == slot.RoleCode);
            var options = squad.Select(p =>
            {
                var (role, rating) = bestRolePerSlot
                    ? TacticalScout.BestRoleFor(p, slot.Position, style)
                    : (defaultRole, TacticalScout.Rate(p, defaultRole, slot.Position, style));
                return (Player: p, Role: role, Score: rating.Score);
            }).OrderByDescending(o => o.Score).ToArray();
            return (Slot: slot, DefaultRole: defaultRole, Options: options);
        }).OrderBy(s => s.Options.Count(o => o.Score >= 65)).ToArray();
        var picks = new List<SlotPick>();
        foreach (var (slot, defaultRole, options) in scored)
        {
            var best = options.FirstOrDefault(o => !used.Contains(o.Player.Address));
            if (best.Player is { } chosen) used.Add(chosen.Address);
            picks.Add(new(slot, best.Player is null ? defaultRole : best.Role, best.Player, best.Player is null ? 0 : best.Score, null));
        }
        // Backups after the XI is fixed, so depth measures the bench rather than competing with starters.
        picks = picks.Select(p => scored.First(s => s.Slot.Id == p.Slot.Id).Options.FirstOrDefault(o => !used.Contains(o.Player.Address)) is { Player: not null } b
            ? p with { Backup = b.Score, BackupPlayer = b.Player } : p).ToList();
        double Avg(string line) => picks.Where(p => Line(p.Slot.Position) == line).Select(p => p.Score).DefaultIfEmpty(0).Average();
        var xi = picks.Where(p => p.Player is not null).Select(p => p.Player!).ToArray();
        double styleFit = xi.Length == 0 ? 0 : xi.Average(p => TacticalScout.Demands(style).Average(p.Attribute) * 5);
        double depth = picks.Select(p => p.Backup ?? 0).DefaultIfEmpty(0).Average();
        var ordered = formation.Slots.Select(s => picks.First(p => p.Slot.Id == s.Id)).ToArray();
        return new(ordered, Avg("D"), Avg("M"), Avg("A"), picks.Average(p => p.Score), styleFit, depth);
    }

    void EnsureTacticsRatingModule()
    {
        if (tacticsRatingModule.Content is not null && ReferenceEquals(rows, tacticsRatingRows) && ReferenceEquals(backend.Data, tacticsRatingData)) return;
        tacticsRatingRows = rows;
        tacticsRatingData = backend.Data;
        tacticsRatingModule.Content = ScoutPlayers().Count == 0
            ? new Border { Padding = new Thickness(UiTokens.SpaceXl), Child = ScoutText(Loc.T("Load game data to rate tactics.", "Tải dữ liệu Game để chấm điểm chiến thuật.")) }
            : new ScrollViewer { Content = TacticsRatingPanel(), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    Control TacticsRatingPanel()
    {
        var rawPlayers = ScoutPlayers().Where(p => p.Club is not null).ToArray();
        var nonWomen = rawPlayers.Where(p => p.Gender != Fm27Editor.Core.Offsets.Gender.Women && p.Club?.Gender != Fm27Editor.Core.Offsets.Gender.Women).ToArray();
        var all = nonWomen.Length > 0 ? nonWomen : rawPlayers;
        var clubs = all.GroupBy(p => p.Club!.Address).Select(g => new ScoutClub(g.First().ClubName, g.First())).OrderBy(c => c.Name).ToList();
        var squads = rawPlayers
            .GroupBy(p => p.Club!.Address)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var clubPlayers = g.ToArray();
                    if (nonWomen.Length > 0 && g.First().Club?.Gender != Fm27Editor.Core.Offsets.Gender.Women)
                    {
                        var filtered = clubPlayers.Where(p => p.Gender != Fm27Editor.Core.Offsets.Gender.Women).ToArray();
                        if (filtered.Length > 0) return (IReadOnlyList<PlayerRecord>)filtered;
                    }
                    return (IReadOnlyList<PlayerRecord>)clubPlayers;
                });

        bool suppressRender = false;
        Action? requestRender = null;
        Control? communityHost = null;
        // Opponent scouting: the club's first-team head coach, his preferred formation and the style, instructions and roles his
        // tactical preferences and tendencies point to. The save is only read; the live tactic object is not decoded.
        Control? CoachScout(ScoutClub club, ComboBox formation, ComboBox style, Action<(StaffRecord Coach, IReadOnlyList<StaffTendency> Tendencies, CoachTacticRead Read)?> setScouted)
        {
            Control Line(string text, IBrush brush) => new TextBlock { Text = text, FontSize = UiTokens.FontBody, Foreground = brush, TextWrapping = TextWrapping.Wrap };
            setScouted(null);
            try
            {
                if (backend.Data is not { } data || club.Representative.Club is not { } info) return null;
                var coach = StaffFormations.FirstTeamCoach(data.Staff, info.Address, club.Name);
                if (coach is null) return Line(Loc.T("No head coach found for this club; set the tactic by hand.", "Không tìm thấy HLV trưởng của đội này, hãy tự chọn chiến thuật."), UiKit.TextSecondary);
                var box = new StackPanel { Spacing = UiTokens.SpaceSm };
                box.Children.Add(new TextBlock { Text = Loc.T($"Coach: {coach.DisplayName}", $"HLV: {coach.DisplayName}"), FontSize = UiTokens.FontControl, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary });
                byte[]? codes = null;
                try { codes = data.Session.StaffFormations.Read(coach); }
                catch (Exception) { }
                var code = codes is { Length: >= 2 } ? (codes[0] != 0 ? codes[0] : codes[1]) : (byte)0;
                var fmName = StaffFormations.Codes.FirstOrDefault(c => c.Code == code && c.Code != 0).Name;
                IReadOnlyList<StaffTendency> tendencies = [];
                try { tendencies = data.Session.StaffTendencies.Read(coach); }
                catch (Exception) { }
                var read = CoachTactics.Infer(coach, tendencies);
                setScouted((coach, tendencies, read));
                if (fmName is not null && ScoutFormations.FromFmName(fmName) is { } hit)
                {
                    formation.SelectedItem = hit.Formation.Name;
                    box.Children.Add(Line(hit.Exact ? Loc.T($"Formation: {fmName}", $"Sơ đồ: {fmName}")
                        : Loc.T($"Formation: {fmName} (rated as {hit.Formation.Name})", $"Sơ đồ: {fmName} (chấm theo {hit.Formation.Name})"), UiKit.TextSecondary));
                }
                else box.Children.Add(Line(Loc.T("Preferred formation unreadable; pick it by hand.", "Chưa đọc được sơ đồ ưa thích, hãy tự chọn."), UiKit.TextSecondary));
                style.SelectedItem = read.Style;
                box.Children.Add(Line(Loc.T($"Style: {StyleName(read.Style)}", $"Lối đá: {StyleName(read.Style)}"), UiKit.TextSecondary));
                void Group(string title, IReadOnlyList<CoachTacticLine> items, int take)
                {
                    if (items.Count == 0) return;
                    box.Children.Add(new TextBlock { Text = title, FontSize = UiTokens.FontBody, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, Margin = new Thickness(0, UiTokens.SpaceXs, 0, 0) });
                    foreach (var item in items.Take(take))
                        box.Children.Add(Line($"• {Loc.T(item.En, item.Vi)} ({item.Strength}/20)", UiKit.TextSecondary));
                }
                Group(Loc.T("Likely team instructions", "Chỉ đạo đội có thể dùng"), read.Instructions, 7);
                Group(Loc.T("Likely key roles", "Vai trò chủ chốt có thể dùng"), read.Roles, 4);
                box.Children.Add(new TextBlock { Text = Loc.T("Forecast from the coach's preferences and habits in the save, not his live match tactic.", "Dự đoán từ thiên hướng và thói quen của HLV trong save, không phải chiến thuật đang dùng trong trận."), FontSize = UiTokens.FontCaption, FontStyle = FontStyle.Italic, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap });
                return new Border { Background = UiKit.Brush("#0B1A2C"), BorderBrush = UiKit.Brush("#1E3A5F"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm), Child = box };
            }
            catch (Exception ex) { return Line(UserMessage.For(ex), UiKit.TextSecondary); }
        }
        (Control Step, Action<bool> Done) StepCard(int n, string title, string hint, Control body)
        {
            var num = new TextBlock { Text = n.ToString(), FontSize = UiTokens.FontBody, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var dot = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = UiKit.Brush("#1D4ED8"), Child = num };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceSm, Children = { dot, new TextBlock { Text = title, FontSize = UiTokens.FontSection, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center } } };
            var card = new Border
            {
                Background = UiKit.Brush("#0F2238"), BorderBrush = UiKit.Brush("#1E3A5F"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(UiTokens.SpaceLg, UiTokens.SpaceMd),
                Child = new StackPanel { Spacing = UiTokens.SpaceSm, Children = { head, new TextBlock { Text = hint, FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap }, body } },
            };
            return (card, done =>
            {
                num.Text = done ? "✓" : n.ToString();
                dot.Background = UiKit.Brush(done ? "#15803D" : "#1D4ED8");
                card.BorderBrush = UiKit.Brush(done ? "#166534" : "#1E3A5F");
            });
        }
        static TextBlock Or() => new() { Text = Loc.T("or", "hoặc"), FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
        (AutoCompleteBox Club, Control Note, ComboBox Formation, ComboBox Style, Func<ScoutClub?> GetClub, Func<ScoutFormation> GetFormation, Func<TacticalStyle> GetStyle, Func<(StaffRecord Coach, IReadOnlyList<StaffTendency> Tendencies, CoachTacticRead Read)?> GetScoutedCoach, Action<Action> OnChange, Action<string, TacticalStyle> Set) Side(bool scoutCoach)
        {
            var club = new AutoCompleteBox { ItemsSource = clubs, Watermark = Loc.T("Type a club name…", "Gõ tên CLB…"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 220, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
            var formation = new ComboBox { ItemsSource = ScoutFormations.All.Select(f => f.Name).ToArray(), SelectedIndex = 0, MinWidth = 110, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
            var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 180, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
            style.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticalStyle>((s, _) => new TextBlock { Text = StyleName(s) });
            var note = new ContentControl { IsVisible = false };
            (StaffRecord Coach, IReadOnlyList<StaffTendency> Tendencies, CoachTacticRead Read)? scoutedCoach = null;
            if (scoutCoach)
                club.SelectionChanged += (_, _) =>
                {
                    bool prev = suppressRender;
                    suppressRender = true;
                    try
                    {
                        note.Content = club.SelectedItem is ScoutClub picked ? CoachScout(picked, formation, style, s => scoutedCoach = s) : null;
                        if (club.SelectedItem is not ScoutClub) scoutedCoach = null;
                        note.IsVisible = note.Content is not null;
                    }
                    finally { suppressRender = prev; }
                };
            return (club, note, formation, style, () => club.SelectedItem as ScoutClub, () => ScoutFormations.All.Single(f => f.Name == (string)formation.SelectedItem!), () => (TacticalStyle)style.SelectedItem!,
                () => scoutedCoach,
                changed => { club.SelectionChanged += (_, _) => changed(); formation.SelectionChanged += (_, _) => changed(); style.SelectionChanged += (_, _) => changed(); },
                (name, s) =>
                {
                    bool changed = !Equals(formation.SelectedItem, name) || !Equals(style.SelectedItem, s);
                    bool prev = suppressRender;
                    suppressRender = true;
                    try { formation.SelectedItem = name; style.SelectedItem = s; }
                    finally { suppressRender = prev; }
                    if (changed && !suppressRender) requestRender?.Invoke();
                });
        }
        Button LoadFmfButton(ComboBox formation, TextBlock status)
        {
            var b = new Button { Content = Loc.T("Load tactic (.fmf)…", "Tải chiến thuật (.fmf)…"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
            b.Click += async (_, _) =>
            {
                try
                {
                    if (await PickFmfTacticAsync(b) is not { } picked) return;
                    if (picked.Formation is not null) formation.SelectedItem = picked.Formation.Name;
                    status.IsVisible = true; status.Text = picked.Message;
                }
                catch (Exception ex) { status.IsVisible = true; status.Text = UserMessage.For(ex); }
            };
            return b;
        }
        var mine = Side(false);
        var rival = Side(true);

        // Step 1 — whose squad.
        var mineStatus = ScoutText(""); mineStatus.IsVisible = false;
        var mineButton = new Button { Content = Loc.T("My team", "Đội của tôi"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, Classes = { "accent" } };
        mineButton.Click += async (_, _) =>
        {
            mineButton.IsEnabled = false;
            void Say(string s) { mineStatus.Text = s; mineStatus.IsVisible = s.Length > 0; }
            try
            {
                if (backend.Data is not { } data) { Say(Loc.T("Load game data first.", "Tải dữ liệu Game trước đã.")); return; }
                var managed = await Task.Run(() => ReadCurrentHumanManagers(data.Session).Where(m => m.Club is not null).Select(m => m.Club!.Address).ToHashSet());
                var owned = clubs.Where(c => managed.Contains(c.Representative.Club!.Address)).ToArray();
                if (owned.Length == 0 && managed.Count > 0)
                {
                    var extraManaged = rawPlayers
                        .Where(p => managed.Contains(p.Club!.Address))
                        .GroupBy(p => p.Club!.Address)
                        .Select(g => new ScoutClub(g.First().ClubName, g.First()))
                        .ToArray();
                    if (extraManaged.Length > 0)
                    {
                        var extraLeagues = extraManaged.Select(e => e.Representative.DivisionName).Where(d => d.Length > 0).ToHashSet(StringComparer.Ordinal);
                        var existing = clubs.Select(c => c.Representative.Club!.Address).ToHashSet();
                        var added = rawPlayers
                            .Where(p => !existing.Contains(p.Club!.Address)
                                && (managed.Contains(p.Club!.Address) || (extraLeagues.Count > 0 && extraLeagues.Contains(p.DivisionName))))
                            .GroupBy(p => p.Club!.Address)
                            .Select(g => new ScoutClub(g.First().ClubName, g.First()));
                        clubs = clubs.Concat(added).OrderBy(c => c.Name).ToList();
                        mine.Club.ItemsSource = clubs;
                        rival.Club.ItemsSource = clubs;
                        owned = extraManaged;
                    }
                }
                if (owned.Length == 1) { mine.Club.SelectedItem = owned[0]; mine.Club.Text = owned[0].Name; Say(""); }
                else Say(owned.Length == 0 ? Loc.T("No team managed by a human player was found.", "Chưa tìm thấy đội nào do người chơi dẫn dắt.") : Loc.T("Several human-managed teams: ", "Có nhiều đội do người chơi dẫn: ") + string.Join(", ", owned.Select(c => c.Name)));
            }
            catch (Exception ex) { Say(UserMessage.For(ex)); }
            finally { mineButton.IsEnabled = true; }
        };
        var step1 = StepCard(2, Loc.T("Pick your team", "Chọn đội của bạn"), Loc.T("The squad whose players get rated.", "Đội có cầu thủ sẽ được chấm điểm."),
            new StackPanel { Spacing = UiTokens.SpaceSm, Children = {
                new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Children = { mineButton, Or(), mine.Club } }, mineStatus } });

        // Step 2 — which tactic.
        var tacticStatus = ScoutText(""); tacticStatus.IsVisible = false;
        var browse = new Button { Content = Loc.T("Community library", "Thư viện cộng đồng"), Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact };
        var bestRolesToggle = new CheckBox
        {
            Content = Loc.T("Best role per slot", "Tối ưu vai trò từng vị trí"),
            IsChecked = false,
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextPrimary,
        };
        ToolTip.SetTip(bestRolesToggle, Loc.T(
            "Pick each player's highest-rated role for the slot instead of the formation's default role.",
            "Tự chọn vai trò điểm cao nhất cho từng cầu thủ theo vị trí thay vì vai trò mặc định của sơ đồ."));
        var step2 = StepCard(1, Loc.T("Pick the tactic", "Chọn chiến thuật"), Loc.T("Load your .fmf, take one from the community, or set it by hand.", "Tải file .fmf của bạn, lấy từ cộng đồng, hoặc tự chọn."),
            new StackPanel { Spacing = UiTokens.SpaceSm, Children = {
                new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Children = { LoadFmfButton(mine.Formation, tacticStatus), browse } },
                new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Children = { ScoutField(Loc.T("Formation", "Sơ đồ"), mine.Formation), ScoutField(Loc.T("Style", "Lối đá"), mine.Style) } },
                bestRolesToggle,
                tacticStatus } });
        step2.Done(true);

        // Step 3 — optional opponent; its tactic fields appear only once a club is picked.
        var rivalStatus = ScoutText(""); rivalStatus.IsVisible = false;
        var rivalTactic = new StackPanel { Spacing = UiTokens.SpaceSm, IsVisible = false, Children = {
            new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Children = { ScoutField(Loc.T("Formation", "Sơ đồ"), rival.Formation), ScoutField(Loc.T("Style", "Lối đá"), rival.Style) } },
            LoadFmfButton(rival.Formation, rivalStatus), rivalStatus } };
        var step3 = StepCard(3, Loc.T("Compare (optional)", "So với đội khác (không bắt buộc)"), Loc.T("Skip this to rate your team on its own.", "Bỏ qua bước này nếu chỉ muốn chấm đội mình."),
            new StackPanel { Spacing = UiTokens.SpaceSm, Children = { rival.Club, rival.Note, rivalTactic } });

        var result = new ContentControl();

        Control Bar(string label, double mineValue, double? rivalValue)
        {
            IBrush Tone(double v) => UiKit.Brush(v >= 75 ? "#4ADE80" : v >= 55 ? "#FACC15" : "#F87171");
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,60,*,*,60"), ColumnSpacing = UiTokens.SpaceMd };
            grid.Children.Add(new TextBlock { Text = label, FontSize = UiTokens.FontControl, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center });
            var left = new TextBlock { Text = $"{mineValue:0.0}", FontSize = UiTokens.FontSection, FontWeight = FontWeight.Bold, Foreground = Tone(mineValue), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(left, 1); grid.Children.Add(left);
            var leftBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = mineValue, Height = 10, Foreground = UiKit.Brush("#38BDF8"), FlowDirection = FlowDirection.RightToLeft, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(leftBar, 2); grid.Children.Add(leftBar);
            if (rivalValue is null) { Grid.SetColumnSpan(leftBar, 3); leftBar.FlowDirection = FlowDirection.LeftToRight; }
            if (rivalValue is { } r)
            {
                var rightBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = r, Height = 10, Foreground = UiKit.Brush("#C084FC"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(rightBar, 3); grid.Children.Add(rightBar);
                var right = new TextBlock { Text = $"{r:0.0}", FontSize = UiTokens.FontSection, FontWeight = FontWeight.Bold, Foreground = Tone(r), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(right, 4); grid.Children.Add(right);
            }
            return grid;
        }
        Control Lineup(string title, TacticsScore score, ScoutClub club, ScoutFormation formation, TacticalStyle style)
        {
            var list = new StackPanel { Spacing = UiTokens.SpaceXs, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var pick in score.Picks)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*,70"), ColumnSpacing = UiTokens.SpaceSm };
                row.Children.Add(new TextBlock { Text = pick.Role.Code, FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center });
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                    new TextBlock { Text = pick.Player?.DisplayName ?? Loc.T("Missing player", "Thiếu người"), FontSize = UiTokens.FontBody, Foreground = pick.Player is null ? UiKit.Brush("#F87171") : UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = pick.BackupPlayer is { } bp ? Loc.T($"Backup: {bp.DisplayName} ({pick.Backup:0})", $"Dự bị: {bp.DisplayName} ({pick.Backup:0})") : Loc.T("Backup: none", "Dự bị: không có"), FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis } } };
                Grid.SetColumn(name, 1); row.Children.Add(name);
                var value = new TextBlock { Text = $"{pick.Score:0} {TacticalScout.Grade(pick.Score)}", FontSize = UiTokens.FontBody, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UiKit.Brush(pick.Score >= 75 ? "#4ADE80" : pick.Score >= 55 ? "#FACC15" : "#F87171") };
                ToolTip.SetTip(row, pick.Backup is { } b ? Loc.T($"Best backup for this position: {b:0}", $"Dự bị tốt nhất cho vị trí này: {b:0}") : Loc.T("No backup left for this position", "Không còn dự bị cho vị trí này"));
                Grid.SetColumn(value, 2); row.Children.Add(value);
                list.Children.Add(row);
            }
            var weakest = score.Picks.OrderBy(p => p.Score).First();
            list.Children.Add(ScoutText(Loc.T($"Weakest: {WonderkidRoleGuide.Name(weakest.Role)} ({weakest.Score:0}).", $"Yếu nhất: {WonderkidRoleGuide.Name(weakest.Role)} ({weakest.Score:0}).")));
            var edit = new Button { Content = Loc.T("Edit this lineup in Squad Builder", "Chỉnh đội hình này trong Xếp đội hình"), HorizontalAlignment = HorizontalAlignment.Left, Height = UiTokens.ControlRegular, MinHeight = UiTokens.ControlRegular };
            edit.Click += (_, _) => OpenInSquadBuilder(new SquadPreset(club.Representative, formation.Name, style,
                score.Picks.Where(p => p.Player is not null).ToDictionary(p => p.Slot.Id, p => (p.Player!, p.Role))));
            var radar = new Button { Content = Loc.T("Moneyball Radar", "Radar chuyển nhượng"), HorizontalAlignment = HorizontalAlignment.Left, Height = UiTokens.ControlRegular, MinHeight = UiTokens.ControlRegular, Classes = { "accent" } };
            ToolTip.SetTip(radar, Loc.T("Find affordable transfer targets for the weakest slot", "Tìm mục tiêu chuyển nhượng hợp ngân sách cho vị trí yếu nhất"));
            radar.Click += (_, _) => OpenRecruitmentRadarWindow(club.Representative.Club, weakest.Player, weakest.Slot.Position, weakest.Role, style);
            list.Children.Add(new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm, Margin = new Thickness(0, UiTokens.SpaceSm, 0, 0), Children = { edit, radar } });
            return ConceptUi.Card(title, list);
        }
        static IBrush Tone(double v) => UiKit.Brush(v >= 80 ? "#22C55E" : v >= 70 ? "#84CC16" : v >= 60 ? "#EAB308" : "#F97316");
        static TextBlock Txt(string text, double size = UiTokens.FontControl, bool strong = false, IBrush? brush = null) => new()
        { Text = text, FontSize = size, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal, Foreground = brush ?? UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        // Mini pitch: every slot shows the role score, the chosen player's surname and the role.
        Control Pitch(TacticsScore score)
        {
            const double W = 330, H = 380;
            var canvas = new Canvas { Width = W, Height = H };
            canvas.Children.Add(new Border { Width = W, Height = H, CornerRadius = new CornerRadius(8), Background = UiKit.Brush("#14532D"), BorderBrush = UiKit.Brush("#3F7D55"), BorderThickness = new Thickness(2) });
            var half = new Border { Width = W - 4, Height = 2, Background = UiKit.Brush("#3F7D55") };
            Canvas.SetLeft(half, 2); Canvas.SetTop(half, H / 2 - 1); canvas.Children.Add(half);
            var circle = new Border { Width = 70, Height = 70, CornerRadius = new CornerRadius(35), BorderBrush = UiKit.Brush("#3F7D55"), BorderThickness = new Thickness(2) };
            Canvas.SetLeft(circle, W / 2 - 35); Canvas.SetTop(circle, H / 2 - 35); canvas.Children.Add(circle);
            foreach (var pick in score.Picks)
            {
                string surname = pick.Player?.LastName ?? pick.Player?.DisplayName ?? Loc.T("Missing", "Thiếu");
                var token = new StackPanel { Width = 78, Spacing = 1, Children = {
                    new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Tone(pick.Score), HorizontalAlignment = HorizontalAlignment.Center,
                        Child = new TextBlock { Text = $"{pick.Score:0}", FontSize = UiTokens.FontCaption, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#0B1220"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
                    new TextBlock { Text = surname, FontSize = UiTokens.FontCaption, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = pick.Role.Code, FontSize = UiTokens.FontCaption, Foreground = UiKit.Brush("#BBF7D0"), HorizontalAlignment = HorizontalAlignment.Center } } };
                ToolTip.SetTip(token, $"{pick.Player?.DisplayName ?? "-"}\n{WonderkidRoleGuide.Name(pick.Role)} ({pick.Role.Code}) · {pick.Score:0}/100");
                Canvas.SetLeft(token, Math.Clamp(pick.Slot.X * W - 39, 2, W - 80)); Canvas.SetTop(token, Math.Clamp(pick.Slot.Y * H - 30, 4, H - 64));
                canvas.Children.Add(token);
            }
            return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = 400, Margin = new Thickness(UiTokens.SpaceMd) };
        }
        // Radar of the five metrics; the rival is overlaid in purple.
        Control Radar(TacticsScore own, TacticsScore? other)
        {
            const double S = 280, C = S / 2, R = 88;
            string[] labels = [Loc.T("Attack", "Tấn công"), Loc.T("Midfield", "Tuyến giữa"), Loc.T("Style fit", "Hợp lối đá"), Loc.T("Depth", "Chiều sâu"), Loc.T("Defence", "Phòng ngự")];
            double[] Values(TacticsScore s) => [s.Attack, s.Midfield, s.StyleFit, s.Depth, s.Defence];
            Point At(int i, double r) { double a = -Math.PI / 2 + i * 2 * Math.PI / 5; return new Point(C + r * Math.Cos(a), C + r * Math.Sin(a)); }
            var canvas = new Canvas { Width = S, Height = S };
            foreach (double ring in new[] { .25, .5, .75, 1 })
                canvas.Children.Add(new Avalonia.Controls.Shapes.Polygon { Points = Enumerable.Range(0, 5).Select(i => At(i, R * ring)).ToList(), Stroke = UiKit.Brush("#334155"), StrokeThickness = 1 });
            void Shape(double[] v, string color, string fillColor) => canvas.Children.Add(new Avalonia.Controls.Shapes.Polygon
            { Points = v.Select((x, i) => At(i, R * Math.Clamp(x, 0, 100) / 100)).ToList(), Stroke = UiKit.Brush(color), StrokeThickness = 2, Fill = UiKit.Brush(fillColor) });
            if (other is not null) Shape(Values(other), "#C084FC", "#47C084FC");
            Shape(Values(own), "#38BDF8", "#4738BDF8");
            var v = Values(own);
            for (int i = 0; i < 5; i++)
            {
                var p = At(i, R + 28);
                var label = new StackPanel { Width = 90, Children = { new TextBlock { Text = labels[i], FontSize = UiTokens.FontCaption, Foreground = UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = $"{v[i]:0.0}", FontSize = UiTokens.FontBody, FontWeight = FontWeight.Bold, Foreground = Tone(v[i]), HorizontalAlignment = HorizontalAlignment.Center } } };
                Canvas.SetLeft(label, p.X - 45); Canvas.SetTop(label, p.Y - 16); canvas.Children.Add(label);
            }
            return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = 300, Margin = new Thickness(UiTokens.SpaceSm) };
        }
        Control PointList(IEnumerable<(bool Good, string Text)> items)
        {
            var list = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var (good, text) in items)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = UiTokens.SpaceSm };
                row.Children.Add(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = UiKit.Brush(good ? "#16A34A" : "#CA8A04"), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = good ? "✓" : "!", FontSize = UiTokens.FontBody, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                var label = Txt(text); Grid.SetColumn(label, 1); row.Children.Add(label);
                list.Children.Add(row);
            }
            return list;
        }
        int renderVersion = 0;
        int selectedTab = 0;
        void Render()
        {
            if (suppressRender) return;
            int version = ++renderVersion;
            if (mine.GetClub() is not { } ownClub) { result.Content = ScreenLayout.Empty(Loc.T("Pick your team", "Chọn đội của bạn"), Loc.T("Pick a tactic in step 1, then your team in step 2 to get a rating.", "Chọn chiến thuật ở bước 1, rồi chọn đội ở bước 2 để chấm điểm.")); return; }
            if (!squads.TryGetValue(ownClub.Representative.Club!.Address, out var ownSquad)) return;
            bool useBestRoles = bestRolesToggle.IsChecked == true;
            var own = RateTactics(ownSquad, mine.GetFormation(), mine.GetStyle(), useBestRoles);
            var rivalClub = rival.GetClub();
            var other = rivalClub is not null && squads.TryGetValue(rivalClub.Representative.Club!.Address, out var rivalSquad)
                ? RateTactics(rivalSquad, rival.GetFormation(), rival.GetStyle())
                : null;

            // Hero: one number that answers "how well does this setup fit my squad".
            string grade = TacticalScout.Grade(own.Overall);
            string context = $"{mine.GetFormation().Name} · {StyleName(mine.GetStyle())}"
                + (useBestRoles ? $" · {Loc.T("Best role/slot", "Tối ưu vai trò")}" : "")
                + (ownClub.Representative.DivisionName is { Length: > 0 } div ? $" · {div}" : "");
            var hero = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(UiTokens.SpaceXl, UiTokens.SpaceLg), BorderBrush = UiKit.Brush("#1E3A5F"), BorderThickness = new Thickness(1),
                Background = ConceptUi.Surface("#1E293B", "#0F2238"),
                Child = new StackPanel { Spacing = UiTokens.SpaceXs, Children = {
                    Txt(ownClub.Name, UiTokens.FontTitle, true, UiKit.TextPrimary),
                    Txt(context, UiTokens.FontBody, false, UiKit.TextMuted),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceMd, Margin = new Thickness(0, UiTokens.SpaceSm, 0, 0), Children = {
                        new TextBlock { Text = $"{own.Overall:0.0}", FontSize = 44, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary },
                        new Border { CornerRadius = new CornerRadius(6), Background = Tone(own.Overall), Padding = new Thickness(UiTokens.SpaceMd, 2), VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock { Text = grade, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#0B1220") } } } },
                    Txt(Loc.T("Overall tactical fit", "Độ phù hợp chiến thuật tổng thể"), UiTokens.FontControl),
                    new TextBlock { Text = other is null ? $"{ownClub.Name}: {own.Overall:0.0} · {grade}" : $"{ownClub.Name} {own.Overall:0.0} – {other.Overall:0.0} {rivalClub!.Name}",
                        FontSize = UiTokens.FontBody, Foreground = other is null ? UiKit.TextMuted : UiKit.Brush("#C084FC"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, UiTokens.SpaceSm, 0, 0) } } },
            };
            var bars = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd), Children = {
                Bar(Loc.T("Attack", "Tấn công"), own.Attack, other?.Attack), Bar(Loc.T("Midfield", "Tuyến giữa"), own.Midfield, other?.Midfield), Bar(Loc.T("Defence", "Phòng ngự"), own.Defence, other?.Defence),
                Bar(Loc.T("Style fit", "Hợp lối đá"), own.StyleFit, other?.StyleFit), Bar(Loc.T("Bench depth", "Chiều sâu băng ghế"), own.Depth, other?.Depth) } };

            // Verdict: strengths (✓) and things to watch (!), each tied to a number shown on the page.
            var points = new List<(bool Good, string Text)>();
            var lines = new[] { (Name: Loc.T("attack", "tấn công"), Value: own.Attack), (Name: Loc.T("midfield", "tuyến giữa"), Value: own.Midfield), (Name: Loc.T("defence", "phòng ngự"), Value: own.Defence) };
            var best = lines.MaxBy(l => l.Value); var worst = lines.MinBy(l => l.Value);
            points.Add((true, Loc.T($"Strongest line: {best.Name} ({best.Value:0.0}).", $"Tuyến mạnh nhất: {best.Name} ({best.Value:0.0}).")));
            if (worst.Value < best.Value - 3) points.Add((false, Loc.T($"Weakest line: {worst.Name} ({worst.Value:0.0}).", $"Tuyến yếu nhất: {worst.Name} ({worst.Value:0.0}).")));
            string styleName = StyleName(mine.GetStyle()).ToLowerInvariant();
            points.Add(own.StyleFit >= 60 ? (true, Loc.T($"The XI suits the {styleName} style ({own.StyleFit:0.0}).", $"Đội hình hợp lối {styleName} ({own.StyleFit:0.0})."))
                : (false, Loc.T($"The XI doesn't suit the {styleName} style ({own.StyleFit:0.0}): see Improvements.", $"Đội hình chưa hợp lối {styleName} ({own.StyleFit:0.0}): xem tab Gợi ý cải thiện.")));
            points.Add(own.Depth >= 60 ? (true, Loc.T($"Solid bench depth ({own.Depth:0.0}).", $"Băng ghế dự bị ổn ({own.Depth:0.0})."))
                : (false, Loc.T($"Thin bench ({own.Depth:0.0}): injuries will hurt.", $"Băng ghế mỏng ({own.Depth:0.0}): dễ hụt người khi chấn thương.")));
            if (other is not null)
                foreach (var (name, a, b) in new[] { (Loc.T("attack", "tấn công"), own.Attack, other.Attack), (Loc.T("midfield", "tuyến giữa"), own.Midfield, other.Midfield), (Loc.T("defence", "phòng ngự"), own.Defence, other.Defence) })
                    if (Math.Abs(a - b) >= 3) points.Add(a > b ? (true, Loc.T($"Stronger than {rivalClub!.Name} in {name} (+{a - b:0}).", $"Nhỉnh hơn {rivalClub!.Name} ở {name} (+{a - b:0}).")) : (false, Loc.T($"{rivalClub!.Name} is stronger in {name} (+{b - a:0}).", $"{rivalClub!.Name} nhỉnh hơn ở {name} (+{b - a:0}).")));
            var top = new AdaptiveColumns { MaximumColumns = 3, MinimumColumnWidth = 300, Gap = UiTokens.SpaceMd, Children = {
                hero, ConceptUi.Card(other is null ? Loc.T("Rating by line", "Chấm điểm theo tuyến") : Loc.T("You (blue) – rival (purple)", "Bạn (xanh) – đối thủ (tím)"), bars),
                ConceptUi.Card(Loc.T("Key verdict", "Nhận định chính"), PointList(points)) } };

            // Overview tab.
            var roleFit = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var pick in own.Picks.OrderByDescending(p => p.Score))
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,*,40"), ColumnSpacing = UiTokens.SpaceMd };
                row.Children.Add(new StackPanel { Children = { Txt($"{pick.Role.Code} · {WonderkidRoleGuide.Name(pick.Role)}", UiTokens.FontBody, true, UiKit.TextPrimary), Txt(pick.Player?.DisplayName ?? Loc.T("Missing player", "Thiếu người"), UiTokens.FontCaption, false, UiKit.TextMuted) } });
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = pick.Score, Height = 8, Foreground = Tone(pick.Score), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, 1); row.Children.Add(bar);
                var value = Txt($"{pick.Score:0}", UiTokens.FontControl, true, Tone(pick.Score)); value.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(value, 2); row.Children.Add(value);
                roleFit.Children.Add(row);
            }
            var benchmark = new ContentControl { Content = Txt(Loc.T("Comparing with the league…", "Đang so với các đội cùng giải…"), UiTokens.FontBody, false, UiKit.TextMuted), Margin = new Thickness(UiTokens.SpaceMd) };
            var overview = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 340, Gap = UiTokens.SpaceMd, Children = {
                ConceptUi.Card(Loc.T($"Lineup & roles ({mine.GetFormation().Name})", $"Đội hình & vai trò ({mine.GetFormation().Name})"), Pitch(own)),
                ConceptUi.Card(Loc.T("Role fit (best first)", "Độ hợp vai trò (cao xuống thấp)"), roleFit),
                ConceptUi.Card(Loc.T("Tactical radar", "Radar năng lực chiến thuật"), Radar(own, other)),
                ConceptUi.Card(Loc.T("Against the league", "So với các đội cùng giải"), benchmark) } };

            if (backend.Data is { } liveData && liveData.Session.TeamTactics.IsSupported)
            {
                var familiarityHost = new ContentControl
                {
                    Content = Txt(Loc.T("Reading live tactical familiarity…", "Đang đọc độ quen chiến thuật trực tiếp…"), UiTokens.FontBody, false, UiKit.TextMuted),
                    Margin = new Thickness(UiTokens.SpaceMd),
                };
                overview.Children.Add(ConceptUi.Card(Loc.T("Live tactical familiarity", "Độ quen chiến thuật trực tiếp"), familiarityHost));
                ulong teamAddr = ownClub.Representative.PlayingTeamAddress is { } directTeam && directTeam != 0
                    ? directTeam
                    : ownSquad.GroupBy(p => p.PlayingTeamAddress ?? 0).Where(g => g.Key != 0).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
                if (teamAddr == 0)
                {
                    familiarityHost.Content = Txt(Loc.T("Team address unavailable for this club.", "Chưa có địa chỉ đội bóng cho CLB này."), 12.5, false, UiKit.TextMuted);
                }
                else
                {
                    var session = liveData.Session;
                    _ = Task.Run(() => (Areas: session.TeamTactics.Read(teamAddr, ownSquad), Roles: session.TeamTactics.ReadRoles(ownSquad, teamAddr)))
                        .ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        {
                            if (version != renderVersion) return;
                            if (task.Status != TaskStatus.RanToCompletion || task.Result.Areas is not { } areas)
                            {
                                familiarityHost.Content = Txt(Loc.T("Live tactical familiarity unavailable for this team.", "Chưa đọc được độ quen chiến thuật trực tiếp cho đội này."), 12.5, false, UiKit.TextMuted);
                                return;
                            }
                            var famList = new StackPanel { Spacing = UiTokens.SpaceSm };
                            string roleSummary = task.Result.Roles is { } rolePct ? $" · {Loc.T("Position/Role", "Vị trí/Vai trò")}: {rolePct}%" : "";
                            famList.Children.Add(Txt(Loc.T($"Squad average familiarity: {areas.Average():0}%{roleSummary}", $"Độ quen chiến thuật TB đội: {areas.Average():0}%{roleSummary}"), UiTokens.FontBody, true, UiKit.TextPrimary));
                            foreach (var (_, name, list) in TeamTacticalUnderstanding.Bars)
                                famList.Children.Add(Bar(Loc.S(name), areas[list], null));
                            familiarityHost.Content = famList;
                        }));
                }
            }

            // Head-to-head tab.
            Control headToHead;
            if (other is null)
            {
                headToHead = ScreenLayout.Empty(Loc.T("No opponent yet", "Chưa chọn đội so sánh"), Loc.T("Type an opponent in the left panel to compare area by area.", "Gõ tên đối thủ ở khung bên trái để so từng khu vực."));
            }
            else
            {
                var duels = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd) };
                void Duel(string label, string mineSide, double a, string otherSide, double b)
                {
                    double edge = a - b;
                    string call = Math.Abs(edge) < 3 ? Loc.T("Balanced", "Cân bằng") : edge > 0 ? Loc.T($"Your edge +{edge:0}", $"Bạn lợi thế +{edge:0}") : Loc.T($"Behind {edge:0}", $"Bất lợi {edge:0}");
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = UiTokens.SpaceMd };
                    grid.Children.Add(new StackPanel { Spacing = UiTokens.SpaceXs, Children = { Txt(label, UiTokens.FontControl, true, UiKit.TextPrimary), Txt($"{mineSide} {a:0.0} vs {otherSide} {b:0.0}", UiTokens.FontBody, false, UiKit.TextMuted) } });
                    var tag = Txt(call, UiTokens.FontControl, true, UiKit.Brush(Math.Abs(edge) < 3 ? "#FACC15" : edge > 0 ? "#4ADE80" : "#F87171"));
                    Grid.SetColumn(tag, 1); grid.Children.Add(tag); duels.Children.Add(grid);
                }
                Duel(Loc.T("When you attack", "Khi bạn tấn công"), Loc.T("Your attack", "Hàng công của bạn"), own.Attack, Loc.T("rival defence", "hàng thủ đối thủ"), other.Defence);
                Duel(Loc.T("When the rival attacks", "Khi đối thủ tấn công"), Loc.T("Your defence", "Hàng thủ của bạn"), own.Defence, Loc.T("rival attack", "hàng công đối thủ"), other.Attack);
                Duel(Loc.T("Midfield battle", "Tranh chấp tuyến giữa"), Loc.T("Your midfield", "Tuyến giữa của bạn"), own.Midfield, Loc.T("rival midfield", "tuyến giữa đối thủ"), other.Midfield);
                Duel(Loc.T("Subs & injuries", "Thay người & chấn thương"), Loc.T("Your bench", "Dự bị của bạn"), own.Depth, Loc.T("rival bench", "dự bị đối thủ"), other.Depth);

                var scouted = rival.GetScoutedCoach();
                var rivalProfile = new CounterRivalProfile(
                    rival.GetFormation(),
                    rival.GetStyle(),
                    other.Defence,
                    other.Midfield,
                    other.Attack,
                    other.Picks.Select(p => new CounterLineupSlot(p.Slot.Position, p.Role.Code, p.Player, p.Score)).ToArray(),
                    scouted?.Coach,
                    scouted?.Tendencies,
                    scouted?.Read);
                var counter = CounterTacticAdvisor.Analyze(
                    ownSquad,
                    rivalProfile,
                    (sq, f, s) =>
                    {
                        var sc = RateTactics(sq, f, s, useBestRoles);
                        return new TacticalSetupRating(sc.Defence, sc.Midfield, sc.Attack, sc.Overall, sc.StyleFit, sc.Depth);
                    });

                var advisorBody = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd) };
                if (counter.BestSetup is { } bestSetup)
                {
                    var apply = new Button
                    {
                        Content = Loc.T("Apply to my tactic", "Áp dụng cho chiến thuật của tôi"),
                        Height = UiTokens.ControlRegular,
                        MinHeight = UiTokens.ControlRegular,
                        Classes = { "accent" },
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    apply.Click += (_, _) => mine.Set(bestSetup.Formation.Name, bestSetup.Style);
                    var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = UiTokens.SpaceMd };
                    header.Children.Add(new StackPanel
                    {
                        Spacing = UiTokens.SpaceXs,
                        Children =
                        {
                            Txt($"{bestSetup.Formation.Name} · {StyleName(bestSetup.Style)} ({bestSetup.MatchupScore:0.0})", UiTokens.FontSection, true, UiKit.Brush("#38BDF8")),
                            Txt(Loc.T($"Squad {bestSetup.SquadOverall:0.0} · Style {bestSetup.StyleFit:0.0} · Tactical edge {bestSetup.CounterBonus:+0.0;-0.0;0.0}",
                                $"Đội hình {bestSetup.SquadOverall:0.0} · Lối đá {bestSetup.StyleFit:0.0} · Lợi thế chiến thuật {bestSetup.CounterBonus:+0.0;-0.0;0.0}"), UiTokens.FontBody, false, UiKit.TextMuted),
                        },
                    });
                    Grid.SetColumn(apply, 1);
                    header.Children.Add(apply);
                    advisorBody.Children.Add(header);
                    advisorBody.Children.Add(Txt(Loc.T(counter.SummaryEn, counter.SummaryVi), UiTokens.FontBody, false, UiKit.TextSecondary));
                    foreach (var reason in bestSetup.Reasons)
                        advisorBody.Children.Add(Txt($"• {Loc.T(reason.En, reason.Vi)}", UiTokens.FontBody, false, UiKit.TextSecondary));
                }
                else
                {
                    advisorBody.Children.Add(Txt(Loc.T(counter.SummaryEn, counter.SummaryVi), UiTokens.FontBody, false, UiKit.TextMuted));
                }

                advisorBody.Children.Add(Txt(Loc.T("Detected rival weaknesses", "Điểm yếu đối thủ phát hiện được"), UiTokens.FontBody, true, UiKit.TextPrimary));
                if (counter.Weaknesses.Count == 0)
                {
                    advisorBody.Children.Add(Txt(Loc.T("No glaring tactical weakness detected; setup prioritizes squad fit.", "Chưa phát hiện điểm yếu rõ rệt; ưu tiên độ phù hợp nhân sự đội bạn."), UiTokens.FontBody, false, UiKit.TextMuted));
                }
                else
                {
                    var weaknessPoints = counter.Weaknesses.Select(w => (Good: w.Severity <= 1, Text: Loc.T(w.En, w.Vi)));
                    advisorBody.Children.Add(PointList(weaknessPoints));
                }

                var duelGrid = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 340, Gap = UiTokens.SpaceMd, Children = {
                    ConceptUi.Card(Loc.T("Head to head by area", "Đối đầu từng khu vực"), duels),
                    ConceptUi.Card($"{rivalClub!.Name} · {rival.GetFormation().Name}", Pitch(other)) } };
                headToHead = new StackPanel { Spacing = UiTokens.SpaceMd, Children = {
                    duelGrid,
                    ConceptUi.Card(Loc.T("Counter-tactic advisor", "Tư vấn khắc chế đối thủ"), advisorBody) } };
            }

            // Improvements tab: concrete next steps, then the style and formation rankings behind them.
            var styles = Enum.GetValues<TacticalStyle>().Select(s => (Style: s, Score: RateTactics(ownSquad, mine.GetFormation(), s, useBestRoles))).OrderByDescending(x => x.Score.StyleFit).ToArray();
            var formations = ScoutFormations.All.Select(f => (Formation: f, Score: RateTactics(ownSquad, f, mine.GetStyle(), useBestRoles))).OrderByDescending(x => x.Score.Overall).ToArray();
            var tips = new List<(bool Good, string Text)>();
            foreach (var weak in own.Picks.Where(p => p.Score < 70).OrderBy(p => p.Score).Take(3))
                tips.Add((false, Loc.T($"Strengthen {WonderkidRoleGuide.Name(weak.Role)} ({weak.Role.Code}): the best option scores {weak.Score:0}. Search it in Squad Builder.", $"Bổ sung {WonderkidRoleGuide.Name(weak.Role)} ({weak.Role.Code}): người tốt nhất chỉ đạt {weak.Score:0}. Tìm thêm trong Xếp đội hình.")));
            if (formations[0].Formation.Name != mine.GetFormation().Name && formations[0].Score.Overall - own.Overall >= 1)
                tips.Add((true, Loc.T($"Try {formations[0].Formation.Name}: {formations[0].Score.Overall:0.0} (+{formations[0].Score.Overall - own.Overall:0.0}).", $"Cân nhắc sơ đồ {formations[0].Formation.Name}: {formations[0].Score.Overall:0.0} (+{formations[0].Score.Overall - own.Overall:0.0}).")));
            if (styles[0].Style != mine.GetStyle() && styles[0].Score.StyleFit - own.StyleFit >= 2)
                tips.Add((true, Loc.T($"The {StyleName(styles[0].Style)} style suits the XI better ({styles[0].Score.StyleFit:0.0}).", $"Lối {StyleName(styles[0].Style)} hợp đội hình hơn ({styles[0].Score.StyleFit:0.0}).")));
            if (own.Depth < 60) tips.Add((false, Loc.T("Add cover where the backups are weakest (see Lineup details).", "Bổ sung dự bị cho các vị trí có người thay yếu (xem tab Đội hình chi tiết).")));
            if (tips.Count == 0) tips.Add((true, Loc.T("This setup already fits the squad well.", "Cách xếp này đã khá hợp với đội.")));
            var styleList = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var (s, score) in styles) styleList.Children.Add(Bar(StyleName(s), score.StyleFit, null));
            var formationList = new StackPanel { Spacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd) };
            foreach (var (f, score) in formations) formationList.Children.Add(Bar(f.Name, score.Overall, null));
            var weakestOwn = own.Picks.OrderBy(p => p.Score).First();
            var improveRadar = new Button
            {
                Content = Loc.T("Moneyball Radar", "Radar chuyển nhượng"),
                Height = UiTokens.ControlCompact,
                MinHeight = UiTokens.ControlCompact,
                Classes = { "accent" },
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(UiTokens.SpaceMd, 0, UiTokens.SpaceMd, UiTokens.SpaceMd),
            };
            ToolTip.SetTip(improveRadar, Loc.T($"Scout affordable replacements for {WonderkidRoleGuide.Name(weakestOwn.Role)}", $"Tìm người thay hợp ngân sách cho {WonderkidRoleGuide.Name(weakestOwn.Role)}"));
            improveRadar.Click += (_, _) => OpenRecruitmentRadarWindow(ownClub.Representative.Club, weakestOwn.Player, weakestOwn.Slot.Position, weakestOwn.Role, mine.GetStyle());
            var suggestionsBody = new StackPanel { Spacing = UiTokens.SpaceXs, Children = { PointList(tips), improveRadar } };
            var improve = new StackPanel { Spacing = UiTokens.SpaceMd, Children = {
                ConceptUi.Card(Loc.T("Suggestions", "Khuyến nghị"), suggestionsBody),
                new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = UiTokens.SpaceMd, Children = {
                    ConceptUi.Card(Loc.T("Styles that suit your team best", "Lối đá hợp nhất với đội của bạn"), styleList), ConceptUi.Card(Loc.T("Formations that suit your team best", "Sơ đồ hợp nhất với đội của bạn"), formationList) } } } };

            var lineups = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = UiTokens.SpaceMd, Children = { Lineup(Loc.T($"Strongest XI · {ownClub.Name}", $"Đội hình mạnh nhất · {ownClub.Name}"), own, ownClub, mine.GetFormation(), mine.GetStyle()) } };
            if (other is not null) lineups.Children.Add(Lineup(Loc.T($"Strongest XI · {rivalClub!.Name}", $"Đội hình mạnh nhất · {rivalClub!.Name}"), other, rivalClub!, rival.GetFormation(), rival.GetStyle()));

            var tabs = new TabControl
            {
                ItemsSource = new[] {
                    new TabItem { Header = Loc.T("Overview", "Tổng quan"), Content = overview },
                    new TabItem { Header = Loc.T("Head to head", "Đối đầu"), Content = headToHead },
                    new TabItem { Header = Loc.T("Improvements", "Gợi ý cải thiện"), Content = improve },
                    new TabItem { Header = Loc.T("Lineup details", "Đội hình chi tiết"), Content = lineups } },
                SelectedIndex = Math.Clamp(selectedTab, 0, 3),
            };
            tabs.SelectionChanged += (_, _) => { if (tabs.SelectedIndex >= 0) selectedTab = tabs.SelectedIndex; };
            result.Content = new StackPanel { Spacing = UiTokens.SpaceMd, Children = { top, tabs,
                ScoutText(Loc.T("Score = average role score of the strongest XI the tool picks from the club's players. Formation and style are set by you (or from a .fmf file name): the formation/roles used in the save can't be read yet. Not a match prediction.", "Điểm = trung bình điểm vai trò của đội hình mạnh nhất do tool tự xếp từ cầu thủ trong CLB. Sơ đồ và lối đá do bạn chọn (hoặc lấy từ tên file .fmf) vì tool chưa đọc được sơ đồ/vai trò trong save. Không phải dự đoán kết quả trận đấu.")) } };

            // League benchmark runs off the UI thread: every club in the same division, rated with the same formation and style.
            ulong? ownDivAddress = ownClub.Representative.Division is { Address: not 0 } ownDiv ? ownDiv.Address : null;
            string division = ownClub.Representative.DivisionName;
            if (ownDivAddress is null && division.Length == 0) { benchmark.Content = Txt(Loc.T("The club's league isn't known.", "Chưa biết CLB đá ở giải nào."), UiTokens.FontBody, false, UiKit.TextMuted); return; }
            var peers = clubs.Where(c =>
            {
                if (!squads.ContainsKey(c.Representative.Club!.Address)) return false;
                if (ownDivAddress is { } addr)
                    return c.Representative.Division?.Address == addr;
                return c.Representative.DivisionName == division;
            }).ToArray();
            var formationNow = mine.GetFormation(); var styleNow = mine.GetStyle(); ulong ownAddress = ownClub.Representative.Club!.Address;
            _ = Task.Run(() => peers.Select(c => (Club: c, Score: c.Representative.Club!.Address == ownAddress ? own : RateTactics(squads[c.Representative.Club!.Address], formationNow, styleNow, useBestRoles))).ToArray())
                .ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (version != renderVersion || task.Status != TaskStatus.RanToCompletion) return;
                    var rated = task.Result;
                    var list = new StackPanel { Spacing = UiTokens.SpaceSm };
                    list.Children.Add(Txt(Loc.T($"{division} · {rated.Length} clubs, all rated with {formationNow.Name} · {StyleName(styleNow)}", $"{division} · {rated.Length} CLB, cùng chấm với {formationNow.Name} · {StyleName(styleNow)}"), UiTokens.FontCaption, false, UiKit.TextMuted));
                    foreach (var (label, metric) in new (string, Func<TacticsScore, double>)[] { (Loc.T("Overall", "Tổng thể"), s => s.Overall), (Loc.T("Attack", "Tấn công"), s => s.Attack), (Loc.T("Midfield", "Tuyến giữa"), s => s.Midfield), (Loc.T("Defence", "Phòng ngự"), s => s.Defence), (Loc.T("Bench depth", "Chiều sâu"), s => s.Depth) })
                    {
                        int rank = 1 + rated.Count(r => metric(r.Score) > metric(own));
                        double share = rated.Length <= 1 ? 0 : (rank - 1) / (double)(rated.Length - 1);
                        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,90"), ColumnSpacing = UiTokens.SpaceMd };
                        row.Children.Add(Txt(label, UiTokens.FontBody, false, UiKit.TextPrimary));
                        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = 1 - share, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                            Foreground = UiKit.Brush(share <= .25 ? "#22C55E" : share <= .5 ? "#84CC16" : share <= .75 ? "#EAB308" : "#F97316") };
                        Grid.SetColumn(bar, 1); row.Children.Add(bar);
                        var place = Txt(Loc.T($"#{rank}/{rated.Length}", $"Hạng {rank}/{rated.Length}"), UiTokens.FontBody, true, UiKit.TextPrimary); place.HorizontalAlignment = HorizontalAlignment.Right;
                        Grid.SetColumn(place, 2); row.Children.Add(place);
                        list.Children.Add(row);
                    }
                    benchmark.Content = list;
                }));
        }
        requestRender = Render;
        mine.OnChange(Render); rival.OnChange(Render);
        bestRolesToggle.IsCheckedChanged += (_, _) => Render();
        mine.OnChange(() => step1.Done(mine.GetClub() is not null));
        rival.OnChange(() => { var has = rival.GetClub() is not null; rivalTactic.IsVisible = has; step3.Done(has); });
        var communityPanel = CommunityTacticsPanel((formation, style) => mine.Set(formation, style));
        communityPanel.IsVisible = false; communityHost = communityPanel;
        browse.Click += (_, _) =>
        {
            communityPanel.IsVisible = !communityPanel.IsVisible;
            browse.Content = communityPanel.IsVisible ? Loc.T("Hide community library", "Ẩn thư viện cộng đồng") : Loc.T("Community library", "Thư viện cộng đồng");
            if (communityPanel.IsVisible) communityPanel.BringIntoView();
        };
        Render();
        var steps = new Grid { Name = "TacticsSetupSteps", ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = UiTokens.SpaceMd };
        steps.Children.Add(step2.Step);
        Grid.SetColumn(step1.Step, 1); steps.Children.Add(step1.Step);
        Grid.SetColumn(step3.Step, 2); steps.Children.Add(step3.Step);
        var toggleSetup = new Button
        {
            Content = Loc.T("Hide setup", "Ẩn thiết lập"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            VerticalAlignment = VerticalAlignment.Top,
        };
        toggleSetup.Click += (_, _) =>
        {
            steps.IsVisible = !steps.IsVisible;
            toggleSetup.Content = steps.IsVisible
                ? Loc.T("Hide setup", "Ẩn thiết lập")
                : Loc.T("Show setup", "Hiện thiết lập");
        };
        var headerRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = UiTokens.SpaceMd };
        headerRow.Children.Add(ScreenLayout.Heading("Tactics Rating", Loc.T("Rate a lineup by formation and style, against a rival or any team in the save.", "Chấm điểm đội hình theo sơ đồ và lối đá, so với đối thủ hay bất kỳ đội nào trong save.")));
        Grid.SetColumn(toggleSetup, 1);
        headerRow.Children.Add(toggleSetup);
        return new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(0, UiTokens.SpaceMd), Children = {
            headerRow,
            steps,
            communityPanel,
            result } };
    }
}
