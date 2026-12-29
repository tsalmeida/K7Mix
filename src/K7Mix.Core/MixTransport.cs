namespace K7Mix.Core;

public enum TransportState
{
    Stopped,
    Playing,
    Paused,
}

/// <summary>What the listener asked the player to do when a track or the tape ends.</summary>
public enum RepeatMode
{
    /// <summary>The tape loops back to its first track, past any intro and outro. The default, and the only behaviour of the games.</summary>
    Tape,
    /// <summary>The track that is playing starts again, seamlessly, until the listener moves on. An intro or an outro does not repeat.</summary>
    Track,
    /// <summary>Playback stops after the last track, the outro when there is one.</summary>
    Off,
}

/// <summary>
/// Playback clock for a mix. Independent of any UI. Skip always honours the
/// configured transition and cannot be disabled. Further skip requests while a
/// transition is running are ignored, not queued. Play/Pause and Stop remain
/// available. A skip never cuts: into a track whose own transition is 'none' it
/// crossfades. After the last track the tape loops back to the first, crossing the
/// first track's own transition. An intro is played once, when the tape starts from
/// its beginning, and an outro only when the tape is not looping. Previous is the same kind of skip as Next, into
/// the previous track. There is no seeking and no direct track selection.
/// </summary>
public sealed class MixTransport
{
    private readonly MixDocument _mix;
    private TimeSpan _positionOnTrack;
    private int _index;

    /// <summary>
    /// How many times the current track has already come back to its start. Zero
    /// whenever playback arrives on a track.
    /// </summary>
    private int _repeatsPlayed;

    private bool _inTransition;
    private int _transitionFrom;
    private int _transitionTo;
    private TrackTransition _activeTransition = TrackTransition.None;
    private TimeSpan _transitionElapsed;
    private bool _automaticTransition;
    private TransportState _state = TransportState.Stopped;

    public MixTransport(MixDocument mix)
    {
        _mix = mix;
    }

    public TransportState State => _state;

    /// <summary>The listener's loop setting. Authored <see cref="MixTrack.Loop"/> repeats still apply in every mode.</summary>
    public RepeatMode Repeat { get; set; } = RepeatMode.Tape;

    /// <summary>The choices the listener has for <see cref="LoopPlays"/>, in the button's order.</summary>
    public static IReadOnlyList<int> LoopChoices { get; } = [1, 2, 3, 5, 7, 10];

    /// <summary>The choice after this one, and from the last back to the first.</summary>
    public static int NextLoopChoice(int plays) => LoopChoices.FirstOrDefault(c => c > plays, LoopChoices[0]);

    /// <summary>
    /// How many times a track marked <see cref="MixTrack.Loop"/> plays before the tape
    /// moves on: twice, unless the listener chose otherwise. It can change at any
    /// moment: a track that has already played that often moves on at its end.
    /// </summary>
    public int LoopPlays
    {
        get => _loopPlays;
        set => _loopPlays = Math.Max(1, value);
    }

    private int _loopPlays = 2;

    /// <summary>What a skip crosses into a track that has no transition of its own.</summary>
    public static readonly TrackTransition SkipCrossfade = new(TransitionKind.Crossfade, TimeSpan.FromSeconds(4));

    /// <summary>The most of a track's music that is faded out before a skip's silence.</summary>
    private static readonly TimeSpan SilenceFade = TimeSpan.FromSeconds(1);

    private int PlaysOf(MixTrack track) => track.Loop && track.Part == TrackPart.Main ? _loopPlays : 1;
    private TimeSpan SpanOf(MixTrack track) => track.Duration * PlaysOf(track);

    /// <summary>The repeats of this track already behind the playhead, as far as its span counts them.</summary>
    private int RepeatsBehind(MixTrack track) => Math.Min(_repeatsPlayed, PlaysOf(track) - 1);

    private bool IsLastTrack => _index >= _mix.Tracks.Count - 1;

    /// <summary>The track that follows this one when it ends, as the loop is set now.</summary>
    public int UpcomingTrackIndex => _mix.NextIndex(_index, Repeat != RepeatMode.Off);

