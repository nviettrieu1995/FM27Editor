using System.Text.Json;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed record MassEditFieldRecipe(string Kind, int Index, int ModeIndex, long Number);

public sealed record MassEditRecipe(
    string Name,
    string Scope,
    IReadOnlyList<MassEditFieldRecipe> Fields,
    bool IsBuiltIn = false,
    bool PlayerPresetAll = false,
    bool PlayerPresetTu = false,
    bool PlayerMatchCaToPa = false,
    bool CoachMatchCaToPa = false,
    bool InjuryClear = false,
    int ContractTypeIndex = 0,
    int ContractStatusIndex = 0,
    int ClauseTypeIndex = 0,
    int ClauseFee = 0,
    bool RemoveClause = false,
    int[]? MoveStates = null)
{
    public override string ToString() => IsBuiltIn ? $"★ {Loc.S(Name)}" : Name;
}

internal static class MassEditRecipeStore
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string DefaultFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "mass-edit-recipes.json");

    public static IReadOnlyList<MassEditRecipe> BuiltIns { get; } =
    [
        new("Matchday Ready", "Player",
        [
            new("PlayerScalar", (int)PlayerField.Condition, 1, 10000),
            new("PlayerScalar", (int)PlayerField.MatchSharpness, 1, 10000),
            new("PlayerScalar", (int)PlayerField.Jadedness, 1, 0),
            new("PlayerScalar", (int)PlayerField.Morale, 1, 20),
        ], IsBuiltIn: true, InjuryClear: true),
        new("Wonderkid Boost", "Player",
        [
            new("PlayerQuality", (int)PlayerQuality.PotentialAbility, 1, 185),
            new("PlayerAttribute", (int)PlayerAttribute.Determination, 1, 18),
            new("PlayerAttribute", (int)PlayerAttribute.NaturalFitness, 1, 18),
            new("PlayerPersonality", (int)PersonalityAttribute.Ambition, 1, 18),
            new("PlayerPersonality", (int)PersonalityAttribute.Professionalism, 1, 18),
        ], IsBuiltIn: true),
        new("Clear Injuries & Max Harmony", "Player", [], IsBuiltIn: true, PlayerPresetAll: true, InjuryClear: true),
        new("Club Boost", "Club",
        [
            new("ClubField", (int)ClubField.Training, 1, 20),
            new("ClubField", (int)ClubField.YouthCoaching, 1, 20),
            new("ClubField", (int)ClubField.YouthFacilities, 1, 20),
            new("ClubField", (int)ClubField.YouthRecruitment, 1, 20),
            new("ClubField", (int)ClubField.Balance, 2, 50_000_000),
        ], IsBuiltIn: true),
    ];

    public static IReadOnlyList<MassEditRecipe> LoadAll(string? path = null)
    {
        var user = LoadUserRecipes(path);
        return BuiltIns.Concat(user).ToArray();
    }

    public static IReadOnlyList<MassEditRecipe> LoadUserRecipes(string? path = null)
    {
        var file = path ?? DefaultFilePath;
        if (!File.Exists(file)) return [];
        try
        {
            var loaded = JsonSerializer.Deserialize<List<MassEditRecipe>>(File.ReadAllText(file), JsonOptions);
            return loaded?
                .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Name) && !r.IsBuiltIn)
                .Select(r => r with { IsBuiltIn = false })
                .ToArray() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void SaveUserRecipes(IEnumerable<MassEditRecipe> recipes, string? path = null)
    {
        var file = path ?? DefaultFilePath;
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var clean = recipes.Where(r => !r.IsBuiltIn).Select(r => r with { IsBuiltIn = false }).ToArray();
        File.WriteAllText(file, JsonSerializer.Serialize(clean, JsonOptions));
    }

    public static IReadOnlyList<MassEditRecipe> Upsert(IReadOnlyList<MassEditRecipe> existingUser, MassEditRecipe recipe)
    {
        if (string.IsNullOrWhiteSpace(recipe.Name))
            throw new ArgumentException("Recipe name cannot be empty.", nameof(recipe));
        string trimmed = recipe.Name.Trim();
        var normalized = recipe with { Name = trimmed, IsBuiltIn = false };
        var list = existingUser.Where(r => !r.IsBuiltIn).ToList();
        int idx = list.FindIndex(r => string.Equals(r.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) list[idx] = normalized;
        else list.Add(normalized);
        return list;
    }

    public static IReadOnlyList<MassEditRecipe> Remove(IReadOnlyList<MassEditRecipe> existingUser, string name)
    {
        string trimmed = name.Trim();
        return existingUser
            .Where(r => !r.IsBuiltIn && !string.Equals(r.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}
