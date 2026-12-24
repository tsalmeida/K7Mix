using SkiaSharp;

namespace K7Mix.Core;

/// <summary>
/// A compact cassette drawn from its measurements (IEC 60094-1), sharp at any size: the
/// shell in the tape's colour, the reels behind the window, the trapezoid at the foot.
/// Millimetres from the shell's top left.
/// </summary>
internal static class CassetteShell
{
    public const double Width = CassetteLayout.CassetteWidthMm, Height = CassetteLayout.CassetteHeightMm;
    public const double LabelX = (Width - CassetteLayout.LabelWidthMm) / 2, LabelY = 4.6;

    // Two hubs 42.5 mm apart.
    private const float Middle = (float)(Width / 2), HubY = 31.2f, HubApart = 21.25f, HubRadius = 5.6f;

    /// <summary>A hub's place and size, as parts of the shell's width and height; the radius, of its width.</summary>
    public static (double X, double Y, double Radius) Hub(int way) =>
        ((Middle + way * HubApart) / Width, HubY / Height, HubRadius / Width);

    public static SKPath Outline()
    {
        var path = new SKPath();
        path.AddRoundRect(SKRect.Create(0, 0, (float)Width, (float)Height), 2.6f, 2.6f);
        return path;
    }

    private static SKColor Mix(SKColor a, SKColor b, double t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

    private static SKColor Dark(SKColor c, double t) => Mix(c, new SKColor(8, 8, 12), t);
    private static SKColor Light(SKColor c, double t) => Mix(c, SKColors.White, t);
    private static SKPaint Fill(SKColor c) => new() { Color = c, IsAntialias = true };
    private static SKPaint Pen(SKColor c, float width) => new() { Color = c, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width };

    private static SKPaint Fall(SKColor from, SKColor to, float top, float bottom) => new()
    {
        IsAntialias = true,
        Shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom), [from, to], SKShaderTileMode.Clamp),
    };

    public static void Draw(SKCanvas canvas, SKColor tape)
    {
        var (w, h) = ((float)Width, (float)Height);
        using var shell = Outline();
        canvas.Save();
        canvas.ClipPath(shell, antialias: true);
        canvas.DrawRect(0, 0, w, h, Fall(Light(tape, 0.10), Dark(tape, 0.16), 0, h));

        // The moulded edge: light from above, shade below.
        canvas.DrawRoundRect(0.35f, 0.35f, w - 0.7f, h - 0.7f, 2.3f, 2.3f, Pen(Dark(tape, 0.38), 0.7f));
        canvas.DrawRoundRect(1.0f, 1.0f, w - 2.0f, h - 2.0f, 1.8f, 1.8f, Pen(Light(tape, 0.30), 0.3f));

        // The sunken field the label sits in.
        var field = SKRect.Create(4.6f, 3.6f, w - 9.2f, 42.4f);
        canvas.DrawRoundRect(field, 1.6f, 1.6f, Fall(Dark(tape, 0.14), Light(tape, 0.03), field.Top, field.Bottom));
        canvas.DrawRoundRect(field, 1.6f, 1.6f, Pen(Dark(tape, 0.42), 0.35f));
        canvas.DrawLine(field.Left + 1.6f, field.Bottom + 0.4f, field.Right - 1.6f, field.Bottom + 0.4f, Pen(Light(tape, 0.32), 0.25f));

        // The bridge round the hubs and the window.
        var bridge = SKRect.Create(Middle - HubApart - 10.2f, HubY - 9, 2 * HubApart + 20.4f, 18);
        canvas.DrawRoundRect(bridge, 9, 9, Fall(Dark(tape, 0.50), Dark(tape, 0.30), bridge.Top, bridge.Bottom));
        canvas.DrawRoundRect(bridge, 9, 9, Pen(Dark(tape, 0.62), 0.45f));
        canvas.DrawArc(SKRect.Inflate(bridge, 0.4f, 0.4f), 20, 140, false, Pen(Light(tape, 0.25).WithAlpha(0), 0.2f));

        // The window, the tape wound more on the left.
        var window = SKRect.Create(Middle - 12.6f, HubY - 6, 25.2f, 12);
        canvas.Save();
        using (var pane = new SKPath())
        {
            pane.AddRoundRect(window, 1, 1);
            canvas.ClipPath(pane, antialias: true);
        }
        canvas.DrawRect(window, Fill(new SKColor(206, 200, 188)));
        var brown = new SKColor(58, 38, 30);
        foreach (var (x, radius) in new[] { (Middle - HubApart, 20.5f), (Middle + HubApart, 13.2f) })
        {
            canvas.DrawCircle(x, HubY, radius, Fill(brown));
            for (var r = radius - 0.5f; r > 9; r -= 0.9f) canvas.DrawCircle(x, HubY, r, Pen(Light(brown, 0.16).WithAlpha(90), 0.16f));
            canvas.DrawCircle(x, HubY, radius, Pen(Dark(brown, 0.5), 0.25f));
        }
        for (var i = 0; i <= 10; i++) // the maker's scale
            canvas.DrawRect(Middle - 5 + i - 0.06f, window.Bottom - (i % 5 == 0 ? 2.4f : 1.5f), 0.14f, 3, Fill(new SKColor(255, 255, 255, 190)));
        using (var glare = new SKPath())
        {
            glare.AddPoly([new(window.Left + 4, window.Top), new(window.Left + 11, window.Top), new(window.Left + 5, window.Bottom), new(window.Left - 2, window.Bottom)]);
            canvas.DrawPath(glare, Fill(new SKColor(255, 255, 255, 42)));
        }
        canvas.Restore();
        canvas.DrawRoundRect(window, 1, 1, Pen(Dark(tape, 0.7), 0.5f));

        foreach (var x in new[] { Middle - HubApart, Middle + HubApart }) Hub(canvas, x, tape);

        // The trapezoid over the heads.
        using (var foot = new SKPath())
        {
            foot.AddPoly([new(18.6f, h - 15.2f), new(w - 18.6f, h - 15.2f), new(w - 14.8f, h + 1), new(14.8f, h + 1)]);
            canvas.DrawPath(foot, Fall(Light(tape, 0.16), Dark(tape, 0.10), h - 15.2f, h));
            canvas.DrawPath(foot, Pen(Dark(tape, 0.45), 0.4f));
            canvas.DrawLine(18.9f, h - 14.8f, w - 18.9f, h - 14.8f, Pen(Light(tape, 0.45), 0.3f));
        }
        var hole = Fill(new SKColor(14, 13, 16));
        foreach (var way in new[] { -1, 1 })
        {
            canvas.DrawCircle(Middle + way * 25.2f, h - 5.2f, 2.5f, hole);
            canvas.DrawCircle(Middle + way * 25.2f, h - 5.2f, 2.5f, Pen(Dark(tape, 0.55), 0.35f));
            canvas.DrawRoundRect(SKRect.Create(Middle + way * 15 - 1.9f, h - 7.6f, 3.8f, 3.6f), 0.6f, 0.6f, hole);
        }

        Screw(canvas, Middle, h - 10.4f);
        foreach (var (x, y) in new[] { (2.7f, 2.7f), (w - 2.7f, 2.7f), (3.6f, h - 4.2f), (w - 3.6f, h - 4.2f) }) Screw(canvas, x, y);
        canvas.Restore();
    }

    private static void Hub(SKCanvas canvas, float x, SKColor tape)
    {
        canvas.DrawCircle(x, HubY, HubRadius + 1.1f, Fill(Dark(tape, 0.66)));
        canvas.DrawCircle(x, HubY, HubRadius, Fill(new SKColor(240, 236, 226)));
        canvas.DrawCircle(x, HubY, HubRadius - 1.15f, Fill(new SKColor(22, 20, 24)));
        for (var i = 0; i < 6; i++)
        {
            canvas.Save();
            canvas.RotateDegrees(i * 60 + 12, x, HubY);
            canvas.DrawRect(x - 0.62f, HubY - HubRadius + 0.6f, 1.24f, 2.1f, Fill(new SKColor(240, 236, 226)));
            canvas.Restore();
        }
        canvas.DrawCircle(x, HubY, HubRadius, Pen(new SKColor(120, 114, 104), 0.2f));
    }

    private static void Screw(SKCanvas canvas, float x, float y)
    {
        canvas.DrawCircle(x, y, 1.55f, Fill(new SKColor(70, 70, 76)));
        canvas.DrawCircle(x, y, 1.3f, Fall(new SKColor(226, 226, 230), new SKColor(142, 142, 150), y - 1.3f, y + 1.3f));
        var slot = Pen(new SKColor(62, 62, 68), 0.34f);
        canvas.DrawLine(x - 0.62f, y - 0.62f, x + 0.62f, y + 0.62f, slot);
        canvas.DrawLine(x - 0.62f, y + 0.62f, x + 0.62f, y - 0.62f, slot);
    }
}
