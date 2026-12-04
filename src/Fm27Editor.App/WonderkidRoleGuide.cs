using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

internal sealed record WonderkidPositionOption(PlayerPosition Position, int Familiarity)
{
    public override string ToString() => $"{WonderkidRoleGuide.PositionName(Position)} · {Familiarity}/20";
}
internal sealed record WonderkidRoleOption(RoleDefinition Definition, double Score)
{
    public override string ToString() => $"{WonderkidRoleGuide.Name(Definition)} · {WonderkidRoleGuide.Duty(Definition)} [{Definition.Code}] · {Score:0.0}%";
}
internal static class WonderkidRoleGuide
{
    public static IReadOnlyList<WonderkidPositionOption> Positions(PlayerRecord player) => Enum.GetValues<PlayerPosition>()
        .Where(p => player.Position(p) >= 2).OrderByDescending(player.Position).Select(p => new WonderkidPositionOption(p, player.Position(p))).ToArray();
    public static string PositionName(PlayerPosition p) => p switch
    {
        PlayerPosition.Goalkeeper => Loc.T("Goalkeeper (GK)", "Thủ môn (GK)"), PlayerPosition.DefenderCentral => Loc.T("Centre-back (CB)", "Trung vệ (CB)"),
        PlayerPosition.DefenderLeft => Loc.T("Left back (LB)", "Hậu vệ trái (LB)"), PlayerPosition.DefenderRight => Loc.T("Right back (RB)", "Hậu vệ phải (RB)"),
        PlayerPosition.WingBackLeft => Loc.T("Left wing-back (LWB)", "Hậu vệ cánh trái (LWB)"), PlayerPosition.WingBackRight => Loc.T("Right wing-back (RWB)", "Hậu vệ cánh phải (RWB)"),
        PlayerPosition.DefensiveMidfielder => Loc.T("Defensive midfielder (DM)", "Tiền vệ phòng ngự (DM)"), PlayerPosition.MidfielderCentral => Loc.T("Central midfielder (CM)", "Tiền vệ trung tâm (CM)"),
        PlayerPosition.MidfielderLeft => Loc.T("Left midfielder (LM)", "Tiền vệ trái (LM)"), PlayerPosition.MidfielderRight => Loc.T("Right midfielder (RM)", "Tiền vệ phải (RM)"),
        PlayerPosition.AttackingMidCentral => Loc.T("Attacking midfielder (AM)", "Tiền vệ tấn công (AM)"), PlayerPosition.AttackingMidLeft => Loc.T("Left winger (LW)", "Tiền đạo cánh trái (LW)"),
        PlayerPosition.AttackingMidRight => Loc.T("Right winger (RW)", "Tiền đạo cánh phải (RW)"), _ => Loc.T("Striker (ST)", "Tiền đạo (ST)"),
    };
    public static string Duty(RoleDefinition r) => r.Name.Contains("Cover", StringComparison.Ordinal) ? Loc.T("Cover", "Bọc lót")
        : r.Name.Contains("Stopper", StringComparison.Ordinal) ? Loc.T("Stopper", "Dâng lên dập")
        : r.Code.EndsWith("(A)", StringComparison.Ordinal) ? Loc.T("Attack", "Tấn công")
        : r.Code.EndsWith("(S)", StringComparison.Ordinal) ? Loc.T("Support", "Hỗ trợ") : Loc.T("Defence", "Phòng ngự");
    public static string Name(RoleDefinition r) => r.Code.Split(' ')[0] switch
    {
        "AM" => Loc.T("Attacking midfielder", "Tiền vệ tấn công"), "AP" => Loc.T("Advanced playmaker", "Nhạc trưởng dâng cao"), "DLP" => Loc.T("Deep-lying playmaker", "Nhạc trưởng lùi sâu"),
        "CM" => Loc.T("Central midfielder", "Tiền vệ trung tâm"), "DM" => Loc.T("Defensive midfielder", "Tiền vệ phòng ngự"), "BBM" => Loc.T("Box-to-box midfielder", "Tiền vệ con thoi"), "BWM" => Loc.T("Ball-winning midfielder", "Tiền vệ đánh chặn"),
        "MEZ" => "Mezzala", "CAR" => "Carrilero", "RPM" => Loc.T("Roaming playmaker", "Nhạc trưởng di động"), "RGA" => "Regista", "VOL" => "Segundo Volante", "HB" => "Half Back",
        "GK" => Loc.T("Goalkeeper", "Thủ môn"), "SK" => Loc.T("Sweeper keeper", "Thủ môn quét"), "CD" => Loc.T("Centre-back", "Trung vệ"), "BPD" => Loc.T("Ball-playing defender", "Trung vệ chơi bóng"),
        "NCB" => Loc.T("No-nonsense centre-back", "Trung vệ phá bóng"), "WCB" => Loc.T("Wide centre-back", "Trung vệ lệch biên"), "L" => "Libero", "FB" => Loc.T("Full-back", "Hậu vệ biên"), "WB" => Loc.T("Wing-back", "Hậu vệ cánh"),
        "CWB" => Loc.T("Complete wing-back", "Hậu vệ cánh toàn diện"), "IWB" => Loc.T("Inverted wing-back", "Hậu vệ cánh bó vào trong"), "NFB" => Loc.T("No-nonsense full-back", "Hậu vệ biên an toàn"),
        "W" => Loc.T("Winger", "Tiền vệ chạy cánh"), "IW" => Loc.T("Inverted winger", "Cầu thủ chạy cánh nghịch chân"), "IF" => Loc.T("Inside forward", "Tiền đạo cánh bó vào trong"), "WM" => Loc.T("Wide midfielder", "Tiền vệ cánh"), "DW" => Loc.T("Defensive winger", "Cầu thủ cánh thiên phòng ngự"),
        "WP" => Loc.T("Wide playmaker", "Nhạc trưởng dạt cánh"), "WTM" => Loc.T("Wide target forward", "Tiền đạo mục tiêu dạt cánh"), "RMD" => "Raumdeuter",
        "AF" => Loc.T("Advanced forward", "Tiền đạo cắm dâng cao"), "P" => Loc.T("Poacher", "Sát thủ vòng cấm"), "PF" => Loc.T("Pressing forward", "Tiền đạo pressing"), "DLF" => Loc.T("Deep-lying forward", "Tiền đạo lùi sâu"), "CF" => Loc.T("Complete forward", "Tiền đạo toàn diện"),
        "TF" or "TM" => Loc.T("Target forward", "Tiền đạo mục tiêu"), "FN" or "F9" => Loc.T("False nine", "Số 9 ảo"), "SS" => Loc.T("Shadow striker", "Tiền đạo ẩn"), "T" => "Trequartista",
        _ => r.Name.Split(" (")[0],
    };
    public static string Explain(PlayerRecord p, RoleDefinition role, PlayerPosition position, TacticalStyle style)
    {
        var rating = TacticalScout.Rate(p, role, position, style);
        string Attr(PlayerAttribute a) => $"{ScoutingLabels.Attribute(a)} {p.Attribute(a)}";
        string operation = Duty(role) switch
        {
            var d when d == Loc.T("Attack", "Tấn công") => Loc.T("Focus on creating danger, getting into the box or finishing moves; needs support roles behind.", "Chuyên tạo đột biến, xâm nhập vòng cấm hoặc dứt điểm; cần người hỗ trợ phía sau."),
            var d when d == Loc.T("Support", "Hỗ trợ") => Loc.T("Focus on linking the lines, offering a passing option and helping nearby teammates.", "Chuyên kết nối các tuyến, làm điểm nhận chuyền và hỗ trợ đồng đội gần đó."),
            var d when d == Loc.T("Cover", "Bọc lót") => Loc.T("Focus on covering space behind teammates; needs reading of the game and recovery pace.", "Chuyên bọc lót khoảng trống sau lưng đồng đội; cần đọc tình huống tốt và tốc độ lui về."),
            var d when d == Loc.T("Stopper", "Dâng lên dập") => Loc.T("Focus on stepping up to challenge; needs teammates covering the space behind.", "Chuyên dâng lên tranh chấp; cần đồng đội bọc khoảng trống phía sau."),
            _ => Loc.T("Focus on keeping the defensive shape and not leaving gaps when the ball is lost.", "Chuyên giữ cự ly phòng ngự, tránh để lộ khoảng trống khi mất bóng."),
        };
        return Loc.T($"{Name(role)} — {Duty(role)} ({role.Code})\n{role.Name}\n{operation}\nPosition familiarity {p.Position(position)}/20 · Fit with current role/tactic {rating.Grade} {rating.Score:0.0}/100\n", $"{Name(role)} — {Duty(role)} ({role.Code})\n{role.Name}\n{operation}\nĐộ quen vị trí {p.Position(position)}/20 · Độ hợp vai trò/chiến thuật hiện tại {rating.Grade} {rating.Score:0.0}/100\n") +
            Loc.T($"Key attributes (weight 3): {string.Join(", ", role.Primary.Select(Attr))}\nSupporting attributes (weight 2): {string.Join(", ", role.Secondary.Select(Attr))}\n", $"Chỉ số trọng tâm (trọng số 3): {string.Join(", ", role.Primary.Select(Attr))}\nChỉ số hỗ trợ (trọng số 2): {string.Join(", ", role.Secondary.Select(Attr))}\n") +
            Loc.T($"{style} style demands: {string.Join(", ", TacticalScout.Demands(style).Select(ScoutingLabels.Attribute))}\n", $"Lối chơi {style} cần: {string.Join(", ", TacticalScout.Demands(style).Select(ScoutingLabels.Attribute))}\n") +
            (rating.Risks.Count == 0 ? Loc.T("No warnings for the current role's thresholds.", "Không có cảnh báo nào theo ngưỡng của vai trò hiện tại.") : Loc.T("Needs work: ", "Cần bù thêm:") + string.Join("; ", rating.Risks)) +
            Loc.T("\nThis is the editor's role model; it doesn't change position, preferred foot or duties in the game's tactic.", "\nĐây là cách editor tự chấm vai trò; không tự đổi vị trí, chân thuận hay nhiệm vụ trong chiến thuật của game.");
    }
}
