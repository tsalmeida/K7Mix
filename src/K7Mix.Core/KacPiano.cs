using System.Text;

namespace K7Mix.Core;

/// <summary>
/// The <c>kac-piano-1</c> synth profile: the piano Knife and Card and Running Wild
/// have always played MIDI with (kac_tapes.c / music.c <c>rwm_midi_*</c>), ported
/// sample for sample so a MIDI track sounds the same in K7 Mix as in the games.
/// The profile is normative (documents/formats/playback-profile.md): a change to
/// any constant here is a new profile id, never an edit to this one.
/// <para>
/// Everything a general MIDI file can ask for that this piano cannot do falls back
/// to the piano: every program on every channel is the same piano voice, and pitch
/// bend, controllers (sustain included), aftertouch and SysEx are read and ignored.
/// The one exception is the General MIDI percussion channel (channel 10), which is
/// silent: drum keys played as piano pitches are noise, not rhythm.
/// </para>
/// </summary>
public static class KacPiano
{
    public const string Id = "kac-piano-1";
    public const int SampleRate = 44100;
    public const int Voices = 24;
    public const int PercussionChannel = 9;
    public const double Volume = 0.55;
    public const int TailSamples = SampleRate * 2;

    private const int RawTempo = 0;
    private const int RawNoteOff = 1;
    private const int RawNoteOn = 2;

    public readonly record struct NoteEvent(uint SampleTime, byte Note, byte Velocity, bool On);

    public sealed class Song
    {
        internal Song(NoteEvent[] events, uint totalSamples, IReadOnlyList<string> ignored)
        {
            Events = events;
            TotalSamples = totalSamples;
            Ignored = ignored;
        }

        public NoteEvent[] Events { get; }

        /// <summary>The last note event plus the two-second tail: the track's length.</summary>
        public uint TotalSamples { get; }

        public TimeSpan Duration => TimeSpan.FromSeconds(TotalSamples / (double)SampleRate);

        /// <summary>What the file asked for that the piano plays as piano, or not at all.</summary>
        public IReadOnlyList<string> Ignored { get; }
    }

    public static Song Load(string path) => Parse(File.ReadAllBytes(path));

    public static TimeSpan Duration(string path) => Load(path).Duration;

