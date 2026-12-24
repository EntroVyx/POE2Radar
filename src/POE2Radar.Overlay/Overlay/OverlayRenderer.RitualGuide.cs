using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using NumVec2 = System.Numerics.Vector2;

namespace POE2Radar.Overlay;

public sealed partial class OverlayRenderer
{
    private IDWriteTextFormat? _guideTitle, _guideText;
    private float _guideScale;

    /// <summary>The Ritual suggestion: a text panel beside the Favours window, and one arrow on what it talks about.</summary>
    private void DrawRitualGuide(ID2D1RenderTarget rt, RenderContext ctx)
    {
        if (ctx.RitualGuide is not { Lines.Count: > 0 } guide) return;
        var ui = AtlasUiScale(ctx);
        if (_guideText == null || _guideScale != ui)
        {
            _guideTitle?.Dispose(); _guideText?.Dispose();
            _guideTitle = _window.DWriteFactory.CreateTextFormat("Segoe UI", null, FontWeight.SemiBold, FontStyle.Normal, FontStretch.Normal, 16f * ui, "en-us");
            _guideText = _window.DWriteFactory.CreateTextFormat("Segoe UI", null, FontWeight.Normal, FontStyle.Normal, FontStretch.Normal, 13.5f * ui, "en-us");
            _guideScale = ui;
        }
        float width = 340f * ui, pad = 12f * ui, gap = 5f * ui;
        var layouts = new List<IDWriteTextLayout>(guide.Lines.Count);
        try
        {
            var height = 2f * pad - gap;
            foreach (var line in guide.Lines)
            {
                var layout = _window.DWriteFactory.CreateTextLayout(line.Text, line.Tone == RitualTone.Title ? _guideTitle! : _guideText!, width - 2f * pad, 1000f);
                layouts.Add(layout);
                height += layout.Metrics.Height + gap;
            }
            // Right of the window, else left of it, else inside its edge.
            var w = guide.Window;
            var x = w.X + w.W + 10f * ui;
            if (x + width > ctx.WindowWidth) x = w.X - width - 10f * ui;
            x = Math.Clamp(x, 4f, MathF.Max(4f, ctx.WindowWidth - width - 4f));
            var y = Math.Clamp(w.Y + 60f * ui, 4f, MathF.Max(4f, ctx.WindowHeight - height - 4f));
            var box = new Vortice.RawRectF(x, y, x + width, y + height);
            _bStyle!.Color = new Color4(0.04f, 0.04f, 0.06f, 0.93f);
            rt.FillRectangle(box, _bStyle);
            _bStyle.Color = ColorFromU(0xFFE0B341);
            rt.DrawRectangle(box, _bStyle, 1.5f * ui);
            var top = y + pad;
            for (var i = 0; i < layouts.Count; i++)
            {
                _bStyle.Color = ColorFromU(guide.Lines[i].Tone switch
                { RitualTone.Title => 0xFFFFD97Au, RitualTone.Warn => 0xFFFF9E80u, RitualTone.Hint => 0xFFB5B0A6u, _ => 0xFFF2EFE8u });
                rt.DrawTextLayout(new NumVec2(x + pad, top), layouts[i], _bStyle);
                top += layouts[i].Metrics.Height + gap;
            }
        }
        finally { foreach (var layout in layouts) layout.Dispose(); }

        for (var i = 0; i < (guide.Marks?.Count ?? 0); i++)
        {
            var m = guide.Marks![i];
            if (m.W <= 0) continue;
            var frame = new Vortice.RawRectF(m.X + 2f, m.Y + 2f, m.X + m.W - 2f, m.Y + m.H - 2f);
            _bStyle!.Color = new Color4(0f, 0f, 0f, 1f); rt.DrawRectangle(frame, _bStyle, 6f * ui);
            _bStyle.Color = ColorFromU(0xFF4FD8FF); rt.DrawRectangle(frame, _bStyle, 3f * ui);
            if (guide.Marks.Count < 2) continue;
            // Its number in the text, in the top right corner: the game writes the stack on the left.
            var size = 20f * ui; var corner = new Vortice.RawRectF(m.X + m.W - size, m.Y, m.X + m.W, m.Y + size);
            rt.FillRectangle(corner, _bStyle);
            using var number = _window.DWriteFactory.CreateTextLayout((i + 1).ToString(), _guideTitle!, size, size);
            number.TextAlignment = TextAlignment.Center; number.ParagraphAlignment = ParagraphAlignment.Center;
            _bStyle.Color = new Color4(0f, 0f, 0f, 1f);
            rt.DrawTextLayout(new NumVec2(corner.Left, corner.Top - 1f * ui), number, _bStyle);
        }

        if (guide.ArrowY < 0) return;
        // Above a button it points down; on an item it points at the corner, so the price stays readable.
        var tip = new NumVec2(guide.ArrowX, guide.ArrowY);
        var dir = guide.ArrowDown ? new NumVec2(0f, 1f) : NumVec2.Normalize(new NumVec2(1f, 1f));
        var side = new NumVec2(-dir.Y, dir.X);
        var tail = tip - dir * 38f * ui;
        foreach (var (color, thick) in new[] { (0xFF000000u, 9f), (0xFFFFD97Au, 5f) })
        {
            _bStyle!.Color = ColorFromU(color);
            rt.DrawLine(tail, tip, _bStyle, thick * ui);
            rt.DrawLine(tip, tip - dir * 15f * ui + side * 12f * ui, _bStyle, thick * ui);
            rt.DrawLine(tip, tip - dir * 15f * ui - side * 12f * ui, _bStyle, thick * ui);
        }
    }

    private void DisposeRitualGuide() { _guideTitle?.Dispose(); _guideText?.Dispose(); }
}
