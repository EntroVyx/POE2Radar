namespace POE2Radar.Overlay.Atlas;

using Grid = (int X, int Y);

/// <summary>
/// Which islands of the Uncharted Waters to go for, and through which maps. Finishing a map opens every map next to it,
/// so the way may fork: what counts is how many maps have to be run in total, not one line from start to end.
/// Taken from shanhq96's POE2Radar fork (MIT).
/// </summary>
public static class SeaRoute
{
    /// <param name="Path">The maps to run for this island, starting from where the way forks off (already run or planned before).</param>
    /// <param name="Maps">Maps to run up to and including this island, counted from the start of the plan.</param>
    public sealed record Stop(Grid Island, IReadOnlyList<Grid> Path, int Maps);

    public static int Points(SeaIslands.Worth w) => w switch
    {
        SeaIslands.Worth.Good or SeaIslands.Worth.Special => 3,
        SeaIslands.Worth.Fair or SeaIslands.Worth.Boss => 2,
        SeaIslands.Worth.Unrated => 1,
        _ => 0,
    };

    /// <summary>The islands worth the most points within <paramref name="budget"/> maps, in the order to run them.</summary>
    /// <param name="done">Finished maps: they cost nothing, but lead nowhere new.</param>
    /// <param name="open">Maps that can be run right now.</param>
    public static IReadOnlyList<Stop> Plan(IReadOnlyDictionary<Grid, List<Grid>> graph, IReadOnlySet<Grid> done, IReadOnlySet<Grid> open,
        IReadOnlyDictionary<Grid, int> points, int budget)
    {
        List<Stop> best = new(); var (bestPoints, bestMaps) = (0, 0);
        // The best ratio first is not always the best plan, so try every island as the first one.
        foreach (var first in Reach(graph, done, open, points, new HashSet<Grid>()).Where(r => r.Value.Cost <= budget && points.GetValueOrDefault(r.Key) > 0).Select(r => r.Key).Order())
        {
            var taken = new HashSet<Grid>(); var stops = new List<Stop>(); var total = 0;
            Grid? next = first;
            while (next is { } goal)
            {
                var reach = Reach(graph, done, open, points, taken);
                var path = new List<Grid>();
                for (Grid? at = goal; at is { } g; at = reach[g].From) path.Insert(0, g);
                var from = 0;
                for (var i = 0; i < path.Count; i++)
                {
                    if (!taken.Add(path[i]) || points.GetValueOrDefault(path[i]) is not (> 0 and var p)) continue;
                    total += p;
                    stops.Add(new Stop(path[i], path.GetRange(from, i - from + 1), taken.Count));   // also an island passed on the way
                    from = i;
                }
                next = null; var ratio = 0.0; var cost = 0;
                foreach (var (g, r) in Reach(graph, done, open, points, taken).OrderBy(r => r.Key))
                {
                    if (taken.Contains(g) || points.GetValueOrDefault(g) <= 0 || taken.Count + r.Cost > budget) continue;
                    var q = (double)r.Points / r.Cost;
                    if (q > ratio || q == ratio && r.Cost < cost) (next, ratio, cost) = (g, q, r.Cost);
                }
            }
            if (total > bestPoints || total == bestPoints && taken.Count < bestMaps) (best, bestPoints, bestMaps) = (stops, total, taken.Count);
        }
        // Start each line at a finished map next to it, so also an island that is open right now has one.
        return best.Select(s => open.Contains(s.Path[0]) && graph.TryGetValue(s.Path[0], out var near) && near.Where(done.Contains).Order().ToArray() is { Length: > 0 } from
            ? s with { Path = s.Path.Prepend(from[0]).ToArray() } : s).ToArray();
    }

    /// <summary>Fewest maps to every map from the open and the planned ones; among equals the way with more points.</summary>
    private static Dictionary<Grid, (int Cost, int Points, Grid? From)> Reach(IReadOnlyDictionary<Grid, List<Grid>> graph, IReadOnlySet<Grid> done, IReadOnlySet<Grid> open,
        IReadOnlyDictionary<Grid, int> points, HashSet<Grid> taken)
    {
        var found = new Dictionary<Grid, (int Cost, int Points, Grid? From)>();
        var settled = new HashSet<Grid>();
        var queue = new PriorityQueue<Grid, (int, int)>();
        void Offer(Grid g, int cost, int pts, Grid? from)
        {
            if (found.TryGetValue(g, out var old) && (old.Cost, -old.Points).CompareTo((cost, -pts)) <= 0) return;
            found[g] = (cost, pts, from); queue.Enqueue(g, (cost, -pts));
        }
        foreach (var g in taken) Offer(g, 0, 0, null);
        foreach (var g in open) if (!taken.Contains(g) && !done.Contains(g)) Offer(g, 1, points.GetValueOrDefault(g), null);
        while (queue.TryDequeue(out var g, out _))
        {
            if (!settled.Add(g) || !graph.TryGetValue(g, out var near)) continue;
            var (cost, pts, _) = found[g];
            foreach (var n in near)
                if (!settled.Contains(n) && !done.Contains(n) && !taken.Contains(n)) Offer(n, cost + 1, pts + points.GetValueOrDefault(n), g);
        }
        return found;
    }
}
