using System.Text.Json;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Atlas;

/// <summary>
/// Player hideouts seen on the Atlas that still hold their reward. The game only keeps the regions around the view loaded, so
/// without this a hideout is forgotten as soon as the player looks elsewhere. Only the grid position is needed to find it again
/// (<see cref="AtlasPlane"/>). One list per league and character, kept in config/hideout_memory.json. The idea comes from
/// usharma5uiuc's POE2Radar fork (MIT); this implementation is our own.
/// </summary>
public sealed class HideoutMemory
{
    public sealed record Entry(int GridX, int GridY, string Map, string Reward);

    private static readonly TimeSpan Doubt = TimeSpan.FromSeconds(5);     // a node can load before its hideout data does
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<string, List<Entry>> _all = new(StringComparer.Ordinal);
    private readonly Dictionary<(int, int), Entry> _known = new();
    private readonly Dictionary<(int, int), DateTime> _doubted = new();
    private string _key = "";
    private bool _dirty;
    private DateTime _savedAt = DateTime.MinValue;

    /// <summary>Changes whenever the remembered set does.</summary>
    public int Version { get; private set; }

    public HideoutMemory(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, List<Entry>>>(File.ReadAllText(path)) is { } saved)
                foreach (var (key, list) in saved) _all[key] = list;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { Console.Error.WriteLine($"Hideout memory not loaded: {ex.Message}"); }
    }

    /// <summary>Every character has an Atlas of its own.</summary>
    public void Select(string? league, string? character)
    {
        if (string.IsNullOrWhiteSpace(league) || string.IsNullOrWhiteSpace(character)) return;
        var key = league.Trim() + "|" + character.Trim();
        lock (_gate)
        {
            if (key == _key) return;
            if (_dirty) Save();
            _key = key;
            _known.Clear(); _doubted.Clear();
            if (_all.TryGetValue(key, out var list)) foreach (var e in list) _known[(e.GridX, e.GridY)] = e;
            Version++;
        }
    }

    /// <summary>Learn from the loaded nodes: remember open hideouts, forget collected ones.</summary>
    public void Update(IReadOnlyList<Poe2Atlas.AtlasNodeLive> nodes, DateTime now)
    {
        lock (_gate)
        {
            if (_key.Length == 0) return;
            foreach (var n in nodes)
            {
                if (n.MapCode.Length == 0) continue;     // not resolved yet
                var known = _known.GetValueOrDefault(n.Grid);
                if (n.Kind == Poe2Atlas.PlayerHideoutKind && !n.Completed)
                {
                    _doubted.Remove(n.Grid);
                    var reward = string.IsNullOrEmpty(n.HideoutReward) ? known?.Reward ?? "" : n.HideoutReward;
                    var entry = new Entry(n.GridX, n.GridY, n.MapName, reward);
                    if (entry == known) continue;
                    _known[n.Grid] = entry;
                    Changed();
                }
                else if (known != null)
                {
                    if (!n.Completed)
                    {
                        if (!_doubted.TryGetValue(n.Grid, out var since)) { _doubted[n.Grid] = now; continue; }
                        if (now - since < Doubt) continue;
                    }
                    _doubted.Remove(n.Grid);
                    _known.Remove(n.Grid);
                    Changed();
                }
            }
            SaveIfDue(now);
        }
    }

    /// <summary>Write pending changes, at most every few seconds. Also called while the Atlas is closed, so nothing stays unsaved.</summary>
    public void SaveIfDue(DateTime now)
    {
        lock (_gate) if (_dirty && now - _savedAt >= SaveEvery) { _savedAt = now; Save(); }
    }

    public IReadOnlyList<Entry> All() { lock (_gate) return _known.Values.ToArray(); }

    /// <summary>Forget the hideouts of the current character.</summary>
    public void Clear()
    {
        lock (_gate) { _known.Clear(); _doubted.Clear(); Changed(); Save(); }
    }

    private void Changed() { Version++; _dirty = true; }
    private void Store() { if (_key.Length > 0) _all[_key] = _known.Values.ToList(); }

    private void Save()
    {
        Store();
        try
        {
            if (Path.GetDirectoryName(_path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_all));
            File.Move(_path + ".tmp", _path, overwrite: true);    // never leaves a half-written file
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"Hideout memory not saved: {ex.Message}"); }
    }
}
