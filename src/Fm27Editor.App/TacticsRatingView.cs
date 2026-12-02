using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Tactics Rating: the best XI a club can field in a chosen formation and style, rated by line, style fit and depth, and set
/// beside an opponent. Formation and style are chosen by hand because the save's active formation and roles are not read.
/// </summary>
public sealed partial class MainWindow
{
    readonly ContentControl tacticsRatingModule = new();
    IReadOnlyList<object>? tacticsRatingRows;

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
    internal static TacticsScore RateTactics(IReadOnlyList<PlayerRecord> squad, ScoutFormation formation, TacticalStyle style)
    {
        var used = new HashSet<ulong>();
        var scored = formation.Slots.Select(slot =>
        {
            var role = RoleScores.All.Single(r => r.Code == slot.RoleCode);
            var options = squad.Select(p => (Player: p, Score: TacticalScout.Rate(p, role, slot.Position, style).Score)).OrderByDescending(o => o.Score).ToArray();
            return (Slot: slot, Role: role, Options: options);
        }).OrderBy(s => s.Options.Count(o => o.Score >= 65)).ToArray();
        var picks = new List<SlotPick>();
        foreach (var (slot, role, options) in scored)
        {
            var best = options.FirstOrDefault(o => !used.Contains(o.Player.Address));
            if (best.Player is { } chosen) used.Add(chosen.Address);
            picks.Add(new(slot, role, best.Player, best.Player is null ? 0 : best.Score, null));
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
        if (tacticsRatingModule.Content is not null && ReferenceEquals(rows, tacticsRatingRows)) return;
        tacticsRatingRows = rows;
        tacticsRatingModule.Content = ScoutPlayers().Count == 0
            ? new Border { Padding = new Thickness(20), Child = ScoutText(Loc.T("Load game data to rate tactics.", "Tải dữ liệu Game để chấm điểm chiến thuật.")) }
            : new ScrollViewer { Content = TacticsRatingPanel(), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    Control TacticsRatingPanel()
    {
        var all = ScoutPlayers().Where(p => p.Gender != Fm27Editor.Core.Offsets.Gender.Women && p.Club is not null).ToArray();
        var clubs = all.GroupBy(p => p.Club!.Address).Select(g => new ScoutClub(g.First().ClubName, g.First())).OrderBy(c => c.Name).ToArray();
        var squads = all.GroupBy(p => p.Club!.Address).ToDictionary(g => g.Key, g => (IReadOnlyList<PlayerRecord>)g.ToArray());

        Control? communityHost = null;
        // Opponent scouting: the club's first-team head coach, his preferred formation and the style, instructions and roles his
        // tactical preferences and tendencies point to. The save is only read; the live tactic object is not decoded.
        Control? CoachScout(ScoutClub club, ComboBox formation, ComboBox style)
        {
            Control Line(string text, IBrush brush) => new TextBlock { Text = text, FontSize = 12.5, Foreground = brush, TextWrapping = TextWrapping.Wrap };
            try
            {
                if (backend.Data is not { } data || club.Representative.Club is not { } info) return null;
                var coach = Fm27Editor.Core.Staff.StaffFormations.FirstTeamCoach(data.Staff, info.Address, club.Name);
                if (coach is null) return Line(Loc.T("No head coach found for this club; set the tactic by hand.", "Không tìm thấy HLV trưởng của đội này, hãy tự chọn chiến thuật."), UiKit.TextSecondary);
                var box = new StackPanel { Spacing = 6 };
                box.Children.Add(new TextBlock { Text = Loc.T($"Coach: {coach.DisplayName}", $"HLV: {coach.DisplayName}"), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary });
                var codes = data.Session.StaffFormations.Read(coach);
                var code = codes[0] != 0 ? codes[0] : codes[1];
                var fmName = Fm27Editor.Core.Staff.StaffFormations.Codes.FirstOrDefault(c => c.Code == code && c.Code != 0).Name;
                if (fmName is not null && ScoutFormations.FromFmName(fmName) is { } hit)
                {
                    formation.SelectedItem = hit.Formation.Name;
                    box.Children.Add(Line(hit.Exact ? Loc.T($"Formation: {fmName}", $"Sơ đồ: {fmName}")
                        : Loc.T($"Formation: {fmName} (rated as {hit.Formation.Name})", $"Sơ đồ: {fmName} (chấm theo {hit.Formation.Name})"), UiKit.TextSecondary));
                }
                else box.Children.Add(Line(Loc.T("Preferred formation unreadable; pick it by hand.", "Chưa đọc được sơ đồ ưa thích, hãy tự chọn."), UiKit.TextSecondary));
                var read = Fm27Editor.Core.Staff.CoachTactics.Infer(coach, data.Session.StaffTendencies.Read(coach));
                style.SelectedItem = read.Style;
                box.Children.Add(Line(Loc.T($"Style: {StyleName(read.Style)}", $"Lối đá: {StyleName(read.Style)}"), UiKit.TextSecondary));
                void Group(string title, IReadOnlyList<Fm27Editor.Core.Staff.CoachTacticLine> items, int take)
                {
                    if (items.Count == 0) return;
                    box.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, Margin = new Thickness(0, 4, 0, 0) });
                    foreach (var item in items.Take(take))
                        box.Children.Add(Line($"• {Loc.T(item.En, item.Vi)} ({item.Strength}/20)", UiKit.TextSecondary));
                }
                Group(Loc.T("Likely team instructions", "Chỉ đạo đội có thể dùng"), read.Instructions, 7);
                Group(Loc.T("Likely key roles", "Vai trò chủ chốt có thể dùng"), read.Roles, 4);
                box.Children.Add(new TextBlock { Text = Loc.T("Forecast from the coach's preferences and habits in the save, not his live match tactic.", "Dự đoán từ thiên hướng và thói quen của HLV trong save, không phải chiến thuật đang dùng trong trận."), FontSize = 11, FontStyle = FontStyle.Italic, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap });
                return new Border { Background = UiKit.Brush("#0B1A2C"), BorderBrush = UiKit.Brush("#1E3A5F"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = box };
            }
            catch (Exception ex) { return Line(UserMessage.For(ex), UiKit.TextSecondary); }
        }
        (Control Step, Action<bool> Done) StepCard(int n, string title, string hint, Control body)
        {
            var num = new TextBlock { Text = n.ToString(), FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var dot = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = UiKit.Brush("#1D4ED8"), Child = num };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { dot, new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center } } };
            var card = new Border
            {
                Background = UiKit.Brush("#0F2238"), BorderBrush = UiKit.Brush("#1E3A5F"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12),
                Child = new StackPanel { Spacing = 10, Children = { head, new TextBlock { Text = hint, FontSize = 12, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap }, body } },
            };
            return (card, done =>
            {
                num.Text = done ? "✓" : n.ToString();
                dot.Background = UiKit.Brush(done ? "#15803D" : "#1D4ED8");
                card.BorderBrush = UiKit.Brush(done ? "#166534" : "#1E3A5F");
            });
        }
        static TextBlock Or() => new() { Text = Loc.T("or", "hoặc"), FontSize = 12, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
        (AutoCompleteBox Club, Control Note, ComboBox Formation, ComboBox Style, Func<ScoutClub?> GetClub, Func<ScoutFormation> GetFormation, Func<TacticalStyle> GetStyle, Action<Action> OnChange, Action<string, TacticalStyle> Set) Side(bool scoutCoach)
        {
            var club = new AutoCompleteBox { ItemsSource = clubs, Watermark = Loc.T("Type a club name…", "Gõ tên CLB…"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 220 };
            var formation = new ComboBox { ItemsSource = ScoutFormations.All.Select(f => f.Name).ToArray(), SelectedIndex = 0, MinWidth = 110 };
            var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 180 };
            style.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticalStyle>((s, _) => new TextBlock { Text = StyleName(s) });
            var note = new ContentControl { IsVisible = false };
            if (scoutCoach)
                club.SelectionChanged += (_, _) =>
                {
                    note.Content = club.SelectedItem is ScoutClub picked ? CoachScout(picked, formation, style) : null;
                    note.IsVisible = note.Content is not null;
                };
            return (club, note, formation, style, () => club.SelectedItem as ScoutClub, () => ScoutFormations.All.Single(f => f.Name == (string)formation.SelectedItem!), () => (TacticalStyle)style.SelectedItem!,
                changed => { club.SelectionChanged += (_, _) => changed(); formation.SelectionChanged += (_, _) => changed(); style.SelectionChanged += (_, _) => changed(); },
                (name, s) => { formation.SelectedItem = name; style.SelectedItem = s; });
        }
        Button LoadFmfButton(ComboBox formation, TextBlock status)
        {
            var b = new Button { Content = Loc.T("Load tactic (.fmf)…", "Tải chiến thuật (.fmf)…"), MinHeight = 32 };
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
        var mineButton = new Button { Content = Loc.T("My team", "Đội của tôi"), MinHeight = 32, Classes = { "accent" } };
        mineButton.Click += async (_, _) =>
        {
            mineButton.IsEnabled = false;
            void Say(string s) { mineStatus.Text = s; mineStatus.IsVisible = s.Length > 0; }
            try
            {
                if (backend.Data is not { } data) { Say(Loc.T("Load game data first.", "Tải dữ liệu Game trước đã.")); return; }
                var managed = await Task.Run(() => ReadCurrentHumanManagers(data.Session).Where(m => m.Club is not null).Select(m => m.Club!.Address).ToHashSet());
                var owned = clubs.Where(c => managed.Contains(c.Representative.Club!.Address)).ToArray();
                if (owned.Length == 1) { mine.Club.SelectedItem = owned[0]; mine.Club.Text = owned[0].Name; Say(""); }
                else Say(owned.Length == 0 ? Loc.T("No team managed by a human player was found.", "Chưa tìm thấy đội nào do người chơi dẫn dắt.") : Loc.T("Several human-managed teams: ", "Có nhiều đội do người chơi dẫn: ") + string.Join(", ", owned.Select(c => c.Name)));
            }
            catch (Exception ex) { Say(UserMessage.For(ex)); }
            finally { mineButton.IsEnabled = true; }
        };
        var step1 = StepCard(2, Loc.T("Pick your team", "Chọn đội của bạn"), Loc.T("The squad whose players get rated.", "Đội có cầu thủ sẽ được chấm điểm."),
            new StackPanel { Spacing = 8, Children = {
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { mineButton, Or(), mine.Club } }, mineStatus } });

        // Step 2 — which tactic.
        var tacticStatus = ScoutText(""); tacticStatus.IsVisible = false;
        var browse = new Button { Content = Loc.T("Community library", "Thư viện cộng đồng"), MinHeight = 32 };
        var step2 = StepCard(1, Loc.T("Pick the tactic", "Chọn chiến thuật"), Loc.T("Load your .fmf, take one from the community, or set it by hand.", "Tải file .fmf của bạn, lấy từ cộng đồng, hoặc tự chọn."),
            new StackPanel { Spacing = 8, Children = {
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { LoadFmfButton(mine.Formation, tacticStatus), browse } },
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { ScoutField(Loc.T("Formation", "Sơ đồ"), mine.Formation), ScoutField(Loc.T("Style", "Lối đá"), mine.Style) } },
                tacticStatus } });
        step2.Done(true);

