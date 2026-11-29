using System.Text;

namespace K7Mix.Core;

/// <summary>
/// Renders a Standard MIDI File to a WAV with the <see cref="KacPiano"/> synth,
/// for a MIDI source packed as audio rather than kept as MIDI. It is the same
/// piano either way, so a piece sounds alike whichever way a tape carries it.
/// </summary>
public static class MidiRenderer
{
    public const int SampleRate = PlaybackProfile.SampleRate;
    public const int Channels = PlaybackProfile.Channels;

    public static MidiRenderReport RenderToWav(string midiPath, string wavPath)
    {
        var song = KacPiano.Load(midiPath);
        var mono = KacPiano.RenderMono(song);
        var pcm = new short[mono.Length * Channels];
        for (var i = 0; i < mono.Length; i++)
        {
            var s = (short)(mono[i] * 32767.0);
            pcm[i * 2] = s;
            pcm[i * 2 + 1] = s;
        }
        WriteWav(wavPath, pcm);
        var report = new MidiRenderReport();
        report.Unsupported.AddRange(song.Ignored);
        return report;
    }

    public static TimeSpan Duration(string midiPath) => KacPiano.Duration(midiPath);

    internal static void WriteWav(string path, short[] pcm)
    {
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        var dataBytes = pcm.Length * 2;
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataBytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)Channels);
        writer.Write(SampleRate);
        writer.Write(SampleRate * Channels * 2);
        writer.Write((short)(Channels * 2));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataBytes);
        foreach (var s in pcm) writer.Write(s);
    }

    public sealed class MidiRenderReport
    {
        /// <summary>What the file asked for that the piano played as piano, or left out.</summary>
        public List<string> Unsupported { get; } = [];
    }
}
