namespace K7Mix.Core;

/// <summary>
/// Running Wild's cassette plate as raw BGRA pixels, tinted the way the game does it:
/// split on luminance, normalise the dark shell, colour-mod the cream label. It holds
/// no image type of any toolkit, so the desktop and the phones draw the same tape.
/// </summary>
public sealed class CassettePlate
{
    private const int SplitLuma = 130;
    private const int SplitFloor = 42;

    /// <summary>
    /// The artwork ships as an opaque rectangle with a black frame printed around a
    /// shell that has rounded corners. Anything at or below this luminance that can
    /// be reached from the edge of the image is that frame.
    /// </summary>
    private const int FrameLuma = 24;

    private readonly byte[] _pixels;

    /// <summary>
    /// The artwork with its printed frame cleared and cropped away. Both the tint and
    /// the label search work from this, so the normalised label bounds stay in step
    /// with the picture that is actually drawn.
    /// </summary>
    public CassettePlate(byte[] bgra, int width, int height)
    {
        var pixels = (byte[])bgra.Clone();
        ClearFrame(pixels, width, height);
        (_pixels, Width, Height, var left, var top) = Crop(pixels, width, height);
        Label = FindLabel();
        LeftReel = Reel(152.7);
        RightReel = Reel(406.1);

        // Measured on the 560 x 322 artwork: both hubs share a height and a size.
        (double, double, double) Reel(double x) =>
            ((x * width / 560 - left) / Width, (148.7 * height / 322 - top) / Height, 38.5 * width / 560 / Width);
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>The printed sticker, as fractions of the plate's width and height.</summary>
    public (double X, double Y, double Width, double Height) Label { get; }

    /// <summary>A reel's hub: its centre as fractions of the plate, its radius as a fraction of the width.</summary>
    public (double X, double Y, double Radius) LeftReel { get; }

    public (double X, double Y, double Radius) RightReel { get; }

    /// <summary>The plate in this tape's colours: BGRA, not premultiplied, every pixel opaque or empty.</summary>
    public byte[] Tint(HexColor tape, HexColor sticker)
    {
        var shellRef = ReferenceTone(_pixels);
        var result = new byte[_pixels.Length];
        for (var i = 0; i < _pixels.Length; i += 4)
        {
            var b = _pixels[i];
            var g = _pixels[i + 1];
            var r = _pixels[i + 2];
            var a = _pixels[i + 3];
            if (a < 128) continue;
            var luma = (r * 77 + g * 151 + b * 28) >> 8;
            if (luma < SplitLuma)
            {
                var grey = Math.Clamp(luma * 255 / Math.Max(1, shellRef), SplitFloor, 255);
                result[i] = (byte)(grey * tape.B / 255);
                result[i + 1] = (byte)(grey * tape.G / 255);
                result[i + 2] = (byte)(grey * tape.R / 255);
            }
            else
            {
                result[i] = (byte)(b * sticker.B / 255);
                result[i + 1] = (byte)(g * sticker.G / 255);
                result[i + 2] = (byte)(r * sticker.R / 255);
            }
            result[i + 3] = a;
        }
        return result;
    }

    /// <summary>
    /// Finds the printed sticker, not just any bright pixel: the corner mounting
    /// screws are bright too, but they are small and sparse, while the sticker is
    /// a wide, solidly filled band. Only rows that are mostly filled across a wide
    /// span count as the label.
    /// </summary>
    private (double, double, double, double) FindLabel()
    {
        var w = Width;
        var h = Height;
        var pixels = _pixels;
        var minX = w; var minY = h; var maxX = 0; var maxY = 0;
        var top = h * 2 / 5;
        for (var y = 0; y < top; y++)
        {
            var rowMinX = w; var rowMaxX = -1; var count = 0;
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                var a = pixels[i + 3];
                if (a < 128) continue;
                var luma = (pixels[i + 2] * 77 + pixels[i + 1] * 151 + pixels[i] * 28) >> 8;
                if (luma < SplitLuma) continue;
                count++;
                if (x < rowMinX) rowMinX = x;
                if (x > rowMaxX) rowMaxX = x;
            }
            if (rowMaxX < rowMinX) continue;
            var span = rowMaxX - rowMinX + 1;
            if (span < w * 0.3 || count < span * 0.85) continue;
            if (rowMinX < minX) minX = rowMinX;
            if (rowMaxX > maxX) maxX = rowMaxX;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        if (maxX <= minX || maxY <= minY)
            return (0.18, 0.10, 0.64, 0.18);
        return (minX / (double)w, minY / (double)h,
            (maxX - minX) / (double)w, (maxY - minY) / (double)h);
    }

    private static int ReferenceTone(byte[] pixels)
    {
        var hist = new int[256];
        var total = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var a = pixels[i + 3];
            if (a < 128) continue;
            var luma = (pixels[i + 2] * 77 + pixels[i + 1] * 151 + pixels[i] * 28) >> 8;
            if (luma >= SplitLuma) continue;
            hist[luma]++;
            total++;
        }
        if (total == 0) return 180;
        var run = 0;
        var target = (int)(total * 0.97);
        for (var i = 0; i < 256; i++)
        {
            run += hist[i];
            if (run >= target) return Math.Max(i, 1);
        }
        return 180;
    }