    /// <summary>Whether the listener's loop of one track holds this one.</summary>
    private bool RepeatsTrack(MixTrack track) => Repeat == RepeatMode.Track && track.Part == TrackPart.Main;
    public bool IsPlaying => _state == TransportState.Playing;
    public bool IsTransitioning => _inTransition;
    public int CurrentTrackIndex => _index;
    public MixTrack? CurrentTrack => HasTracks && _index >= 0 && _index < _mix.Tracks.Count
        ? _mix.Tracks[_index]
        : null;
    public int DisplayedTrackIndex =>
        _inTransition && _activeTransition.Kind == TransitionKind.Crossfade
            ? _transitionFrom
            : _index;
    public int DisplayedSide => _mix.SideOf(DisplayedTrackIndex);
    public TimeSpan PositionOnTrack => _positionOnTrack;
    public TimeSpan MixPosition => MixPositionAt(_index, PositionInSpan);
    public bool HasTracks => _mix.Tracks.Count > 0;

    /// <summary>
    /// How long the current track occupies the tape: every pass of it when it
    /// loops, so a progress bar covers the repeats instead of snapping back.
    /// </summary>
    public TimeSpan CurrentTrackSpan => CurrentTrack is { } track ? SpanOf(track) : TimeSpan.Zero;

    /// <summary>
    /// The playhead measured against <see cref="CurrentTrackSpan"/>, so the second
    /// pass of a track that plays twice reads as the second half of the span.
    /// </summary>
    public TimeSpan PositionInSpan
    {
        get
        {
            var track = CurrentTrack;
            if (track is null) return TimeSpan.Zero;
            return track.Duration * RepeatsBehind(track) + _positionOnTrack;
        }
    }

    /// <summary>Where along the progress bar each repeat begins. Empty when the track plays once.</summary>
    public IReadOnlyList<double> LoopMarkers => CurrentTrack is { } track
        ? [.. Enumerable.Range(1, PlaysOf(track) - 1).Select(i => i / (double)PlaysOf(track))]
        : [];

    /// <summary>How many times the current track plays.</summary>
    public int CurrentPlays => CurrentTrack is { } track ? PlaysOf(track) : 1;

    /// <summary>Which of those it is on, from 1.</summary>
    public int CurrentPlay => CurrentTrack is { } track ? RepeatsBehind(track) + 1 : 1;

    /// <summary>Whether the current track is playing a repeat.</summary>
    public bool OnLoopRepeat => CurrentPlay > 1;

    public void PlayPause()
    {
        if (!HasTracks) return;
        if (_state == TransportState.Playing)
        {
            _state = TransportState.Paused;
            return;
        }

        if (_state == TransportState.Stopped)
        {
            _index = 0;
            _positionOnTrack = TimeSpan.Zero;
            _inTransition = false;
            _repeatsPlayed = 0;
        }
        _state = TransportState.Playing;
    }

