namespace Fm27Editor.App;

internal static class WorkspaceNavigation
{
    internal sealed record Group(string Title, string[] Modules);
    public static readonly Group[] Groups = [
        new("Players", ["Players"]),
        new("Clubs", ["Clubs", "Staff", "Injuries"]),
        new("Nations", ["Nations", "Stadiums", "Cities"]),
        new("Competitions", ["Competitions", "Awards", "Referees", "Injuries"]),
        new("Squad Builder", ["Squad Builder"]),
        new("Tactics Rating", ["Tactics Rating"]),
    ];
}
