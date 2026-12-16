namespace K7Mix.Core.Spatial;

/// <summary>
/// Real spherical harmonics in the AmbiX convention: ACN channel order, SN3D
/// normalisation, no Condon–Shortley phase. Channel 0 is W (1 everywhere), then
/// Y, Z, X, and so on. Directions are unit vectors with x forward, y left, z up.
/// </summary>
public static class SphericalHarmonics
{
    public const int MaxOrder = 7;

    public static int ChannelCount(int order) => (order + 1) * (order + 1);

    public static int OrderOf(int acn) => (int)Math.Floor(Math.Sqrt(acn));

    /// <summary>Writes the (order+1)² SN3D harmonics of the direction into <paramref name="output"/>.</summary>
    public static void Evaluate(int order, Vec3 direction, Span<double> output)
    {
        if (order is < 0 or > MaxOrder) throw new ArgumentOutOfRangeException(nameof(order));
        var d = direction.Normalized();
        var azimuth = Math.Atan2(d.Y, d.X);
        var sinEl = Math.Clamp(d.Z, -1, 1);
        var cosEl = Math.Sqrt(Math.Max(0, 1 - sinEl * sinEl));

        // Associated Legendre P_n^m(sinEl) without the Condon–Shortley phase.
        Span<double> p = stackalloc double[(MaxOrder + 1) * (MaxOrder + 1)];
        int Index(int n, int m) => n * (MaxOrder + 1) + m;
        p[Index(0, 0)] = 1;
        for (var m = 1; m <= order; m++)
            p[Index(m, m)] = (2 * m - 1) * cosEl * p[Index(m - 1, m - 1)];
        for (var m = 0; m < order; m++)
            p[Index(m + 1, m)] = (2 * m + 1) * sinEl * p[Index(m, m)];
        for (var m = 0; m <= order; m++)
        {
            for (var n = m + 2; n <= order; n++)
                p[Index(n, m)] = ((2 * n - 1) * sinEl * p[Index(n - 1, m)] - (n + m - 1) * p[Index(n - 2, m)]) / (n - m);
        }

        for (var n = 0; n <= order; n++)
        {
            for (var m = -n; m <= n; m++)
            {
                var am = Math.Abs(m);
                var norm = Math.Sqrt((m == 0 ? 1.0 : 2.0) * Factorial(n - am) / Factorial(n + am));
                var trig = m >= 0 ? Math.Cos(am * azimuth) : Math.Sin(am * azimuth);
                output[n * n + n + m] = norm * p[Index(n, am)] * trig;
            }
        }
    }

    public static double[] Evaluate(int order, Vec3 direction)
    {
        var y = new double[ChannelCount(order)];
        Evaluate(order, direction, y);
        return y;
    }

    /// <summary>N3D = SN3D × √(2n+1).</summary>
    public static double N3dFromSn3d(int acn) => Math.Sqrt(2 * OrderOf(acn) + 1);

    /// <summary>
    /// Per-order weights that widen a point into a uniform cap of the given half-angle:
    /// the cap's own harmonic expansion, normalised so order 0 is 1.
    /// </summary>
    public static double[] CapWeights(int order, double halfAngleRadians)
    {
        var w = new double[order + 1];
        var c = Math.Cos(Math.Clamp(halfAngleRadians, 0, Math.PI));
        if (1 - c < 1e-9)
        {
            Array.Fill(w, 1.0);
            return w;
        }
        // Legendre polynomials at c, up to order+1.
        var leg = new double[order + 2];
        leg[0] = 1;
        if (order + 1 >= 1) leg[1] = c;
        for (var n = 2; n <= order + 1; n++)
            leg[n] = ((2 * n - 1) * c * leg[n - 1] - (n - 1) * leg[n - 2]) / n;
        w[0] = 1;
        for (var n = 1; n <= order; n++)
            w[n] = (leg[n - 1] - leg[n + 1]) / ((2 * n + 1) * (1 - c));
        return w;
    }

    /// <summary>
    /// The matrix that turns a sound field's coefficients in the world frame into
    /// the listener's frame, where <paramref name="worldToListener"/> takes a world
    /// vector to the listener's. Solved by least squares on a spread of directions,
    /// which is exact for a field of this order.
    /// </summary>
    public static double[,] RotationMatrix(int order, Mat3 worldToListener)
    {
        var channels = ChannelCount(order);
        var points = Directions.Fibonacci(Math.Max(64, 4 * channels));
        var listener = new double[points.Length, channels];
        var world = new double[points.Length, channels];
        var row = new double[channels];
        var inverse = worldToListener.Transposed();
        for (var k = 0; k < points.Length; k++)
        {
            Evaluate(order, points[k], row);
            for (var c = 0; c < channels; c++) listener[k, c] = row[c];
            Evaluate(order, inverse * points[k], row);
            for (var c = 0; c < channels; c++) world[k, c] = row[c];
        }
        // Coefficients b' with Y(d) b' = Y(Rᵀ d) b for every d: b' = pinv(Y) Y(Rᵀ D) b.
        var pinv = LinearAlgebra.PseudoInverse(listener, 1e-9);
        return LinearAlgebra.Multiply(pinv, world);
    }

