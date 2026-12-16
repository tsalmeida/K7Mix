using System.Collections.Concurrent;
using PureHDF;

namespace K7Mix.Core.Spatial;

/// <summary>
/// A set of head-related impulse responses read from an AES69 SOFA file
/// (SimpleFreeFieldHRIR). Each measured response is split into a time-aligned
/// filter and an onset delay per ear, so that between measured directions the
/// filters are blended without comb filtering and the interaural time difference
/// is blended as a delay.
/// </summary>
public sealed class HrtfSet
{
    public const int SampleRate = PlaybackProfile.SampleRate;

    /// <summary>Samples kept before each aligned response's onset.</summary>
    public const int Lead = 32;

    /// <summary>The longest aligned filter, so it fits one 512-sample convolution block.</summary>
    public const int MaxTaps = 512;

    /// <summary>The id of the set K7 Mix carries: SADIE II D1, the Neumann KU100.</summary>
    public const string BuiltinId = "sadie-ii-d1";

    public const string BuiltinFileName = "sadie-ii-d1.sofa";

    private static readonly ConcurrentDictionary<string, HrtfSet> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lazy<HrtfSet> BuiltinSet = new(() =>
    {
        using var stream = OpenBuiltin();
        return Read(stream, BuiltinId);
    });

    private HrtfSet(string name, Vec3[] directions, float[][] left, float[][] right, float[] delayLeft, float[] delayRight, int taps)
    {
        Name = name;
        Directions = directions;
        Left = left;
        Right = right;
        DelayLeft = delayLeft;
        DelayRight = delayRight;
        Taps = taps;
    }

    public string Name { get; }
    public Vec3[] Directions { get; }
    internal float[][] Left { get; }
    internal float[][] Right { get; }

    /// <summary>Each response's onset in samples, after the earliest onset in the set.</summary>
    internal float[] DelayLeft { get; }
    internal float[] DelayRight { get; }
    public int Taps { get; }
    public int Count => Directions.Length;

    public static HrtfSet Builtin => BuiltinSet.Value;

    /// <summary>The built-in SOFA file's bytes, to pack beside a render made with it.</summary>
    public static Stream OpenBuiltin() =>
        typeof(HrtfSet).Assembly.GetManifestResourceStream("K7Mix.Spatial.Builtin.sofa")
        ?? throw new MixValidationException("The built-in HRTF is missing from this build.");

    /// <summary>The built-in set for null or its id, otherwise the SOFA file at the path, read once.</summary>
    public static HrtfSet Load(string? pathOrId)
    {
        if (string.IsNullOrWhiteSpace(pathOrId) || string.Equals(pathOrId, BuiltinId, StringComparison.OrdinalIgnoreCase))
            return Builtin;
        var full = Path.GetFullPath(pathOrId);
        return Cache.GetOrAdd(full, p =>
        {
            if (!File.Exists(p)) throw new MixValidationException($"HRTF file not found: {p}");
            using var stream = File.OpenRead(p);
            return Read(stream, Path.GetFileNameWithoutExtension(p));
        });
    }

