using NAudio.Wave;

namespace K7Mix.Core.Spatial;

/// <summary>
/// The reference binaural renderer, <c>k7m-binaural-1</c>: plays a
/// <see cref="SpatialScene"/> as two ear signals for ordinary stereo headphones.
///
/// Every source's direct sound goes through the HRTF at its own direction, chosen
/// per ear (so a source at arm's length is heard from each ear's angle), with the
/// interaural delay blended as a delay and the filters blended time-aligned. Distance
/// is heard as level, as air absorption and as arrival time (Doppler when it moves).
/// The room's walls give image-source reflections, each placed, delayed, filtered by
/// the walls it touched and encoded into a third-order Ambisonic bus; the late reverb
/// and any Ambisonic beds join that bus, which a MagLS decoder turns into the ear
/// signals. All of it runs block by block in real time, and the same code renders the
/// track a <c>.k7m</c> carries.
/// </summary>
public sealed class SpatialRenderer : ISampleProvider, IDisposable
{
    public const string Id = "k7m-binaural-1";
    public const int BlockSize = 512;
    public const int FftSize = 2 * BlockSize;
    private const int Bins = BlockSize + 1;
    private const int Rate = HrtfSet.SampleRate;

    /// <summary>Every path is delayed at least this many samples, so the interpolators never read ahead.</summary>
    private const double BaseDelay = 4;
    public const double HeadRadius = 0.0875;
    private const double AirDbPerMetreAt10k = 0.1;
    private const double OcclusionDb = 9;
    private const double OcclusionHighDb = 18;

    private readonly SpatialScene _scene;
    private readonly HrtfSet _hrtf;
    private readonly BinauralDecoder _decoder;
    private readonly Fft _fft = new(FftSize);
    private readonly ScenePath _listener;
    private readonly List<Voice> _voices = [];
    private readonly List<BedVoice> _beds = [];
    private readonly LateReverb? _reverb;
    private readonly Room? _room;
    private readonly float _master;
    private readonly long _totalFrames;

    private readonly float[][] _bus = new float[BinauralDecoder.Channels][];
    private readonly int[] _busActive = new int[BinauralDecoder.Channels];
    private readonly float[] _fdnIn = new float[BlockSize];
    private readonly float[] _oldLr = new float[Bins], _oldLi = new float[Bins], _oldRr = new float[Bins], _oldRi = new float[Bins];
    private readonly float[] _newLr = new float[Bins], _newLi = new float[Bins], _newRr = new float[Bins], _newRi = new float[Bins];
    private readonly float[] _re = new float[FftSize], _im = new float[FftSize];
    private readonly float[] _re2 = new float[FftSize], _im2 = new float[FftSize];
    private readonly float[] _ar = new float[Bins], _ai = new float[Bins], _br = new float[Bins], _bi = new float[Bins];
    private readonly float[] _output = new float[BlockSize * 2];
    private int _outputPos = BlockSize * 2;
    private long _block;
    private long _produced;

