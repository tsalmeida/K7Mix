namespace K7Mix.Core.Spatial;

/// <summary>
/// The room's late reverb: a 16-line feedback delay network (Jot) with a Hadamard
/// mixing matrix and, in each line, a filter that sets the decay time at low and at
/// high frequencies. Its sixteen outputs arrive from sixteen directions spread over
/// the sphere and are encoded at third order, so the binaural decoder gives the
/// tail a diffuse, enveloping image. The level is set so the diffuse sound equals
/// the direct sound at the room's critical distance.
/// </summary>
internal sealed class LateReverb
{
    private const int Lines = 16;
    private static readonly int[] Primes = [1009, 1103, 1201, 1301, 1409, 1511, 1601, 1709, 1801, 1901, 2003, 2111, 2203, 2309, 2411, 2503];

    private readonly float[][] _lines = new float[Lines][];
    private readonly int[] _length = new int[Lines];
    private readonly int[] _pos = new int[Lines];
    private readonly float[] _b0 = new float[Lines];
    private readonly float[] _a1 = new float[Lines];
    private readonly float[] _state = new float[Lines];
    private readonly float[][] _encode = new float[Lines][];
    private readonly float _inputGain;
    private readonly float[] _out = new float[Lines];
    private readonly float[][] _block = [.. Enumerable.Range(0, Lines).Select(_ => new float[SpatialRenderer.BlockSize])];

    public LateReverb(double seconds, double highSeconds, double meanFreePathSeconds, double criticalDistance, double gainDb)
    {
        Seconds = seconds;
        var rate = HrtfSet.SampleRate;
        var baseDelay = Math.Clamp(meanFreePathSeconds, 0.012, 0.08) * rate;
        double sumG2 = 0;
        for (var i = 0; i < Lines; i++)
        {
            var m = Math.Max(64, (int)Math.Round(baseDelay * Primes[i] / 1009.0));
            _length[i] = m;
            _lines[i] = new float[m];
            var g = Math.Pow(10, -3.0 * m / (seconds * rate));
            var gh = Math.Pow(10, -3.0 * m / (Math.Max(0.05, highSeconds) * rate));
            var a1 = (g - gh) / (g + gh);
            _a1[i] = (float)a1;
            _b0[i] = (float)(g * (1 - a1));
            sumG2 += g * g;
        }
        var meanG2 = sumG2 / Lines;
        _inputGain = (float)(Math.Sqrt(1 - meanG2) / Math.Max(0.1, criticalDistance) * Math.Pow(10, gainDb / 20));

        var directions = Directions.Fibonacci(Lines);
        for (var i = 0; i < Lines; i++)
        {
            var y = SphericalHarmonics.Evaluate(BinauralDecoder.Order, directions[i]);
            _encode[i] = [.. y.Select(v => (float)v)];
        }
    }

    public double Seconds { get; }

    /// <summary>Runs <paramref name="frames"/> samples of mono input and adds the tail into the bus channels at <paramref name="offset"/>.</summary>
    public void Process(float[] input, int frames, float[][] bus, int offset)
    {
        var scale = 0.25f; // 1/√16, the Hadamard normalisation
        for (var n = 0; n < frames; n++)
        {
            var x = input[n] * _inputGain;
            for (var i = 0; i < Lines; i++)
            {
                // the line's output, through its decay filter
                var o = _lines[i][_pos[i]];
                var y = _b0[i] * o + _a1[i] * _state[i];
                _state[i] = y;
                _out[i] = y;
            }
            for (var i = 0; i < Lines; i++) _block[i][n] = _out[i];
            // fast Walsh–Hadamard transform of the outputs, fed back with the input
            for (var h = 1; h < Lines; h <<= 1)
            {
                for (var i = 0; i < Lines; i += h << 1)
                {
                    for (var j = i; j < i + h; j++)
                    {
                        var a = _out[j];
                        var b = _out[j + h];
                        _out[j] = a + b;
                        _out[j + h] = a - b;
                    }
                }
            }
            for (var i = 0; i < Lines; i++)
            {
                var sign = (i & 1) == 0 ? 0.25f : -0.25f;
                _lines[i][_pos[i]] = _out[i] * scale + x * sign;
                if (++_pos[i] >= _length[i]) _pos[i] = 0;
            }
        }
        // Each line's output onto the bus from its direction.
        for (var i = 0; i < Lines; i++)
        {
            var src = _block[i];
            var e = _encode[i];
            for (var c = 0; c < e.Length; c++)
            {
                var g = e[c];
                var dst = bus[c];
                var width = System.Numerics.Vector<float>.Count;
                var gv = new System.Numerics.Vector<float>(g);
                var n = 0;
                for (; n <= frames - width; n += width)
                    (new System.Numerics.Vector<float>(dst, offset + n) + new System.Numerics.Vector<float>(src, n) * gv).CopyTo(dst, offset + n);
                for (; n < frames; n++) dst[offset + n] += src[n] * g;
            }
        }
    }
}