    public static HrtfSet Read(Stream stream, string name)
    {
        double[] ir;
        ulong[] dims;
        double rate;
        double[] positions;
        string positionType;
        double[] delays;
        Vec3 view = Vec3.Forward;
        try
        {
            using var file = H5File.Open(stream, leaveOpen: true);
            var data = file.Dataset("Data.IR");
            dims = data.Space.Dimensions;
            ir = ReadDoubles(data);
            rate = ReadDoubles(file.Dataset("Data.SamplingRate"))[0];
            var source = file.Dataset("SourcePosition");
            positions = ReadDoubles(source);
            positionType = source.AttributeExists("Type") ? ReadString(source.Attribute("Type")) : "spherical";
            delays = file.LinkExists("Data.Delay") ? ReadDoubles(file.Dataset("Data.Delay")) : [0, 0];
            if (file.LinkExists("ListenerView"))
            {
                var v = ReadDoubles(file.Dataset("ListenerView"));
                if (v.Length >= 3) view = new Vec3(v[0], v[1], v[2]);
            }
        }
        catch (MixValidationException) { throw; }
        catch (Exception ex)
        {
            throw new MixValidationException($"'{name}' could not be read as a SOFA HRTF file: {ex.Message}");
        }

        if (dims.Length != 3 || dims[1] != 2)
            throw new MixValidationException($"'{name}' is not a two-ear HRIR set (Data.IR must be M × 2 × N).");
        var m = (int)dims[0];
        var n = (int)dims[2];
        if (positions.Length < m * 3)
            throw new MixValidationException($"'{name}' has fewer source positions than responses.");
        if (rate <= 0) throw new MixValidationException($"'{name}' has no sampling rate.");

        // The listener may face anywhere in the file's frame; turn its view to +x.
        var viewYaw = Math.Atan2(view.Y, view.X) * 180 / Math.PI;
        var directions = new Vec3[m];
        var cartesian = positionType.Contains("cartesian", StringComparison.OrdinalIgnoreCase);
        for (var i = 0; i < m; i++)
        {
            var a = positions[i * 3];
            var b = positions[i * 3 + 1];
            var c = positions[i * 3 + 2];
            var d = cartesian ? new Vec3(a, b, c).Normalized() : Spatial.Directions.FromSpherical(a, b);
            directions[i] = Mat3.FromYawPitchRoll(-viewYaw, 0, 0) * d;
        }

        var ratio = SampleRate / rate;
        var length = (int)Math.Round(n * ratio);
        var raw = new float[m * 2][];
        var onsets = new float[m * 2];
        for (var i = 0; i < m; i++)
        {
            for (var ear = 0; ear < 2; ear++)
            {
                var h = new double[n];
                Array.Copy(ir, (i * 2 + ear) * n, h, 0, n);
                var r = Math.Abs(ratio - 1) < 1e-9 ? h : Resample(h, ratio, length);
                var f = new float[r.Length];
                for (var k = 0; k < r.Length; k++) f[k] = (float)r[k];
                raw[i * 2 + ear] = f;
                var extra = delays.Length >= m * 2 ? delays[i * 2 + ear] : delays.Length >= 2 ? delays[ear] : 0;
                onsets[i * 2 + ear] = (float)(Onset(f) + extra * ratio);
            }
        }

        var earliest = onsets.Min();
        var taps = Math.Min(MaxTaps, Math.Max(64, raw[0].Length + Lead));
        var left = new float[m][];
        var right = new float[m][];
        var delayLeft = new float[m];
        var delayRight = new float[m];
        for (var i = 0; i < m; i++)
        {
            left[i] = Align(raw[i * 2], onsets[i * 2], taps);
            right[i] = Align(raw[i * 2 + 1], onsets[i * 2 + 1], taps);
            delayLeft[i] = onsets[i * 2] - earliest;
            delayRight[i] = onsets[i * 2 + 1] - earliest;
        }
        return new HrtfSet(name, directions, left, right, delayLeft, delayRight, taps);
    }

    /// <summary>
    /// The measured directions nearest to <paramref name="direction"/> and their
    /// blend weights. Up to three directions are blended; each weight falls to zero
    /// as its direction becomes as far as the fourth nearest, so a moving source never
    /// jumps between sets.
    /// </summary>
    public int Lookup(Vec3 direction, Span<int> indices, Span<float> weights)
    {
        var d = direction.Normalized();
        Span<double> best = [-2, -2, -2, -2];
        Span<int> which = [0, 0, 0, 0];
        var dirs = Directions;
        for (var i = 0; i < dirs.Length; i++)
        {
            var dot = dirs[i].X * d.X + dirs[i].Y * d.Y + dirs[i].Z * d.Z;
            if (dot <= best[3]) continue;
            var slot = 3;
            while (slot > 0 && dot > best[slot - 1])
            {
                best[slot] = best[slot - 1];
                which[slot] = which[slot - 1];
                slot--;
            }
            best[slot] = dot;
            which[slot] = i;
        }
        var angle4 = Math.Acos(Math.Clamp(best[3], -1, 1));
        var angle1 = Math.Acos(Math.Clamp(best[0], -1, 1));
        if (angle1 < 1e-6 || dirs.Length < 4)
        {
            indices[0] = which[0];
            weights[0] = 1;
            return 1;
        }
        double total = 0;
        Span<double> w = stackalloc double[3];
        for (var k = 0; k < 3; k++)
        {
            var a = Math.Acos(Math.Clamp(best[k], -1, 1));
            var gap = Math.Max(0, angle4 - a);
            w[k] = gap * gap;
            total += w[k];
        }
        if (total < 1e-18)
        {
            indices[0] = which[0];
            weights[0] = 1;
            return 1;
        }
        for (var k = 0; k < 3; k++)
        {
            indices[k] = which[k];
            weights[k] = (float)(w[k] / total);
        }
        return 3;
    }

