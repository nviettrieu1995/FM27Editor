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
            ? new Border { Padding = new Thickness(20), Child = ScoutText("Tải dữ liệu Game để chấm điểm tactics.") }
            : new ScrollViewer { Content = TacticsRatingPanel(), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    Control TacticsRatingPanel()
    {
        var all = ScoutPlayers().Where(p => p.Gender != Fm27Editor.Core.Offsets.Gender.Women && p.Club is not null).ToArray();
        var clubs = all.GroupBy(p => p.Club!.Address).Select(g => new ScoutClub(g.First().ClubName, g.First())).OrderBy(c => c.Name).ToArray();
        var squads = all.GroupBy(p => p.Club!.Address).ToDictionary(g => g.Key, g => (IReadOnlyList<PlayerRecord>)g.ToArray());

        (Control Panel, Func<ScoutClub?> Club, Func<ScoutFormation> Formation, Func<TacticalStyle> Style, Action<Action> OnChange, Action<string, TacticalStyle> Set) Side(bool own)
        {
            var club = new AutoCompleteBox { ItemsSource = clubs, Watermark = "Gõ tên CLB…", FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MinWidth = 240 };
            var formation = new ComboBox { ItemsSource = ScoutFormations.All.Select(f => f.Name).ToArray(), SelectedIndex = 0, MinWidth = 140 };
            var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 200 };
            style.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TacticalStyle>((s, _) => new TextBlock { Text = StyleName(s) });
            var panel = new StackPanel { Spacing = 6, Children = {
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { ScoutField("CLB", club), ScoutField("Sơ đồ", formation), ScoutField("Lối chơi", style) } } } };
            if (own)
            {
                var status = ScoutText("");
                var mineButton = new Button { Content = "Đội của tôi", MinHeight = 32 };
                mineButton.Click += async (_, _) =>
                {
                    mineButton.IsEnabled = false;
                    try
                    {
                        if (backend.Data is not { } data) { status.Text = "Tải dữ liệu Game trước."; return; }
                        var managed = await Task.Run(() => ReadCurrentHumanManagers(data.Session).Where(m => m.Club is not null).Select(m => m.Club!.Address).ToHashSet());
                        var owned = clubs.Where(c => managed.Contains(c.Representative.Club!.Address)).ToArray();
                        if (owned.Length == 1) { club.SelectedItem = owned[0]; club.Text = owned[0].Name; status.Text = ""; }
                        else status.Text = owned.Length == 0 ? "Chưa tìm thấy đội do người chơi quản lý." : "Có nhiều đội người chơi: " + string.Join(", ", owned.Select(c => c.Name));
                    }
                    catch (Exception ex) { status.Text = UserMessage.For(ex); }
                    finally { mineButton.IsEnabled = true; }
                };
                panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { mineButton, status } });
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
                    new TextBlock { Text = pick.Player?.DisplayName ?? "Thiếu người", FontSize = 12.5, Foreground = pick.Player is null ? UiKit.Brush("#F87171") : UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = pick.BackupPlayer is { } bp ? $"Dự bị: {bp.DisplayName} ({pick.Backup:0})" : "Dự bị: không có", FontSize = 11, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis } } };
                Grid.SetColumn(name, 1); row.Children.Add(name);
                var value = new TextBlock { Text = $"{pick.Score:0} {TacticalScout.Grade(pick.Score)}", FontSize = 12.5, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UiKit.Brush(pick.Score >= 75 ? "#4ADE80" : pick.Score >= 55 ? "#FACC15" : "#F87171") };
                ToolTip.SetTip(row, pick.Backup is { } b ? $"Dự bị tốt nhất cho vị trí này: {b:0}" : "Không còn dự bị cho vị trí này");
                Grid.SetColumn(value, 2); row.Children.Add(value);
                list.Children.Add(row);
            }
            var weakest = score.Picks.OrderBy(p => p.Score).First();
            list.Children.Add(ScoutText($"Điểm yếu nhất: {WonderkidRoleGuide.Name(weakest.Role)} ({weakest.Score:0})."));
            var edit = new Button { Content = "Chỉnh đội hình này trong Squad Builder", HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 32, Margin = new Thickness(0, 6, 0, 0) };
            edit.Click += (_, _) => OpenInSquadBuilder(new SquadPreset(club.Representative, formation.Name, style,
                score.Picks.Where(p => p.Player is not null).ToDictionary(p => p.Slot.Id, p => (p.Player!, p.Role))));
            list.Children.Add(edit);
            return ConceptUi.Card(title, list);
        }
        void Render()
        {
            if (mine.Club() is not { } ownClub) { result.Content = ScreenLayout.Empty("Chọn đội của bạn", "Gõ tên CLB, chọn sơ đồ và lối chơi để chấm điểm."); return; }
            var own = RateTactics(squads[ownClub.Representative.Club!.Address], mine.Formation(), mine.Style());
            var other = rival.Club() is { } rivalClub ? RateTactics(squads[rivalClub.Representative.Club!.Address], rival.Formation(), rival.Style()) : null;
            var headline = new TextBlock { Text = other is null ? $"{ownClub.Name}: {own.Overall:0.0} · {TacticalScout.Grade(own.Overall)}"
                : $"{ownClub.Name} {own.Overall:0.0} – {other.Overall:0.0} {rival.Club()!.Name}", FontSize = 22, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary };
            var bars = new StackPanel { Spacing = 10, Margin = new Thickness(14), Children = {
                Bar("Tổng thể đội hình", own.Overall, other?.Overall), Bar("Phòng ngự", own.Defence, other?.Defence), Bar("Tuyến giữa", own.Midfield, other?.Midfield),
                Bar("Tấn công", own.Attack, other?.Attack), Bar("Hợp lối chơi", own.StyleFit, other?.StyleFit), Bar("Chiều sâu dự bị", own.Depth, other?.Depth) } };
            var verdict = new List<string>();
            if (other is not null)
            {
                foreach (var (name, a, b) in new[] { ("phòng ngự", own.Defence, other.Defence), ("tuyến giữa", own.Midfield, other.Midfield), ("tấn công", own.Attack, other.Attack), ("độ hợp lối chơi", own.StyleFit, other.StyleFit), ("chiều sâu", own.Depth, other.Depth) })
                    if (Math.Abs(a - b) >= 3) verdict.Add(a > b ? $"Bạn trội hơn ở {name} (+{a - b:0})." : $"Đối thủ trội hơn ở {name} (+{b - a:0}).");
                if (verdict.Count == 0) verdict.Add("Hai đội khá cân bằng ở mọi tuyến.");
            }
            Control matchup = new Panel();
            if (other is not null)
            {
                var duels = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
                void Duel(string label, string mineSide, double a, string otherSide, double b)
                {
                    double edge = a - b;
                    string call = Math.Abs(edge) < 3 ? "Cân bằng" : edge > 0 ? $"Bạn lợi thế +{edge:0}" : $"Bất lợi {edge:0}";
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                    grid.Children.Add(new StackPanel { Spacing = 2, Children = {
                        new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary },
                        new TextBlock { Text = $"{mineSide} {a:0.0} vs {otherSide} {b:0.0}", FontSize = 12, Foreground = UiKit.TextMuted, TextWrapping = TextWrapping.Wrap } } });
                    var tag = new TextBlock { Text = call, FontSize = 13, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center,
                        Foreground = UiKit.Brush(Math.Abs(edge) < 3 ? "#FACC15" : edge > 0 ? "#4ADE80" : "#F87171") };
                    Grid.SetColumn(tag, 1); grid.Children.Add(tag); duels.Children.Add(grid);
                }
                Duel("Khi bạn tấn công", "Tấn công của bạn", own.Attack, "phòng ngự đối thủ", other.Defence);
                Duel("Khi đối thủ tấn công", "Phòng ngự của bạn", own.Defence, "tấn công đối thủ", other.Attack);
                Duel("Tranh chấp tuyến giữa", "Tuyến giữa của bạn", own.Midfield, "tuyến giữa đối thủ", other.Midfield);
                Duel("Thay người & chấn thương", "Dự bị của bạn", own.Depth, "dự bị đối thủ", other.Depth);
                matchup = ConceptUi.Card("Đối đầu từng khu vực", duels);
            }
            if (own.StyleFit < 55) verdict.Add($"Đội hình chưa hợp lối {StyleName(mine.Style()).ToLowerInvariant()}: thử lối chơi khác trong bảng bên dưới.");
            // Styles are ranked by how well the XI's attributes meet each style's demands; the role score barely moves with style.
            var styles = Enum.GetValues<TacticalStyle>().Select(s => (Style: s, Score: RateTactics(squads[ownClub.Representative.Club!.Address], mine.Formation(), s))).OrderByDescending(x => x.Score.StyleFit).ToArray();
            var styleList = new StackPanel { Spacing = 6, Margin = new Thickness(14) };
            foreach (var (s, score) in styles) styleList.Children.Add(Bar(StyleName(s), score.StyleFit, null));
            styleList.Children.Add(ScoutText("% = trung bình thuộc tính lối chơi đòi hỏi của đội hình mạnh nhất."));
            var formations = ScoutFormations.All.Select(f => (Formation: f, Score: RateTactics(squads[ownClub.Representative.Club!.Address], f, mine.Style()))).OrderByDescending(x => x.Score.Overall).ToArray();
            var formationList = new StackPanel { Spacing = 6, Margin = new Thickness(14) };
            foreach (var (f, score) in formations) formationList.Children.Add(Bar(f.Name, score.Overall, null));
            var lineups = new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = 14, Children = { Lineup($"Đội hình mạnh nhất · {ownClub.Name}", own, ownClub, mine.Formation(), mine.Style()) } };
            if (other is not null) lineups.Children.Add(Lineup($"Đội hình mạnh nhất · {rival.Club()!.Name}", other, rival.Club()!, rival.Formation(), rival.Style()));
            result.Content = new StackPanel { Spacing = 14, Children = {
                headline,
                ConceptUi.Card(other is null ? "Chấm điểm theo tuyến" : "So sánh theo tuyến · bạn (xanh) – đối thủ (tím)", bars),
                matchup,
                ConceptUi.Card("Nhận định", ScreenLayout.Inset(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = string.Join("\n", verdict.DefaultIfEmpty("Chọn đối thủ để so sánh.")), FontSize = 13, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap } } })),
                new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 320, Gap = 14, Children = {
                    ConceptUi.Card("Lối chơi hợp nhất với đội của bạn", styleList), ConceptUi.Card("Sơ đồ hợp nhất với đội của bạn", formationList) } },
                lineups,
                ScoutText("Điểm = trung bình điểm vai trò của đội hình mạnh nhất (tool tự xếp từ cầu thủ CLB). Sơ đồ và lối chơi chọn tay: tool chưa đọc được sơ đồ/vai trò đang dùng trong save. Không phải dự đoán kết quả trận."),
            } };
        }
        mine.OnChange(Render); rival.OnChange(Render);
        Render();
        return new StackPanel { Spacing = 14, Margin = new Thickness(0, 10), Children = {
            ScreenLayout.Heading("Tactics Rating", "Chấm điểm đội hình theo sơ đồ và lối chơi, so với đối thủ hoặc bất kỳ đội nào trong save."),
            new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 380, Gap = 14, Children = { ConceptUi.Card("Đội của bạn", ScreenLayout.Inset(mine.Panel)), ConceptUi.Card("Đội so sánh", ScreenLayout.Inset(rival.Panel)) } },
            result,
            CommunityTacticsPanel((formation, style) => mine.Set(formation, style)) } };
    }
}