    public SpatialRenderer(SpatialScene scene, HrtfSet? hrtf = null)
    {
        _scene = scene;
        scene.Validate();
        _hrtf = hrtf ?? HrtfSet.Load(scene.ResolvedHrtf);
        _decoder = BinauralDecoder.For(_hrtf);
        _listener = new ScenePath(scene.Listener?.Path, scene.Listener?.Interpolation, Vec3.Zero);
        _master = (float)Math.Pow(10, scene.GainDb / 20);
        for (var c = 0; c < _bus.Length; c++) _bus[c] = new float[FftSize];
        Duration = scene.ComputeDuration(StemReader.Length);
        _totalFrames = (long)Math.Round(Duration.TotalSeconds * Rate);

        if (scene.Room is { } room) _room = new Room(room);
        var reverbOn = scene.Reverb?.Enabled ?? true;
        if (reverbOn && (_room is not null || scene.Reverb?.Seconds is not null))
        {
            var volume = _room?.Volume ?? 1000;
            var surface = _room?.Surface ?? 600;
            var (mid, high) = _room?.ReverbTimes() ?? (1.2, 0.8);
            if (scene.Reverb?.Seconds is { } s)
            {
                high = s * Math.Clamp(high / Math.Max(mid, 1e-3), 0.2, 1.5);
                mid = s;
            }
            if (mid >= 0.05)
            {
                var critical = 0.057 * Math.Sqrt(volume / mid);
                var meanFreePath = 4 * volume / surface / scene.SpeedOfSound;
                _reverb = new LateReverb(Math.Min(mid, 30), Math.Min(high, 30), meanFreePath, critical, scene.Reverb?.GainDb ?? 0);
            }
        }

        var reach = _listener.MaxDistance + (_room?.Diagonal ?? 0) * ((_room?.Order ?? 0) + 1);
        try
        {
            foreach (var s in scene.Sources) _voices.Add(new Voice(this, s, reach));
            foreach (var b in scene.Beds) _beds.Add(new BedVoice(b));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
    public TimeSpan Duration { get; }

    /// <summary>The time a scene without a set duration keeps sounding after its last sound ends.</summary>
    public static double TailSeconds(SpatialScene scene)
    {
        var reverb = scene.Reverb?.Enabled == false ? 0
            : scene.Reverb?.Seconds ?? (scene.Room is { } r ? new Room(r).ReverbTimes().Mid : 0);
        return Math.Min(reverb, 10) + 0.5;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var written = 0;
        count -= count % 2;
        while (written < count)
        {
            if (_produced >= _totalFrames && _outputPos >= _output.Length) break;
            if (_outputPos >= _output.Length)
            {
                RenderBlock();
                _outputPos = 0;
            }
            var framesLeft = _totalFrames - (_produced - (_output.Length - _outputPos) / 2);
            var n = (int)Math.Min(Math.Min(count - written, _output.Length - _outputPos), Math.Max(0, framesLeft) * 2);
            if (n <= 0) { _outputPos = _output.Length; break; }
            for (var i = 0; i < n; i++)
            {
                var v = _output[_outputPos + i];
                buffer[offset + written + i] = v > 1 ? 1 : v < -1 ? -1 : v;
            }
            written += n;
            _outputPos += n;
        }
        return written;
    }

    /// <summary>Renders the whole scene into interleaved stereo, for tests and the packaged render.</summary>
    public void RenderToWav(string path, Action<double>? progress = null)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(Rate, 16, 2));
        var buffer = new float[BlockSize * 2 * 8];
        var pcm = new byte[buffer.Length * 2];
        long done = 0;
        int got;
        while ((got = Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i < got; i++)
            {
                var s = (short)Math.Round(Math.Clamp(buffer[i], -1f, 1f) * 32767);
                pcm[i * 2] = (byte)s;
                pcm[i * 2 + 1] = (byte)(s >> 8);
            }
            writer.Write(pcm, 0, got * 2);
            done += got / 2;
            progress?.Invoke(done / (double)Math.Max(1, _totalFrames));
        }
    }

    public void Dispose()
    {
        foreach (var v in _voices) v.Dispose();
        foreach (var b in _beds) b.Dispose();
    }