    /// <summary>
    /// Clears the printed frame so the shell's own rounded corners become the edge
    /// of the image, by walking inwards from each of the four sides and stopping at
    /// the first pixel that is not frame-black.
    ///
    /// A flood fill is the obvious tool and the wrong one here: the bevel lines
    /// under the shell are as black as the frame and touch it, so a fill runs down
    /// them and eats two diagonal slits out of the cassette. A row scan stops at the
    /// shell instead, and rows that are frame all the way across clear whole, which
    /// is what takes off the top and bottom margins. Scanning the columns as well
    /// would be redundant and would crawl up those same bevel lines where they reach
    /// the bottom edge, so the rows do it alone. Reading the artwork this way also
    /// beats guessing a corner radius.
    /// </summary>
    private static void ClearFrame(byte[] pixels, int w, int h)
    {
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            for (var x = 0; x < w && IsFrame(pixels, row + x); x++) Clear(pixels, row + x);
            for (var x = w - 1; x >= 0 && IsFrame(pixels, row + x); x--) Clear(pixels, row + x);
        }
    }

    /// <summary>
    /// A cleared pixel reads as frame-black again, which is harmless: a scan only
    /// ever re-crosses pixels it has already cleared on its way in.
    /// </summary>
    private static bool IsFrame(byte[] pixels, int p)
    {
        var i = p * 4;
        return ((pixels[i + 2] * 77 + pixels[i + 1] * 151 + pixels[i] * 28) >> 8) <= FrameLuma;
    }

    private static void Clear(byte[] pixels, int p)
    {
        var i = p * 4;
        pixels[i] = 0; pixels[i + 1] = 0; pixels[i + 2] = 0; pixels[i + 3] = 0;
    }

    /// <summary>
    /// Trims the fully transparent margin left by <see cref="ClearFrame"/> so the
    /// shell fills the picture and does not letterbox around empty rows.
    /// </summary>
    private static (byte[], int, int, int, int) Crop(byte[] pixels, int w, int h)
    {
        var minX = w; var minY = h; var maxX = -1; var maxY = -1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (pixels[(y * w + x) * 4 + 3] == 0) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        if (maxX < minX || maxY < minY) return (pixels, w, h, 0, 0);

        var cw = maxX - minX + 1;
        var ch = maxY - minY + 1;
        var cropped = new byte[cw * ch * 4];
        for (var y = 0; y < ch; y++)
            Buffer.BlockCopy(pixels, ((y + minY) * w + minX) * 4, cropped, y * cw * 4, cw * 4);
        return (cropped, cw, ch, minX, minY);
    }
}
