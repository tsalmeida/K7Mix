using SkiaSharp;

namespace K7Mix.Core;

public enum BoxPanel { Front, Back, Left, Right, Top, Bottom }

/// <summary>
/// The card box the cassette's plastic case slides into, as one piece, built like the tuck boxes Eidokanon lays out
/// (<c>TuckBoxDieline</c>): left side, back, right side and front in a row with the glue flap
/// after the front, the lid above the back, the bottom below the front, a tuck flap on each,
/// dust flaps above and below both sides, and a thumb notch in the front's top edge.
/// Millimetres from the piece's own top left.
/// </summary>
public static class CassetteBoxDieline
{
    // Inside: the plastic case, 69.8 × 109.5 × 16.5 mm, with room to slide.
    public const double Width = 71, Height = 111, Depth = 17.5;
    public const double Glue = 11, Tuck = 13, Dust = 17, Notch = 7;
    public const double Bleed = 1.5, Safe = 3;

    public const double FrontAspect = Width / Height;
    public const double SheetWidth = 2 * Depth + 2 * Width + Glue;
    public const double SheetHeight = Height + 2 * Depth + 2 * Tuck;

    private const double FaceTop = Tuck + Depth, FaceBottom = FaceTop + Height;
    private const double BackX = Depth, RightX = BackX + Width, FrontX = RightX + Depth, GlueX = FrontX + Width;

    public static SKRect Face(BoxPanel panel) => panel switch
    {
        BoxPanel.Left => At(0, FaceTop, Depth, Height),
        BoxPanel.Back => At(BackX, FaceTop, Width, Height),
        BoxPanel.Right => At(RightX, FaceTop, Depth, Height),
        BoxPanel.Front => At(FrontX, FaceTop, Width, Height),
        BoxPanel.Top => At(BackX, Tuck, Width, Depth),
        _ => At(FrontX, FaceBottom, Width, Depth),
    };

    public static IReadOnlyList<SKPoint[]> Flaps { get; } =
    [
        Points((GlueX, FaceTop), (GlueX + Glue, FaceTop + 3), (GlueX + Glue, FaceBottom - 3), (GlueX, FaceBottom)),
        TuckFlap(BackX, Tuck, -1),
        TuckFlap(FrontX, FaceBottom + Depth, 1),
        DustFlap(0, FaceTop, -1, true),
        DustFlap(0, FaceBottom, 1, true),
        DustFlap(RightX, FaceTop, -1, false),
        DustFlap(RightX, FaceBottom, 1, false),
    ];

    /// <summary>The outline to cut, without the notch.</summary>
    public static SKPath Outline()
    {
        var whole = new SKPath();
        foreach (var panel in Enum.GetValues<BoxPanel>())
        {
            using var face = new SKPath();
            face.AddRect(Face(panel));
            whole.Op(face, SKPathOp.Union, whole);
        }
        foreach (var flap in Flaps)
        {
            using var piece = new SKPath();
            piece.AddPoly(flap);
            whole.Op(piece, SKPathOp.Union, whole);
        }
        return whole;
    }

    /// <summary>The outline grown by the bleed: nothing is printed past it.</summary>
    public static SKPath Printed()
    {
        var outline = Outline();
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)(2 * Bleed), StrokeJoin = SKStrokeJoin.Round };
        using var edge = new SKPath();
        // Worked out large, where Skia's curve tolerance is far below a tenth of a millimetre.
        outline.Transform(SKMatrix.CreateScale(50, 50));
        pen.StrokeWidth *= 50;
        pen.GetFillPath(outline, edge);
        outline.Op(edge, SKPathOp.Union, outline);
        outline.Transform(SKMatrix.CreateScale(0.02f, 0.02f));
        return outline;
    }

    /// <summary>The folds, and the thumb notch to cut.</summary>
    public static (SKPath Folds, SKPath Notch) Lines()
    {
        var folds = new SKPath();
        void Fold(double x0, double y0, double x1, double y1) { folds.MoveTo((float)x0, (float)y0); folds.LineTo((float)x1, (float)y1); }
        foreach (var x in new[] { BackX, RightX, FrontX, GlueX }) Fold(x, FaceTop, x, FaceBottom);
        Fold(0, FaceTop, FrontX, FaceTop);
        Fold(0, FaceBottom, Depth, FaceBottom);
        Fold(RightX, FaceBottom, GlueX, FaceBottom);
        Fold(BackX, Tuck, RightX, Tuck);
        Fold(FrontX, FaceBottom + Depth, GlueX, FaceBottom + Depth);
        var notch = new SKPath();
        var middle = FrontX + Width / 2;
        notch.AddArc(new SKRect((float)(middle - Notch), (float)(FaceTop - Notch), (float)(middle + Notch), (float)(FaceTop + Notch)), 0, 180);
        return (folds, notch);
    }

    private static SKRect At(double x, double y, double w, double h) => SKRect.Create((float)x, (float)y, (float)w, (float)h);

    private static SKPoint[] Points(params (double X, double Y)[] points) =>
        points.Select(p => new SKPoint((float)p.X, (float)p.Y)).ToArray();

    private static SKPoint[] TuckFlap(double x, double edge, int way)
    {
        const double r = 2;
        var far = edge + way * Tuck;
        var points = new List<(double, double)> { (x, edge) };
        for (var i = 0; i <= 8; i++)
        {
            var a = i / 8.0 * Math.PI / 2;
            points.Add((x + r - r * Math.Cos(a), far - way * r + way * r * Math.Sin(a)));
        }
        for (var i = 0; i <= 8; i++)
        {
            var a = i / 8.0 * Math.PI / 2;
            points.Add((x + Width - r + r * Math.Sin(a), far - way * r + way * r * Math.Cos(a)));
        }
        points.Add((x + Width, edge));
        return Points([.. points]);
    }

    private static SKPoint[] DustFlap(double x, double edge, int way, bool mirror)
    {
        // Narrower at its free end, more so beside the panel it would catch on.
        var (a, b) = mirror ? (3.5, 1.5) : (1.5, 3.5);
        return Points((x, edge), (x + a, edge + way * Dust), (x + Depth - b, edge + way * Dust), (x + Depth, edge));
    }
}
