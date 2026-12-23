using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using K7Mix.Core;

namespace K7Mix.Views;

/// <summary>Puts the shared <see cref="CassettePlate"/> on Avalonia bitmaps.</summary>
internal static class CassetteRenderer
{
    private static CassettePlate? _plate;
    private static Vector _dpi;

    public static Bitmap Render(MixDocument mix)
    {
        var plate = Source();
        var pixels = plate.Tint(mix.Appearance.TapeColor, mix.Appearance.StickerColor);
        var dest = new WriteableBitmap(
            new PixelSize(plate.Width, plate.Height), _dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var fb = dest.Lock();
        for (var y = 0; y < plate.Height; y++)
            Marshal.Copy(pixels, y * plate.Width * 4, fb.Address + y * fb.RowBytes, plate.Width * 4);
        return dest;
    }

    /// <summary>The plate's width divided by its height, once cropped.</summary>
    public static double AspectRatio() => Source().Width / (double)Source().Height;

    public static Rect LabelBounds()
    {
        var label = Source().Label;
        return new Rect(label.X, label.Y, label.Width, label.Height);
    }

    private static CassettePlate Source()
    {
        if (_plate is not null) return _plate;
        using var stream = AssetLoader.Open(new Uri("avares://K7Mix/Assets/Cassette/TT-Cassette-Tape.png"));
        var bmp = new Bitmap(stream);
        var w = bmp.PixelSize.Width;
        var h = bmp.PixelSize.Height;
        var pixels = new byte[w * h * 4];
        using (var buffer = new WriteableBitmap(
                   bmp.PixelSize, bmp.Dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul))
        {
            using var fb = buffer.Lock();
            bmp.CopyPixels(new PixelRect(0, 0, w, h), fb.Address, fb.RowBytes * h, fb.RowBytes);
            for (var y = 0; y < h; y++)
                Marshal.Copy(fb.Address + y * fb.RowBytes, pixels, y * w * 4, w * 4);
        }
        _dpi = bmp.Dpi;
        _plate = new CassettePlate(pixels, w, h);
        return _plate;
    }
}