    private static double Factorial(int n)
    {
        var f = 1.0;
        for (var i = 2; i <= n; i++) f *= i;
        return f;
    }
}

/// <summary>Spreads of directions on the sphere.</summary>
public static class Directions
{
    /// <summary>A near-uniform Fibonacci lattice of <paramref name="count"/> unit vectors.</summary>
    public static Vec3[] Fibonacci(int count)
    {
        var points = new Vec3[count];
        var golden = Math.PI * (3 - Math.Sqrt(5));
        for (var i = 0; i < count; i++)
        {
            var z = 1 - 2 * (i + 0.5) / count;
            var r = Math.Sqrt(1 - z * z);
            var a = golden * i;
            points[i] = new Vec3(r * Math.Cos(a), r * Math.Sin(a), z);
        }
        return points;
    }

    /// <summary>Azimuth counter-clockwise from the front (90° is left) and elevation up, in degrees.</summary>
    public static Vec3 FromSpherical(double azimuthDegrees, double elevationDegrees, double distance = 1)
    {
        var az = azimuthDegrees * Math.PI / 180;
        var el = elevationDegrees * Math.PI / 180;
        return new Vec3(Math.Cos(el) * Math.Cos(az), Math.Cos(el) * Math.Sin(az), Math.Sin(el)) * distance;
    }
}

/// <summary>A 3-vector: x forward, y left, z up, in metres where it is a position.</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static readonly Vec3 Zero = new(0, 0, 0);
    public static readonly Vec3 Forward = new(1, 0, 0);

    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public Vec3 Normalized()
    {
        var l = Length;
        return l < 1e-12 ? Forward : new Vec3(X / l, Y / l, Z / l);
    }

    public double Dot(Vec3 o) => X * o.X + Y * o.Y + Z * o.Z;

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 Lerp(Vec3 a, Vec3 b, double t) => a + (b - a) * t;

    public double this[int axis] => axis switch { 0 => X, 1 => Y, _ => Z };

    public Vec3 With(int axis, double value) => axis switch
    {
        0 => this with { X = value },
        1 => this with { Y = value },
        _ => this with { Z = value },
    };
}

/// <summary>A 3×3 rotation, row-major.</summary>
public readonly record struct Mat3(
    double M00, double M01, double M02,
    double M10, double M11, double M12,
    double M20, double M21, double M22)
{
    public static readonly Mat3 Identity = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    public static Vec3 operator *(Mat3 m, Vec3 v) => new(
        m.M00 * v.X + m.M01 * v.Y + m.M02 * v.Z,
        m.M10 * v.X + m.M11 * v.Y + m.M12 * v.Z,
        m.M20 * v.X + m.M21 * v.Y + m.M22 * v.Z);

    public static Mat3 operator *(Mat3 a, Mat3 b) => new(
        a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20, a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21, a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
        a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20, a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21, a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
        a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20, a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21, a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22);

    public Mat3 Transposed() => new(M00, M10, M20, M01, M11, M21, M02, M12, M22);

    /// <summary>
    /// The orientation of something facing <paramref name="yawDegrees"/> (counter-clockwise
    /// from +x, about +z), tilted up by <paramref name="pitchDegrees"/> and rolled
    /// <paramref name="rollDegrees"/> (right ear down positive) — as a matrix that takes
    /// its own frame's vectors into the world.
    /// </summary>
    public static Mat3 FromYawPitchRoll(double yawDegrees, double pitchDegrees, double rollDegrees)
    {
        var y = yawDegrees * Math.PI / 180;
        var p = -pitchDegrees * Math.PI / 180;
        var r = rollDegrees * Math.PI / 180;
        var rz = new Mat3(Math.Cos(y), -Math.Sin(y), 0, Math.Sin(y), Math.Cos(y), 0, 0, 0, 1);
        var ry = new Mat3(Math.Cos(p), 0, Math.Sin(p), 0, 1, 0, -Math.Sin(p), 0, Math.Cos(p));
        var rx = new Mat3(1, 0, 0, 0, Math.Cos(r), -Math.Sin(r), 0, Math.Sin(r), Math.Cos(r));
        return rz * ry * rx;
    }
}