    private void RenderBlock()
    {
        var t1 = (_block + 1) * (double)BlockSize / Rate;
        var lp = _listener.Evaluate(t1);
        var worldToListener = Mat3.FromYawPitchRoll(lp.Yaw, lp.Pitch, lp.Roll).Transposed();
        var frame = new Frame(lp.Position, worldToListener);

        Array.Clear(_oldLr); Array.Clear(_oldLi); Array.Clear(_oldRr); Array.Clear(_oldRi);
        Array.Clear(_newLr); Array.Clear(_newLi); Array.Clear(_newRr); Array.Clear(_newRi);
        for (var c = 0; c < _bus.Length; c++) Array.Clear(_bus[c], BlockSize, BlockSize);
        Array.Clear(_fdnIn);
        var busUsed = new bool[_bus.Length];

        foreach (var v in _voices) v.Process(t1, frame, busUsed);
        foreach (var b in _beds) b.Process(frame, _listener.HasRotation, _bus, busUsed);
        if (_reverb is not null)
        {
            _reverb.Process(_fdnIn, BlockSize, _bus, BlockSize);
            Array.Fill(busUsed, true);
        }

        // The Ambisonic bus, two channels per transform, through the decoder.
        for (var c = 0; c < _bus.Length; c++)
        {
            if (busUsed[c]) _busActive[c] = 2;
        }
        Array.Clear(_ar); // reused below as the bus's left/right accumulators
        var busLr = new float[Bins]; var busLi = new float[Bins]; var busRr = new float[Bins]; var busRi = new float[Bins];
        var anyBus = false;
        for (var c = 0; c < _bus.Length; c += 2)
        {
            var d = c + 1 < _bus.Length ? c + 1 : -1;
            var live = _busActive[c] > 0 || (d >= 0 && _busActive[d] > 0);
            if (live)
            {
                anyBus = true;
                Array.Copy(_bus[c], _re, FftSize);
                if (d >= 0) Array.Copy(_bus[d], _im, FftSize); else Array.Clear(_im);
                _fft.Forward(_re, _im);
                _fft.SplitPair(_re, _im, _ar, _ai, _br, _bi);
                MultiplyAdd(_ar, _ai, _decoder.LeftRe[c], _decoder.LeftIm[c], busLr, busLi);
                MultiplyAdd(_ar, _ai, _decoder.RightRe[c], _decoder.RightIm[c], busRr, busRi);
                if (d >= 0)
                {
                    MultiplyAdd(_br, _bi, _decoder.LeftRe[d], _decoder.LeftIm[d], busLr, busLi);
                    MultiplyAdd(_br, _bi, _decoder.RightRe[d], _decoder.RightIm[d], busRr, busRi);
                }
            }
        }
        for (var c = 0; c < _bus.Length; c++)
        {
            Array.Copy(_bus[c], BlockSize, _bus[c], 0, BlockSize);
            if (_busActive[c] > 0) _busActive[c]--;
        }
        if (anyBus)
        {
            for (var k = 0; k < Bins; k++)
            {
                _oldLr[k] += busLr[k]; _oldLi[k] += busLi[k]; _oldRr[k] += busRr[k]; _oldRi[k] += busRi[k];
                _newLr[k] += busLr[k]; _newLi[k] += busLi[k]; _newRr[k] += busRr[k]; _newRi[k] += busRi[k];
            }
        }

        // Last block's filters and this block's, crossfaded across the block.
        _fft.JoinPair(_oldLr, _oldLi, _oldRr, _oldRi, _re, _im);
        _fft.Inverse(_re, _im);
        _fft.JoinPair(_newLr, _newLi, _newRr, _newRi, _re2, _im2);
        _fft.Inverse(_re2, _im2);
        for (var n = 0; n < BlockSize; n++)
        {
            var a = (n + 1) / (float)BlockSize;
            var l = _re[BlockSize + n] * (1 - a) + _re2[BlockSize + n] * a;
            var r = _im[BlockSize + n] * (1 - a) + _im2[BlockSize + n] * a;
            _output[n * 2] = l * _master;
            _output[n * 2 + 1] = r * _master;
        }
        _block++;
        _produced += BlockSize;
    }

    private static void MultiplyAdd(float[] xr, float[] xi, float[] hr, float[] hi, float[] accR, float[] accI)
    {
        for (var k = 0; k < Bins; k++)
        {
            accR[k] += xr[k] * hr[k] - xi[k] * hi[k];
            accI[k] += xr[k] * hi[k] + xi[k] * hr[k];
        }
    }

    private static readonly System.Numerics.Vector<float> LaneSteps = MakeLaneSteps();

    private static System.Numerics.Vector<float> MakeLaneSteps()
    {
        var lanes = new float[System.Numerics.Vector<float>.Count];
        for (var i = 0; i < lanes.Length; i++) lanes[i] = i + 1;
        return new System.Numerics.Vector<float>(lanes);
    }

    /// <summary>dst[offset + n] += src[n] × the gain ramped from g0 to g1 across the block.</summary>
    private static void AddRamp(float[] dst, int offset, float[] src, float g0, float g1)
    {
        if (g0 == 0 && g1 == 0) return;
        var step = (g1 - g0) / BlockSize;
        var width = System.Numerics.Vector<float>.Count;
        var stepVector = LaneSteps * step;
        var n = 0;
        for (; n <= BlockSize - width; n += width)
        {
            var g = new System.Numerics.Vector<float>(g0 + step * n) + stepVector;
            var d = new System.Numerics.Vector<float>(dst, offset + n) + new System.Numerics.Vector<float>(src, n) * g;
            d.CopyTo(dst, offset + n);
        }
        for (; n < BlockSize; n++) dst[offset + n] += src[n] * (g0 + step * (n + 1));
    }

    private static double Db(double db) => Math.Pow(10, db / 20);

    /// <summary>The one-pole coefficient whose loss at 10 kHz is <paramref name="db"/> (0 when there is none to speak of).</summary>
    private static float LowpassFor(double db)
    {
        if (db < 0.05) return 0;
        var fc = 10000 / Math.Sqrt(Math.Pow(10, db / 10) - 1);
        if (fc >= 20000) return 0;
        return (float)Math.Exp(-2 * Math.PI * fc / Rate);
    }

