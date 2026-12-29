using K7Mix.Core;
using NAudio.Wave;

namespace K7Mix.Tests;

/// <summary>A tape's intro and outro are outside its loop: see documents/formats/looping.md.</summary>
public class IntroOutroTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "k7mix-parts-" + Guid.NewGuid().ToString("N"));

    public IntroOutroTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    [Theory]
    [InlineData(RepeatMode.Tape, "I A B C A B C A B C")]
    [InlineData(RepeatMode.Off, "I A B C O")]
    [InlineData(RepeatMode.Track, "I A A A")]
    public void The_intro_is_played_once_and_the_outro_only_without_the_loop(RepeatMode repeat, string expected)
    {
        var t = new MixTransport(Tape("IABCO")) { Repeat = repeat };
        t.PlayPause();
        var heard = new List<string>();
        for (var i = 0; i < expected.Split(' ').Length && t.State != TransportState.Stopped; i++)
        {
            heard.Add(t.CurrentTrack!.Title);
            t.Advance(TimeSpan.FromSeconds(10));
        }
        Assert.Equal(expected, string.Join(' ', heard));
        Assert.Equal(repeat == RepeatMode.Off, t.State == TransportState.Stopped);
    }

    [Fact]
    public void A_tape_without_parts_loops_whole()
    {
        var mix = Tape("ABC");
        Assert.Equal((0, 2), mix.LoopRange);
        foreach (var loops in new[] { true, false })
        {
            Assert.Equal([1, 2, 0], Enumerable.Range(0, 3).Select(i => mix.NextIndex(i, loops)));
            Assert.Equal([2, 0, 1], Enumerable.Range(0, 3).Select(i => mix.PreviousIndex(i, loops)));
        }
    }

    [Fact]
    public void Skipping_follows_the_loop()
    {
        var mix = Tape("IABCO");
        Assert.Equal([1, 2, 3, 1, 0], Enumerable.Range(0, 5).Select(i => mix.NextIndex(i)));
        Assert.Equal([3, 3, 1, 2, 3], Enumerable.Range(0, 5).Select(i => mix.PreviousIndex(i)));
        Assert.Equal([1, 2, 3, 4, 0], Enumerable.Range(0, 5).Select(i => mix.NextIndex(i, loops: false)));
        Assert.Equal([4, 0, 1, 2, 3], Enumerable.Range(0, 5).Select(i => mix.PreviousIndex(i, loops: false)));
    }

    [Fact]
    public void Turning_the_loop_off_on_the_last_track_goes_on_into_the_outro()
    {
        var t = new MixTransport(Tape("IAO"));
        t.PlayPause();
        t.Advance(TimeSpan.FromSeconds(10));
        t.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal("A", t.CurrentTrack!.Title);
        t.Repeat = RepeatMode.Off;
        t.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal("O", t.CurrentTrack!.Title);
        t.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(TransportState.Stopped, t.State);
    }

    [Theory]
    [InlineData(RepeatMode.Tape)]
    [InlineData(RepeatMode.Off)]
    public void No_sample_is_lost_or_silent_at_any_boundary(RepeatMode repeat)
    {
        var levels = new Dictionary<char, float> { ['I'] = 0.1f, ['A'] = 0.2f, ['B'] = 0.3f, ['O'] = 0.4f };
        var mix = Tape("IABO");
        foreach (var track in mix.Tracks)
        {
            track.Duration = TimeSpan.FromSeconds(0.1);
            track.OriginalSourcePath = Path.Combine(_dir, track.Title + ".wav");
            using var writer = new WaveFileWriter(track.OriginalSourcePath, WaveFormat.CreateIeeeFloatWaveFormat(PlaybackProfile.SampleRate, 2));
            writer.WriteSamples(Enumerable.Repeat(levels[track.Title[0]], 4410 * 2).ToArray(), 0, 4410 * 2);
        }
        var order = repeat == RepeatMode.Off ? "IABO" : "IABABAB";
        using var player = new MixPlayer(mix) { Repeat = repeat };
        player.StartOffline();
        var left = new List<float>();
        var buffer = new float[2 * 777];
        while (left.Count < 4410 * order.Length)
        {
            player.TickOffline();
            player.RenderOffline(buffer);
            for (var i = 0; i < buffer.Length; i += 2) left.Add(buffer[i]);
        }
        for (var i = 0; i < 4410 * order.Length; i++)
            Assert.True(Math.Abs(left[i] - levels[order[i / 4410]]) < 1e-3, $"Sample {i} is {left[i]}, expected track {order[i / 4410]}.");
        if (repeat == RepeatMode.Off)
            Assert.All(left.Skip(4410 * order.Length), sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void The_validator_wants_the_intro_first_the_outro_last_and_music_between()
    {
        Assert.DoesNotContain(MixValidator.Validate(Tape("IABO")).Items, i => i.Message.Contains("tro"));
        Assert.Contains(MixValidator.Validate(Tape("AIB")).Items, i => i.Severity == IssueSeverity.Error && i.Message.Contains("intro"));
        Assert.Contains(MixValidator.Validate(Tape("AOB")).Items, i => i.Severity == IssueSeverity.Error && i.Message.Contains("outro"));
        Assert.Contains(MixValidator.Validate(Tape("IO")).Items, i => i.Severity == IssueSeverity.Error && i.Message.Contains("between"));
        var twice = Tape("IA");
        twice.Tracks[0].Loop = true;
        Assert.Contains(MixValidator.Validate(twice).Items, i => i.Severity == IssueSeverity.Error && i.Message.Contains("twice"));
    }

    [Fact]
    public void The_loop_back_is_checked_against_the_last_track_of_the_loop()
    {
        var mix = Tape("IABO");
        mix.Tracks[2].Duration = TimeSpan.FromSeconds(1);
        mix.Tracks[1].TransitionIn = new TrackTransition(TransitionKind.Crossfade, TimeSpan.FromSeconds(2));
        Assert.Contains(DurationMath.ValidateTransitions(mix).Items, i => i.Message.StartsWith("The loop back") && i.Message.Contains("'B'"));
    }

    [Fact]
    public void The_csv_carries_the_part_and_an_older_list_has_none()
    {
        var issues = new MixIssueList();
        var rows = TrackCsv.Parse("filename,title,codename,license,source,loop,part\na.ogg,,,,,,intro\nb.ogg,,,,,yes\nc.ogg,,,,,,Outro\n", issues);
        Assert.Equal([TrackPart.Intro, TrackPart.Main, TrackPart.Outro], rows.Select(r => r.Part));
        Assert.Equal(rows, TrackCsv.Parse(TrackCsv.Write(rows), issues));
    }

    private static MixDocument Tape(string tracks)
    {
        var mix = new MixDocument { Title = "Test" };
        foreach (var c in tracks)
            mix.Tracks.Add(new MixTrack
            {
                Title = c.ToString(),
                Duration = TimeSpan.FromSeconds(10),
                Part = c switch { 'I' => TrackPart.Intro, 'O' => TrackPart.Outro, _ => TrackPart.Main },
            });
        return mix;
    }
}
