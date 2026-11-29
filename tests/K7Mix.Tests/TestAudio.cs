using System.Text;
using K7Mix.Core;

namespace K7Mix.Tests;

internal static class TestAudio
{
    public static string SineWav(string directory, string fileName, double seconds, double hz = 440)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        var frames = (int)(PlaybackProfile.SampleRate * seconds);
        var pcm = new short[frames * PlaybackProfile.Channels];
        for (var i = 0; i < frames; i++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * hz * i / PlaybackProfile.SampleRate) * 8000);
            pcm[i * 2] = sample;
            pcm[i * 2 + 1] = sample;
        }
        MidiRenderer.WriteWav(path, pcm);
        return path;
    }

    public static string TinyMidi(string directory, string fileName)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        // SMF type 0, one track, note 60 for a quarter at 120 bpm, then end.
        var track = new List<byte>();
        void Delta(int value)
        {
            var bytes = new Stack<byte>();
            bytes.Push((byte)(value & 0x7F));
            value >>= 7;
            while (value > 0)
            {
                bytes.Push((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }
            track.AddRange(bytes);
        }
        Delta(0); track.AddRange([0x90, 60, 80]);
        Delta(96); track.AddRange([0x80, 60, 0]);
        Delta(0); track.AddRange([0xFF, 0x2F, 0x00]);
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("MThd"));
        writer.Write(ToBe32(6));
        writer.Write(ToBe16(0));
        writer.Write(ToBe16(1));
        writer.Write(ToBe16(96));
        writer.Write(Encoding.ASCII.GetBytes("MTrk"));
        writer.Write(ToBe32(track.Count));
        writer.Write(track.ToArray());
        return path;
    }

    /// <summary>
    /// A type 1 file that exercises the parts of the piano that can go wrong: two
    /// tracks on one timeline, a tempo change, running status, note-off as a zero
    /// velocity, a 30-note cluster (more than the 24 voices, so voices are stolen),
    /// a program change, a controller, pitch bend, and drums on channel 10.
    /// </summary>
    public static string RichMidi(string directory, string fileName)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        var tempo = new List<byte>();
        Delta(tempo, 0); tempo.AddRange([0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20]);   // 500000
        Delta(tempo, 384); tempo.AddRange([0xFF, 0x51, 0x03, 0x05, 0xB8, 0xD8]); // 375000
        Delta(tempo, 0); tempo.AddRange([0xFF, 0x2F, 0x00]);

        var notes = new List<byte>();
        Delta(notes, 0); notes.AddRange([0xC0, 40]);          // a violin: still the piano
        Delta(notes, 0); notes.AddRange([0xB0, 64, 127]);     // sustain pedal: ignored
        Delta(notes, 0); notes.AddRange([0x90, 60, 90]);
        Delta(notes, 48); notes.AddRange([64, 70]);           // running status
        Delta(notes, 48); notes.AddRange([60, 0]);            // note-off as velocity 0
        Delta(notes, 0); notes.AddRange([0xE0, 0x00, 0x50]);  // pitch bend: ignored
        Delta(notes, 0); notes.AddRange([0x99, 36, 100]);     // a kick on channel 10: silent
        Delta(notes, 48); notes.AddRange([0x89, 36, 0]);
        Delta(notes, 48);
        notes.AddRange([0x90, 40, 100]);
        for (var n = 41; n < 70; n++) { Delta(notes, 0); notes.AddRange([(byte)n, (byte)(40 + n)]); }
        Delta(notes, 96);
        notes.AddRange([0x80, 40, 0]);
        for (var n = 41; n < 70; n++) { Delta(notes, 0); notes.AddRange([(byte)n, 0]); }
        Delta(notes, 0); notes.AddRange([0x80, 64, 0]);
        Delta(notes, 0); notes.AddRange([0x90, 72, 127]);
        Delta(notes, 192); notes.AddRange([0x80, 72, 64]);
        Delta(notes, 0); notes.AddRange([0xFF, 0x2F, 0x00]);

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("MThd"));
        writer.Write(ToBe32(6));
        writer.Write(ToBe16(1));
        writer.Write(ToBe16(2));
        writer.Write(ToBe16(96));
        foreach (var track in new[] { tempo, notes })
        {
            writer.Write(Encoding.ASCII.GetBytes("MTrk"));
            writer.Write(ToBe32(track.Count));
            writer.Write(track.ToArray());
        }
        return path;
    }

    private static void Delta(List<byte> track, int value)
    {
        var bytes = new Stack<byte>();
        bytes.Push((byte)(value & 0x7F));
        value >>= 7;
        while (value > 0)
        {
            bytes.Push((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }
        track.AddRange(bytes);
    }

    public static string Fixture(params string[] parts) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "fixtures", Path.Combine(parts)));

    private static byte[] ToBe16(int value) => [(byte)(value >> 8), (byte)value];
    private static byte[] ToBe32(int value) =>
        [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
}