    private readonly record struct Frame(Vec3 Position, Mat3 WorldToListener);

    /// <summary>A shoebox room's walls as the renderer needs them.</summary>
    private sealed class Room
    {
        public readonly Vec3 Min, Max;
        public readonly int Order;
        // [axis, side(0 = min wall, 1 = max wall), band]
        public readonly double[,,] Beta = new double[3, 2, 3];
        public readonly double[,,] Alpha = new double[3, 2, 3];
        public readonly List<(int Kx, int Ky, int Kz)> Images = [];

        public Room(SpatialRoom room)
        {
            Min = new Vec3(room.Min[0], room.Min[1], room.Min[2]);
            Max = new Vec3(room.Max[0], room.Max[1], room.Max[2]);
            Order = room.ReflectionOrder;
            string[,] names = { { "back", "front" }, { "right", "left" }, { "floor", "ceiling" } };
            for (var a = 0; a < 3; a++)
            for (var s = 0; s < 2; s++)
            {
                var abs = room.Absorption(names[a, s]);
                for (var b = 0; b < 3; b++)
                {
                    Alpha[a, s, b] = abs[b];
                    Beta[a, s, b] = Math.Sqrt(Math.Max(0, 1 - abs[b]));
                }
            }
            for (var kx = -Order; kx <= Order; kx++)
            for (var ky = -Order; ky <= Order; ky++)
            for (var kz = -Order; kz <= Order; kz++)
            {
                var o = Math.Abs(kx) + Math.Abs(ky) + Math.Abs(kz);
                if (o == 0 || o > Order) continue;
                Images.Add((kx, ky, kz));
            }
        }

        public double Volume => (Max.X - Min.X) * (Max.Y - Min.Y) * (Max.Z - Min.Z);
        public double Diagonal => (Max - Min).Length;

        private double Area(int axis)
        {
            var d = Max - Min;
            return axis switch { 0 => d.Y * d.Z, 1 => d.X * d.Z, _ => d.X * d.Y };
        }

        public double Surface => 2 * (Area(0) + Area(1) + Area(2));

        /// <summary>Eyring reverb times at mid and high frequencies, with air absorption at high.</summary>
        public (double Mid, double High) ReverbTimes()
        {
            double T(int band, double air)
            {
                double absorbed = 0;
                for (var a = 0; a < 3; a++)
                for (var s = 0; s < 2; s++)
                    absorbed += Area(a) * Alpha[a, s, band];
                var mean = Math.Min(0.999, absorbed / Surface);
                var denominator = -Surface * Math.Log(1 - mean) + 4 * air * Volume;
                return Math.Clamp(0.161 * Volume / denominator, 0.01, 30);
            }
            return (T(1, 0.0023), T(2, 0.023));
        }

        /// <summary>The image of <paramref name="s"/> with <paramref name="k"/> reflections on <paramref name="axis"/>, and the walls it touched.</summary>
        public double Image(int axis, int k, double s, out int lowHits, out int highHits)
        {
            var lo = Min[axis];
            var length = Max[axis] - lo;
            var local = s - lo;
            var m = Math.Abs(k);
            if (k >= 0) { highHits = (m + 1) / 2; lowHits = m / 2; }
            else { lowHits = (m + 1) / 2; highHits = m / 2; }
            var x = (k & 1) == 0 ? k * length + local : (k + 1) * length - local;
            return lo + x;
        }
    }

    /// <summary>One source: its sound, a delay line, and the state of each path it takes to the ears.</summary>
    private sealed class Voice : IDisposable
    {
        private readonly SpatialRenderer _r;
        private readonly SpatialSource _source;
        private readonly StemReader _stem;
        private readonly ScenePath _path;
        private readonly float[] _line;
        private readonly int _mask;
        private long _written;
        private readonly float[] _input = new float[BlockSize];
        private readonly float[] _xl = new float[FftSize];
        private readonly float[] _xr = new float[FftSize];
        private readonly float[] _kl = new float[FftSize];
        private readonly float[] _kr = new float[FftSize];
        private readonly float[] _hLr = new float[Bins], _hLi = new float[Bins], _hRr = new float[Bins], _hRi = new float[Bins];
        private readonly float[] _pLr = new float[Bins], _pLi = new float[Bins], _pRr = new float[Bins], _pRi = new float[Bins];
        private readonly float[] _sl = new float[Bins], _sli = new float[Bins], _sr = new float[Bins], _sri = new float[Bins];
        private readonly double[] _capWeights;
        private readonly double _blend;
        private readonly Image[] _images;
        private readonly double[] _shScratch = new double[BinauralDecoder.Channels];
        private bool _started;
        private long _silentRun;
        private readonly float[] _tmp = new float[BlockSize];
        private double _dl, _dr, _dc, _gl, _gr, _send;
        private float _al, _ar;
        private float _yl, _yr, _yc;
        private readonly float[] _spread = new float[BinauralDecoder.Channels];
        private readonly float[] _spreadNew = new float[BinauralDecoder.Channels];

