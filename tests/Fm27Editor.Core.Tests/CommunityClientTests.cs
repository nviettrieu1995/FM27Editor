using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Fm27Editor.Core.Community;

namespace Fm27Editor.Core.Tests;

public class CommunityClientTests
{
    sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }

    static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    static string TempStatePath() => Path.Combine(Path.GetTempPath(), $"fm27-community-test-{Guid.NewGuid():N}", "community.json");

    static void CleanupState(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (dir is not null && Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
    }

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

    [Fact]
    public void HydratesUidFromStateFileOnConstruction()
    {
        string state = TempStatePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(state)!);
            File.WriteAllText(state, """{"uid":"u-saved","nickname":"Shin"}""");
            var client = new CommunityClient(new HttpClient(new StubHandler((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}")))), "k", "p", state);
            Assert.Equal("u-saved", client.Uid);
            Assert.Equal("Shin", client.Nickname);
        }
        finally { CleanupState(state); }
    }

    [Fact]
    public async Task ConcurrentAuthCallsShareSingleTokenRequest()
    {
        string state = TempStatePath();
        int authCalls = 0;
        var handler = new StubHandler(async (req, ct) =>
        {
            if (req.RequestUri!.AbsoluteUri.Contains("accounts:signUp", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref authCalls);
                await Task.Delay(30, ct);
                return JsonResponse(HttpStatusCode.OK, """{"idToken":"tok-1","localId":"uid-1","refreshToken":"rt-1","expiresIn":"3600"}""");
            }
            return JsonResponse(HttpStatusCode.NotFound, "{}");
        });
        try
        {
            var client = new CommunityClient(new HttpClient(handler), "k", "p", state);
            await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.EnsureSignedInAsync()));
            Assert.Equal(1, authCalls);
            Assert.Equal("uid-1", client.Uid);
        }
        finally { CleanupState(state); }
    }

    [Theory]
    [InlineData("TOKEN_EXPIRED")]
    [InlineData("INVALID_REFRESH_TOKEN")]
    [InlineData("USER_DISABLED")]
    [InlineData("OTHER_BAD_REQUEST")]
    public async Task StaleRefreshTokenFallsBackToAnonymousSignUpOnce(string errorDetail)
    {
        string state = TempStatePath();
        int refreshCalls = 0, signUpCalls = 0;
        var handler = new StubHandler((req, _) =>
        {
            string uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("securetoken.googleapis.com", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref refreshCalls);
                return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, $$$"""{"error":{"code":400,"message":"{{{errorDetail}}}"}}"""));
            }
            if (uri.Contains("accounts:signUp", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref signUpCalls);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"idToken":"fresh-tok","localId":"fresh-uid","refreshToken":"fresh-rt","expiresIn":"3600"}"""));
            }
            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, "{}"));
        });
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(state)!);
            File.WriteAllText(state, """{"refreshToken":"stale-rt","uid":"old-uid","nickname":"Shin"}""");
            var client = new CommunityClient(new HttpClient(handler), "k", "p", state);
            Assert.Equal("old-uid", client.Uid);
            await client.EnsureSignedInAsync();
            Assert.Equal(1, refreshCalls);
            Assert.Equal(1, signUpCalls);
            Assert.Equal("fresh-uid", client.Uid);
            var persisted = JsonNode.Parse(File.ReadAllText(state))!.AsObject();
            Assert.Equal("fresh-rt", persisted["refreshToken"]!.GetValue<string>());
            Assert.Equal("fresh-uid", persisted["uid"]!.GetValue<string>());
            Assert.Equal("Shin", persisted["nickname"]!.GetValue<string>());
        }
        finally { CleanupState(state); }
    }

    [Fact]
    public async Task StaleRefreshFallbackFailsOnceIfSignUpIsDisabled()
    {
        string state = TempStatePath();
        int signUpCalls = 0;
        var handler = new StubHandler((req, _) =>
        {
            string uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("securetoken.googleapis.com", StringComparison.Ordinal))
                return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, """{"error":{"message":"TOKEN_EXPIRED"}}"""));
            Interlocked.Increment(ref signUpCalls);
            return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, """{"error":{"message":"OPERATION_NOT_ALLOWED"}}"""));
        });
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(state)!);
            File.WriteAllText(state, """{"refreshToken":"stale-rt","uid":"old-uid"}""");
            var client = new CommunityClient(new HttpClient(handler), "k", "p", state);
            var ex = await Assert.ThrowsAsync<CommunityException>(() => client.EnsureSignedInAsync());
            Assert.Equal(CommunityErrorKind.AnonymousDisabled, ex.Kind);
            Assert.Equal(1, signUpCalls);
            Assert.Null(client.Uid);
            var persisted = JsonNode.Parse(File.ReadAllText(state))!.AsObject();
            Assert.Null(persisted["refreshToken"]);
        }
        finally { CleanupState(state); }
    }

    [Fact]
    public async Task TransportTimeoutMalformedJsonAndBadBase64ConvertToCommunityException()
    {
        string state = TempStatePath();
        try
        {
            var offlineClient = new CommunityClient(new HttpClient(new StubHandler((_, _) => throw new HttpRequestException("offline"))), "k", "p", state);
            var netEx = await Assert.ThrowsAsync<CommunityException>(() => offlineClient.ListTacticsAsync());
            Assert.Equal(CommunityErrorKind.Network, netEx.Kind);

            var timeoutClient = new CommunityClient(new HttpClient(new StubHandler((_, _) => throw new TaskCanceledException("timed out"))), "k", "p", state);
            var timeoutEx = await Assert.ThrowsAsync<CommunityException>(() => timeoutClient.ListTacticsAsync());
            Assert.Equal(CommunityErrorKind.Timeout, timeoutEx.Kind);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => timeoutClient.ListTacticsAsync(cts.Token));

            var badJsonClient = new CommunityClient(new HttpClient(new StubHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>bad</html>", Encoding.UTF8, "text/html") }))), "k", "p", state);
            var jsonEx = await Assert.ThrowsAsync<CommunityException>(() => badJsonClient.ListTacticsAsync());
            Assert.Equal(CommunityErrorKind.InvalidResponse, jsonEx.Kind);

            var htmlErrClient = new CommunityClient(new HttpClient(new StubHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("Bad Gateway", Encoding.UTF8, "text/plain") }))), "k", "p", state);
            var errEx = await Assert.ThrowsAsync<CommunityException>(() => htmlErrClient.ListTacticsAsync());
            Assert.Equal(HttpStatusCode.BadGateway, errEx.Status);
            Assert.Equal(CommunityErrorKind.Http, errEx.Kind);

            var badBase64Client = new CommunityClient(new HttpClient(new StubHandler((_, _) =>
                Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"fields":{"fmf":{"stringValue":"not-valid-base64!!!"}}}""")))), "k", "p", state);
            var b64Ex = await Assert.ThrowsAsync<CommunityException>(() => badBase64Client.DownloadFmfAsync("t1"));
            Assert.Equal(CommunityErrorKind.InvalidPayload, b64Ex.Kind);
        }
        finally { CleanupState(state); }
    }

    [Fact]
    public async Task SaveFailureDoesNotThrowOnUnwritableStatePath()
    {
        string blockerFile = Path.Combine(Path.GetTempPath(), $"fm27-blocker-{Guid.NewGuid():N}");
        File.WriteAllText(blockerFile, "file-not-directory");
        string impossibleState = Path.Combine(blockerFile, "community.json");
        try
        {
            var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
                """{"idToken":"tok-1","localId":"uid-safe","refreshToken":"rt-1","expiresIn":"3600"}""")));
            var client = new CommunityClient(new HttpClient(handler), "k", "p", impossibleState);
            client.Nickname = "Shin";
            await client.EnsureSignedInAsync();
            Assert.Equal("uid-safe", client.Uid);
        }
        finally
        {
            try { File.Delete(blockerFile); } catch (IOException) { }
        }
    }

    [Fact]
    public void FilterTacticsMatchesSearchFormationStyleFmfAndAuthor()
    {
        var now = DateTimeOffset.UtcNow;
        var items = new[]
        {
            new SharedTactic("1", "Alex", "Gegenpress 4231", "4-2-3-1", "HighPress", "Intense front press", "press.fmf", "u1", now),
            new SharedTactic("2", "Sam", "Tiki Taka Control", "4-3-3", "Possession", "Short passing control", null, "u2", now),
            new SharedTactic("3", "Alex", "Direct Counter", "4-4-2", "CounterAttack", "Fast transitions on the wing", "counter.fmf", "u1", now),
        };

        Assert.Equal(["1"], CommunityClient.FilterTactics(items, searchText: "  front press ").Select(t => t.Id));
        Assert.Equal(["1", "3"], CommunityClient.FilterTactics(items, searchText: "alex").Select(t => t.Id));
        Assert.Equal(["2"], CommunityClient.FilterTactics(items, formation: "4-3-3").Select(t => t.Id));
        Assert.Equal(["3"], CommunityClient.FilterTactics(items, style: "CounterAttack").Select(t => t.Id));
        Assert.Equal(["1", "3"], CommunityClient.FilterTactics(items, onlyWithFmf: true).Select(t => t.Id));
        Assert.Equal(["1"], CommunityClient.FilterTactics(items, onlyWithFmf: true, formation: "4-2-3-1", authorUid: "u1").Select(t => t.Id));
        Assert.Empty(CommunityClient.FilterTactics(items, authorUid: "nobody"));
    }

    [Fact]
    public async Task ListTacticsAndCommentsFollowNextPageTokenUpToPageCap()
    {
        string state = TempStatePath();
        int tacticRequests = 0, commentRequests = 0, endlessRequests = 0;
        var handler = new StubHandler((req, _) =>
        {
            string uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("/tactics/t1/comments", StringComparison.Ordinal))
            {
                int call = Interlocked.Increment(ref commentRequests);
                string json = call == 1
                    ? """{"documents":[{"name":"projects/p/databases/(default)/documents/tactics/t1/comments/c1","fields":{"nickname":{"stringValue":"A"},"text":{"stringValue":"One"},"kind":{"stringValue":"comment"},"authorUid":{"stringValue":"u1"},"createdAt":{"timestampValue":"2026-12-01T10:00:00Z"}}}],"nextPageToken":"c2"}"""
                    : """{"documents":[{"name":"projects/p/databases/(default)/documents/tactics/t1/comments/c2","fields":{"nickname":{"stringValue":"B"},"text":{"stringValue":"Two"},"kind":{"stringValue":"rating"},"authorUid":{"stringValue":"u2"},"createdAt":{"timestampValue":"2026-12-01T10:01:00Z"}}}]}""";
                Assert.Equal(call == 1, !uri.Contains("pageToken=", StringComparison.Ordinal));
                if (call == 2) Assert.Contains("pageToken=c2", uri, StringComparison.Ordinal);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, json));
            }
            if (uri.Contains("/documents/tactics?", StringComparison.Ordinal))
            {
                int call = Interlocked.Increment(ref tacticRequests);
                string json = call == 1
                    ? """{"documents":[{"name":"projects/p/databases/(default)/documents/tactics/t1","fields":{"nickname":{"stringValue":"A"},"title":{"stringValue":"First"},"formation":{"stringValue":"4-2-3-1"},"style":{"stringValue":"HighPress"},"description":{"stringValue":""},"authorUid":{"stringValue":"u1"},"createdAt":{"timestampValue":"2026-12-01T10:00:00Z"}}}],"nextPageToken":"p2/tok"}"""
                    : """{"documents":[{"name":"projects/p/databases/(default)/documents/tactics/t2","fields":{"nickname":{"stringValue":"B"},"title":{"stringValue":"Second"},"formation":{"stringValue":"4-3-3"},"style":{"stringValue":"Possession"},"description":{"stringValue":""},"authorUid":{"stringValue":"u2"},"createdAt":{"timestampValue":"2026-12-01T09:00:00Z"}}}]}""";
                if (call == 2) Assert.Contains("pageToken=p2%2Ftok", uri, StringComparison.Ordinal);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, json));
            }
            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, "{}"));
        });

        var endlessHandler = new StubHandler((_, _) =>
        {
            int call = Interlocked.Increment(ref endlessRequests);
            string body = "{\"documents\":[{\"name\":\"projects/p/databases/(default)/documents/tactics/p" + call + "\",\"fields\":{\"nickname\":{\"stringValue\":\"A\"},\"title\":{\"stringValue\":\"T\"},\"formation\":{\"stringValue\":\"4-3-3\"},\"style\":{\"stringValue\":\"Balanced\"},\"description\":{\"stringValue\":\"\"},\"authorUid\":{\"stringValue\":\"u1\"},\"createdAt\":{\"timestampValue\":\"2026-12-01T10:00:00Z\"}}}],\"nextPageToken\":\"loop-" + call + "\"}";
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, body));
        });

        try
        {
            using var client = new CommunityClient(new HttpClient(handler), "k", "p", state);
            var tactics = await client.ListTacticsAsync();
            Assert.Equal(["t1", "t2"], tactics.Select(t => t.Id));
            Assert.Equal(2, tacticRequests);

            var comments = await client.ListCommentsAsync("t1");
            Assert.Equal(["c1", "c2"], comments.Select(c => c.Id));
            Assert.Equal(2, commentRequests);

            using var endlessClient = new CommunityClient(new HttpClient(endlessHandler), "k", "p", state);
            var capped = await endlessClient.ListTacticsAsync();
            Assert.Equal(10, endlessRequests);
            Assert.Equal(10, capped.Count);
        }
        finally { CleanupState(state); }
    }

    [Fact]
    public async Task DisposeCleansUpOwnedResourcesOnly()
    {
        string state = TempStatePath();
        try
        {
            using var externalHttp = new HttpClient(new StubHandler((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}"))));
            var injected = new CommunityClient(externalHttp, "k", "p", state);
            injected.Dispose();
            injected.Dispose();

            using var ping = await externalHttp.GetAsync("https://example.test/");
            Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => injected.EnsureSignedInAsync());

            var owned = CommunityClient.CreateDefault(state);
            owned.Dispose();
            owned.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => owned.EnsureSignedInAsync());
        }
        finally { CleanupState(state); }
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
