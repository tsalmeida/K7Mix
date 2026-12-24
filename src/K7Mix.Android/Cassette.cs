using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using K7Mix.Core;

namespace K7Mix.Droid;

/// <summary>The cassette in a tape's colours, with its title on the sticker: the desktop's plate.</summary>
internal static class Cassette
{
    private static readonly Dictionary<(HexColor, HexColor), Bitmap> Tinted = [];
    private static CassettePlate? _plate;

    public static CassettePlate Plate => _plate ??= Load();

    public static Bitmap Tint(MixAppearance look)
    {
        var key = (look.TapeColor, look.StickerColor);
        if (Tinted.TryGetValue(key, out var ready)) return ready;
        return Tinted[key] = Picture(Plate.Tint(look.TapeColor, look.StickerColor), Plate.Width, Plate.Height);
    }

    /// <summary>The whole cassette as one still picture, for the notification and the lock screen.</summary>
    public static Bitmap Picture(MixDocument mix, int width)
    {
        var height = width * Plate.Height / Plate.Width;
        var picture = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(picture);
        canvas.DrawBitmap(Tint(mix.Appearance), null, new RectF(0, 0, width, height), new Paint(PaintFlags.FilterBitmap));
        DrawTitle(canvas, mix, 0, 0, width, height);
        return picture;
    }

    public static void DrawTitle(Canvas canvas, MixDocument mix, float x, float y, float width, float height)
    {
        var label = Plate.Label;
        var box = new RectF(x + (float)label.X * width, y + (float)label.Y * height,
            x + (float)(label.X + label.Width) * width, y + (float)(label.Y + label.Height) * height);
        box.Inset(box.Width() * 0.04f, box.Height() * 0.06f);
        DrawFitted(canvas, Title(mix), mix.Appearance.Font, Colour(mix.Appearance.TextColor), box, 0.72f);
    }

    /// <summary>Text centred in a box, in the largest size that fits it on one line, or on two when one is too small.</summary>
    public static void DrawFitted(Canvas canvas, string text, CassetteFont font, Color ink, RectF box, float largest)
    {
        using var paint = new TextPaint(PaintFlags.AntiAlias) { Color = ink };
        paint.SetTypeface(Face(font));
        StaticLayout layout;
        var size = box.Height() * largest;
        while (true)
        {
            paint.TextSize = size;
            layout = StaticLayout.Builder.Obtain(text, 0, text.Length, paint, Math.Max(1, (int)box.Width()))
                .SetAlignment(Layout.Alignment.AlignCenter!)!.SetIncludePad(false)!.Build()!;
            var words = text.Split(' ').Max(w => paint.MeasureText(w));
            if (size <= 6 || layout.Height <= box.Height() && words <= box.Width()) break;
            size *= 0.92f;
        }
        canvas.Save();
        canvas.ClipRect(box);
        canvas.Translate(box.Left, box.CenterY() - layout.Height / 2f);
        layout.Draw(canvas);
        canvas.Restore();
    }

    public static string Title(MixDocument mix) => string.IsNullOrWhiteSpace(mix.Title) ? "Untitled mix" : mix.Title;

    public static Color Colour(HexColor c) => Color.Rgb(c.R, c.G, c.B);

    /// <summary>The four faces that travel with the app. Any other is only on the computer: Roboto stands in, as in the games.</summary>
    public static Typeface Face(CassetteFont font)
    {
        var file = font.Bundled && font.FileName.Length > 0 ? font.FileName : CassetteFont.Roboto.FileName;
        if (Faces.TryGetValue(file, out var face)) return face;
        return Faces[file] = Typeface.CreateFromAsset(Android.App.Application.Context.Assets, file) ?? Typeface.Default!;
    }

    private static readonly Dictionary<string, Typeface> Faces = [];

    public static Bitmap Asset(string name)
    {
        using var stream = Android.App.Application.Context.Assets!.Open(name);
        return BitmapFactory.DecodeStream(stream, null, new BitmapFactory.Options { InScaled = false })!;
    }