        public Voice(SpatialRenderer r, SpatialSource source, double reach)
        {
            _r = r;
            _source = source;
            _stem = new StemReader(source.ResolvedAudio ?? source.Audio!, source.Start, source.Loop, source.End);
            _path = new ScenePath(source.Path, source.Interpolation, Vec3.Forward);
            var farthest = _path.MaxDistance + reach + 2;
            var samples = (int)Math.Min(farthest / r._scene.SpeedOfSound * Rate + 2 * BlockSize + 64, 1 << 24);
            var size = 1;
            while (size < samples) size <<= 1;
            _line = new float[size];
            _mask = size - 1;
            var spread = Math.Clamp(source.SpreadDegrees, 0, 360);
            _blend = Math.Clamp(spread / 60, 0, 1);
            _capWeights = SphericalHarmonics.CapWeights(BinauralDecoder.Order, spread / 2 * Math.PI / 180);
            _images = r._room is null ? [] : [.. r._room.Images.Select(k => new Image(k))];
        }

        public void Dispose() => _stem.Dispose();

        public void Process(double t1, Frame frame, bool[] busUsed)
        {
            var r = _r;
            var scene = r._scene;
            _stem.ReadMono(_input, BlockSize);
            var silent = true;
            for (var n = 0; n < BlockSize && silent; n++) silent = _input[n] == 0;
            _silentRun = silent ? _silentRun + BlockSize : 0;
            if (_silentRun > _line.Length + 2L * BlockSize)
            {
                // Nothing sounding and nothing left in flight: the line, the ear buffers
                // and the filters are all silent, so this block adds nothing.
                _written += BlockSize;
                _started = false;
                _yl = _yr = _yc = 0;
                foreach (var image in _images) { image.Started = false; image.State = 0; }
                return;
            }
            var start = _written;
            for (var n = 0; n < BlockSize; n++) _line[(start + n) & _mask] = _input[n];
            _written += BlockSize;

            var pose = _path.Evaluate(t1);
            var toSource = pose.Position - frame.Position;
            var local = frame.WorldToListener * toSource;
            var distance = Math.Max(1e-6, toSource.Length);
            var facing = Mat3.FromYawPitchRoll(pose.Yaw, pose.Pitch, 0) * Vec3.Forward;
            var level = Db(_source.GainDb + pose.GainDb);
            var c = scene.SpeedOfSound;

            double DistanceGain(double d) => Math.Pow(_source.ReferenceDistance / Math.Max(d, _source.MinDistance), _source.Rolloff);
            double Directivity(Vec3 emission)
            {
                if (_source.Directivity is not { } dv || dv.Dipole == 0) return 1;
                var cos = facing.Dot(emission.Normalized());
                return Math.Pow(Math.Abs(1 - dv.Dipole + dv.Dipole * cos), dv.Power);
            }

            // Direct sound, per ear.
            var earL = local - new Vec3(0, HeadRadius, 0);
            var earR = local - new Vec3(0, -HeadRadius, 0);
            var directivity = Directivity(frame.Position - pose.Position);
            var occlusion = Db(-OcclusionDb * pose.Occlusion);
            var pointShare = Math.Sqrt(1 - _blend);
            var gl = level * directivity * occlusion * DistanceGain(earL.Length) * pointShare;
            var gr = level * directivity * occlusion * DistanceGain(earR.Length) * pointShare;
            var propagation = scene.Doppler ? distance / c * Rate : 0;
            var hf = AirDbPerMetreAt10k * distance + OcclusionHighDb * pose.Occlusion;
            var a = LowpassFor(hf);

            Span<int> idx = stackalloc int[3];
            Span<float> w = stackalloc float[3];
            Array.Clear(_kl);
            Array.Clear(_kr);
            var hrtf = r._hrtf;
            double hdl = 0, hdr = 0;
            var count = hrtf.Lookup(earL, idx, w);
            for (var i = 0; i < count; i++)
            {
                var h = hrtf.Left[idx[i]];
                for (var t = 0; t < h.Length; t++) _kl[t] += h[t] * w[i];
                hdl += hrtf.DelayLeft[idx[i]] * w[i];
            }
            count = hrtf.Lookup(earR, idx, w);
            for (var i = 0; i < count; i++)
            {
                var h = hrtf.Right[idx[i]];
                for (var t = 0; t < h.Length; t++) _kr[t] += h[t] * w[i];
                hdr += hrtf.DelayRight[idx[i]] * w[i];
            }
            Array.Copy(_kl, r._re, FftSize);
            Array.Copy(_kr, r._im, FftSize);
            r._fft.Forward(r._re, r._im);
            r._fft.SplitPair(r._re, r._im, _hLr, _hLi, _hRr, _hRi);

            var dl = BaseDelay + propagation + hdl;
            var dr = BaseDelay + propagation + hdr;
            var dc = BaseDelay + propagation;
            var send = r._reverb is null ? 0 : level * Db(_source.ReverbSendDb);
            if (!_started)
            {
                _dl = dl; _dr = dr; _dc = dc; _gl = gl; _gr = gr; _send = send; _al = a; _ar = a;
                Array.Copy(_hLr, _pLr, Bins); Array.Copy(_hLi, _pLi, Bins); Array.Copy(_hRr, _pRr, Bins); Array.Copy(_hRi, _pRi, Bins);
            }

            // Spread: the share of the sound that is a cap rather than a point, straight onto the bus.
            var spreading = _blend > 0;
            if (spreading)
            {
                SphericalHarmonics.Evaluate(BinauralDecoder.Order, local, _shScratch);
                var g = level * directivity * occlusion * DistanceGain(distance) * Math.Sqrt(_blend);
                for (var ch = 0; ch < _spreadNew.Length; ch++)
                    _spreadNew[ch] = (float)(_shScratch[ch] * _capWeights[SphericalHarmonics.OrderOf(ch)] * g);
                if (!_started) Array.Copy(_spreadNew, _spread, _spread.Length);
            }

            var lineMask = _mask;
            var line = _line;
            var bus = r._bus;
            for (var n = 0; n < BlockSize; n++)
            {
                var u = (n + 1) / (double)BlockSize;
                var now = start + n;
                var xl = ReadCubic(line, lineMask, now - (_dl + (dl - _dl) * u)) * (float)(_gl + (gl - _gl) * u);
                var xr = ReadCubic(line, lineMask, now - (_dr + (dr - _dr) * u)) * (float)(_gr + (gr - _gr) * u);
                _yl += (1 - a) * (xl - _yl);
                _yr += (1 - a) * (xr - _yr);
                _xl[BlockSize + n] = a == 0 ? xl : _yl;
                _xr[BlockSize + n] = a == 0 ? xr : _yr;
                if (send > 0 || _send > 0 || spreading)
                {
                    var xc = ReadCubic(line, lineMask, now - (_dc + (dc - _dc) * u));
                    if (send > 0 || _send > 0) r._fdnIn[n] += xc * (float)(_send + (send - _send) * u);
                    if (spreading)
                    {
                        _yc += (1 - a) * (xc - _yc);
                        _tmp[n] = a == 0 ? xc : _yc;
                    }
                }
            }
            if (spreading)
            {
                for (var ch = 0; ch < _spread.Length; ch++)
                {
                    AddRamp(bus[ch], BlockSize, _tmp, _spread[ch], _spreadNew[ch]);
                    busUsed[ch] = true;
                }
                Array.Copy(_spreadNew, _spread, _spread.Length);
            }

            // The ear signals through last block's HRTF and this block's.
            Array.Copy(_xl, r._re, FftSize);
            Array.Copy(_xr, r._im, FftSize);
            r._fft.Forward(r._re, r._im);
            r._fft.SplitPair(r._re, r._im, _sl, _sli, _sr, _sri);
            MultiplyAdd(_sl, _sli, _pLr, _pLi, r._oldLr, r._oldLi);
            MultiplyAdd(_sr, _sri, _pRr, _pRi, r._oldRr, r._oldRi);
            MultiplyAdd(_sl, _sli, _hLr, _hLi, r._newLr, r._newLi);
            MultiplyAdd(_sr, _sri, _hRr, _hRi, r._newRr, r._newRi);
            Array.Copy(_xl, BlockSize, _xl, 0, BlockSize);
            Array.Copy(_xr, BlockSize, _xr, 0, BlockSize);
            Array.Copy(_hLr, _pLr, Bins); Array.Copy(_hLi, _pLi, Bins); Array.Copy(_hRr, _pRr, Bins); Array.Copy(_hRi, _pRi, Bins);

            // Reflections off the walls.
            if (r._room is { } room)
            {
                foreach (var image in _images)
                {
                    double beta = 1;
                    double hfLoss = 0;
                    var pos = pose.Position;
                    var emission = frame.Position;
                    for (var axis = 0; axis < 3; axis++)
                    {
                        var k = axis == 0 ? image.Key.Kx : axis == 1 ? image.Key.Ky : image.Key.Kz;
                        if (k == 0) continue;
                        var x = room.Image(axis, k, pos[axis], out var lowHits, out var highHits);
                        pos = pos.With(axis, x);
                        var mid = Math.Pow(room.Beta[axis, 0, 1], lowHits) * Math.Pow(room.Beta[axis, 1, 1], highHits);
                        var high = Math.Pow(room.Beta[axis, 0, 2], lowHits) * Math.Pow(room.Beta[axis, 1, 2], highHits);
                        beta *= mid;
                        if (mid > 1e-6 && high < mid) hfLoss += 20 * Math.Log10(mid / Math.Max(high, 1e-6));
                    }
                    var toImage = pos - frame.Position;
                    var ri = Math.Max(1e-6, toImage.Length);
                    // The way the sound left the real source: the image's emission, mirrored back.
                    var out1 = frame.Position - pos;
                    if ((image.Key.Kx & 1) != 0) out1 = out1.With(0, -out1.X);
                    if ((image.Key.Ky & 1) != 0) out1 = out1.With(1, -out1.Y);
                    if ((image.Key.Kz & 1) != 0) out1 = out1.With(2, -out1.Z);
                    var gain = level * beta * DistanceGain(ri) * Directivity(out1);
                    var delay = BaseDelay + (scene.Doppler ? ri / c * Rate : Math.Max(0, ri - distance) / c * Rate);
                    delay = Math.Min(delay, _line.Length - BlockSize - 8);
                    var ia = LowpassFor(AirDbPerMetreAt10k * ri + hfLoss);
                    var order = image.Order == 1 ? BinauralDecoder.Order : 1;
                    var channels = SphericalHarmonics.ChannelCount(order);
                    SphericalHarmonics.Evaluate(order, frame.WorldToListener * toImage, _shScratch);
                    for (var ch = 0; ch < channels; ch++) image.Next[ch] = (float)(_shScratch[ch] * gain);
                    if (!image.Started)
                    {
                        Array.Copy(image.Next, image.Gains, channels);
                        image.Delay = delay;
                        image.Started = true;
                    }
                    if (gain < 1e-7 && image.Gains[0] == 0 && image.Gains.All(g => g == 0))
                    {
                        image.Delay = delay;
                        continue;
                    }
                    var tmp = _tmp;
                    for (var n = 0; n < BlockSize; n++)
                    {
                        var u = (n + 1) / (float)BlockSize;
                        var x = ReadLinear(line, lineMask, start + n - (image.Delay + (delay - image.Delay) * u));
                        image.State += (1 - ia) * (x - image.State);
                        tmp[n] = ia == 0 ? x : image.State;
                    }
                    for (var ch = 0; ch < channels; ch++)
                        AddRamp(bus[ch], BlockSize, tmp, image.Gains[ch], image.Next[ch]);
                    for (var ch = 0; ch < channels; ch++) busUsed[ch] = true;
                    Array.Copy(image.Next, image.Gains, channels);
                    image.Delay = delay;
                }
            }

            _dl = dl; _dr = dr; _dc = dc; _gl = gl; _gr = gr; _send = send; _al = a; _ar = a;
            _started = true;
        }