    /// <summary>
    /// Parse a Standard MIDI File the way <c>rwm_midi_load</c> does: every track's
    /// events on one timeline, sorted by tick, then tempo before note-off before
    /// note-on, then file order; ticks become sample times through the tempo map.
    /// </summary>
    public static Song Parse(byte[] data)
    {
        if (data.Length < 14 || data[0] != 'M' || data[1] != 'T' || data[2] != 'h' || data[3] != 'd' ||
            Be32(data, 4) < 6)
            throw new MixValidationException("This is not a Standard MIDI File.");
        var trackCount = Be16(data, 10);
        var division = Be16(data, 12);
        if ((division & 0x8000) != 0 || division == 0)
            throw new MixValidationException("This MIDI file uses SMPTE time, which the piano cannot play.");

        var ignored = new SortedSet<string>(StringComparer.Ordinal);
        var raw = new List<(uint Tick, uint Seq, int Kind, byte Note, byte Velocity, uint Tempo)>();
        uint seq = 0;
        var size = (uint)data.Length;
        var cursor = 8 + Be32(data, 4);
        for (var track = 0; track < trackCount; track++)
        {
            if (cursor + 8 > size) break;
            if (data[cursor] != 'M' || data[cursor + 1] != 'T' || data[cursor + 2] != 'r' || data[cursor + 3] != 'k') break;
            var length = Be32(data, (int)cursor + 4);
            cursor += 8;
            if (cursor + length > size) break;
            var end = cursor + length;
            uint tick = 0;
            byte running = 0;
            while (cursor < end)
            {
                var delta = Vlq(data, end, ref cursor, out var ok);
                if (!ok || cursor >= end) { cursor = end; break; }
                tick += delta;
                var status = data[cursor];
                if (status < 0x80)
                {
                    if (running == 0) { cursor = end; break; }
                    status = running;
                }
                else
                {
                    cursor++;
                    if (status < 0xF0) running = status;
                }

                if (status == 0xFF)
                {
                    if (cursor >= end) break;
                    var type = data[cursor++];
                    var len = Vlq(data, end, ref cursor, out ok);
                    if (!ok || cursor + len > end) { cursor = end; break; }
                    if (type == 0x51 && len == 3)
                    {
                        var tempo = ((uint)data[cursor] << 16) | ((uint)data[cursor + 1] << 8) | data[cursor + 2];
                        raw.Add((tick, seq++, RawTempo, 0, 0, tempo));
                    }
                    cursor += len;
                    continue;
                }
                if (status is 0xF0 or 0xF7)
                {
                    var len = Vlq(data, end, ref cursor, out ok);
                    if (!ok || cursor + len > end) { cursor = end; break; }
                    cursor += len;
                    ignored.Add("SysEx");
                    continue;
                }

                var channel = status & 0x0F;
                switch (status & 0xF0)
                {
                    case 0x80:
                    case 0x90:
                    {
                        if (cursor + 2 > end) { cursor = end; break; }
                        var note = data[cursor++];
                        var velocity = data[cursor++];
                        if (channel == PercussionChannel)
                        {
                            ignored.Add("percussion (channel 10 is silent)");
                            break;
                        }
                        var kind = (status & 0xF0) == 0x80 || velocity == 0 ? RawNoteOff : RawNoteOn;
                        raw.Add((tick, seq++, kind, note, velocity, 0));
                        break;
                    }
                    case 0xA0:
                    case 0xB0:
                    case 0xE0:
                        if (cursor + 2 > end) { cursor = end; break; }
                        ignored.Add((status & 0xF0) switch
                        {
                            0xA0 => "aftertouch",
                            0xB0 => "controllers",
                            _ => "pitch bend",
                        });
                        cursor += 2;
                        break;
                    case 0xC0:
                    case 0xD0:
                        if (cursor + 1 > end) { cursor = end; break; }
                        ignored.Add((status & 0xF0) == 0xC0 ? "instruments (every program is the piano)" : "aftertouch");
                        cursor += 1;
                        break;
                    default:
                        cursor = end;
                        break;
                }
            }
        }

        // List.Sort is unstable, but (tick, kind, seq) is a total order.
        raw.Sort((a, b) =>
        {
            var c = a.Tick.CompareTo(b.Tick);
            if (c != 0) return c;
            c = a.Kind.CompareTo(b.Kind);
            return c != 0 ? c : a.Seq.CompareTo(b.Seq);
        });

        var events = new List<NoteEvent>(raw.Count);
        uint currentTick = 0;
        uint tempoUs = 500_000;
        var sampleTime = 0.0;
        uint total = 0;
        foreach (var ev in raw)
        {
            var deltaTicks = ev.Tick - currentTick;
            if (deltaTicks > 0)
            {
                sampleTime += (double)deltaTicks * tempoUs * SampleRate / (1_000_000.0 * division);
                currentTick = ev.Tick;
            }
            var at = (uint)(sampleTime + 0.5);
            if (ev.Kind == RawTempo)
            {
                if (ev.Tempo > 0) tempoUs = ev.Tempo;
                continue;
            }
            events.Add(new NoteEvent(at, ev.Note, ev.Velocity, ev.Kind == RawNoteOn));
            if (at > total) total = at;
        }
        if (events.Count == 0)
            throw new MixValidationException("This MIDI file has no notes the piano can play.");
        return new Song([.. events], total + TailSamples, [.. ignored]);
    }

    /// <summary>The whole song as mono samples in [-0.55, 0.55], as the games render it.</summary>
    public static float[] RenderMono(Song song)
    {
        var player = new Player(song);
        var output = new List<float>((int)song.TotalSamples);
        while (player.Active) output.Add((float)player.NextSample());
        return [.. output];
    }

