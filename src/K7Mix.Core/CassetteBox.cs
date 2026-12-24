using SkiaSharp;

namespace K7Mix.Core;

/// <summary>
/// A tape's printed box and its pictures. The front is the front picture; one shaped like a
/// record sleeve lies under the title. The back is the track list, set from the tape itself
/// with dots up to the times. The sides, the lid and the flaps are the tape's colour.
/// </summary>
public static class CassetteBox
{
    /// <summary>Raw pixels, not premultiplied, for apps whose toolkit is not Skia.</summary>
    public readonly record struct Picture(byte[] Bgra, int Width, int Height);

    /// <summary>The width over the height of <see cref="Pair"/>.</summary>
    public const double Aspect = 1.38;

    /// <summary>A front picture narrower than this covers the whole front; a wider one is a sleeve.</summary>
    public const double SleeveAspect = 0.8;

    private const double W = CassetteBoxDieline.Width, H = CassetteBoxDieline.Height, D = CassetteBoxDieline.Depth;
    private const double LabelWidth = CassetteLayout.LabelWidthMm, LabelHeight = CassetteLayout.LabelHeightMm;
    private const double StripeMm = 0.9;

    private sealed class Look(MixDocument mix) : IDisposable
    {
        public readonly MixDocument Mix = mix;
        public readonly SKColor Tape = Ink(mix.Appearance.TapeColor), Paper = Ink(mix.Appearance.StickerColor), Text = Ink(mix.Appearance.TextColor);
        public readonly SKColor OnTape = Ink(mix.Appearance.TapeColor.ContrastingInk());
        public readonly SKColor[] Stripes = mix.Appearance.Stripes.Count > 0
            ? [.. mix.Appearance.Stripes.Select(Ink)] : [Ink(mix.Appearance.TapeColor), Ink(mix.Appearance.TextColor)];
        public readonly SKTypeface Heavy = BoxFonts.Face(mix.Appearance.Font, true), Plain = BoxFonts.Face(mix.Appearance.Font, false);
        public readonly SKImage? Front = Load(mix.Appearance.FrontArtworkPath), Back = Load(mix.Appearance.BackArtworkPath), Logo = Load(mix.Appearance.LogoPath);
        public readonly string Title = string.IsNullOrWhiteSpace(mix.Title) ? "Untitled mix" : mix.Title.Trim();

        private static SKImage? Load(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            using var data = SKData.Create(path);
            return data is null ? null : SKImage.FromEncodedData(data);
        }

        public void Dispose() { Front?.Dispose(); Back?.Dispose(); Logo?.Dispose(); }
    }

    private static SKColor Ink(HexColor c) => new(c.R, c.G, c.B);
    private static readonly SKSamplingOptions Fine = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static SKRect Box(double x, double y, double w, double h) => SKRect.Create((float)x, (float)y, (float)w, (float)h);
    private static SKPaint Fill(SKColor colour) => new() { Color = colour, IsAntialias = true };

    // ---- The faces, each in millimetres from its own top left ----

    private static void DrawFront(SKCanvas canvas, Look look, double above)
    {
        if (look.Front is { } art && art.Width / (double)art.Height < SleeveAspect)
        {
            Cover(canvas, art, Box(0, -above, W, H + above));
            return;
        }
        canvas.DrawRect(Box(0, -above, W, H + above), Fill(look.Paper));
        var sleeve = look.Front is null ? 0 : Math.Min(W * look.Front.Height / look.Front.Width, H * 0.68);
        var foot = H - sleeve;
        if (look.Front is not null)
        {
            Cover(canvas, look.Front, Box(0, foot, W, sleeve));
            Stripes(canvas, look, 0, foot - look.Stripes.Length * StripeMm, W);
            foot -= look.Stripes.Length * StripeMm;
        }
        var top = CassetteBoxDieline.Notch + 1; // below the thumb notch
        if (look.Logo is { } logo)
        {
            var height = 7.0;
            Within(canvas, logo, Box(W / 2 - 12, top, 24, height));
            top += height + 1;
        }
        var subtitle = look.Mix.Subtitle.Trim();
        var room = foot - top - 2.5 - (subtitle.Length > 0 ? 5 : 0);
        Fitted(canvas, look.Title, look.Heavy, look.Text, Box(5, top, W - 10, room), 15);
        if (subtitle.Length > 0) Fitted(canvas, subtitle, look.Plain, look.Text, Box(5, foot - 7.5, W - 10, 4.6), 3.7);
        if (look.Front is null) Stripes(canvas, look, 0, H - 10, W);
    }

