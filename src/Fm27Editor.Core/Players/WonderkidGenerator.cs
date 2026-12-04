namespace Fm27Editor.Core.Players;

public enum BuffLevel { Chicken, Low, Normal, Pro, ProMax, Imba }
public sealed record AbilityBand(int Minimum, int Maximum)
{
    public void Validate()
    {
        if (Minimum < 1 || Maximum > 200 || Minimum > Maximum)
            throw new ArgumentOutOfRangeException(nameof(Minimum), "CA must be 1–200, minimum first.");
    }
}
public sealed record WonderkidSettings(IReadOnlyDictionary<BuffLevel, AbilityBand> Bands)
{
    public static WonderkidSettings Defaults => new(new Dictionary<BuffLevel, AbilityBand>
    {
        [BuffLevel.Chicken] = new(100, 120), [BuffLevel.Low] = new(120, 130),
        [BuffLevel.Normal] = new(130, 150), [BuffLevel.Pro] = new(150, 170),
        [BuffLevel.ProMax] = new(170, 185), [BuffLevel.Imba] = new(185, 200),
    });
}
public sealed record WonderkidPlan(int CurrentAbility, int PotentialAbility, int RecommendedAbility,
    IReadOnlyDictionary<PlayerAttribute, int> Attributes, ulong PreferredMoves, string Signature,
    byte[]? SourcePositions = null, int? SourceLeftFoot = null, int? SourceRightFoot = null);

/// <summary>Generates a draft only. Uses the existing RCA estimator; not a match-engine growth simulation.</summary>
public static class WonderkidGenerator
{
    // Movement/playmaking traits only. Retirement, behaviour, set pieces and unknown flags survive.
    public static readonly int[] ManagedTraitBits = [0, 1, 2, 3, 4, 5, 6, 7, 10, 13, 15, 18, 19, 20, 22, 24, 25, 27, 31, 33, 35, 37, 38, 39, 40, 43, 46, 47, 51, 52, 54, 56, 57, 58, 59, 60];
    public static readonly ulong ManagedTraits = ManagedTraitBits.Aggregate(0UL, (m, b) => m | (1UL << b));

    public static WonderkidPlan Generate(PlayerRecord player, RoleDefinition role, PlayerPosition position,
        AbilityBand band, int pa, int seed, TacticalStyle style = TacticalStyle.Balanced, PlayerRecord? writeBasis = null)
    {
        band.Validate();
        if (!TacticalScout.RolesFor(position).Contains(role)) throw new ArgumentException("Role is incompatible with the selected position.");
        if (pa is < 1 or > 200 || band.Minimum > pa)
            throw new ArgumentOutOfRangeException(nameof(pa), "PA must be 1–200 and at least the minimum CA.");
        if (player.Position(position) < 2) throw new ArgumentException("Choose a position this player can play.");
        var random = new Random(seed);
        int target = random.Next(band.Minimum, Math.Min(band.Maximum, pa) + 1);
        var attributes = Enum.GetValues<PlayerAttribute>().ToDictionary(a => a, player.Attribute);
        var relevant = RcaCalculator.AttributeOrder.Where(a =>
            position == PlayerPosition.Goalkeeper || PlayerAttributeInfo.GroupOf(a) != AttributeGroup.Goalkeeping).ToArray();
        var signature = role.Primary[random.Next(role.Primary.Length)];
        foreach (var a in RcaCalculator.AttributeOrder)
            attributes[a] = relevant.Contains(a)
                ? Math.Clamp(7 + random.Next(-3, 4) + (role.Primary.Contains(a) ? 4 : role.Secondary.Contains(a) ? 2 : 0) + (a == signature ? 3 : 0)
                    + (style != TacticalStyle.Balanced && TacticalScout.Demands(style).Contains(a) ? 2 : 0), 1, 20)
                : Math.Clamp(player.Attribute(a), 1, 5);

        int rca = FitBudget(attributes, player.Positions, relevant, target, writeBasis ?? player);
        if (Math.Abs(rca - target) > 3)
            throw new InvalidOperationException($"CA {target} cannot be reached (RCA {rca}, seed {seed}) with retained positions/feet. Choose another range.");
        ulong moves = Traits(player.PreferredMoveBits ?? 0, role, position, attributes);
        return new(target, pa, rca, attributes, moves, $"{role.Name} / {style}: {signature}",
            (byte[])player.Positions.Clone(), player.Attribute(PlayerAttribute.LeftFoot), player.Attribute(PlayerAttribute.RightFoot));
    }