        private static float ReadCubic(float[] line, int mask, double position)
        {
            var i = (long)Math.Floor(position);
            var f = (float)(position - i);
            var x0 = line[(i - 1) & mask];
            var x1 = line[i & mask];
            var x2 = line[(i + 1) & mask];
            var x3 = line[(i + 2) & mask];
            var c1 = 0.5f * (x2 - x0);
            var c2 = x0 - 2.5f * x1 + 2f * x2 - 0.5f * x3;
            var c3 = 0.5f * (x3 - x0) + 1.5f * (x1 - x2);
            return ((c3 * f + c2) * f + c1) * f + x1;
        }

        private static float ReadLinear(float[] line, int mask, double position)
        {
            var i = (long)Math.Floor(position);
            var f = (float)(position - i);
            return line[i & mask] + (line[(i + 1) & mask] - line[i & mask]) * f;
        }

        private sealed class Image((int Kx, int Ky, int Kz) key)
        {
            public readonly (int Kx, int Ky, int Kz) Key = key;
            public readonly int Order = Math.Abs(key.Kx) + Math.Abs(key.Ky) + Math.Abs(key.Kz);
            public readonly float[] Gains = new float[BinauralDecoder.Channels];
            public readonly float[] Next = new float[BinauralDecoder.Channels];
            public double Delay;
            public float State;
            public bool Started;
        }
    }

