using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record ScoutComparisonRow(string Name, string Similarity, string CA, string Gap);
    sealed record LegendComparisonRow(string Name, string Now, string Future, string Ability);

    /// <summary>A historical preset as a comparable record: its ratings and positions, nothing else.</summary>
    internal static PlayerRecord LegendAsPlayer(PlayerLegend legend)
    {
        var raw = new byte[64];
        foreach (var (attribute, value) in legend.Attributes) raw[(int)attribute] = (byte)(Math.Clamp(value, 1, 20) * 5);
        var positions = new byte[Enum.GetValues<PlayerPosition>().Length];
        foreach (var (position, value) in legend.Positions) positions[(int)position] = (byte)Math.Clamp(value, 0, 20);
        return new PlayerRecord
        {
            Address = 0x4C45_0000_0000_0000UL | (uint)legend.Id, VtableRva = 0, Id = legend.Id, CommonName = legend.Name,
            CurrentAbility = (short)legend.CurrentAbility, PotentialAbility = (short)legend.PotentialAbility, Height = 0,
            HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0,
            RawAttributes = raw, AttributeScale = 5, Positions = positions, Personality = new byte[8],
        };
    }
    Control PotentialScoutPanel(PlayerRecord player)
    {
        var root = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        root.Children.Add(ScreenLayout.Heading(Loc.T("Now vs Potential", "Hiện tại & Tiềm năng"), Loc.T("Compares style with players in the loaded data; the PA projection is a scenario, not a certainty.", "So lối chơi với các cầu thủ trong dữ liệu đã tải; mức PA dự kiến chỉ là giả định, không chắc chắn.")));
        var position = new ComboBox { ItemsSource = Enum.GetValues<PlayerPosition>(), SelectedItem = Enum.GetValues<PlayerPosition>().OrderByDescending(player.Position).First(), MinWidth = 170 };
        var role = new ComboBox { ItemsSource = RoleScores.All.Select(r => r.Code).ToArray(), SelectedItem = RoleScores.BestFitRole(player).Role.Code, MinWidth = 120 };
        void RefreshRoles()
        {
            if (position.SelectedItem is not PlayerPosition pos) return;
            var available = TacticalScout.RolesFor(pos);
            role.ItemsSource = available.Select(r => r.Code).ToArray();
            role.SelectedItem = available.OrderByDescending(r => RoleScores.Evaluate(r, player)).FirstOrDefault()?.Code;
        }
        RefreshRoles();
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 150 };
        position.MinWidth = 230; role.MinWidth = 220;
        ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(role); ScreenLayout.ScoutPicker(style);
        // Runs by itself on open and after every choice; a newer choice cancels the run in progress.
        root.Children.Add(new WrapPanel { Children = { ScoutField(Loc.T("Position", "Vị trí"), position), ScoutField(Loc.T("Role", "Vai trò"), role), ScoutField(Loc.T("Style", "Lối đá"), style) } });
        var summary = ScoutText(Loc.F(Loc.T("CA {0} / PA {1} | Age {2}", "CA {0} / PA {1} | {2} tuổi"), player.CurrentAbility, player.PotentialAbility > 0 ? player.PotentialAbility.ToString() : Loc.T("unknown", "chưa rõ"), player.Age?.ToString() ?? "?")); root.Children.Add(summary);
        root.Children.Add(ScoutText(Loc.T("The projection is an assumed ceiling if he develops to PA, keeping his strengths in proportion; it's not a firm prediction. Injuries, playing time, environment and training affect real development.", "Mức dự kiến là trần giả định nếu cầu thủ phát triển hết tới PA và giữ nguyên thế mạnh; không phải dự đoán chắc chắn. Chấn thương, thời gian ra sân, môi trường và tập luyện đều ảnh hưởng tới phát triển thực tế.")));
        DataGrid Table()
        {
            var t = ToolGrid.Create(); t.Height = 180;
            ScoutColumn(t, Loc.T("Comparison player", "Cầu thủ để so"), "Name", 240); ScoutColumn(t, Loc.T("Style match %", "Giống lối chơi %"), "Similarity", 150);
            ScoutColumn(t, "CA", "CA", 70); ScoutColumn(t, Loc.T("CA gap", "Chênh CA"), "Gap", 100); return t;
        }
        var now = Table(); var future = Table();
        var nowView = ScreenLayout.TableState(now, out var nowState);
        var futureView = ScreenLayout.TableState(future, out var futureState);
        root.Children.Add(new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 590, Children = {
            UiKit.Card(Loc.T("Who he resembles now in the loaded data", "Hiện giờ giống ai trong dữ liệu đã tải"), nowView),
            UiKit.Card(Loc.T("Who he'd be close to at his PA ceiling", "Nếu chạm trần PA thì gần ai"), futureView) } });
        now.ItemsSource = future.ItemsSource = Array.Empty<ScoutComparisonRow>();
        var legends = ToolGrid.Create(); legends.Height = 200;
        ScoutColumn(legends, Loc.T("Legend", "Huyền thoại"), "Name", 260); ScoutColumn(legends, Loc.T("Match now %", "Giống hiện tại %"), "Now", 140);
        ScoutColumn(legends, Loc.T("Match at PA %", "Giống khi đạt PA %"), "Future", 160); ScoutColumn(legends, Loc.T("Legend CA / PA", "CA / PA huyền thoại"), "Ability", 150);
        root.Children.Add(UiKit.Card(Loc.T("Which legend he resembles", "Giống huyền thoại nào"), legends));
        var explanation = ScoutText(""); root.Children.Add(explanation);
        CancellationTokenSource? work = null; int version = 0;
        void Reset()
        {
            work?.Cancel(); ++version;
            now.ItemsSource = future.ItemsSource = null; explanation.Text = "";
            nowState.IsVisible = futureState.IsVisible = true;
            nowState.Content = futureState.Content = null;
            nowState.Content = ScreenLayout.Empty(Loc.T("Comparing…", "Đang so sánh…"), Loc.T("Results update as you change the options.", "Kết quả tự cập nhật khi bạn đổi lựa chọn."));
            futureState.Content = ScreenLayout.Empty(Loc.T("Comparing…", "Đang so sánh…"), Loc.T("Results update as you change the options.", "Kết quả tự cập nhật khi bạn đổi lựa chọn."));
            summary.Text = $"CA {player.CurrentAbility} / PA {(player.PotentialAbility > 0 ? player.PotentialAbility.ToString() : "?")}";
        }
        async void Run()
        {
            Reset();
            if (position.SelectedItem is not PlayerPosition pos || role.SelectedItem is not string code || style.SelectedItem is not TacticalStyle chosenStyle) return;
            var r = RoleScores.All.Single(r => r.Code == code);
            if (!TacticalScout.RolesFor(pos).Contains(r)) { explanation.Text = Loc.T("Pick a role that fits the position.", "Chọn vai trò hợp với vị trí."); return; }
            var candidates = ScoutPlayers().Where(p => p.Gender == player.Gender).ToArray();
            work?.Cancel(); work?.Dispose(); work = new(); var token = work.Token; int current = ++version;
            nowState.IsVisible = futureState.IsVisible = false;
            try
            {
                var result = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    var rating = TacticalScout.Rate(player, r, pos, chosenStyle);
                    var projected = player.PotentialAbility is > 0 and <= 200 && player.PotentialAbility >= player.CurrentAbility ? TacticalScout.ProjectPlayer(player) : null;
                    var currentMatches = TacticalScout.Comparisons(player, candidates, r, pos);
                    token.ThrowIfCancellationRequested();
                    var futureMatches = projected is null ? [] : TacticalScout.Comparisons(projected, candidates, r, pos);
                    // Legends compared by attribute shape for the role; ability gap is shown, not used to rank.
                    var legendRows = PlayerLegends.All.Select(LegendAsPlayer).Where(l => l.Position(pos) >= 15)
                        .Select(l => (Legend: l, Now: TacticalScout.Similarity(player, l, r), Future: projected is null ? (double?)null : TacticalScout.Similarity(projected, l, r)))
                        .OrderByDescending(x => x.Future ?? x.Now).Take(8).ToArray();
                    return (rating, projected, currentMatches, futureMatches, legendRows);
                }, token);
                if (current != version || token.IsCancellationRequested) return;
                ScoutComparisonRow Row(PlayerMatch m) => new(m.Player.DisplayName, m.Similarity.ToString("0.0"), m.Player.CurrentAbility.ToString(), m.AbilityGap.ToString("0"));
                now.ItemsSource = result.currentMatches.Select(Row).ToArray(); future.ItemsSource = result.futureMatches.Select(Row).ToArray();
                legends.ItemsSource = result.legendRows.Select(x => new LegendComparisonRow(x.Legend.DisplayName, x.Now.ToString("0.0"), x.Future is { } f ? f.ToString("0.0") : Loc.T("PA unknown", "PA chưa rõ"),
                    $"{x.Legend.CurrentAbility} / {x.Legend.PotentialAbility}")).ToArray();
                nowState.IsVisible = result.currentMatches.Count == 0;
                futureState.IsVisible = result.futureMatches.Count == 0;
                nowState.Content = ScreenLayout.Empty(Loc.T("No players to compare", "Không có cầu thủ để so"), Loc.T("No candidates in the same position in the loaded data.", "Dữ liệu đang tải chưa có ai cùng vị trí."));
                futureState.Content = result.projected is null ? ScreenLayout.Empty(Loc.T("Can't project yet", "Chưa dự đoán được"), Loc.T("PA is unknown or not above current CA.", "PA chưa rõ hoặc không cao hơn CA hiện tại."))
                    : ScreenLayout.Empty(Loc.T("No players to compare", "Không có cầu thủ để so"), Loc.T("No candidates in the same position in the loaded data.", "Dữ liệu đang tải chưa có ai cùng vị trí."));
                var potential = result.projected is null ? null : TacticalScout.Rate(result.projected, r, pos, chosenStyle);
                summary.Text = Loc.T($"Now: {result.rating.Grade} {result.rating.Score:0.0} | CA {player.CurrentAbility} / RCA {RcaCalculator.Calculate(player)} | ", $"Hiện tại: {result.rating.Grade} {result.rating.Score:0.0} | CA {player.CurrentAbility} / RCA {RcaCalculator.Calculate(player)} |") +
                    (potential is null ? Loc.T("Potential: no valid PA", "Tiềm năng: chưa có PA hợp lệ") : Loc.T($"Assumed ceiling: {potential.Grade} {potential.Score:0.0} | PA {player.PotentialAbility} / projected RCA {RcaCalculator.Calculate(result.projected!)} | CA–PA room {Math.Max(0, player.PotentialAbility - player.CurrentAbility)}", $"Trần giả định: {potential.Grade} {potential.Score:0.0} | PA {player.PotentialAbility} / RCA dự kiến {RcaCalculator.Calculate(result.projected!)} | Còn lên được {Math.Max(0, player.PotentialAbility - player.CurrentAbility)} CA"));
                var best = result.futureMatches.FirstOrDefault();
                string Name(PlayerAttribute a) => AttributeLabel(a);
                var strong = r.Primary.Where(a => player.Attribute(a) >= 15).OrderByDescending(player.Attribute).Select(a => $"{Name(a)} {player.Attribute(a)}").ToArray();
                var weak = r.Primary.Where(a => player.Attribute(a) < 11).OrderBy(player.Attribute).Select(a => $"{Name(a)} {player.Attribute(a)}").ToArray();
                explanation.Text = Loc.F(Loc.T("Strengths: {0}\nNeeds work: {1}\n", "Điểm mạnh: {0}\nCần cải thiện: {1}\n"), strong.Length > 0 ? string.Join(", ", strong) : Loc.T("no key attribute at 15 or above yet", "chưa có chỉ số chính nào từ 15 trở lên"), weak.Length > 0 ? string.Join(", ", weak) : Loc.T("no key attribute below 11", "không có chỉ số chính nào dưới 11")) +
                    (best is null ? Loc.T("Not enough data to find a future comparison.", "Chưa đủ dữ liệu để tìm người so sánh trong tương lai.") : best.Similarity < 75 ? Loc.T("A distinct style within the loaded comparison group; not enough to call him a one-of-a-kind star.", "Lối chơi khá khác biệt so với nhóm đã tải; chưa đủ cơ sở để nói là ngôi sao có một không hai.") : Loc.T($"Closest future match: {best.Player.DisplayName}. A similar style doesn't mean the same level.", $"Tương lai gần giống nhất: {best.Player.DisplayName}. Giống lối chơi không có nghĩa là cùng đẳng cấp.")) +
                    Loc.T("\nSimilarity: compares attribute differences around the profile average over the role's attributes; the ranking includes the CA gap. Only players with position familiarity ≥15/20 are compared.", "\nĐộ giống: so độ chênh các chỉ số quanh mức trung bình, trên nhóm chỉ số của vai trò; xếp hạng có tính cả chênh lệch CA. Chỉ so với cầu thủ quen vị trí từ 15/20 trở lên.");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (current == version) explanation.Text = UserMessage.For(ex); }
        }
        position.SelectionChanged += (_, _) => { RefreshRoles(); Run(); };
        role.SelectionChanged += (_, _) => Run(); style.SelectionChanged += (_, _) => Run();
        root.AttachedToVisualTree += (_, _) => Run();
        root.DetachedFromVisualTree += (_, _) => { work?.Cancel(); ++version; };
        return root;
    }
}