    internal static int FitBudget(Dictionary<PlayerAttribute, int> values, byte[] positions, PlayerAttribute[] relevant, int target, PlayerRecord? preserve = null)
    {
        int Score() => RcaCalculator.Calculate(Raw(values, preserve), positions);
        int best = Score();
        var shape = relevant.ToDictionary(a => a, a => values[a]);
        int chosenShift = 0, closest = Math.Abs(best - target);
        for (int shift = -19; shift <= 19; shift++)
        {
            foreach (var a in relevant) values[a] = Math.Clamp(shape[a] + shift, 1, 20);
            int gap = Math.Abs(Score() - target);
            if (gap < closest) { closest = gap; chosenShift = shift; }
        }
        foreach (var a in relevant) values[a] = Math.Clamp(shape[a] + chosenShift, 1, 20);
        best = Score();
        // Whole-attribute steps preserve the displayed draft and RCA agreement after Save.
        for (int iteration = 0; iteration < 1000 && best != target; iteration++)
        {
            int direction = best < target ? 1 : -1, distance = Math.Abs(best - target);
            PlayerAttribute? chosen = null; int nextScore = best, perturbation = int.MaxValue;
            foreach (var a in relevant)
            {
                int old = values[a];
                if (old + direction is < 1 or > 20) continue;
                values[a] += direction;
                int candidate = Score(); values[a] = old;
                int gap = Math.Abs(candidate - target);
                int drift = Math.Abs(old + direction - Math.Clamp(shape[a] + chosenShift, 1, 20));
                if (gap < distance || gap == distance && candidate == best && drift < perturbation)
                { chosen = a; distance = gap; nextScore = candidate; perturbation = drift; }
            }
            if (chosen is not { } change) break;
            values[change] += direction; best = nextScore;
        }
        return best;
    }

    internal static byte[] Raw(IReadOnlyDictionary<PlayerAttribute, int> attributes, PlayerRecord? preserve = null)
    {
        var raw = new byte[64];
        foreach (var (a, v) in attributes) raw[(int)a] = preserve is not null && preserve.Attribute(a) == v ? preserve.Raw(a) : AttributeScaling.ToRaw(v, preserve?.AttributeScale ?? 5);
        return raw;
    }

    public static ulong Traits(ulong original, RoleDefinition role, PlayerPosition position, IReadOnlyDictionary<PlayerAttribute, int> a)
    {
        ulong moves = original & ~ManagedTraits;
        void Add(int bit) => moves |= 1UL << bit;
        bool Has(PlayerAttribute attr) => role.Primary.Contains(attr);
        if (position == PlayerPosition.Goalkeeper) return original; // No unverified goalkeeper trait assumptions.
        if (Has(PlayerAttribute.Vision) && a[PlayerAttribute.Vision] >= 12 && a[PlayerAttribute.Passing] >= 12) { Add(7); Add(22); }
        else if (role.Group == RoleGroup.Defence) { Add(6); Add(38); }
        if (Has(PlayerAttribute.Finishing) && a[PlayerAttribute.Finishing] >= 12) { Add(10); Add(13); }
        if (Has(PlayerAttribute.Dribbling) && a[PlayerAttribute.Dribbling] >= 12) Add(51); else Add(52);
        if (position is PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight) { Add(40); Add(59); }
        if (position is PlayerPosition.AttackingMidLeft or PlayerPosition.AttackingMidRight)
        {
            bool inverted = role.Code.StartsWith("IF ", StringComparison.Ordinal) || role.Code.StartsWith("IW ", StringComparison.Ordinal);
            var insideFoot = position == PlayerPosition.AttackingMidLeft ? PlayerAttribute.RightFoot : PlayerAttribute.LeftFoot;
            if (inverted && a[insideFoot] >= 12) Add(position == PlayerPosition.AttackingMidLeft ? 57 : 58);
            else if (!inverted) Add(40);
        }
        if (role.Code.StartsWith("DLF", StringComparison.Ordinal) || role.Code.StartsWith("FN", StringComparison.Ordinal)) { Add(19); Add(20); }
        return moves;
    }
}
