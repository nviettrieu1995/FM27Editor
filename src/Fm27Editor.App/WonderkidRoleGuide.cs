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
        PlayerPosition.Goalkeeper => "Thủ môn (GK)", PlayerPosition.DefenderCentral => "Trung vệ (CB)",
        PlayerPosition.DefenderLeft => "Hậu vệ trái (LB)", PlayerPosition.DefenderRight => "Hậu vệ phải (RB)",
        PlayerPosition.WingBackLeft => "Hậu vệ cánh trái (LWB)", PlayerPosition.WingBackRight => "Hậu vệ cánh phải (RWB)",
        PlayerPosition.DefensiveMidfielder => "Tiền vệ phòng ngự (DM)", PlayerPosition.MidfielderCentral => "Tiền vệ trung tâm (CM)",
        PlayerPosition.MidfielderLeft => "Tiền vệ trái (LM)", PlayerPosition.MidfielderRight => "Tiền vệ phải (RM)",
        PlayerPosition.AttackingMidCentral => "Tiền vệ công trung lộ (AM)", PlayerPosition.AttackingMidLeft => "Tiền đạo cánh trái (LW)",
        PlayerPosition.AttackingMidRight => "Tiền đạo cánh phải (RW)", _ => "Tiền đạo (ST)",
    };
    public static string Duty(RoleDefinition r) => r.Name.Contains("Cover", StringComparison.Ordinal) ? "Bọc lót"
        : r.Name.Contains("Stopper", StringComparison.Ordinal) ? "Dập"
        : r.Code.EndsWith("(A)", StringComparison.Ordinal) ? "Tấn công"
        : r.Code.EndsWith("(S)", StringComparison.Ordinal) ? "Hỗ trợ" : "Phòng ngự";
    public static string Name(RoleDefinition r) => r.Code.Split(' ')[0] switch
    {
        "AM" => "Tiền vệ công", "AP" => "Tiền vệ kiến thiết nâng cao", "DLP" => "Tiền vệ kiến thiết lùi sâu",
        "CM" => "Tiền vệ trung tâm", "DM" => "Tiền vệ phòng ngự", "BBM" => "Tiền vệ con thoi", "BWM" => "Tiền vệ thu hồi bóng",
        "MEZ" => "Mezzala", "CAR" => "Carrilero", "RPM" => "Tiền vệ kiến thiết cơ động", "REG" => "Regista", "HB" => "Half Back",
        "GK" => "Thủ môn", "SK" => "Thủ môn quét", "CD" => "Trung vệ", "BPD" => "Trung vệ phát động bóng",
        "NCB" => "Trung vệ phá bóng", "WCB" => "Trung vệ lệch cánh", "L" => "Libero", "FB" => "Hậu vệ biên", "WB" => "Hậu vệ cánh",
        "CWB" => "Hậu vệ cánh toàn diện", "IWB" => "Hậu vệ cánh bó trong", "NFB" => "Hậu vệ biên an toàn",
        "W" => "Cầu thủ chạy cánh", "IW" => "Cầu thủ chạy cánh nghịch", "IF" => "Tiền đạo cánh bó trong", "WM" => "Tiền vệ cánh", "DW" => "Cầu thủ cánh phòng ngự",
        "WP" => "Tiền vệ kiến thiết cánh", "WTM" => "Tiền đạo mục tiêu lệch cánh", "RMD" => "Raumdeuter",
        "AF" => "Tiền đạo nâng cao", "P" => "Tiền đạo săn bàn", "PF" => "Tiền đạo pressing", "DLF" => "Tiền đạo lùi sâu", "CF" => "Tiền đạo toàn diện",
        "TF" or "TM" => "Tiền đạo mục tiêu", "FN" or "F9" => "Số 9 ảo", "SS" => "Tiền đạo ẩn", "T" => "Trequartista",
        _ => r.Name.Split(" (")[0],
    };
    public static string Explain(PlayerRecord p, RoleDefinition role, PlayerPosition position, TacticalStyle style)
    {
        var rating = TacticalScout.Rate(p, role, position, style);
        string Attr(PlayerAttribute a) => $"{ScoutingLabels.Attribute(a)} {p.Attribute(a)}";
        string operation = Duty(role) switch
        {
            "Tấn công" => "Ưu tiên tạo đột biến, xâm nhập hoặc kết thúc pha bóng; cần các vai trò hỗ trợ phía sau.",
            "Hỗ trợ" => "Ưu tiên liên kết các tuyến, tạo điểm nhận/chuyền và hỗ trợ đồng đội ở gần.",
            "Bọc lót" => "Ưu tiên che khoảng trống sau đồng đội; cần đọc tình huống và tốc độ hồi phục.",
            "Dập" => "Ưu tiên bước lên tranh chấp; cần đồng đội bọc khoảng trống phía sau.",
            _ => "Ưu tiên giữ cấu trúc phòng ngự và hạn chế để lộ khoảng trống khi mất bóng.",
        };
        return $"{Name(role)} — {Duty(role)} ({role.Code})\n{role.Name}\n{operation}\nĐộ quen vị trí {p.Position(position)}/20 · Hợp role/tactics hiện tại {rating.Grade} {rating.Score:0.0}/100\n" +
            $"Chỉ số trọng tâm (trọng số 3): {string.Join(", ", role.Primary.Select(Attr))}\nChỉ số hỗ trợ (trọng số 2): {string.Join(", ", role.Secondary.Select(Attr))}\n" +
            $"Yêu cầu phong cách {style}: {string.Join(", ", TacticalScout.Demands(style).Select(ScoutingLabels.Attribute))}\n" +
            (rating.Risks.Count == 0 ? "Không có cảnh báo theo ngưỡng role hiện tại." : "Điểm cần bù: " + string.Join("; ", rating.Risks)) +
            "\nĐây là mô hình role của editor; không tự thay vị trí, chân thuận hoặc nhiệm vụ trong tactics của game.";
    }
}