    /// <summary>A picture's pixels. The picture is done with.</summary>
    public static TapeBox.Picture Pixels(Bitmap picture)
    {
        var colours = new int[picture.Width * picture.Height];
        picture.GetPixels(colours, 0, picture.Width, 0, 0, picture.Width, picture.Height);
        var bgra = new byte[colours.Length * 4];
        Buffer.BlockCopy(colours, 0, bgra, 0, bgra.Length); // ARGB integers lie in memory as B, G, R, A
        var pixels = new TapeBox.Picture(bgra, picture.Width, picture.Height);
        picture.Recycle();
        return pixels;
    }

    public static Bitmap Picture(byte[] bgra, int width, int height)
    {
        var colours = new int[width * height];
        Buffer.BlockCopy(bgra, 0, colours, 0, bgra.Length);
        return Bitmap.CreateBitmap(colours, width, height, Bitmap.Config.Argb8888!)!;
    }

    private static CassettePlate Load()
    {
        var plate = Pixels(Asset("TT-Cassette-Tape.png"));
        return new CassettePlate(plate.Bgra, plate.Width, plate.Height);
    }
}

/// <summary>The cassette on the page. Its reels turn while the tape plays.</summary>
internal class CassetteView(Context context, double tallest = 1) : View(context)
{
    private const float SecondsPerTurn = 3.2f;
    private readonly Paint _picture = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
    private readonly Paint _reel = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
    private MixDocument? _mix;
    private Bitmap? _plate;
    protected bool Turning => _turning;
    private bool _turning;
    private long _last;
    private float _angle;
    private double _tallest = tallest;

    protected virtual double Aspect => Cassette.Plate.Width / (double)Cassette.Plate.Height;
    protected virtual (double X, double Y, double Radius)[] Reels => [Cassette.Plate.LeftReel, Cassette.Plate.RightReel];
    protected virtual Bitmap Plate(MixDocument mix) => Cassette.Tint(mix.Appearance);
    protected virtual void Letter(Canvas canvas, MixDocument mix, float x, float y, float width, float height) =>
        Cassette.DrawTitle(canvas, mix, x, y, width, height);

    /// <summary>The picture has to be made again, for the view has another shape.</summary>
    protected void Renew()
    {
        _plate = _mix is null ? null : Plate(_mix);
        Invalidate();
    }

    /// <summary>The most of the screen's height it may take.</summary>
    public double Tallest
    {
        set
        {
            if (_tallest == value) return;
            _tallest = value;
            RequestLayout();
        }
    }

    public void Show(MixDocument? mix, bool turning)
    {
        if (!ReferenceEquals(mix, _mix))
        {
            _mix = mix;
            _plate = mix is null ? null : Plate(mix);
            _angle = 0;
        }
        if (turning && !_turning) _last = SystemClock.UptimeMillis();
        _turning = turning;
        Invalidate();
    }

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        var width = MeasureSpec.GetSize(widthSpec);
        var height = Math.Min(width / Aspect, Resources!.DisplayMetrics!.HeightPixels * _tallest);
        SetMeasuredDimension(width, (int)height);
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_mix is null || _plate is null) return;
        var width = Math.Min(Width, Height * _plate.Width / (float)_plate.Height);
        var height = width * _plate.Height / _plate.Width;
        var x = (Width - width) / 2;
        var y = (Height - height) / 2;
        canvas.DrawBitmap(_plate, null, new RectF(x, y, x + width, y + height), _picture);

        if (_turning)
        {
            var now = SystemClock.UptimeMillis();
            _angle = (_angle - (now - _last) * 360f / (SecondsPerTurn * 1000)) % 360; // tape plays anticlockwise
            _last = now;
        }
        using (var shader = new BitmapShader(_plate, Shader.TileMode.Clamp!, Shader.TileMode.Clamp!))
        using (var place = new Matrix())
        {
            place.SetScale(width / _plate.Width, height / _plate.Height);
            place.PostTranslate(x, y);
            shader.SetLocalMatrix(place);
            _reel.SetShader(shader);
            foreach (var (cx, cy, radius) in Reels)
            {
                var (px, py) = (x + (float)cx * width, y + (float)cy * height);
                canvas.Save();
                canvas.Rotate(_angle, px, py);
                canvas.DrawCircle(px, py, (float)radius * width, _reel);
                canvas.Restore();
            }
            _reel.SetShader(null);
        }
        Letter(canvas, _mix, x, y, width, height);
        if (_turning) PostInvalidateDelayed(33);
    }
}

