namespace POE2Radar.Core.Game;

public sealed partial class Poe2Live
{
    // Reading the Favours window (costs, tribute, rerolls, buttons) comes from Polatto's POE2Radar fork (MIT).

    /// <summary>What the game asks for one reward. <see cref="Cost"/> is what taking it costs now, <see cref="FullCost"/> what it cost before
    /// any discount for having been deferred, <see cref="Fee"/> the exact fee to defer it (known only while the hourglass is on, else 0).</summary>
    public readonly record struct RitualCost(int Cost, int FullCost, bool Deferred, int Fee = 0)
    {
        /// <summary>The fee to defer it. The game asks a share of the full price, also for an item that came back cheaper.</summary>
        public int FeeAt(double share) => Fee > 0 ? Fee : (int)Math.Ceiling(FullCost * share);
    }

    /// <summary>The open Favours window. Rects are screen pixels; a button that isn't there has no width.
    /// <see cref="Tribute"/> / <see cref="Rerolls"/>: -1 when not read.</summary>
    public sealed record RitualView(IReadOnlyList<RitualReward> Rewards, IReadOnlyList<RitualCost> Costs, int Tribute, int Rerolls, bool Deferring,
        (float X, float Y, float W, float H) Window, (float X, float Y, float W, float H) RerollButton,
        (float X, float Y, float W, float H) DeferButton, (float X, float Y, float W, float H) KingButton);

    private nint _ritualWindow;

    /// <summary>Read the Favours window (null when closed). It is the visible UiRoot child that holds the hourglass button, which the
    /// game names; the buttons and texts are found by name and content, never by a child index. World thread.</summary>
    public RitualView? ReadRitual(nint inGameState, float winW, float winH)
    {
        if (!UiVisible(_ritualWindow) || NamedChild(_ritualWindow, Poe2.Ritual.DeferButton) == 0)
        {
            _ritualWindow = 0;
            var root = Ptr(inGameState + Poe2.InGameState.UiRoot);
            if (root == 0 || !ChildSpan(root, out var rf, out var rn)) return null;
            for (long i = 0; i < rn && _ritualWindow == 0; i++)
                if (Ptr(rf + (nint)(i * 8)) is var el && UiVisible(el) && NamedChild(el, Poe2.Ritual.DeferButton) != 0) _ritualWindow = el;
            if (_ritualWindow == 0) return null;
        }
        var window = _ritualWindow;
        if (!ChildSpan(window, out var f, out var n)) return null;
        (float X, float Y, float W, float H) Rect(nint el) => el != 0 && TryUiElementRect(el, winW, winH, out var x, out var y, out var w, out var h) ? (x, y, w, h) : default;

        int tribute = -1, rerolls = -1; nint dice = 0, grid = 0; var most = 0;
        for (long i = 0; i < n; i++)
        {
            var el = Ptr(f + (nint)(i * 8));
            if (!UiVisible(el) || !ChildSpan(el, out var cf, out var cn)) continue;
            var items = 0;
            for (long k = 0; k < cn && k < 200; k++)
            {
                var kid = Ptr(cf + (nint)(k * 8));
                if (TileItem(kid) != 0) { items++; continue; }
                if (items > 0) continue;
                var text = ReadStdWString(kid + Poe2.UiElement.Text);
                if (text.Length is 0 or > 120) continue;
                if (text.EndsWith("Tribute", StringComparison.Ordinal)) tribute = ParseTribute(text);                     // "2.203 Tribute"
                else if (cn == 1 && text.Length <= 2 && text.All(char.IsAsciiDigit)) { rerolls = Digits(text); dice = el; }
            }
            if (items > most) { most = items; grid = el; }
        }

        var rewards = new List<RitualReward>(); var costs = new List<RitualCost>();
        if (grid != 0 && ChildSpan(grid, out var gf, out var gn))
            for (long i = 0; i < gn; i++)
            {
                var tile = Ptr(gf + (nint)(i * 8)); var item = TileItem(tile);
                if (item == 0 || !TryUiElementRect(tile, winW, winH, out var x, out var y, out var w, out var h)) continue;
                var (rarity, art, identified, name) = ReadIdentityFromItem(item);
                var stack = 0; if (ResolveComponent(item, "Stack") is var sc && sc != 0) _reader.TryReadStruct(sc + Poe2.StackComponent.Count, out stack);
                int cost = 0, full = 0; var deferred = false;
                if (Ptr(tile + Poe2.Ritual.TileCost) is var c && c != 0 && _reader.TryReadStruct<ushort>(c + Poe2.Ritual.CostNow, out var now) && _reader.TryReadStruct<ushort>(c + Poe2.Ritual.CostFull, out var price))
                {
                    deferred = now == Poe2.Ritual.CostDeferred;
                    if (!deferred) { cost = now; full = price; }
                }
                rewards.Add(new RitualReward(rarity, art, name, identified, x, y, w, h, stack is > 1 and <= 1000000 ? stack : 1));
                costs.Add(new RitualCost(cost, full, deferred));
            }
        // With the hourglass on, the tiles hold the deferral fee and the king's button says "defer item".
        var button = NamedChild(window, Poe2.Ritual.KingButton);
        var deferring = IsDeferring(ButtonText(button), costs);
        for (var i = 0; i < costs.Count; i++)
        {
            var c = costs[i]; var key = (rewards[i].Art, rewards[i].Name, rewards[i].Stack, c.FullCost);
            if (c.Deferred || c.Cost == 0) continue;
            if (!deferring) _ritualPrices[key] = c.Cost;
            else costs[i] = c with { Cost = _ritualPrices.TryGetValue(key, out var seen) ? seen : c.FullCost, Fee = c.Cost };
        }
        return new RitualView(rewards, costs, tribute, rerolls, deferring, Rect(window), Rect(dice), Rect(NamedChild(window, Poe2.Ritual.DeferButton)), Rect(button));
    }

