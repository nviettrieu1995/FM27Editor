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
        (Control Panel, Func<ScoutClub?> Club, Func<ScoutFormation> Formation, Func<TacticalStyle> Style, Action<Action> OnChange, Action<string, TacticalStyle> Set) Side(bool own)
        {
            var club = new AutoCompleteBox { ItemsSource = clubs, Watermark = Loc.T("Type a club name…", "Gõ tên CLB…"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 240 };
            var formation = new ComboBox { ItemsSource = ScoutFormations.All.Select(f => f.Name).ToArray(), SelectedIndex = 0, MinWidth = 140 };
            var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 200 };
            style.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticalStyle>((s, _) => new TextBlock { Text = StyleName(s) });
            var panel = new StackPanel { Spacing = 6, Children = {
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { ScoutField("CLB", club), ScoutField(Loc.T("Formation", "Sơ đồ"), formation), ScoutField(Loc.T("Style", "Lối đá"), style) } } } };
            var loadStatus = ScoutText(""); loadStatus.IsVisible = false;
            var loadTactic = new Button { Content = Loc.T("Load tactic (.fmf)…", "Tải chiến thuật (.fmf)…"), MinHeight = 32 };
            loadTactic.Click += async (_, _) =>
            {
                try
                {
                    if (await PickFmfTacticAsync(loadTactic) is not { } picked) return;
                    if (picked.Formation is not null) formation.SelectedItem = picked.Formation.Name;
                    loadStatus.IsVisible = true; loadStatus.Text = picked.Message;
                }
                catch (Exception ex) { loadStatus.IsVisible = true; loadStatus.Text = UserMessage.For(ex); }
            };
            var tacticButtons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { loadTactic } };
            if (own)
            {
                var browse = new Button { Content = Loc.T("Community library…", "Thư viện cộng đồng…"), MinHeight = 32 };
                browse.Click += (_, _) => communityHost?.BringIntoView();
                tacticButtons.Children.Add(browse);
            }
            panel.Children.Add(tacticButtons); panel.Children.Add(loadStatus);
            if (own)
            {
                var status = ScoutText("");
                var mineButton = new Button { Content = Loc.T("My team", "Đội của tôi"), MinHeight = 32 };
                mineButton.Click += async (_, _) =>
                {
                    mineButton.IsEnabled = false;
                    try
                    {
                        if (backend.Data is not { } data) { status.Text = Loc.T("Load game data first.", "Tải dữ liệu Game trước đã."); return; }
                        var managed = await Task.Run(() => ReadCurrentHumanManagers(data.Session).Where(m => m.Club is not null).Select(m => m.Club!.Address).ToHashSet());
                        var owned = clubs.Where(c => managed.Contains(c.Representative.Club!.Address)).ToArray();
                        if (owned.Length == 1) { club.SelectedItem = owned[0]; club.Text = owned[0].Name; status.Text = ""; }
                        else status.Text = owned.Length == 0 ? Loc.T("No team managed by a human player was found.", "Chưa tìm thấy đội nào do người chơi dẫn dắt.") : Loc.T("Several human-managed teams: ", "Có nhiều đội do người chơi dẫn:") + string.Join(", ", owned.Select(c => c.Name));
                    }
                    catch (Exception ex) { status.Text = UserMessage.For(ex); }
                    finally { mineButton.IsEnabled = true; }
                };
                panel.Children.Insert(1, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { mineButton, status } });
            }
            return (panel, () => club.SelectedItem as ScoutClub, () => ScoutFormations.All.Single(f => f.Name == (string)formation.SelectedItem!), () => (TacticalStyle)style.SelectedItem!,
                changed => { club.SelectionChanged += (_, _) => changed(); formation.SelectionChanged += (_, _) => changed(); style.SelectionChanged += (_, _) => changed(); },
                (name, s) => { formation.SelectedItem = name; style.SelectedItem = s; });
        }
        var mine = Side(true);
        var rival = Side(false);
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
        void Render()
        {
            if (mine.Club() is not { } ownClub) { result.Content = ScreenLayout.Empty(Loc.T("Pick your team", "Chọn đội của bạn"), Loc.T("Type a club name, pick a formation and style to get a rating.", "Gõ tên CLB, chọn sơ đồ và lối đá để chấm điểm.")); return; }
            var own = RateTactics(squads[ownClub.Representative.Club!.Address], mine.Formation(), mine.Style());
            var other = rival.Club() is { } rivalClub ? RateTactics(squads[rivalClub.Representative.Club!.Address], rival.Formation(), rival.Style()) : null;
            var headline = new TextBlock { Text = other is null ? $"{ownClub.Name}: {own.Overall:0.0} · {TacticalScout.Grade(own.Overall)}"
                : $"{ownClub.Name} {own.Overall:0.0} – {other.Overall:0.0} {rival.Club()!.Name}", FontSize = 22, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary };
            var bars = new StackPanel { Spacing = 10, Margin = new Thickness(14), Children = {
                Bar(Loc.T("Overall lineup", "Tổng thể đội hình"), own.Overall, other?.Overall), Bar(Loc.T("Defence", "Phòng ngự"), own.Defence, other?.Defence), Bar(Loc.T("Midfield", "Tuyến giữa"), own.Midfield, other?.Midfield),
                Bar(Loc.T("Attack", "Tấn công"), own.Attack, other?.Attack), Bar(Loc.T("Style fit", "Hợp lối đá"), own.StyleFit, other?.StyleFit), Bar(Loc.T("Bench depth", "Chiều sâu băng ghế"), own.Depth, other?.Depth) } };
            var verdict = new List<string>();
            if (other is not null)
            {
                foreach (var (name, a, b) in new[] { (Loc.T("defence", "phòng ngự"), own.Defence, other.Defence), (Loc.T("midfield", "tuyến giữa"), own.Midfield, other.Midfield), (Loc.T("attack", "tấn công"), own.Attack, other.Attack), (Loc.T("style fit", "độ hợp lối đá"), own.StyleFit, other.StyleFit), (Loc.T("depth", "chiều sâu"), own.Depth, other.Depth) })
                    if (Math.Abs(a - b) >= 3) verdict.Add(a > b ? Loc.T($"You're stronger in {name} (+{a - b:0}).", $"Bạn nhỉnh hơn ở {name} (+{a - b:0}).") : Loc.T($"The rival is stronger in {name} (+{b - a:0}).", $"Đối thủ nhỉnh hơn ở {name} (+{b - a:0})."));
                if (verdict.Count == 0) verdict.Add(Loc.T("The two teams are fairly even across the pitch.", "Hai đội khá ngang nhau ở mọi tuyến."));
            }
            Control matchup = new Panel();
            if (other is not null)
            {
                var duels = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
                void Duel(string label, string mineSide, double a, string otherSide, double b)
                {
                    double edge = a - b;
                    string call = Math.Abs(edge) < 3 ? Loc.T("Balanced", "Cân bằng") : edge > 0 ? Loc.T($"Your edge +{edge:0}", $"Bạn lợi thế +{edge:0}") : Loc.T($"Behind {edge:0}", $"Bất lợi {edge:0}");
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                    grid.Children.Add(new StackPanel { Spacing = 2, Children = {
                        new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary },
                        new TextBlock { Text = $"{mineSide} {a:0.0} vs {otherSide} {b:0.0}", FontSize = 12, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap } } });
                    var tag = new TextBlock { Text = call, FontSize = 13, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center,
                        Foreground = UiKit.Brush(Math.Abs(edge) < 3 ? "#FACC15" : edge > 0 ? "#4ADE80" : "#F87171") };
                    Grid.SetColumn(tag, 1); grid.Children.Add(tag); duels.Children.Add(grid);
                }
                Duel(Loc.T("When you attack", "Khi bạn tấn công"), Loc.T("Your attack", "Hàng công của bạn"), own.Attack, Loc.T("rival defence", "hàng thủ đối thủ"), other.Defence);
                Duel(Loc.T("When the rival attacks", "Khi đối thủ tấn công"), Loc.T("Your defence", "Hàng thủ của bạn"), own.Defence, Loc.T("rival attack", "hàng công đối thủ"), other.Attack);
                Duel(Loc.T("Midfield battle", "Tranh chấp tuyến giữa"), Loc.T("Your midfield", "Tuyến giữa của bạn"), own.Midfield, Loc.T("rival midfield", "tuyến giữa đối thủ"), other.Midfield);
                Duel(Loc.T("Subs & injuries", "Thay người & chấn thương"), Loc.T("Your bench", "Dự bị của bạn"), own.Depth, Loc.T("rival bench", "dự bị đối thủ"), other.Depth);
                matchup = ConceptUi.Card(Loc.T("Head to head by area", "Đối đầu từng khu vực"), duels);
            }
            if (own.StyleFit < 55) verdict.Add(Loc.T($"The lineup doesn't suit the {StyleName(mine.Style()).ToLowerInvariant()} style: try another style from the table below.", $"Đội hình chưa hợp lối {StyleName(mine.Style()).ToLowerInvariant()}: thử lối đá khác ở bảng bên dưới."));
            // Styles are ranked by how well the XI's attributes meet each style's demands; the role score barely moves with style.
            var styles = Enum.GetValues<TacticalStyle>().Select(s => (Style: s, Score: RateTactics(squads[ownClub.Representative.Club!.Address], mine.Formation(), s))).OrderByDescending(x => x.Score.StyleFit).ToArray();
            var styleList = new StackPanel { Spacing = 6, Margin = new Thickness(14) };
            foreach (var (s, score) in styles) styleList.Children.Add(Bar(StyleName(s), score.StyleFit, null));
            styleList.Children.Add(ScoutText(Loc.T("% = average of the style's demanded attributes across the strongest XI.", "% = trung bình các chỉ số mà lối đá đòi hỏi, tính trên đội hình mạnh nhất.")));
            var formations = ScoutFormations.All.Select(f => (Formation: f, Score: RateTactics(squads[ownClub.Representative.Club!.Address], f, mine.Style()))).OrderByDescending(x => x.Score.Overall).ToArray();
            var formationList = new StackPanel { Spacing = 6, Margin = new Thickness(14) };
            foreach (var (f, score) in formations) formationList.Children.Add(Bar(f.Name, score.Overall, null));
            var lineups = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = 14, Children = { Lineup(Loc.T($"Strongest XI · {ownClub.Name}", $"Đội hình mạnh nhất · {ownClub.Name}"), own, ownClub, mine.Formation(), mine.Style()) } };
            if (other is not null) lineups.Children.Add(Lineup(Loc.T($"Strongest XI · {rival.Club()!.Name}", $"Đội hình mạnh nhất · {rival.Club()!.Name}"), other, rival.Club()!, rival.Formation(), rival.Style()));
            result.Content = new StackPanel { Spacing = 14, Children = {
                headline,
                ConceptUi.Card(other is null ? Loc.T("Rating by line", "Chấm điểm theo tuyến") : Loc.T("Line by line · you (blue) – rival (purple)", "So từng tuyến · bạn (xanh) – đối thủ (tím)"), bars),
                matchup,
                ConceptUi.Card(Loc.T("Verdict", "Nhận định"), ScreenLayout.Inset(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = string.Join("\n", verdict.DefaultIfEmpty(Loc.T("Pick a rival to compare.", "Chọn đối thủ để so sánh."))), FontSize = 13, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap } } })),
                new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = 14, Children = {
                    ConceptUi.Card(Loc.T("Styles that suit your team best", "Lối đá hợp nhất với đội của bạn"), styleList), ConceptUi.Card(Loc.T("Formations that suit your team best", "Sơ đồ hợp nhất với đội của bạn"), formationList) } },
                lineups,
                ScoutText(Loc.T("Score = average role score of the strongest XI (the tool picks it from the club's players). Formation and style are picked by hand: the tool can't read the formation/roles used in the save yet. This doesn't predict match results.", "Điểm = trung bình điểm vai trò của đội hình mạnh nhất (tool tự xếp từ cầu thủ trong CLB). Sơ đồ và lối đá chọn tay vì tool chưa đọc được sơ đồ/vai trò đang dùng trong save. Không phải dự đoán kết quả trận đấu.")),
            } };
        }
        mine.OnChange(Render); rival.OnChange(Render);
        var communityPanel = CommunityTacticsPanel((formation, style) => mine.Set(formation, style)); communityHost = communityPanel;
        Render();
        return new StackPanel { Spacing = 14, Margin = new Thickness(0, 10), Children = {
            ScreenLayout.Heading("Tactics Rating", Loc.T("Rate a lineup by formation and style, against a rival or any team in the save.", "Chấm điểm đội hình theo sơ đồ và lối đá, so với đối thủ hay bất kỳ đội nào trong save.")),
            QuickGuide("tactics-rating", Loc.T("How to use Tactics Rating", "Cách dùng Đánh giá chiến thuật"),
                Loc.T("Your team: press My team, then load your tactic (.fmf), take one from the Community library, or pick formation and style by hand.", "Đội của bạn: bấm Đội của tôi, rồi tải chiến thuật (.fmf), lấy từ Thư viện cộng đồng, hoặc tự chọn sơ đồ và lối đá."),
                Loc.T("Opponent: type the next opponent (or any club), then load a tactic file or pick its formation and style.", "Đội so sánh: gõ tên đối thủ sắp gặp (hoặc CLB bất kỳ), rồi tải file chiến thuật hoặc chọn sơ đồ và lối đá của họ."),
                Loc.T("Read the line-by-line comparison and the verdict below.", "Xem điểm so từng tuyến và phần nhận định bên dưới."),
                Loc.T("Check “Formations/Styles that suit your team best” to find a better setup.", "Xem mục “Sơ đồ/Lối đá hợp nhất với đội của bạn” để tìm cách xếp tốt hơn.")),
            new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 380, Gap = 14, Children = { ConceptUi.Card(Loc.T("Your team", "Đội của bạn"), ScreenLayout.Inset(mine.Panel)), ConceptUi.Card(Loc.T("Opponent", "Đội so sánh"), ScreenLayout.Inset(rival.Panel)) } },
            result,
            communityPanel } };
    }
}