/// <summary>The Walkman with this tape in it, its reels turning while it plays.</summary>
internal sealed class WalkmanView(Context context, double tallest = 1) : CassetteView(context, tallest)
{
    private static TapeBox.Picture? _bare;
    private static (HexColor Tape, Bitmap Picture)? _last;

    /// <summary>The games' Walkman is only in builds made beside their material; the cassette stands in for it.</summary>
    public static bool Available { get; } =
        Android.App.Application.Context.Assets!.List("")?.Contains(WalkmanPlate.FileName) == true;

    protected override double Aspect => WalkmanPlate.Aspect;
    protected override (double X, double Y, double Radius)[] Reels => [WalkmanPlate.LeftReel, WalkmanPlate.RightReel];
    protected override void Letter(Canvas canvas, MixDocument mix, float x, float y, float width, float height) { }

    protected override Bitmap Plate(MixDocument mix)
    {
        var tape = mix.Appearance.TapeColor;
        if (_last is { } last && last.Tape == tape) return last.Picture;
        var plate = Tinted(tape);
        var picture = Cassette.Picture(plate.Bgra, plate.Width, plate.Height);
        _last = (tape, picture);
        return picture;
    }

    public static TapeBox.Picture Tinted(HexColor tape)
    {
        var bare = _bare ??= Cassette.Pixels(Cassette.Asset(WalkmanPlate.FileName));
        return bare with { Bgra = WalkmanPlate.Tint(bare.Bgra, bare.Width, bare.Height, tape) };
    }
}

/// <summary>The phone as the Walkman: it fills the screen, and its keys are the Walkman's own.</summary>
internal sealed class WalkmanFace : CassetteView
{
    private readonly Paint _shade = new(PaintFlags.AntiAlias);
    private WalkmanPlate.Face? _face;
    private WalkmanKey? _down;

    public WalkmanFace(Context context) : base(context)
    {
        SetBackgroundColor(Color.Black);
        Clickable = true;
    }

    /// <summary>A key was pressed, or, with none, the Walkman itself.</summary>
    public event Action<WalkmanKey?>? KeyPressed;

    protected override (double X, double Y, double Radius)[] Reels =>
        _face is null ? base.Reels : [_face.Place(WalkmanPlate.LeftReel), _face.Place(WalkmanPlate.RightReel)];

    protected override Bitmap Plate(MixDocument mix)
    {
        _face = null;
        if (!WalkmanView.Available) return base.Plate(mix);
        _face = new WalkmanPlate.Face(WalkmanView.Tinted(mix.Appearance.TapeColor), Width > Height && Height > 0 ? Width / (double)Height : WalkmanPlate.Aspect);
        return Cassette.Picture(_face.Picture.Bgra, _face.Picture.Width, _face.Picture.Height);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (w > h) Renew();
    }

    protected override void OnMeasure(int widthSpec, int heightSpec) =>
        SetMeasuredDimension(MeasureSpec.GetSize(widthSpec), MeasureSpec.GetSize(heightSpec));

    protected override void OnDraw(Canvas canvas)
    {
        if (Width > Height) base.OnDraw(canvas); // upright only for the moment the screen turns
    }

    protected override void Letter(Canvas canvas, MixDocument mix, float x, float y, float width, float height)
    {
        if (_face is null) { base.Letter(canvas, mix, x, y, width, height); return; }
        foreach (var key in WalkmanPlate.Keys)
        {
            // Play stays down while the tape runs, as on the machine.
            var depth = key.Key == _down ? 95 : key.Key == WalkmanKey.Play && Turning ? 60 : 0;
            if (depth == 0) continue;
            var (left, top) = _face.Place(key.Left, key.Top);
            var (right, bottom) = _face.Place(key.Right, key.Bottom);
            _shade.Color = Color.Argb(depth, 0, 0, 0);
            var round = height * 0.012f;
            canvas.DrawRoundRect(new RectF(x + (float)left * width, y + (float)top * height, x + (float)right * width, y + (float)bottom * height), round, round, _shade);
        }
    }

