using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using K7Mix.Core;

namespace K7Mix.Views;

/// <summary>The tape itself, in its colours, with its label.</summary>
public sealed class CassetteView : Control
{
    private Bitmap? _tape;

    public CassetteView() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    public void Apply(MixDocument mix)
    {
        try
        {
            var shot = CassetteBox.Tape(mix, 960);
            _tape = TapeArt.ToBitmap(shot.Bgra, shot.Width, shot.Height);
        }
        catch (Exception ex)
        {
            AppLog.Error("Drawing the tape", ex);
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_tape is null) return;
        var size = _tape.Size * Math.Min(Bounds.Width / _tape.Size.Width, Bounds.Height / _tape.Size.Height);
        context.DrawImage(_tape, new Rect(_tape.Size), new Rect(new Point((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2), size));
    }
}
