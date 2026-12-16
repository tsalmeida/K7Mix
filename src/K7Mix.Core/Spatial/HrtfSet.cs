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
            }
        }
        var (earLeft, earRight) = EarDelays(raw, m);
        for (var i = 0; i < m; i++)
        {
            for (var ear = 0; ear < 2; ear++)
            {
                var extra = delays.Length >= m * 2 ? delays[i * 2 + ear] : delays.Length >= 2 ? delays[ear] : 0;
                onsets[i * 2 + ear] = (float)((ear == 0 ? earLeft[i] : earRight[i]) + extra * ratio);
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
    /// Each ear's delay for every direction, in samples, to a fraction of a sample.
    /// The interaural delay is the lag that best lines up the two ears' responses
    /// low-passed at 1.5 kHz (their cross-correlation, within ±1 ms), the method that
    /// follows the head's geometry most smoothly from one direction to the next. The
    /// two ears sit half of it either side of one common onset for the whole set:
    /// every response was measured from the same distance, so the sound reaches the
    /// middle of the head at the same moment from every direction.
    /// Estimating each response's onset on its own (by a threshold, or by matching
    /// it with its minimum-phase version) jumps by several samples between
    /// neighbouring directions on a diffuse-field equalised set like SADIE II, whose
    /// responses ring for some 40 samples before the main arrival; blending the
    /// misaligned filters then combed the 1-3 kHz band, and a source straight ahead
    /// reached the left ear 7 samples before the right.
    /// </summary>
    internal static (float[] Left, float[] Right) EarDelays(float[][] raw, int m)
    {
        var low = new float[raw.Length][];
        for (var i = 0; i < raw.Length; i++) low[i] = LowPassed(raw[i], 1500);
        var maxLag = (int)Math.Ceiling(0.001 * SampleRate);
        var itd = new double[m];
        var centres = new double[m];
        for (var i = 0; i < m; i++)
        {
            var l = low[i * 2];
            var r = low[i * 2 + 1];
            var scores = new double[2 * maxLag + 1];
            var best = 0;
            for (var lag = -maxLag; lag <= maxLag; lag++)
            {
                double s = 0;
                for (var t = Math.Max(0, -lag); t < l.Length && t + lag < r.Length; t++) s += l[t] * r[t + lag];
                scores[lag + maxLag] = s;
                if (s > scores[best]) best = lag + maxLag;
            }
            var fraction = 0.0;
            if (best > 0 && best < scores.Length - 1)
            {
                var (y0, y1, y2) = (scores[best - 1], scores[best], scores[best + 1]);
                var denominator = y0 - 2 * y1 + y2;
                fraction = Math.Abs(denominator) < 1e-30 ? 0 : Math.Clamp(0.5 * (y0 - y2) / denominator, -0.5, 0.5);
            }
            itd[i] = best - maxLag + fraction;   // > 0: the right ear hears it later
            centres[i] = 0.5 * (PeakIndex(l) + PeakIndex(r));
        }
        // The common onset: a little ahead of where the low-passed responses peak.
        var sorted = (double[])centres.Clone();
        Array.Sort(sorted);
        var common = Math.Max(0, sorted[m / 2] - 8);
        var left = new float[m];
        var right = new float[m];
        for (var i = 0; i < m; i++)
        {
            left[i] = (float)(common - itd[i] / 2);
            right[i] = (float)(common + itd[i] / 2);
        }
        return (left, right);
    }

    private static int PeakIndex(float[] x)
    {
        var p = 0;
        for (var k = 1; k < x.Length; k++) if (Math.Abs(x[k]) > Math.Abs(x[p])) p = k;
        return p;
    }

    /// <summary>The response low-passed with no phase shift (by FFT, with a soft edge an octave wide).</summary>
    private static float[] LowPassed(float[] h, double hz)
    {
        var n = 1024;
        while (n < 4 * h.Length) n <<= 1;
        var fft = new Fft(n);
        var re = new float[n];
        var im = new float[n];
        Array.Copy(h, re, h.Length);
        fft.Forward(re, im);
        for (var k = 0; k < n; k++)
        {
            var f = Math.Min(k, n - k) * (double)SampleRate / n;
            var g = f <= hz ? 1 : f >= 2 * hz ? 0 : 0.5 + 0.5 * Math.Cos(Math.PI * (f - hz) / hz);
            re[k] *= (float)g;
            im[k] *= (float)g;
        }
        fft.Inverse(re, im);
        var out1 = new float[h.Length];
        Array.Copy(re, out1, h.Length);
        return out1;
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
