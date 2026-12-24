using System.Text.Json;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Atlas;

namespace POE2Radar.Overlay;

// Atlas additions of this fork: remembered hideouts, reward choices and the islands of the Uncharted Waters.
public sealed partial class RadarApp
{
    private const string StarColor = "#ffe14d";
    private readonly HideoutMemory _hideouts = new(Path.Combine(ConfigDir, "hideout_memory.json"));
    private IReadOnlyList<SeaRoute.Stop> _seaPlan = Array.Empty<SeaRoute.Stop>();
    private (int State, int Graph, int Islands, int Maps) _seaPlanFor;

    private RewardVerdict JudgeReward(string? reward)
    {
        double? value = null;
        if (!string.IsNullOrEmpty(reward) && AtlasTarget.ParseReward(reward) is var (count, name) && _priceBook.TryByName(name) is { } price)
            value = price.Exalted * count;
        return HideoutRewards.Judge(reward, _settings.AtlasRewardRules, _settings.AtlasRewardMinEx, value);
    }

    /// <summary>The nodes around the view give the projection of the whole Atlas.</summary>
    private AtlasPlane? FitAtlasPlane(IReadOnlyList<Poe2Atlas.AtlasNodeLive> nodes, float pscale)
    {
        const float pad = 1500f;
        float right = _window.Width / pscale + pad, bottom = _window.Height / pscale + pad;
        return AtlasPlane.Fit(nodes.Where(n => n.X > -pad && n.X < right && n.Y > -pad && n.Y < bottom)
            .Select(n => new AtlasPlane.Sample(n.GridX, n.GridY, n.X, n.Y)).ToArray(), tolerance: 80f);
    }

    /// <summary>A map behind the horizon reports a mirrored position, so its arrow would point the wrong way. Pin it to the
    /// correct side instead of following the live position.</summary>
    private static AtlasMark FixDirection(AtlasMark mark, (int X, int Y) grid, AtlasPlane? plane, float centerX, float centerY)
    {
        if (plane == null) return mark;
        var (x, y) = plane.Project(grid.X, grid.Y, centerX, centerY, out var behind);
        return behind ? mark with { X = x, Y = y, Element = 0 } : mark;
    }

    /// <summary>Hideouts seen earlier whose region is not loaded now. No route can lead there, so they get an arrow.</summary>
    private void AddRememberedHideouts(List<AtlasMark> marks, List<(int, int)> grids, IReadOnlySet<(int, int)> loaded, AtlasPlane? plane,
        float centerX, float centerY, params IReadOnlySet<string>[] rules)
    {
        if (plane == null || !_settings.AtlasRememberHideouts) return;
        foreach (var e in _hideouts.All())
        {
            var grid = (e.GridX, e.GridY);
            if (loaded.Contains(grid)) continue;
            var verdict = JudgeReward(e.Reward);
            var wanted = rules.Any(r => r.Contains(Poe2Atlas.PlayerHideoutKind) || r.Contains(AtlasTarget.ParseReward(e.Reward).Name));
            if (verdict == RewardVerdict.Hidden || verdict != RewardVerdict.Starred && !wanted) continue;
            var (x, y) = plane.Project(e.GridX, e.GridY, centerX, centerY, out _);
            var label = (e.Reward.Length > 0 ? HideoutRewardLabel(e.Reward) : e.Map) + " · seen earlier";
            var color = verdict == RewardVerdict.Starred ? StarColor : HideoutColor();
            marks.Add(new AtlasMark(x, y, true, false, false, false, 0, 0, verdict == RewardVerdict.Starred ? "★ " + label : label, color, true,
                Class: AtlasTargetClass.PlayerHideout));
            grids.Add(grid);
        }
    }

    private string? HideoutColor() => AtlasTarget.ResolveColor(AtlasTargetClass.PlayerHideout,
        _settings.AtlasHighlightColors.GetValueOrDefault(Poe2Atlas.PlayerHideoutKind));

