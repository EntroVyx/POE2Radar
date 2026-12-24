using System.Reflection;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Atlas;

/// <summary>What the user wants done with one hideout reward.</summary>
public sealed class HideoutRewardRule
{
    public bool Star { get; set; }
    public bool Hide { get; set; }
    /// <summary>Smaller stacks are left out; 0 = any amount.</summary>
    public int MinCount { get; set; }
}

public enum RewardVerdict { Hidden, Shown, Starred }

/// <summary>Which player hideouts are worth showing. The idea of a reward table comes from Polatto's POE2Radar fork (MIT).</summary>
public static class HideoutRewards
{
    public sealed record Known(string Name, int Min, int Max);

    /// <summary>Every reward in the game's hideout reward table (PoE2 1.0), with the smallest and largest stack.</summary>
    public static IReadOnlyList<Known> Catalog { get; } = Load();

    /// <param name="value">Value of the whole stack in exalts, or null without a known price.</param>
    public static RewardVerdict Judge(string? reward, IReadOnlyDictionary<string, HideoutRewardRule> rules, double minValue, double? value)
    {
        if (string.IsNullOrEmpty(reward)) return RewardVerdict.Shown;                      // unread: never hide what we don't know
        var (count, name) = AtlasTarget.ParseReward(reward);
        if (rules.TryGetValue(name, out var rule))
        {
            if (rule.Hide || count < rule.MinCount) return RewardVerdict.Hidden;
            if (rule.Star) return RewardVerdict.Starred;
        }
        return value < minValue ? RewardVerdict.Hidden : RewardVerdict.Shown;             // no price: shown
    }

    private static IReadOnlyList<Known> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("POE2Radar.Overlay.Atlas.hideout_rewards.txt");
        if (stream == null) return Array.Empty<Known>();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('|')).Where(p => p.Length == 3)
            .Select(p => new Known(p[0], int.Parse(p[1]), int.Parse(p[2]))).ToArray();
    }
}