    private static void DrawBack(SKCanvas canvas, Look look, double below)
    {
        canvas.DrawRect(Box(0, 0, W, H + below), Fill(look.Paper));
        if (look.Back is { } art)
        {
            Cover(canvas, art, Box(0, 0, W, H + below));
            canvas.DrawRect(Box(0, 0, W, H + below), Fill(look.Paper.WithAlpha(222)));
        }
        const double edge = 4;
        Fitted(canvas, look.Title, look.Heavy, look.Text, Box(edge, 3.5, W - 2 * edge, 10), 5.4);
        Stripes(canvas, look, 0, 15, W);
        var top = 15 + look.Stripes.Length * StripeMm + 2.5;

        // The foot: the mark, and whose music it is.
        var foot = H - 3.5;
        var credit = look.Mix.License.Trim();
        if (credit.Length > 0 || look.Logo is not null)
        {
            const double high = 6.5;
            foot -= high;
            var left = edge;
            if (look.Logo is { } logo)
            {
                Within(canvas, logo, Box(edge, foot, 11, high));
                left += 13;
            }
            if (credit.Length > 0) Fitted(canvas, credit, BoxFonts.Face(CassetteFont.Roboto, false), look.Text, Box(left, foot, W - edge - left, high), 1.9, SKTextAlign.Left);
            foot -= 2.5;
        }
        DrawTracks(canvas, look, Box(edge, top, W - 2 * edge, foot - top));
    }

    /// <summary>The track list: the largest type at which every line fits.</summary>
    private static void DrawTracks(SKCanvas canvas, Look look, SKRect room)
    {
        if (look.Mix.Tracks.Count == 0) return;
        for (var size = 3.1; ; size *= 0.97)
        {
            double Measure(string s) { using var pen = BoxFonts.Pen(look.Plain, s, size); return pen.MeasureText(s); }
            var lines = TrackCard.Lay(look.Mix, room.Width, Measure);
            var row = size * (size < 2.2 ? 1.2 : 1.34); // a long list sits closer rather than smaller
            var height = lines.Sum(l => Tall(l) * row);
            var turned = lines.Count(l => !l.Heading && l.Time.Length == 0); // a title that takes two lines
            if (size > 1.5 && (height > room.Height || (turned > 0 && size > 1.95))) continue;

            // A short list breathes, up to a point.
            row *= Math.Clamp(room.Height / height, 1, 1.28);
            using var ink = Fill(look.Text);
            double y = room.Top;
            foreach (var line in lines)
            {
                var high = Tall(line) * row;
                var baseline = (float)(y + high / 2 + size * 0.34);
                void Print(string text, double x)
                {
                    if (text.Length == 0) return;
                    using var pen = BoxFonts.Pen(line.Heading ? look.Heavy : look.Plain, text, size);
                    canvas.DrawText(text, (float)(room.Left + x), baseline, SKTextAlign.Left, pen, ink);
                }
                Print(line.Text, 0);
                Print(line.Dots, line.DotsX);
                Print(line.Time, line.TimeX);
                if (line.Ruled) canvas.DrawRect(Box(room.Left, y + high - 0.45, room.Width, 0.18), ink);
                y += high;
            }
            return;
        }

        static double Tall(TrackCard.Line line) => line is { Heading: true, Text: "" } ? 0.5 : line.Ruled ? 1.35 : 1;
    }

