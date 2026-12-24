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
        var bgra = Plate.Tint(look.TapeColor, look.StickerColor);
        var colours = new int[bgra.Length / 4];
        for (var i = 0; i < colours.Length; i++)
            colours[i] = bgra[i * 4 + 3] << 24 | bgra[i * 4 + 2] << 16 | bgra[i * 4 + 1] << 8 | bgra[i * 4];
        return Tinted[key] = Bitmap.CreateBitmap(colours, Plate.Width, Plate.Height, Bitmap.Config.Argb8888!)!;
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

    private static CassettePlate Load()
    {
        using var stream = Android.App.Application.Context.Assets!.Open("TT-Cassette-Tape.png");
        using var picture = BitmapFactory.DecodeStream(stream, null, new BitmapFactory.Options { InScaled = false })!;
        var colours = new int[picture.Width * picture.Height];
        picture.GetPixels(colours, 0, picture.Width, 0, 0, picture.Width, picture.Height);
        var bgra = new byte[colours.Length * 4];
        Buffer.BlockCopy(colours, 0, bgra, 0, bgra.Length); // ARGB integers lie in memory as B, G, R, A
        return new CassettePlate(bgra, picture.Width, picture.Height);
    }
}

/// <summary>The cassette on the page. Its reels turn while the tape plays.</summary>
internal sealed class CassetteView(Context context, double tallest = 1) : View(context)
{
    private const float SecondsPerTurn = 3.2f;
    private readonly Paint _picture = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
    private readonly Paint _reel = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
    private MixDocument? _mix;
    private Bitmap? _plate;
    private bool _turning;
    private long _last;
    private float _angle;
    private double _tallest = tallest;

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
            _plate = mix is null ? null : Cassette.Tint(mix.Appearance);
            _angle = 0;
        }
        if (turning && !_turning) _last = SystemClock.UptimeMillis();
        _turning = turning;
        Invalidate();
    }

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        var width = MeasureSpec.GetSize(widthSpec);
        var ratio = Cassette.Plate.Width / (double)Cassette.Plate.Height;
        var height = Math.Min(width / ratio, Resources!.DisplayMetrics!.HeightPixels * _tallest);
        SetMeasuredDimension(width, (int)height);
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_mix is null || _plate is null) return;
        var plate = Cassette.Plate;
        var width = Math.Min(Width, Height * plate.Width / (float)plate.Height);
        var height = width * plate.Height / plate.Width;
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
            place.SetScale(width / plate.Width, height / plate.Height);
            place.PostTranslate(x, y);
            shader.SetLocalMatrix(place);
            _reel.SetShader(shader);
            foreach (var (cx, cy, radius) in new[] { plate.LeftReel, plate.RightReel })
            {
                var (px, py) = (x + (float)cx * width, y + (float)cy * height);
                canvas.Save();
                canvas.Rotate(_angle, px, py);
                canvas.DrawCircle(px, py, (float)radius * width, _reel);
                canvas.Restore();
            }
            _reel.SetShader(null);
        }
        Cassette.DrawTitle(canvas, _mix, x, y, width, height);
        if (_turning) PostInvalidateDelayed(33);
    }
}

/// <summary>The insert, laid flat as it prints: front, spine and back, with their pictures when the tape has them.</summary>
internal sealed class CaseView(Context context, double tallest = 1) : View(context)
{
    // The desktop's own drawing of the card, two units a millimetre.
    private const float CardWidth = 365, CardHeight = 168, Flap = 20, Front = 200, Spine = 25;

    private readonly Paint _paint = new(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
    private MixDocument? _mix;
    private Bitmap? _front, _back;

    public void Show(MixDocument? mix)
    {
        if (ReferenceEquals(mix, _mix)) return;
        _mix = mix;
        _front = Picture(mix?.Appearance.FrontArtworkPath);
        _back = Picture(mix?.Appearance.BackArtworkPath);
        Invalidate();
    }

    private static Bitmap? Picture(string? path) =>
        string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null
            : BitmapFactory.DecodeFile(path, new BitmapFactory.Options { InSampleSize = 2 });

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        var width = MeasureSpec.GetSize(widthSpec);
        SetMeasuredDimension(width, (int)Math.Min(width * CardHeight / CardWidth, Resources!.DisplayMetrics!.HeightPixels * tallest));
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_mix is not { } mix) return;
        var k = Math.Min(Width / CardWidth, Height / CardHeight);
        canvas.Translate((Width - CardWidth * k) / 2, (Height - CardHeight * k) / 2);
        canvas.Scale(k, k);
        var look = mix.Appearance;
        var (tape, ink) = (Cassette.Colour(look.TapeColor), Cassette.Colour(look.TextColor));
        byte Light(byte c) => (byte)(c + (255 - c) * 0.7);
        Fill(new RectF(0, 0, CardWidth, CardHeight), Color.Rgb(Light(tape.R), Light(tape.G), Light(tape.B)));

        var front = new RectF(0, Flap, Front, CardHeight - Flap);
        var spine = new RectF(Front, Flap, Front + Spine, CardHeight - Flap);
        var back = new RectF(Front + Spine, Flap, CardWidth, CardHeight - Flap);
        Fill(front, Cassette.Colour(look.StickerColor));
        Fill(back, Cassette.Colour(look.StickerColor));
        Fill(spine, tape);

        if (_front is not null) Crop(_front, front);
        else Cassette.DrawFitted(canvas, Cassette.Title(mix), look.Font, ink, Inset(front, 14, 34), 0.5f);
        if (_back is not null) Crop(_back, back);
        else
        {
            var text = !string.IsNullOrWhiteSpace(mix.Description) ? mix.Description : mix.License;
            Cassette.DrawFitted(canvas, text, CassetteFont.Roboto, ink, Inset(back, 10, 10), 0.1f);
        }
        canvas.Save();
        canvas.Rotate(-90, spine.CenterX(), spine.CenterY());
        var (half, thick) = (spine.Height() / 2 - 6, Spine / 2 - 4);
        Cassette.DrawFitted(canvas, Cassette.Title(mix), look.Font, Cassette.Colour(look.TapeColor.ContrastingInk()),
            new RectF(spine.CenterX() - half, spine.CenterY() - thick, spine.CenterX() + half, spine.CenterY() + thick), 0.75f);
        canvas.Restore();

        _paint.Color = Color.Argb(0x55, 0, 0, 0);
        canvas.DrawRect(Front - 1, Flap, Front, CardHeight - Flap, _paint);
        canvas.DrawRect(Front + Spine - 1, Flap, Front + Spine, CardHeight - Flap, _paint);
        canvas.DrawRect(0, Flap - 1, CardWidth, Flap, _paint);
        canvas.DrawRect(0, CardHeight - Flap, CardWidth, CardHeight - Flap + 1, _paint);

        void Fill(RectF box, Color colour) { _paint.Color = colour; canvas.DrawRect(box, _paint); }
        void Crop(Bitmap art, RectF box)
        {
            var scale = Math.Max(box.Width() / art.Width, box.Height() / art.Height);
            var (w, h) = ((int)(box.Width() / scale), (int)(box.Height() / scale));
            var (l, t) = ((art.Width - w) / 2, (art.Height - h) / 2);
            _paint.Color = Color.Black;
            canvas.DrawBitmap(art, new Rect(l, t, l + w, t + h), box, _paint);
        }
        static RectF Inset(RectF box, float dx, float dy) => new(box.Left + dx, box.Top + dy, box.Right - dx, box.Bottom - dy);
    }
}
