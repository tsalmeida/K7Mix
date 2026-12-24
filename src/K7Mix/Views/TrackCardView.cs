using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using K7Mix.Core;

namespace K7Mix.Views;

/// <summary>The tracks as the back of the tape prints them. It is paper: nothing on it answers the mouse.</summary>
public sealed class TrackCardView : Control
{
    private const double LargestType = 18, SmallestType = 12, Leading = 1.45, Widest = 760;
    private static IBrush? _grain;
    private MixDocument? _mix;

    public TrackCardView() => IsHitTestVisible = false;

    public void Apply(MixDocument mix)
    {
        _mix = mix;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private static double Row(Typeface face, double type) => Math.Max(type * Leading, TapeArt.Text("Ag", face, type, Brushes.Black).Height * 1.08);

    private static List<TrackCard.Line> Lay(MixDocument mix, Typeface face, double type, double width) =>
        TrackCard.Lay(mix, Math.Max(40, width), s => TapeArt.Text(s, face, type, Brushes.Black).WidthIncludingTrailingWhitespace);

    protected override Size MeasureOverride(Size available)
    {
        if (_mix is null) return default;
        var width = Math.Min(Widest, double.IsInfinity(available.Width) ? Widest : available.Width);
        var face = TapeArt.Face(_mix.Appearance.Font);
        var (type, edge) = TrackCard.Fit(width, LargestType, SmallestType);
        return new Size(width, Lay(_mix, face, type, width - 2 * edge).Count * Row(face, type) + 2 * edge);
    }

    public override void Render(DrawingContext context)
    {
        if (_mix is not { Tracks.Count: > 0 } mix) return;
        var page = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(TapeArt.Colour(mix.Appearance.StickerColor)), page, 2);
        context.FillRectangle(_grain ??= Grain(), page, 2);
        // The card's cut edge, so one in the page's own colour still reads as a card.
        context.DrawRectangle(new Pen(new SolidColorBrush(TapeArt.Colour(mix.Appearance.TextColor), 0.27)), page.Deflate(0.5), 2);

        var face = TapeArt.Face(mix.Appearance.Font);
        var ink = new SolidColorBrush(TapeArt.Colour(mix.Appearance.TextColor), 0.92);
        var (type, edge) = TrackCard.Fit(Bounds.Width, LargestType, SmallestType);
        var (y, row) = (edge, Row(face, type));
        void Print(string text, double x)
        {
            if (text.Length == 0) return;
            var laid = TapeArt.Text(text, face, type, ink);
            context.DrawText(laid, new Point(edge + x, y + (row - laid.Height) / 2));
        }
        foreach (var line in Lay(mix, face, type, Bounds.Width - 2 * edge))
        {
            Print(line.Text, 0);
            Print(line.Dots, line.DotsX);
            Print(line.Time, line.TimeX);
            if (line.Ruled) context.FillRectangle(ink, new Rect(edge, y + row - 3, Bounds.Width - 2 * edge, 1));
            y += row;
        }
    }

    private static IBrush Grain() => new ImageBrush(TapeArt.ToBitmap(TrackCard.Grain(), TrackCard.GrainSize, TrackCard.GrainSize))
    {
        TileMode = TileMode.Tile,
        DestinationRect = new RelativeRect(0, 0, TrackCard.GrainSize, TrackCard.GrainSize, RelativeUnit.Absolute),
    };
}
