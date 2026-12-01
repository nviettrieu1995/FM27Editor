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

    void EnsureSquadBuilderModule()
    {
        if (squadBuilderModule.Content is not null && ReferenceEquals(rows, squadBuilderRows) && ReferenceEquals(backend.Data, squadBuilderLoadedData)) return;
        var data = ScoutPlayers();
        squadBuilderRows = rows; squadBuilderLoadedData = backend.Data;
        squadBuilderModule.Content = data.Count == 0
            ? new Border { Padding = new Thickness(20), Child = ScoutText("Tải dữ liệu Game để dùng Squad Builder. Scout sẽ tìm trong toàn bộ dữ liệu save.") }
            : new ScrollViewer { Content = SquadBuilderPanel(null), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }
}
