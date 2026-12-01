namespace Fm27Editor.Core.Players;

public enum TraitVerdict { Neutral, Recommended, Discouraged, Conflict }

/// <summary>One preferred move's tool profile: the attributes it leans on and the role groups it suits.</summary>
public sealed record TraitProfile(PlayerAttribute[] Basis, RoleGroup[] Groups, bool Negative = false, PlayerAttribute? WeakOpposite = null);

/// <summary>
/// Tool advice for preferred moves. Fit is the mean of each trait's basis attributes (×5 for a percentage); a trait is
/// suggested at 75% or more when it suits the role group, and flagged when owned at 50% or less, when it is a negative habit,
/// or when the scout rating penalises it. Restraint traits ("runs with ball rarely"…) are suggested when the opposite
/// attribute is weak. Profiles are an editor heuristic from FM conventions, not game data.
/// </summary>
public static class TraitAdvice
{
    const RoleGroup D = RoleGroup.Defence, M = RoleGroup.Midfield, W = RoleGroup.Wing, A = RoleGroup.Attack, G = RoleGroup.Goalkeeper;
    static TraitProfile P(PlayerAttribute[] basis, params RoleGroup[] groups) => new(basis, groups);
    static readonly RoleGroup[] Outfield = [D, M, W, A];
    static PlayerAttribute[] At(params PlayerAttribute[] a) => a;
    const PlayerAttribute Dri = PlayerAttribute.Dribbling, Pac = PlayerAttribute.Pace, Acc = PlayerAttribute.Acceleration, Agi = PlayerAttribute.Agility,
        Otb = PlayerAttribute.OffTheBall, Ant = PlayerAttribute.Anticipation, Wor = PlayerAttribute.WorkRate, Sta = PlayerAttribute.Stamina,
        Pas = PlayerAttribute.Passing, Cmp = PlayerAttribute.Composure, Dec = PlayerAttribute.Decisions, Vis = PlayerAttribute.Vision,
        Tec = PlayerAttribute.Technique, Lon = PlayerAttribute.LongShots, Fin = PlayerAttribute.Finishing, Str = PlayerAttribute.Strength,
        Cro = PlayerAttribute.Crossing, Fla = PlayerAttribute.Flair, Mar = PlayerAttribute.Marking, Con = PlayerAttribute.Concentration,
        Agg = PlayerAttribute.Aggression, Fir = PlayerAttribute.FirstTouch, Tea = PlayerAttribute.Teamwork, Jum = PlayerAttribute.JumpingReach,
        Pos = PlayerAttribute.Positioning, Tck = PlayerAttribute.Tackling, Bra = PlayerAttribute.Bravery, Fre = PlayerAttribute.FreeKicks,
        Hea = PlayerAttribute.Heading, Thr = PlayerAttribute.LongThrows, Lft = PlayerAttribute.LeftFoot, Rgt = PlayerAttribute.RightFoot;

    /// <summary>Profiles by preferred-move bit; null where the move is a habit or career choice with no attribute basis.</summary>
    public static readonly IReadOnlyDictionary<int, TraitProfile> Profiles = new Dictionary<int, TraitProfile>
    {
        [0] = P(At(Dri, Pac, Acc), W, A), [1] = P(At(Dri, Pac, Acc), W, A), [2] = P(At(Dri, Agi, Acc), M, A),
        [3] = P(At(Otb, Ant, Fin), M, W, A), [4] = P(At(Otb, Pac, Wor), W, A), [5] = P(At(Otb, Sta, Wor), D, M, W),
        [6] = P(At(Pas, Cmp, Dec), D, M), [7] = P(At(Vis, Pas, Tec, Dec), M), [8] = P(At(Lon, Tec), M, A),
        [9] = P(At(Lon, Fin, Str), M, A), [10] = P(At(Fin, Cmp, Tec), W, A), [11] = P(At(Tec, Lon, Cro), M, W, A),
        [12] = P(At(Dri, Cmp, Agi), A), [13] = P(At(Otb, Ant, Pac), A), [14] = P(At(Tec, Fla), M, W, A),
        [15] = P(At(Mar, Con, Agg), D, M), [17] = new(At(), Outfield, Negative: true),
        [18] = P(At(Str, Fir, Cmp), A), [19] = P(At(Fir, Pas, Vis, Tea), M, A), [20] = P(At(Pas, Fir, Tea, Otb), M, W, A),
        [21] = P(At(Fin, Tec, Cmp, Fla), A), [22] = P(At(Pas, Vis, Dec, Tea, Cmp), M), [23] = P(At(Tec, Agi, Fla, Jum), A),
        [24] = P(At(Tea, Vis, Pas), M), [25] = new(At(), [D, M], WeakOpposite: Vis), [26] = P(At(Cmp, Dec), M),
        [27] = P(At(Pac, Acc, Dri), W, A), [30] = new(At(), Outfield, Negative: true), [31] = P(At(Otb, Ant, Sta), M),
        [32] = P(At(Dri, Cmp, Tec), D, M), [33] = P(At(Pos, Con), D, M), [35] = P(At(Fla, Dri, Tec), W, A),
        [36] = P(At(Fre, Lon), M, W, A), [37] = P(At(Tck, Agg, Bra), D, M), [38] = P(At(Pos, Dec, Con), D, M),
        [39] = P(At(Dri, Tec, Lon), W, A), [40] = P(At(Cro, Pac, Sta), D, W), [42] = P(At(Fin, Tec, Cmp), A),
        [43] = P(At(Pas, Vis, Tec), D, M), [44] = P(At(Fir, Tec, Str), A), [45] = P(At(Fre, Lon, Str), M, W, A),
        [46] = P(At(Dri, Fla, Agi), W, A), [47] = P(At(Pas, Vis), D, M, W), [50] = P(At(Thr), D, W),
        [51] = P(At(Dri, Pac, Acc), M, W, A), [52] = new(At(), [D, M], WeakOpposite: Dri), [54] = P(At(Str, Hea, Jum), A),
        [55] = P(At(Thr), G), [56] = new(At(), Outfield, WeakOpposite: Lon), [57] = P(At(Dri, Tec, Rgt), W, A),
        [58] = P(At(Dri, Tec, Lft), W, A), [59] = P(At(Cro, Vis), D, W), [60] = P(At(Dri, Cmp, Pas), D),
    };