    /// <summary>An Ambisonic bed: read, brought to SN3D, turned with the listener's head, added to the bus.</summary>
    private sealed class BedVoice : IDisposable
    {
        private readonly SpatialBed _bed;
        private readonly StemReader[] _readers;
        private readonly int _channels;
        private readonly float[][] _signal;
        private readonly float[] _scratch;
        private readonly float[] _scale;
        private double[,]? _rotation;

        public BedVoice(SpatialBed bed)
        {
            _bed = bed;
            _channels = SphericalHarmonics.ChannelCount(bed.Order);
            if (bed.ResolvedChannels is { Count: > 0 } files)
                _readers = [.. files.Select(f => new StemReader(f, bed.Start, bed.Loop, bed.End))];
            else
            {
                var reader = new StemReader(bed.ResolvedAudio ?? bed.Audio!, bed.Start, bed.Loop, bed.End);
                if (reader.Channels < _channels)
                {
                    reader.Dispose();
                    throw new MixValidationException($"Bed '{bed.Id}' is order {bed.Order} but its file has {reader.Channels} channels, not {_channels}.");
                }
                _readers = [reader];
            }
            _signal = [.. Enumerable.Range(0, _channels).Select(_ => new float[BlockSize])];
            _scratch = new float[BlockSize * Math.Max(1, _readers[0].Channels)];
            var n3d = bed.Normalization.Equals("n3d", StringComparison.OrdinalIgnoreCase);
            var gain = Db(bed.GainDb);
            _scale = [.. Enumerable.Range(0, _channels).Select(c => (float)(gain / (n3d ? SphericalHarmonics.N3dFromSn3d(c) : 1)))];
        }

