using SkiaSharp;

namespace K7Mix.Core;

/// <summary>
/// What is printed for a tape, and its pictures: the sheet folded into the clear plastic case, the
/// cassette's labels, and the card box the case slides into. The front is the front picture; one
/// shaped like a record sleeve lies under the title. The back is the track list, set from the tape
/// itself with dots up to the times. The spine, the sides, the lid and the flaps are the tape's colour.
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
        public readonly SKTypeface? Brand = mix.Appearance.BrandFont is { } brand ? BoxFonts.Face(brand, true) : null;

        /// <summary>The small print: the maker's face when there is one, so that no third face is seen.</summary>
        public SKTypeface Small(CassetteFont otherwise) => BoxFonts.Face(Mix.Appearance.BrandFont ?? otherwise, false);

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

    /// <param name="paper">What is covered: the face and its bleed.</param>
    private static void DrawFront(SKCanvas canvas, Look look, double w, double h, SKRect paper, double notch)
    {
        if (look.Front is { } art && art.Width / (double)art.Height < SleeveAspect)
        {
            Cover(canvas, art, paper);
            return;
        }
        canvas.DrawRect(paper, Fill(look.Paper));
        var sleeve = look.Front is null ? 0 : Math.Min(w * look.Front.Height / look.Front.Width, h * 0.68);
        var foot = h - sleeve;
        if (look.Front is not null)
        {
            Cover(canvas, look.Front, new SKRect(paper.Left, (float)foot, paper.Right, paper.Bottom));
            Stripes(canvas, look, paper.Left, foot - look.Stripes.Length * StripeMm, paper.Width);
            foot -= look.Stripes.Length * StripeMm;
        }
        var top = notch > 0 ? notch + 1 : 4; // below the thumb notch
        if (look.Logo is { } logo)
        {
            var height = 7.0;
            Within(canvas, logo, Box(w / 2 - 12, top, 24, height));
            top += height + 1;
        }
        var subtitle = look.Mix.Subtitle.Trim();
        var room = foot - top - 2.5 - (subtitle.Length > 0 ? 5 : 0);
        Name(canvas, look, look.Text, Box(5, top, w - 10, room), 15);
        if (subtitle.Length > 0) Fitted(canvas, subtitle, look.Small(look.Mix.Appearance.Font), look.Text, Box(5, foot - 7.5, w - 10, 4.6), 3.7, second: look.Heavy);
        if (look.Front is null) Stripes(canvas, look, paper.Left, h - 10, paper.Width);
    }

    private static void DrawBack(SKCanvas canvas, Look look, double w, double h, SKRect paper)
    {
        canvas.DrawRect(paper, Fill(look.Paper));
        if (look.Back is { } art)
        {
            Cover(canvas, art, paper);
            canvas.DrawRect(paper, Fill(look.Paper.WithAlpha(222)));
        }
        const double edge = 4;
        Name(canvas, look, look.Text, Box(edge, 3, w - 2 * edge, 11), 5.4);
        Stripes(canvas, look, paper.Left, 15, paper.Width);
        var top = 15 + look.Stripes.Length * StripeMm + 2.5;

        // The foot: the mark, and whose music it is.
        var foot = h - 3.5;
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
            if (credit.Length > 0) Fitted(canvas, credit, look.Small(CassetteFont.Roboto), look.Text, Box(left, foot, w - edge - left, high), 1.9, SKTextAlign.Left);
            foot -= 2.5;
        }
        DrawTracks(canvas, look, Box(edge, top, w - 2 * edge, foot - top));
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

    /// <summary>A spine <paramref name="h"/> high and <paramref name="d"/> deep.</summary>
    private static void DrawSide(SKCanvas canvas, Look look, double h, double d, double bleed = 0)
    {
        canvas.DrawRect(Box(-0.2, -bleed, d + 0.4, h + 2 * bleed), Fill(look.Tape));
        canvas.Save();
        canvas.Translate((float)d, 0);
        canvas.RotateDegrees(90); // read from the top down, as a spine is
        for (var i = 0; i < look.Stripes.Length; i++) StripePiece(canvas, look, i, Box(5 + i * 1.6, 0, 1.6, d));
        var from = 5 + look.Stripes.Length * 1.6 + 3;
        var to = h - 4.0;
        if (look.Logo is { } logo)
        {
            Within(canvas, logo, Box(to - 13, 2.4, 13, d - 4.8));
            to -= 16;
        }
        Name(canvas, look, look.OnTape, Box(from, 1.5, to - from, d - 3), 6.4, SKTextAlign.Left, oneLine: true);
        canvas.Restore();
    }

    private static void DrawEnd(SKCanvas canvas, Look look, bool named)
    {
        canvas.DrawRect(Box(-CassetteBoxDieline.Bleed, -0.2, W + 2 * CassetteBoxDieline.Bleed, D + 0.4), Fill(look.Tape));
        if (named) Name(canvas, look, look.OnTape, Box(4, 1.5, W - 8, D - 3), 5.6, oneLine: true);
    }

    private static void DrawLabel(SKCanvas canvas, Look look, char side)
    {
        canvas.DrawRect(Box(0, 0, LabelWidth, LabelHeight), Fill(look.Paper));
        Stripes(canvas, look, 0, LabelHeight - look.Stripes.Length * StripeMm, LabelWidth);
        var high = LabelHeight - look.Stripes.Length * StripeMm;
        Fitted(canvas, side.ToString(), look.Brand ?? look.Heavy, look.Text, Box(3, 1, 9, high - 2), 8);
        Name(canvas, look, look.Text, Box(14, 1, LabelWidth - 28, high - 2), 7);
    }

    // ---- The case's sheet ----

    /// <summary>Back, spine and front in a row, from the sheet's top left, printed to the bleed.</summary>
    private static void DrawInsert(SKCanvas canvas, Look look)
    {
        const double b = JewelCaseSheet.Bleed;
        void On(SKRect face, Action draw)
        {
            canvas.Save();
            canvas.Translate(face.Left, face.Top);
            draw();
            canvas.Restore();
        }
        On(JewelCaseSheet.Back, () => DrawBack(canvas, look, JewelCaseSheet.Width, JewelCaseSheet.Height, Box(-b, -b, JewelCaseSheet.Width + b, JewelCaseSheet.Height + 2 * b)));
        On(JewelCaseSheet.Front, () => DrawFront(canvas, look, JewelCaseSheet.Width, JewelCaseSheet.Height, Box(0, -b, JewelCaseSheet.Width + b, JewelCaseSheet.Height + 2 * b), 0));
        On(JewelCaseSheet.SpineFace, () => DrawSide(canvas, look, JewelCaseSheet.Height, JewelCaseSheet.Spine, b));
    }

    // ---- The box ----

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
        On(BoxPanel.Back, () => DrawBack(canvas, look, W, H, Box(0, 0, W, H + CassetteBoxDieline.Bleed)));
        On(BoxPanel.Front, () => DrawFront(canvas, look, W, H, Box(0, -CassetteBoxDieline.Bleed, W, H + CassetteBoxDieline.Bleed), CassetteBoxDieline.Notch));
        On(BoxPanel.Left, () => DrawSide(canvas, look, H, D));
        On(BoxPanel.Right, () => DrawSide(canvas, look, H, D));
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
    private const double BoxX = (PaperWidthMm - CassetteBoxDieline.SheetWidth) / 2;
    private const double BoxY = (PaperHeightMm - 8 - CassetteBoxDieline.SheetHeight) / 2;
    private const double InsertX = (PaperWidthMm - JewelCaseSheet.SheetWidth - Between - LabelWidth) / 2;
    private const double InsertY = (PaperHeightMm - 8 - JewelCaseSheet.Height) / 2;

    /// <summary>Everything printed on the box's A4 page, with its bleed.</summary>
    public static (double Left, double Top, double Right, double Bottom) PrintedArea => (
        BoxX - CassetteBoxDieline.Bleed, BoxY - CassetteBoxDieline.Bleed,
        BoxX + CassetteBoxDieline.SheetWidth + CassetteBoxDieline.Bleed, BoxY + CassetteBoxDieline.SheetHeight + CassetteBoxDieline.Bleed);

    /// <summary>The same for the page with the case's sheet and the two labels.</summary>
    public static (double Left, double Top, double Right, double Bottom) InsertPrintedArea => (
        InsertX - JewelCaseSheet.Bleed, InsertY - JewelCaseSheet.Bleed,
        InsertX + JewelCaseSheet.SheetWidth + Between + LabelWidth, InsertY + JewelCaseSheet.Height + JewelCaseSheet.Bleed);

    /// <summary>The case's sheet with the cassette's two labels, and the box, each on an A4 page on its side at its real size.</summary>
    public static byte[] Pdf(MixDocument mix, bool insert = true, bool box = true)
    {
        using var look = new Look(mix);
        using var output = new MemoryStream();
        using (var document = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata { Title = look.Title, Creator = "K7 Mix", RasterDpi = 300, EncodingQuality = 88 }))
        {
            if (insert) Page(document, "Print at actual size (100 %). Cut along the outline, and fold back on both sides of the spine.", canvas => DrawInsertPage(canvas, look));
            if (box) Page(document, "Print at actual size (100 %), on card stock if you can. Cut along the outline, fold along the lines inside it, and glue the long flap behind the side it meets.", canvas =>
            {
                canvas.Translate((float)BoxX, (float)BoxY);
                DrawSheet(canvas, look);
                Lines(canvas);
            });
            document.Close();
        }
        return output.ToArray();
    }

    private static void Page(SKDocument document, string words, Action<SKCanvas> draw)
    {
        const float point = 72 / 25.4f;
        var canvas = document.BeginPage((float)PaperWidthMm * point, (float)PaperHeightMm * point);
        canvas.Scale(point);
        canvas.Save();
        draw(canvas);
        canvas.Restore();
        using var pen = BoxFonts.Pen(BoxFonts.Face(CassetteFont.Roboto, false), words, 2.6);
        canvas.DrawText(words, (float)(PaperWidthMm / 2), (float)(PaperHeightMm - 7), SKTextAlign.Center, pen, Fill(new SKColor(110, 110, 110)));
        document.EndPage();
    }

    private static void DrawInsertPage(SKCanvas canvas, Look look)
    {
        using var cut = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.2f, Color = new SKColor(128, 128, 128), IsAntialias = true };
        canvas.Save();
        canvas.Translate((float)InsertX, (float)InsertY);
        DrawInsert(canvas, look);
        canvas.DrawRect(Box(0, 0, JewelCaseSheet.SheetWidth, JewelCaseSheet.Height), cut);
        // The folds are marked past the edge only: they would show on the spine.
        foreach (var x in new[] { JewelCaseSheet.Width, JewelCaseSheet.Width + JewelCaseSheet.Spine })
        foreach (var (from, to) in new[] { (-5.0, -2.0), (JewelCaseSheet.Height + 2, JewelCaseSheet.Height + 5) })
            canvas.DrawLine((float)x, (float)from, (float)x, (float)to, cut);
        canvas.Restore();
        for (var i = 0; i < 2; i++)
        {
            canvas.Save();
            canvas.Translate((float)(InsertX + JewelCaseSheet.SheetWidth + Between), (float)(InsertY + i * (LabelHeight + 8)));
            DrawLabel(canvas, look, (char)('A' + i));
            canvas.DrawRect(Box(0, 0, LabelWidth, LabelHeight), cut);
            canvas.Restore();
        }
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
            case BoxPanel.Front: DrawFront(canvas, look, W, H, Box(0, 0, W, H), CassetteBoxDieline.Notch); break;
            case BoxPanel.Back: DrawBack(canvas, look, W, H, Box(0, 0, W, H)); break;
            case BoxPanel.Left or BoxPanel.Right: DrawSide(canvas, look, H, D); break;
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

    /// <summary>The cassette square on, edge to edge, as raw pixels.</summary>
    public static Picture Tape(MixDocument mix, int width) =>
        Raw(mix, width, CassetteShell.Width, CassetteShell.Height, (canvas, look, _) => DrawTape(canvas, look, 0, 0, shadow: false));

    /// <summary>The cassette's shape, and where its hubs are, as parts of its width and height.</summary>
    public const double TapeAspect = CassetteShell.Width / CassetteShell.Height;

    public static (double X, double Y, double Radius) LeftHub => CassetteShell.Hub(-1);
    public static (double X, double Y, double Radius) RightHub => CassetteShell.Hub(1);

    /// <summary>The plastic case with its folded sheet, alone.</summary>
    public static byte[] CaseWebp(MixDocument mix, int width, bool back = false) =>
        Webp(mix, width, JewelCaseShot.Size.Width, JewelCaseShot.Size.Height, (canvas, look, k) => DrawCase(canvas, look, 0, 0, k, back));

    /// <summary>The case with its cassette standing before it.</summary>
    public static byte[] PairWebp(MixDocument mix, int width) => Webp(mix, width, PairWidth, PairHeight, DrawPair);

    /// <summary>The same as raw pixels.</summary>
    public static Picture Pair(MixDocument mix, int width) => Raw(mix, width, PairWidth, PairHeight, DrawPair);

    /// <summary>The case from its front and from its back, side by side.</summary>
    public static Picture Cases(MixDocument mix, int width) => Raw(mix, width, CasesWidth, JewelCaseShot.Size.Height, (canvas, look, k) =>
    {
        DrawCase(canvas, look, 0, 0, k, false);
        DrawCase(canvas, look, JewelCaseShot.Size.Width, 0, k, true);
    });

    /// <summary>The case from its front, as raw pixels.</summary>
    public static Picture Case(MixDocument mix, int width) =>
        Raw(mix, width, JewelCaseShot.Size.Width, JewelCaseShot.Size.Height, (canvas, look, k) => DrawCase(canvas, look, 0, 0, k, false));

    /// <summary>The width over the height of <see cref="Case"/>.</summary>
    public static double CaseAspect => JewelCaseShot.Size.Width / JewelCaseShot.Size.Height;

    /// <summary>The width over the height of <see cref="Cases"/>.</summary>
    public static double CasesAspect => CasesWidth / JewelCaseShot.Size.Height;

    private static double CasesWidth => 2 * JewelCaseShot.Size.Width;

    private static Picture Raw(MixDocument mix, int width, double widthMm, double heightMm, Action<SKCanvas, Look, double> draw)
    {
        using var look = new Look(mix);
        var k = width / widthMm;
        using var image = Paint(widthMm, heightMm, k, canvas => draw(canvas, look, k));
        return Pixels(image);
    }

    private static Picture Pixels(SKImage image)
    {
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

    private static readonly double PairHeight = JewelCaseShot.Size.Height, PairWidth = PairHeight * Aspect;

    private static void DrawPair(SKCanvas canvas, Look look, double k)
    {
        DrawCase(canvas, look, 0, 0, k, false);
        DrawTape(canvas, look, PairWidth - CassetteShell.Width - 5, PairHeight - CassetteShell.Height - 9);
    }

    /// <summary>Folds the sheet into the case. Its faces are painted at twice the size, so that their small type stays clean.</summary>
    private static void DrawCase(SKCanvas canvas, Look look, double x, double y, double k, bool back)
    {
        const double w = JewelCaseSheet.Width, h = JewelCaseSheet.Height;
        using var face = Paint(w, h, k * 2, c =>
        {
            if (back) DrawBack(c, look, w, h, Box(0, 0, w, h)); else DrawFront(c, look, w, h, Box(0, 0, w, h), 0);
        });
        using var spine = Paint(JewelCaseSheet.Spine, h, k * 2, c => DrawSide(c, look, h, JewelCaseSheet.Spine));
        var shot = JewelCaseShot.Render(Pixels(face), Pixels(spine), k, back);
        using var image = SKImage.FromPixelCopy(new SKImageInfo(shot.Width, shot.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul), shot.Bgra);
        canvas.DrawImage(image, Box(0, 0, shot.Width, shot.Height), Box(x, y, shot.Width / k, shot.Height / k), Fine);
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

    private static void DrawTape(SKCanvas canvas, Look look, double x, double y, bool shadow = true)
    {
        canvas.Save();
        canvas.Translate((float)x, (float)y);
        if (shadow) using (var outline = CassetteShell.Outline()) Shadow(canvas, outline);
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

    /// <summary>
    /// The title. With a maker's face, the maker's words at its ends are set in it: beside the rest
    /// on one line, with capitals as tall, or small above and below it.
    /// </summary>
    private static void Name(SKCanvas canvas, Look look, SKColor colour, SKRect room, double largest, SKTextAlign align = SKTextAlign.Center, bool oneLine = false)
    {
        var (lead, middle, tail) = BrandedTitle.Split(look.Title, look.Mix.Appearance.BrandWords);
        if (look.Brand is not { } brand || lead.Length + tail.Length == 0)
        {
            Fitted(canvas, look.Title, look.Heavy, colour, room, largest, align, oneLine);
            return;
        }
        if (middle.Length == 0)
        {
            Fitted(canvas, look.Title, brand, colour, room, largest, align, oneLine);
            return;
        }
        static double Capital(SKFont pen, double size) => pen.Metrics.CapHeight > 0 ? pen.Metrics.CapHeight : size * 0.7;
        using var ink = Fill(colour);
        for (var size = largest; ; size *= 0.96)
        {
            using var main = BoxFonts.Pen(look.Heavy, middle, size);
            var tall = Capital(main, size);
            if (oneLine)
            {
                using var before = Side(lead);
                using var after = Side(tail);
                SKFont Side(string words)
                {
                    var pen = BoxFonts.Pen(brand, words, size, look.Heavy);
                    pen.Size *= (float)(tall / Capital(pen, size));
                    return pen;
                }
                SKFont[] pens = [before, main, after];
                var gap = size * 0.28;
                var widths = new[] { lead, middle, tail }.Select((t, i) => t.Length == 0 ? 0 : (double)pens[i].MeasureText(t)).ToArray();
                var whole = widths.Sum() + gap * (widths.Count(w => w > 0) - 1);
                if (size > 0.8 && (whole > room.Width || main.Metrics.Descent - main.Metrics.Ascent > room.Height * 1.15)) continue;
                var x = align == SKTextAlign.Center ? room.MidX - whole / 2 : room.Left;
                foreach (var (text, i) in new[] { lead, middle, tail }.Select((t, i) => (t, i)))
                {
                    if (text.Length == 0) continue;
                    canvas.DrawText(text, (float)x, (float)(room.MidY + tall / 2), SKTextAlign.Left, pens[i], ink);
                    x += widths[i] + gap;
                }
                return;
            }
            // Each end in its own pen: a word the maker's face cannot write does not take the maker's name with it.
            using var above = BoxFonts.Pen(brand, lead.ToUpperInvariant(), Math.Min(size * 0.46, largest * 0.42), look.Heavy);
            using var below = BoxFonts.Pen(brand, tail.ToUpperInvariant(), above.Size, look.Heavy);
            var low = Capital(above, above.Size);
            var lines = TrackCard.Wrap(middle, room.Width, s => main.MeasureText(s), out var broken);
            var row = size * 1.02;
            var space = Math.Max(low * 0.75, main.Metrics.Descent * 0.9); // clear of the tails of the letters above
            var height = tall + (lines.Count - 1) * row + (lead.Length > 0 ? low + low * 0.75 : 0) + (tail.Length > 0 ? low + space : 0);
            double Wide(string s, SKFont pen) => pen.MeasureText(s.ToUpperInvariant()) + low * 0.16 * (s.Length - 1);
            if (size > 0.8 && (broken || height > room.Height || lines.Max(l => main.MeasureText(l)) > room.Width || Wide(lead, above) > room.Width || Wide(tail, below) > room.Width)) continue;
            var y = room.MidY - height / 2;
            void Small(string text, double baseline, SKFont pen)
            {
                var x = room.MidX - Wide(text, pen) / 2;
                foreach (var letter in text.ToUpperInvariant())
                {
                    var one = letter.ToString();
                    canvas.DrawText(one, (float)x, (float)baseline, SKTextAlign.Left, pen, ink);
                    x += pen.MeasureText(one) + low * 0.16;
                }
            }
            if (lead.Length > 0) { Small(lead, y + low, above); y += low * 1.75; }
            y += tall;
            foreach (var line in lines)
            {
                canvas.DrawText(line, room.MidX, (float)y, SKTextAlign.Center, main, ink);
                y += row;
            }
            if (tail.Length > 0) Small(tail, y - row + space + low, below);
            return;
        }
    }

    /// <summary>Text as large as fits the room, on as many lines as that takes, in its middle.</summary>
    private static void Fitted(SKCanvas canvas, string text, SKTypeface face, SKColor colour, SKRect room, double largest,
        SKTextAlign align = SKTextAlign.Center, bool oneLine = false, SKTypeface? second = null)
    {
        for (var size = largest; ; size *= 0.96)
        {
            using var pen = BoxFonts.Pen(face, text, size, second);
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
