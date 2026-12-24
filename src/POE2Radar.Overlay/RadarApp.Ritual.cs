using POE2Radar.Core.Game;

namespace POE2Radar.Overlay;

public sealed partial class RadarApp
{
    /// <summary>The suggested next step in the open Favours window, or null when the window could not be read completely.</summary>
    private RitualGuideView? PlanRitual(Poe2Live.RitualView view, IReadOnlyList<string> names, IReadOnlyList<double?> values, IReadOnlyList<bool> unsure)
    {
        var worth = Math.Max(1, _settings.GroundItems.RitualWorthEx);
        if (_priceBook.ExPerDivine <= 1 || !RitualGuide.Readable(view, values, worth)) return null;
        // Passives change the deferral fee, so its share of the full price is learned whenever the hourglass is on, and kept.
        var dearest = view.Costs.Where(c => c.Fee > 0 && c.FullCost >= 500).OrderByDescending(c => c.FullCost).FirstOrDefault();
        if (dearest.Fee > 0 && Math.Round((double)dearest.Fee / dearest.FullCost, 3) is > 0 and < 0.5 and var share && share != _settings.GroundItems.RitualDeferFee)
        { _settings.GroundItems.RitualDeferFee = share; _settings.Save(); }
        var fee = _settings.GroundItems.RitualDeferFee;
        var offers = view.Costs.Select((c, k) => new RitualOffer(values[k], c.Cost, c.Deferred, c.FeeAt(fee))).ToList();
        var plan = RitualPlanner.Plan(offers, view.Tribute, view.Rerolls, view.KingButton.W > 0, fee, worth, _priceBook.ExPerDivine, view.Deferring);
        return RitualGuide.Build(view, names, values, unsure, plan, fee, worth, _priceBook.Format);
    }
}
