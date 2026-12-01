using Avalonia;
using Avalonia.Controls;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    readonly ContentControl squadBuilderModule = new();
    IReadOnlyList<object>? squadBuilderRows;
    LoadedGameData? squadBuilderLoadedData;

    IReadOnlyList<PlayerRecord> ScoutPlayers()
    {
        var current = rows.OfType<PlayerRecord>().ToArray();
        return current.Length > 0 ? current : backend.Data?.Players ?? [];
    }

    /// <summary>A lineup handed over from Tactics Rating: club, formation, style and slot assignments.</summary>
    internal sealed record SquadPreset(PlayerRecord Club, string Formation, TacticalStyle Style, IReadOnlyDictionary<string, (PlayerRecord Player, RoleDefinition Role)> Assignments);
    SquadPreset? pendingSquadPreset;

    void OpenInSquadBuilder(SquadPreset preset)
    {
        pendingSquadPreset = preset;
        squadBuilderModule.Content = null;
        ShowModule("Squad Builder");
    }

    void EnsureSquadBuilderModule()
    {
        if (squadBuilderModule.Content is not null && ReferenceEquals(rows, squadBuilderRows) && ReferenceEquals(backend.Data, squadBuilderLoadedData)) return;
        var data = ScoutPlayers();
        squadBuilderRows = rows; squadBuilderLoadedData = backend.Data;
        squadBuilderModule.Content = data.Count == 0
            ? new Border { Padding = new Thickness(20), Child = ScoutText(Loc.T("Load game data to use Squad Builder. Scouting searches the whole save.", "Tải dữ liệu Game để dùng Squad Builder. Tìm người sẽ quét toàn bộ save.")) }
            : new ScrollViewer { Content = SquadBuilderPanel(null), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }
}
