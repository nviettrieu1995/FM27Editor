using System.Text.Json;
using System.Text.Json.Serialization;
namespace Fm27Editor.Core.Players;

public sealed record TacticReference(string Title, string Url, string GameVersion, string? Formation);
public static class TacticReferences
{
    public static IReadOnlyList<TacticReference> Sources { get; } = [
        new("GYR · FMBase", FmBaseCatalog.Gyr.AbsoluteUri, "FM27 · danh mục", null),
        new("RDF Tactics · YouTube", "https://www.youtube.com/@RDFTactics", "Nhiều phiên bản · kênh tác giả", null),
        new("Thảo luận tactics · Reddit", "https://www.reddit.com/r/footballmanagergames/comments/1xuc9ik/what_tactics_have_worked_for_you/", "Chưa xác minh phiên bản", null)
    ];
    public static Uri Validate(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort)
            throw new ArgumentException("Dùng link HTTPS công khai từ FMBase, Reddit hoặc YouTube.");
        var host = uri.IdnHost.ToLowerInvariant();
        if (host is not ("fm-base.co.uk" or "www.fm-base.co.uk" or "reddit.com" or "www.reddit.com" or "youtube.com" or "www.youtube.com" or "youtu.be"))
            throw new ArgumentException("Nguồn hỗ trợ: FMBase, Reddit, YouTube.");
        return uri;
    }
    public static IReadOnlyList<TacticReference> Read(string path) => File.Exists(path)
        ? JsonSerializer.Deserialize(File.ReadAllText(path), TacticReferenceJson.Default.TacticReferenceArray) ?? [] : [];
    public static void Save(string path, IEnumerable<TacticReference> entries)
    {
        var items = entries.ToArray();
        foreach (var item in items) { Validate(item.Url); if (string.IsNullOrWhiteSpace(item.Title)) throw new ArgumentException("Nhập tên tài liệu."); }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(items, TacticReferenceJson.Default.TacticReferenceArray));
        File.Move(temporary, path, true);
    }
}
[JsonSerializable(typeof(TacticReference[]))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class TacticReferenceJson : JsonSerializerContext { }