    /// <summary>
    /// The response's delay in samples, to a fraction of a sample: the lag at which it
    /// best matches its own minimum-phase version (Nam, Abel and Smith 2008). A
    /// threshold on the onset is thrown by the small ripples before a measured
    /// response; this follows where its energy actually arrives.
    /// </summary>
    internal static double Onset(float[] h)
    {
        var n = 1024;
        while (n < 2 * h.Length) n <<= 1;
        var fft = new Fft(n);
        var hr = new float[n];
        var hi = new float[n];
        Array.Copy(h, hr, h.Length);
        fft.Forward(hr, hi);
        var peak = 0.0;
        for (var k = 0; k < n; k++) peak = Math.Max(peak, Math.Sqrt(hr[k] * hr[k] + hi[k] * hi[k]));
        if (peak <= 0) return 0;

        // Real cepstrum of the log magnitude, folded onto positive time: the minimum phase.
        var cr = new float[n];
        var ci = new float[n];
        for (var k = 0; k < n; k++)
            cr[k] = (float)Math.Log(Math.Max(Math.Sqrt(hr[k] * hr[k] + hi[k] * hi[k]), peak * 1e-5));
        fft.Inverse(cr, ci);
        for (var k = 1; k < n / 2; k++) cr[k] *= 2;
        for (var k = n / 2 + 1; k < n; k++) cr[k] = 0;
        Array.Clear(ci);
        fft.Forward(cr, ci);
        var mr = new float[n];
        var mi = new float[n];
        for (var k = 0; k < n; k++)
        {
            var e = Math.Exp(cr[k]);
            mr[k] = (float)(e * Math.Cos(ci[k]));
            mi[k] = (float)(e * Math.Sin(ci[k]));
        }

        // Cross-correlation of h with its minimum-phase version.
        var xr = new float[n];
        var xi = new float[n];
        for (var k = 0; k < n; k++)
        {
            xr[k] = hr[k] * mr[k] + hi[k] * mi[k];
            xi[k] = hi[k] * mr[k] - hr[k] * mi[k];
        }
        fft.Inverse(xr, xi);
        var best = 0;
        for (var k = 1; k < h.Length; k++)
            if (xr[k] > xr[best]) best = k;
        var y0 = xr[(best - 1 + n) % n];
        var y1 = xr[best];
        var y2 = xr[(best + 1) % n];
        var denominator = y0 - 2 * y1 + y2;
        var fraction = Math.Abs(denominator) < 1e-20 ? 0 : 0.5 * (y0 - y2) / denominator;
        return best + Math.Clamp(fraction, -0.5, 0.5);
    }

    private static float[] Align(float[] h, double onset, int taps)
    {
        var a = new float[taps];
        var shift = onset - Lead;
        for (var k = 0; k < taps; k++)
            a[k] = (float)Sinc(h, k + shift);
        // A short fade at the end keeps the cut clean.
        var fade = Math.Min(32, taps / 4);
        for (var k = 0; k < fade; k++)
            a[taps - 1 - k] *= (float)(0.5 - 0.5 * Math.Cos(Math.PI * k / fade));
        return a;
    }

    /// <summary>The signal between its samples, by a Blackman-windowed sinc 32 samples wide.</summary>
    private static double Sinc(float[] h, double x)
    {
        const int half = 16;
        var centre = (int)Math.Floor(x);
        double s = 0;
        for (var k = centre - half + 1; k <= centre + half; k++)
        {
            if (k < 0 || k >= h.Length) continue;
            var t = x - k;
            var sinc = Math.Abs(t) < 1e-12 ? 1 : Math.Sin(Math.PI * t) / (Math.PI * t);
            var u = (t + half) / (2.0 * half);
            if (u is < 0 or > 1) continue;
            var window = 0.42 - 0.5 * Math.Cos(2 * Math.PI * u) + 0.08 * Math.Cos(4 * Math.PI * u);
            s += h[k] * sinc * window;
        }
        return s;
    }

    /// <summary>Band-limited resampling of one response by <paramref name="ratio"/> (new rate / old rate).</summary>
    private static double[] Resample(double[] h, double ratio, int length)
    {
        const int half = 24;
        var cutoff = Math.Min(1.0, ratio) * 0.95;
        var output = new double[length];
        for (var i = 0; i < length; i++)
        {
            var x = i / ratio;
            var centre = (int)Math.Floor(x);
            double s = 0;
            for (var k = centre - half + 1; k <= centre + half; k++)
            {
                if (k < 0 || k >= h.Length) continue;
                var t = (x - k) * cutoff;
                var sinc = Math.Abs(t) < 1e-12 ? 1 : Math.Sin(Math.PI * t) / (Math.PI * t);
                var u = (x - k + half) / (2.0 * half);
                if (u is < 0 or > 1) continue;
                var window = 0.42 - 0.5 * Math.Cos(2 * Math.PI * u) + 0.08 * Math.Cos(4 * Math.PI * u);
                s += h[k] * sinc * window * cutoff;
            }
            output[i] = s;
        }
        return output;
    }

    private static double[] ReadDoubles(IH5Dataset dataset)
    {
        try { return dataset.Read<double[]>(); }
        catch
        {
            var f = dataset.Read<float[]>();
            return [.. f.Select(v => (double)v)];
        }
    }

    private static string ReadString(IH5Attribute attribute)
    {
        try { return attribute.Read<string>(); }
        catch
        {
            try { return string.Concat(attribute.Read<string[]>()); }
            catch { return ""; }
        }
    }
}
