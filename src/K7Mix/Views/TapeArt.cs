using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using K7Mix.Core;

namespace K7Mix.Views;

/// <summary>Paints the printed card for <see cref="TapeBox"/> and carries raw pixels to and from Avalonia.</summary>
internal static class TapeArt
{
    private const int CardWidth = 1200;
    private static readonly Uri WalkmanFile = new("avares://K7Mix/Assets/Walkman/" + WalkmanPlate.FileName);

    /// <summary>The games' Walkman is only in builds made beside their material.</summary>
    public static bool HasWalkman { get; } = AssetLoader.Exists(WalkmanFile);

    public static Color Colour(HexColor c) => Color.FromRgb(c.R, c.G, c.B);

    public static string Title(MixDocument mix) => string.IsNullOrWhiteSpace(mix.Title) ? "Untitled mix" : mix.Title;

    public static Typeface Face(CassetteFont font)
    {
        try
        {
            var face = new Typeface(CassetteView.FontFor(font));
            if (FontManager.Current.TryGetGlyphTypeface(face, out _)) return face;
        }
        catch (Exception)
        {
            // A face that will not load must not take the window down.
        }
        return new Typeface(new FontFamily("avares://K7Mix/Assets/Fonts#Roboto"));
    }

    public static FormattedText Text(string text, Typeface face, double size, IBrush ink) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, ink);

    public static TapeBox.Picture Front(MixDocument mix)
    {
        var look = mix.Appearance;
        return Paint((int)Math.Round(CardWidth / TapeBox.FrontAspect), (context, box) =>
        {
            context.FillRectangle(new SolidColorBrush(Colour(look.StickerColor)), box);
            if (Art(look.FrontArtworkPath) is { } art)
            {
                using (art)
                {
                    var scale = Math.Max(box.Width / art.Size.Width, box.Height / art.Size.Height);
                    var part = box.Size / scale;
                    context.DrawImage(art, new Rect(new Point((art.Size.Width - part.Width) / 2, (art.Size.Height - part.Height) / 2), part), box);
                }
            }
            else Fitted(context, Title(mix), Face(look.Font), Colour(look.TextColor), box.Deflate(new Thickness(box.Width * 0.08, box.Height * 0.2)), 0.42);
        });
    }

    public static TapeBox.Picture Spine(MixDocument mix)
    {
        var look = mix.Appearance;
        return Paint((int)Math.Round(CardWidth / TapeBox.SpineAspect), (context, box) =>
        {
            context.FillRectangle(new SolidColorBrush(Colour(look.TapeColor)), box);
            Fitted(context, Title(mix), Face(look.Font), Colour(look.TapeColor.ContrastingInk()), box.Deflate(new Thickness(box.Width * 0.04, box.Height * 0.08)), 0.74);
        });
    }

    private static Bitmap? Art(string? path)
    {
        try { return string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : new Bitmap(path); }
        catch (Exception) { return null; } // an unreadable picture is reported when the mix is saved
    }

    private static void Fitted(DrawingContext context, string text, Typeface face, Color ink, Rect box, double largest)
    {
        var brush = new SolidColorBrush(ink);
        for (var size = box.Height * largest; ; size *= 0.92)
        {
            var laid = Text(text, face, size, brush);
            laid.TextAlignment = TextAlignment.Center;
            var word = text.Split(' ').Max(w => Text(w, face, size, brush).Width);
            laid.MaxTextWidth = Math.Max(1, box.Width);
            if (size > 8 && (laid.Height > box.Height || word > box.Width)) continue;
            context.DrawText(laid, new Point(box.X, box.Center.Y - laid.Height / 2));
            return;
        }
    }

    private static TapeBox.Picture Paint(int height, Action<DrawingContext, Rect> draw)
    {
        using var target = new RenderTargetBitmap(new PixelSize(CardWidth, height));
        using (var context = target.CreateDrawingContext()) draw(context, new Rect(0, 0, CardWidth, height));
        return Pixels(target);
    }

    private static TapeBox.Picture Pixels(Bitmap bitmap)
    {
        var (w, h) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        var pixels = new byte[w * h * 4];
        using var copy = new WriteableBitmap(bitmap.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = copy.Lock();
        bitmap.CopyPixels(buffer, AlphaFormat.Unpremul);
        for (var y = 0; y < h; y++) Marshal.Copy(buffer.Address + y * buffer.RowBytes, pixels, y * w * 4, w * 4);
        return new TapeBox.Picture(pixels, w, h);
    }

    public static Bitmap ToBitmap(byte[] bgra, int width, int height)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = bitmap.Lock();
        for (var y = 0; y < height; y++) Marshal.Copy(bgra, y * width * 4, buffer.Address + y * buffer.RowBytes, width * 4);
        return bitmap;
    }

    private static TapeBox.Picture? _walkman;

    public static Bitmap Walkman(HexColor tape)
    {
        if (_walkman is not { } plate)
        {
            using var stream = AssetLoader.Open(WalkmanFile);
            using var file = new Bitmap(stream);
            _walkman = plate = Pixels(file);
        }
        return ToBitmap(WalkmanPlate.Tint(plate.Bgra, plate.Width, plate.Height, tape), plate.Width, plate.Height);
    }
}
