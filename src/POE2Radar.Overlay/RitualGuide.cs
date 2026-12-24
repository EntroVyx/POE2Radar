using System.Globalization;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay;

public enum RitualTone { Title, Text, Hint, Warn }
public sealed record RitualLine(RitualTone Tone, string Text);

/// <summary>What the renderer draws for the Ritual guide: the text panel beside the window and one arrow, on what to click now
/// (<see cref="Marks"/>: every item to defer, numbered as in the text; <see cref="ArrowDown"/>: it sits above a button; otherwise on the corner of an item, pointing into it).</summary>
public sealed record RitualGuideView(IReadOnlyList<RitualLine> Lines, float ArrowX, float ArrowY, bool ArrowDown, (float X, float Y, float W, float H) Window,
    IReadOnlyList<(float X, float Y, float W, float H)>? Marks = null);

/// <summary>Turns the Favours window and its plan into one suggested next step (the title says it is a suggestion): a title, why, and what comes after.
/// Taken from Polatto's POE2Radar fork (MIT).</summary>
public static class RitualGuide
{
    private static string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>False when the tribute, or the cost of something worth stopping for, was not read (a patch moved the fields): with half a
    /// reading the plan would say to reroll over the best item, so there is no guide at all.</summary>
    public static bool Readable(Poe2Live.RitualView v, IReadOnlyList<double?> values, double worth)
        => v.Tribute >= 0 && !v.Costs.Where((c, k) => !c.Deferred && c.Cost == 0 && c.FullCost == 0 && values[k] >= worth).Any();