    private static void DrawSide(SKCanvas canvas, Look look)
    {
        canvas.DrawRect(Box(-0.2, 0, D + 0.4, H), Fill(look.Tape));
        canvas.Save();
        canvas.Translate((float)D, 0);
        canvas.RotateDegrees(90); // read from the top down, as a spine is
        for (var i = 0; i < look.Stripes.Length; i++) StripePiece(canvas, look, i, Box(5 + i * 1.6, 0, 1.6, D));
        var from = 5 + look.Stripes.Length * 1.6 + 3;
        var to = H - 4.0;
        if (look.Logo is { } logo)
        {
            Within(canvas, logo, Box(to - 13, 2.6, 13, D - 5.2));
            to -= 16;
        }
        Fitted(canvas, look.Title, look.Heavy, look.OnTape, Box(from, 1.5, to - from, D - 3), 6.4, SKTextAlign.Left, oneLine: true);
        canvas.Restore();
    }

    private static void DrawEnd(SKCanvas canvas, Look look, bool named)
    {
        canvas.DrawRect(Box(-CassetteBoxDieline.Bleed, -0.2, W + 2 * CassetteBoxDieline.Bleed, D + 0.4), Fill(look.Tape));
        if (named) Fitted(canvas, look.Title, look.Heavy, look.OnTape, Box(4, 1.5, W - 8, D - 3), 5.6, oneLine: true);
    }

    private static void DrawLabel(SKCanvas canvas, Look look, char side)
    {
        canvas.DrawRect(Box(0, 0, LabelWidth, LabelHeight), Fill(look.Paper));
        Stripes(canvas, look, 0, LabelHeight - look.Stripes.Length * StripeMm, LabelWidth);
        var high = LabelHeight - look.Stripes.Length * StripeMm;
        Fitted(canvas, side.ToString(), look.Heavy, look.Text, Box(3, 1, 9, high - 2), 8);
        Fitted(canvas, look.Title, look.Heavy, look.Text, Box(14, 1, LabelWidth - 28, high - 2), 7);
    }

    // ---- The sheet ----

    /// <summary>The whole box, flat, in millimetres from the piece's top left, printed to the bleed.</summary>
    private static void DrawSheet(SKCanvas canvas, Look look)
    {
        void On(BoxPanel panel, Action draw)
        {
            var face = CassetteBoxDieline.Face(panel);
            canvas.Save();
            canvas.Translate(face.Left, face.Top);
            draw();
            canvas.Restore();
        }
        canvas.Save();
        using (var printed = CassetteBoxDieline.Printed()) canvas.ClipPath(printed, antialias: true);
        canvas.DrawRect(Box(-5, -5, CassetteBoxDieline.SheetWidth + 10, CassetteBoxDieline.SheetHeight + 10), Fill(look.Tape));
        On(BoxPanel.Back, () => DrawBack(canvas, look, CassetteBoxDieline.Bleed));
        On(BoxPanel.Front, () => DrawFront(canvas, look, CassetteBoxDieline.Bleed));
        On(BoxPanel.Left, () => DrawSide(canvas, look));
        On(BoxPanel.Right, () => DrawSide(canvas, look));
        On(BoxPanel.Top, () =>
        {
            canvas.RotateDegrees(180, (float)(W / 2), (float)(D / 2)); // it folds over from the back
            DrawEnd(canvas, look, true);
        });
        On(BoxPanel.Bottom, () => DrawEnd(canvas, look, false));
        canvas.Restore();
    }

    public const double PaperWidthMm = 297, PaperHeightMm = 210;

    /// <summary>What a home printer cannot reach at the paper's edge.</summary>
    public const double PrinterMarginMm = 4.2;

    private const double Between = 9;
    private const double SheetX = (PaperWidthMm - CassetteBoxDieline.SheetWidth - Between - LabelWidth) / 2;
    private const double SheetY = (PaperHeightMm - 8 - CassetteBoxDieline.SheetHeight) / 2;

    /// <summary>Everything printed, on the A4 page: the box with its bleed, and the two labels.</summary>
    public static (double Left, double Top, double Right, double Bottom) PrintedArea => (
        SheetX - CassetteBoxDieline.Bleed, SheetY - CassetteBoxDieline.Bleed,
        SheetX + CassetteBoxDieline.SheetWidth + Between + LabelWidth, SheetY + CassetteBoxDieline.SheetHeight + CassetteBoxDieline.Bleed);