        public void Dispose()
        {
            foreach (var r in _readers) r.Dispose();
        }

        public void Process(Frame frame, bool rotates, float[][] bus, bool[] busUsed)
        {
            if (_readers.Length == 1)
            {
                var reader = _readers[0];
                var ch = reader.Channels;
                reader.Read(_scratch, BlockSize);
                for (var c = 0; c < _channels; c++)
                for (var n = 0; n < BlockSize; n++)
                    _signal[c][n] = _scratch[n * ch + c] * _scale[c];
            }
            else
            {
                for (var c = 0; c < _channels; c++)
                {
                    _readers[c].ReadMono(_signal[c], BlockSize);
                    for (var n = 0; n < BlockSize; n++) _signal[c][n] *= _scale[c];
                }
            }

            if (!rotates)
            {
                for (var c = 0; c < _channels; c++)
                {
                    var dst = bus[c];
                    var src = _signal[c];
                    for (var n = 0; n < BlockSize; n++) dst[BlockSize + n] += src[n];
                    busUsed[c] = true;
                }
                return;
            }

            var next = SphericalHarmonics.RotationMatrix(_bed.Order, frame.WorldToListener);
            var prev = _rotation ?? next;
            for (var o = 0; o < _channels; o++)
            {
                var dst = bus[o];
                for (var c = 0; c < _channels; c++)
                {
                    var m0 = (float)prev[o, c];
                    var m1 = (float)next[o, c];
                    if (Math.Abs(m0) < 1e-7 && Math.Abs(m1) < 1e-7) continue;
                    var src = _signal[c];
                    for (var n = 0; n < BlockSize; n++)
                        dst[BlockSize + n] += src[n] * (m0 + (m1 - m0) * (n + 1) / BlockSize);
                }
                busUsed[o] = true;
            }
            _rotation = next;
        }
    }
}
