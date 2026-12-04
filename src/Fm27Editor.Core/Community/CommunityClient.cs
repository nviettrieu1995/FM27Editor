using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fm27Editor.Core.Community;

public sealed record SharedTactic(string Id, string Nickname, string Title, string Formation, string Style, string Description,
    string? FmfName, string AuthorUid, DateTimeOffset CreatedAt);
public sealed record CommunityComment(string Id, string Nickname, string Text, string Kind, string AuthorUid, DateTimeOffset CreatedAt);

public enum CommunityErrorKind { Http, Network, Timeout, InvalidResponse, InvalidPayload, Forbidden, NotFound, AnonymousDisabled }

/// <summary>Limits the Firestore rules enforce; checked here too so the user gets a clear message before sending.</summary>
public static class CommunityLimits
{
    public const int Nickname = 24, Title = 60, Formation = 16, Style = 20, Description = 1000, Comment = 1000, FmfBytes = 500_000;
}

/// <summary>
/// Shared tactics on Firebase over REST: anonymous sign-in (one stable id per machine, kept with its refresh token),
/// Firestore documents for tactics and their comments. Server timestamps come from a commit transform so the rules can
/// require createdAt == request.time. The web API key identifies the project only; access is governed by the rules.
/// </summary>
public sealed class CommunityClient : IDisposable
{
    readonly HttpClient http;
    readonly string apiKey;
    readonly string projectId;
    readonly string statePath;
    readonly bool ownsHttp;
    int disposed;

    public CommunityClient(HttpClient http, string apiKey, string projectId, string statePath)
        : this(http, apiKey, projectId, statePath, ownsHttp: false) { }

    CommunityClient(HttpClient http, string apiKey, string projectId, string statePath, bool ownsHttp)
    {
        this.http = http;
        this.apiKey = apiKey;
        this.projectId = projectId;
        this.statePath = statePath;
        this.ownsHttp = ownsHttp;
        Uid = ReadState(statePath)["uid"]?.GetValue<string>() is { Length: > 0 } u ? u : null;
    }

    public static CommunityClient CreateDefault(string statePath) =>
        new(new HttpClient { Timeout = TimeSpan.FromSeconds(20) }, "AIzaSyBbr_LBmDcdaIs5elaORMetTg9odyesrJk", "fm27edtior", statePath, ownsHttp: true);

    string Documents => $"https://firestore.googleapis.com/v1/projects/{projectId}/databases/(default)/documents";
    string DocumentRoot => $"projects/{projectId}/databases/(default)/documents";
    readonly SemaphoreSlim authLock = new(1, 1);
    string? idToken; DateTimeOffset tokenExpiry;

