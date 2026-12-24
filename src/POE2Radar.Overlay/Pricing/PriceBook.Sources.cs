using System.Text.Json;

namespace POE2Radar.Overlay.Pricing;

/// <summary>Combines the price sources: real trades for whatever the Currency Exchange sells, poe.ninja for the rest, and poe2scout
/// for item names and as a second opinion on uniques.</summary>
public sealed partial class PriceBook
{
    private const double Disagree = 2.5;      // two sources this far apart: neither is certain
    private const int SteadyHours = 3;        // traded in at least this many hours: trust the exchange on its own

    private readonly ExchangeHistory _exchangeHistory = new();
    private Dictionary<string, string> _itemNames = new(StringComparer.Ordinal);   // metadata id → English name; kept on disk

    /// <summary>One poe2scout row. <paramref name="Id"/> is null for uniques.</summary>
    public readonly record struct ScoutItem(string? Id, string Name, string? BaseType, double Exalted);

    private static async Task<IReadOnlyList<ScoutItem>> FetchScoutAsync(string leagueEscaped)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.poe2scout.com/poe2/Leagues/{leagueEscaped}/Items").ConfigureAwait(false));
            return ParseScout(doc.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return Array.Empty<ScoutItem>(); }
    }

    public static IReadOnlyList<ScoutItem> ParseScout(JsonElement root)
    {
        var items = new List<ScoutItem>();
        if (root.ValueKind != JsonValueKind.Array) return items;
        static string? Text(JsonElement row, string name) =>
            row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;
        foreach (var row in root.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            var price = row.TryGetProperty("CurrentPrice", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;
            var id = Text(row, "BaseItemTypeId");
            if ((id != null ? Text(row, "Text") : Text(row, "Name")) is { } name) items.Add(new ScoutItem(id, name, Text(row, "Type"), price));
        }
        return items;
    }

    /// <summary>The price to use for an item the exchange sells. With few traded hours the exchange is only one opinion: when poe.ninja
    /// says something very different, take the lower of the two and mark it.</summary>
    public static (double Exalted, bool Unsure) Choose(ExchangeHistory.Price traded, double? ninja)
    {
        if (traded.Seen >= SteadyHours || ninja is not > 0 || !FarApart(traded.Exalted, ninja.Value)) return (traded.Exalted, false);
        return (Math.Min(traded.Exalted, ninja.Value), true);
    }

    private static bool FarApart(double a, double b) => a > b * Disagree || b > a * Disagree;

    private static void ApplyExchange(ExchangeHistory.Snapshot market, IReadOnlyDictionary<string, string> names,
        Dictionary<string, PricedItem> byArt, Dictionary<string, PricedItem> byName)
    {
        var updated = new Dictionary<string, PricedItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, traded) in market.Prices)
        {
            if (!names.TryGetValue(id, out var name)) continue;
            var key = Normalize(name);
            byName.TryGetValue(key, out var ninja);
            var (ex, unsure) = Choose(traded, ninja?.Exalted);
            var units = (int)Math.Clamp(traded.Units, 1, int.MaxValue);
            updated[key] = byName[key] = new PricedItem(ninja?.Name ?? name, ex, ninja?.Quantity ?? units, ninja?.Category ?? "Currency", units, unsure);
        }
        foreach (var (art, item) in byArt.ToList())
            if (updated.TryGetValue(Normalize(item.Name), out var better)) byArt[art] = better;
    }

    /// <summary>Mark uniques on which the two sites disagree. poe2scout lists 1 ex for uniques without a price, so that is no opinion.</summary>
    private static void CheckUniques(IReadOnlyList<ScoutItem> scout, Dictionary<string, PricedItem> byArt, Dictionary<string, PricedItem> byName)
    {
        var second = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
        void Add(string key, double ex) { if (!second.TryGetValue(key, out var list)) second[key] = list = new(); list.Add(ex); }
        foreach (var s in scout)
            if (s.Id == null && s.Exalted > 1)
            {
                Add(Normalize(s.Name), s.Exalted);   // the plain name agrees when any variant does
                if (s.BaseType != null) Add(VariantKey(Normalize(s.Name), s.BaseType), s.Exalted);
            }
        foreach (var map in new[] { byArt, byName })
            foreach (var (key, item) in map.ToList())
            {
                if (!UniqueTypes.Contains(item.Category)) continue;
                var split = key.IndexOf('\u001f');
                var name = split < 0 ? Normalize(item.Name) : Normalize(item.Name) + key[split..];
                if (second.TryGetValue(name, out var others) && others.All(o => Math.Max(item.Exalted, o) >= 5 && FarApart(item.Exalted, o)))
                    map[key] = item with { Unsure = true };
            }
    }

    /// <summary>A category that could not be downloaded keeps its last known prices instead of disappearing.</summary>
    private static void KeepPrevious(IReadOnlySet<string> failed, Dictionary<string, PricedItem> previous, Dictionary<string, PricedItem> current)
    {
        foreach (var (key, item) in previous) if (failed.Contains(item.Category)) current.TryAdd(key, item);
    }
}
