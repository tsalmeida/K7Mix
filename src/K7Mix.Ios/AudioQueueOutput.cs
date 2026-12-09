using System.Runtime.InteropServices;
using AudioToolbox;
using K7Mix.Core;
using NAudio.Wave;

namespace K7Mix.Ios;

/// <summary>
/// The phone's sound output: an audio queue of three 100 ms buffers, each refilled from
/// the player the moment the device finishes with it. The player does the timing, so
/// a loop's repeat and a gapless boundary are already placed on the exact sample.
/// </summary>
public sealed unsafe class AudioQueueOutput : IAudioOutput
{
    private const int BufferCount = 3;
    private const int FramesPerBuffer = 4410;

    private readonly object _gate = new();
    private readonly float[] _scratch = new float[FramesPerBuffer * 2];
    private ISampleProvider? _source;
    private OutputAudioQueue? _queue;
    private volatile bool _running;

    public void Init(ISampleProvider source) => _source = source;

    public void Play()
    {
        lock (_gate)
        {
            if (_queue is null) Start();
            else _queue.Start();
            _running = true;
        }
    }

    public void Pause()
    {
        lock (_gate) _queue?.Pause();
    }

    public void Stop()
    {
        OutputAudioQueue? queue;
        lock (_gate)
        {
            _running = false;
            queue = _queue;
            _queue = null;
        }
        Retire(queue);
    }

    public void Dispose() => Stop();

    private void Start()
    {
        var format = new AudioStreamBasicDescription
        {
            SampleRate = 44100,
            Format = AudioFormatType.LinearPCM,
            FormatFlags = AudioFormatFlags.IsFloat | AudioFormatFlags.IsPacked,
            BytesPerPacket = 8,
            FramesPerPacket = 1,
            BytesPerFrame = 8,
            ChannelsPerFrame = 2,
            BitsPerChannel = 32,
        };
        var queue = new OutputAudioQueue(format);
        queue.BufferCompleted += OnBufferCompleted;
        _running = true;
        for (var i = 0; i < BufferCount; i++)
        {
            queue.AllocateBuffer(_scratch.Length * sizeof(float), out AudioQueueBuffer* buffer);
            Fill(queue, buffer);
        }
        _queue = queue;
        queue.Start();
    }

    private void OnBufferCompleted(object? sender, BufferCompletedEventArgs e)
    {
        if (!_running || sender is not OutputAudioQueue queue || !ReferenceEquals(queue, _queue)) return;
        Fill(queue, e.UnsafeBuffer);
    }

    private void Fill(OutputAudioQueue queue, AudioQueueBuffer* buffer)
    {
        var read = _source?.Read(_scratch, 0, _scratch.Length) ?? 0;
        if (read < _scratch.Length) Array.Clear(_scratch, read, _scratch.Length - read);
        Marshal.Copy(_scratch, 0, buffer->AudioData, _scratch.Length);
        buffer->AudioDataByteSize = (uint)(_scratch.Length * sizeof(float));
        queue.EnqueueBuffer(buffer, null);
    }

    /// <summary>Stopping waits on the queue's own thread, which may be waiting on the player: do it elsewhere.</summary>
    private static void Retire(OutputAudioQueue? queue)
    {
        if (queue is null) return;
        Task.Run(() =>
        {
            try { queue.Stop(true); } catch { /* already stopped */ }
            try { queue.Dispose(); } catch { /* ignore */ }
        });
    }
}