        // Step 3 — optional opponent; its tactic fields appear only once a club is picked.
        var rivalStatus = ScoutText(""); rivalStatus.IsVisible = false;
        var rivalTactic = new StackPanel { Spacing = 8, IsVisible = false, Children = {
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { ScoutField(Loc.T("Formation", "Sơ đồ"), rival.Formation), ScoutField(Loc.T("Style", "Lối đá"), rival.Style) } },
            LoadFmfButton(rival.Formation, rivalStatus), rivalStatus } };
        var step3 = StepCard(3, Loc.T("Compare (optional)", "So với đội khác (không bắt buộc)"), Loc.T("Skip this to rate your team on its own.", "Bỏ qua bước này nếu chỉ muốn chấm đội mình."),
            new StackPanel { Spacing = 8, Children = { rival.Club, rival.Note, rivalTactic } });

        var result = new ContentControl();

        Control Bar(string label, double mineValue, double? rivalValue)
        {
            IBrush Tone(double v) => UiKit.Brush(v >= 75 ? "#4ADE80" : v >= 55 ? "#FACC15" : "#F87171");
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,60,*,*,60"), ColumnSpacing = 10 };
            grid.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center });
            var left = new TextBlock { Text = $"{mineValue:0.0}", FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Tone(mineValue), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(left, 1); grid.Children.Add(left);
            var leftBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = mineValue, Height = 10, Foreground = UiKit.Brush("#38BDF8"), FlowDirection = FlowDirection.RightToLeft, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(leftBar, 2); grid.Children.Add(leftBar);
            if (rivalValue is null) { Grid.SetColumnSpan(leftBar, 3); leftBar.FlowDirection = FlowDirection.LeftToRight; }
            if (rivalValue is { } r)
            {
                var rightBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = r, Height = 10, Foreground = UiKit.Brush("#C084FC"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(rightBar, 3); grid.Children.Add(rightBar);
                var right = new TextBlock { Text = $"{r:0.0}", FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Tone(r), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(right, 4); grid.Children.Add(right);
            }
            return grid;
        }
        Control Lineup(string title, TacticsScore score, ScoutClub club, ScoutFormation formation, TacticalStyle style)
        {
            var list = new StackPanel { Spacing = 4, Margin = new Thickness(12) };
            foreach (var pick in score.Picks)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*,70"), ColumnSpacing = 8 };
                row.Children.Add(new TextBlock { Text = pick.Role.Code, FontSize = 12, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center });
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                    new TextBlock { Text = pick.Player?.DisplayName ?? Loc.T("Missing player", "Thiếu người"), FontSize = 12.5, Foreground = pick.Player is null ? UiKit.Brush("#F87171") : UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = pick.BackupPlayer is { } bp ? Loc.T($"Backup: {bp.DisplayName} ({pick.Backup:0})", $"Dự bị: {bp.DisplayName} ({pick.Backup:0})") : Loc.T("Backup: none", "Dự bị: không có"), FontSize = 11, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis } } };
                Grid.SetColumn(name, 1); row.Children.Add(name);
                var value = new TextBlock { Text = $"{pick.Score:0} {TacticalScout.Grade(pick.Score)}", FontSize = 12.5, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UiKit.Brush(pick.Score >= 75 ? "#4ADE80" : pick.Score >= 55 ? "#FACC15" : "#F87171") };
                ToolTip.SetTip(row, pick.Backup is { } b ? Loc.T($"Best backup for this position: {b:0}", $"Dự bị tốt nhất cho vị trí này: {b:0}") : Loc.T("No backup left for this position", "Không còn dự bị cho vị trí này"));
                Grid.SetColumn(value, 2); row.Children.Add(value);
                list.Children.Add(row);
            }
            var weakest = score.Picks.OrderBy(p => p.Score).First();
            list.Children.Add(ScoutText(Loc.T($"Weakest: {WonderkidRoleGuide.Name(weakest.Role)} ({weakest.Score:0}).", $"Yếu nhất: {WonderkidRoleGuide.Name(weakest.Role)} ({weakest.Score:0}).")));
            var edit = new Button { Content = Loc.T("Edit this lineup in Squad Builder", "Chỉnh đội hình này trong Xếp đội hình"), HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 32, Margin = new Thickness(0, 6, 0, 0) };
            edit.Click += (_, _) => OpenInSquadBuilder(new SquadPreset(club.Representative, formation.Name, style,
                score.Picks.Where(p => p.Player is not null).ToDictionary(p => p.Slot.Id, p => (p.Player!, p.Role))));
            list.Children.Add(edit);
            return ConceptUi.Card(title, list);
        }
        static IBrush Tone(double v) => UiKit.Brush(v >= 80 ? "#22C55E" : v >= 70 ? "#84CC16" : v >= 60 ? "#EAB308" : "#F97316");
        static TextBlock Txt(string text, double size = 13, bool strong = false, IBrush? brush = null) => new()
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
                        Child = new TextBlock { Text = $"{pick.Score:0}", FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#0B1220"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
                    new TextBlock { Text = surname, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = pick.Role.Code, FontSize = 10, Foreground = UiKit.Brush("#BBF7D0"), HorizontalAlignment = HorizontalAlignment.Center } } };
                ToolTip.SetTip(token, $"{pick.Player?.DisplayName ?? "-"}\n{WonderkidRoleGuide.Name(pick.Role)} ({pick.Role.Code}) · {pick.Score:0}/100");
                Canvas.SetLeft(token, Math.Clamp(pick.Slot.X * W - 39, 2, W - 80)); Canvas.SetTop(token, Math.Clamp(pick.Slot.Y * H - 30, 4, H - 64));
                canvas.Children.Add(token);
            }
            return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = 400, Margin = new Thickness(12) };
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
            void Shape(double[] v, string color) => canvas.Children.Add(new Avalonia.Controls.Shapes.Polygon
            { Points = v.Select((x, i) => At(i, R * Math.Clamp(x, 0, 100) / 100)).ToList(), Stroke = UiKit.Brush(color), StrokeThickness = 2, Fill = new SolidColorBrush(Color.Parse(color), .28) });
            if (other is not null) Shape(Values(other), "#C084FC");
            Shape(Values(own), "#38BDF8");
            var v = Values(own);
            for (int i = 0; i < 5; i++)
            {
                var p = At(i, R + 28);
                var label = new StackPanel { Width = 90, Children = { new TextBlock { Text = labels[i], FontSize = 11, Foreground = UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = $"{v[i]:0.0}", FontSize = 12.5, FontWeight = FontWeight.Bold, Foreground = Tone(v[i]), HorizontalAlignment = HorizontalAlignment.Center } } };
                Canvas.SetLeft(label, p.X - 45); Canvas.SetTop(label, p.Y - 16); canvas.Children.Add(label);
            }
            return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = 300, Margin = new Thickness(8) };
        }
        Control PointList(IEnumerable<(bool Good, string Text)> items)
        {
            var list = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
            foreach (var (good, text) in items)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8 };
                row.Children.Add(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = UiKit.Brush(good ? "#16A34A" : "#CA8A04"), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = good ? "✓" : "!", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                var label = Txt(text); Grid.SetColumn(label, 1); row.Children.Add(label);
                list.Children.Add(row);
            }
            return list;
        }
        int renderVersion = 0;
        void Render()
        {
            int version = ++renderVersion;
            if (mine.GetClub() is not { } ownClub) { result.Content = ScreenLayout.Empty(Loc.T("Pick your team", "Chọn đội của bạn"), Loc.T("Pick a tactic in step 1, then your team in step 2 to get a rating.", "Chọn chiến thuật ở bước 1, rồi chọn đội ở bước 2 để chấm điểm.")); return; }
            var ownSquad = squads[ownClub.Representative.Club!.Address];
            var own = RateTactics(ownSquad, mine.GetFormation(), mine.GetStyle());
            var rivalClub = rival.GetClub();
            var other = rivalClub is not null ? RateTactics(squads[rivalClub.Representative.Club!.Address], rival.GetFormation(), rival.GetStyle()) : null;

            // Hero: one number that answers "how well does this setup fit my squad".
            string grade = TacticalScout.Grade(own.Overall);
            string context = $"{mine.GetFormation().Name} · {StyleName(mine.GetStyle())}" + (ownClub.Representative.DivisionName is { Length: > 0 } div ? $" · {div}" : "");
            var hero = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(20, 16), BorderBrush = UiKit.Brush("#1E3A5F"), BorderThickness = new Thickness(1),
                Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#1E293B"), 0), new GradientStop(Color.Parse("#0F2238"), 1) } },
                Child = new StackPanel { Spacing = 4, Children = {
                    Txt(ownClub.Name, 18, true, UiKit.TextPrimary),
                    Txt(context, 12, false, UiKit.TextMuted),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 6, 0, 0), Children = {
                        new TextBlock { Text = $"{own.Overall:0.0}", FontSize = 44, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary },
                        new Border { CornerRadius = new CornerRadius(6), Background = Tone(own.Overall), Padding = new Thickness(10, 2), VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock { Text = grade, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#0B1220") } } } },
                    Txt(Loc.T("Overall tactical fit", "Độ phù hợp chiến thuật tổng thể"), 13),
                    new TextBlock { Text = other is null ? $"{ownClub.Name}: {own.Overall:0.0} · {grade}" : $"{ownClub.Name} {own.Overall:0.0} – {other.Overall:0.0} {rivalClub!.Name}",
                        FontSize = 12.5, Foreground = other is null ? UiKit.TextMuted : UiKit.Brush("#C084FC"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) } } },
            };
            var bars = new StackPanel { Spacing = 10, Margin = new Thickness(14), Children = {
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
            var top = new AdaptiveColumns { MaximumColumns = 3, MinimumColumnWidth = 300, Gap = 14, Children = {
                hero, ConceptUi.Card(other is null ? Loc.T("Rating by line", "Chấm điểm theo tuyến") : Loc.T("You (blue) – rival (purple)", "Bạn (xanh) – đối thủ (tím)"), bars),
                ConceptUi.Card(Loc.T("Key verdict", "Nhận định chính"), PointList(points)) } };

            // Overview tab.
            var roleFit = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
            foreach (var pick in own.Picks.OrderByDescending(p => p.Score))
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,*,40"), ColumnSpacing = 10 };
                row.Children.Add(new StackPanel { Children = { Txt($"{pick.Role.Code} · {WonderkidRoleGuide.Name(pick.Role)}", 12.5, true, UiKit.TextPrimary), Txt(pick.Player?.DisplayName ?? Loc.T("Missing player", "Thiếu người"), 11.5, false, UiKit.TextMuted) } });
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = pick.Score, Height = 8, Foreground = Tone(pick.Score), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(bar, 1); row.Children.Add(bar);
                var value = Txt($"{pick.Score:0}", 13, true, Tone(pick.Score)); value.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(value, 2); row.Children.Add(value);
                roleFit.Children.Add(row);
            }
            var benchmark = new ContentControl { Content = Txt(Loc.T("Comparing with the league…", "Đang so với các đội cùng giải…"), 12.5, false, UiKit.TextMuted), Margin = new Thickness(14) };
            var overview = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 340, Gap = 14, Children = {
                ConceptUi.Card(Loc.T($"Lineup & roles ({mine.GetFormation().Name})", $"Đội hình & vai trò ({mine.GetFormation().Name})"), Pitch(own)),
                ConceptUi.Card(Loc.T("Role fit (best first)", "Độ hợp vai trò (cao xuống thấp)"), roleFit),
                ConceptUi.Card(Loc.T("Tactical radar", "Radar năng lực chiến thuật"), Radar(own, other)),
                ConceptUi.Card(Loc.T("Against the league", "So với các đội cùng giải"), benchmark) } };

            // Head-to-head tab.
            Control headToHead;
            if (other is null) headToHead = ScreenLayout.Empty(Loc.T("No opponent yet", "Chưa chọn đội so sánh"), Loc.T("Type an opponent in the left panel to compare area by area.", "Gõ tên đối thủ ở khung bên trái để so từng khu vực."));
            else
            {
                var duels = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
                void Duel(string label, string mineSide, double a, string otherSide, double b)
                {
                    double edge = a - b;
                    string call = Math.Abs(edge) < 3 ? Loc.T("Balanced", "Cân bằng") : edge > 0 ? Loc.T($"Your edge +{edge:0}", $"Bạn lợi thế +{edge:0}") : Loc.T($"Behind {edge:0}", $"Bất lợi {edge:0}");
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                    grid.Children.Add(new StackPanel { Spacing = 2, Children = { Txt(label, 13, true, UiKit.TextPrimary), Txt($"{mineSide} {a:0.0} vs {otherSide} {b:0.0}", 12, false, UiKit.TextMuted) } });
                    var tag = Txt(call, 13, true, UiKit.Brush(Math.Abs(edge) < 3 ? "#FACC15" : edge > 0 ? "#4ADE80" : "#F87171"));
                    Grid.SetColumn(tag, 1); grid.Children.Add(tag); duels.Children.Add(grid);
                }
                Duel(Loc.T("When you attack", "Khi bạn tấn công"), Loc.T("Your attack", "Hàng công của bạn"), own.Attack, Loc.T("rival defence", "hàng thủ đối thủ"), other.Defence);
                Duel(Loc.T("When the rival attacks", "Khi đối thủ tấn công"), Loc.T("Your defence", "Hàng thủ của bạn"), own.Defence, Loc.T("rival attack", "hàng công đối thủ"), other.Attack);
                Duel(Loc.T("Midfield battle", "Tranh chấp tuyến giữa"), Loc.T("Your midfield", "Tuyến giữa của bạn"), own.Midfield, Loc.T("rival midfield", "tuyến giữa đối thủ"), other.Midfield);
                Duel(Loc.T("Subs & injuries", "Thay người & chấn thương"), Loc.T("Your bench", "Dự bị của bạn"), own.Depth, Loc.T("rival bench", "dự bị đối thủ"), other.Depth);
                headToHead = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 340, Gap = 14, Children = {
                    ConceptUi.Card(Loc.T("Head to head by area", "Đối đầu từng khu vực"), duels),
                    ConceptUi.Card($"{rivalClub!.Name} · {rival.GetFormation().Name}", Pitch(other)) } };
            }

            // Improvements tab: concrete next steps, then the style and formation rankings behind them.
            var styles = Enum.GetValues<TacticalStyle>().Select(s => (Style: s, Score: RateTactics(ownSquad, mine.GetFormation(), s))).OrderByDescending(x => x.Score.StyleFit).ToArray();
            var formations = ScoutFormations.All.Select(f => (Formation: f, Score: RateTactics(ownSquad, f, mine.GetStyle()))).OrderByDescending(x => x.Score.Overall).ToArray();
            var tips = new List<(bool Good, string Text)>();
            foreach (var weak in own.Picks.Where(p => p.Score < 70).OrderBy(p => p.Score).Take(3))
                tips.Add((false, Loc.T($"Strengthen {WonderkidRoleGuide.Name(weak.Role)} ({weak.Role.Code}): the best option scores {weak.Score:0}. Search it in Squad Builder.", $"Bổ sung {WonderkidRoleGuide.Name(weak.Role)} ({weak.Role.Code}): người tốt nhất chỉ đạt {weak.Score:0}. Tìm thêm trong Xếp đội hình.")));
            if (formations[0].Formation.Name != mine.GetFormation().Name && formations[0].Score.Overall - own.Overall >= 1)
                tips.Add((true, Loc.T($"Try {formations[0].Formation.Name}: {formations[0].Score.Overall:0.0} (+{formations[0].Score.Overall - own.Overall:0.0}).", $"Cân nhắc sơ đồ {formations[0].Formation.Name}: {formations[0].Score.Overall:0.0} (+{formations[0].Score.Overall - own.Overall:0.0}).")));
            if (styles[0].Style != mine.GetStyle() && styles[0].Score.StyleFit - own.StyleFit >= 2)
                tips.Add((true, Loc.T($"The {StyleName(styles[0].Style)} style suits the XI better ({styles[0].Score.StyleFit:0.0}).", $"Lối {StyleName(styles[0].Style)} hợp đội hình hơn ({styles[0].Score.StyleFit:0.0}).")));
            if (own.Depth < 60) tips.Add((false, Loc.T("Add cover where the backups are weakest (see Lineup details).", "Bổ sung dự bị cho các vị trí có người thay yếu (xem tab Đội hình chi tiết).")));
            if (tips.Count == 0) tips.Add((true, Loc.T("This setup already fits the squad well.", "Cách xếp này đã khá hợp với đội.")));
            var styleList = new StackPanel { Spacing = 6, Margin = new Thickness(14) };
            foreach (var (s, score) in styles) styleList.Children.Add(Bar(StyleName(s), score.StyleFit, null));
            var formationList = new StackPanel { Spacing = 6, Margin = new Thickness(14) };
            foreach (var (f, score) in formations) formationList.Children.Add(Bar(f.Name, score.Overall, null));
            var improve = new StackPanel { Spacing = 14, Children = {
                ConceptUi.Card(Loc.T("Suggestions", "Khuyến nghị"), PointList(tips)),
                new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = 14, Children = {
                    ConceptUi.Card(Loc.T("Styles that suit your team best", "Lối đá hợp nhất với đội của bạn"), styleList), ConceptUi.Card(Loc.T("Formations that suit your team best", "Sơ đồ hợp nhất với đội của bạn"), formationList) } } } };

            var lineups = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = 14, Children = { Lineup(Loc.T($"Strongest XI · {ownClub.Name}", $"Đội hình mạnh nhất · {ownClub.Name}"), own, ownClub, mine.GetFormation(), mine.GetStyle()) } };
            if (other is not null) lineups.Children.Add(Lineup(Loc.T($"Strongest XI · {rivalClub!.Name}", $"Đội hình mạnh nhất · {rivalClub!.Name}"), other, rivalClub!, rival.GetFormation(), rival.GetStyle()));

            var tabs = new TabControl { ItemsSource = new[] {
                new TabItem { Header = Loc.T("Overview", "Tổng quan"), Content = overview },
                new TabItem { Header = Loc.T("Head to head", "Đối đầu"), Content = headToHead },
                new TabItem { Header = Loc.T("Improvements", "Gợi ý cải thiện"), Content = improve },
                new TabItem { Header = Loc.T("Lineup details", "Đội hình chi tiết"), Content = lineups } } };
            result.Content = new StackPanel { Spacing = 14, Children = { top, tabs,
                ScoutText(Loc.T("Score = average role score of the strongest XI the tool picks from the club's players. Formation and style are set by you (or from a .fmf file name): the formation/roles used in the save can't be read yet. Not a match prediction.", "Điểm = trung bình điểm vai trò của đội hình mạnh nhất do tool tự xếp từ cầu thủ trong CLB. Sơ đồ và lối đá do bạn chọn (hoặc lấy từ tên file .fmf) vì tool chưa đọc được sơ đồ/vai trò trong save. Không phải dự đoán kết quả trận đấu.")) } };

            // League benchmark runs off the UI thread: every club in the same division, rated with the same formation and style.
            string division = ownClub.Representative.DivisionName;
            if (division.Length == 0) { benchmark.Content = Txt(Loc.T("The club's league isn't known.", "Chưa biết CLB đá ở giải nào."), 12.5, false, UiKit.TextMuted); return; }
            var peers = clubs.Where(c => c.Representative.DivisionName == division && squads.ContainsKey(c.Representative.Club!.Address)).ToArray();
            var formationNow = mine.GetFormation(); var styleNow = mine.GetStyle(); ulong ownAddress = ownClub.Representative.Club!.Address;
            _ = Task.Run(() => peers.Select(c => (Club: c, Score: c.Representative.Club!.Address == ownAddress ? own : RateTactics(squads[c.Representative.Club!.Address], formationNow, styleNow))).ToArray())
                .ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (version != renderVersion || task.Status != TaskStatus.RanToCompletion) return;
                    var rated = task.Result;
                    var list = new StackPanel { Spacing = 8 };
                    list.Children.Add(Txt(Loc.T($"{division} · {rated.Length} clubs, all rated with {formationNow.Name} · {StyleName(styleNow)}", $"{division} · {rated.Length} CLB, cùng chấm với {formationNow.Name} · {StyleName(styleNow)}"), 11.5, false, UiKit.TextMuted));
                    foreach (var (label, metric) in new (string, Func<TacticsScore, double>)[] { (Loc.T("Overall", "Tổng thể"), s => s.Overall), (Loc.T("Attack", "Tấn công"), s => s.Attack), (Loc.T("Midfield", "Tuyến giữa"), s => s.Midfield), (Loc.T("Defence", "Phòng ngự"), s => s.Defence), (Loc.T("Bench depth", "Chiều sâu"), s => s.Depth) })
                    {
                        int rank = 1 + rated.Count(r => metric(r.Score) > metric(own));
                        double share = rated.Length <= 1 ? 0 : (rank - 1) / (double)(rated.Length - 1);
                        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,90"), ColumnSpacing = 10 };
                        row.Children.Add(Txt(label, 12.5, false, UiKit.TextPrimary));
                        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = 1 - share, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                            Foreground = UiKit.Brush(share <= .25 ? "#22C55E" : share <= .5 ? "#84CC16" : share <= .75 ? "#EAB308" : "#F97316") };
                        Grid.SetColumn(bar, 1); row.Children.Add(bar);
                        var place = Txt(Loc.T($"#{rank}/{rated.Length}", $"Hạng {rank}/{rated.Length}"), 12.5, true, UiKit.TextPrimary); place.HorizontalAlignment = HorizontalAlignment.Right;
                        Grid.SetColumn(place, 2); row.Children.Add(place);
                        list.Children.Add(row);
                    }
                    benchmark.Content = list;
                }));
        }
        mine.OnChange(Render); rival.OnChange(Render);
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
        var steps = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 12 };
        steps.Children.Add(step2.Step);
        Grid.SetColumn(step1.Step, 1); steps.Children.Add(step1.Step);
        Grid.SetColumn(step3.Step, 2); steps.Children.Add(step3.Step);
        return new StackPanel { Spacing = 14, Margin = new Thickness(0, 10), Children = {
            ScreenLayout.Heading("Tactics Rating", Loc.T("Rate a lineup by formation and style, against a rival or any team in the save.", "Chấm điểm đội hình theo sơ đồ và lối đá, so với đối thủ hay bất kỳ đội nào trong save.")),
            steps,
            communityPanel,
            result } };
    }
}
