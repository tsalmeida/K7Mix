using NAudio.Wave;

namespace K7Mix.Core;

/// <summary>
/// Where a mix's samples go. The player pulls floats from the source on the
/// device's schedule, so a platform only has to provide this one surface.
/// </summary>
public interface IAudioOutput : IDisposable
{
    void Init(ISampleProvider source);
    void Play();
    void Pause();
    void Stop();
}

/// <summary>The Windows sound device: three buffers over 300 ms.</summary>
public sealed class WaveOutAudioOutput : IAudioOutput
{
    private readonly WaveOutEvent _output = new() { DesiredLatency = 300, NumberOfBuffers = 3 };

    public void Init(ISampleProvider source) => _output.Init(source.ToWaveProvider16());
    public void Play() => _output.Play();
    public void Pause() => _output.Pause();
    public void Stop() => _output.Stop();
    public void Dispose() => _output.Dispose();
}