    public string? Uid { get; private set; }
    public string Nickname
    {
        get
        {
            authLock.Wait();
            try { return State()["nickname"]?.GetValue<string>() ?? ""; }
            finally { authLock.Release(); }
        }
        set
        {
            authLock.Wait();
            try { var s = State(); s["nickname"] = value.Trim(); Save(s); }
            finally { authLock.Release(); }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        authLock.Dispose();
        if (ownsHttp) http.Dispose();
    }

    static JsonObject ReadState(string path)
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }
    JsonObject State() => ReadState(statePath);
    void Save(JsonObject state)
    {
        try
        {
            if (Path.GetDirectoryName(statePath) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            File.WriteAllText(statePath, state.ToJsonString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static bool IsStaleRefreshError(CommunityException ex) =>
        ex.Status == HttpStatusCode.BadRequest
        || ex.Detail.Contains("TOKEN_EXPIRED", StringComparison.Ordinal)
        || ex.Detail.Contains("INVALID_REFRESH_TOKEN", StringComparison.Ordinal)
        || ex.Detail.Contains("USER_DISABLED", StringComparison.Ordinal);

    void ApplyAuthPayload(JsonObject state, JsonNode response, string tokenKey, string uidKey, string refreshKey, string expiresKey)
    {
        try
        {
            idToken = response[tokenKey]!.GetValue<string>();
            Uid = response[uidKey]!.GetValue<string>();
            state["refreshToken"] = response[refreshKey]!.GetValue<string>();
            int seconds = int.Parse(response[expiresKey]!.GetValue<string>(), CultureInfo.InvariantCulture);
            tokenExpiry = DateTimeOffset.UtcNow.AddSeconds(seconds - 60);
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or FormatException)
        {
            throw new CommunityException(HttpStatusCode.OK, CommunityErrorKind.InvalidResponse, "Missing authentication fields in server response.", ex);
        }
    }

    async Task SignUpAnonymouslyAsync(JsonObject state, CancellationToken ct)
    {
        var response = await SendAsync(Json(HttpMethod.Post, $"https://identitytoolkit.googleapis.com/v1/accounts:signUp?key={apiKey}", new JsonObject { ["returnSecureToken"] = true }), ct);
        ApplyAuthPayload(state, response, "idToken", "localId", "refreshToken", "expiresIn");
    }

    async Task<string> TokenAsync(CancellationToken ct)
    {
        if (idToken is not null && DateTimeOffset.UtcNow < tokenExpiry) return idToken;
        await authLock.WaitAsync(ct);
        try
        {
            if (idToken is not null && DateTimeOffset.UtcNow < tokenExpiry) return idToken;
            var state = State();
            if (state["refreshToken"]?.GetValue<string>() is { Length: > 0 } refresh)
            {
                try
                {
                    var form = new FormUrlEncodedContent([new("grant_type", "refresh_token"), new("refresh_token", refresh)]);
                    var response = await SendAsync(new HttpRequestMessage(HttpMethod.Post, $"https://securetoken.googleapis.com/v1/token?key={apiKey}") { Content = form }, ct);
                    ApplyAuthPayload(state, response, "id_token", "user_id", "refresh_token", "expires_in");
                }
                catch (CommunityException ex) when (IsStaleRefreshError(ex))
                {
                    state.Remove("refreshToken");
                    state.Remove("uid");
                    idToken = null;
                    Uid = null;
                    tokenExpiry = default;
                    Save(state);
                    await SignUpAnonymouslyAsync(state, ct);
                }
            }
            else
            {
                await SignUpAnonymouslyAsync(state, ct);
            }
            state["uid"] = Uid;
            Save(state);
            return idToken!;
        }
        finally
        {
            authLock.Release();
        }
    }

    static HttpRequestMessage Json(HttpMethod method, string url, JsonNode body) =>
        new(method, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    static JsonNode? TryParseJson(string text)
    {
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    async Task<JsonNode> SendAsync(HttpRequestMessage request, CancellationToken ct, string? token = null)
    {
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response;
        string text;
        try
        {
            response = await http.SendAsync(request, ct);
            using (response)
            {
                text = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode)
                {
                    var errNode = text.Length > 0 ? TryParseJson(text) : null;
                    string detail = errNode?["error"] is JsonNode e
                        ? e["message"]?.ToString() ?? e.ToString()
                        : (text.Length > 240 ? text[..240] : text);
                    throw new CommunityException(response.StatusCode, detail);
                }
            }
        }
        catch (HttpRequestException ex)
        {
            throw new CommunityException(0, CommunityErrorKind.Network, ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new CommunityException(0, CommunityErrorKind.Timeout, "Request timed out.", ex);
        }
        try
        {
            return JsonNode.Parse(text.Length > 0 ? text : "{}")
                ?? throw new CommunityException(response.StatusCode, CommunityErrorKind.InvalidResponse, "Empty JSON payload.");
        }
        catch (JsonException ex)
        {
            throw new CommunityException(response.StatusCode, CommunityErrorKind.InvalidResponse, "Malformed JSON response from server.", ex);
        }
    }

    // Firestore typed values.
    static JsonObject S(string value) => new() { ["stringValue"] = value };
    static string Str(JsonNode? fields, string name) => fields?[name]?["stringValue"]?.GetValue<string>() ?? "";
    static DateTimeOffset Time(JsonNode? fields, string name) =>
        fields?[name]?["timestampValue"]?.GetValue<string>() is { } t && DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.MinValue;
    static string IdOf(JsonNode doc) => doc["name"]?.GetValue<string>().Split('/')[^1] ?? "";

    static string NewId()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        return string.Concat(RandomNumberGenerator.GetBytes(20).Select(b => alphabet[b % alphabet.Length]));
    }

    static void Require(string value, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException($"{label} cannot be empty.");
        if (value.Trim().Length > max) throw new ArgumentException($"{label} must be at most {max} characters.");
    }

    internal static SharedTactic ParseTactic(JsonNode doc)
    {
        var f = doc["fields"];
        return new(IdOf(doc), Str(f, "nickname"), Str(f, "title"), Str(f, "formation"), Str(f, "style"), Str(f, "description"),
            Str(f, "fmfName") is { Length: > 0 } n ? n : null, Str(f, "authorUid"), Time(f, "createdAt"));
    }
    internal static CommunityComment ParseComment(JsonNode doc)
    {
        var f = doc["fields"];
        return new(IdOf(doc), Str(f, "nickname"), Str(f, "text"), Str(f, "kind"), Str(f, "authorUid"), Time(f, "createdAt"));
    }

    /// <summary>Client-side filter for community tactics across search text, formation, style, .fmf presence, and author.</summary>
    public static IReadOnlyList<SharedTactic> FilterTactics(
        IEnumerable<SharedTactic> tactics,
        string? searchText = null,
        string? formation = null,
        string? style = null,
        bool onlyWithFmf = false,
        string? authorUid = null)
    {
        string needle = searchText?.Trim() ?? "";
        return tactics.Where(t =>
            (needle.Length == 0
                || t.Title.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || t.Nickname.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || t.Description.Contains(needle, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(formation) || string.Equals(t.Formation, formation, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(style) || string.Equals(t.Style, style, StringComparison.OrdinalIgnoreCase))
            && (!onlyWithFmf || !string.IsNullOrWhiteSpace(t.FmfName))
            && (authorUid is null || string.Equals(t.AuthorUid, authorUid, StringComparison.Ordinal))).ToArray();
    }

    async Task<IReadOnlyList<T>> ListPagesAsync<T>(string baseUrl, Func<JsonNode, T> parse, CancellationToken ct)
    {
        const int maxPages = 10;
        var results = new List<T>();
        string? pageToken = null;
        for (int page = 0; page < maxPages; page++)
        {
            string url = pageToken is null ? baseUrl : $"{baseUrl}&pageToken={Uri.EscapeDataString(pageToken)}";
            var node = await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), ct);
            if (node["documents"] is JsonArray docs)
                foreach (var doc in docs)
                    if (doc is not null) results.Add(parse(doc));
            if (node["nextPageToken"] is not JsonValue next || !next.TryGetValue<string>(out var token) || string.IsNullOrEmpty(token))
                break;
            pageToken = token;
        }
        return results;
    }

    /// <summary>Newest first; the tactic file itself is left out of the listing.</summary>
    public Task<IReadOnlyList<SharedTactic>> ListTacticsAsync(CancellationToken ct = default)
    {
        string mask = string.Concat(new[] { "nickname", "title", "formation", "style", "description", "fmfName", "authorUid", "createdAt" }.Select(m => $"&mask.fieldPaths={m}"));
        return ListPagesAsync($"{Documents}/tactics?pageSize=100&orderBy=createdAt%20desc{mask}", ParseTactic, ct);
    }

    public async Task<byte[]?> DownloadFmfAsync(string tacticId, CancellationToken ct = default)
    {
        var node = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Documents}/tactics/{tacticId}?mask.fieldPaths=fmf"), ct);
        if (Str(node["fields"], "fmf") is not { Length: > 0 } b64) return null;
        try { return Convert.FromBase64String(b64); }
        catch (FormatException ex) { throw new CommunityException(HttpStatusCode.OK, CommunityErrorKind.InvalidPayload, "Invalid Base64 .fmf attachment.", ex); }
    }

    async Task<string> CommitCreateAsync(string path, JsonObject fields, CancellationToken ct)
    {
        string token = await TokenAsync(ct);
        fields["authorUid"] = S(Uid!);
        string id = NewId();
        var body = new JsonObject
        {
            ["writes"] = new JsonArray(new JsonObject
            {
                ["update"] = new JsonObject { ["name"] = $"{DocumentRoot}/{path}/{id}", ["fields"] = fields },
                ["updateTransforms"] = new JsonArray(new JsonObject { ["fieldPath"] = "createdAt", ["setToServerValue"] = "REQUEST_TIME" }),
                ["currentDocument"] = new JsonObject { ["exists"] = false },
            }),
        };
        await SendAsync(Json(HttpMethod.Post, $"{Documents}:commit", body), ct, token);
        return id;
    }

    public async Task<string> PublishTacticAsync(string title, string formation, string style, string description, string? fmfName, byte[]? fmf, CancellationToken ct = default)
    {
        string nickname = Nickname;
        Require(nickname, CommunityLimits.Nickname, "Nickname"); Require(title, CommunityLimits.Title, "Tactic title");
        Require(formation, CommunityLimits.Formation, "Formation"); Require(style, CommunityLimits.Style, "Style");
        if (description.Length > CommunityLimits.Description) throw new ArgumentException($"Description must be at most {CommunityLimits.Description} characters.");
        if (fmf is { Length: > CommunityLimits.FmfBytes }) throw new ArgumentException($"Tactic file must be at most {CommunityLimits.FmfBytes / 1000} KB.");
        var fields = new JsonObject
        {
            ["nickname"] = S(nickname), ["title"] = S(title.Trim()), ["formation"] = S(formation), ["style"] = S(style), ["description"] = S(description.Trim()),
        };
        if (fmf is not null && fmfName is not null) { fields["fmf"] = S(Convert.ToBase64String(fmf)); fields["fmfName"] = S(Path.GetFileName(fmfName)); }
        return await CommitCreateAsync("tactics", fields, ct);
    }

    public Task<IReadOnlyList<CommunityComment>> ListCommentsAsync(string tacticId, CancellationToken ct = default) =>
        ListPagesAsync($"{Documents}/tactics/{tacticId}/comments?pageSize=200&orderBy=createdAt", ParseComment, ct);

    /// <summary>Kind "comment" is discussion; "rating" is feedback on how Tactics Rating scored this tactic.</summary>
    public async Task<string> AddCommentAsync(string tacticId, string text, string kind, CancellationToken ct = default)
    {
        string nickname = Nickname;
        Require(nickname, CommunityLimits.Nickname, "Nickname"); Require(text, CommunityLimits.Comment, "Comment");
        if (kind is not ("comment" or "rating")) throw new ArgumentException("Invalid comment kind.");
        return await CommitCreateAsync($"tactics/{tacticId}/comments", new JsonObject { ["nickname"] = S(nickname), ["text"] = S(text.Trim()), ["kind"] = S(kind) }, ct);
    }

    public async Task DeleteAsync(string path, CancellationToken ct = default)
    {
        string token = await TokenAsync(ct);
        await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"{Documents}/{path}"), ct, token);
    }

    /// <summary>Signs in (or refreshes) so Uid is known before deciding which posts the user may delete.</summary>
    public async Task EnsureSignedInAsync(CancellationToken ct = default) => await TokenAsync(ct);
}

public sealed class CommunityException : Exception
{
    public HttpStatusCode Status { get; }
    public CommunityErrorKind Kind { get; }
    public string Detail { get; }

    public CommunityException(HttpStatusCode status, string detail)
        : this(status, Classify(status, detail), detail) { }

    public CommunityException(HttpStatusCode status, CommunityErrorKind kind, string detail, Exception? inner = null)
        : base(Describe(status, kind, detail), inner)
    {
        Status = status;
        Kind = kind;
        Detail = detail;
    }

    static CommunityErrorKind Classify(HttpStatusCode status, string detail)
    {
        if (detail.Contains("ADMIN_ONLY_OPERATION", StringComparison.Ordinal) || detail.Contains("OPERATION_NOT_ALLOWED", StringComparison.Ordinal))
            return CommunityErrorKind.AnonymousDisabled;
        return status switch
        {
            HttpStatusCode.Forbidden => CommunityErrorKind.Forbidden,
            HttpStatusCode.NotFound => CommunityErrorKind.NotFound,
            _ => CommunityErrorKind.Http,
        };
    }

    static string Describe(HttpStatusCode status, CommunityErrorKind kind, string detail) => kind switch
    {
        CommunityErrorKind.AnonymousDisabled => "Firebase anonymous sign-in is disabled (Authentication -> Sign-in method -> Anonymous).",
        CommunityErrorKind.Forbidden => "Firestore rejected the request (check Firestore rules or author permissions).",
        CommunityErrorKind.NotFound => "Firestore database or requested item was not found.",
        CommunityErrorKind.Network => $"Network error: {detail}",
        CommunityErrorKind.Timeout => "Request timed out.",
        CommunityErrorKind.InvalidResponse => $"Invalid server response: {detail}",
        CommunityErrorKind.InvalidPayload => $"Invalid attachment payload: {detail}",
        _ => $"Community error ({(int)status}): {detail}",
    };
}
