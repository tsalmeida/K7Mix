using SkiaSharp;

namespace K7Mix.Core;

/// <summary>
/// Centre-cropping for the box's artwork. The user is never asked to frame a
/// picture: whatever they supply is trimmed on its two longer sides until it has
/// the proportion of the panel it prints on, keeping the middle. Supplying an
/// image already at that proportion is how someone takes control of the framing,
/// because then there is nothing to trim.
/// </summary>
public static class ArtworkCrop
{
    /// <summary>
    /// The part of a <paramref name="width"/> × <paramref name="height"/> picture
    /// that survives a crop to <paramref name="targetAspect"/> (width over height).
    /// Too wide loses the left and right edges, too tall the top and bottom, and an
    /// image already at the target keeps all of itself.
    /// </summary>
    public static Rectangle CenterCrop(int width, int height, double targetAspect)
    {
        if (width <= 0 || height <= 0 || targetAspect <= 0 || double.IsNaN(targetAspect))
            return new Rectangle(0, 0, Math.Max(width, 0), Math.Max(height, 0));

        var current = width / (double)height;
        if (current > targetAspect)
        {
            // Too wide: keep the full height and trim the sides.
            var cropped = (int)Math.Round(height * targetAspect);
            if (cropped < 1) cropped = 1;
            if (cropped > width) cropped = width;
            return new Rectangle((width - cropped) / 2, 0, cropped, height);
        }

        // Too tall (or exact): keep the full width and trim top and bottom.
        var croppedHeight = (int)Math.Round(width / targetAspect);
        if (croppedHeight < 1) croppedHeight = 1;
        if (croppedHeight > height) croppedHeight = height;
        return new Rectangle(0, (height - croppedHeight) / 2, width, croppedHeight);
    }

    /// <summary>The widest a picture is stored: the front of the box at over 450 dots an inch.</summary>
    public const int PrintWidth = 1200;

    /// <summary>
    /// A picture as the package keeps it: no larger than print needs, as JPEG. One
    /// already so is kept byte for byte, so saving again never wears it down. Throws a
    /// validation error naming the file if it cannot be read, because a silently
    /// skipped cover is worse than a refused save.
    /// </summary>
    public static byte[] ForPrint(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw Unreadable(path);
        if (codec.EncodedFormat == SKEncodedImageFormat.Jpeg && codec.Info.Width <= PrintWidth) return File.ReadAllBytes(path);
        using var source = SKImage.FromEncodedData(path) ?? throw Unreadable(path);
        var scale = Math.Min(1, PrintWidth / (double)source.Width);
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var surface = SKSurface.Create(info);
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawImage(source, new SKRect(0, 0, source.Width, source.Height), new SKRect(0, 0, info.Width, info.Height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }

    private static MixValidationException Unreadable(string path) =>
        new($"Artwork could not be read as an image: {Path.GetFileName(path)}");

    /// <summary>A pixel rectangle, so Core does not need a UI framework for one.</summary>
    public readonly record struct Rectangle(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;
    }
}
