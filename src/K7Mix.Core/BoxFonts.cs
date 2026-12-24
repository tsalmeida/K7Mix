using System.Text;
using System.Collections.Concurrent;
using SkiaSharp;

namespace K7Mix.Core;

/// <summary>A tape's title face as Skia draws it: one that travels with K7 Mix, or one installed on this computer.</summary>
internal static class BoxFonts
{
    private static readonly ConcurrentDictionary<(string, bool), SKTypeface> Faces = new();
    private static readonly ConcurrentDictionary<(IntPtr, int), SKTypeface> Stand = new();

    public static SKTypeface Face(CassetteFont font, bool heavy) => Faces.GetOrAdd((font.Id, heavy), _ =>
    {
        if (font.Bundled && font.FileName.Length > 0) return Bundled(font.FileName);
        // The house's own face travels too, for the phone.
        if (font.Id == "cooper-hewitt") return Bundled(heavy ? "CooperHewitt-Bold.otf" : "CooperHewitt-Medium.otf");
        if (Named(font.FamilyName, heavy ? "Bold" : "Medium") is { } named) return named;
        var weight = heavy ? SKFontStyleWeight.Bold : SKFontStyleWeight.Medium;
        return SKFontManager.Default.MatchFamily(font.FamilyName, new SKFontStyle(weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)) is { } face
               && face.FamilyName.StartsWith(font.FamilyName.Split(' ')[0], StringComparison.OrdinalIgnoreCase)
            ? face
            : Bundled(CassetteFont.Roboto.FileName);
    });

    /// <summary>
    /// A family's weight by its name. Some faces, Cooper Hewitt among them, number their weights
    /// so that a search by number finds the thinnest.
    /// </summary>
    private static SKTypeface? Named(string family, string style)
    {
        using var set = SKFontManager.Default.GetFontStyles(family);
        for (var i = 0; i < set.Count; i++)
            if (string.Equals(set.GetStyleName(i), style, StringComparison.OrdinalIgnoreCase)) return set.CreateTypeface(i);
        return null;
    }

    private static SKTypeface Bundled(string file)
    {
        using var stream = typeof(BoxFonts).Assembly.GetManifestResourceStream("K7Mix.Core.Fonts." + file)
            ?? throw new MixValidationException($"The title face {file} is missing from K7 Mix.");
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data);
    }

    /// <summary>A pen for this text: the face, or <paramref name="second"/>, or any other that has the letters the face lacks.</summary>
    public static SKFont Pen(SKTypeface face, string text, double size, SKTypeface? second = null)
    {
        if (second is not null && !Writes(face, text) && Writes(second, text)) face = second;
        foreach (var letter in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(letter) || face.ContainsGlyph(letter.Value)) continue;
            face = Stand.GetOrAdd((face.Handle, letter.Value), _ => SKFontManager.Default.MatchCharacter(letter.Value) ?? face);
            break;
        }
        return new SKFont(face, (float)size) { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None, Edging = SKFontEdging.Antialias };
    }

    private static bool Writes(SKTypeface face, string text) =>
        text.EnumerateRunes().All(letter => Rune.IsWhiteSpace(letter) || face.ContainsGlyph(letter.Value));
}
