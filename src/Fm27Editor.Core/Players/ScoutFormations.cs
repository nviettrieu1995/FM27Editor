namespace Fm27Editor.Core.Players;

public sealed record ScoutSlot(string Id, PlayerPosition Position, string RoleCode, double X, double Y);
public sealed record ScoutFormation(string Name, IReadOnlyList<ScoutSlot> Slots);
public static class ScoutFormations
{
    public static IReadOnlyList<ScoutFormation> All { get; } =
    [
        Build("3-4-3", [3, 4, 3]), Build("4-3-3", [4, 3, 3]),
        Build("4-2-3-1", [4, 2, 3, 1]), Build("4-4-2", [4, 4, 2]), Build("3-5-2", [3, 5, 2]),
        Build("4-2-4", [4, 2, 4]),
    ];
    /// <summary>Guesses a known formation from a tactic file name ("GYR - BEAST 4231 FM27.fmf" → 4-2-3-1). The .fmf payload is not decoded.</summary>
    public static ScoutFormation? FromFileName(string fileName)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(stem, @"(?<!\d)(\d(?:-?\d){2,3})(?!\d)"))
        {
            var digits = m.Value.Replace("-", "");
            if (digits.Sum(c => c - '0') != 10) continue;
            var name = string.Join("-", digits.ToCharArray());
            if (All.FirstOrDefault(f => f.Name == name) is { } hit) return hit;
        }
        return null;
    }
    static ScoutFormation Build(string name, int[] lines)
    {
        var slots = new List<ScoutSlot> { new("GK", PlayerPosition.Goalkeeper, "GK (D)", .5, .91) };
        for (int line = 0; line < lines.Length; line++)
        {
            int count = lines[line];
            for (int i = 0; i < count; i++)
            {
                bool left = i == 0, right = i == count - 1, wide = count > 2 && (left || right);
                PlayerPosition pos; string role;
                if (line == 0)
                {
                    pos = count == 4 && wide ? (left ? PlayerPosition.DefenderLeft : PlayerPosition.DefenderRight) : PlayerPosition.DefenderCentral;
                    role = count == 4 && wide ? "FB (S)" : "CD (D)";
                }
                else if (line == lines.Length - 1)
                {
                    pos = count >= 3 && wide ? (left ? PlayerPosition.AttackingMidLeft : PlayerPosition.AttackingMidRight) : PlayerPosition.Striker;
                    role = count >= 3 && wide ? "W (A)" : "AF (A)";
                }
                else
                {
                    bool wingback = lines[0] == 3 && wide;
                    pos = wingback ? (left ? PlayerPosition.WingBackLeft : PlayerPosition.WingBackRight)
                        : lines.Length == 4 && line == 2 && wide ? (left ? PlayerPosition.AttackingMidLeft : PlayerPosition.AttackingMidRight)
                        : wide && count >= 4 ? (left ? PlayerPosition.MidfielderLeft : PlayerPosition.MidfielderRight)
                        : lines.Length == 4 && line == 2 ? PlayerPosition.AttackingMidCentral : PlayerPosition.MidfielderCentral;
                    role = wingback ? "WB (S)" : pos == PlayerPosition.AttackingMidCentral ? "AP (S)"
                        : pos is PlayerPosition.AttackingMidLeft or PlayerPosition.AttackingMidRight or PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderRight ? "W (S)" : "CM (S)";
                }
                slots.Add(new($"{line}-{i}", pos, role, (i + 1.0) / (count + 1), .73 - line * (.59 / (lines.Length - 1))));
            }
        }
        return new(name, slots);
    }
    public static RoleDefinition Role(ScoutSlot slot) => RoleScores.All.First(r => r.Code == slot.RoleCode);
}
