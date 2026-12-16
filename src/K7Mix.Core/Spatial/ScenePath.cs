namespace K7Mix.Core.Spatial;

/// <summary>Where something is and how it faces at one moment.</summary>
internal readonly record struct Pose(Vec3 Position, double Yaw, double Pitch, double Roll, double GainDb, double Occlusion);

/// <summary>
/// A path's keyframes, filled in (a field left out keeps the value before it) and
/// interpolated. A path written only in azimuth, elevation and distance is
/// interpolated in those, so two keyframes at azimuth 0 and 360 circle the
/// listener at a steady distance; any other path is interpolated in x, y, z.
/// </summary>
internal sealed class ScenePath
{
    private readonly double[] _time;
    private readonly double[][] _coords; // x,y,z or az,el,dist
    private readonly double[][] _scalars; // yaw, pitch, roll, gainDb, occlusion
    private readonly bool _spherical;
    private readonly bool _smooth;

    public ScenePath(IReadOnlyList<SpatialKeyframe>? keys, string? interpolation, Vec3 fallback)
    {
        _smooth = string.Equals(interpolation, "smooth", StringComparison.OrdinalIgnoreCase);
        keys ??= [];
        if (keys.Count == 0) keys = [new SpatialKeyframe { Time = 0, Position = [fallback.X, fallback.Y, fallback.Z] }];
        _spherical = keys.All(k => k.Position is null);
        var n = keys.Count;
        _time = new double[n];
        _coords = new double[n][];
        _scalars = new double[n][];
        double[] c = _spherical ? [0, 0, 1] : [fallback.X, fallback.Y, fallback.Z];
        double[] s = [0, 0, 0, 0, 0];
        for (var i = 0; i < n; i++)
        {
            var k = keys[i];
            _time[i] = k.Time;
            if (_spherical)
            {
                c = [k.Azimuth ?? c[0], k.Elevation ?? c[1], k.Distance ?? c[2]];
            }
            else if (k.Position is { } p)
            {
                c = [p[0], p[1], p[2]];
            }
            else if (k.Azimuth is not null || k.Elevation is not null || k.Distance is not null)
            {
                var v = Directions.FromSpherical(k.Azimuth ?? 0, k.Elevation ?? 0, k.Distance ?? 1);
                c = [v.X, v.Y, v.Z];
            }
            s = [k.Yaw ?? s[0], k.Pitch ?? s[1], k.Roll ?? s[2], k.GainDb ?? s[3], k.Occlusion ?? s[4]];
            _coords[i] = c;
            _scalars[i] = s;
        }
        IsStatic = n == 1 || (_coords.All(x => x.SequenceEqual(_coords[0])) && _scalars.All(x => x.SequenceEqual(_scalars[0])));
        HasRotation = _scalars.Any(x => x[0] != 0 || x[1] != 0 || x[2] != 0);
    }

    public bool IsStatic { get; }
    public bool HasRotation { get; }

    /// <summary>The farthest the path goes from the origin, in metres.</summary>
    public double MaxDistance => _coords.Max(c => _spherical ? Math.Abs(c[2]) : new Vec3(c[0], c[1], c[2]).Length);

    public Pose Evaluate(double t)
    {
        var n = _time.Length;
        int i;
        double u;
        if (n == 1 || t <= _time[0]) { i = 0; u = 0; }
        else if (t >= _time[n - 1]) { i = n - 2; u = 1; }
        else
        {
            i = Array.BinarySearch(_time, t);
            if (i < 0) i = ~i - 1;
            if (i >= n - 1) i = n - 2;
            var span = _time[i + 1] - _time[i];
            u = span <= 0 ? 1 : (t - _time[i]) / span;
        }
        var j = Math.Min(i + 1, n - 1);
        Span<double> c = stackalloc double[3];
        for (var a = 0; a < 3; a++)
        {
            if (_smooth && n > 2)
            {
                var p0 = _coords[Math.Max(0, i - 1)][a];
                var p1 = _coords[i][a];
                var p2 = _coords[j][a];
                var p3 = _coords[Math.Min(n - 1, j + 1)][a];
                c[a] = CatmullRom(p0, p1, p2, p3, u);
            }
            else c[a] = _coords[i][a] + (_coords[j][a] - _coords[i][a]) * u;
        }
        var position = _spherical ? Directions.FromSpherical(c[0], c[1], Math.Max(0, c[2])) : new Vec3(c[0], c[1], c[2]);
        double S(int k) => _scalars[i][k] + (_scalars[j][k] - _scalars[i][k]) * u;
        return new Pose(position, S(0), S(1), S(2), S(3), Math.Clamp(S(4), 0, 1));
    }

    private static double CatmullRom(double p0, double p1, double p2, double p3, double t)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        return 0.5 * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3);
    }
}
