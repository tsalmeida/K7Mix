using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using K7Mix.Core;

namespace K7Mix.Views;

/// <summary>The tape's plastic case, the cassette, or the Walkman playing it. The reels of the last two turn with the tape.</summary>
public sealed class BoxView : Control
{
    private const double SecondsPerTurn = 3.2;

    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private MixDocument _mix = new();
    private string _drawn = "";
    private int _order;
    private Bitmap? _box, _tape, _walkman;
    private HexColor? _walkmanTape;
    private TapeFace _face;
    private bool _playing, _framing;
    private double _angle;
    private TimeSpan? _last;

    public BoxView()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        _settle.Tick += (_, _) => { _settle.Stop(); Redraw(); };
    }

    public TapeFace Face
    {
        get => _face;
        set { _face = value; InvalidateVisual(); Turn(); }
    }

    private bool Turns => _playing && _face != TapeFace.Case;

    public bool Playing
    {
        set { if (_playing == value) return; _playing = value; Turn(); }
    }

    /// <summary>One of the Walkman's own keys was pressed. A click anywhere else is the button's round this.</summary>
    public event Action<WalkmanKey>? KeyPressed;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_face != TapeFace.Walkman || _walkman is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var place = Place(_walkman);
        var at = e.GetPosition(this);
        if (!place.Contains(at) || WalkmanPlate.KeyAt((at.X - place.X) / place.Width, (at.Y - place.Y) / place.Height) is not { } key) return;
        e.Handled = true;
        KeyPressed?.Invoke(key);
    }

    private Rect Place(Bitmap picture)
    {
        var size = picture.Size * Math.Min(Bounds.Width / picture.Size.Width, Bounds.Height / picture.Size.Height);
        return new Rect(new Point((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2), size);
    }

    /// <summary>Takes the mix as it is now. While it is being typed in, the case waits for a pause.</summary>
    public void Apply(MixDocument mix, bool now)
    {
        _mix = mix;
        _settle.Stop();
        if (now) Redraw(); else _settle.Start();
    }

    private async void Redraw()
    {
        var look = _mix.Appearance;
        var key = string.Join("\n", _mix.Title, look.Font.Id, look.TextColor, look.TapeColor, look.StickerColor, look.FrontArtworkPath,
            look.BackArtworkPath, look.LogoPath, _mix.Subtitle, _mix.License, string.Join(",", look.Stripes),
            look.BrandFont?.Id, string.Join(",", look.BrandWords), _mix.SideALabel, _mix.SideBLabel, _mix.SideBStartTrack,
            string.Join("\n", _mix.Tracks.Select(t => $"{t.Title}\t{t.TapeSpan}\t{t.Unlisted}")));
        if (key == _drawn) return;
        _drawn = key;
        var order = ++_order;
        try
        {
            if (TapeArt.HasWalkman && _walkmanTape != look.TapeColor)
            {
                _walkman = TapeArt.Walkman(look.TapeColor);
                _walkmanTape = look.TapeColor;
            }
            var mix = _mix.Clone();
            var tape = CassetteBox.Tape(mix, 960);
            _tape = TapeArt.ToBitmap(tape.Bgra, tape.Width, tape.Height);
            InvalidateVisual();
            var shot = await Task.Run(() => CassetteBox.Cases(mix, 960));
            if (order != _order) return; // the mix changed meanwhile
            _box = TapeArt.ToBitmap(shot.Bgra, shot.Width, shot.Height);
            InvalidateVisual();
        }
        catch (Exception ex)
        {
            AppLog.Error("Drawing the case", ex);
        }
    }

    private void Turn()
    {
        if (_framing || !Turns || TopLevel.GetTopLevel(this) is not { } top) return;
        _framing = true;
        _last = null;
        top.RequestAnimationFrame(Frame);
    }

    private void Frame(TimeSpan now)
    {
        if (!Turns || TopLevel.GetTopLevel(this) is not { } top) { _framing = false; return; }
        if (_last is { } last) _angle = (_angle - (now - last).TotalSeconds * 360 / SecondsPerTurn) % 360; // tape plays anticlockwise
        _last = now;
        InvalidateVisual();
        top.RequestAnimationFrame(Frame);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // the whole area takes the click
        var (picture, reels) = _face switch
        {
            TapeFace.Tape => (_tape, new[] { CassetteBox.LeftHub, CassetteBox.RightHub }),
            TapeFace.Walkman => (_walkman, [WalkmanPlate.LeftReel, WalkmanPlate.RightReel]),
            _ => (_box, []),
        };
        if (picture is null) return;
        var place = Place(picture);
        context.DrawImage(picture, new Rect(picture.Size), place);
        foreach (var (x, y, radius) in reels)
        {
            var hub = new Point(place.X + x * place.Width, place.Y + y * place.Height);
            var r = radius * place.Width;
            var turn = Matrix.CreateTranslation(-hub.X, -hub.Y) * Matrix.CreateRotation(_angle * Math.PI / 180) * Matrix.CreateTranslation(hub.X, hub.Y);
            using (context.PushTransform(turn))
            using (context.PushGeometryClip(new EllipseGeometry(new Rect(hub.X - r, hub.Y - r, 2 * r, 2 * r))))
                context.DrawImage(picture, new Rect(picture.Size), place);
        }
    }
}
