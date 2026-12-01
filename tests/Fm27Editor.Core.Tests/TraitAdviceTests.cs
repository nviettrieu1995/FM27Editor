using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class TraitAdviceTests
{
    static RoleDefinition Role(string code) => RoleScores.All.Single(r => r.Code == code);

    /// <summary>All attributes 10, with the given overrides (display scale, stored ×5).</summary>
    static PlayerRecord With(params (PlayerAttribute Attribute, int Value)[] overrides)
    {
        var player = WonderkidScoutTests.Player();
        var raw = (byte[])player.RawAttributes.Clone();
        foreach (var (a, v) in overrides) raw[(int)a] = (byte)(v * 5);
        return TacticalScout.Copy(player, raw, player.CurrentAbility, player.PreferredMoveBits, player.Positions, player.PotentialAbility, 5);
    }

    [Fact] public void FitIsTheMeanOfTheBasisOnAHundredScale()
    {
        // Runs With Ball Down Left: Dribbling, Pace, Acceleration = (18 + 19 + 20) / 3 × 5 = 95.
        var p = With((PlayerAttribute.Dribbling, 18), (PlayerAttribute.Pace, 19), (PlayerAttribute.Acceleration, 20));
        Assert.Equal(95, TraitAdvice.Fit(p, 0)!.Value, 6);
        Assert.Null(TraitAdvice.Fit(p, 48)); // career choice, no attribute basis
    }

    [Fact] public void FastSelfishForwardGetsAttackingTraitsNotPlaymaking()
    {
        var forward = With((PlayerAttribute.Dribbling, 18), (PlayerAttribute.Pace, 19), (PlayerAttribute.Acceleration, 20), (PlayerAttribute.Finishing, 18),
            (PlayerAttribute.Composure, 17), (PlayerAttribute.Technique, 18), (PlayerAttribute.Passing, 15), (PlayerAttribute.Vision, 15),
            (PlayerAttribute.Decisions, 15), (PlayerAttribute.Teamwork, 9));
        ulong recommended = TraitAdvice.Recommended(forward, Role("AF (A)"));
        Assert.NotEqual(0UL, recommended & (1UL << 0));   // runs down left, 95%
        Assert.NotEqual(0UL, recommended & (1UL << 10));  // places shots: (18+17+18)/3×5 ≈ 88%
        Assert.Equal(0UL, recommended & (1UL << 22));     // dictates tempo is a midfield trait
        Assert.Equal(0UL, recommended & (1UL << 7));      // tries killer balls is a midfield trait
    }

    [Fact] public void WeakFitAndNegativeHabitsAreFlaggedOnlyWhenOwned()
    {
        var plain = WonderkidScoutTests.Player(); // all 10: every basis trait fits 50%
        ulong discouraged = TraitAdvice.Discouraged(plain, Role("AF (A)"), TacticalStyle.Balanced);
        Assert.NotEqual(0UL, discouraged & (1UL << 10));
        Assert.NotEqual(0UL, discouraged & (1UL << 17)); // argues with officials
        Assert.Equal(TraitVerdict.Discouraged, TraitAdvice.Verdict(10, 1UL << 10, 0, discouraged));
        Assert.Equal(TraitVerdict.Neutral, TraitAdvice.Verdict(10, 0, 0, discouraged));
    }

    [Fact] public void RestraintTraitIsSuggestedWhenTheOppositeIsWeak()
    {
        // Runs With Ball Rarely suits defenders and midfielders whose Dribbling is 9 or lower.
        var defender = RoleScores.All.First(r => r.Group == RoleGroup.Defence);
        Assert.NotEqual(0UL, TraitAdvice.Recommended(With((PlayerAttribute.Dribbling, 8)), defender) & (1UL << 52));
        Assert.Equal(0UL, TraitAdvice.Recommended(With((PlayerAttribute.Dribbling, 12)), defender) & (1UL << 52));
    }

    [Fact] public void FlankTraitsFollowThePosition()
    {
        // Runs With Ball Down Left (0) / Right (1): (Dri, Pac, Acc) = 95% for this winger-like profile.
        var fast = With((PlayerAttribute.Dribbling, 18), (PlayerAttribute.Pace, 19), (PlayerAttribute.Acceleration, 20));
        var role = Role("AF (A)");
        ulong central = TraitAdvice.Recommended(fast, role, PlayerPosition.Striker);
        Assert.Equal(0UL, central & ((1UL << 0) | (1UL << 1)));
        ulong left = TraitAdvice.Recommended(fast, role, PlayerPosition.AttackingMidLeft);
        Assert.NotEqual(0UL, left & (1UL << 0));
        Assert.Equal(0UL, left & (1UL << 1));
    }

    [Fact] public void OwnedConflictingPairIsFlaggedOnBothSides()
    {
        ulong moves = (1UL << 37) | (1UL << 38);
        Assert.Equal(TraitVerdict.Conflict, TraitAdvice.Verdict(37, moves, 0, 0));
        Assert.Equal(TraitVerdict.Conflict, TraitAdvice.Verdict(38, moves, 0, 0));
        Assert.Equal(TraitVerdict.Neutral, TraitAdvice.Verdict(37, 1UL << 37, 0, 0));
    }
}