    /// <summary>Pairs a player should not hold together.</summary>
    public static readonly (int A, int B)[] ConflictPairs = [(51, 52), (7, 25), (37, 38), (8, 56), (40, 39), (40, 57), (40, 58), (5, 33), (46, 52)];

    /// <summary>Fit 0–100 from the trait's basis attributes; null when the trait has no attribute basis.</summary>
    public static double? Fit(PlayerRecord player, int bit) =>
        Profiles.TryGetValue(bit, out var p) && p.Basis.Length > 0 ? p.Basis.Average(player.Attribute) * 5 : null;

    static bool Suits(TraitProfile p, RoleDefinition role) => p.Groups.Contains(role.Group);

    static readonly int[] LeftSide = [0, 57], RightSide = [1, 58];
    static bool IsLeft(PlayerPosition p) => p is PlayerPosition.DefenderLeft or PlayerPosition.WingBackLeft or PlayerPosition.MidfielderLeft or PlayerPosition.AttackingMidLeft;
    static bool IsRight(PlayerPosition p) => p is PlayerPosition.DefenderRight or PlayerPosition.WingBackRight or PlayerPosition.MidfielderRight or PlayerPosition.AttackingMidRight;

    /// <summary>With a position, flank traits are kept only for that flank: none for central players, left ones on the left.</summary>
    public static ulong Recommended(PlayerRecord player, RoleDefinition role, PlayerPosition? position = null)
    {
        ulong result = 0;
        foreach (var (bit, p) in Profiles)
        {
            if (p.Negative || !Suits(p, role)) continue;
            if (position is { } at && (LeftSide.Contains(bit) && !IsLeft(at) || RightSide.Contains(bit) && !IsRight(at))) continue;
            bool good = p.WeakOpposite is { } weak ? player.Attribute(weak) <= 9 : Fit(player, bit) >= 75;
            if (good) result |= 1UL << bit;
        }
        return result;
    }

    /// <summary>Owned traits the tool would drop: negative habits, poor fit, or a scout penalty for this role and style.</summary>
    public static ulong Discouraged(PlayerRecord player, RoleDefinition role, TacticalStyle style)
    {
        ulong result = (style == TacticalStyle.Possession ? 1UL << 30 : 0) | (role.Group == RoleGroup.Defence ? 1UL << 5 : 0);
        foreach (var (bit, p) in Profiles)
            if (p.Negative || Fit(player, bit) <= 50 || p.WeakOpposite is { } weak && player.Attribute(weak) >= 15) result |= 1UL << bit;
        return result;
    }

    public static IEnumerable<int> ConflictsWith(int bit, ulong moves) =>
        ConflictPairs.Where(p => p.A == bit || p.B == bit).Select(p => p.A == bit ? p.B : p.A).Where(o => (moves >> o & 1) != 0);

    public static TraitVerdict Verdict(int bit, ulong moves, ulong recommended, ulong discouraged)
    {
        bool owned = (moves >> bit & 1) != 0;
        if (owned && ConflictsWith(bit, moves).Any()) return TraitVerdict.Conflict;
        if (owned && (discouraged >> bit & 1) != 0) return TraitVerdict.Discouraged;
        if ((recommended >> bit & 1) != 0 && !ConflictsWith(bit, moves).Any()) return TraitVerdict.Recommended;
        return TraitVerdict.Neutral;
    }
}
