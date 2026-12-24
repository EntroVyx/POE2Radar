using POE2Radar.Core.Game;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay;

/// <summary>Atlas routes and destination markers, drawn by importance: a player hideout stands out over a
/// Citadel, a Citadel over a tower, and ordinary content stays a thin background line.</summary>
public sealed partial class OverlayRenderer
{
    private static readonly Color4 AtlasDefaultColor = new(0.235f, 0.86f, 1f, 1f);

    private ID2D1StrokeStyle? _roundStroke;
    private IDWriteTextFormat? _atlasText;
    private float _atlasTextScale;

    /// <summary>One route class crossing one Atlas connection. Routes of the same class and colour share it.</summary>
    private readonly record struct AtlasLane(AtlasTargetClass Class, string? Color, bool Forward);
    private readonly record struct AtlasStroke(NumVec2 A, NumVec2 B, AtlasLane Lane, float Width, Color4 Color, bool Arrows);

    /// <summary>Sizes follow the window height, so lines and text look the same at 1080p, 1440p and 4K.</summary>
    private static float AtlasUiScale(RenderContext ctx) => Math.Clamp(ctx.WindowHeight / 1080f, 0.8f, 2.4f);

    private static (float Width, float Opacity) AtlasRouteStyle(AtlasTargetClass target) => target switch
    {
        AtlasTargetClass.PlayerHideout => (4.5f, 1f),
        AtlasTargetClass.Citadel or AtlasTargetClass.Castle => (3.5f, 0.95f),
        AtlasTargetClass.Boss => (3.1f, 0.92f),
        AtlasTargetClass.Tower => (2.8f, 0.9f),
        AtlasTargetClass.Island => (2.8f, 0.9f),
        AtlasTargetClass.Unique => (2.4f, 0.85f),
        _ => (1.6f, 0.55f),
    };

    private static string? AtlasIcon(AtlasTargetClass target) => target switch
    {
        AtlasTargetClass.PlayerHideout => "Star",
        AtlasTargetClass.Citadel => "Crown",
        AtlasTargetClass.Castle => "Shield",
        AtlasTargetClass.Boss => "Skull",
        AtlasTargetClass.Tower => "Triangle",
        AtlasTargetClass.Island => "Diamond",
        AtlasTargetClass.Unique => "Gem",
        _ => null,
    };

    private static float AtlasMarkerRadius(AtlasTargetClass target, float ui) =>
        (target == AtlasTargetClass.PlayerHideout ? 17f : 13f) * ui;

    private void EnsureAtlasText(float ui)
    {
        if (_atlasText != null && _atlasTextScale == ui) return;
        _atlasText?.Dispose();
        _atlasText = _window.DWriteFactory.CreateTextFormat("Consolas", null, FontWeight.Normal, FontStyle.Normal,
            FontStretch.Normal, 12f * ui, "en-us");
        _atlasText.WordWrapping = WordWrapping.NoWrap;
        _atlasTextScale = ui;
    }

