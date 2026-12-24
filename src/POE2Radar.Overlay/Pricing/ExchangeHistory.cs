using System.Text.Json;

namespace POE2Radar.Overlay.Pricing;

/// <summary>
/// Prices from the game's own Currency Exchange: GGG publishes every finished hour of real trades, without a login
/// (<c>web.poecdn.com/api/currency-exchange/poe2/{hour}</c>). Items are identified by metadata id. An hour never changes
/// once published, so each one is downloaded once and only its per-item summary is kept.
/// </summary>
public sealed class ExchangeHistory
{
    public const string Exalted = "Metadata/Items/Currency/CurrencyAddModToRare";
    public const string Divine = "Metadata/Items/Currency/CurrencyModValues";
    public const string Chaos = "Metadata/Items/Currency/CurrencyRerollRare";
    public const int Hours = 12;

    /// <summary>One traded pair in one hour: what one <paramref name="Item"/> cost in <paramref name="Quote"/>.</summary>
    public readonly record struct Trade(string Item, string Quote, double Price, long Units);
    /// <param name="Units">Units traded over the whole window.</param>
    /// <param name="Seen">How many hours it traded in: a single hour can be one odd or manipulated trade.</param>
    public readonly record struct Price(double Exalted, long Units, int Seen);
    public sealed record Snapshot(double ExPerDivine, double ExPerChaos, IReadOnlyDictionary<string, Price> Prices);

    private readonly SortedDictionary<long, IReadOnlyList<Trade>> _hours = new();
    private string _league = "";

    /// <summary>Download the finished hours still missing and price everything traded in the window. Null when there is nothing usable.</summary>
    public async Task<Snapshot?> FetchAsync(HttpClient http, string league, DateTimeOffset now)
    {
        if (!string.Equals(league, _league, StringComparison.OrdinalIgnoreCase)) { _hours.Clear(); _league = league; }
        var current = now.ToUnixTimeSeconds() / 3600 * 3600;
        foreach (var old in _hours.Keys.Where(h => h < current - Hours * 3600L).ToList()) _hours.Remove(old);
        var failures = 0;
        for (var back = 1; back <= Hours && failures < 2; back++)
        {
            var hour = current - back * 3600L;
            if (_hours.ContainsKey(hour)) continue;
            try
            {
                using var doc = JsonDocument.Parse(await http.GetStringAsync(
                    $"https://web.poecdn.com/api/currency-exchange/poe2/{hour}").ConfigureAwait(false));
                var trades = Parse(doc.RootElement, league);
                if (trades.Count > 0) _hours[hour] = trades;   // the newest hour can still be on its way
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { failures++; }
        }
        return Summarize(_hours.Values);
    }

    public static IReadOnlyList<Trade> Parse(JsonElement root, string league)
    {
        var trades = new List<Trade>();
        if (!root.TryGetProperty("markets", out var markets) || markets.ValueKind != JsonValueKind.Array) return trades;
        foreach (var market in markets.EnumerateArray())
        {
            if (!market.TryGetProperty("league", out var l) || !string.Equals(l.GetString(), league, StringComparison.OrdinalIgnoreCase)) continue;
            if (!market.TryGetProperty("volume_traded", out var volume) || volume.ValueKind != JsonValueKind.Object) continue;
            var sides = volume.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number)
                .Select(p => (Id: p.Name, Units: p.Value.GetDouble())).ToArray();
            if (sides.Length != 2 || sides[0].Units <= 0 || sides[1].Units <= 0) continue;
            for (var i = 0; i < 2; i++)
                if (sides[1 - i].Id is Exalted or Divine or Chaos)
                    trades.Add(new Trade(sides[i].Id, sides[1 - i].Id, sides[1 - i].Units / sides[i].Units, (long)sides[i].Units));
        }
        return trades;
    }

    public static Snapshot? Summarize(IEnumerable<IReadOnlyList<Trade>> hours)
    {
        var list = hours.ToList();
        double? Rate(string id) => WeightedMedian(list.SelectMany(h => h).Where(t => t.Item == id && t.Quote == Exalted).Select(t => (t.Price, t.Price * t.Units)));
        if (Rate(Divine) is not { } divine || Rate(Chaos) is not { } chaos) return null;
        var prices = new Dictionary<string, Price>(StringComparer.Ordinal) { [Exalted] = new(1, long.MaxValue, list.Count) };
        var byItem = list.SelectMany((h, n) => h.Select(t => (Hour: n, Trade: t))).Where(x => x.Trade.Item != Exalted).GroupBy(x => x.Trade.Item);
        foreach (var item in byItem)
        {
            var quotes = item.Select(x => (Ex: x.Trade.Price * (x.Trade.Quote == Divine ? divine : x.Trade.Quote == Chaos ? chaos : 1), x.Trade.Units, x.Hour)).ToList();
            if (WeightedMedian(quotes.Select(q => (q.Ex, q.Ex * q.Units))) is { } ex)
                prices[item.Key] = new Price(ex, quotes.Sum(q => q.Units), quotes.Select(q => q.Hour).Distinct().Count());
        }
        prices[Divine] = prices[Divine] with { Exalted = divine };
        prices[Chaos] = prices[Chaos] with { Exalted = chaos };
        return new Snapshot(divine, chaos, prices);
    }

    /// <summary>The value with half of the traded volume on each side. One absurd trade moves an average, but not this.</summary>
    public static double? WeightedMedian(IEnumerable<(double Value, double Weight)> values)
    {
        var sorted = values.Where(v => v.Value > 0 && v.Weight > 0).OrderBy(v => v.Value).ToList();
        var half = sorted.Sum(v => v.Weight) / 2;
        foreach (var (value, weight) in sorted) if ((half -= weight) <= 0) return value;
        return null;
    }
}
