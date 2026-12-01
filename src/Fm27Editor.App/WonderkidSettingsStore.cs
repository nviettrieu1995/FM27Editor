using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

internal static class WonderkidSettingsStore
{
    static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "wonderkid-ranges.txt");
    public static Dictionary<BuffLevel, AbilityBand> Load()
    {
        var result = WonderkidSettings.Defaults.Bands.ToDictionary(p => p.Key, p => p.Value);
        try
        {
            if (!File.Exists(PathName)) return result;
            foreach (var line in File.ReadAllLines(PathName))
            {
                var parts = line.Split('|');
                if (parts.Length != 3 || !Enum.TryParse<BuffLevel>(parts[0], out var level) || !Enum.IsDefined(level)
                    || !int.TryParse(parts[1], out int lo) || !int.TryParse(parts[2], out int hi)) continue;
                var band = new AbilityBand(lo, hi);
                try { band.Validate(); result[level] = band; } catch (ArgumentOutOfRangeException) { }
            }
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
        return result;
    }
    public static void Save(IReadOnlyDictionary<BuffLevel, AbilityBand> bands)
    {
        foreach (var b in bands.Values) b.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllLines(PathName + ".tmp", bands.Select(p => $"{p.Key}|{p.Value.Minimum}|{p.Value.Maximum}"));
        File.Move(PathName + ".tmp", PathName, true);
    }
}
