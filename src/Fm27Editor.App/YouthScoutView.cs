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
        var run = new Button { Content = Loc.T("Rate youth team by role", "Đánh giá đội trẻ theo vai trò") }; var cancel = new Button { Content = Loc.T("Cancel", "Hủy"), IsEnabled = false };
        page.Children.Add(new WrapPanel { Children = { ScoutField(Loc.T("Max age", "Tuổi tối đa"), limit), ScoutField(Loc.T("Position", "Vị trí"), position), ScoutField(Loc.T("Role", "Vai trò"), role), run, cancel } });
        var summary = ScoutText(Loc.T("Pick a club or My team above. Rating shows role fit; CA/PA show the current level and potential ceiling.", "Chọn CLB hoặc Đội của tôi ở trên. Điểm cho biết độ hợp vai trò; CA/PA cho biết trình hiện tại và trần tiềm năng.")); page.Children.Add(summary);
        var table = ToolGrid.Create(); table.Height = 380;
        foreach (var (label, path, width) in new[] { (Loc.T("Player", "Cầu thủ"), "Name", 170), (Loc.T("Age", "Tuổi"), "Age", 55), ("Role", "Role", 85), (Loc.T("Now", "Hiện tại"), "Current", 95), (Loc.T("PA ceiling", "Trần PA"), "Potential", 95), ("CA", "CA", 55), ("PA", "PA", 55), (Loc.T("Room", "Còn lên"), "Gap", 65), (Loc.T("Readiness", "Sẵn sàng"), "Readiness", 180) }) ScoutColumn(table, label, path, width);
        page.Children.Add(table);
        var detail = ScoutText(""); page.Children.Add(detail);
        var open = new Button { Content = Loc.T("Open profile / Potential Scout", "Mở hồ sơ / Potential Scout"), IsEnabled = false }; page.Children.Add(open);
        CancellationTokenSource? work = null; int version = 0;
        void Reset()
        {
            work?.Cancel(); ++version; run.IsEnabled = true; cancel.IsEnabled = false; table.ItemsSource = null;
            detail.Text = ""; open.IsEnabled = false; summary.Text = Loc.T("Settings or club changed. Press Rate youth team by role to update.", "Thiết lập hoặc CLB đã đổi. Bấm Đánh giá đội trẻ theo vai trò để cập nhật.");
        }
        limit.ValueChanged += (_, _) => Reset(); role.SelectionChanged += (_, _) => Reset();
        run.Click += async (_, _) =>
        {
            if (context() is null) { summary.Text = Loc.T("Pick a club or My team first.", "Chọn CLB hoặc Đội của tôi trước."); return; }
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
                        p.Position(pos) < 15 ? Loc.T("Needs position training", "Cần tập thêm vị trí") : benchmark is null ? Loc.T("No first-team benchmark yet", "Chưa có mốc so với đội một") : now.Score >= benchmark - 5 ? Loc.T("Close to first-team level", "Gần trình đội một") : Loc.T("Needs more development", "Cần phát triển thêm"));
                }).OrderByDescending(r => r.Player.PotentialAbility).ToArray(), token);
                if (request != version || token.IsCancellationRequested) return;
                table.ItemsSource = rated;
                summary.Text = Loc.T($"{context()?.ClubName}: {youth.Length} players ≤{maxAge} | {code} | ", $"{context()?.ClubName}: {youth.Length} cầu thủ ≤{maxAge} | {code} |") + (youth.Length == 0 ? Loc.T("No players in the age range.", "Không có cầu thủ nào đúng độ tuổi.") : Loc.T($"Average CA {youth.Average(p => p.CurrentAbility):0.0}; known PA {youth.Count(p => p.PotentialAbility > 0)}/{youth.Length}", $"CA trung bình {youth.Average(p => p.CurrentAbility):0.0}; biết PA {youth.Count(p => p.PotentialAbility > 0)}/{youth.Length}")) +
                    (benchmark is null ? Loc.T(" | Not enough first-team data for this position.", " | Chưa đủ dữ liệu đội một ở vị trí này.") : Loc.T($" | Benchmark of the club's top 3 players >{maxAge}: {benchmark:0.0}. Close: within 5 points.", $" | Mốc của top 3 cầu thủ >{maxAge} tuổi trong CLB: {benchmark:0.0}. Gần trình: chênh không quá 5 điểm."));
            }
            catch (OperationCanceledException) { if (request == version) summary.Text = Loc.T("Cancelled.", "Đã hủy."); }
            catch (Exception ex) { if (request == version) summary.Text = UserMessage.For(ex); }
            finally { if (request == version) { run.IsEnabled = true; cancel.IsEnabled = false; } }
        };
        table.SelectionChanged += (_, _) =>
        {
            open.IsEnabled = table.SelectedItem is YouthScoutRow;
            if (table.SelectedItem is YouthScoutRow r && position.SelectedItem is PlayerPosition pos && role.SelectedItem is string code)
            {
                var rating = TacticalScout.Rate(r.Player, RoleScores.All.Single(d => d.Code == code), pos, style());
                detail.Text = Loc.F(Loc.T("{0}: {1}\nStrengths: {2}\nNeeds work: {3}\nPA is an assumed ceiling, not a guarantee. Open the profile → Potential Scout to see who he resembles.", "{0}: {1}\nĐiểm mạnh: {2}\nCần cải thiện: {3}\nPA chỉ là trần giả định, không chắc sẽ đạt tới. Mở hồ sơ → Potential Scout để xem cậu ấy giống ai."), r.Name, r.Readiness, string.Join(", ", rating.Reasons), string.Join("; ", rating.Risks));
            }
        };
        open.Click += (_, _) => { if (table.SelectedItem is YouthScoutRow r) { pendingSection = "Potential Scout"; OpenPlayerFromSquad(r.Player); } };
        cancel.Click += (_, _) => work?.Cancel();
        page.DetachedFromVisualTree += (_, _) => { work?.Cancel(); ++version; run.IsEnabled = true; cancel.IsEnabled = false; };
        return Reset;
    }
}
