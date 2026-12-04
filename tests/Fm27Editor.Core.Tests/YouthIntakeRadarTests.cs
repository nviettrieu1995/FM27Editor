using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class YouthIntakeRadarTests
{
    static readonly DateOnly DefaultToday = new(2027, 3, 15);

    static PlayerRecord MakeProspect(
        int id,
        string firstName,
        int age = 16,
        short ca = 85,
        short pa = 160,
        int professionalism = 14,
        int determination = 14,
        int injuryProneness = 5,
        int baseAttr = 12,
        PlayerPosition primaryPos = PlayerPosition.MidfielderCentral,
        DateOnly? gameDate = null)
    {
        var today = gameDate ?? DefaultToday;
        var raw = Enumerable.Repeat((byte)(baseAttr * 5), Enum.GetValues<PlayerAttribute>().Length).ToArray();
        raw[(int)PlayerAttribute.Determination] = (byte)(determination * 5);
        raw[(int)PlayerAttribute.InjuryProneness] = (byte)(injuryProneness * 5);

        var positions = Enum.GetValues<PlayerPosition>()
            .Select(p => (byte)(p == primaryPos ? 20 : 1))
            .ToArray();

        var personality = Enumerable.Repeat((byte)10, Enum.GetValues<PersonalityAttribute>().Length).ToArray();
        personality[(int)PersonalityAttribute.Professionalism] = (byte)professionalism;

        return new PlayerRecord
        {
            Address = (ulong)(0x1000 + id),
            VtableRva = 1,
            Id = id,
            FirstName = firstName,
            LastName = "Regen",
            CurrentAbility = ca,
            PotentialAbility = pa,
            HomeReputation = 50,
            CurrentReputation = 50,
            WorldReputation = 50,
            Height = 178,
            DateOfBirth = today.AddYears(-age).AddDays(-10),
            GameDate = today,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = personality,
        };
    }

    [Fact]
    public void UpcomingWindows_lists_open_windows_first_then_soonest_within_horizon()
    {
        // 15 Mar 2027: England (14 Mar - 31 Mar) is open; Italy (19 Mar - 31 Mar) opens in 4d; Spain (29 Mar - 26 Apr) in 14d.
        // Albania (8 Apr - 29 Apr) opens in 24d -> outside 14-day horizon.
        var windows = YouthIntakeRadar.UpcomingWindows(new DateOnly(2027, 3, 15), horizonDays: 14);

        Assert.Contains(windows, w => w.Nation == "England" && w.IsOpen && w.DaysUntilOpen == 0 && w.DaysRemaining == 16);
        Assert.Contains(windows, w => w.Nation == "Italy" && !w.IsOpen && w.DaysUntilOpen == 4);
        Assert.Contains(windows, w => w.Nation == "Spain" && !w.IsOpen && w.DaysUntilOpen == 14);
        Assert.DoesNotContain(windows, w => w.Nation == "Albania");

        // All open windows must appear before any upcoming (non-open) window.
        int lastOpenIndex = -1;
        int firstClosedIndex = int.MaxValue;
        for (int i = 0; i < windows.Count; i++)
        {
            if (windows[i].IsOpen) lastOpenIndex = i;
            else if (firstClosedIndex == int.MaxValue) firstClosedIndex = i;
        }
        Assert.True(lastOpenIndex >= 0);
        Assert.True(lastOpenIndex < firstClosedIndex);
    }

    [Fact]
    public void UpcomingWindows_handles_december_to_january_year_wraparound()
    {
        // 28 Dec 2026: Colombia (17 Jan - 31 Jan) opens in 20 days; Uruguay (18 Jan - 15 Feb) opens in 21 days.
        var lateDecember = new DateOnly(2026, 12, 28);
        var windows = YouthIntakeRadar.UpcomingWindows(lateDecember, horizonDays: 25);

        var colombia = Assert.Single(windows, w => w.Nation == "Colombia");
        Assert.False(colombia.IsOpen);
        Assert.Equal(20, colombia.DaysUntilOpen);
        Assert.Equal(new DateOnly(2027, 1, 17), colombia.NextStart);
        Assert.Equal(new DateOnly(2027, 1, 31), colombia.NextEnd);

        var uruguay = Assert.Single(windows, w => w.Nation == "Uruguay");
        Assert.False(uruguay.IsOpen);
        Assert.Equal(21, uruguay.DaysUntilOpen);
        Assert.Equal(new DateOnly(2027, 1, 18), uruguay.NextStart);

        // Also verify a window whose start->end itself crosses Dec 25 -> Jan 5.
        var wrapWindow = new YouthIntakeWindow(12, 25, 1, 5);
        var onDec29 = YouthIntakeRadar.EvaluateWindow("WrapTest", wrapWindow, new DateOnly(2026, 12, 29));
        Assert.True(onDec29.IsOpen);
        Assert.Equal(0, onDec29.DaysUntilOpen);
        Assert.Equal(7, onDec29.DaysRemaining);
        Assert.Equal(new DateOnly(2026, 12, 25), onDec29.NextStart);
        Assert.Equal(new DateOnly(2027, 1, 5), onDec29.NextEnd);

        var onJan03 = YouthIntakeRadar.EvaluateWindow("WrapTest", wrapWindow, new DateOnly(2027, 1, 3));
        Assert.True(onJan03.IsOpen);
        Assert.Equal(0, onJan03.DaysUntilOpen);
        Assert.Equal(2, onJan03.DaysRemaining);
        Assert.Equal(new DateOnly(2026, 12, 25), onJan03.NextStart);
        Assert.Equal(new DateOnly(2027, 1, 5), onJan03.NextEnd);
    }

    [Fact]
    public void ScanRegens_isolates_newly_spawned_players_from_baseline_id_set()
    {
        var existingVeteran = MakeProspect(100_001, "Veteran", age: 29, pa: 170);
        var existingYoungRegen = MakeProspect(2_002_050_000, "AlreadyKnown", age: 16, pa: 185);
        var baseline = YouthIntakeRadar.CaptureBaselineIds([existingVeteran, existingYoungRegen]);

        var spawnedWonderkid = MakeProspect(2_002_087_633, "FreshKid", age: 16, pa: 178);
        var spawnedOlder = MakeProspect(2_002_087_634, "OlderNew", age: 21, pa: 150);
        var allAfter = new[] { existingVeteran, existingYoungRegen, spawnedWonderkid, spawnedOlder };

        var result = YouthIntakeRadar.ScanRegens(allAfter, baselineIds: baseline, gameDate: DefaultToday, maxAge: 17);

        Assert.True(result.UsedBaselineDiff);
        var found = Assert.Single(result.Prospects);
        Assert.Equal(2_002_087_633, found.Player.Id);
        Assert.Equal(RegenDiscoverySource.BaselineDiff, found.Source);
    }

    [Fact]
    public void ScanRegens_falls_back_to_age_and_regen_id_floor_when_baseline_is_null()
    {
        var dbTeen = MakeProspect(2_000_123_586, "DbTeen", age: 17, pa: 180);
        var createdTeen = MakeProspect(2_002_087_633, "CreatedTeen", age: 16, pa: 165);
        var createdOld = MakeProspect(2_002_087_634, "CreatedOld", age: 19, pa: 175);

        var result = YouthIntakeRadar.ScanRegens(
            [dbTeen, createdTeen, createdOld],
            baselineIds: null,
            gameDate: DefaultToday,
            maxAge: 17,
            regenIdFloorOverride: 2_002_040_995);

        Assert.False(result.UsedBaselineDiff);
        var found = Assert.Single(result.Prospects);
        Assert.Equal(2_002_087_633, found.Player.Id);
        Assert.Equal(RegenDiscoverySource.AgeAndIdFilter, found.Source);
        Assert.True(found.IsKnownRegenId);
    }

    [Fact]
    public void ScanFromDiff_excludes_baseline_and_transfers_via_RegenIntakeDiff()
    {
        var beforeDate = new DateOnly(2027, 3, 13);
        var intakeDate = new DateOnly(2027, 3, 14);
        var transferPlayer = MakeProspect(102, "MovedTeen", age: 16, pa: 175, gameDate: intakeDate);
        var newIntake = MakeProspect(200, "BornToday", age: 16, pa: 182, gameDate: intakeDate);

        var baseline = new RegenSnapshot(
            "save-1", "branch-1", beforeDate, Complete: true,
            [new RegenObservation("102", DateOfBirth: transferPlayer.DateOfBirth, ClubUid: "2", TeamUid: "2:1", IsPlayer: true, IsYouth: true)]);
        var current = new RegenSnapshot(
            "save-1", "branch-1", intakeDate, Complete: true,
            [
                new RegenObservation("102", DateOfBirth: transferPlayer.DateOfBirth, ClubUid: "1", TeamUid: "1:1", IsPlayer: true, IsYouth: true),
                new RegenObservation("200", DateOfBirth: newIntake.DateOfBirth, ClubUid: "1", TeamUid: "1:1", IsPlayer: true, IsYouth: true),
            ]);

        var result = YouthIntakeRadar.ScanFromDiff(
            [transferPlayer, newIntake],
            baseline,
            current,
            options: new RegenIntakeOptions(ClubUid: "1"),
            gameDate: intakeDate);

        Assert.NotNull(result.DiffResult);
        Assert.Equal(RegenScanVerdict.Classified, result.DiffResult!.Verdict);
        var found = Assert.Single(result.Prospects);
        Assert.Equal(200, found.Player.Id);
    }

    [Fact]
    public void ScanRegens_ranks_prospects_by_pa_professionalism_and_low_injury_proneness()
    {
        var baseline = new HashSet<int>();

        // Same PA (175) & attributes, but Elite has high Prof/Det & low InjuryProneness vs FragileCasual.
        var eliteMindset = MakeProspect(
            2_002_100_001, "Elite",
            pa: 175, professionalism: 18, determination: 17, injuryProneness: 2);
        var highInjOnly = MakeProspect(
            2_002_100_002, "InjuryProne",
            pa: 175, professionalism: 18, determination: 17, injuryProneness: 19);
        var lowProfCasual = MakeProspect(
            2_002_100_003, "LowProf",
            pa: 175, professionalism: 3, determination: 6, injuryProneness: 18);
        var lowerPa = MakeProspect(
            2_002_100_004, "LowerPA",
            pa: 100, professionalism: 18, determination: 17, injuryProneness: 2);

        var result = YouthIntakeRadar.ScanRegens(
            [lowerPa, lowProfCasual, highInjOnly, eliteMindset],
            baselineIds: baseline,
            gameDate: DefaultToday);

        Assert.Equal(4, result.Prospects.Count);
        Assert.Equal("Elite", result.Prospects[0].Player.FirstName);
        Assert.Equal("InjuryProne", result.Prospects[1].Player.FirstName);
        Assert.Equal("LowProf", result.Prospects[2].Player.FirstName);
        Assert.Equal("LowerPA", result.Prospects[3].Player.FirstName);

        Assert.True(result.Prospects[0].WonderkidProspectScore > result.Prospects[1].WonderkidProspectScore);
        Assert.True(result.Prospects[1].WonderkidProspectScore > result.Prospects[2].WonderkidProspectScore);
        Assert.True(result.Prospects[2].WonderkidProspectScore > result.Prospects[3].WonderkidProspectScore);
    }
}
