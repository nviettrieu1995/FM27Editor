using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// The players the user starred, kept by player ID in <c>favorites.json</c> next to the app and bidirectionally synced
/// with <see cref="ShortlistStore.Shared"/>'s default <c>starred</c> bucket. A star only remembers the player; nothing is written to the game.
/// </summary>
static class FavoriteStore
{
    static readonly object InitGate = new();
    static readonly object SyncGate = new();
    static readonly object Gate = new();
    static HashSet<int>? cache;
    static bool initialized;
    [ThreadStatic] static int reentrancyDepth;

    /// <summary>Raised after a player was starred or unstarred.</summary>
    public static event Action? Changed;

    static string FilePath => Path.Combine(AppContext.BaseDirectory, "favorites.json");

    static HashSet<int> EnsureLoaded()
    {
        if (Volatile.Read(ref initialized) && cache is not null)
            return cache;

        lock (InitGate)
        {
            if (initialized && cache is not null)
                return cache;

            HashSet<int> legacySet;
            try
            {
                legacySet = File.Exists(FilePath)
                    ? [.. JsonSerializer.Deserialize<int[]>(File.ReadAllText(FilePath)) ?? []]
                    : [];
            }
            catch (Exception)
            {
                legacySet = [];
            }

            lock (SyncGate)
            {
                reentrancyDepth++;
                try
                {
                    var defaultBucket = ShortlistStore.Shared.GetDefaultBucket();
                    var starredIds = defaultBucket.Entries.Select(e => e.PlayerId).ToHashSet();

                    var missingInShortlist = legacySet.Where(id => !starredIds.Contains(id)).ToArray();
                    if (missingInShortlist.Length > 0)
                        ShortlistStore.Shared.ImportIds(defaultBucket.Id, missingInShortlist);

                    bool addedFromShortlist = false;
                    foreach (int id in starredIds)
                    {
                        if (legacySet.Add(id))
                            addedFromShortlist = true;
                    }

                    lock (Gate)
                    {
                        cache = legacySet;
                        if (addedFromShortlist)
                            WriteFileLocked(cache);
                    }

                    ShortlistStore.Shared.Changed += OnShortlistChanged;
                    Volatile.Write(ref initialized, true);
                    return cache;
                }
                finally
                {
                    reentrancyDepth--;
                }
            }
        }
    }

    static void OnShortlistChanged()
    {
        if (reentrancyDepth > 0) return;
        bool changed = false;
        lock (SyncGate)
        {
            var set = cache;
            if (set is null) return;

            var starredIds = ShortlistStore.Shared.GetDefaultBucket().Entries.Select(e => e.PlayerId).ToHashSet();
            lock (Gate)
            {
                if (!set.SetEquals(starredIds))
                {
                    set.Clear();
                    foreach (int id in starredIds)
                        set.Add(id);
                    WriteFileLocked(set);
                    changed = true;
                }
            }
        }
        if (changed)
            Changed?.Invoke();
    }

    static void WriteFileLocked(HashSet<int> set)
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(set.Order().ToArray())); }
        catch (Exception) { }
    }

    public static int Count
    {
        get
        {
            var set = EnsureLoaded();
            lock (Gate) return set.Count;
        }
    }

    public static bool Contains(int? playerId)
    {
        if (playerId is not { } id) return false;
        var set = EnsureLoaded();
        lock (Gate) return set.Contains(id);
    }

    public static void Set(int playerId, bool on)
    {
        var set = EnsureLoaded();
        bool changed;
        lock (SyncGate)
        {
            lock (Gate)
            {
                changed = on ? set.Add(playerId) : set.Remove(playerId);
                if (changed)
                    WriteFileLocked(set);
            }
            if (!changed) return;

            reentrancyDepth++;
            try
            {
                var defaultId = ShortlistStore.Shared.GetDefaultBucket().Id;
                if (on)
                    ShortlistStore.Shared.AddPlayer(defaultId, playerId);
                else
                    ShortlistStore.Shared.RemovePlayer(defaultId, playerId);
            }
            finally
            {
                reentrancyDepth--;
            }
        }
        Changed?.Invoke();
    }

    public static void SetMany(IEnumerable<int> playerIds, bool on)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        var ids = playerIds as IReadOnlyCollection<int> ?? playerIds.ToArray();
        if (ids.Count == 0) return;

        var set = EnsureLoaded();
        bool changed = false;
        lock (SyncGate)
        {
            lock (Gate)
            {
                foreach (int id in ids)
                {
                    if (on ? set.Add(id) : set.Remove(id))
                        changed = true;
                }
                if (changed)
                    WriteFileLocked(set);
            }
            if (!changed) return;

            reentrancyDepth++;
            try
            {
                var defaultId = ShortlistStore.Shared.GetDefaultBucket().Id;
                if (on)
                    ShortlistStore.Shared.ImportIds(defaultId, ids);
                else
                    ShortlistStore.Shared.RemovePlayers(defaultId, ids);
            }
            finally
            {
                reentrancyDepth--;
            }
        }
        Changed?.Invoke();
    }
}

/// <summary>A star toggle: filled when the player is a favourite. It uses the accent colour when on and a grey outline-less shape when off.</summary>
sealed class FavoriteStar : ToggleButton
{
    const string StarPath = "M12,17.27L18.18,21L16.54,13.97L22,9.24L14.81,8.63L12,2L9.19,8.63L2,9.24L7.46,13.97L5.82,21L12,17.27Z";
    readonly PathIcon icon = new() { Width = 14, Height = 14, Data = Geometry.Parse(StarPath) };
    readonly int? playerId;
    readonly Action onStoreChanged;
    bool syncing;
    bool subscribed;

    protected override Type StyleKeyOverride => typeof(ToggleButton);

    public FavoriteStar(int? playerId)
    {
        this.playerId = playerId;
        Width = 30; MinWidth = 30; Height = 26; MinHeight = 26; Padding = new Thickness(0);
        Content = icon;
        IsEnabled = playerId is not null;
        IsChecked = FavoriteStore.Contains(playerId);
        ToolTip.SetTip(this, Loc.S("Favourite"));
        Paint();

        IsCheckedChanged += (_, _) =>
        {
            Paint();
            if (!syncing && playerId is { } id)
                FavoriteStore.Set(id, IsChecked == true);
        };

        onStoreChanged = () => Dispatcher.UIThread.Post(() =>
        {
            if (subscribed) SyncFromStore();
        });
        Subscribe();
        AttachedToVisualTree += (_, _) =>
        {
            Subscribe();
            SyncFromStore();
        };
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        FavoriteStore.Changed += onStoreChanged;
        ShortlistStore.Shared.Changed += onStoreChanged;
    }

    void Unsubscribe()
    {
        if (!subscribed) return;
        subscribed = false;
        FavoriteStore.Changed -= onStoreChanged;
        ShortlistStore.Shared.Changed -= onStoreChanged;
    }

    void SyncFromStore()
    {
        bool shouldCheck = FavoriteStore.Contains(playerId);
        if (IsChecked != shouldCheck)
        {
            syncing = true;
            try { IsChecked = shouldCheck; }
            finally { syncing = false; }
        }
        Paint();
    }

    void Paint() => icon.Foreground = UiKit.Brush(IsChecked == true ? "#A78BFA" : "#64748B");
}
