namespace K7Mix.Core;

/// <summary>
/// The packshot of a cassette's jewel case: clear plastic round its folded sheet, standing,
/// the spine beside the front (or, from behind, beside the back). The picture is traced
/// rather than laid: the sheet stands behind a clear lid with rounded edges that catch the
/// light, over a smoked tray. It takes and gives raw BGRA pixels and knows no toolkit.
/// </summary>
internal static class JewelCaseShot
{
    private const double YawDegrees = 28, PitchDegrees = 14, CameraMm = 620;
    private const double HalfX = JewelCaseSheet.CaseWidth / 2, HalfY = JewelCaseSheet.CaseHeight / 2, HalfZ = JewelCaseSheet.CaseDepth / 2;
    private const double Rounding = 1.3, Wall = 1.3;

    // What the clear shell holds: the sheet on the face and round the spine, the tray behind.
    private const double InX = HalfX - Wall, InY = HalfY - Wall, InZ = HalfZ - Wall;
    private const double CardX = InX - 0.6, CardY = InY - 2.2;
    private const double SpineBack = InZ - JewelCaseSheet.Spine;
    private const double LidSeam = InZ - 5;

    /// <summary>Millimetres of clear ground round the case, more at the foot, for the shadow.</summary>
    private const double Margin = 5, Foot = 4;

    /// <summary>The picture's size in millimetres at the case's middle.</summary>
    public static (double Width, double Height) Size { get; } = Measure(View(false), out _);