    public void Stop()
    {
        _state = TransportState.Stopped;
        _inTransition = false;
        _automaticTransition = false;
        _repeatsPlayed = 0;
        if (HasTracks)
        {
            _index = 0;
            _positionOnTrack = TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Next / skip. Honours the transition belonging to the track being moved into,
    /// or crossfades when that is 'none'. Ignored while a transition is already
    /// running. On the last track it wraps to the first, which is the same boundary
    /// the tape takes on its own at the end.
    /// </summary>
    public bool Next()
    {
        if (_state == TransportState.Stopped || !HasTracks) return false;
        if (_inTransition) return false;
        Skip(UpcomingTrackIndex);
        return true;
    }

    /// <summary>
    /// Previous. The transition belonging to the track being moved into, or a
    /// crossfade when that is 'none', and ignored while a transition is already running.
    /// From the first track it wraps to the last. It does not seek inside the
    /// current track: a skip always crosses a boundary.
    /// </summary>
    public bool Previous()
    {
        if (_state == TransportState.Stopped || !HasTracks) return false;
        if (_inTransition) return false;
        Skip(_mix.PreviousIndex(_index, Repeat != RepeatMode.Off));
        return true;
    }

    /// <summary>
    /// A move someone asked for in the middle of a track. A boundary marked 'none' is
    /// gapless when the tape reaches it by itself, because one track's end meets the
    /// next one's start; in the middle of the music the same boundary would be a cut.
    /// </summary>
    private void Skip(int to)
    {
        var track = _mix.Tracks[to];
        var transition = track.TransitionIn;
        if (transition.IsInstant)
        {
            // Never so long that a short track is over before it has arrived.
            var half = track.Duration / 2;
            transition = half < SkipCrossfade.Duration ? SkipCrossfade with { Duration = half } : SkipCrossfade;
        }
        BeginTransition(_index, to, transition, automatic: false);
    }

    /// <summary>
    /// Game-driven request for a nonempty unique codename. Same rule as Skip:
    /// never an instantaneous jump, never queued while a transition is running.
    /// </summary>
    public bool RequestCodename(string codename)
    {
        if (_state == TransportState.Stopped || !HasTracks) return false;
        if (_inTransition) return false;
        var target = _mix.Tracks.FindIndex(t =>
            string.Equals(t.Codename, codename, StringComparison.OrdinalIgnoreCase));
        if (target < 0 || target == _index) return false;
        // The requested track's own transition brings playback in, wherever the
        // request came from; the skip is not instantaneous.
        Skip(target);
        return true;
    }

    public void Advance(TimeSpan delta)
    {
        if (_state != TransportState.Playing || !HasTracks || delta <= TimeSpan.Zero) return;

        // Iterative, not recursive. A codename request may target a track behind the
        // playhead (see skip-behavior.md), so _index is not monotonic and the old
        // Advance/AdvanceTransition mutual recursion had no bound on its depth. The
        // tape also loops rather than ending, so nothing stops the walk on its own:
        // the step guard counts boundaries crossed, which holds in either direction
        // and caps a delta long enough to wrap the whole tape.
        var steps = 0;
        var limit = (_mix.Tracks.Count + 2) * 4;
        while (delta > TimeSpan.Zero && _state == TransportState.Playing && steps++ < limit)
            delta = AdvanceStep(delta);
    }

    /// <summary>
    /// Consumes as much of <paramref name="delta"/> as fits before the next boundary
    /// and returns the unconsumed remainder.
    /// </summary>
    private TimeSpan AdvanceStep(TimeSpan delta)
    {
        if (_inTransition)
        {
            var remainingInTransition = _activeTransition.Duration - _transitionElapsed;
            if (delta >= remainingInTransition)
            {
                var leftover = delta - Max(remainingInTransition, TimeSpan.Zero);
                CompleteTransition();
                return leftover;
            }
            _transitionElapsed += delta;
            if (_activeTransition.Kind == TransitionKind.Crossfade)
                _positionOnTrack = Min(_positionOnTrack + delta, Max(_mix.Tracks[_transitionFrom].Duration, _positionOnTrack));
            return TimeSpan.Zero;
        }

        var track = _mix.Tracks[_index];
        // A finished crossfade leaves the playhead at the transition duration, which
        // can sit past a short incoming track. Clamping keeps the leftover from
        // growing larger than the delta that came in.
        var remaining = Max(track.Duration - _positionOnTrack, TimeSpan.Zero);

        // The listener's own loop of one track: the same seamless return to zero as an
        // authored repeat, with no end to it.
        if (RepeatsTrack(track))
        {
            if (delta < remaining)
            {
                _positionOnTrack += delta;
                return TimeSpan.Zero;
            }
            _repeatsPlayed = RepeatsBehind(track) + 1;
            _positionOnTrack = TimeSpan.Zero;
            return delta - remaining;
        }

        // A looping track takes its repeats before any boundary is considered. A
        // repeat is seamless, so there is no transition to start early and nothing
        // to hand over to: the playhead simply returns to zero.
        if (_repeatsPlayed < PlaysOf(track) - 1)
        {
            if (delta < remaining)
            {
                _positionOnTrack += delta;
                return TimeSpan.Zero;
            }
            _repeatsPlayed++;
            _positionOnTrack = TimeSpan.Zero;
            return delta - remaining;
        }

        // With the loop off, the last track is the end of the tape: no transition is
        // started for the loop back, and playback stops where the track ends.
        if (Repeat == RepeatMode.Off && IsLastTrack)
        {
            if (delta < remaining)
            {
                _positionOnTrack += delta;
                return TimeSpan.Zero;
            }
            Stop();
            return TimeSpan.Zero;
        }

        // The boundary leaving this track is owned by whichever track comes next,
        // and on the loop's last track that is its first one: the tape loops.
        var to = UpcomingTrackIndex;
        var transition = _mix.Tracks[to].TransitionIn;
        var autoAt = AutomaticStartOffset(track, transition);
        var untilAuto = autoAt - _positionOnTrack;

        if (untilAuto <= delta && untilAuto >= TimeSpan.Zero)
        {
            _positionOnTrack = autoAt;
            var leftover = delta - untilAuto;
            BeginTransition(_index, to, transition, automatic: true);
            return leftover;
        }

        if (delta >= remaining)
        {
            var leftover = delta - remaining;
            BeginTransition(_index, to, transition, automatic: true);
            return leftover;
        }

        _positionOnTrack += delta;
        return TimeSpan.Zero;
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    public double OutgoingGain()
    {
        if (!_inTransition) return 1;
        var t = Progress();
        return _activeTransition.Kind switch
        {
            TransitionKind.Crossfade => 1 - t,
            TransitionKind.FadeOut => 1 - t,
            // At the end of a track there is nothing left to fade.
            TransitionKind.Silence => _automaticTransition ? 0
                : Math.Max(0, 1 - _transitionElapsed / Min(SilenceFade, _activeTransition.Duration)),
            _ => 0,
        };
    }

    public double IncomingGain()
    {
        if (!_inTransition) return 0;
        var t = Progress();
        return _activeTransition.Kind switch
        {
            TransitionKind.Crossfade => t,
            TransitionKind.FadeOut => 0,
            TransitionKind.Silence => 0,
            _ => 1,
        };
    }

    public int? IncomingTrackIndex => _inTransition ? _transitionTo : null;

    /// <summary>
    /// Whether the incoming track is already sounding: only during a crossfade. A
    /// fade-out or silence starts the incoming track from zero once it completes.
    /// </summary>
    public bool IncomingSounds => _inTransition && _activeTransition.Kind == TransitionKind.Crossfade;

    /// <summary>
    /// Time until the playhead next crosses something the audio must act on: the
    /// end of a transition, the repeat of a looping track, the automatic start of
    /// the next transition, or the end of the track. A player renders up to this
    /// point, advances, and then re-arms its decks, so every boundary lands on the
    /// exact sample instead of on the next tick of a clock.
    /// </summary>
    public TimeSpan UntilNextBoundary
    {
        get
        {
            if (_state != TransportState.Playing || !HasTracks) return TimeSpan.MaxValue;
            if (_inTransition)
                return Max(_activeTransition.Duration - _transitionElapsed, TimeSpan.Zero);
            var track = _mix.Tracks[_index];
            var remaining = Max(track.Duration - _positionOnTrack, TimeSpan.Zero);
            if (_repeatsPlayed < PlaysOf(track) - 1) return remaining;
            if (RepeatsTrack(track)) return remaining;
            if (Repeat == RepeatMode.Off && IsLastTrack) return remaining;
            var to = UpcomingTrackIndex;
            var untilAuto = AutomaticStartOffset(track, _mix.Tracks[to].TransitionIn) - _positionOnTrack;
            return untilAuto >= TimeSpan.Zero && untilAuto < remaining ? untilAuto : remaining;
        }
    }

    private void BeginTransition(int from, int to, TrackTransition transition, bool automatic)
    {
        _transitionFrom = from;
        _transitionTo = to;
        _activeTransition = transition;
        _transitionElapsed = TimeSpan.Zero;
        _automaticTransition = automatic;
        if (transition.IsInstant)
        {
            CompleteTransition();
            return;
        }
        _inTransition = true;
        if (automatic && transition.Kind == TransitionKind.Silence)
            _positionOnTrack = _mix.Tracks[from].Duration;
    }

    private void CompleteTransition()
    {
        _inTransition = false;
        _index = _transitionTo;
        // Playback has arrived on a track, so its repeats, if it has any, are still
        // ahead. This is also what lets a looping track be entered twice in a row
        // without the second visit being treated as the repeat of the first.
        _repeatsPlayed = 0;
        _positionOnTrack = _activeTransition.Kind == TransitionKind.Crossfade
            ? _activeTransition.Duration
            : TimeSpan.Zero;
        if (_index >= _mix.Tracks.Count)
            Stop();
    }

    private double Progress()
    {
        if (_activeTransition.Duration <= TimeSpan.Zero) return 1;
        var t = _transitionElapsed.TotalSeconds / _activeTransition.Duration.TotalSeconds;
        if (t < 0) return 0;
        if (t > 1) return 1;
        return t;
    }

    private static TimeSpan AutomaticStartOffset(MixTrack track, TrackTransition outgoing)
    {
        var hold = DurationMath.OutgoingHold(outgoing);
        var start = track.Duration - hold;
        return start < TimeSpan.Zero ? TimeSpan.Zero : start;
    }

    private TimeSpan MixPositionAt(int index, TimeSpan onTrack)
    {
        var total = TimeSpan.Zero;
        for (var i = 0; i < index && i < _mix.Tracks.Count; i++)
        {
            total += SpanOf(_mix.Tracks[i]);
            // The boundary crossed after track i belongs to track i + 1, which is
            // in range because i is below index and index is inside the list.
            var t = _mix.Tracks[i + 1].TransitionIn;
            total += t.AddedSilence;
            total -= t.SubtractedOverlap;
        }
        total += onTrack;
        return total < TimeSpan.Zero ? TimeSpan.Zero : total;
    }
}
