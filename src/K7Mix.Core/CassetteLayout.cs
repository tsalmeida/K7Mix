namespace K7Mix.Core;

/// <summary>The cassette's own sizes, in millimetres. Its plastic case is <see cref="JewelCaseSheet"/>, the card box round that <see cref="CassetteBoxDieline"/>.</summary>
public static class CassetteLayout
{
    // IEC 60094-1.
    public const double CassetteWidthMm = 100.4;
    public const double CassetteHeightMm = 63.8;
    public const double CassetteThicknessMm = 12.0;

    /// <summary>The paper label: the strip above the hubs, clear of the window on every shell.</summary>
    public const double LabelWidthMm = 89.0;
    public const double LabelHeightMm = 16.0;
}
