using System.Globalization;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public sealed class ShortlistStoreAndExportTests : IDisposable
{
    readonly string _tempDir;

    public ShortlistStoreAndExportTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"fm27-shortlist-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    string StorePath(string fileName = "shortlists.json") => Path.Combine(_tempDir, fileName);

    static PlayerRecord MakePlayer(
        ulong address,
        int id,
        string firstName,
        string lastName,
        string? commonName = null,
        short ca = 152,
        short pa = 175,
        int attr = 15,
        int age = 21,
        string clubName = "Sporting FC",
        int wage = 45_000,
        long askingPrice = 24_000_000,
        DateOnly? gameDate = null,
        Action<byte[]>? customizeRaw = null)
    {
        var today = new DateOnly(2026, 12, 3);
        var raw = Enumerable.Repeat((byte)(attr * 5), Enum.GetValues<PlayerAttribute>().Length).ToArray();
        customizeRaw?.Invoke(raw);
        var positions = Enumerable.Repeat((byte)1, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)PlayerPosition.Striker] = 20;
        positions[(int)PlayerPosition.AttackingMidLeft] = 16;
        var personality = Enumerable.Repeat((byte)15, Enum.GetValues<PersonalityAttribute>().Length).ToArray();

        var club = new ClubInfo(address + 0x2000, clubName, null);
        var contract = new ContractInfo(address + 0x100, wage, new DateOnly(2029, 6, 30), new DateOnly(2024, 7, 1), club);

        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            Id = id,
            FirstName = firstName,
            LastName = lastName,
            CommonName = commonName,
            FullName = $"{firstName} {lastName}".Trim(),
            CurrentAbility = ca,
            PotentialAbility = pa,
            Height = 183,
            HomeReputation = 140,
            CurrentReputation = 140,
            WorldReputation = 135,
            DateOfBirth = today.AddYears(-age),
            GameDate = gameDate,
            Gender = Gender.Men,
            Contract = contract,
            Nationality = new NationInfo(0x9000, "Portugal", "POR"),
            AskingPrice = askingPrice,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = personality,
        };
    }

    [Fact]
    public void ShortlistStore_SeedsDefaults_SupportsCrudMoveNotesTags_AndRoundTripsJson()
    {
        string path = StorePath();
        var store = ShortlistStore.Open(path);

        var initial = store.ListBuckets();
        Assert.True(initial.Count >= 4);
        Assert.Contains(initial, b => b.Id == ShortlistStore.DefaultBucketId && b.Name == "Starred");
        Assert.Contains(initial, b => b.Name == "Summer Targets");
        Assert.Contains(initial, b => b.Name == "Wonderkids");
        Assert.Contains(initial, b => b.Name == "Emergency Loans");

        var created = store.CreateBucket("January Gems");
        Assert.Equal("January Gems", created.Name);
        Assert.Equal("january-gems", created.Id);

        var renamed = store.RenameBucket(created.Id, "Winter Bargains");
        Assert.Equal("Winter Bargains", renamed.Name);

        store.AddPlayer(ShortlistStore.DefaultBucketId, 1001, "  Top striker target ", ["Priority", "priority", " Striker "]);
        store.AddPlayer(ShortlistStore.DefaultBucketId, 1002);
        Assert.True(store.SetNote(ShortlistStore.DefaultBucketId, 1002, "Left-footed creator"));
        Assert.True(store.SetTags(ShortlistStore.DefaultBucketId, 1002, ["winger", "loan-option", "WINGER"]));

        int imported = store.ImportIds(ShortlistStore.DefaultBucketId, [1001, 1003, 1004, 1003]);
        Assert.Equal(2, imported);

        Assert.True(store.MovePlayer(ShortlistStore.DefaultBucketId, renamed.Id, 1001));
        Assert.False(store.ContainsPlayer(ShortlistStore.DefaultBucketId, 1001));
        Assert.True(store.ContainsPlayer(renamed.Id, 1001));

        // Re-open from disk and verify full persistence
        var reloaded = ShortlistStore.Open(path);
        var reloadedBargains = reloaded.GetBucket(renamed.Id);
        Assert.NotNull(reloadedBargains);
        var movedEntry = Assert.Single(reloadedBargains.Entries);
        Assert.Equal(1001, movedEntry.PlayerId);
        Assert.Equal("Top striker target", movedEntry.Note);
        Assert.Equal(new[] { "Priority", "Striker" }, movedEntry.Tags);

        var reloadedDefault = reloaded.GetBucket(ShortlistStore.DefaultBucketId);
        Assert.NotNull(reloadedDefault);
        Assert.Equal(3, reloadedDefault.Entries.Count);
        var updated1002 = reloadedDefault.Entries.Single(e => e.PlayerId == 1002);
        Assert.Equal("Left-footed creator", updated1002.Note);
        Assert.Equal(new[] { "winger", "loan-option" }, updated1002.Tags);

        Assert.True(reloaded.RemovePlayer(ShortlistStore.DefaultBucketId, 1004));
        Assert.False(reloaded.RemovePlayer(ShortlistStore.DefaultBucketId, 1004));

        // Delete all buckets except the last remaining one
        foreach (var bucket in reloaded.ListBuckets().Skip(1))
            Assert.True(reloaded.DeleteBucket(bucket.Id));

        var last = Assert.Single(reloaded.ListBuckets());
        Assert.False(reloaded.DeleteBucket(last.Id));
        Assert.Single(reloaded.ListBuckets());
    }

    [Fact]
    public void ShortlistStore_ResilientToCorruptJsonFile()
    {
        string path = StorePath("corrupt.json");
        File.WriteAllText(path, "{ this is not valid json !!!");

        var store = ShortlistStore.Open(path);
        var buckets = store.ListBuckets();
        Assert.NotEmpty(buckets);
        Assert.Equal(ShortlistStore.DefaultBucketId, store.GetDefaultBucket().Id);

        // Mutations overwrite corrupt file cleanly via atomic temp-file swap
        var custom = store.CreateBucket("Recovered List");
        var reopened = ShortlistStore.Open(path);
        Assert.Contains(reopened.ListBuckets(), b => b.Id == custom.Id && b.Name == "Recovered List");
    }

    [Fact]
    public void ScoutingReportExport_FormatsPlayerDossierMarkdown_WithCustomFormattersAndNotes()
    {
        var today = new DateOnly(2026, 12, 3);
        var player = MakePlayer(
            address: 0x1001,
            id: 778899,
            firstName: "Mateus",
            lastName: "Silva",
            ca: 148,
            pa: 179,
            attr: 15,
            age: 20,
            clubName: "Porto B",
            wage: 25_000,
            askingPrice: 18_500_000,
            gameDate: null,
            customizeRaw: raw =>
            {
                raw[(int)PlayerAttribute.Finishing] = 18 * 5;
                raw[(int)PlayerAttribute.Pace] = 17 * 5;
                raw[(int)PlayerAttribute.Composure] = 8 * 5;
            });

        var afRole = RoleScores.All.Single(r => r.Code == "AF (A)");
        var rating = TacticalScout.Rate(player, afRole, PlayerPosition.Striker, TacticalStyle.HighPress);
        var roleInfo = new ScoutingDossierRole(PlayerPosition.Striker, afRole, rating, TacticalStyle.HighPress);

        string md = ScoutingReportExport.ExportPlayerDossierMarkdown(
            player,
            bestRole: roleInfo,
            today: today,
            formatCurrency: v => $"EUR {v.ToString("N0", CultureInfo.InvariantCulture)}",
            formatDate: d => d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
            notes: "Scouted live in U21 cup final.",
            tags: ["wonderkid", "release-clause"]);

        Assert.Contains("# Scouting Dossier: Mateus Silva", md);
        Assert.Contains("**Player ID:** 778899", md);
        Assert.Contains("**Age:** 20", md);
        Assert.Contains("**CA / PA:** 148 / 179 (+31 headroom)", md);
        Assert.Contains("**Asking Price:** EUR 18,500,000", md);
        Assert.Contains("**Weekly Wage:** EUR 25,000/wk", md);
        Assert.Contains("**Contract Expiry:** 30-06-2029", md);
        Assert.Contains("Advanced Forward (Attack)", md);
        Assert.Contains("### Top Playable Roles", md);
        Assert.Contains("### Strengths", md);
        Assert.Contains("Finishing: 18", md);
        Assert.Contains("### Weaknesses / Risks", md);
        Assert.Contains("Composure: 8", md);
        Assert.Contains("Scouted live in U21 cup final.", md);
        Assert.Contains("wonderkid, release-clause", md);
    }

    [Fact]
    public void ScoutingReportExport_EscapesCsvAndMarkdownTables_WithCustomFormatting()
    {
        var today = new DateOnly(2026, 12, 3);
        var p1 = MakePlayer(
            address: 1,
            id: 201,
            firstName: "João \"The Kid\"",
            lastName: "Costa, Jr.",
            clubName: "FC | Norte, Ltd",
            ca: 155,
            pa: 180,
            attr: 16,
            wage: 32_000,
            askingPrice: 15_000_000,
            gameDate: today);
        var p2 = MakePlayer(
            address: 2,
            id: 202,
            firstName: "Lukas",
            lastName: "Berger",
            clubName: "Rapid Wien",
            ca: 145,
            pa: 162,
            attr: 14,
            wage: 20_000,
            askingPrice: 9_500_000,
            gameDate: today);

        var afRole = RoleScores.All.Single(r => r.Code == "AF (A)");
        var matrix = ShortlistMatrix.Build([p1, p2], PlayerPosition.Striker, afRole, TacticalStyle.Balanced);

        string currency(long v) => $"${v.ToString("N0", CultureInfo.InvariantCulture)}";
        string date(DateOnly d) => d.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);

        string csv = ScoutingReportExport.ExportMatrixCsv(matrix.Players, currency, date);
        Assert.Contains("\r\n", csv);
        // Comma and double-quotes inside player name must be RFC-4180 escaped
        Assert.Contains("\"João \"\"The Kid\"\" Costa, Jr.\"", csv);
        // Comma inside club name and currency values must be quoted
        Assert.Contains("\"FC | Norte, Ltd\"", csv);
        Assert.Contains("\"$32,000\"", csv);
        Assert.Contains("\"$15,000,000\"", csv);
        Assert.Contains("06/30/2029", csv);

        string md = ScoutingReportExport.ExportMatrixMarkdown(matrix, "Summer Striker Targets", currency, date);
        Assert.Contains("# Summer Striker Targets", md);
        // Pipes in club name must be escaped so Markdown table columns stay aligned
        Assert.Contains("FC \\| Norte, Ltd", md);
        Assert.Contains("$32,000/wk", md);
        Assert.Contains("06/30/2029", md);
        Assert.Contains("## Side-by-Side Metrics", md);
        Assert.Contains("★", md);
    }

    [Fact]
    public void ShortlistStore_ProtectsDefaultStarredBucketFromDeletion()
    {
        string path = StorePath("protect-default.json");
        var store = ShortlistStore.Open(path);

        Assert.True(store.ListBuckets().Count > 1);
        Assert.False(store.DeleteBucket(ShortlistStore.DefaultBucketId));
        Assert.Contains(store.ListBuckets(), b => b.Id == ShortlistStore.DefaultBucketId);
    }

    [Fact]
    public void ShortlistStore_BatchMoveRemoveAndSetNoteAndTags_PersistAtomicallyAndNotifyOnce()
    {
        string path = StorePath("batch-ops.json");
        var store = ShortlistStore.Open(path);
        var targets = store.CreateBucket("Target List");

        store.AddPlayer(ShortlistStore.DefaultBucketId, 101);
        store.AddPlayer(ShortlistStore.DefaultBucketId, 102);
        store.AddPlayer(ShortlistStore.DefaultBucketId, 103);

        int changedNotifications = 0;
        store.Changed += () => changedNotifications++;

        // Combined note + tags update saves and notifies once
        Assert.True(store.SetNoteAndTags(ShortlistStore.DefaultBucketId, 101, "  Pace merchant  ", ["winger", "WINGER", "priority"]));
        Assert.Equal(1, changedNotifications);

        // Identical update should not fire another notification
        Assert.True(store.SetNoteAndTags(ShortlistStore.DefaultBucketId, 101, "Pace merchant", ["winger", "priority"]));
        Assert.Equal(1, changedNotifications);

        // Missing player returns false without notifying
        Assert.False(store.SetNoteAndTags(ShortlistStore.DefaultBucketId, 999, "Missing", ["none"]));
        Assert.Equal(1, changedNotifications);

        // Batch move fires a single Changed notification
        int moved = store.MovePlayers(ShortlistStore.DefaultBucketId, targets.Id, [101, 102, 101, 999]);
        Assert.Equal(2, moved);
        Assert.Equal(2, changedNotifications);

        Assert.False(store.ContainsPlayer(ShortlistStore.DefaultBucketId, 101));
        Assert.False(store.ContainsPlayer(ShortlistStore.DefaultBucketId, 102));
        Assert.True(store.ContainsPlayer(ShortlistStore.DefaultBucketId, 103));
        Assert.True(store.ContainsPlayer(targets.Id, 101));
        Assert.True(store.ContainsPlayer(targets.Id, 102));

        // Batch remove fires a single Changed notification
        int removed = store.RemovePlayers(targets.Id, [101, 102, 999]);
        Assert.Equal(2, removed);
        Assert.Equal(3, changedNotifications);
        Assert.Empty(store.GetBucket(targets.Id)!.Entries);

        var reopened = ShortlistStore.Open(path);
        Assert.Empty(reopened.GetBucket(targets.Id)!.Entries);
        var remaining = Assert.Single(reopened.GetBucket(ShortlistStore.DefaultBucketId)!.Entries);
        Assert.Equal(103, remaining.PlayerId);
    }

    [Fact]
    public void ShortlistStore_SeedsDefaultStarredBucket_WhenOmittedOnDisk()
    {
        string path = StorePath("missing-default.json");
        File.WriteAllText(path, """{"Version":1,"Buckets":[{"Id":"custom","Name":"Custom","Entries":[{"PlayerId":55,"Tags":[],"AddedUtc":"2026-01-01T00:00:00Z"}]}]}""");

        var store = ShortlistStore.Open(path);

        var def = store.GetDefaultBucket();
        Assert.Equal(ShortlistStore.DefaultBucketId, def.Id);
        Assert.NotNull(store.GetBucket(ShortlistStore.DefaultBucketId));
        Assert.Equal(1, store.ImportIds(ShortlistStore.DefaultBucketId, [99]));
        Assert.True(store.ContainsPlayer(ShortlistStore.DefaultBucketId, 99));
        Assert.True(store.ContainsPlayer("custom", 55));
    }
}