    /// <summary>
    /// One playing copy of a song: <c>RwmMidiPlayer</c>. <see cref="NextSample"/> is
    /// <c>rwm_midi_render_sample</c>; the song has played out once <see cref="Active"/>
    /// goes false (every event played, the tail reached, every voice silent).
    /// </summary>
    public sealed class Player
    {
        private readonly Song _song;
        private readonly Voice[] _voices = new Voice[Voices];
        private int _next;
        private uint _playhead;

        public Player(Song song)
        {
            _song = song;
            Active = true;
        }

        public bool Active { get; private set; }

        public void Reset()
        {
            _next = 0;
            _playhead = 0;
            Array.Clear(_voices);
            Active = true;
        }

        public double NextSample()
        {
            var events = _song.Events;
            while (_next < events.Length && events[_next].SampleTime <= _playhead)
            {
                var ev = events[_next++];
                if (ev.On) NoteOn(ev.Note, ev.Velocity);
                else NoteOff(ev.Note);
            }

            var mixed = 0.0;
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var v = ref _voices[i];
                if (!v.Active) continue;
                var phase = v.Phase * (Math.PI * 2);
                var attack = v.Age < 220u ? v.Age / 220.0 : 1.0;
                var gain = v.Level * attack * (0.45 + v.Brightness * 0.55);
                var sample = Math.Sin(phase) * 0.72 + Math.Sin(phase * 2.0) * 0.2 + Math.Sin(phase * 3.0) * 0.08;
                mixed += sample * gain;
                v.Phase += v.Step;
                if (v.Phase >= 1.0) v.Phase -= Math.Floor(v.Phase);
                v.Age++;
                if (v.Releasing)
                {
                    v.Level *= 0.9965;
                    v.Brightness *= 0.9930;
                }
                else
                {
                    v.Level *= 0.99992;
                    v.Brightness *= 0.9995;
                }
                if (v.Level < 0.00015 || v.Brightness < 0.00015) v = default;
            }

            _playhead++;
            if (_next >= events.Length && _playhead >= _song.TotalSamples)
            {
                var any = false;
                for (var i = 0; i < _voices.Length; i++)
                    if (_voices[i].Active) { any = true; break; }
                if (!any) Active = false;
            }

            if (mixed > 1.0) mixed = 1.0;
            else if (mixed < -1.0) mixed = -1.0;
            return mixed * Volume;
        }

        private void NoteOff(byte note)
        {
            for (var i = 0; i < _voices.Length; i++)
                if (_voices[i].Active && _voices[i].Note == note) _voices[i].Releasing = true;
        }

        private void NoteOn(byte note, byte velocity)
        {
            var slot = -1;
            for (var i = 0; i < _voices.Length; i++)
                if (!_voices[i].Active) { slot = i; break; }
            if (slot < 0) slot = 0;
            var freq = 440.0 * Math.Pow(2.0, (note - 69.0) / 12.0);
            _voices[slot] = new Voice
            {
                Active = true,
                Note = note,
                Step = freq / SampleRate,
                Level = 0.035 + velocity / 127.0 * 0.09,
                Brightness = 1.0,
            };
        }
    }

    private struct Voice
    {
        public bool Active;
        public bool Releasing;
        public byte Note;
        public double Phase;
        public double Step;
        public double Level;
        public double Brightness;
        public uint Age;
    }

    /// <summary>
    /// A playback level for a MIDI track: the static gain that brings the piano's
    /// render to the tape target (-19 LUFS, ITU-R BS.1770 on the stereo signal),
    /// never pushing a sample past -1 dBFS. The same rule the games' tape builders
    /// apply, so a tape's MIDI and audio tracks sit at one level.
    /// </summary>
    public static double SuggestedGainDb(Song song)
    {
        var mono = RenderMono(song);
        var lufs = Loudness.IntegratedStereoFromMono(mono, SampleRate);
        var peak = 0f;
        foreach (var s in mono) peak = Math.Max(peak, Math.Abs(s));
        var peakDb = peak > 0 ? 20 * Math.Log10(peak) : -120;
        var gain = Math.Min(Loudness.TapeTargetLufs - lufs, -1.0 - peakDb);
        return Math.Round(double.IsFinite(gain) ? gain : 0, 2);
    }

    private static uint Vlq(byte[] data, uint end, ref uint cursor, out bool ok)
    {
        ok = false;
        uint value = 0;
        for (var i = 0; i < 4 && cursor < end; i++)
        {
            var b = data[cursor++];
            value = (value << 7) | (uint)(b & 0x7F);
            if ((b & 0x80) == 0) { ok = true; return value; }
        }
        return value;
    }

    private static int Be16(byte[] d, int i) => (d[i] << 8) | d[i + 1];

    private static uint Be32(byte[] d, int i) =>
        ((uint)d[i] << 24) | ((uint)d[i + 1] << 16) | ((uint)d[i + 2] << 8) | d[i + 3];

    internal static string Describe(Song song) =>
        song.Ignored.Count == 0 ? "" : "Played as piano: " + string.Join(", ", song.Ignored) + ".";

    internal static bool LooksLikeMidi(byte[] head) =>
        head.Length >= 4 && Encoding.ASCII.GetString(head, 0, 4) == "MThd";
}

