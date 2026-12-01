using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class WonderkidDraftTests
{
    [Fact]
    public void ManualTraitEditsMergeWithGeneratedTraitsAndKeepTheOriginalWriteGuard()
    {
        var world = new TestWorld();
        var p = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var draft = new PlayerDraft(p);
        var plan = WonderkidGenerator.Generate(p, RoleScores.All.Single(r => r.Code == "AF (A)"), PlayerPosition.Striker, new(110, 110), 180, 42);
        ulong original = 1UL << 62;
        draft.StageWonderkid(plan, original);
        ulong merged = draft.WonderkidTraits!.Value.Value ^ (1UL << 3);
        draft.StagePreferredMoves(original, merged);
        Assert.Equal(original, draft.WonderkidTraits!.Value.Expected);
        Assert.Equal(merged, draft.PreviewPlayer().PreferredMoveBits);
        draft.StageWonderkid(plan, null);
        Assert.Equal(merged, draft.WonderkidTraits!.Value.Value);
    }

    [Fact]
    public void FractionalOriginalBytesAndPendingAttributesUseTheSameWriteBudget()
    {
        var world = new TestWorld();
        var p = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        byte[] raw = [57,47,57,72,82,47,62,37,42,47,62,47,62,52,62,72,52,62,57,67,62,32,52,82,62,52,47,42,57,57,52,62,52,67,42,42,52,52,27,27,27,27,27,27,27,27,27,27,27,52,52,52,52,52,52,52,52,52,52,52,52,52,52,52];
        p = TacticalScout.Copy(p, raw, p.CurrentAbility);
        Array.Fill(p.Positions, (byte)1); p.Positions[(int)PlayerPosition.Striker] = 20;
        var draft = new PlayerDraft(p);
        foreach (var a in RcaCalculator.AttributeOrder)
            draft.Stage(PlayerFields.All.Single(f => f.Group != "Personality" && f.Id == a.ToString()), 20);
        var plan = WonderkidGenerator.Generate(draft.PreviewPlayer(), RoleScores.All.Single(r => r.Code == "AF (A)"), PlayerPosition.Striker, new(110, 110), 180, 0, writeBasis: p);
        draft.StageWonderkid(plan, null);
        Assert.Equal(plan.RecommendedAbility, draft.RecommendedAbility());
        Assert.InRange(Math.Abs(draft.RecommendedAbility() - 110), 0, 3);
    }

    [Fact]
    public void GenerationUsesPendingPositionsAndPreservesFeetAndHiddenDrafts()
    {
        var world = new TestWorld();
        var p = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var draft = new PlayerDraft(p);
        var foot = PlayerFields.All.Single(f => f.Id == "RightFoot");
        var hidden = PlayerFields.All.Single(f => f.Id == "Consistency");
        var position = PlayerFields.All.Single(f => f.Group == "Positions" && f.Id == "DefenderCentral");
        draft.Stage(foot, 20); draft.Stage(hidden, 20); draft.Stage(position, 20);
        var plan = WonderkidGenerator.Generate(draft.PreviewPlayer(), RoleScores.All.Single(r => r.Code == "AF (A)"), PlayerPosition.Striker, new(110, 110), 180, 42);
        draft.StageWonderkid(plan, null);
        Assert.Equal(20, draft.Value(foot)); Assert.Equal(20, draft.Value(hidden));
        Assert.InRange(Math.Abs(draft.RecommendedAbility() - plan.CurrentAbility), 0, 3);
    }

    [Fact]
    public void StalePositionPreviewIsRejectedWithoutChangingTheDraft()
    {
        var world = new TestWorld();
        var p = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var draft = new PlayerDraft(p);
        var plan = WonderkidGenerator.Generate(p, RoleScores.All.Single(r => r.Code == "AF (A)"), PlayerPosition.Striker, new(110, 110), 180, 42);
        draft.Stage(PlayerFields.All.Single(f => f.Group == "Positions" && f.Id == "Goalkeeper"), 20);
        int count = draft.Count;
        Assert.Throws<InvalidOperationException>(() => draft.StageWonderkid(plan, null));
        Assert.Equal(count, draft.Count);
        Assert.Equal(p.CurrentAbility, draft.PreviewPlayer().CurrentAbility);
    }

    [Fact]
    public void WonderkidStagingDoesNotWriteAndGlobalDraftSaveWritesAbilityAndAttributes()
    {
        var world = new TestWorld();
        var repo = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase);
        var player = repo.Reload(TestWorld.Mainoo)!;
        var draft = new PlayerDraft(player);
        var role = RoleScores.All.Single(r => r.Code == "AF (A)");
        var plan = WonderkidGenerator.Generate(player, role, PlayerPosition.Striker, new(100, 120), 180, 42);
        draft.StageWonderkid(plan, null);
        Assert.Equal(153, repo.Reload(player.Address)!.CurrentAbility);
        Assert.Equal(plan.CurrentAbility, draft.Value(PlayerFields.All.Single(f => f.Id == "CA")));
        Assert.InRange(Math.Abs(plan.CurrentAbility - draft.RecommendedAbility()), 0, 3);
        var edits = new EditService(new PlayerWriter(world.Memory, world.Profile, TestWorld.ModuleBase), repo);
        draft.Save(edits);
        var fresh = repo.Reload(player.Address)!;
        Assert.Equal(plan.CurrentAbility, fresh.CurrentAbility); Assert.Equal(180, fresh.PotentialAbility);
        Assert.Equal(plan.Attributes[PlayerAttribute.Finishing], fresh.Attribute(PlayerAttribute.Finishing));
        Assert.Equal(0, draft.Count);
    }

    [Fact]
    public void TurningOffGeneratedTraitsClearsAnEarlierTraitDraft()
    {
        var world = new TestWorld();
        var p = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var draft = new PlayerDraft(p);
        var plan = WonderkidGenerator.Generate(p, RoleScores.All.Single(r => r.Code == "AF (A)"), PlayerPosition.Striker, new(100, 120), 180, 42);
        draft.StageWonderkid(plan, 0UL);
        Assert.NotNull(draft.WonderkidTraits);
        draft.StageWonderkid(plan, null);
        Assert.Null(draft.WonderkidTraits);
    }
}