    private WalkmanKey? KeyAt(MotionEvent e)
    {
        if (_face is null) return null;
        var width = Math.Min(Width, Height * _face.Picture.Width / (float)_face.Picture.Height);
        var height = width * _face.Picture.Height / _face.Picture.Width;
        return _face.KeyAt((e.GetX() - (Width - width) / 2) / width, (e.GetY() - (Height - height) / 2) / height);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _down = KeyAt(e);
                if (_down is not null) PerformHapticFeedback(FeedbackConstants.VirtualKey);
                Invalidate();
                return true;
            case MotionEventActions.Up:
                var (was, now) = (_down, KeyAt(e));
                _down = null;
                Invalidate();
                if (was == now) KeyPressed?.Invoke(now);
                return true;
            case MotionEventActions.Cancel:
                _down = null;
                Invalidate();
                return true;
        }
        return true;
    }
}

/// <summary>The tape in its box.</summary>
internal sealed class BoxView(Context context, double tallest) : View(context)
{
    private const int CardWidth = 1200;
    private readonly Paint _paint = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
    private MixDocument? _mix;
    private Bitmap? _picture;

    public void Show(MixDocument? mix)
    {
        if (ReferenceEquals(mix, _mix)) return;
        _mix = mix;
        _picture = null;
        Invalidate();
        if (mix is null) return;
        Task.Run(() =>
        {
            try
            {
                var shot = TapeBox.Render(Front(mix), Spine(mix), 900);
                var picture = Cassette.Picture(shot.Bgra, shot.Width, shot.Height);
                Post(() =>
                {
                    if (!ReferenceEquals(mix, _mix)) return;
                    _picture = picture;
                    Invalidate();
                });
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("K7Mix", $"The box could not be drawn: {ex}");
            }
        });
    }

    private static TapeBox.Picture Front(MixDocument mix)
    {
        var look = mix.Appearance;
        return Card(TapeBox.FrontAspect, look.StickerColor, (canvas, box) =>
        {
            if (Art(look.FrontArtworkPath) is { } art)
            {
                var scale = Math.Max(box.Width() / art.Width, box.Height() / art.Height);
                var (w, h) = ((int)(box.Width() / scale), (int)(box.Height() / scale));
                var (l, t) = ((art.Width - w) / 2, (art.Height - h) / 2);
                canvas.DrawBitmap(art, new Rect(l, t, l + w, t + h), box, new Paint(PaintFlags.FilterBitmap));
                art.Recycle();
                return;
            }
            box.Inset(box.Width() * 0.08f, box.Height() * 0.2f);
            Cassette.DrawFitted(canvas, Cassette.Title(mix), look.Font, Cassette.Colour(look.TextColor), box, 0.42f);
        });
    }

    private static TapeBox.Picture Spine(MixDocument mix)
    {
        var look = mix.Appearance;
        return Card(TapeBox.SpineAspect, look.TapeColor, (canvas, box) =>
        {
            box.Inset(box.Width() * 0.04f, box.Height() * 0.08f);
            Cassette.DrawFitted(canvas, Cassette.Title(mix), look.Font, Cassette.Colour(look.TapeColor.ContrastingInk()), box, 0.74f);
        });
    }