/// <summary>ITU-R BS.1770 integrated loudness (K-weighting, 400 ms blocks, both gates).</summary>
public static class Loudness
{
    public const double TapeTargetLufs = -19.0;

    /// <summary>The loudness of a stereo signal whose two channels are both <paramref name="mono"/>.</summary>
    public static double IntegratedStereoFromMono(float[] mono, int rate)
    {
        // K-weighting: a high shelf, then a high pass (coefficients for any rate,
        // as libebur128 derives them).
        var (sb0, sb1, sb2, sa1, sa2) = Shelf(rate);
        var (hb0, hb1, hb2, ha1, ha2) = HighPass(rate);
        var block = (int)(rate * 0.4);
        var hop = (int)(rate * 0.1);
        if (mono.Length < block) block = hop = Math.Max(mono.Length, 1);
        var squares = new double[mono.Length];
        double x1 = 0, x2 = 0, s1 = 0, s2 = 0, p1 = 0, p2 = 0, z1 = 0, z2 = 0;
        for (var i = 0; i < mono.Length; i++)
        {
            double x = mono[i];
            var y = sb0 * x + sb1 * x1 + sb2 * x2 - sa1 * s1 - sa2 * s2;
            x2 = x1; x1 = x; s2 = s1; s1 = y;
            var z = hb0 * y + hb1 * p1 + hb2 * p2 - ha1 * z1 - ha2 * z2;
            p2 = p1; p1 = y; z2 = z1; z1 = z;
            squares[i] = z * z;
        }

        var prefix = new double[mono.Length + 1];
        for (var i = 0; i < mono.Length; i++) prefix[i + 1] = prefix[i] + squares[i];
        var blocks = new List<double>();
        for (var start = 0; start + block <= mono.Length; start += hop)
            blocks.Add(2 * (prefix[start + block] - prefix[start]) / block); // two equal channels
        static double L(double ms) => -0.691 + 10 * Math.Log10(ms);
        var absolute = blocks.Where(ms => ms > 0 && L(ms) > -70).ToList();
        if (absolute.Count == 0) return -70;
        var relative = L(absolute.Average()) - 10;
        var gated = absolute.Where(ms => L(ms) > relative).ToList();
        return gated.Count == 0 ? -70 : L(gated.Average());
    }

    private static (double, double, double, double, double) Shelf(int rate)
    {
        const double f0 = 1681.974450955533, g = 3.999843853973347, q = 0.7071752369554196;
        var k = Math.Tan(Math.PI * f0 / rate);
        var vh = Math.Pow(10, g / 20);
        var vb = Math.Pow(vh, 0.4996667741545416);
        var a0 = 1 + k / q + k * k;
        return ((vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0,
            2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
    }

    private static (double, double, double, double, double) HighPass(int rate)
    {
        const double f0 = 38.13547087602444, q = 0.5003270373238773;
        var k = Math.Tan(Math.PI * f0 / rate);
        var a0 = 1 + k / q + k * k;
        return (1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
    }
}