    /// <param name="names">Name shown for each reward.</param>
    /// <param name="values">Value of each stack in Exalted; null = no price.</param>
    /// <param name="unsure">Rewards whose price the sources disagree on, or that hardly trade.</param>
    /// <param name="price">Exalted → text.</param>
    public static RitualGuideView Build(Poe2Live.RitualView v, IReadOnlyList<string> names, IReadOnlyList<double?> values, IReadOnlyList<bool> unsure, RitualPlan plan, double fee, double worth, Func<double, string> price)
    {
        var lines = new List<RitualLine>();
        void Say(RitualTone t, string s) => lines.Add(new RitualLine(t, s));
        var step = plan.Steps[0]; var king = v.KingButton.W > 0;
        string Worth(int k) => $"Worth {price(values[k]!.Value)}";
        var cost = step.Offer < 0 ? 0 : v.Costs[step.Offer].Cost;
        var target = step.Offer >= 0 ? (v.Rewards[step.Offer].X, v.Rewards[step.Offer].Y, v.Rewards[step.Offer].W, v.Rewards[step.Offer].H) : step.Act switch
        { RitualAct.Reroll => v.RerollButton, RitualAct.King => v.KingButton, _ => default };
        var button = step.Offer < 0;
        var defers = plan.Steps.TakeWhile(s => s.Act == RitualAct.Defer).Select(s => s.Offer).ToList();

        switch (step.Act)
        {
            case RitualAct.Take:
                Say(RitualTone.Title, $"Suggestion: take {names[step.Offer]}");
                Say(RitualTone.Text, $"{Worth(step.Offer)}, costs {N(cost)} tribute.");
                break;
            case RitualAct.Defer when defers.Count > 1:
                Say(RitualTone.Title, $"Suggestion: defer these {defers.Count} items");
                for (var i = 0; i < defers.Count; i++)
                    Say(RitualTone.Text, $"{i + 1}. {names[defers[i]]} · {price(values[defers[i]]!.Value)}{(unsure[defers[i]] ? " ?" : "")} · fee {N(v.Costs[defers[i]].FeeAt(fee))}");
                Say(RitualTone.Hint, $"Total {N(defers.Sum(k => v.Costs[k].FeeAt(fee)))} tribute.");
                break;
            case RitualAct.Defer:
                Say(RitualTone.Title, $"Suggestion: defer {names[step.Offer]}");
                Say(RitualTone.Text, $"{Worth(step.Offer)}, costs {N(cost)}. Deferring costs {(v.Deferring ? "" : "about ")}{N(v.Costs[step.Offer].FeeAt(fee))}.");
                break;
            case RitualAct.Spend:
                Say(RitualTone.Title, $"Suggestion: take {names[step.Offer]}");
                Say(RitualTone.Text, king ? $"{Worth(step.Offer)} for {N(cost)} tribute: a better deal than the king." : $"{Worth(step.Offer)} for {N(cost)}. The king takes no tribute on this map.");
                break;
            case RitualAct.Reroll:
                Say(RitualTone.Title, v.Rerolls < 0 ? "Suggestion: reroll, if you still can" : "Suggestion: reroll");
                Say(RitualTone.Text, $"Nothing else worth {price(worth)} or more. It costs {N(1000)} and leaves {N(step.Left)}.");
                break;
            case RitualAct.King:
                Say(RitualTone.Title, "Suggestion: give the tribute to the king");
                Say(RitualTone.Text, (v.Rerolls == 0 ? "No rerolls left" : $"A reroll costs {N(1000)} and you have {N(v.Tribute)}") + ". Leftover tribute is lost when you leave the map.");
                break;
            default:
                Say(RitualTone.Title, "Nothing else to take");
                Say(RitualTone.Text, king ? "The tribute is gone." : "The king takes no tribute on this map.");
                break;
        }
        if (defers.Any(k => values[k] < worth) && plan.Steps[^1].Act == RitualAct.Reroll) Say(RitualTone.Text, "Do it before the reroll, which removes items or raises their price.");
        // The hourglass changes what a click on an item does, so it can be the thing to click first.
        if (step.Act == RitualAct.Defer && !v.Deferring) { target = v.DeferButton; button = true; Say(RitualTone.Text, defers.Count > 1 ? "Click the hourglass, then the marked items." : "Click the hourglass, then the item."); }
        else if (step.Act == RitualAct.King && v.Deferring) { target = v.DeferButton; Say(RitualTone.Text, "Click the hourglass first to turn it off."); }
        else if (step.Act is RitualAct.Take or RitualAct.Spend && v.Deferring) { target = v.DeferButton; button = true; Say(RitualTone.Warn, "The hourglass is on: click it first, or the item is deferred."); }

        if (step.Offer >= 0 && defers.Count < 2 && unsure[step.Offer]) Say(RitualTone.Warn, "This price is uncertain: check it first.");
        if (defers.Count > 1 && defers.Any(k => unsure[k])) Say(RitualTone.Warn, "A price with ? is uncertain: check it first.");
        var after = Math.Max(1, defers.Count);
        if (plan.Steps.Count > after)
        {
            var next = plan.Steps[after];
            Say(RitualTone.Hint, "Then: " + next.Act switch
            {
                RitualAct.Take or RitualAct.Spend => $"take {names[next.Offer]}",
                RitualAct.Defer => $"defer {names[next.Offer]}",
                RitualAct.Reroll => "reroll",
                RitualAct.King => "give the rest to the king",
                _ => "nothing else to take",
            } + ".");
        }
        if (plan.Missed >= 0) Say(RitualTone.Warn, $"{names[plan.Missed]} is worth {price(values[plan.Missed]!.Value)}, but there is not enough tribute even to defer it.");
        var blind = v.Rewards.Select((r, k) => (r, k)).Count(x => !v.Costs[x.k].Deferred && values[x.k] is null);
        if (blind > 0) Say(RitualTone.Warn, blind == 1 ? "One item has no price: check it first." : $"{blind} items have no price: check them first.");
        var marks = defers.Select(k => (v.Rewards[k].X, v.Rewards[k].Y, v.Rewards[k].W, v.Rewards[k].H)).ToList();
        // With the hourglass on the marks say it all; an arrow would single one out.
        if (defers.Count > 1 && !button) target = default;
        return new RitualGuideView(lines, button ? target.Item1 + target.Item3 * 0.5f : target.Item1, target.Item3 > 0 ? target.Item2 : -1f, button, v.Window, marks);
    }
}
