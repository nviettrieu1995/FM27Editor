using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Staff;

public sealed record CounterLineupSlot(PlayerPosition Position, string RoleCode, PlayerRecord? Player, double Score);

public sealed record TacticalSetupRating(double Defence, double Midfield, double Attack, double Overall, double StyleFit, double Depth);

public sealed record CounterRivalProfile(
    ScoutFormation Formation,
    TacticalStyle? Style,
    double Defence,
    double Midfield,
    double Attack,
    IReadOnlyList<CounterLineupSlot> Slots,
    StaffRecord? Coach = null,
    IReadOnlyList<StaffTendency>? Tendencies = null,
    CoachTacticRead? CoachRead = null);

public sealed record CounterWeakness(string Code, string En, string Vi, int Severity);

public sealed record CounterSetupRecommendation(
    ScoutFormation Formation,
    TacticalStyle Style,
    double MatchupScore,
    double SquadOverall,
    double StyleFit,
    double CounterBonus,
    IReadOnlyList<(string En, string Vi)> Reasons);

public sealed record CounterAnalysisResult(
    IReadOnlyList<CounterWeakness> Weaknesses,
    IReadOnlyList<CounterSetupRecommendation> RankedSetups,
    CounterSetupRecommendation? BestSetup,
    string SummaryEn,
    string SummaryVi);

