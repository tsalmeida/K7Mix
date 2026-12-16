using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace K7Mix.Core.Spatial;

/// <summary>
/// One sound file on the scene's timeline: silent before its start, repeated when it
/// loops, silent after its end. Reads Ogg Vorbis, WAV, MP3 and FLAC at any rate;
/// everything comes out at 44100 Hz.
/// </summary>
internal sealed class StemReader : IDisposable
{
    private readonly string _path;
    private readonly long _start;
    private readonly long _end;
    private readonly bool _loop;
    private IDisposable? _file;
    private WaveStream? _stream;
    private ISampleProvider? _provider;
    private float[] _scratch = [];
    private long _position;
    private bool _ended;

    public StemReader(string path, double start, bool loop, double? end)
    {
        _path = path;
        _start = (long)Math.Round(start * HrtfSet.SampleRate);
        _end = end is { } e ? (long)Math.Round(e * HrtfSet.SampleRate) : long.MaxValue;
        _loop = loop;
        Open();
        Channels = _provider!.WaveFormat.Channels;
    }

    public int Channels { get; }

    public static TimeSpan Length(string path)
    {
        using var reader = new StemReader(path, 0, false, null);
        return reader._stream?.TotalTime ?? TimeSpan.Zero;
    }

    private void Open()
    {
        if (!File.Exists(_path)) throw new MixValidationException($"Sound file not found: {_path}");
        Span<byte> head = stackalloc byte[4];
        using (var probe = File.OpenRead(_path)) probe.ReadExactly(head);
        if (head.SequenceEqual("OggS"u8))
        {
            var vorbis = new VorbisWaveReader(_path);
            _file = vorbis;
            _stream = vorbis;
            _provider = vorbis.ToSampleProvider();
        }
        else if (head.SequenceEqual("RIFF"u8))
        {
            var wav = new WaveFileReader(_path);
            _file = wav;
            _stream = wav;
            _provider = wav.ToSampleProvider();
        }
        else
        {
            var audio = new AudioFileReader(_path);
            _file = audio;
            _stream = audio;
            _provider = audio;
        }
        if (_provider.WaveFormat.SampleRate != HrtfSet.SampleRate)
            _provider = new WdlResamplingSampleProvider(_provider, HrtfSet.SampleRate);
    }

    private void Rewind()
    {
        if (_stream is { CanSeek: true } s && _provider is not WdlResamplingSampleProvider)
        {
            s.Position = 0;
            return;
        }
        _file?.Dispose();
        Open();
    }

    /// <summary>Reads the next <paramref name="frames"/> frames of every channel, interleaved.</summary>
    public void Read(float[] interleaved, int frames)
    {
        var ch = Channels;
        Array.Clear(interleaved, 0, frames * ch);
        var done = 0;
        while (done < frames)
        {
            var now = _position + done;
            if (now < _start)
            {
                done += (int)Math.Min(frames - done, _start - now);
                continue;
            }
            if (now >= _end || _ended) break;
            var want = (int)Math.Min(frames - done, _end - now);
            var got = _provider!.Read(interleaved, done * ch, want * ch) / ch;
            if (got <= 0)
            {
                if (!_loop) { _ended = true; break; }
                Rewind();
                got = _provider!.Read(interleaved, done * ch, want * ch) / ch;
                if (got <= 0) { _ended = true; break; }
            }
            done += got;
        }
        _position += frames;
    }

    /// <summary>Reads the next frames mixed down to one channel.</summary>
    public void ReadMono(float[] mono, int frames)
    {
        if (Channels == 1)
        {
            Read(mono, frames);
            return;
        }
        if (_scratch.Length < frames * Channels) _scratch = new float[frames * Channels];
        Read(_scratch, frames);
        var scale = 1f / Channels;
        for (var i = 0; i < frames; i++)
        {
            float s = 0;
            for (var c = 0; c < Channels; c++) s += _scratch[i * Channels + c];
            mono[i] = s * scale;
        }
    }

    public void Dispose() => _file?.Dispose();
}
