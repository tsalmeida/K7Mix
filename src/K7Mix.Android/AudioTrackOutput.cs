using Android.Media;
using K7Mix.Core;
using NAudio.Wave;

namespace K7Mix.Droid;

/// <summary>
/// The phone's sound output: one AudioTrack stream that is never stopped between tracks.
/// A thread of its own pulls from the player and writes; the player does the timing, so a
/// loop's repeat and a gapless boundary are already placed on the exact sample.
/// </summary>
public sealed class AudioTrackOutput : IAudioOutput
{
    private const int Rate = 44100;
    private const int ChunkFrames = 2205; // 50 ms

    private readonly object _gate = new();
    private readonly ManualResetEventSlim _go = new(false);
    private ISampleProvider? _source;
    private AudioTrack? _track;
    private Thread? _thread;
    private volatile bool _running;

    /// <summary>How often the device ran dry. Anything but 0 would have been heard.</summary>
    public int Underruns => _track?.UnderrunCount ?? 0;

    public void Init(ISampleProvider source) => _source = source;

    public void Play()
    {
        lock (_gate)
        {
            if (_track is null) Start();
            _track!.Play();
            _go.Set();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            _go.Reset();
            _track?.Pause(); // what is buffered stays, and Play goes on from it
        }
    }

    public void Stop()
    {
        AudioTrack? track;
        Thread? thread;
        lock (_gate)
        {
            _running = false;
            (track, _track) = (_track, null);
            (thread, _thread) = (_thread, null);
            _go.Set();
        }
        if (track is null) return;
        try { track.Pause(); track.Flush(); } catch { /* already gone */ }
        // The thread may be waiting on the player, whose lock the caller holds: let it end by itself.
        Task.Run(() =>
        {
            thread?.Join(2000);
            try { track.Release(); } catch { /* already gone */ }
            track.Dispose();
        });
    }

    public void Dispose() => Stop();

    private void Start()
    {
        var least = AudioTrack.GetMinBufferSize(Rate, ChannelOut.Stereo, Encoding.PcmFloat);
        _track = new AudioTrack.Builder()
            .SetAudioAttributes(new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!)
            .SetAudioFormat(new AudioFormat.Builder()
                .SetSampleRate(Rate)!.SetEncoding(Encoding.PcmFloat)!.SetChannelMask(ChannelOut.Stereo)!.Build()!)
            .SetTransferMode(AudioTrackMode.Stream)
            // Half a second: a collection or a busy phone is absorbed instead of heard.
            .SetBufferSizeInBytes(Math.Max(least, Rate / 2 * 2 * sizeof(float)))
            .Build();
        _running = true;
        var track = _track;
        _thread = new Thread(() => Pump(track)) { IsBackground = true, Name = "K7 Mix audio" };
        _thread.Start();
    }

    private void Pump(AudioTrack track)
    {
        Android.OS.Process.SetThreadPriority(Android.OS.ThreadPriority.Audio);
        var chunk = new float[ChunkFrames * 2];
        while (_running)
        {
            _go.Wait();
            if (!_running) return;
            var read = _source?.Read(chunk, 0, chunk.Length) ?? 0;
            if (read < chunk.Length) Array.Clear(chunk, read, chunk.Length - read);
            var sent = 0;
            while (sent < chunk.Length && _running)
            {
                int n;
                try { n = track.Write(chunk, sent, chunk.Length - sent, WriteMode.Blocking); }
                catch { return; }
                if (n < 0) return;
                sent += n;
                if (n == 0) { _go.Wait(); Thread.Sleep(5); } // paused with a full buffer: keep the rest
            }
        }
    }
}