/// <summary>
/// Analyzes a rival's coach tendencies, formation, line ratings, and player attributes to detect tactical
/// vulnerabilities and rank counter-setups for the user's squad using an injected setup-rating delegate.
/// </summary>
public static class CounterTacticAdvisor
{
    public static CounterAnalysisResult Analyze(
        IReadOnlyList<PlayerRecord> ownSquad,
        CounterRivalProfile? rival,
        Func<IReadOnlyList<PlayerRecord>, ScoutFormation, TacticalStyle, TacticalSetupRating> rateSetup)
    {
        ArgumentNullException.ThrowIfNull(ownSquad);
        ArgumentNullException.ThrowIfNull(rateSetup);

        var weaknesses = new List<CounterWeakness>();
        var styleBonus = Enum.GetValues<TacticalStyle>().ToDictionary(s => s, _ => 0.0);
        var formationBonus = ScoutFormations.All.ToDictionary(f => f.Name, _ => 0.0, StringComparer.Ordinal);
        var styleReasons = Enum.GetValues<TacticalStyle>().ToDictionary(s => s, _ => new List<(string En, string Vi)>());
        var formationReasons = ScoutFormations.All.ToDictionary(f => f.Name, _ => new List<(string En, string Vi)>(), StringComparer.Ordinal);

        void AddStyleEdge(TacticalStyle style, double delta, string en, string vi)
        {
            styleBonus[style] += delta;
            if (delta > 0) styleReasons[style].Add((en, vi));
        }

        void AddFormationEdge(string formationName, double delta, string en, string vi)
        {
            if (!formationBonus.ContainsKey(formationName)) return;
            formationBonus[formationName] += delta;
            if (delta > 0) formationReasons[formationName].Add((en, vi));
        }

        static double AvgAttr(IEnumerable<PlayerRecord> players, params PlayerAttribute[] attrs)
        {
            var list = players.ToArray();
            return list.Length == 0 ? 0 : list.Average(p => attrs.Average(p.Attribute));
        }

        var ownForwards = ownSquad.Where(p =>
            p.Position(PlayerPosition.Striker) >= 15 ||
            p.Position(PlayerPosition.AttackingMidLeft) >= 15 ||
            p.Position(PlayerPosition.AttackingMidRight) >= 15).ToArray();
        if (ownForwards.Length == 0) ownForwards = ownSquad.Where(p => p.Position(PlayerPosition.Goalkeeper) < 15).ToArray();
        double ownForwardPace = AvgAttr(ownForwards, PlayerAttribute.Pace, PlayerAttribute.Acceleration);

        var ownCbs = ownSquad.Where(p => p.Position(PlayerPosition.DefenderCentral) >= 15).ToArray();
        double ownCbAerial = AvgAttr(ownCbs, PlayerAttribute.JumpingReach, PlayerAttribute.Heading);

        if (rival is not null)
        {
            var tendencyMap = (rival.Tendencies ?? [])
                .GroupBy(t => StaffTendencies.TypeName(t.Type))
                .ToDictionary(g => g.Key, g => g.Max(t => (int)t.Level));
            int Tend(string name) => tendencyMap.TryGetValue(name, out var v) ? v : 0;
            int CoachAttr(StaffAttribute attr) => rival.Coach?.Attribute(attr) ?? 10;

            var coachRead = rival.CoachRead ?? (rival.Coach is not null ? CoachTactics.Infer(rival.Coach, rival.Tendencies ?? []) : null);
            var rivalStyle = rival.Style ?? coachRead?.Style ?? TacticalStyle.Balanced;
            bool styleOverridden = rival.Style is { } explicitStyle && (coachRead is null || explicitStyle != coachRead.Style);

            var slotsWithPlayers = rival.Slots.Where(s => s.Player is not null).ToArray();
            var rivalCbs = slotsWithPlayers.Where(s => s.Position == PlayerPosition.DefenderCentral).Select(s => s.Player!).ToArray();
            var rivalGkAndCbs = slotsWithPlayers.Where(s => s.Position is PlayerPosition.Goalkeeper or PlayerPosition.DefenderCentral).Select(s => s.Player!).ToArray();
            var rivalWideDef = slotsWithPlayers.Where(s => s.Position is PlayerPosition.DefenderLeft or PlayerPosition.DefenderRight or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight).ToArray();
            var rivalStrikers = slotsWithPlayers.Where(s => s.Position == PlayerPosition.Striker).Select(s => s.Player!).ToArray();

            double cbPace = AvgAttr(rivalCbs, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            double buildUpComposure = AvgAttr(rivalGkAndCbs, PlayerAttribute.Composure, PlayerAttribute.FirstTouch);

            int depth = CoachAttr(StaffAttribute.Depth);
            int offside = Math.Max(CoachAttr(StaffAttribute.Offside), Tend("Will use offside trap"));
            bool highLine = depth >= 14 || offside >= 14 || ((rival.Coach is null || styleOverridden) && rivalStyle == TacticalStyle.HighPress);

            if (highLine && rivalCbs.Length > 0 && cbPace < 13.0)
            {
                weaknesses.Add(new(
                    "HighLineSlowCbs",
                    $"High defensive line / offside trap paired with slow CBs (avg Pace/Accel {cbPace:0.0}/20): vulnerable to balls in behind.",
                    $"Dâng hàng thủ cao / bẫy việt vị nhưng trung vệ chậm (TB Tốc độ/Tăng tốc {cbPace:0.0}/20): dễ bị chọc khe sau lưng.",
                    3));
                double bonus = ownForwardPace >= 13.0 ? 8.5 : 6.0;
                AddStyleEdge(TacticalStyle.CounterAttack, bonus,
                    ownForwardPace >= 13.0
                        ? $"Fast counter attacks exploit their high line with your pacey forwards ({ownForwardPace:0.0}/20)."
                        : "Fast counter transitions attack the space behind their high defensive line.",
                    ownForwardPace >= 13.0
                        ? $"Phản công nhanh tận dụng hàng thủ dâng cao bằng các tiền đạo tốc độ ({ownForwardPace:0.0}/20)."
                        : "Chuyển trạng thái phản công nhanh khai thác khoảng trống sau lưng hàng thủ dâng cao.");
                foreach (var f in new[] { "4-2-3-1", "4-3-3", "4-2-4", "3-4-3" })
                    AddFormationEdge(f, 2.5, "Forward runners stretch a high defensive line.", "Nhiều mũi nhọn băng xuống phá bẫy việt vị.");
            }
            else if (highLine)
            {
                weaknesses.Add(new(
                    "HighLine",
                    "High defensive line / offside trap leaves space in behind on quick transitions.",
                    "Hàng thủ dâng cao / bẫy việt vị để lộ khoảng trống phía sau khi chuyển trạng thái nhanh.",
                    2));
                AddStyleEdge(TacticalStyle.CounterAttack, 4.0,
                    "Counter-attacks target the space behind a high defensive line.",
                    "Phản công nhanh đánh vào khoảng trống sau lưng hàng thủ dâng cao.");
            }

            int playsOut = Tend("Plays out of defence");
            int directness = CoachAttr(StaffAttribute.Directness);
            bool buildsFromBack = playsOut >= 14 || (rival.Coach is not null && directness <= 7) || ((rival.Coach is null || styleOverridden) && rivalStyle == TacticalStyle.Possession);

            if (buildsFromBack && rivalGkAndCbs.Length > 0 && buildUpComposure < 13.0)
            {
                weaknesses.Add(new(
                    "FragileBuildUp",
                    $"Plays out of defence despite low GK/CB Composure & First Touch (avg {buildUpComposure:0.0}/20): prone to turnovers under pressure.",
                    $"Triển khai bóng từ tuyến dưới dù GK/CB Bình tĩnh & Khống chế bước một thấp (TB {buildUpComposure:0.0}/20): dễ mất bóng khi bị áp sát.",
                    3));
                AddStyleEdge(TacticalStyle.HighPress, 8.0,
                    "High press forces turnovers against low-composure defenders playing out from the back.",
                    "Pressing tầm cao ép sai lầm từ hàng thủ kém bình tĩnh khi triển khai bóng.");
                foreach (var f in new[] { "4-2-3-1", "4-3-3", "4-2-4" })
                    AddFormationEdge(f, 2.5, "Front-foot pressing numbers disrupt short goal-kick build-up.", "Đủ quân số tuyến đầu để vây ráp ngay từ phần sân đối thủ.");
            }
            else if (playsOut >= 14)
            {
                weaknesses.Add(new(
                    "PlaysOutOfDefence",
                    "Commits to playing out from the back; aggressive pressing can disrupt their rhythm.",
                    "Ưu tiên triển khai bóng từ hàng thủ; pressing quyết liệt có thể bẻ gãy nhịp lên bóng.",
                    1));
                AddStyleEdge(TacticalStyle.HighPress, 3.5,
                    "High press disrupts short build-up from the back.",
                    "Pressing tầm cao gây khó khăn cho lối lên bóng ngắn từ tuyến dưới.");
            }

            int width = CoachAttr(StaffAttribute.Width);
            int overlaps = Tend("Will look for overlaps");
            int flankFocus = Tend("Will focus play down flanks");
            int crosses = Tend("Uses crosses");
            if (width >= 14 || overlaps >= 14 || flankFocus >= 14 || crosses >= 14)
            {
                weaknesses.Add(new(
                    "FlankOvercommit",
                    "Commits wide with overlaps/flank focus: leaves space behind advancing full-backs and inside channels.",
                    "Dâng biên và chồng cánh nhiều: hở khoảng trống sau lưng hậu vệ biên và hành lang trong.",
                    2));
                AddStyleEdge(TacticalStyle.CounterAttack, 2.5,
                    "Wide/inside counter outlets punish advancing full-backs.",
                    "Các mũi phản công biên/hành lang trong trừng phạt hậu vệ biên dâng cao.");
                foreach (var f in new[] { "4-2-3-1", "4-3-3", "3-4-3" })
                    AddFormationEdge(f, 2.5, "Wide attackers exploit space left behind overlapping full-backs.", "Tiền đạo cánh khai thác khoảng trống sau lưng hậu vệ biên dâng cao.");
            }

            bool hasWideAttackers = rival.Formation.Slots.Any(s =>
                s.Position is PlayerPosition.AttackingMidLeft or PlayerPosition.AttackingMidRight or PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderRight);
            bool narrowRival = (rival.Coach is not null && width <= 7) || (!hasWideAttackers && slotsWithPlayers.Length > 0);
            bool fourBackFormation = rival.Formation.Slots.Any(s => s.Position is PlayerPosition.DefenderLeft or PlayerPosition.DefenderRight);
            bool missingWideDefenders = fourBackFormation && slotsWithPlayers.Length > 0 && rivalWideDef.Length == 0;
            bool weakRivalFlanks = rivalWideDef.Length > 0 && rivalWideDef.Average(s => s.Score) < 65;

            if (narrowRival || weakRivalFlanks || missingWideDefenders)
            {
                string en = missingWideDefenders
                    ? "Missing wide defenders in a 4-back leaves no natural flank cover: attack down the wings."
                    : weakRivalFlanks
                        ? $"Vulnerable on the flanks (wide defenders avg {rivalWideDef.Average(s => s.Score):0.0}): stretch them with wingers."
                        : "Narrow setup leaves wide zones exposed for wingers and overlapping full-backs.";
                string vi = missingWideDefenders
                    ? "Thiếu hậu vệ biên trong sơ đồ 4 hậu vệ khiến hai cánh hở sườn: nên đánh mạnh vào biên."
                    : weakRivalFlanks
                        ? $"Hành lang cánh mỏng (TB hậu vệ biên {rivalWideDef.Average(s => s.Score):0.0}): nên kéo giãn bằng tiền đạo cánh."
                        : "Đội hình đá hẹp để lộ khoảng trống hai biên cho tiền đạo cánh và hậu vệ biên dâng cao.";
                weaknesses.Add(new("NarrowOrWeakFlanks", en, vi, 2));
                foreach (var f in new[] { "4-3-3", "4-2-3-1", "4-2-4", "3-4-3" })
                    AddFormationEdge(f, 3.0, "Wide wingers stretch a narrow or weak-flanked opponent.", "Tiền đạo cánh kéo giãn đối thủ đá hẹp hoặc yếu biên.");
            }

            int setPieces = Tend("Rely on set pieces");
            int targetMan = Tend("Use target man");
            double rivalTargetAerial = AvgAttr(rivalStrikers, PlayerAttribute.JumpingReach, PlayerAttribute.Heading);
            bool aerialThreat = setPieces >= 14 || targetMan >= 14 || (rivalStrikers.Length > 0 && rivalTargetAerial >= 15.0);
            if (aerialThreat && ownSquad.Count > 0)
            {
                if (ownCbs.Length == 0 || ownCbAerial < 13.0)
                {
                    weaknesses.Add(new(
                        "AerialMismatch",
                        ownCbs.Length == 0
                            ? "Rival targets aerial balls/set pieces while your squad has no natural CBs: reinforce central defence or deny supply via possession."
                            : $"Rival targets aerial balls/set pieces while your CBs average {ownCbAerial:0.0}/20 Jumping & Heading: add a 3rd CB or deny supply via possession.",
                        ownCbs.Length == 0
                            ? "Đối thủ mạnh bóng bổng/cố định trong khi đội bạn không có trung vệ thực thụ: cần gia cố trung tâm hàng thủ hoặc cầm bóng hạn chế tạt/phạt góc."
                            : $"Đối thủ mạnh bóng bổng/cố định trong khi trung vệ của bạn TB Bật nhảy & Đánh đầu chỉ {ownCbAerial:0.0}/20: cân nhắc 3 trung vệ hoặc cầm bóng hạn chế tạt/phạt góc.",
                        2));
                    foreach (var f in new[] { "3-5-2", "3-4-3" })
                        AddFormationEdge(f, 2.5, "Three centre-backs reinforce aerial box defence.", "Sơ đồ 3 trung vệ gia cố khả năng chống bóng bổng trong vòng cấm.");
                    AddStyleEdge(TacticalStyle.Possession, 2.0,
                        "Keeping the ball reduces rival set-piece and crossing volume.",
                        "Giữ bóng nhiều giúp giảm số pha tạt bóng và cố định của đối thủ.");
                }
                else
                {
                    weaknesses.Add(new(
                        "SetPieceReliance",
                        "Rival relies on set pieces or a target man; your CBs have solid aerial cover to contest first balls.",
                        "Đối thủ dựa nhiều vào bóng chết hoặc tiền đạo mục tiêu; trung vệ của bạn đủ sức tranh chấp bóng bổng.",
                        1));
                }
            }

            if (slotsWithPlayers.Length > 0)
            {
                static string LineOf(PlayerPosition p) => p switch
                {
                    PlayerPosition.Goalkeeper or PlayerPosition.DefenderLeft or PlayerPosition.DefenderCentral or PlayerPosition.DefenderRight or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight => "Defence",
                    PlayerPosition.DefensiveMidfielder or PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderCentral or PlayerPosition.MidfielderRight => "Midfield",
                    _ => "Attack",
                };
                var populatedLines = new[]
                {
                    (Key: "Defence", En: "defence", Vi: "hàng thủ", Score: rival.Defence),
                    (Key: "Midfield", En: "midfield", Vi: "tuyến giữa", Score: rival.Midfield),
                    (Key: "Attack", En: "attack", Vi: "hàng công", Score: rival.Attack),
                }.Where(l => slotsWithPlayers.Any(s => LineOf(s.Position) == l.Key)).ToArray();

                if (populatedLines.Length > 0)
                {
                    var weakestLine = populatedLines.MinBy(l => l.Score);
                    var strongestLine = populatedLines.MaxBy(l => l.Score);
                    if ((populatedLines.Length > 1 && strongestLine.Score - weakestLine.Score >= 2.0) || weakestLine.Score < 70)
                    {
                        weaknesses.Add(new(
                            "WeakestLine",
                            $"Weakest rival line is {weakestLine.En} ({weakestLine.Score:0.0}).",
                            $"Tuyến yếu nhất của đối thủ là {weakestLine.Vi} ({weakestLine.Score:0.0}).",
                            2));

                        if (weakestLine.Key == "Defence")
                        {
                            AddStyleEdge(TacticalStyle.CounterAttack, 2.0, "Direct attacks test their weakest defensive line.", "Lên bóng trực diện đánh thẳng vào hàng thủ yếu nhất của đối thủ.");
                            AddStyleEdge(TacticalStyle.HighPress, 2.0, "High press pins back their vulnerable defence.", "Pressing tầm cao ghim chặt hàng thủ yếu của đối thủ.");
                            foreach (var f in new[] { "4-2-4", "4-3-3", "4-2-3-1" })
                                AddFormationEdge(f, 1.5, "Aggressive front line targets their weak defence.", "Hàng công đông người khai thác hàng thủ yếu.");
                        }
                        else if (weakestLine.Key == "Midfield")
                        {
                            AddStyleEdge(TacticalStyle.Possession, 3.0, "Possession overwhelms their weakest midfield line.", "Kiểm soát bóng áp đảo tuyến giữa yếu nhất của đối thủ.");
                            foreach (var f in new[] { "3-5-2", "4-3-3", "4-2-3-1" })
                                AddFormationEdge(f, 2.0, "Central midfield numbers control the middle third.", "Áp đảo quân số trung tuyến để kiểm soát khu trung lộ.");
                        }
                        else
                        {
                            AddStyleEdge(TacticalStyle.HighPress, 2.0, "Their modest attack allows you to push higher safely.", "Hàng công đối thủ không quá sắc bén, có thể tự tin dâng cao pressing.");
                            AddStyleEdge(TacticalStyle.Possession, 1.5, "Control tempo against a less threatening forward line.", "Giữ nhịp trận đấu trước hàng công ít đe dọa của đối thủ.");
                        }
                    }
                }

                var weakestSlot = slotsWithPlayers.OrderBy(s => s.Score).First();
                weaknesses.Add(new(
                    "WeakestSlot",
                    $"Weakest rival slot: {weakestSlot.RoleCode} ({weakestSlot.Player!.DisplayName}, {weakestSlot.Score:0}).",
                    $"Vị trí yếu nhất của đối thủ: {weakestSlot.RoleCode} ({weakestSlot.Player!.DisplayName}, {weakestSlot.Score:0}).",
                    1));
                if (weakestSlot.Position is PlayerPosition.DefenderLeft or PlayerPosition.DefenderRight or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight)
                {
                    foreach (var f in new[] { "4-3-3", "4-2-3-1", "4-2-4", "3-4-3" })
                        AddFormationEdge(f, 1.5, $"Wide attackers target their weak {weakestSlot.RoleCode} flank.", $"Tiền đạo cánh khoét vào vị trí {weakestSlot.RoleCode} yếu của đối thủ.");
                }
            }

            // General tactical style matchup baseline.
            switch (rivalStyle)
            {
                case TacticalStyle.HighPress:
                    AddStyleEdge(TacticalStyle.CounterAttack, 2.0, "Direct counters bypass a high press.", "Phản công trực diện vượt qua lớp pressing tầm cao.");
                    break;
                case TacticalStyle.Possession:
                    AddStyleEdge(TacticalStyle.HighPress, 2.0, "Pressing disrupts a patient possession side.", "Pressing phá nhịp kiểm soát bóng của đối thủ.");
                    break;
                case TacticalStyle.CounterAttack:
                    AddStyleEdge(TacticalStyle.Possession, 2.0, "Controlled possession starves counter-attacking transitions.", "Kiểm soát bóng chắc chắn hạn chế cơ hội phản công của đối thủ.");
                    AddStyleEdge(TacticalStyle.Balanced, 1.5, "Structured shape avoids getting caught on the break.", "Cấu trúc cân bằng hạn chế bị hở sườn khi mất bóng.");
                    break;
            }
        }

        if (ownSquad.Count == 0)
        {
            return new(
                weaknesses.OrderByDescending(w => w.Severity).ToArray(),
                [],
                null,
                "Load your squad players to rank counter-tactic setups.",
                "Hãy chọn đội có cầu thủ để xếp hạng các phương án khắc chế.");
        }

        var ranked = new List<CounterSetupRecommendation>();
        foreach (var formation in ScoutFormations.All)
        {
            foreach (var style in Enum.GetValues<TacticalStyle>())
            {
                var rating = rateSetup(ownSquad, formation, style);
                double counterBonus = Math.Clamp(styleBonus[style] + formationBonus[formation.Name], -6.0, 14.0);
                double matchup = rating.Overall <= 0
                    ? 0
                    : Math.Clamp(rating.Overall * 0.78 + rating.StyleFit * 0.22 + counterBonus, 0, 100);
                var reasons = styleReasons[style].Concat(formationReasons[formation.Name]).Distinct().Take(4).ToList();
                if (reasons.Count == 0)
                    reasons.Add(($"Strong squad fit ({rating.Overall:0.0} overall, {rating.StyleFit:0.0} style).",
                        $"Phù hợp nhân sự của đội ({rating.Overall:0.0} tổng thể, {rating.StyleFit:0.0} lối đá)."));
                ranked.Add(new(formation, style, matchup, rating.Overall, rating.StyleFit, counterBonus, reasons));
            }
        }

        var ordered = ranked
            .OrderByDescending(r => r.MatchupScore)
            .ThenByDescending(r => r.SquadOverall)
            .ThenByDescending(r => r.StyleFit)
            .ToArray();
        var best = ordered[0];
        var orderedWeaknesses = weaknesses.OrderByDescending(w => w.Severity).ToArray();

        static string StyleEn(TacticalStyle style) => style switch
        {
            TacticalStyle.Possession => "Possession",
            TacticalStyle.HighPress => "High Press",
            TacticalStyle.CounterAttack => "Counter-Attack",
            _ => "Balanced",
        };
        static string StyleVi(TacticalStyle style) => style switch
        {
            TacticalStyle.Possession => "Kiểm soát bóng",
            TacticalStyle.HighPress => "Pressing tầm cao",
            TacticalStyle.CounterAttack => "Phản công",
            _ => "Cân bằng",
        };
        string bestStyleEn = StyleEn(best.Style);
        string bestStyleVi = StyleVi(best.Style);
        string summaryEn = orderedWeaknesses.Length == 0
            ? $"Recommended: {best.Formation.Name} ({bestStyleEn}) — {best.MatchupScore:0.0} matchup score based on your squad's strongest fit."
            : $"Recommended: {best.Formation.Name} ({bestStyleEn}) — {best.MatchupScore:0.0} matchup score ({best.CounterBonus:+0.0;-0.0;0.0} tactical edge) targeting {orderedWeaknesses.Length} rival signal(s).";
        string summaryVi = orderedWeaknesses.Length == 0
            ? $"Đề xuất: {best.Formation.Name} ({bestStyleVi}) — điểm đối đầu {best.MatchupScore:0.0} dựa trên độ hợp nhân sự đội bạn."
            : $"Đề xuất: {best.Formation.Name} ({bestStyleVi}) — điểm đối đầu {best.MatchupScore:0.0} (lợi thế chiến thuật {best.CounterBonus:+0.0;-0.0;0.0}) nhắm vào {orderedWeaknesses.Length} điểm yếu đối thủ.";

        return new(orderedWeaknesses, ordered, best, summaryEn, summaryVi);
    }
}