    // Price of each offer as last seen with the hourglass off. A deferred item that came back asks less than its full price, and the
    // window only gives the fee while the hourglass is on.
    private readonly Dictionary<(string? Art, string? Name, int Stack, int FullCost), int> _ritualPrices = new();

    /// <summary>Is the hourglass on? The button says so; in another language, every price drops to the same small share of the full one.</summary>
    public static bool IsDeferring(string button, IReadOnlyList<RitualCost> costs)
    {
        if (button.Contains("defer", StringComparison.OrdinalIgnoreCase)) return true;
        if (button.Contains("tribute", StringComparison.OrdinalIgnoreCase)) return false;
        var shares = costs.Where(c => !c.Deferred && c.FullCost >= 500).Select(c => (double)c.Cost / c.FullCost).ToList();
        return shares.Count > 0 && shares.Max() < 0.5 && shares.Max() - shares.Min() < 0.01;
    }

    private string ButtonText(nint button)
    {
        if (button == 0 || !ChildSpan(button, out var f, out var n)) return "";
        for (long i = 0; i < n && i < 8; i++)
            if (ReadStdWString(Ptr(f + (nint)(i * 8)) + Poe2.UiElement.Text) is { Length: > 0 } text) return text;
        return "";
    }

    private bool UiVisible(nint el) => el != 0 && _reader.TryReadStruct<uint>(el + Poe2.UiElement.Flags, out var flags) &&
        (flags & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;

    /// <summary>The visible direct child with this element name, or 0.</summary>
    private nint NamedChild(nint el, string name)
    {
        if (!ChildSpan(el, out var f, out var n) || n > 64) return 0;
        for (long i = 0; i < n; i++)
            if (Ptr(f + (nint)(i * 8)) is var c && UiVisible(c) && ReadStdWString(c + Poe2.UiElement.Name) == name) return c;
        return 0;
    }

    /// <summary>"2.203 Tribute", or "5.376&lt;craftinglife&gt;{( -1.069 )} Tribute" while items are selected: the tribute you have, without the
    /// cost of the selection. -1 when it can't be read.</summary>
    public static int ParseTribute(string text)
    {
        var start = text.IndexOf('{') is var open && open >= 0 && text.TrimStart().StartsWith('<') ? open + 1 : 0;   // the number itself is coloured
        var end = text.AsSpan(start).IndexOfAny("<({}T");
        return Digits(end < 0 ? text[start..] : text.Substring(start, end));
    }

    private static int Digits(string s)
    {
        var v = 0L; var any = false;
        foreach (var c in s) if (char.IsAsciiDigit(c)) { v = v * 10 + (c - '0'); any = true; if (v > 10_000_000) return -1; }
        return any ? (int)v : -1;
    }
}
