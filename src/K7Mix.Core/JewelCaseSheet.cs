using SkiaSharp;

namespace K7Mix.Core;

/// <summary>
/// The cassette's clear plastic case (Norelco) and the sheet folded into it: back, spine and
/// front in a row, printed side up, the case standing with its spine on the left.
/// Millimetres, from the sheet's own top left.
/// </summary>
public static class JewelCaseSheet
{
    public const double CaseWidth = 69.8, CaseHeight = 109.5, CaseDepth = 16.5;

    public const double Width = 65, Height = 101.5, Spine = 12.5;
    public const double Bleed = 1.5;
    public const double SheetWidth = 2 * Width + Spine;

    public static SKRect Back => SKRect.Create(0, 0, (float)Width, (float)Height);
    public static SKRect SpineFace => SKRect.Create((float)Width, 0, (float)Spine, (float)Height);
    public static SKRect Front => SKRect.Create((float)(Width + Spine), 0, (float)Width, (float)Height);
}
