using System.Text.Json.Nodes;
using Fm27Editor.Core.Community;

namespace Fm27Editor.Core.Tests;

public class CommunityClientTests
{
    [Fact]
    public void ParsesFirestoreDocuments()
    {
        var doc = JsonNode.Parse("""
            {"name":"projects/p/databases/(default)/documents/tactics/abc123","fields":{
              "nickname":{"stringValue":"Shin"},"title":{"stringValue":"4-2-3-1 press"},"formation":{"stringValue":"4-2-3-1"},
              "style":{"stringValue":"HighPress"},"description":{"stringValue":""},"authorUid":{"stringValue":"u1"},
              "createdAt":{"timestampValue":"2026-12-01T10:00:00Z"}}}
            """)!;
        var tactic = CommunityClient.ParseTactic(doc);
        Assert.Equal("abc123", tactic.Id);
        Assert.Equal("Shin", tactic.Nickname);
        Assert.Null(tactic.FmfName);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), tactic.CreatedAt);
    }

    /// <summary>End to end against the real project; runs only with FM27_COMMUNITY_QA=1 and removes what it posts.</summary>
    [Fact]
    public async Task PostCommentListAndDeleteOnFirebase()
    {
        if (Environment.GetEnvironmentVariable("FM27_COMMUNITY_QA") != "1") return;
        string state = Path.Combine(Path.GetTempPath(), $"fm27-community-{Guid.NewGuid():N}.json");
        var client = CommunityClient.CreateDefault(state);
        client.Nickname = "qa-bot";
        string? tacticId = null;
        try
        {
            tacticId = await client.PublishTacticAsync("QA test tactic (tự xóa)", "4-2-3-1", "HighPress", "Kiểm thử tự động.", "qa.fmf", [1, 2, 3]);
            Assert.Contains(await client.ListTacticsAsync(), t => t.Id == tacticId && t.Nickname == "qa-bot" && t.FmfName == "qa.fmf");
            Assert.Equal(new byte[] { 1, 2, 3 }, await client.DownloadFmfAsync(tacticId));
            string commentId = await client.AddCommentAsync(tacticId, "Điểm tuyến giữa hơi cao.", "rating");
            var comments = await client.ListCommentsAsync(tacticId);
            Assert.Contains(comments, c => c.Id == commentId && c.Kind == "rating" && c.AuthorUid == client.Uid);
            await client.DeleteAsync($"tactics/{tacticId}/comments/{commentId}");
            Assert.Empty(await client.ListCommentsAsync(tacticId));
        }
        finally
        {
            if (tacticId is not null) await client.DeleteAsync($"tactics/{tacticId}");
            File.Delete(state);
        }
        Assert.DoesNotContain(await client.ListTacticsAsync(), t => t.Id == tacticId);
    }
}
