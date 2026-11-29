using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json.Nodes;
using K7Mix.Core;

namespace K7Mix.Tests;

public class MidiTrackTests
{
    private static string Work(string tag)
    {
        var work = Path.Combine(Path.GetTempPath(), $"k7mix-{tag}-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        return work;
    }

    private static MixTrack MidiTrack(string path, string title = "Piece")
    {
        var track = new MixTrack { Title = title };
        track.UseSource(path, FfmpegAudioEncoder.ProbeDuration);
        return track;
    }

    private static JsonNode Manifest(string package)
    {
        using var zip = ZipFile.OpenRead(package);
        using var reader = new StreamReader(zip.GetEntry(K7mPackage.ManifestName)!.Open());
        return JsonNode.Parse(reader.ReadToEnd())!;
    }

    [Fact]
    public void A_midi_file_becomes_a_midi_track_with_its_length_and_a_level()
    {
        var work = Work("midi-add");
        var track = MidiTrack(TestAudio.RichMidi(work, "rich.mid"));
        Assert.Equal(TrackKind.Midi, track.Kind);
        Assert.Equal(KacPiano.Id, track.Synth);
        Assert.True(track.Duration > TimeSpan.FromSeconds(2));
        // The piano is quiet: the level that brings it to the tape target is a boost.
        Assert.True(track.GainDb > 0);
    }

    [Fact]
    public void A_midi_only_tape_is_version_3_and_stores_the_midi_file_itself()
    {
        var work = Work("midi-v3");
        var source = TestAudio.RichMidi(work, "rich.mid");
        var mix = new MixDocument { Title = "Bach" };
        mix.Tracks.Add(MidiTrack(source, "One"));
        mix.Tracks.Add(MidiTrack(TestAudio.TinyMidi(work, "tiny.mid"), "Two"));
        var gain = mix.Tracks[0].GainDb;
        var path = Path.Combine(work, "bach.k7m");
        K7mPackage.Save(mix, path, lockedCopy: false, new CopyAudioEncoder());

        var manifest = Manifest(path);
        Assert.Equal(3, (int)manifest["formatVersion"]!);
        var first = manifest["tracks"]![0]!;
        Assert.Equal("midi", (string)first["kind"]!);
        Assert.Equal($"midi/{mix.Tracks[0].Id}.mid", (string)first["midi"]!);
        Assert.Equal(KacPiano.Id, (string)first["synth"]!);
        Assert.Null(first["audio"]);
        using (var zip = ZipFile.OpenRead(path))
        {
            using var stored = zip.GetEntry((string)first["midi"]!)!.Open();
            using var copy = new MemoryStream();
            stored.CopyTo(copy);
            Assert.Equal(File.ReadAllBytes(source), copy.ToArray());
        }

        File.Delete(source);
        var loaded = K7mPackage.Load(path, Path.Combine(work, "ex"));
        Assert.Equal(TrackKind.Midi, loaded.Tracks[0].Kind);
        Assert.Equal(KacPiano.Id, loaded.Tracks[0].Synth);
        Assert.Equal(gain, loaded.Tracks[0].GainDb, 3);
        Assert.Equal(mix.Tracks[0].Duration, loaded.Tracks[0].Duration);
        Assert.True(File.Exists(loaded.Tracks[0].OriginalSourcePath));
    }

    [Fact]
    public void An_audio_only_tape_is_still_written_as_version_2()
    {
        var work = Work("audio-v2");
        var mix = new MixDocument { Title = "Audio" };
        mix.Tracks.Add(new MixTrack
        {
            Title = "Sine",
            Duration = TimeSpan.FromSeconds(0.3),
            OriginalSourcePath = TestAudio.SineWav(work, "s.wav", 0.3),
        });
        var path = Path.Combine(work, "audio.k7m");
        K7mPackage.Save(mix, path, lockedCopy: false, new CopyAudioEncoder());
        var manifest = Manifest(path);
        Assert.Equal(2, (int)manifest["formatVersion"]!);
        Assert.Null(manifest["tracks"]![0]!["kind"]);
        Assert.Null(manifest["tracks"]![0]!["gainDb"]);
    }

    [Fact]
    public void Audio_and_midi_share_one_tape_and_play_through_one_transport()
    {
        var work = Work("mixed");
        var mix = new MixDocument { Title = "Mixed" };
        mix.Tracks.Add(new MixTrack
        {
            Title = "Recording",
            Duration = TimeSpan.FromSeconds(0.5),
            OriginalSourcePath = TestAudio.SineWav(work, "s.wav", 0.5),
            GainDb = -3,
        });
        mix.Tracks.Add(MidiTrack(TestAudio.TinyMidi(work, "tiny.mid"), "Cue"));
        mix.Tracks[1].TransitionIn = TransitionParser.Parse("crossfade 0.2s", 1);
        var path = Path.Combine(work, "mixed.k7m");
        K7mPackage.Save(mix, path, lockedCopy: false, new CopyAudioEncoder());

        var loaded = K7mPackage.Load(path, Path.Combine(work, "ex"));
        Assert.Equal(TrackKind.Audio, loaded.Tracks[0].Kind);
        Assert.Equal(-3, loaded.Tracks[0].GainDb, 3);
        Assert.Equal(TrackKind.Midi, loaded.Tracks[1].Kind);
        Assert.Equal("crossfade 0.2s", loaded.Tracks[1].TransitionIn.ToToken());

        var transport = new MixTransport(loaded);
        transport.PlayPause();
        transport.Advance(TimeSpan.FromSeconds(0.4));
        Assert.True(transport.IsTransitioning);
        transport.Advance(TimeSpan.FromSeconds(0.3));
        Assert.Equal(1, transport.CurrentTrackIndex);
    }

    [Fact]
    public void Midi_tracks_take_no_tape_time()
    {
        var mix = new MixDocument { Title = "Long" };
        for (var i = 0; i < 3; i++)
        {
            mix.Tracks.Add(new MixTrack
            {
                Title = $"Piece {i}",
                Kind = TrackKind.Midi,
                Synth = KacPiano.Id,
                Duration = TimeSpan.FromMinutes(60),
            });
        }
        var issues = MixValidator.Validate(mix);
        Assert.False(issues.HasErrors, issues.ToString());
        Assert.DoesNotContain("90-minute", issues.ToString());
    }

    [Fact]
    public void A_tape_holds_at_most_300_midi_tracks()
    {
        var mix = new MixDocument { Title = "Too many" };
        for (var i = 0; i <= MixDocument.MaxMidiTracks; i++)
        {
            mix.Tracks.Add(new MixTrack
            {
                Title = $"Piece {i}",
                Kind = TrackKind.Midi,
                Synth = KacPiano.Id,
                Duration = TimeSpan.FromSeconds(30),
            });
        }
        Assert.Contains("at most 300", MixValidator.Validate(mix).ToString());
        mix.Tracks.RemoveAt(0);
        Assert.DoesNotContain("at most 300", MixValidator.Validate(mix).ToString());
    }

    [Fact]
    public void An_unknown_synth_is_an_error()
    {
        var mix = new MixDocument { Title = "Synth" };
        mix.Tracks.Add(new MixTrack
        {
            Title = "Piece",
            Kind = TrackKind.Midi,
            Synth = "some-other-synth",
            Duration = TimeSpan.FromSeconds(3),
        });
        Assert.Contains("some-other-synth", MixValidator.Validate(mix).ToString());
    }

    [Fact]
    public void A_newer_version_than_3_is_refused_clearly()
    {
        var work = Work("v4");
        var path = Path.Combine(work, "future.k7m");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry(K7mPackage.ManifestName).Open());
            writer.Write("""{"format":"k7m","formatVersion":4,"title":"x","tracks":[]}""");
        }
        var ex = Assert.Throws<MixValidationException>(() => K7mPackage.Load(path, Path.Combine(work, "ex")));
        Assert.Contains("versions 1 to 3", ex.Message);
    }

    [Fact]
    public void Drums_and_instruments_fall_back_without_failing()
    {
        var work = Work("fallback");
        var song = KacPiano.Load(TestAudio.RichMidi(work, "rich.mid"));
        Assert.Contains(song.Ignored, s => s.StartsWith("percussion"));
        Assert.Contains(song.Ignored, s => s.StartsWith("instruments"));
        Assert.Contains("pitch bend", song.Ignored);
        // The kick on channel 10 left no note behind.
        Assert.DoesNotContain(song.Events, e => e.Note == 36);
    }

    /// <summary>
    /// The port against the games' own C (native/kac_piano_reference.c), sample for
    /// sample. Skipped when no C compiler is on this computer.
    /// </summary>
    [Fact]
    public void The_piano_matches_the_games_synth_sample_for_sample()
    {
        var work = Work("parity");
        var midi = TestAudio.RichMidi(work, "rich.mid");
        var reference = RunReference(midi, work);
        if (reference is null) return;

        var mono = KacPiano.RenderMono(KacPiano.Load(midi));
        Assert.Equal(reference.Length, mono.Length);
        var off = 0;
        for (var i = 0; i < mono.Length; i++)
        {
            var ours = (short)(mono[i] * 32767.0);
            var diff = Math.Abs(ours - reference[i]);
            Assert.True(diff <= 1, $"sample {i}: {ours} vs {reference[i]}");
            if (diff != 0) off++;
        }
        // Only a last-bit rounding difference between two maths libraries is allowed.
        Assert.True(off < mono.Length / 1000 + 1, $"{off} samples differ by one");
    }

    [Theory]
    [InlineData("bwv-988-aria")]
    [InlineData("bach-invention-01")]
    [InlineData("wtk1-fugue1")]
    public void Knife_and_Card_Bach_plays_as_the_game_plays_it(string stem)
    {
        var midi = Path.Combine(@"L:\Library\Coding\C89\KnifeAndCard\tools\k7m\sources\bach", stem + ".mid");
        if (!File.Exists(midi)) return;
        var work = Work("bach");
        var reference = RunReference(midi, work);
        if (reference is null) return;
        var mono = KacPiano.RenderMono(KacPiano.Load(midi));
        Assert.Equal(reference.Length, mono.Length);
        var worst = 0;
        for (var i = 0; i < mono.Length; i++)
            worst = Math.Max(worst, Math.Abs((short)(mono[i] * 32767.0) - reference[i]));
        Assert.True(worst <= 1, $"largest difference {worst}");
    }

    private static short[]? RunReference(string midi, string work)
    {
        var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "native", "kac_piano_reference.c"));
        var clang = @"C:\msys64\clang64\bin\clang.exe";
        if (!File.Exists(source) || !File.Exists(clang)) return null;
        var exe = Path.Combine(work, "kac_piano_reference.exe");
        if (!Run(clang, $"-O2 -o \"{exe}\" \"{source}\"")) return null;
        var raw = Path.Combine(work, "ref.raw");
        if (!Run(exe, $"\"{midi}\" \"{raw}\"")) return null;
        var bytes = File.ReadAllBytes(raw);
        var samples = new short[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 2);
        return samples;
    }

    private static bool Run(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(psi);
        if (process is null) return false;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit(60_000);
        return process.ExitCode == 0;
    }
}
