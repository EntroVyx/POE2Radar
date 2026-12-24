namespace POE2Radar.Core.Game;

/// <summary>What an Atlas destination is, in ascending order of importance. Drives how strongly its route
/// and marker are drawn, and which one stays on top where routes meet.</summary>
public enum AtlasTargetClass { Other, Unique, Island, Tower, Boss, Castle, Citadel, PlayerHideout }

public static class AtlasTarget
{
    public static AtlasTargetClass Classify(string? kind, IReadOnlyList<string>? tags, string? mapType)
    {
        bool Tagged(string tag) => tags?.Contains(tag, StringComparer.OrdinalIgnoreCase) == true;
        return kind switch
        {
            Poe2Atlas.PlayerHideoutKind => AtlasTargetClass.PlayerHideout,
            "Citadel" => AtlasTargetClass.Citadel,
            "Castle" => AtlasTargetClass.Castle,
            "Boss" => AtlasTargetClass.Boss,
            _ when Tagged("Deadly Map Boss") => AtlasTargetClass.Boss,
            "Tower" => AtlasTargetClass.Tower,
            _ when Tagged("Precursor Tower") => AtlasTargetClass.Tower,
            "Unique" => AtlasTargetClass.Unique,
            _ when Tagged("Unique Map") || string.Equals(mapType, "unique", StringComparison.OrdinalIgnoreCase)
                => AtlasTargetClass.Unique,
            _ => AtlasTargetClass.Other,
        };
    }

    /// <summary>The colour every destination of a class shares, or null to keep the matched rule's colour.</summary>
    public static string? Color(AtlasTargetClass target) => target switch
    {
        AtlasTargetClass.PlayerHideout => "#ff4fb8",
        AtlasTargetClass.Citadel => "#e0b341",
        AtlasTargetClass.Castle => "#ef8752",
        AtlasTargetClass.Boss => "#e0533a",
        AtlasTargetClass.Tower => "#2fd6c3",
        AtlasTargetClass.Unique => "#c678dd",
        _ => null,
    };

    /// <summary>The colour to draw a destination with: its class colour, unless the user chose one. Rules saved
    /// by earlier versions hold stock colours (several nearly identical), which do not count as a choice.</summary>
    public static string? ResolveColor(AtlasTargetClass target, string? ruleColor) =>
        Color(target) is { } shared && (string.IsNullOrEmpty(ruleColor) || StockColors.Contains(ruleColor)) ? shared : ruleColor;

    private static readonly HashSet<string> StockColors = new(StringComparer.OrdinalIgnoreCase)
        { "#3ca0ff", "#ffd24d", "#2fb6a8", "#d98a2b", "#c678dd", "#e0b341", "#ef8752", "#e0533a" };

    /// <summary>Split a hideout reward ("3x Chaos Orb") into its stack size and item name.</summary>
    public static (int Count, string Name) ParseReward(string reward)
    {
        var text = reward.Trim();
        var digits = 0;
        while (digits < text.Length && (char.IsAsciiDigit(text[digits]) || digits > 0 && text[digits] == ',')) digits++;   // "10,000x"
        return digits > 0 && digits < text.Length && text[digits] is 'x' or 'X' &&
               int.TryParse(text.AsSpan(0, digits), System.Globalization.NumberStyles.AllowThousands,
                   System.Globalization.CultureInfo.InvariantCulture, out var count) && count > 0
            ? (count, text[(digits + 1)..].Trim()) : (1, text);
    }
}
