using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Staff;

public sealed record CoachTacticLine(string En, string Vi, int Strength);
public sealed record CoachTacticRead(TacticalStyle Style, IReadOnlyList<CoachTacticLine> Instructions, IReadOnlyList<CoachTacticLine> Roles);

/// <summary>
/// Estimates how a coach sets up from his tactical preference attributes (1–20) and tendencies (level 1–20) — the inputs
/// FM's AI builds its tactics from. The live tactic object is not decoded, so this is a forecast of habits, not a readout.
/// </summary>
public static class CoachTactics
{
    const int High = 15, Low = 6;

    public static CoachTacticRead Infer(StaffRecord coach, IEnumerable<StaffTendency> tendencies) =>
        Infer(a => coach.Attribute(a), tendencies.GroupBy(t => StaffTendencies.TypeName(t.Type)).ToDictionary(g => g.Key, g => g.Max(t => (int)t.Level)));

    public static CoachTacticRead Infer(Func<StaffAttribute, int> attr, IReadOnlyDictionary<string, int> tendency)
    {
        int T(string name) => tendency.TryGetValue(name, out var v) ? v : 0;
        int attacking = attr(StaffAttribute.TacticalAttacking), pressing = attr(StaffAttribute.Pressing), tempo = attr(StaffAttribute.Tempo),
            directness = attr(StaffAttribute.Directness), depth = attr(StaffAttribute.Depth), width = attr(StaffAttribute.Width),
            playmaker = attr(StaffAttribute.UseOfPlaymaker), flamboyancy = attr(StaffAttribute.Flamboyancy), offside = attr(StaffAttribute.Offside);
        int counterPress = Math.Max(T("Uses counter-pressing"), T("Uses intense pressing"));
        int counters = T("Use counter-attacks"), playsOut = T("Plays out of defence");
        int sitBack = Math.Max(attr(StaffAttribute.SittingBack), Math.Max(T("Will sit back and defend a lead"), T("Will sit back and protect a lead")));

        var scores = new Dictionary<TacticalStyle, double>
        {
            [TacticalStyle.HighPress] = pressing + .5 * attacking + .5 * tempo + .5 * counterPress,
            [TacticalStyle.Possession] = (21 - directness) + .5 * playsOut + .5 * (21 - tempo) + .5 * playmaker,
            [TacticalStyle.CounterAttack] = directness + .5 * counters + .5 * sitBack + .5 * (21 - attacking),
        };
        var ranked = scores.OrderByDescending(s => s.Value).ToArray();
        var style = ranked[0].Value - ranked[1].Value < 3 ? TacticalStyle.Balanced : ranked[0].Key;

        var lines = new List<CoachTacticLine>();
        void Add(bool when, string en, string vi, int strength) { if (when) lines.Add(new(en, vi, strength)); }
        Add(attacking >= High, "Attacking mentality", "Tâm lý tấn công", attacking);
        Add(attacking <= Low, "Cautious mentality", "Tâm lý thận trọng", attacking);
        Add(pressing >= High, "Presses high and often", "Pressing tầm cao, liên tục", pressing);
        Add(pressing <= Low, "Rarely presses, holds shape", "Ít pressing, giữ đội hình", pressing);
        Add(counterPress >= High, "Counter-presses on losing the ball", "Mất bóng là phản pressing ngay", counterPress);
        Add(depth >= High, "High defensive line", "Dâng hàng thủ cao", depth);
        Add(depth <= Low, "Deep defensive line", "Hàng thủ lùi sâu", depth);
        Add(Math.Max(offside, T("Will use offside trap")) >= High, "Plays the offside trap", "Dùng bẫy việt vị", Math.Max(offside, T("Will use offside trap")));
        Add(tempo >= High, "High tempo", "Nhịp độ nhanh", tempo);
        Add(tempo <= Low, "Slow, patient tempo", "Nhịp độ chậm, kiên nhẫn", tempo);
        Add(directness >= High, "Direct, long passing", "Chuyền thẳng, bóng dài", directness);
        Add(directness <= Low, "Short passing", "Chuyền ngắn", directness);
        Add(width >= High, "Plays wide", "Đá rộng hai biên", width);
        Add(width <= Low, "Plays narrow", "Đá hẹp, dồn trung lộ", width);
        Add(playsOut >= High, "Plays out of defence", "Triển khai bóng từ hàng thủ", playsOut);
        Add(counters >= High, "Counter-attacks", "Phản công nhanh", counters);
        Add(T("Will look for overlaps") >= High, "Full-backs overlap", "Hậu vệ cánh dâng chồng biên", T("Will look for overlaps"));
        Add(T("Will focus play down flanks") >= High, "Attacks down the flanks", "Tấn công qua hai cánh", T("Will focus play down flanks"));
        Add(T("Uses crosses") >= High, "Crosses a lot", "Tạt bóng nhiều", T("Uses crosses"));
        Add(T("Works the ball into the box") >= High, "Works the ball into the box", "Đưa bóng vào vòng cấm bằng phối hợp", T("Works the ball into the box"));
        Add(T("Will use man-marking") >= High, "Man-marking", "Kèm người", T("Will use man-marking"));
        Add(T("Rely on set pieces") >= High, "Relies on set pieces", "Dựa nhiều vào bóng chết", T("Rely on set pieces"));
        Add(sitBack >= High, "Sits back to protect a lead", "Dẫn bàn là lùi về giữ", sitBack);
        Add(Math.Max(flamboyancy, T("Allow creative freedom")) >= High, "Gives players creative freedom", "Cho cầu thủ tự do sáng tạo", Math.Max(flamboyancy, T("Allow creative freedom")));

        var roles = new List<CoachTacticLine>();
        void Role(bool when, string en, string vi, int strength) { if (when) roles.Add(new(en, vi, strength)); }
        Role(playmaker >= 14, "A playmaker in midfield (DLP / AP)", "Có tiền vệ kiến thiết (DLP / AP)", playmaker);
        Role(T("Use target man") >= High, "Target man up front (TM)", "Tiền đạo mục tiêu (TM)", T("Use target man"));
        Role(Math.Max(width, T("Will look for overlaps")) >= High, "Attacking full-backs / wing-backs", "Hậu vệ cánh / wing-back dâng cao", Math.Max(width, T("Will look for overlaps")));
        Role(Math.Max(pressing, counterPress) >= High, "Pressing forward (PF)", "Tiền đạo pressing (PF)", Math.Max(pressing, counterPress));
        Role(sitBack >= High || counters >= High, "Holding midfielder screening the back line (DM)", "Tiền vệ phòng ngự đứng chắn (DM)", Math.Max(sitBack, counters));
        Role(counters >= High && directness >= 12, "Quick runner in behind (AF)", "Tiền đạo băng xuống khoảng trống (AF)", counters);

        return new(style, lines.OrderByDescending(l => l.Strength).ToArray(), roles.OrderByDescending(r => r.Strength).ToArray());
    }
}
