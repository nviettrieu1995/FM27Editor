using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Fm27Editor.Core.Community;

public sealed record SharedTactic(string Id, string Nickname, string Title, string Formation, string Style, string Description,
    string? FmfName, string AuthorUid, DateTimeOffset CreatedAt);
public sealed record CommunityComment(string Id, string Nickname, string Text, string Kind, string AuthorUid, DateTimeOffset CreatedAt);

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
public sealed class CommunityClient(HttpClient http, string apiKey, string projectId, string statePath)
{
    public static CommunityClient CreateDefault(string statePath) =>
        new(new HttpClient { Timeout = TimeSpan.FromSeconds(20) }, "AIzaSyBbr_LBmDcdaIs5elaORMetTg9odyesrJk", "fm27edtior", statePath);

    string Documents => $"https://firestore.googleapis.com/v1/projects/{projectId}/databases/(default)/documents";
    string DocumentRoot => $"projects/{projectId}/databases/(default)/documents";
    string? idToken; DateTimeOffset tokenExpiry;

    public string? Uid { get; private set; }
    public string Nickname
    {
        get => State()["nickname"]?.GetValue<string>() ?? "";
        set { var s = State(); s["nickname"] = value.Trim(); Save(s); }
    }

    JsonObject State()
    {
        try { return File.Exists(statePath) ? JsonNode.Parse(File.ReadAllText(statePath)) as JsonObject ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return []; }
    }
    void Save(JsonObject state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath, state.ToJsonString());
    }

    async Task<string> TokenAsync(CancellationToken ct)
    {
        if (idToken is not null && DateTimeOffset.UtcNow < tokenExpiry) return idToken;
        var state = State();
        JsonNode response;
        if (state["refreshToken"]?.GetValue<string>() is { Length: > 0 } refresh)
        {
            var form = new FormUrlEncodedContent([new("grant_type", "refresh_token"), new("refresh_token", refresh)]);
            response = await SendAsync(new HttpRequestMessage(HttpMethod.Post, $"https://securetoken.googleapis.com/v1/token?key={apiKey}") { Content = form }, ct);
            idToken = response["id_token"]!.GetValue<string>();
            Uid = response["user_id"]!.GetValue<string>();
            state["refreshToken"] = response["refresh_token"]!.GetValue<string>();
            tokenExpiry = DateTimeOffset.UtcNow.AddSeconds(int.Parse(response["expires_in"]!.GetValue<string>(), CultureInfo.InvariantCulture) - 60);
        }
        else
        {
            response = await SendAsync(Json(HttpMethod.Post, $"https://identitytoolkit.googleapis.com/v1/accounts:signUp?key={apiKey}", new JsonObject { ["returnSecureToken"] = true }), ct);
            idToken = response["idToken"]!.GetValue<string>();
            Uid = response["localId"]!.GetValue<string>();
            state["refreshToken"] = response["refreshToken"]!.GetValue<string>();
            tokenExpiry = DateTimeOffset.UtcNow.AddSeconds(int.Parse(response["expiresIn"]!.GetValue<string>(), CultureInfo.InvariantCulture) - 60);
        }
        state["uid"] = Uid;
        Save(state);
        return idToken;
    }

    static HttpRequestMessage Json(HttpMethod method, string url, JsonNode body) =>
        new(method, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    async Task<JsonNode> SendAsync(HttpRequestMessage request, CancellationToken ct, string? token = null)
    {
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        string text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            string detail = (JsonNode.Parse(text.Length > 0 ? text : "{}")?["error"] is JsonNode e ? e["message"]?.ToString() ?? e.ToString() : text);
            throw new CommunityException(response.StatusCode, detail);
        }
        return JsonNode.Parse(text.Length > 0 ? text : "{}")!;
    }

    // Firestore typed values.
    static JsonObject S(string value) => new() { ["stringValue"] = value };
    static string Str(JsonNode? fields, string name) => fields?[name]?["stringValue"]?.GetValue<string>() ?? "";
    static DateTimeOffset Time(JsonNode? fields, string name) =>
        fields?[name]?["timestampValue"]?.GetValue<string>() is { } t ? DateTimeOffset.Parse(t, CultureInfo.InvariantCulture) : DateTimeOffset.MinValue;
    static string IdOf(JsonNode doc) => doc["name"]!.GetValue<string>().Split('/')[^1];

    static string NewId()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        return string.Concat(RandomNumberGenerator.GetBytes(20).Select(b => alphabet[b % alphabet.Length]));
    }

    static void Require(string value, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException($"{label} không được để trống.");
        if (value.Trim().Length > max) throw new ArgumentException($"{label} tối đa {max} ký tự.");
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

    /// <summary>Newest first; the tactic file itself is left out of the listing.</summary>
    public async Task<IReadOnlyList<SharedTactic>> ListTacticsAsync(CancellationToken ct = default)
    {
        string mask = string.Concat(new[] { "nickname", "title", "formation", "style", "description", "fmfName", "authorUid", "createdAt" }.Select(m => $"&mask.fieldPaths={m}"));
        var node = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Documents}/tactics?pageSize=100&orderBy=createdAt%20desc{mask}"), ct);
        return node["documents"] is JsonArray docs ? docs.Select(d => ParseTactic(d!)).ToArray() : [];
    }

    public async Task<byte[]?> DownloadFmfAsync(string tacticId, CancellationToken ct = default)
    {
        var node = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Documents}/tactics/{tacticId}?mask.fieldPaths=fmf"), ct);
        return Str(node["fields"], "fmf") is { Length: > 0 } b64 ? Convert.FromBase64String(b64) : null;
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
        Require(Nickname, CommunityLimits.Nickname, "Nickname"); Require(title, CommunityLimits.Title, "Tên tactic");
        Require(formation, CommunityLimits.Formation, "Sơ đồ"); Require(style, CommunityLimits.Style, "Lối chơi");
        if (description.Length > CommunityLimits.Description) throw new ArgumentException($"Mô tả tối đa {CommunityLimits.Description} ký tự.");
        if (fmf is { Length: > CommunityLimits.FmfBytes }) throw new ArgumentException($"File tactic tối đa {CommunityLimits.FmfBytes / 1000} KB.");
        var fields = new JsonObject
        {
            ["nickname"] = S(Nickname), ["title"] = S(title.Trim()), ["formation"] = S(formation), ["style"] = S(style), ["description"] = S(description.Trim()),
        };
        if (fmf is not null && fmfName is not null) { fields["fmf"] = S(Convert.ToBase64String(fmf)); fields["fmfName"] = S(Path.GetFileName(fmfName)); }
        return await CommitCreateAsync("tactics", fields, ct);
    }

    public async Task<IReadOnlyList<CommunityComment>> ListCommentsAsync(string tacticId, CancellationToken ct = default)
    {
        var node = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Documents}/tactics/{tacticId}/comments?pageSize=200&orderBy=createdAt"), ct);
        return node["documents"] is JsonArray docs ? docs.Select(d => ParseComment(d!)).ToArray() : [];
    }

    /// <summary>Kind "comment" is discussion; "rating" is feedback on how Tactics Rating scored this tactic.</summary>
    public async Task<string> AddCommentAsync(string tacticId, string text, string kind, CancellationToken ct = default)
    {
        Require(Nickname, CommunityLimits.Nickname, "Nickname"); Require(text, CommunityLimits.Comment, "Nội dung");
        if (kind is not ("comment" or "rating")) throw new ArgumentException("Loại bình luận không hợp lệ.");
        return await CommitCreateAsync($"tactics/{tacticId}/comments", new JsonObject { ["nickname"] = S(Nickname), ["text"] = S(text.Trim()), ["kind"] = S(kind) }, ct);
    }

    public async Task DeleteAsync(string path, CancellationToken ct = default)
    {
        string token = await TokenAsync(ct);
        await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"{Documents}/{path}"), ct, token);
    }

    /// <summary>Signs in (or refreshes) so Uid is known before deciding which posts the user may delete.</summary>
    public async Task EnsureSignedInAsync(CancellationToken ct = default) => await TokenAsync(ct);
}

public sealed class CommunityException(System.Net.HttpStatusCode status, string detail) : Exception(Describe(status, detail))
{
    public System.Net.HttpStatusCode Status { get; } = status;
    static string Describe(System.Net.HttpStatusCode status, string detail) => detail switch
    {
        _ when detail.Contains("ADMIN_ONLY_OPERATION", StringComparison.Ordinal) || detail.Contains("OPERATION_NOT_ALLOWED", StringComparison.Ordinal) =>
            "Firebase chưa bật đăng nhập ẩn danh (Authentication → Sign-in method → Anonymous).",
        _ when status == System.Net.HttpStatusCode.Forbidden => "Firestore từ chối thao tác (kiểm tra luật Firestore hoặc quyền tác giả).",
        _ when status == System.Net.HttpStatusCode.NotFound => "Chưa có cơ sở dữ liệu Firestore hoặc không tìm thấy mục này.",
        _ => $"Lỗi cộng đồng ({(int)status}): {detail}",
    };
}