    /// <summary>The best islands within the wanted number of maps; worked out again only when the Atlas changed.</summary>
    private IReadOnlyList<SeaRoute.Stop> SeaPlan(IReadOnlyList<Poe2Atlas.AtlasNodeLive> nodes, int state)
    {
        var budget = _settings.AtlasIslandHints ? _settings.AtlasSeaRouteMaps : 0;
        if (budget <= 0) return Array.Empty<SeaRoute.Stop>();
        var points = new Dictionary<(int X, int Y), int>();
        foreach (var n in nodes)
            if (!n.Completed && SeaIslands.Of(n.MapCode) is { } island && SeaRoute.Points(island.Worth) is > 0 and var p) points[n.Grid] = p;
        var key = (state, _atlas.GraphNodeCount, points.Count, budget);
        if (key == _seaPlanFor) return _seaPlan;
        _seaPlanFor = key;
        return _seaPlan = points.Count == 0 ? Array.Empty<SeaRoute.Stop>()
            : SeaRoute.Plan(_atlas.Graph(), nodes.Where(n => n.Completed).Select(n => n.Grid).ToHashSet(),
                nodes.Where(n => n.Accessible && !n.Completed).Select(n => n.Grid).ToHashSet(), points, budget);
    }

    private object HideoutRewardsJson()
    {
        var here = _hideouts.All();
        var counts = here.GroupBy(e => AtlasTarget.ParseReward(e.Reward).Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var rules = _settings.AtlasRewardRules;
        return new
        {
            minEx = _settings.AtlasRewardMinEx,
            hideouts = here.Select(e => new { map = e.Map, reward = e.Reward.Length > 0 ? HideoutRewardLabel(e.Reward) : "?", verdict = JudgeReward(e.Reward).ToString() }),
            rewards = HideoutRewards.Catalog.Select(k =>
            {
                var rule = rules.GetValueOrDefault(k.Name);
                return new
                {
                    name = k.Name, min = k.Min, max = k.Max, ex = _priceBook.TryByName(k.Name)?.Exalted, here = counts.GetValueOrDefault(k.Name),
                    star = rule?.Star ?? false, hide = rule?.Hide ?? false, minCount = rule?.MinCount ?? 0,
                };
            }),
        };
    }

    /// <summary>{"minEx":5}, {"name":"Chaos Orb","star":true,"hide":false,"minCount":3}, {"reset":true} or {"forget":true}.</summary>
    private void EditHideoutRewards(JsonElement body)
    {
        if (body.TryGetProperty("minEx", out var min) && min.TryGetDouble(out var ex) && double.IsFinite(ex)) _settings.AtlasRewardMinEx = Math.Max(0, ex);
        if (body.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 and < 120 } name)
        {
            bool On(string key) => body.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
            var rule = new HideoutRewardRule { Star = On("star"), Hide = On("hide"),
                MinCount = body.TryGetProperty("minCount", out var c) && c.TryGetInt32(out var count) ? Math.Clamp(count, 0, 10000) : 0 };
            // The world thread reads the rules without a lock, so replace the whole set.
            var rules = new Dictionary<string, HideoutRewardRule>(_settings.AtlasRewardRules, StringComparer.OrdinalIgnoreCase);
            if (rule is { Star: false, Hide: false, MinCount: 0 }) rules.Remove(name); else rules[name] = rule;
            _settings.AtlasRewardRules = rules;
        }
        if (body.TryGetProperty("reset", out var reset) && reset.ValueKind == JsonValueKind.True) { _settings.AtlasRewardRules = new(StringComparer.OrdinalIgnoreCase); _settings.AtlasRewardMinEx = 0; }
        if (body.TryGetProperty("forget", out var forget) && forget.ValueKind == JsonValueKind.True) _hideouts.Clear();
        _settings.Save();
        Interlocked.Increment(ref _atlasRulesVersion);
    }
}
