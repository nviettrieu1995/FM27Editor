using System.Globalization;
using System.Text.RegularExpressions;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Shortcuts typed in the player search box: position codes (st, dc, amc…), u21, and ranges on ca/pa/age
/// (ca&gt;150, pa&gt;=170, tuổi&lt;23, ca150-170). Anything else stays text, matched word by word on name, ID, club and nationality.
/// </summary>
internal sealed record PlayerQuery(string Text, int? MinAge, int? MaxAge, int? MinCa, int? MaxCa, int? MinPa, int? MaxPa, IReadOnlyList<PlayerPosition> Positions)
{
    static readonly Dictionary<string, PlayerPosition[]> PositionCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gk"] = [PlayerPosition.Goalkeeper], ["tm"] = [PlayerPosition.Goalkeeper],
        ["dl"] = [PlayerPosition.DefenderLeft], ["lb"] = [PlayerPosition.DefenderLeft],
        ["dc"] = [PlayerPosition.DefenderCentral], ["cb"] = [PlayerPosition.DefenderCentral],
        ["dr"] = [PlayerPosition.DefenderRight], ["rb"] = [PlayerPosition.DefenderRight],
        ["wbl"] = [PlayerPosition.WingBackLeft], ["lwb"] = [PlayerPosition.WingBackLeft],
        ["wbr"] = [PlayerPosition.WingBackRight], ["rwb"] = [PlayerPosition.WingBackRight],
        ["dm"] = [PlayerPosition.DefensiveMidfielder], ["cdm"] = [PlayerPosition.DefensiveMidfielder],
        ["ml"] = [PlayerPosition.MidfielderLeft], ["lm"] = [PlayerPosition.MidfielderLeft],
        ["mc"] = [PlayerPosition.MidfielderCentral], ["cm"] = [PlayerPosition.MidfielderCentral],
        ["mr"] = [PlayerPosition.MidfielderRight], ["rm"] = [PlayerPosition.MidfielderRight],
        ["aml"] = [PlayerPosition.AttackingMidLeft], ["lw"] = [PlayerPosition.AttackingMidLeft],
        ["amc"] = [PlayerPosition.AttackingMidCentral], ["cam"] = [PlayerPosition.AttackingMidCentral],
        ["amr"] = [PlayerPosition.AttackingMidRight], ["rw"] = [PlayerPosition.AttackingMidRight],
        ["st"] = [PlayerPosition.Striker], ["cf"] = [PlayerPosition.Striker],
        ["fb"] = [PlayerPosition.DefenderLeft, PlayerPosition.DefenderRight],
    };
    static readonly Regex Range = new(@"^(ca|pa|age|tuoi|tuổi)(>=|<=|>|<|=)?(\d{1,3})(?:-(\d{1,3}))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Under = new(@"^u(\d{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public bool HasShortcuts => MinAge is not null || MaxAge is not null || MinCa is not null || MaxCa is not null || MinPa is not null || MaxPa is not null || Positions.Count > 0;

    public static PlayerQuery Parse(string? input)
    {
        int? minAge = null, maxAge = null, minCa = null, maxCa = null, minPa = null, maxPa = null;
        var positions = new List<PlayerPosition>();
        var text = new List<string>();
        foreach (string token in (input ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (PositionCodes.TryGetValue(token, out var codes)) { positions.AddRange(codes.Except(positions)); continue; }
            if (Under.Match(token) is { Success: true } under) { maxAge = int.Parse(under.Groups[1].Value, CultureInfo.InvariantCulture); continue; }
            if (Range.Match(token) is { Success: true } m)
            {
                int value = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                int? upper = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : null;
                (int? lo, int? hi) bounds = upper is { } u ? (Math.Min(value, u), Math.Max(value, u)) : m.Groups[2].Value switch
                {
                    ">" => (value + 1, null), ">=" => (value, null), "<" => (null, value - 1), "<=" => (null, value), _ => (value, value),
                };
                var (lo, hi) = bounds;
                switch (m.Groups[1].Value.ToLowerInvariant())
                {
                    case "ca": minCa = lo ?? minCa; maxCa = hi ?? maxCa; break;
                    case "pa": minPa = lo ?? minPa; maxPa = hi ?? maxPa; break;
                    default: minAge = lo ?? minAge; maxAge = hi ?? maxAge; break;
                }
                continue;
            }
            text.Add(token);
        }
        return new(string.Join(' ', text), minAge, maxAge, minCa, maxCa, minPa, maxPa, positions);
    }

    /// <summary>The tighter of two optional lower bounds, and of two optional upper bounds.</summary>
    public static int? Lower(int? a, int? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
    public static int? Upper(int? a, int? b) => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);
}
