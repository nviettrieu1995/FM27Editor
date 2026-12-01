using System.Net;
using System.Text.RegularExpressions;

namespace Fm27Editor.Core.Players;

public sealed record CommunityTactic(string Title, Uri Source, string? Formation)
{
    public bool HasVerifiedRoles => false;
    public override string ToString() => Title;
}
public static class FmBaseCatalog
{
    public static readonly Uri Forum = new("https://fm-base.co.uk/forums/fm27-tactics.301/");
    public static readonly Uri Gyr = new("https://fm-base.co.uk/threads/gyr-tactic-downloads-for-fm27.197607/");
    public static IReadOnlyList<CommunityTactic> Examples { get; } =
    [
        new("GYR - BEAST 4231 FM27", Gyr, "4-2-3-1"),
        new("GYR - DARK KNIGHT 433 FM27", Gyr, "4-3-3"),
        new("GYR - RED GUARDIAN 343 FM27", Gyr, "3-4-3"),
        new("GYR - WOLVERINE 424 FM27", Gyr, "4-2-4"),
    ];
    public static void ValidateSource(Uri source)
    {
        if (!source.IsAbsoluteUri || source.Scheme != "https" || source.Host is not ("fm-base.co.uk" or "www.fm-base.co.uk") || !source.IsDefaultPort || source.UserInfo.Length != 0)
            throw new ArgumentException("Use an HTTPS FMBase forum/thread link.");
    }
    public static IReadOnlyList<CommunityTactic> ParseThreads(string html)
    {
        var result = new List<CommunityTactic>(); var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, "<a\\b[^>]*href=[\"'](?<url>[^\"']+)[\"'][^>]*>(?<title>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(2)))
        {
            if (!Uri.TryCreate(Forum, WebUtility.HtmlDecode(m.Groups["url"].Value), out var uri)) continue;
            try { ValidateSource(uri); } catch (ArgumentException) { continue; }
            var path = Regex.Match(uri.AbsolutePath, @"^/threads/[^/]+\.\d+/", RegexOptions.None, TimeSpan.FromSeconds(1));
            if (!path.Success) continue;
            string title = WebUtility.HtmlDecode(Regex.Replace(m.Groups["title"].Value, "<[^>]+>", "", RegexOptions.None, TimeSpan.FromSeconds(1))).Trim();
            if (title.Length < 5 || !seen.Add(path.Value)) continue;
            result.Add(new(title, new Uri(Forum, path.Value), null));
        }
        return result.Take(40).ToArray();
    }
    public static IReadOnlyList<CommunityTactic> ParseTactics(string html, Uri source)
    {
        ValidateSource(source); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var result = new List<CommunityTactic>();
        foreach (Match m in Regex.Matches(html, @">\s*([^<>\r\n]{1,180}\.fmf)\s*<", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2)))
        {
            string name = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (seen.Add(name)) result.Add(new(name, source, InferFormation(name)));
        }
        return result.Take(100).ToArray();
    }
    public static string? InferFormation(string name)
    {
        foreach (var formation in ScoutFormations.All.OrderByDescending(f => f.Name.Length))
            if (Regex.IsMatch(name, $@"(?<!\d){Regex.Escape(formation.Name).Replace("-", "[- ]?")}(?!\d)", RegexOptions.None, TimeSpan.FromSeconds(1))) return formation.Name;
        return null;
    }
    public static async Task<string> FetchAsync(Uri source, CancellationToken ct)
    {
        ValidateSource(source);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FM27-WonderkidScout/0.0 (public-tactics-reader)");
        for (int redirects = 0; redirects <= 5; redirects++)
        {
            ValidateSource(source);
            using var response = await client.GetAsync(source, ct);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
            {
                source = location.IsAbsoluteUri ? location : new Uri(source, location);
                ValidateSource(source);
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct);
        }
        throw new HttpRequestException("FMBase redirected too many times.");
    }
}
