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
        root.Children.Add(ScreenLayout.Heading("Đối chiếu hiện tại & Tiềm năng", "So phong cách với cầu thủ trong dữ liệu đã tải; dự phóng PA là một kịch bản, không phải kết quả chắc chắn."));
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
        root.Children.Add(new WrapPanel { Children = { ScoutField("Vị trí", position), ScoutField("Vai trò", role), ScoutField("Phong cách", style) } });
        var summary = ScoutText($"CA {player.CurrentAbility} / PA {(player.PotentialAbility > 0 ? player.PotentialAbility.ToString() : "chưa xác định")} | Tuổi {player.Age?.ToString() ?? "?"}"); root.Children.Add(summary);
        root.Children.Add(ScoutText("Dự phóng là trần giả định nếu phát triển tới PA, giữ tương quan sở trường; không dự đoán chắc chắn. Chấn thương, thời lượng thi đấu, môi trường và huấn luyện ảnh hưởng phát triển thực tế."));
        DataGrid Table()
        {
            var t = ToolGrid.Create(); t.Height = 180;
            ScoutColumn(t, "Cầu thủ đối chiếu", "Name", 240); ScoutColumn(t, "Giống phong cách %", "Similarity", 150);
            ScoutColumn(t, "CA", "CA", 70); ScoutColumn(t, "Chênh CA", "Gap", 100); return t;
        }
        var now = Table(); var future = Table();
        var nowView = ScreenLayout.TableState(now, out var nowState);
        var futureView = ScreenLayout.TableState(future, out var futureState);
        root.Children.Add(new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 590, Children = {
            UiKit.Card("Hiện tại giống ai trong dữ liệu đã tải", nowView),
            UiKit.Card("Nếu đạt trần PA, gần ai hiện tại", futureView) } });
        now.ItemsSource = future.ItemsSource = Array.Empty<ScoutComparisonRow>();
        var legends = ToolGrid.Create(); legends.Height = 200;
        ScoutColumn(legends, "Huyền thoại", "Name", 260); ScoutColumn(legends, "Giống hiện tại %", "Now", 140);
        ScoutColumn(legends, "Giống khi đạt PA %", "Future", 160); ScoutColumn(legends, "CA / PA huyền thoại", "Ability", 150);
        root.Children.Add(UiKit.Card("Giống huyền thoại nào", legends));
        var explanation = ScoutText(""); root.Children.Add(explanation);
        CancellationTokenSource? work = null; int version = 0;
        void Reset()
        {
            work?.Cancel(); ++version;
            now.ItemsSource = future.ItemsSource = null; explanation.Text = "";
            nowState.IsVisible = futureState.IsVisible = true;
            nowState.Content = futureState.Content = null;
            nowState.Content = ScreenLayout.Empty("Đang đối chiếu…", "Kết quả tự cập nhật theo lựa chọn.");
            futureState.Content = ScreenLayout.Empty("Đang đối chiếu…", "Kết quả tự cập nhật theo lựa chọn.");
            summary.Text = $"CA {player.CurrentAbility} / PA {(player.PotentialAbility > 0 ? player.PotentialAbility.ToString() : "?")}";
        }
        async void Run()
        {
            Reset();
            if (position.SelectedItem is not PlayerPosition pos || role.SelectedItem is not string code || style.SelectedItem is not TacticalStyle chosenStyle) return;
            var r = RoleScores.All.Single(r => r.Code == code);
            if (!TacticalScout.RolesFor(pos).Contains(r)) { explanation.Text = "Chọn role phù hợp vị trí."; return; }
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
                legends.ItemsSource = result.legendRows.Select(x => new LegendComparisonRow(x.Legend.DisplayName, x.Now.ToString("0.0"), x.Future is { } f ? f.ToString("0.0") : "PA chưa xác định",
                    $"{x.Legend.CurrentAbility} / {x.Legend.PotentialAbility}")).ToArray();
                nowState.IsVisible = result.currentMatches.Count == 0;
                futureState.IsVisible = result.futureMatches.Count == 0;
                nowState.Content = ScreenLayout.Empty("Không có cầu thủ đối chiếu", "Chưa có ứng viên cùng vị trí trong dữ liệu đang tải.");
                futureState.Content = result.projected is null ? ScreenLayout.Empty("Chưa thể dự phóng", "PA chưa xác định hoặc không cao hơn CA hiện tại.")
                    : ScreenLayout.Empty("Không có cầu thủ đối chiếu", "Chưa có ứng viên cùng vị trí trong dữ liệu đang tải.");
                var potential = result.projected is null ? null : TacticalScout.Rate(result.projected, r, pos, chosenStyle);
                summary.Text = $"Hiện tại: {result.rating.Grade} {result.rating.Score:0.0} | CA {player.CurrentAbility} / RCA {RcaCalculator.Calculate(player)} | " +
                    (potential is null ? "Tiềm năng: chưa xác định PA hợp lệ" : $"Trần giả định: {potential.Grade} {potential.Score:0.0} | PA {player.PotentialAbility} / RCA dự phóng {RcaCalculator.Calculate(result.projected!)} | Dư địa CA–PA {Math.Max(0, player.PotentialAbility - player.CurrentAbility)}");
                var best = result.futureMatches.FirstOrDefault();
                string Name(PlayerAttribute a) => AttributeLabel(a);
                var strong = r.Primary.Where(a => player.Attribute(a) >= 15).OrderByDescending(player.Attribute).Select(a => $"{Name(a)} {player.Attribute(a)}").ToArray();
                var weak = r.Primary.Where(a => player.Attribute(a) < 11).OrderBy(player.Attribute).Select(a => $"{Name(a)} {player.Attribute(a)}").ToArray();
                explanation.Text = $"Mạnh: {(strong.Length > 0 ? string.Join(", ", strong) : "chưa có thuộc tính chính ≥ 15")}\nCần cải thiện: {(weak.Length > 0 ? string.Join(", ", weak) : "không có thuộc tính chính dưới 11")}\n" +
                    (best is null ? "Chưa đủ dữ liệu để tìm đối chiếu tương lai." : best.Similarity < 75 ? "Phong cách khác biệt trong nhóm đối chiếu đã tải; chưa đủ cơ sở kết luận là ngôi sao độc nhất." : $"Đối chiếu tương lai gần nhất: {best.Player.DisplayName}. Giống phong cách không đồng nghĩa cùng đẳng cấp.") +
                    "\nĐộ giống: so chênh lệch thuộc tính quanh trung bình profile trên nhóm thuộc tính role; xếp hạng có tính chênh CA. Chỉ so cầu thủ quen vị trí ≥15/20.";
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
