namespace POE2Radar.Overlay.Atlas;

/// <summary>
/// What each island of the Uncharted Waters is worth. The game only hints at them ("Endless cliffs…") when a boat is
/// hovered, three at a time; the world map itself already knows the area of every island. Which rumour means which
/// island comes from the game data; how good it is comes from the players' island list. Taken from shanhq96's POE2Radar fork (MIT).
/// </summary>
public static class SeaIslands
{
    public enum Worth { Good, Fair, Poor, Special, Boss, Unrated }
    public sealed record Island(Worth Worth, string Note = "");

    private static readonly Dictionary<string, Island> Known = new(StringComparer.Ordinal)
    {
        ["ExpeditionLogBook_Peninsula"] = new(Worth.Good, "15% rarity totems"),
        ["ExpeditionLogBook_Wastes"] = new(Worth.Good, "20% rarity sulphite"),
        ["ExpeditionLogBook_Tundra"] = new(Worth.Good, "Vaal relics"),
        ["ExpeditionLogBook_Prairie"] = new(Worth.Good, "Wisps"),
        ["ExpeditionLogBook_Basin"] = new(Worth.Good),
        ["ExpeditionLogBook_Digsite"] = new(Worth.Fair, "Free map"),
        ["ExpeditionLogBook_Atoll"] = new(Worth.Fair, "Strongboxes"),
        ["ExpeditionLogBook_Gully"] = new(Worth.Poor, "20% effect"),
        ["ExpeditionLogBook_Tropical"] = new(Worth.Poor, "30% chance to merge"),
        ["ExpeditionLogBook_Reef"] = new(Worth.Poor),
        ["ExpeditionLogBook_Heath"] = new(Worth.Unrated, "8-socket relics"),
        ["MapUniqueMerchant03_Raft"] = new(Worth.Special, "Nameless Seer"),
        ["MapUniqueLake"] = new(Worth.Special, "Fractured mirror"),
        ["MapUniqueUntaintedParadise"] = new(Worth.Special, "Experience map"),
        ["MapUniqueCastaway"] = new(Worth.Special, "Gold map"),
        ["ExpeditionSubArea_MedvedBoss"] = new(Worth.Boss),
        ["ExpeditionSubArea_VoranaBoss"] = new(Worth.Boss),
        ["ExpeditionSubArea_UhtredBoss"] = new(Worth.Boss),
        ["ExpeditionSubArea_OlrothBoss"] = new(Worth.Boss),
        ["MapUberBoss_JadeCitadel"] = new(Worth.Boss),
    };

    public static IEnumerable<string> Codes => Known.Keys;
    public static Island? Of(string? code) => code != null && Known.TryGetValue(code, out var i) ? i : null;

    public static string Color(Worth w) => w switch
    {
        Worth.Good => "#5BE37D", Worth.Fair => "#F2D45C", Worth.Poor => "#9A9A9A",
        Worth.Special => "#FFA63D", Worth.Boss => "#FF6B6B", _ => "#7FD4FF",
    };

    /// <summary>"Craggy Peninsula · Good island · 15% rarity totems".</summary>
    public static string Label(Island i, string name) => string.Join(" · ", new[]
    {
        name,
        i.Worth switch { Worth.Good => "Good island", Worth.Fair => "Fair island", Worth.Poor => "Poor island", Worth.Boss => "Boss", _ => "" },
        i.Note,
    }.Where(p => p.Length > 0));
}