    /// <summary>Draw every automatic route. Routes that share a connection used to be painted over each
    /// other; here each connection gets one lane per class, side by side, so every colour stays visible.</summary>
    private void DrawAtlasAutoRoutes(ID2D1RenderTarget rt, RenderContext ctx, IReadOnlyList<AtlasRouteInfo> routes,
        Func<NumVec2, NumVec2> project, Func<NumVec2, float, bool> onScreen)
    {
        var ui = AtlasUiScale(ctx);
        var widthMul = ui * Math.Clamp(ctx.AtlasRouteWidth, 0.5f, 2.5f);
        _roundStroke ??= rt.Factory.CreateStrokeStyle(new StrokeStyleProperties
            { StartCap = CapStyle.Round, EndCap = CapStyle.Round, LineJoin = LineJoin.Round });

        var edges = new Dictionary<(long, long, long, long), (NumVec2 A, NumVec2 B, List<AtlasLane> Lanes)>();
        foreach (var route in routes)
            for (var i = 1; i < route.Points.Count; i++)
            {
                NumVec2 a = route.Points[i - 1], b = route.Points[i];
                var key = AtlasEdgeKey(a, b);
                var forward = key.Item1 == (long)MathF.Round(a.X) && key.Item2 == (long)MathF.Round(a.Y);
                if (!edges.TryGetValue(key, out var edge))
                    edges[key] = edge = (forward ? a : b, forward ? b : a, new List<AtlasLane>(2));
                if (!edge.Lanes.Exists(l => l.Class == route.Class && l.Color == route.Color))
                    edge.Lanes.Add(new AtlasLane(route.Class, route.Color, forward));
            }

        var strokes = new List<AtlasStroke>(edges.Count * 2);
        foreach (var (a, b, lanes) in edges.Values)
        {
            NumVec2 pa = project(a), pb = project(b);
            // Culled nodes report noisy positions: skip fully off-screen connections, and only trust the
            // direction (arrows) when both ends are on screen.
            if (!onScreen(pa, 64f) && !onScreen(pb, 64f)) continue;
            var delta = pb - pa;
            if (delta.Length() < 1f) continue;
            var side = new NumVec2(-delta.Y, delta.X) / delta.Length();
            lanes.Sort((x, y) => y.Class != x.Class ? y.Class.CompareTo(x.Class) : string.CompareOrdinal(x.Color, y.Color));
            var gap = 1.5f * ui;
            var offset = -(lanes.Sum(l => AtlasRouteStyle(l.Class).Width * widthMul) + gap * (lanes.Count - 1)) / 2f;
            var arrows = onScreen(pa, 0f) && onScreen(pb, 0f);
            foreach (var lane in lanes)
            {
                var (baseWidth, opacity) = AtlasRouteStyle(lane.Class);
                var width = baseWidth * widthMul;
                var shift = side * (offset + width / 2f);
                offset += width + gap;
                var color = string.IsNullOrEmpty(lane.Color) ? WithAlpha(AtlasDefaultColor, opacity) : ParseColor(lane.Color, opacity);
                strokes.Add(new AtlasStroke(pa + shift, pb + shift, lane, width, color, arrows));
            }
        }
        strokes.Sort((x, y) => x.Lane.Class.CompareTo(y.Lane.Class));

        // Outlines first, so no outline ever cuts across a coloured line.
        foreach (var s in strokes)
        {
            _bStyle!.Color = new Color4(0f, 0f, 0f, s.Lane.Class == AtlasTargetClass.Other ? 0.35f : 0.7f);
            rt.DrawLine(s.A, s.B, _bStyle, s.Width + 2.5f * ui, _roundStroke);
        }
        foreach (var s in strokes)
        {
            var hideout = s.Lane.Class == AtlasTargetClass.PlayerHideout;
            if (hideout)
            {
                _bStyle!.Color = WithAlpha(s.Color, 0.22f);   // glow
                rt.DrawLine(s.A, s.B, _bStyle, s.Width + 9f * ui, _roundStroke);
            }
            _bStyle!.Color = s.Color;
            rt.DrawLine(s.A, s.B, _bStyle, s.Width, _roundStroke);
            if (hideout)
            {
                _bStyle.Color = new Color4(1f, 1f, 1f, 0.75f);  // light core
                rt.DrawLine(s.A, s.B, _bStyle, s.Width * 0.3f, _roundStroke);
            }
            if (!s.Arrows) continue;
            var size = s.Width + 5f * ui;
            var spacing = 7f * ui * MathF.Max(1.5f, ctx.AtlasRouteArrowSpacing);
            // Lanes of one connection start their arrows at different points so they never line up.
            var carry = spacing * (0.35f + 0.13f * (int)s.Lane.Class % 0.6f);
            var arrowColor = hideout ? new Color4(1f, 1f, 1f, 0.95f) : s.Color;
            if (s.Lane.Forward) DrawAtlasChevrons(rt, s.A, s.B, arrowColor, size, spacing, ref carry);
            else DrawAtlasChevrons(rt, s.B, s.A, arrowColor, size, spacing, ref carry);
        }
    }

    /// <summary>A destination badge: dark disc, ring in the class colour and an icon for the class.</summary>
    private void DrawAtlasTarget(ID2D1RenderTarget rt, NumVec2 center, AtlasTargetClass target, string icon, Color4 color, float ui)
    {
        var radius = AtlasMarkerRadius(target, ui);
        if (target == AtlasTargetClass.PlayerHideout)
        {
            _bStyle!.Color = WithAlpha(color, 0.22f);
            rt.FillEllipse(new Ellipse(center, radius + 7f * ui, radius + 7f * ui), _bStyle);
        }
        _bStyle!.Color = new Color4(0.03f, 0.03f, 0.05f, 0.85f);
        rt.FillEllipse(new Ellipse(center, radius + 1.5f * ui, radius + 1.5f * ui), _bStyle);
        _bStyle.Color = color;
        rt.DrawEllipse(new Ellipse(center, radius, radius), _bStyle, 2.5f * ui);
        DrawIcon(rt, icon, center, radius * 0.62f, _bStyle, filled: true);
    }

    /// <summary>Label chip: the number of maps to run in the class colour, then the destination's text.</summary>
    private void DrawAtlasLabel(ID2D1RenderTarget rt, float x, float y, string label, int hops, Color4 color, bool strong, float ui)
    {
        float charW = 6.6f * ui, pad = 5f * ui, h = 19f * ui;
        var number = hops > 0 ? hops.ToString() : "";
        var numberW = hops > 0 ? number.Length * charW + 2f * pad : 0f;
        var width = AtlasLabelWidth(label, hops, ui);
        rt.FillRectangle(new Vortice.RawRectF(x, y, x + width, y + h), _bPanel!);
        if (hops > 0)
        {
            _bStyle!.Color = color;
            rt.FillRectangle(new Vortice.RawRectF(x, y, x + numberW, y + h), _bStyle);
            _bStyle.Color = new Color4(0f, 0f, 0f, 1f);
            rt.DrawText(number, _atlasText!, new Rect(x + pad, y + 2f * ui, numberW, h), _bStyle, DrawTextOptions.Clip);
        }
        _bStyle!.Color = strong ? color : new Color4(1f, 1f, 1f, 1f);
        rt.DrawText(label, _atlasText!, new Rect(x + numberW + pad, y + 2f * ui, width, h), _bStyle, DrawTextOptions.Clip);
        if (!strong) return;
        _bStyle.Color = color;
        rt.DrawRectangle(new Vortice.RawRectF(x, y, x + width, y + h), _bStyle, 1.5f * ui);
    }

    private static float AtlasLabelWidth(string label, int hops, float ui) =>
        (label.Length * 6.6f + 10f + (hops > 0 ? hops.ToString().Length * 6.6f + 10f : 0f)) * ui;

    private void DisposeAtlasRoutes()
    {
        _roundStroke?.Dispose();
        _atlasText?.Dispose();
    }
}
