using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

public sealed class PlayerDevelopmentLedgerTests : IDisposable
{
    readonly string _tempDir;
    readonly string _ledgerPath;

    public PlayerDevelopmentLedgerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "fm27-dev-ledger-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _ledgerPath = Path.Combine(_tempDir, "dev-ledger.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    static PlayerRecord MakePlayer(
        int id,
        short ca,
        short pa,
        DateOnly? dob = null,
        DateOnly? gameDate = null,
        PlayerPosition primaryPosition = PlayerPosition.Striker,
        byte rawTech = 60,
        byte rawMental = 65,
        byte rawPhysical = 70,
        long? askingPrice = 12_000_000)
    {
        var raw = new byte[Enum.GetValues<PlayerAttribute>().Length];
        foreach (var attr in Enum.GetValues<PlayerAttribute>())
        {
            raw[(int)attr] = PlayerAttributeInfo.GroupOf(attr) switch
            {
                AttributeGroup.Technical => rawTech,
                AttributeGroup.Mental => rawMental,
                AttributeGroup.Physical => rawPhysical,
                _ => 50,
            };
        }

        var positions = Enumerable.Repeat((byte)1, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)primaryPosition] = 20;

        return new PlayerRecord
        {
            Address = 0x1000_0000UL + (ulong)id * 0x100,
            VtableRva = 1,
            Id = id,
            FirstName = "Player",
            LastName = id.ToString(),
            CurrentAbility = ca,
            PotentialAbility = pa,
            HomeReputation = 100,
            CurrentReputation = 100,
            WorldReputation = 100,
            Height = 180,
            DateOfBirth = dob ?? new DateOnly(2007, 6, 15),
            Gender = Gender.Men,
            GameDate = gameDate,
            AskingPrice = askingPrice,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = new byte[8],
        };
    }

    [Fact]
    public void Records_chronological_snapshots_and_computes_attribute_averages()
    {
        var ledger = new PlayerDevelopmentLedger(_ledgerPath);
        var dob = new DateOnly(2007, 4, 1);

        var d1 = new DateOnly(2026, 7, 1);
        var d2 = new DateOnly(2026, 10, 1);
        var d3 = new DateOnly(2027, 1, 1);

        // Insert out of chronological order to verify sorting
        ledger.RecordBatch("save:1", d3, [MakePlayer(100, ca: 132, pa: 170, dob: dob, gameDate: d3, rawTech: 75, rawMental: 70, rawPhysical: 80)]);
        ledger.RecordBatch("save:1", d1, [MakePlayer(100, ca: 120, pa: 170, dob: dob, gameDate: d1, rawTech: 60, rawMental: 65, rawPhysical: 70)]);
        ledger.RecordBatch("save:1", d2, [MakePlayer(100, ca: 126, pa: 170, dob: dob, gameDate: d2, rawTech: 65, rawMental: 65, rawPhysical: 75)], manual: true);

        var history = ledger.GetHistory("save:1", 100);
        Assert.Equal(3, history.Count);
        Assert.Equal([d1, d2, d3], history.Select(h => h.GameDate).ToArray());
        Assert.Equal(new short[] { 120, 126, 132 }, history.Select(h => h.CurrentAbility).ToArray());

        // Check PlayerAttribute-based averages (scale 5: 60->12, 65->13, 70->14)
        Assert.Equal(12, history[0].TechnicalAvg);
        Assert.Equal(13, history[0].MentalAvg);
        Assert.Equal(14, history[0].PhysicalAvg);
        Assert.False(history[0].IsManual);
        Assert.True(history[1].IsManual);
        Assert.Equal(19, history[0].Age);
    }

    [Fact]
    public void Deduplicates_same_date_and_isolates_saves()
    {
        var ledger = new PlayerDevelopmentLedger(_ledgerPath);
        var d1 = new DateOnly(2026, 8, 1);

        ledger.RecordBatch("save:A", d1, [MakePlayer(42, ca: 115, pa: 160, gameDate: d1)]);
        // Update same save + player + date with higher CA and manual flag
        ledger.RecordPlayer("save:A", d1, MakePlayer(42, ca: 118, pa: 162, gameDate: d1), manual: true);
        // Subsequent auto batch on same date preserves manual marker and updates CA if changed
        ledger.RecordBatch("save:A", d1, [MakePlayer(42, ca: 119, pa: 162, gameDate: d1)], manual: false);
        // Different save key with same player ID stays separate
        ledger.RecordBatch("save:B", d1, [MakePlayer(42, ca: 145, pa: 165, gameDate: d1)]);

        var historyA = ledger.GetHistory("save:A", 42);
        var historyB = ledger.GetHistory("save:B", 42);

        Assert.Single(historyA);
        Assert.Equal(119, historyA[0].CurrentAbility);
        Assert.Equal(162, historyA[0].PotentialAbility);
        Assert.True(historyA[0].IsManual);

        Assert.Single(historyB);
        Assert.Equal(145, historyB[0].CurrentAbility);
    }

    [Fact]
    public void Detects_breakout_velocity_and_stagnation()
    {
        var ledger = new PlayerDevelopmentLedger(_ledgerPath);
        var dob = new DateOnly(2007, 1, 15); // Age 19-20 in 2026-2027
        var start = new DateOnly(2026, 7, 1);
        var after90 = start.AddDays(90);

        // Breakout player: +6 CA in 90 days (+6.0 CA/90d)
        var breakoutStart = MakePlayer(1, ca: 120, pa: 175, dob: dob, gameDate: start);
        var breakoutEnd = MakePlayer(1, ca: 126, pa: 175, dob: dob, gameDate: after90);
        ledger.RecordBatch("save:1", start, [breakoutStart]);
        ledger.RecordBatch("save:1", after90, [breakoutEnd]);

        var breakout = ledger.ComputeTrajectory("save:1", breakoutEnd);
        Assert.Equal(6, breakout.CaDelta);
        Assert.Equal(90, breakout.ElapsedDays);
        Assert.NotNull(breakout.VelocityPer90Days);
        Assert.InRange(breakout.VelocityPer90Days!.Value, 5.99, 6.01);
        Assert.True(breakout.VelocityPerYear > 20.0);
        Assert.True(breakout.IsBreakout);
        Assert.False(breakout.IsStagnating);
        Assert.Equal(DevelopmentStatus.Breakout, breakout.Status);

        // Stagnating wonderkid: 100 days elapsed, 0 CA gain, >= 15 PA headroom, age <= 24
        var stagStart = MakePlayer(2, ca: 120, pa: 160, dob: dob, gameDate: start);
        var stagEnd = MakePlayer(2, ca: 120, pa: 160, dob: dob, gameDate: start.AddDays(100));
        ledger.RecordBatch("save:1", start, [stagStart]);
        ledger.RecordBatch("save:1", start.AddDays(100), [stagEnd]);

        var stagnating = ledger.ComputeTrajectory("save:1", stagEnd);
        Assert.Equal(0, stagnating.CaDelta);
        Assert.True(stagnating.IsStagnating);
        Assert.False(stagnating.IsBreakout);
        Assert.Equal(DevelopmentStatus.Stagnating, stagnating.Status);

        // Older player (age 29) with flat CA is NOT flagged as stagnating
        var veteranDob = new DateOnly(1997, 1, 1);
        var vetEnd = MakePlayer(3, ca: 140, pa: 165, dob: veteranDob, gameDate: start.AddDays(100));
        ledger.RecordBatch("save:1", start, [MakePlayer(3, ca: 140, pa: 165, dob: veteranDob, gameDate: start)]);
        ledger.RecordBatch("save:1", start.AddDays(100), [vetEnd]);

        var veteran = ledger.ComputeTrajectory("save:1", vetEnd);
        Assert.False(veteran.IsStagnating);
        Assert.Equal(DevelopmentStatus.Peaked, veteran.Status);
    }

    [Fact]
    public void Computes_ca_by_age_peer_percentile_with_position_and_fallback()
    {
        var ledger = new PlayerDevelopmentLedger(_ledgerPath);
        var today = new DateOnly(2026, 9, 1);
        var dob19 = new DateOnly(2007, 5, 1); // age 19
        var dob20 = new DateOnly(2006, 5, 1); // age 20 (+1 within cohort)
        var dob29 = new DateOnly(1997, 5, 1); // age 29 (outside +/- 1 cohort)

        var subject = MakePlayer(10, ca: 135, pa: 170, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Striker);
        var peers = new List<PlayerRecord>
        {
            subject,
            MakePlayer(11, ca: 100, pa: 140, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Striker),
            MakePlayer(12, ca: 120, pa: 150, dob: dob20, gameDate: today, primaryPosition: PlayerPosition.Striker),
            MakePlayer(13, ca: 130, pa: 160, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Striker),
            MakePlayer(14, ca: 150, pa: 175, dob: dob20, gameDate: today, primaryPosition: PlayerPosition.Striker),
            // Veteran striker with CA 190 must NOT pollute the U19-20 cohort
            MakePlayer(15, ca: 190, pa: 195, dob: dob29, gameDate: today, primaryPosition: PlayerPosition.Striker),
        };

        var trajectory = ledger.ComputeTrajectory("save:1", subject, peers);
        Assert.Equal(PeerCohortScope.AgeAndPosition, trajectory.PeerScope);
        Assert.Equal(4, trajectory.PeerCount);
        // 3 peers below 135 (100, 120, 130), 1 above (150) => 3 / 4 * 100 = 75.0
        Assert.Equal(75.0, trajectory.PeerPercentile);
        Assert.Equal(125.0, trajectory.PeerAverageCa);

        // Small goalkeeper pool at age 19 falls back to AgeOnly cohort when fewer than 3 GK peers exist
        var gkSubject = MakePlayer(20, ca: 125, pa: 160, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Goalkeeper);
        var gkTrajectory = ledger.ComputeTrajectory("save:1", gkSubject, peers);
        Assert.Equal(PeerCohortScope.AgeOnly, gkTrajectory.PeerScope);
        Assert.Equal(5, gkTrajectory.PeerCount); // subject(135), 11(100), 12(120), 13(130), 14(150)
    }

    [Fact]
    public void Persists_json_round_trip_and_survives_corrupt_file()
    {
        var d1 = new DateOnly(2026, 8, 1);
        var d2 = new DateOnly(2026, 12, 1);
        var p1 = MakePlayer(501, ca: 112, pa: 165, gameDate: d1);
        var p2 = MakePlayer(501, ca: 118, pa: 165, gameDate: d2);

        var writer = new PlayerDevelopmentLedger(_ledgerPath);
        writer.RecordBatch("steam:999", d1, [p1]);
        writer.RecordBatch("steam:999", d2, [p2], manual: true);
        Assert.True(writer.Save());
        Assert.True(File.Exists(_ledgerPath));

        var reloaded = new PlayerDevelopmentLedger(_ledgerPath);
        var history = reloaded.GetHistory("steam:999", 501);
        Assert.Equal(2, history.Count);
        Assert.Equal(112, history[0].CurrentAbility);
        Assert.Equal(118, history[1].CurrentAbility);
        Assert.True(history[1].IsManual);

        // Corrupt JSON file resilience: must not throw and should allow fresh writes
        string corruptPath = Path.Combine(_tempDir, "corrupt-ledger.json");
        File.WriteAllText(corruptPath, "{ this is not valid json !!!");

        var resilient = new PlayerDevelopmentLedger(corruptPath);
        Assert.Empty(resilient.GetHistory("steam:999", 501));
        resilient.RecordPlayer("steam:999", d1, p1);
        Assert.True(resilient.Save());

        var recovered = new PlayerDevelopmentLedger(corruptPath);
        Assert.Single(recovered.GetHistory("steam:999", 501));
    }

    [Fact]
    public void Builds_deterministic_save_keys_with_or_without_managers()
    {
        var profile = new TestWorld().Profile;
        var staff = new[]
        {
            new StaffRecord
            {
                Address = 0x1000,
                StaffAddress = 0x2000,
                Id = 12345,
                FirstName = "Alex",
                LastName = "Manager",
                Attributes = new byte[20],
                Personality = new byte[8],
                Kind = new StaffKind(1, 2, 0, null, Manager: true),
            },
        };

        string keyWithMgr = PlayerDevelopmentLedger.BuildSaveKey(profile, staff);
        Assert.Equal("steam:12345", keyWithMgr);

        var clubs = new[]
        {
            new ClubEntry(0x3000, 1, "Arsenal", "Arsenal", 0, [], Gender.Men),
            new ClubEntry(0x3100, 2, "Chelsea", "Chelsea", 0, [], Gender.Men),
        };
        var players = new[] { MakePlayer(10, 150, 170) };
        string fallback1 = PlayerDevelopmentLedger.BuildSaveKey(profile, null, clubs, players);
        string fallback2 = PlayerDevelopmentLedger.BuildSaveKey(profile, [], clubs, players);
        Assert.Equal(fallback1, fallback2);
        Assert.StartsWith("steam:fp:", fallback1);
    }

    [Fact]
    public void BuildSaveKey_AppendsDistinctClubPlayerFingerprint_WhenManagerIdMatches()
    {
        var profile = new TestWorld().Profile;
        var staff = new[]
        {
            new StaffRecord
            {
                Address = 0x1000,
                StaffAddress = 0x2000,
                Id = 12345,
                FirstName = "Alex",
                LastName = "Manager",
                Attributes = new byte[20],
                Personality = new byte[8],
                Kind = new StaffKind(1, 2, 0, null, Manager: true),
            },
        };

        var clubsA = new[] { new ClubEntry(0x3000, 1, "Arsenal", "Arsenal", 0, [], Gender.Men) };
        var playersA = new[] { MakePlayer(10, 150, 170) };

        var clubsB = new[] { new ClubEntry(0x3100, 2, "Barcelona", "Barcelona", 0, [], Gender.Men) };
        var playersB = new[] { MakePlayer(20, 160, 180) };

        string keyA1 = PlayerDevelopmentLedger.BuildSaveKey(profile, staff, clubsA, playersA);
        string keyA2 = PlayerDevelopmentLedger.BuildSaveKey(profile, staff, clubsA, playersA);
        string keyB = PlayerDevelopmentLedger.BuildSaveKey(profile, staff, clubsB, playersB);

        Assert.Equal(keyA1, keyA2);
        Assert.StartsWith("steam:12345:fp:", keyA1);
        Assert.StartsWith("steam:12345:fp:", keyB);
        Assert.NotEqual(keyA1, keyB);
    }

    [Fact]
    public void ComputeTrajectory_UsesRequestedTargetPositionBucket_ForPeerCohort()
    {
        var ledger = new PlayerDevelopmentLedger(_ledgerPath);
        var today = new DateOnly(2026, 9, 1);
        var dob19 = new DateOnly(2007, 5, 1);

        // Subject's natural primary position is Striker, CA 140
        var subject = MakePlayer(1, ca: 140, pa: 175, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Striker);
        var peers = new List<PlayerRecord>
        {
            subject,
            // Stronger strikers (150, 160, 170) -> subject is 0th percentile in Striker bucket
            MakePlayer(2, ca: 150, pa: 170, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Striker),
            MakePlayer(3, ca: 160, pa: 175, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Striker),
            MakePlayer(4, ca: 170, pa: 185, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Striker),
            // Lower-CA goalkeepers (100, 110, 120) -> subject is 100th percentile when Goalkeeper is requested
            MakePlayer(5, ca: 100, pa: 130, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Goalkeeper),
            MakePlayer(6, ca: 110, pa: 140, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Goalkeeper),
            MakePlayer(7, ca: 120, pa: 150, dob: dob19, gameDate: today, primaryPosition: PlayerPosition.Goalkeeper),
        };

        var naturalTrajectory = ledger.ComputeTrajectory("save:1", subject, peers);
        Assert.Equal(PeerCohortScope.AgeAndPosition, naturalTrajectory.PeerScope);
        Assert.Equal(3, naturalTrajectory.PeerCount);
        Assert.Equal(0.0, naturalTrajectory.PeerPercentile);
        Assert.Equal(160.0, naturalTrajectory.PeerAverageCa);

        var requestedGkTrajectory = ledger.ComputeTrajectory("save:1", subject, peers, targetPosition: PlayerPosition.Goalkeeper);
        Assert.Equal(PeerCohortScope.AgeAndPosition, requestedGkTrajectory.PeerScope);
        Assert.Equal(3, requestedGkTrajectory.PeerCount);
        Assert.Equal(100.0, requestedGkTrajectory.PeerPercentile);
        Assert.Equal(110.0, requestedGkTrajectory.PeerAverageCa);
    }
}
