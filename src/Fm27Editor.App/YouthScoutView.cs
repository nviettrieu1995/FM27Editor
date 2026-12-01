using Avalonia.Controls;
using Avalonia.Layout;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record YouthScoutRow(PlayerRecord Player, string Name, string Age, string Role, string Current, string Potential, string CA, string PA, string Gap, string Readiness);
    Action AttachYouthScout(StackPanel page, PlayerRecord[] all, Func<PlayerRecord?> context, Func<PlayerRecord, bool> sameClub, Func<TacticalStyle> style)
    {
        var limit = ScoutNumber(15, 23, 21);
        var position = new ComboBox { ItemsSource = Enum.GetValues<PlayerPosition>(), SelectedItem = PlayerPosition.MidfielderCentral, MinWidth = 170 };
        var role = new ComboBox { MinWidth = 120 };
        position.MinWidth = 230; role.MinWidth = 220; ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(role);
        void Roles() { var items = TacticalScout.RolesFor((PlayerPosition)position.SelectedItem!); role.ItemsSource = items.Select(r => r.Code).ToArray(); role.SelectedIndex = 0; }
        Roles(); position.SelectionChanged += (_, _) => Roles();
        var run = new Button { Content = "Đánh giá đội trẻ theo role" }; var cancel = new Button { Content = "Hủy", IsEnabled = false };
        page.Children.Add(new WrapPanel { Children = { ScoutField("Tuổi tối đa", limit), ScoutField("Vị trí", position), ScoutField("Vai trò", role), run, cancel } });
        var summary = ScoutText("Chọn CLB hoặc Đội của tôi ở phía trên. Rating đánh giá độ hợp role, CA/PA cho biết hiện tại và trần tiềm năng."); page.Children.Add(summary);
        var table = ToolGrid.Create(); table.Height = 380;
        foreach (var (label, path, width) in new[] { ("Cầu thủ", "Name", 170), ("Tuổi", "Age", 55), ("Role", "Role", 85), ("Hiện tại", "Current", 95), ("Trần PA", "Potential", 95), ("CA", "CA", 55), ("PA", "PA", 55), ("Dư địa", "Gap", 65), ("Sẵn sàng", "Readiness", 180) }) ScoutColumn(table, label, path, width);
        page.Children.Add(table);
        var detail = ScoutText(""); page.Children.Add(detail);
        var open = new Button { Content = "Mở hồ sơ / Potential Scout", IsEnabled = false }; page.Children.Add(open);
        CancellationTokenSource? work = null; int version = 0;
        void Reset()
        {
            work?.Cancel(); ++version; run.IsEnabled = true; cancel.IsEnabled = false; table.ItemsSource = null;
            detail.Text = ""; open.IsEnabled = false; summary.Text = "Cấu hình/CLB đã đổi. Bấm Đánh giá đội trẻ theo role để cập nhật.";
        }
        limit.ValueChanged += (_, _) => Reset(); role.SelectionChanged += (_, _) => Reset();
        run.Click += async (_, _) =>
        {
            if (context() is null) { summary.Text = "Chọn CLB hoặc Đội của tôi trước."; return; }
            if (role.SelectedItem is not string code || position.SelectedItem is not PlayerPosition pos) return;
            int maxAge = (int)(limit.Value ?? 21); var definition = RoleScores.All.Single(r => r.Code == code); var chosenStyle = style();
            var youth = all.Where(p => sameClub(p) && p.Age is { } age && age >= 0 && age <= maxAge).ToArray();
            var seniors = all.Where(p => sameClub(p) && p.Age > maxAge && p.Position(pos) >= 15).ToArray();
            double? benchmark = seniors.Length == 0 ? null : seniors.Select(p => TacticalScout.Rate(p, definition, pos, chosenStyle).Score).OrderByDescending(s => s).Take(3).Average();
            work?.Cancel(); work?.Dispose(); work = new(); var token = work.Token; int request = ++version; run.IsEnabled = false; cancel.IsEnabled = true;
            try
            {
                var rated = await Task.Run(() => youth.Select(p =>
                {
                    token.ThrowIfCancellationRequested();
                    var now = TacticalScout.Rate(p, definition, pos, chosenStyle); var potential = TacticalScout.Project(p, definition, pos, chosenStyle);
                    return new YouthScoutRow(p, p.DisplayName, p.Age?.ToString() ?? "?", code, $"{now.Grade} {now.Score:0.0}", potential is null ? "?" : $"{potential.Grade} {potential.Score:0.0}", p.CurrentAbility.ToString(), p.PotentialAbility > 0 ? p.PotentialAbility.ToString() : "?", p.PotentialAbility > 0 ? Math.Max(0, p.PotentialAbility - p.CurrentAbility).ToString() : "?",
                        p.Position(pos) < 15 ? "Cần luyện vị trí" : benchmark is null ? "Chưa có mốc đội một" : now.Score >= benchmark - 5 ? "Gần mức đội một" : "Cần phát triển thêm");
                }).OrderByDescending(r => r.Player.PotentialAbility).ToArray(), token);
                if (request != version || token.IsCancellationRequested) return;
                table.ItemsSource = rated;
                summary.Text = $"{context()?.ClubName}: {youth.Length} cầu thủ ≤{maxAge} | {code} | " + (youth.Length == 0 ? "Không có cầu thủ đúng độ tuổi." : $"CA trung bình {youth.Average(p => p.CurrentAbility):0.0}; PA đã biết {youth.Count(p => p.PotentialAbility > 0)}/{youth.Length}") +
                    (benchmark is null ? " | Chưa đủ dữ liệu đội một theo vị trí." : $" | Mốc top 3 cầu thủ >{maxAge} của CLB: {benchmark:0.0}. Gần mức: chênh không quá 5 điểm.");
            }
            catch (OperationCanceledException) { if (request == version) summary.Text = "Đã hủy."; }
            catch (Exception ex) { if (request == version) summary.Text = UserMessage.For(ex); }
            finally { if (request == version) { run.IsEnabled = true; cancel.IsEnabled = false; } }
        };
        table.SelectionChanged += (_, _) =>
        {
            open.IsEnabled = table.SelectedItem is YouthScoutRow;
            if (table.SelectedItem is YouthScoutRow r && position.SelectedItem is PlayerPosition pos && role.SelectedItem is string code)
            {
                var rating = TacticalScout.Rate(r.Player, RoleScores.All.Single(d => d.Code == code), pos, style());
                detail.Text = $"{r.Name}: {r.Readiness}\nMạnh: {string.Join(", ", rating.Reasons)}\nCần cải thiện: {string.Join("; ", rating.Risks)}\nPA là trần giả định, không bảo đảm đạt được. Mở hồ sơ → Potential Scout để so sánh giống ai.";
            }
        };
        open.Click += (_, _) => { if (table.SelectedItem is YouthScoutRow r) { pendingSection = "Potential Scout"; OpenPlayerFromSquad(r.Player); } };
        cancel.Click += (_, _) => work?.Cancel();
        page.DetachedFromVisualTree += (_, _) => { work?.Cancel(); ++version; run.IsEnabled = true; cancel.IsEnabled = false; };
        return Reset;
    }
}
