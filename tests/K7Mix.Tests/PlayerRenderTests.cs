using K7Mix.Core;
using NAudio.Wave;

namespace K7Mix.Tests;

/// <summary>
/// Renders a tape with no sound device and checks the samples themselves: a
/// looping track must sound on its repeat, and a 'none' boundary must not leave a
/// single silent sample between two tracks.
/// </summary>
public class PlayerRenderTests : IDisposable
{
    private const int Rate = PlaybackProfile.SampleRate;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "k7mix-render-" + Guid.NewGuid().ToString("N"));

    public PlayerRenderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    [Fact]
    public void Looping_track_plays_its_repeat_then_hands_over_without_a_gap()
    {
        // 0.1 s of a constant level is long enough to cross many 512-frame chunks
        // and short enough that the device buffer of a real run would span it.
        var a = Constant("a.wav", 0.5f, 4410);
        var b = Constant("b.wav", -0.25f, 4410);
        var mix = new MixDocument { Title = "Test" };
        mix.Tracks.Add(new MixTrack { Title = "A", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = a, Loop = true });
        mix.Tracks.Add(new MixTrack { Title = "B", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = b });

        using var player = new MixPlayer(mix);
        player.StartOffline();
        // Odd buffer size, so boundaries fall inside buffers, not on their edges.
        var left = new List<float>();
        var buffer = new float[2 * 1234];
        while (left.Count < 4410 * 3)
        {
            player.RenderOffline(buffer);
            for (var i = 0; i < buffer.Length; i += 2) left.Add(buffer[i]);
        }

        for (var i = 0; i < 4410 * 2; i++)
            Assert.True(Math.Abs(left[i] - 0.5f) < 1e-3, $"Sample {i} of the loop is {left[i]}, not the looping track.");
        for (var i = 4410 * 2; i < 4410 * 3; i++)
            Assert.True(Math.Abs(left[i] + 0.25f) < 1e-3, $"Sample {i} after the loop is {left[i]}, not the next track.");
    }

    [Fact]
    public void Looping_the_track_from_the_player_repeats_it_on_the_exact_sample()
    {
        var a = Constant("a.wav", 0.5f, 4410);
        var b = Constant("b.wav", -0.25f, 4410);
        var mix = new MixDocument { Title = "Test" };
        mix.Tracks.Add(new MixTrack { Title = "A", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = a });
        mix.Tracks.Add(new MixTrack { Title = "B", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = b });

        using var player = new MixPlayer(mix) { Repeat = RepeatMode.Track };
        player.StartOffline();
        var left = new List<float>();
        var buffer = new float[2 * 1001];
        while (left.Count < 4410 * 5)
        {
            player.RenderOffline(buffer);
            for (var i = 0; i < buffer.Length; i += 2) left.Add(buffer[i]);
        }

        for (var i = 0; i < 4410 * 5; i++)
            Assert.True(Math.Abs(left[i] - 0.5f) < 1e-3, $"Sample {i} is {left[i]}: the track did not repeat cleanly.");
    }

    [Fact]
    public void A_skip_between_tracks_without_a_transition_is_heard_as_a_crossfade()
    {
        var mix = new MixDocument { Title = "Test" };
        mix.Tracks.Add(new MixTrack { Title = "A", Duration = TimeSpan.FromSeconds(12), OriginalSourcePath = Constant("a.wav", 0.5f, 12 * Rate) });
        mix.Tracks.Add(new MixTrack { Title = "B", Duration = TimeSpan.FromSeconds(12), OriginalSourcePath = Constant("b.wav", -0.25f, 12 * Rate) });
        foreach (var next in new[] { true, false })
        {
            using var player = new MixPlayer(mix);
            player.StartOffline();
            var buffer = new float[2 * 1234];
            for (var i = 0; i < 20; i++) player.RenderOffline(buffer);
            var last = buffer[^2];
            Assert.Equal(0.5f, last, 3);
            Assert.True(next ? player.Next() : player.Previous());

            // The level slides from one track to the other over four seconds: a cut would be one step of 0.75.
            var heard = 0;
            while (heard < 5 * Rate)
            {
                player.RenderOffline(buffer);
                for (var i = 0; i < buffer.Length; i += 2, heard++)
                {
                    Assert.True(Math.Abs(buffer[i] - last) < 0.01, $"Sample {heard} after the skip jumps from {last} to {buffer[i]}.");
                    last = buffer[i];
                    if (heard == 2 * Rate) Assert.InRange(last, 0.1f, 0.15f);
                }
            }
            Assert.Equal(-0.25f, last, 3);
        }
    }

    [Fact]
    public void An_ogg_that_opens_on_an_attack_starts_on_its_first_sample_every_time()
    {
        // NVorbis seeks to 0 in this file and lands 704 samples in.
        var path = TestAudio.Fixture("audio", "opens-on-an-attack.ogg");
        float[] once;
        using (var reader = new NVorbis.VorbisReader(path))
        {
            once = new float[reader.TotalSamples * 2];
            for (int n = 0, read; n < once.Length && (read = reader.ReadSamples(once, n, once.Length - n)) > 0; n += read) { }
        }
        var frames = once.Length / 2;
        var mix = new MixDocument { Title = "Test" };
        foreach (var title in new[] { "A", "B" })
            mix.Tracks.Add(new MixTrack { Title = title, Duration = TimeSpan.FromSeconds(frames / (double)Rate), OriginalSourcePath = path, Loop = true });

        using var player = new MixPlayer(mix);
        player.StartOffline();
        var left = new List<float>();
        var buffer = new float[2 * 1234];
        while (left.Count < frames * 4)
        {
            player.TickOffline(); // prepares the next track, which decodes a little of it and goes back
            player.RenderOffline(buffer);
            for (var i = 0; i < buffer.Length; i += 2) left.Add(buffer[i]);
        }

        for (var i = 0; i < frames * 4; i++)
            Assert.True(Math.Abs(left[i] - once[i % frames * 2]) < 1e-4, $"Sample {i % frames} of pass {i / frames + 1} is not the file's.");
    }

    [Fact]
    public void Tape_comes_back_round_to_the_first_track_without_a_gap()
    {
        var a = Constant("a.wav", 0.5f, 4410);
        var b = Constant("b.wav", -0.25f, 4410);
        var mix = new MixDocument { Title = "Test" };
        mix.Tracks.Add(new MixTrack { Title = "A", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = a });
        mix.Tracks.Add(new MixTrack { Title = "B", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = b });

        using var player = new MixPlayer(mix);
        player.StartOffline();
        var left = new List<float>();
        var buffer = new float[2 * 999];
        while (left.Count < 4410 * 4)
        {
            player.RenderOffline(buffer);
            for (var i = 0; i < buffer.Length; i += 2) left.Add(buffer[i]);
        }

        for (var i = 0; i < 4410 * 4; i++)
        {
            var expected = (i / 4410) % 2 == 0 ? 0.5f : -0.25f;
            Assert.True(Math.Abs(left[i] - expected) < 1e-3, $"Sample {i} is {left[i]}, expected {expected}.");
        }
    }

    [Fact]
    public void Decks_prepared_ahead_of_the_boundary_play_the_same_samples()
    {
        var a = Constant("a.wav", 0.5f, 4410);
        var b = Constant("b.wav", -0.25f, 4410);
        var c = Constant("c.wav", 0.125f, 4410);
        var mix = new MixDocument { Title = "Test" };
        mix.Tracks.Add(new MixTrack { Title = "A", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = a, Loop = true });
        mix.Tracks.Add(new MixTrack { Title = "B", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = b });
        mix.Tracks.Add(new MixTrack { Title = "C", Duration = TimeSpan.FromSeconds(0.1), OriginalSourcePath = c });

        using var player = new MixPlayer(mix);
        player.StartOffline();
        var left = new List<float>();
        var buffer = new float[2 * 777];
        // Two full laps of the tape, with the timer's work between every buffer.
        while (left.Count < 4410 * 8)
        {
            player.TickOffline();
            player.RenderOffline(buffer);
            for (var i = 0; i < buffer.Length; i += 2) left.Add(buffer[i]);
        }

        float[] lap = [0.5f, 0.5f, -0.25f, 0.125f];
        for (var i = 0; i < 4410 * 8; i++)
        {
            var expected = lap[(i / 4410) % 4];
            Assert.True(Math.Abs(left[i] - expected) < 1e-3, $"Sample {i} is {left[i]}, expected {expected}.");
        }
    }

    [Fact]
    public void Boundary_time_counts_down_to_the_loop_and_the_transition()
    {
        var mix = new MixDocument { Title = "Test" };
        mix.Tracks.Add(new MixTrack { Title = "A", Duration = TimeSpan.FromSeconds(10), Loop = true });
        mix.Tracks.Add(new MixTrack
        {
            Title = "B",
            Duration = TimeSpan.FromSeconds(10),
            TransitionIn = new TrackTransition(TransitionKind.Crossfade, TimeSpan.FromSeconds(2)),
        });
        var t = new MixTransport(mix);
        t.PlayPause();
        Assert.Equal(TimeSpan.FromSeconds(10), t.UntilNextBoundary);
        t.Advance(TimeSpan.FromSeconds(10));
        Assert.True(t.OnLoopRepeat);
        Assert.Equal(TimeSpan.FromSeconds(8), t.UntilNextBoundary);
        t.Advance(TimeSpan.FromSeconds(8));
        Assert.True(t.IsTransitioning);
        Assert.True(t.IncomingSounds);
        Assert.Equal(TimeSpan.FromSeconds(2), t.UntilNextBoundary);
    }

    private string Constant(string name, float level, int frames)
    {
        var path = Path.Combine(_dir, name);
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2));
        var samples = Enumerable.Repeat(level, frames * 2).ToArray();
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }
}