    private readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
        public V Unit() => this * (1 / Math.Sqrt(Dot(this)));
    }

    private static readonly V Lamp = new V(-0.45, 0.8, 0.75).Unit();
    private static readonly V Softbox = new V(-0.35, 0.9, 0.1).Unit();

    private readonly record struct Camera(V Right, V Up, V Back, V Eye);

    private static Camera View(bool behind)
    {
        // From the front the spine is on the left; from behind, on the right.
        var (yaw, pitch) = ((behind ? 1 : -1) * YawDegrees * Math.PI / 180, PitchDegrees * Math.PI / 180);
        var toCamera = new V(Math.Sin(yaw) * Math.Cos(pitch), Math.Sin(pitch), Math.Cos(yaw) * Math.Cos(pitch));
        var right = new V(Math.Cos(yaw), 0, -Math.Sin(yaw));
        var up = new V(toCamera.Y * right.Z - toCamera.Z * right.Y, toCamera.Z * right.X - toCamera.X * right.Z, toCamera.X * right.Y - toCamera.Y * right.X);
        return new Camera(right, up, toCamera, toCamera * CameraMm);
    }

    private static (double Width, double Height) Measure(Camera view, out (double X, double Y) middle)
    {
        double minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
        foreach (var x in new[] { -HalfX, HalfX })
        foreach (var y in new[] { -HalfY, HalfY })
        foreach (var z in new[] { -HalfZ, HalfZ })
        {
            var p = new V(x, y, z) - view.Eye;
            var depth = -p.Dot(view.Back) / CameraMm;
            var (sx, sy) = (p.Dot(view.Right) / depth, p.Dot(view.Up) / depth);
            (minX, maxX) = (Math.Min(minX, sx), Math.Max(maxX, sx));
            (minY, maxY) = (Math.Min(minY, sy), Math.Max(maxY, sy));
        }
        middle = ((minX + maxX) / 2, (minY + maxY - Foot) / 2);
        return (maxX - minX + 2 * Margin, maxY - minY + 2 * Margin + Foot);
    }

    /// <summary>
    /// Traces the case at <paramref name="scale"/> pixels a millimetre. <paramref name="behind"/>: the face is the
    /// back of the sheet, and the spine stands on its right. The result is not premultiplied.
    /// </summary>
    public static CassetteBox.Picture Render(CassetteBox.Picture face, CassetteBox.Picture spine, double scale, bool behind)
    {
        var view = View(behind);
        var size = Measure(view, out var middle);
        var (width, height) = ((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale));
        var perPixel = 1 / (scale * CameraMm);
        var (midX, midY) = (middle.X / CameraMm, middle.Y / CameraMm);
        var (right, up, toCamera, eye) = view;

        const int side = 3;
        var colour = new double[width * height * 4]; // premultiplied B, G, R and alpha, 0 to 1
        Parallel.For(0, height, row =>
        {
            for (var col = 0; col < width; col++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                for (var s = 0; s < side * side; s++)
                {
                    var sx = midX + (col + (s % side + 0.5) / side - width / 2.0) * perPixel;
                    var sy = midY - (row + (s / side + 0.5) / side - height / 2.0) * perPixel;
                    var ray = (right * sx + up * sy - toCamera).Unit();
                    var (pb, pg, pr, pa) = Trace(eye, ray, face, spine, behind);
                    b += pb; g += pg; r += pr; a += pa;
                }
                var i = (row * width + col) * 4;
                (colour[i], colour[i + 1], colour[i + 2], colour[i + 3]) =
                    (b / (side * side), g / (side * side), r / (side * side), a / (side * side));
            }
        });

        var shadow = Shadow(colour, width, height);
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var a = colour[i + 3] + shadow[i / 4] * (1 - colour[i + 3]);
            if (a <= 0.002) continue;
            for (var c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Round(255 * Math.Clamp(colour[i + c] / a, 0, 1));
            pixels[i + 3] = (byte)Math.Round(255 * Math.Clamp(a, 0, 1));
        }
        return new CassetteBox.Picture(pixels, width, height);
    }

    private static (double B, double G, double R, double A) Trace(V eye, V ray, CassetteBox.Picture face, CassetteBox.Picture spine, bool behind)
    {
        if (!Slab(eye, ray, HalfX, HalfY, HalfZ, out var near, out var far)) return default;
        // The rounded shell: walk from the bounding box to its surface.
        var t = near;
        var hit = false;
        for (var step = 0; step < 40 && t <= far + 0.01; step++)
        {
            var d = Distance(eye + ray * t);
            if (d < 0.004) { hit = true; break; }
            t += d;
        }
        if (!hit) return default;
        var at = eye + ray * t;
        var normal = Normal(at);
        var facing = Math.Clamp(-normal.Dot(ray), 0, 1);
        var fresnel = 0.04 + 0.96 * Math.Pow(1 - facing, 5);
        var mirrored = ray - normal * (2 * ray.Dot(normal));
        var shine = Math.Min(1, fresnel * Studio(mirrored) + Math.Pow(Math.Max(0, mirrored.Dot(Lamp)), 90) * 0.55);
        // A long window reflected across the front.
        if (normal.Z > 0.99)
        {
            var across = at.X + at.Y * 0.45;
            shine += 0.085 * Band(across, 6, 27, 1.2) + 0.05 * Band(across, 31, 35, 1);
        }

        double b, g, r, a;
        if (Slab(at, ray, InX, InY, InZ, out var inside, out _))
        {
            var p = at + ray * inside;
            (b, g, r) = Contents(p, face, spine, behind);
            a = 1;
        }
        else
        {
            // Only clear plastic here: the rim of the box.
            (b, g, r) = (0.80, 0.80, 0.79);
            a = 0.34 + 0.3 * (1 - facing);
        }
        var lit = Math.Min(1, shine);
        return (b * a * (1 - lit) + lit, g * a * (1 - lit) + lit, r * a * (1 - lit) + lit, a + lit * (1 - a));
    }

    /// <summary>The card and the tray, already lit.</summary>
    private static (double B, double G, double R) Contents(V p, CassetteBox.Picture face, CassetteBox.Picture spine, bool behind)
    {
        const double edge = 0.02;
        if (behind) p = p with { X = -p.X }; // so that the spine is always at the left here
        if (p.Z > InZ - edge)
        {
            // The clear border round the sheet, the dark tray behind it.
            if (Math.Abs(p.X) > CardX || Math.Abs(p.Y) > CardY) return (0.30, 0.29, 0.29);
            var u = (p.X + CardX) / (2 * CardX);
            var (b, g, r) = Sample(face, behind ? 1 - u : u, (CardY - p.Y) / (2 * CardY));
            var fold = 1 - 0.18 * Math.Exp(-(p.X + CardX) / 0.5);
            return (b * fold, g * fold, r * fold);
        }
        if (p.X < -InX + edge)
        {
            if (p.Z < SpineBack || Math.Abs(p.Y) > CardY) return (0.24, 0.23, 0.23);
            var u = (p.Z - SpineBack) / (InZ - SpineBack);
            var (b, g, r) = Sample(spine, behind ? 1 - u : u, (CardY - p.Y) / (2 * CardY));
            return (b * 0.86, g * 0.86, r * 0.86);
        }
        // The top: the sheet's edge under the lid, the seam, and the ribbed tray.
        if (p.Y > InY - edge)
        {
            if (p.Z > InZ - 0.45 && Math.Abs(p.X) < CardX) return (0.62, 0.66, 0.68);
            if (Math.Abs(p.Z - LidSeam) < 0.22) return (0.42, 0.40, 0.40);
            if (p.Z > LidSeam) return (0.20, 0.19, 0.19);
            var rib = Math.Abs(p.X) < InX - 7 && Math.Abs(p.X % 3.2) < 0.5 ? 0.05 : 0;
            return (0.125 + rib, 0.115 + rib, 0.115 + rib);
        }
        return (0.17, 0.16, 0.16);
    }

    /// <summary>The room the plastic reflects: dim, brighter overhead, with one large soft lamp.</summary>
    private static double Studio(V d)
    {
        var lamp = Math.Clamp((d.Dot(Softbox) - 0.72) / 0.12, 0, 1);
        return 0.35 + 0.35 * Math.Max(0, d.Y) + 1.1 * lamp * lamp * (3 - 2 * lamp);
    }

    private static double Band(double x, double from, double to, double soft) =>
        Math.Clamp((x - from) / soft, 0, 1) * Math.Clamp((to - x) / soft, 0, 1);

    private static double Distance(V p)
    {
        var qx = Math.Abs(p.X) - HalfX + Rounding;
        var qy = Math.Abs(p.Y) - HalfY + Rounding;
        var qz = Math.Abs(p.Z) - HalfZ + Rounding;
        var (ox, oy, oz) = (Math.Max(qx, 0), Math.Max(qy, 0), Math.Max(qz, 0));
        return Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0) - Rounding;
    }

    private static V Normal(V p)
    {
        static double Over(double v, double half) => Math.Sign(v) * Math.Max(0, Math.Abs(v) - half + Rounding);
        var n = new V(Over(p.X, HalfX), Over(p.Y, HalfY), Over(p.Z, HalfZ));
        return n.Dot(n) < 1e-9 ? new V(0, 0, 1) : n.Unit();
    }

    /// <summary>Where a ray enters and leaves a box about the origin. A ray starting outside only.</summary>
    private static bool Slab(V from, V ray, double hx, double hy, double hz, out double near, out double far)
    {
        (near, far) = (double.NegativeInfinity, double.PositiveInfinity);
        return Axis(from.X, ray.X, hx, ref near, ref far) && Axis(from.Y, ray.Y, hy, ref near, ref far)
            && Axis(from.Z, ray.Z, hz, ref near, ref far) && far > 0 && near > 0;

        static bool Axis(double o, double d, double h, ref double near, ref double far)
        {
            if (Math.Abs(d) < 1e-9) return Math.Abs(o) <= h;
            var (a, b) = ((-h - o) / d, (h - o) / d);
            near = Math.Max(near, Math.Min(a, b));
            far = Math.Min(far, Math.Max(a, b));
            return near <= far;
        }
    }

    private static (double B, double G, double R) Sample(CassetteBox.Picture from, double u, double v)
    {
        var x = Math.Clamp(u * from.Width - 0.5, 0, from.Width - 1.001);
        var y = Math.Clamp(v * from.Height - 0.5, 0, from.Height - 1.001);
        var (x0, y0) = ((int)x, (int)y);
        var (x1, y1) = (Math.Min(x0 + 1, from.Width - 1), Math.Min(y0 + 1, from.Height - 1));
        var (fx, fy) = (x - x0, y - y0);
        double At(int c) =>
            ((from.Bgra[(y0 * from.Width + x0) * 4 + c] * (1 - fx) + from.Bgra[(y0 * from.Width + x1) * 4 + c] * fx) * (1 - fy) +
             (from.Bgra[(y1 * from.Width + x0) * 4 + c] * (1 - fx) + from.Bgra[(y1 * from.Width + x1) * 4 + c] * fx) * fy) / 255;
        return (At(0), At(1), At(2));
    }

    /// <summary>The box's own outline, dropped a little and blurred.</summary>
    private static double[] Shadow(double[] colour, int width, int height)
    {
        var shadow = new double[width * height];
        var drop = (int)(height * 0.022);
        for (var y = drop; y < height; y++)
        for (var x = 0; x < width; x++)
            shadow[y * width + x] = colour[((y - drop) * width + x) * 4 + 3] * 0.45;
        var radius = Math.Max(1, width / 110);
        for (var pass = 0; pass < 2; pass++)
        {
            Blur(shadow, width, height, 1, width, radius);
            Blur(shadow, height, width, width, 1, radius);
        }
        return shadow;
    }

    private static void Blur(double[] values, int length, int lines, int step, int stride, int radius)
    {
        var line = new double[length];
        for (var n = 0; n < lines; n++)
        {
            for (var i = 0; i < length; i++) line[i] = values[n * stride + i * step];
            double sum = 0;
            for (var i = -radius; i < length; i++)
            {
                if (i + radius < length) sum += line[i + radius];
                if (i - radius - 1 >= 0) sum -= line[i - radius - 1];
                if (i >= 0) values[n * stride + i * step] = Math.Max(0, sum / (2 * radius + 1));
            }
        }
    }
}
