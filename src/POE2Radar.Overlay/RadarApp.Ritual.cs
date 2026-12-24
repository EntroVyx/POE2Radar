using POE2Radar.Core.Game;

namespace POE2Radar.Overlay;

public sealed partial class RadarApp
{
    private double _ritualFee = 0.1;   // share of the price the game asks to defer; passives change it, so it is learned from the window

    /// <summary>The suggested next step in the open Favours window, or null when the window could not be read completely.</summary>
    private RitualGuideView? PlanRitual(Poe2Live.RitualView view, IReadOnlyList<string> names, IReadOnlyList<double?> values, IReadOnlyList<bool> unsure)
    {
        var worth = Math.Max(1, _settings.GroundItems.RitualWorthEx);
        if (_priceBook.ExPerDivine <= 1 || !RitualGuide.Readable(view, values, worth)) return null;
        if (view.Deferring && view.Costs.Where(c => c.FullCost >= 500).Select(c => (double)c.Cost / c.FullCost).DefaultIfEmpty(0).Max() is > 0 and < 0.5 and var fee) _ritualFee = fee;
        var offers = view.Costs.Select((c, k) => new RitualOffer(values[k], view.Deferring && c.FullCost > 0 ? c.FullCost : c.Cost, c.Deferred)).ToList();
        var plan = RitualPlanner.Plan(offers, view.Tribute, view.Rerolls, view.KingButton.W > 0, _ritualFee, worth, _priceBook.ExPerDivine);
        return RitualGuide.Build(view, names, values, unsure, plan, _ritualFee, worth, _priceBook.Format);
    }
}
