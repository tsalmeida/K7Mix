namespace K7Mix.Core;

/// <summary>The keys down the Walkman's edge, from the top.</summary>
public enum WalkmanKey { Eject, Stop, Play, Previous, Next }

/// <summary>
/// The Walkman the games lay on their table, as raw BGRA pixels, with the tape in it
/// showing its shell colour through the window as it does there. The places below are
/// measured on the 900 x 521 cut and hold for the larger one, which is the one shown. The picture is the games' own and is not in the public
/// repository: a build without it shows the cassette instead.
/// </summary>
public static class WalkmanPlate
{
    public const string FileName = "walkman-large.png";
    public const double Aspect = 900.0 / 521;

    /// <summary>A hub: its centre as fractions of the picture, its radius as a fraction of the width.</summary>
    public static readonly (double X, double Y, double Radius) LeftReel = (231.0 / 900, 252.5 / 521, 63.0 / 900);
    public static readonly (double X, double Y, double Radius) RightReel = (546.5 / 900, 255.0 / 521, 63.0 / 900);

    private static readonly (double Left, double Top, double Right, double Bottom) Window = (91.0 / 900, 155.0 / 521, 679.0 / 900, 374.0 / 521);
    private const double TapeRadius = 101.0 / 900; // the wound tape round each hub, which keeps its own brown

    /// <summary>The keys, each as left, top, right and bottom fractions of the picture.</summary>
    public static readonly IReadOnlyList<(WalkmanKey Key, double Left, double Top, double Right, double Bottom)> Keys =
    [
        (WalkmanKey.Eject, 824.0 / 900, 54.0 / 521, 896.0 / 900, 134.0 / 521),
        (WalkmanKey.Stop, 824.0 / 900, 140.0 / 521, 897.0 / 900, 220.0 / 521),
        (WalkmanKey.Play, 824.0 / 900, 226.0 / 521, 897.0 / 900, 305.0 / 521),
        (WalkmanKey.Previous, 824.0 / 900, 311.0 / 521, 897.0 / 900, 389.0 / 521),
        (WalkmanKey.Next, 824.0 / 900, 394.0 / 521, 897.0 / 900, 473.0 / 521),
    ];

    /// <summary>The key under a point given in fractions of the picture, with a little grace round each.</summary>
    public static WalkmanKey? KeyAt(double x, double y)
    {
        const double grace = 4.0 / 521;
        foreach (var k in Keys)
            if (x >= k.Left - 0.02 && y >= k.Top - grace && y < k.Bottom + grace) return k.Key;
        return null;
    }

    /// <summary>
    /// The Walkman grown to the shape of a screen, so the screen becomes it: its rounded rim
    /// goes past the top and the bottom, and its leather is let out on both sides of the
    /// window, each time by a strip and that strip mirrored, which leaves no seam. Nothing
    /// that is a thing (the window, the reels, the keys) is stretched.
    /// </summary>
    public sealed class Face
    {
        // The leather free of anything else, left of the window and between it and the seam.
        private const double LeftSeam = 80.0 / 900, RightSeam = 747.0 / 900, LeftRoom = 48.0 / 900, RightRoom = 44.0 / 900;
        private const double RimX = 8.0 / 900, MostRimY = 26.0 / 521;

        private readonly int _width, _height, _cropX, _cropY, _leftFold, _rightFold;

        public CassetteBox.Picture Picture { get; }

        public Face(CassetteBox.Picture plate, double aspect)
        {
            (_width, _height) = (plate.Width, plate.Height);
            _cropX = (int)(RimX * _width);
            var wide = _width - _cropX;
            _cropY = (int)Math.Clamp((_height - wide / aspect) / 2, 0, MostRimY * _height);
            var tall = _height - 2 * _cropY;
            var extra = Math.Max(0, tall * aspect - wide);
            var room = LeftRoom + RightRoom;
            _leftFold = (int)Math.Min(LeftRoom * _width, extra / 2 * LeftRoom / room);
            _rightFold = (int)Math.Min(RightRoom * _width, extra / 2 * RightRoom / room);

            var (left, right) = ((int)(LeftSeam * _width), (int)(RightSeam * _width));
            var columns = new List<int>();
            for (var x = _cropX; x < left; x++) columns.Add(x);
            Fold(left, _leftFold);
            for (var x = left; x < right; x++) columns.Add(x);
            Fold(right, _rightFold);
            for (var x = right; x < _width; x++) columns.Add(x);

            var pixels = new byte[columns.Count * tall * 4];
            for (var y = 0; y < tall; y++)
            for (var n = 0; n < columns.Count; n++)
                Buffer.BlockCopy(plate.Bgra, ((y + _cropY) * _width + columns[n]) * 4, pixels, (y * columns.Count + n) * 4, 4);
            Picture = new CassetteBox.Picture(pixels, columns.Count, tall);

            void Fold(int seam, int strip)
            {
                for (var n = 1; n <= strip; n++) columns.Add(seam - n);
                for (var n = strip; n >= 1; n--) columns.Add(seam - n);
            }
        }

        /// <summary>A place on the plate, as fractions of this picture. Everything asked for stands right of the left strip.</summary>
        public (double X, double Y) Place(double x, double y)
        {
            var column = x * _width - _cropX + 2 * _leftFold + (x > RightSeam ? 2 * _rightFold : 0);
            return (column / Picture.Width, (y * _height - _cropY) / Picture.Height);
        }

        public (double X, double Y, double Radius) Place((double X, double Y, double Radius) reel)
        {
            var (x, y) = Place(reel.X, reel.Y);
            return (x, y, reel.Radius * _width / Picture.Width);
        }

        public WalkmanKey? KeyAt(double x, double y)
        {
            foreach (var k in Keys)
            {
                var (left, top) = Place(k.Left - 0.02, k.Top - 4.0 / 521);
                var (_, bottom) = Place(k.Left, k.Bottom + 4.0 / 521);
                if (x >= left && y >= top && y < bottom) return k.Key;
            }
            return null;
        }
    }

    /// <summary>A copy of the plate with the cassette's plastic in the tape's colour.</summary>
    public static byte[] Tint(byte[] bgra, int width, int height, HexColor tape)
    {
        var result = (byte[])bgra.Clone();
        for (var y = (int)(Window.Top * height); y < Window.Bottom * height; y++)
        for (var x = (int)(Window.Left * width); x < Window.Right * width; x++)
        {
            var bare = Math.Min(Bare(LeftReel), Bare(RightReel));
            if (bare <= 0) continue;
            var i = (y * width + x) * 4;
            var luma = (bgra[i + 2] * 77 + bgra[i + 1] * 151 + bgra[i] * 28) >> 8;
            var light = Math.Min(1, luma / 62.0);
            result[i] = Mix(bgra[i], tape.B * light);
            result[i + 1] = Mix(bgra[i + 1], tape.G * light);
            result[i + 2] = Mix(bgra[i + 2], tape.R * light);

            byte Mix(byte glass, double plastic) => (byte)Math.Clamp(glass + (plastic - glass) * 0.65 * bare, 0, 255);

            // How far outside the wound tape: 0 on it, 1 off it, soft across the edge.
            double Bare((double X, double Y, double Radius) reel)
            {
                var (dx, dy) = (x - reel.X * width, y - reel.Y * height);
                return Math.Clamp((Math.Sqrt(dx * dx + dy * dy) - TapeRadius * width) / 2 + 0.5, 0, 1);
            }
        }
        return result;
    }
}
