using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using K7Mix.Core;

namespace K7Mix.Views;

/// <summary>Letters the printed tracks and carries raw pixels to and from Avalonia.</summary>
internal static class TapeArt
{
    private static readonly Uri WalkmanFile = new("avares://K7Mix/Assets/Walkman/" + WalkmanPlate.FileName);

    /// <summary>The games' Walkman is only in builds made beside their material.</summary>
    public static bool HasWalkman { get; } = AssetLoader.Exists(WalkmanFile);

    public static Color Colour(HexColor c) => Color.FromRgb(c.R, c.G, c.B);

    public static Typeface Face(CassetteFont font)
    {
        try
        {
            var face = new Typeface(FontFor(font));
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

    /// <summary>
    /// A bundled face comes from the app's assets; a standard Logarktos face is
    /// the one installed on this computer, with Roboto behind it when it is not.
    /// </summary>
    private static FontFamily FontFor(CassetteFont font) => font.Id switch
    {
        "cousine" => new FontFamily("avares://K7Mix/Assets/TitleFonts#Cousine"),
        "rock-salt" => new FontFamily("avares://K7Mix/Assets/TitleFonts#Rock Salt"),
        "fixedsys" => new FontFamily("avares://K7Mix/Assets/TitleFonts#Fixedsys Excelsior"),
        _ when !font.Bundled => new FontFamily($"{font.ScreenFamily ?? font.FamilyName}, avares://K7Mix/Assets/Fonts#Roboto"),
        _ => new FontFamily("avares://K7Mix/Assets/Fonts#Roboto"),
    };

    private static CassetteBox.Picture Pixels(Bitmap bitmap)
    {
        var (w, h) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        var pixels = new byte[w * h * 4];
        using var copy = new WriteableBitmap(bitmap.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = copy.Lock();
        bitmap.CopyPixels(buffer, AlphaFormat.Unpremul);
        for (var y = 0; y < h; y++) Marshal.Copy(buffer.Address + y * buffer.RowBytes, pixels, y * w * 4, w * 4);
        return new CassetteBox.Picture(pixels, w, h);
    }

    public static Bitmap ToBitmap(byte[] bgra, int width, int height)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = bitmap.Lock();
        for (var y = 0; y < height; y++) Marshal.Copy(bgra, y * width * 4, buffer.Address + y * buffer.RowBytes, width * 4);
        return bitmap;
    }

    private static CassetteBox.Picture? _walkman;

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