    private static TapeBox.Picture Card(double aspect, HexColor paper, Action<Canvas, RectF> print)
    {
        var height = (int)Math.Round(CardWidth / aspect);
        var card = Bitmap.CreateBitmap(CardWidth, height, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(card);
        canvas.DrawColor(Cassette.Colour(paper));
        print(canvas, new RectF(0, 0, CardWidth, height));
        return Cassette.Pixels(card);
    }

    private static Bitmap? Art(string? path) =>
        string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : BitmapFactory.DecodeFile(path);

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        var width = MeasureSpec.GetSize(widthSpec);
        SetMeasuredDimension(width, (int)Math.Min(width / TapeBox.Aspect, Resources!.DisplayMetrics!.HeightPixels * tallest));
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_picture is null) return;
        var width = Math.Min(Width, Height * _picture.Width / (float)_picture.Height);
        var height = width * _picture.Height / _picture.Width;
        var (x, y) = ((Width - width) / 2, (Height - height) / 2);
        canvas.DrawBitmap(_picture, null, new RectF(x, y, x + width, y + height), _paint);
    }
}

/// <summary>The tracks as the back of the tape prints them. It is paper: nothing on it answers a finger.</summary>
internal sealed class TrackCardView : View
{
    private readonly TextPaint _ink = new(PaintFlags.AntiAlias);
    private readonly Paint _paper = new(), _grain = new(), _rim = new() { StrokeWidth = 3 };
    private MixDocument? _mix;
    private List<TrackCard.Line> _lines = [];
    private float _edge, _row;

    public TrackCardView(Context context) : base(context)
    {
        var tile = Cassette.Picture(TrackCard.Grain(), TrackCard.GrainSize, TrackCard.GrainSize);
        _rim.SetStyle(Paint.Style.Stroke);
        _grain.SetShader(new BitmapShader(tile, Shader.TileMode.Repeat!, Shader.TileMode.Repeat!));
    }

    /// <summary>Whether this is another tape than before.</summary>
    public bool Show(MixDocument? mix)
    {
        if (ReferenceEquals(mix, _mix)) return false;
        _mix = mix;
        if (mix is not null)
        {
            // A face that is only on the computer: the typewriter's.
            _ink.SetTypeface(Cassette.Face(mix.Appearance.Font.Bundled ? mix.Appearance.Font : CassetteFont.Cousine));
            _ink.Color = Cassette.Colour(mix.Appearance.TextColor);
            var ink = mix.Appearance.TextColor;
            _rim.Color = Color.Argb(70, ink.R, ink.G, ink.B);
            _paper.Color = Cassette.Colour(mix.Appearance.StickerColor);
        }
        ContentDescription = mix is null ? null : string.Join("\n", mix.Tracks.Select(t => t.Title));
        RequestLayout();
        Invalidate();
        return true;
    }

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        var width = MeasureSpec.GetSize(widthSpec);
        var unit = Android.Util.TypedValue.ApplyDimension(Android.Util.ComplexUnitType.Sp, 1, Resources!.DisplayMetrics);
        var (type, edge) = TrackCard.Fit(width / unit, 17, 12);
        _ink.TextSize = (float)type * unit;
        _edge = (float)edge * unit;
        _row = Math.Max(_ink.TextSize * 1.45f, (_ink.Descent() - _ink.Ascent()) * 1.08f);
        _lines = _mix is null ? [] : TrackCard.Lay(_mix, Math.Max(1, width - 2 * _edge), s => _ink.MeasureText(s));
        SetMeasuredDimension(width, (int)(_lines.Count * _row + 2 * _edge));
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_mix is null) return;
        canvas.DrawRect(0, 0, Width, Height, _paper);
        canvas.DrawRect(0, 0, Width, Height, _grain);
        // The card's cut edge, so one in the page's own colour still reads as a card.
        canvas.DrawRect(1.5f, 1.5f, Width - 1.5f, Height - 1.5f, _rim);
        var rest = (_row - (_ink.Descent() - _ink.Ascent())) / 2 - _ink.Ascent();
        for (var i = 0; i < _lines.Count; i++)
        {
            var (line, top) = (_lines[i], _edge + i * _row);
            canvas.DrawText(line.Text, _edge, top + rest, _ink);
            canvas.DrawText(line.Dots, _edge + (float)line.DotsX, top + rest, _ink);
            canvas.DrawText(line.Time, _edge + (float)line.TimeX, top + rest, _ink);
            if (line.Ruled) canvas.DrawRect(_edge, top + _row - 6, Width - _edge, top + _row - 4, _ink);
        }
    }
}