    /// <summary>The box and the cassette's two labels on one A4 page on its side, at their real size.</summary>
    public static byte[] Pdf(MixDocument mix)
    {
        using var look = new Look(mix);
        using var output = new MemoryStream();
        const float point = 72 / 25.4f;
        using (var document = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata { Title = look.Title, Creator = "K7 Mix", RasterDpi = 300, EncodingQuality = 88 }))
        {
            var canvas = document.BeginPage((float)PaperWidthMm * point, (float)PaperHeightMm * point);
            canvas.Scale(point);
            canvas.Save();
            canvas.Translate((float)SheetX, (float)SheetY);
            DrawSheet(canvas, look);
            Lines(canvas);
            canvas.Restore();
            for (var i = 0; i < 2; i++)
            {
                canvas.Save();
                canvas.Translate((float)(SheetX + CassetteBoxDieline.SheetWidth + Between), (float)(SheetY + CassetteBoxDieline.Tuck + CassetteBoxDieline.Depth + i * (LabelHeight + 8)));
                DrawLabel(canvas, look, (char)('A' + i));
                using var cut = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.2f, Color = new SKColor(128, 128, 128), IsAntialias = true };
                canvas.DrawRect(Box(0, 0, LabelWidth, LabelHeight), cut);
                canvas.Restore();
            }
            var words = "Print at actual size (100 %), on card stock if you can. Cut along the outline, fold along the lines inside it, and glue the long flap behind the side it meets.";
            using var pen = BoxFonts.Pen(BoxFonts.Face(CassetteFont.Roboto, false), words, 2.6);
            canvas.DrawText(words, (float)(PaperWidthMm / 2), (float)(PaperHeightMm - 7), SKTextAlign.Center, pen, Fill(new SKColor(110, 110, 110)));
            document.EndPage();
            document.Close();
        }
        return output.ToArray();
    }

    /// <summary>Where to cut and fold, faint enough that the folded box still looks like a box.</summary>
    private static void Lines(SKCanvas canvas)
    {
        using var outline = CassetteBoxDieline.Outline();
        var (folds, notch) = CassetteBoxDieline.Lines();
        using (folds) using (notch)
        {
            foreach (var (colour, shift) in new[] { (new SKColor(255, 255, 255, 80), 0.12f), (new SKColor(0, 0, 0, 95), 0f) })
            {
                using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.2f, Color = colour, IsAntialias = true };
                canvas.Save();
                canvas.Translate(shift, shift);
                canvas.DrawPath(outline, pen);
                canvas.DrawPath(notch, pen);
                canvas.DrawPath(folds, pen);
                canvas.Restore();
            }
        }
    }

    // ---- The pictures ----

    /// <summary>One face, square on.</summary>
    public static byte[] FacePng(MixDocument mix, BoxPanel panel, double pixelsPerMm)
    {
        using var look = new Look(mix);
        using var image = Paint(panel is BoxPanel.Left or BoxPanel.Right ? D : W, panel is BoxPanel.Top or BoxPanel.Bottom ? D : H, pixelsPerMm, canvas => DrawFace(canvas, look, panel));
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void DrawFace(SKCanvas canvas, Look look, BoxPanel panel)
    {
        switch (panel)
        {
            case BoxPanel.Front: DrawFront(canvas, look, 0); break;
            case BoxPanel.Back: DrawBack(canvas, look, 0); break;
            case BoxPanel.Left or BoxPanel.Right: DrawSide(canvas, look); break;
            default: DrawEnd(canvas, look, panel == BoxPanel.Top); break;
        }
    }

    private static SKImage Paint(double widthMm, double heightMm, double k, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo((int)Math.Ceiling(widthMm * k), (int)Math.Ceiling(heightMm * k), SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Scale((float)k);
        draw(surface.Canvas);
        return surface.Snapshot();
    }

    /// <summary>The closed box alone, in 3D, on nothing.</summary>
    public static byte[] ShotWebp(MixDocument mix, int width, bool back = false)
    {
        const double margin = 7;
        var (w, h) = ShotSize();
        return Webp(mix, width, w + 2 * margin, h + 2 * margin, (canvas, look, k) => DrawShot(canvas, look, margin, margin, k, back));
    }

    /// <summary>The cassette alone.</summary>
    public static byte[] TapeWebp(MixDocument mix, int width) =>
        Webp(mix, width, CassetteShell.Width + 10, CassetteShell.Height + 10, (canvas, look, _) => DrawTape(canvas, look, 5, 4));

    /// <summary>The box in 3D with its cassette standing before it.</summary>
    public static byte[] PairWebp(MixDocument mix, int width) => Webp(mix, width, PairWidth, PairHeight, DrawPair);

    /// <summary>The same as raw pixels.</summary>
    public static Picture Pair(MixDocument mix, int width)
    {
        using var look = new Look(mix);
        var k = width / PairWidth;
        using var image = Paint(PairWidth, PairHeight, k, canvas => DrawPair(canvas, look, k));
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        image.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
        return new Picture(bitmap.Bytes, info.Width, info.Height);
    }

    private static byte[] Webp(MixDocument mix, int width, double widthMm, double heightMm, Action<SKCanvas, Look, double> draw)
    {
        using var look = new Look(mix);
        var k = width / widthMm;
        using var image = Paint(widthMm, heightMm, k, canvas => draw(canvas, look, k));
        using var data = image.Encode(SKEncodedImageFormat.Webp, 88);
        return data.ToArray();
    }

    private const double PairHeight = 132, PairWidth = PairHeight * Aspect;

    private static void DrawPair(SKCanvas canvas, Look look, double k)
    {
        var (_, h) = ShotSize();
        DrawShot(canvas, look, 7, 6, k, false);
        DrawTape(canvas, look, PairWidth - CassetteShell.Width - 7, 6 + h - CassetteShell.Height + 2);
    }

    // The tuck boxes' packshot: a parallel projection, the box turned 28° and seen 16° from above.
    private static readonly double Yaw = 28 * Math.PI / 180, Pitch = 16 * Math.PI / 180;
    private static readonly SKPoint Across = new((float)Math.Cos(Yaw), (float)(Math.Sin(Yaw) * Math.Sin(Pitch)));
    private static readonly SKPoint Away = new((float)Math.Sin(Yaw), (float)(-Math.Cos(Yaw) * Math.Sin(Pitch)));
    private static readonly SKPoint Down = new(0, (float)Math.Cos(Pitch));

    private static (double Width, double Height) ShotSize() => (Across.X * W + Away.X * D, -Away.Y * D + Across.Y * W + Down.Y * H);

    private static void DrawShot(SKCanvas canvas, Look look, double x, double y, double k, bool back)
    {
        var origin = new SKPoint((float)x, (float)(y - Away.Y * D));
        SKPoint At(double across, double away, double down) => new(
            (float)(origin.X + Across.X * across + Away.X * away),
            (float)(origin.Y + Across.Y * across + Away.Y * away + Down.Y * down));

        using (var whole = new SKPath())
        {
            whole.AddPoly([At(0, 0, 0), At(0, D, 0), At(W, D, 0), At(W, D, H), At(W, 0, H), At(0, 0, H)]);
            Shadow(canvas, whole);
        }
        foreach (var (panel, corner, along, down, w, h, shade) in new[]
                 {
                     (back ? BoxPanel.Back : BoxPanel.Front, At(0, 0, 0), Across, Down, W, H, SKColors.Transparent),
                     (BoxPanel.Left, At(W, 0, 0), Away, Down, D, H, new SKColor(0, 0, 0, 62)),
                     (BoxPanel.Top, At(0, D, 0), Across, new SKPoint(-Away.X, -Away.Y), W, D, new SKColor(255, 255, 255, 34)),
                 })
        {
            // Drawn square on at twice the size first, so its small type is as clean as its edges.
            using var face = Paint(w, h, k * 2, c => DrawFace(c, look, panel));
            canvas.Save();
            canvas.Concat(new SKMatrix(along.X, down.X, corner.X, along.Y, down.Y, corner.Y, 0, 0, 1));
            var place = Box(0, 0, w, h);
            using var soft = new SKPaint { IsAntialias = true };
            canvas.DrawImage(face, Box(0, 0, face.Width, face.Height), place, Fine, soft);
            if (shade.Alpha > 0) canvas.DrawRect(place, Fill(shade));
            canvas.Restore();
        }
        using var fold = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.25f, Color = new SKColor(255, 255, 255, 80) };
        canvas.DrawLine(At(0, 0, 0), At(W, 0, 0), fold);
        canvas.DrawLine(At(W, 0, 0), At(W, 0, H), fold);
    }

    private static void DrawTape(SKCanvas canvas, Look look, double x, double y)
    {
        canvas.Save();
        canvas.Translate((float)x, (float)y);
        using (var outline = CassetteShell.Outline()) Shadow(canvas, outline);
        CassetteShell.Draw(canvas, look.Tape);
        canvas.Translate((float)CassetteShell.LabelX, (float)CassetteShell.LabelY);
        using (var sticker = new SKPath())
        {
            sticker.AddRoundRect(Box(0, 0, LabelWidth, LabelHeight), 0.8f, 0.8f);
            canvas.ClipPath(sticker, antialias: true);
        }
        DrawLabel(canvas, look, 'A');
        canvas.Restore();
    }

    private static void Shadow(SKCanvas canvas, SKPath shape)
    {
        using var filter = SKImageFilter.CreateDropShadowOnly(1.1f, 2.2f, 2.1f, 2.1f, new SKColor(0, 0, 0, 120));
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.Black, ImageFilter = filter };
        canvas.DrawPath(shape, paint);
    }

    // ---- Hands ----

    private static void Stripes(SKCanvas canvas, Look look, double x, double y, double width)
    {
        for (var i = 0; i < look.Stripes.Length; i++) StripePiece(canvas, look, i, Box(x, y + i * StripeMm, width, StripeMm));
    }

    private static void StripePiece(SKCanvas canvas, Look look, int i, SKRect place)
    {
        // No hairline of the paper between two stripes.
        place.Inflate(0.02f, 0.02f);
        canvas.DrawRect(place, new SKPaint { Color = look.Stripes[i] });
    }

    private static void Cover(SKCanvas canvas, SKImage art, SKRect place)
    {
        var part = ArtworkCrop.CenterCrop(art.Width, art.Height, place.Width / (double)place.Height);
        canvas.DrawImage(art, new SKRect(part.X, part.Y, part.Right, part.Bottom), place, Fine);
    }

    private static void Within(SKCanvas canvas, SKImage art, SKRect room)
    {
        var scale = Math.Min(room.Width / art.Width, room.Height / art.Height);
        canvas.DrawImage(art, new SKRect(0, 0, art.Width, art.Height),
            SKRect.Create(room.MidX - art.Width * scale / 2, room.MidY - art.Height * scale / 2, art.Width * scale, art.Height * scale), Fine);
    }

    /// <summary>Text as large as fits the room, on as many lines as that takes, in its middle.</summary>
    private static void Fitted(SKCanvas canvas, string text, SKTypeface face, SKColor colour, SKRect room, double largest,
        SKTextAlign align = SKTextAlign.Center, bool oneLine = false)
    {
        for (var size = largest; ; size *= 0.96)
        {
            using var pen = BoxFonts.Pen(face, text, size);
            var lines = oneLine ? [text] : TrackCard.Wrap(text, room.Width, s => pen.MeasureText(s), out var broken) is var laid && broken && size > 1 ? null : laid;
            var metrics = pen.Metrics;
            var (up, low) = (-metrics.Ascent, metrics.Descent);
            var row = Math.Min(size * 1.12, up + low);
            if (size > 0.8 && (lines is null || lines.Count * row > room.Height || lines.Max(l => pen.MeasureText(l)) > room.Width)) continue;
            var capital = metrics.CapHeight > 0 ? metrics.CapHeight : size * 0.7;
            var first = room.MidY - (lines!.Count - 1) * row / 2 + capital / 2;
            using var ink = Fill(colour);
            for (var i = 0; i < lines.Count; i++)
                canvas.DrawText(lines[i], align == SKTextAlign.Center ? room.MidX : room.Left, (float)(first + i * row), align, pen, ink);
            return;
        }
    }
}
