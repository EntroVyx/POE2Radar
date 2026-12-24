namespace POE2Radar.Core.Game;

/// <summary>One offer as the planner sees it. <see cref="Value"/> in Exalted for the whole stack, null when it has no price.</summary>
public readonly record struct RitualOffer(double? Value, int Cost, bool Deferred, int Fee = 0);
public enum RitualAct { Take, Defer, Spend, Reroll, King, Done }
/// <summary>One step; <see cref="Offer"/> is -1 for the buttons, <see cref="Left"/> the tribute after it.</summary>
public readonly record struct RitualStep(RitualAct Act, int Offer, int Left);
/// <summary><see cref="Missed"/>: the best offer worth stopping for that can't even be deferred, or -1.</summary>
public sealed record RitualPlan(IReadOnlyList<RitualStep> Steps, int Missed);

/// <summary>
/// What to do with the tribute of this map (it doesn't carry over): take or defer what is worth stopping for, reroll, spend the rest where it
/// yields more than the king, and give him what is left. Pure logic; the rule comes from the Cavaleiros do Redondo overlay, with the exact
/// costs the game sends instead of ranges. Taken from Polatto's POE2Radar fork (MIT), with an adjustable threshold and Exalted as the unit.
/// </summary>
public static class RitualPlanner
{
    public const int RerollCost = 1000;
    /// <summary>What 1,000 tribute is worth in the king's bar, in divine. An estimate: nobody published how much fills it.</summary>
    public const double KingYield = 0.06;
    private const double Scrap = 0.01;   // divine: less than this is not worth a click

    /// <param name="worth">Worth stopping for, in Exalted.</param>
    /// <param name="exPerDivine">Exalted per divine.</param>
    /// <param name="tribute">-1 = not read.</param>
    /// <param name="rerolls">-1 = not read (tried as if there was one).</param>
    /// <param name="fee">Share of the price the game asks to defer, for offers without a <see cref="RitualOffer.Fee"/>.</param>
    public static RitualPlan Plan(IReadOnlyList<RitualOffer> offers, int tribute, int rerolls, bool king, double fee, double worth, double exPerDivine)
    {
        var steps = new List<RitualStep>(); var left = Math.Max(0, tribute); var missed = -1;
        int Fee(int k) => offers[k].Fee > 0 ? offers[k].Fee : (int)Math.Ceiling(offers[k].Cost * fee);
        var good = Enumerable.Range(0, offers.Count).Where(k => !offers[k].Deferred && offers[k].Cost > 0 && offers[k].Value >= worth).OrderByDescending(k => offers[k].Value).ToList();
        // Taking one must leave enough to defer the others.
        var reserve = good.Sum(Fee); var take = new List<int>(); var defer = new List<int>();
        foreach (var k in good)
        {
            reserve -= Fee(k);
            if (offers[k].Cost <= left - reserve) { take.Add(k); left -= offers[k].Cost; }
            else if (Fee(k) <= left) { defer.Add(k); left -= Fee(k); }
            else if (missed < 0) missed = k;
        }
        var run = Math.Max(0, tribute);
        foreach (var k in take) steps.Add(new RitualStep(RitualAct.Take, k, run -= offers[k].Cost));
        foreach (var k in defer) steps.Add(new RitualStep(RitualAct.Defer, k, run -= Fee(k)));

        if (rerolls != 0 && (left >= RerollCost || tribute < 0)) { steps.Add(new RitualStep(RitualAct.Reroll, -1, Math.Max(0, left - RerollCost))); return new RitualPlan(steps, missed); }

        double Yield(int k) => offers[k].Value!.Value * 1000 / offers[k].Cost;
        foreach (var k in Enumerable.Range(0, offers.Count).Where(k => !good.Contains(k) && !offers[k].Deferred && offers[k].Cost > 0 && offers[k].Value >= Scrap * exPerDivine && (!king || Yield(k) >= KingYield * exPerDivine)).OrderByDescending(Yield))
            if (offers[k].Cost <= left) steps.Add(new RitualStep(RitualAct.Spend, k, left -= offers[k].Cost));
        steps.Add(new RitualStep(king && left > 0 ? RitualAct.King : RitualAct.Done, -1, king ? 0 : left));
        return new RitualPlan(steps, missed);
    }
}
