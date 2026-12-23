using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using K7Mix.Core.Spatial;

namespace K7Mix.Core;

/// <summary>
/// Plays a mix through NAudio. The transport (skip, sides, transitions) lives in
/// <see cref="MixTransport"/> so games can use the same rules without Avalonia.
/// The audio callback drives the transport: it renders up to the next boundary,
/// advances the playhead by exactly the samples it wrote, and re-arms the decks
/// right there, so a loop's repeat and a gapless boundary land on the sample. A
/// timer only tells the window that something changed.
/// </summary>
public sealed class MixPlayer : IDisposable
{
    // Gains are applied per chunk; a short chunk keeps a crossfade's ramp smooth.
    private const int MaxChunkFrames = 512;

    private readonly MixDocument _mix;
    private readonly MixTransport _transport;
    private readonly object _gate = new();
    private readonly Func<IAudioOutput> _createOutput;
    private IAudioOutput? _output;
    private MixingSampleProvider? _mixer;
    private Deck? _outgoing;
    private Deck? _incoming;
    private int _armedTrack = -1;

    // The next track's deck, opened ahead of time on the timer thread so the audio
    // callback never waits on a file. Retired decks are closed there too.
    private Deck? _prepared;
    private int _preparedFor = -1;
    private readonly List<IDisposable> _retired = [];
    private bool _wasTransitioning;
    private TimeSpan _lastPosition;
    private long _framesRendered;
    private long _ticksIssued;
    private readonly System.Timers.Timer _clock;
    private (int Track, bool Transitioning, bool Repeat, TransportState State) _notified;
    private bool _disposed;

    public MixPlayer(MixDocument mix, Func<IAudioOutput>? createOutput = null)
    {
        _mix = mix;
        _createOutput = createOutput ?? (() => new WaveOutAudioOutput());
        _transport = new MixTransport(mix);
        _clock = new System.Timers.Timer(50) { AutoReset = true };
        _clock.Elapsed += (_, _) => Tick();
    }

    public MixTransport Transport => _transport;
    public string? LastError { get; private set; }
    public event EventHandler? Changed;

    public void PlayPause()
    {
        lock (_gate)
        {
            _transport.PlayPause();
            if (_transport.IsPlaying)
            {
                try
                {
                    EnsureOutput();
                    if (_outgoing is null) ArmCurrent();
                    _output?.Play();
                    _clock.Start();
                    LastError = null;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    _transport.Stop();
                    CloseDecks();
                }
            }
            else
            {
                _output?.Pause();
                _clock.Stop();
            }
            Remember();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        lock (_gate)
        {
            _clock.Stop();
            _transport.Stop();
            try { _output?.Stop(); } catch { /* ignore */ }
            CloseDecks();
            if (_prepared is not null) _retired.Add(_prepared.Disposable);
            _prepared = null;
            _preparedFor = -1;
            _armedTrack = -1;
            _wasTransitioning = false;
            Remember();
            foreach (var d in _retired)
            {
                try { d.Dispose(); } catch { /* ignore */ }
            }
            _retired.Clear();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sets what happens at the end of a track or of the tape. Takes effect at once.</summary>
    public RepeatMode Repeat
    {
        get { lock (_gate) return _transport.Repeat; }
        set
        {
            lock (_gate) _transport.Repeat = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Plays looping tracks once instead of twice. Takes effect at once.</summary>
    public bool PlayLoopsOnce
    {
        get { lock (_gate) return _transport.PlayLoopsOnce; }
        set
        {
            lock (_gate) _transport.PlayLoopsOnce = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool Next() => Request(() => _transport.Next());

    public bool Previous() => Request(() => _transport.Previous());

    public bool RequestCodename(string codename) => Request(() => _transport.RequestCodename(codename));

    private bool Request(Func<bool> start)
    {
        bool started;
        lock (_gate)
        {
            started = start();
            if (started)
            {
                try
                {
                    SyncDecks();
                    LastError = null;
                }
                catch (Exception ex) { LastError = ex.Message; }
                Remember();
            }
        }
        if (started) Changed?.Invoke(this, EventArgs.Empty);
        return started;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _clock.Dispose();
        lock (_gate)
        {
            _output?.Dispose();
            _output = null;
            _mixer = null;
        }
    }

    /// <summary>
    /// Tells the window when the track, transition or repeat changed, closes the
    /// decks the audio thread retired, and opens the next track's deck ahead of
    /// its boundary. File work happens here, outside the lock the audio holds.
    /// </summary>
    private void Tick()
    {
        bool changed;
        IDisposable[] retired;
        int wanted;
        lock (_gate)
        {
            changed = Snapshot() != _notified;
            if (changed) Remember();
            retired = [.. _retired];
            _retired.Clear();
            wanted = _transport.IsPlaying ? UpcomingTrack() : -1;
            if (wanted == _preparedFor) wanted = -1;
        }
        foreach (var d in retired)
        {
            try { d.Dispose(); } catch { /* ignore */ }
        }
        if (wanted >= 0) Prepare(wanted);
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The track whose deck the audio will need next: the incoming track once a
    /// transition is running, otherwise the one after the current track.
    /// </summary>
    private int UpcomingTrack()
    {
        if (!_transport.HasTracks) return -1;
        if (_transport.IsTransitioning)
            return _incoming is null && _transport.IncomingTrackIndex is { } to ? to : -1;
        return _mix.NextIndex(_transport.CurrentTrackIndex);
    }

    private void Prepare(int index)
    {
        Deck deck;
        try
        {
            deck = Open(_mix.Tracks[index]);
            // Decode a little and rewind, so the first buffer the audio asks for
            // does not pay for setting the decoder up.
            if (deck.Stream is { CanSeek: true } stream)
            {
                deck.Provider.Read(new float[4096], 0, 4096);
                stream.Position = 0;
            }
        }
        catch
        {
            return; // the audio thread opens it itself and reports the error
        }
        lock (_gate)
        {
            if (_prepared is not null) _retired.Add(_prepared.Disposable);
            _prepared = deck;
            _preparedFor = index;
        }
    }

    /// <summary>The deck prepared for this track, or a freshly opened one.</summary>
    private Deck Take(int index)
    {
        if (_prepared is { } deck && _preparedFor == index)
        {
            _prepared = null;
            _preparedFor = -1;
            return deck;
        }
        return Open(_mix.Tracks[index]);
    }

    private (int, bool, bool, TransportState) Snapshot() =>
        (_transport.CurrentTrackIndex, _transport.IsTransitioning, _transport.OnLoopRepeat, _transport.State);

    private void Remember() => _notified = Snapshot();

    /// <summary>Called on the audio thread for every buffer the device asks for.</summary>
    private int Render(float[] buffer, int offset, int count)
    {
        lock (_gate)
        {
            var channels = PlaybackProfile.Channels;
            var rate = PlaybackProfile.SampleRate;
            if (_mixer is null || !_transport.IsPlaying)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }

            var frames = count / channels;
            var done = 0;
            while (done < frames)
            {
                var until = _transport.UntilNextBoundary;
                // Counted from the start in whole frames: the playhead's ticks are
                // truncated, and rounding the remainder alone lands one frame late.
                var untilFrames = until == TimeSpan.MaxValue
                    ? long.MaxValue
                    : (long)Math.Ceiling((_ticksIssued + until.Ticks) * (double)rate / TimeSpan.TicksPerSecond) - _framesRendered;
                var n = (int)Math.Clamp(untilFrames, 1, Math.Min(frames - done, MaxChunkFrames));

                ApplyGains();
                _mixer.Read(buffer, offset + done * channels, n * channels);
                done += n;

                // Advance by exactly the samples written, carrying the rounding so
                // the playhead never drifts from the audio.
                _framesRendered += n;
                var ticks = _framesRendered * TimeSpan.TicksPerSecond / rate;
                _transport.Advance(TimeSpan.FromTicks(ticks - _ticksIssued));
                _ticksIssued = ticks;

                try { SyncDecks(); }
                catch (Exception ex) { LastError = ex.Message; }
                if (!_transport.IsPlaying)
                {
                    Array.Clear(buffer, offset + done * channels, (frames - done) * channels);
                    break;
                }
            }
            if (count > frames * channels) Array.Clear(buffer, offset + frames * channels, count - frames * channels);
            return count;
        }
    }

    /// <summary>
    /// Puts the decks where the transport says playback is: the incoming track
    /// sounding under a crossfade, the crossfaded track taking over, a new track
    /// arriving, or the same track starting again (a loop's repeat, or a one-track
    /// tape coming back round).
    /// </summary>
    private void SyncDecks()
    {
        var index = _transport.CurrentTrackIndex;
        var position = _transport.PositionOnTrack;
        if (_transport.IsTransitioning)
        {
            if (_transport.IncomingSounds) ArmIncoming();
        }
        else if (_wasTransitioning && _incoming is not null)
            PromoteIncoming();
        else if (index != _armedTrack || _outgoing is null)
            ArmCurrent();
        else if (position < _lastPosition)
            RestartCurrent();
        _wasTransitioning = _transport.IsTransitioning;
        _lastPosition = position;
        ApplyGains();
    }

    private void EnsureMixer()
    {
        _mixer ??= new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(
            PlaybackProfile.SampleRate, PlaybackProfile.Channels))
        {
            ReadFully = true,
        };
    }

    /// <summary>Starts playback with no sound device, for rendering in tests.</summary>
    internal void StartOffline()
    {
        lock (_gate)
        {
            _transport.PlayPause();
            EnsureMixer();
            ArmCurrent();
        }
    }

    /// <summary>Runs the timer's work once: retiring decks and preparing the next.</summary>
    internal void TickOffline() => Tick();

    /// <summary>Renders the next interleaved samples the device would have asked for.</summary>
    internal int RenderOffline(float[] buffer) => Render(buffer, 0, buffer.Length);

    private void EnsureOutput()
    {
        if (_output is not null && _mixer is not null) return;
        EnsureMixer();
        _output?.Dispose();
        // Three buffers over 300 ms: a pause on the audio thread (a collection, the
        // window redrawing the cassette) is absorbed instead of heard.
        _output = _createOutput();
        // Mono, which runs the phone players, has no such setting.
        try { System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; }
        catch (PlatformNotSupportedException) { /* the output's buffer is enough */ }
        _output.Init(new TapeSampleProvider(_mixer!.WaveFormat, Render));
    }

    private void ArmCurrent()
    {
        CloseDecks();
        var track = _transport.CurrentTrack;
        if (track is null) return;
        _outgoing = Take(_transport.CurrentTrackIndex);
        _mixer?.AddMixerInput(_outgoing.Provider);
        _armedTrack = _transport.CurrentTrackIndex;
        _lastPosition = _transport.PositionOnTrack;
        ApplyGains();
    }

    /// <summary>
    /// Starts the current track again from zero. An audio file is rewound in place;
    /// the mixer drops a source once it runs dry, so it is added back either way.
    /// </summary>
    private void RestartCurrent()
    {
        if (_outgoing?.Stream is { CanSeek: true } stream && _mixer is not null)
        {
            _mixer.RemoveMixerInput(_outgoing.Provider);
            stream.Position = 0;
            _mixer.AddMixerInput(_outgoing.Provider);
            return;
        }
        ArmCurrent();
    }

    private void ArmIncoming()
    {
        var to = _transport.IncomingTrackIndex;
        if (to is null) return;
        if (_incoming is not null) return;
        _incoming = Take(to.Value);
        _mixer?.AddMixerInput(_incoming.Provider);
        ApplyGains();
    }

    private void PromoteIncoming()
    {
        if (_outgoing is not null)
        {
            _mixer?.RemoveMixerInput(_outgoing.Provider);
            _retired.Add(_outgoing.Disposable);
        }
        _outgoing = _incoming;
        _incoming = null;
        _armedTrack = _transport.CurrentTrackIndex;
        if (_outgoing is not null) _outgoing.Provider.Volume = 1;
    }

    private void ApplyGains()
    {
        if (_outgoing is not null)
            _outgoing.Provider.Volume = _transport.IsTransitioning
                ? (float)_transport.OutgoingGain()
                : 1f;
        if (_incoming is not null)
            _incoming.Provider.Volume = (float)_transport.IncomingGain();
    }

    private void CloseDecks()
    {
        if (_outgoing is not null) _mixer?.RemoveMixerInput(_outgoing.Provider);
        if (_incoming is not null) _mixer?.RemoveMixerInput(_incoming.Provider);
        if (_outgoing is not null) _retired.Add(_outgoing.Disposable);
        if (_incoming is not null) _retired.Add(_incoming.Disposable);
        _outgoing = null;
        _incoming = null;
    }

    private Deck Open(MixTrack track)
    {
        var path = track.OriginalSourcePath ?? track.PackagedAudioPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new MixValidationException(
                $"Audio for '{track.Title}' is missing ({path ?? "no path"}).");

        var extension = Path.GetExtension(path).ToLowerInvariant();
        ISampleProvider provider;
        IDisposable disposable;
        WaveStream? stream = null;
        if (track.Spatial is { } scene && SpatialScene.IsSceneFile(path))
        {
            // Not packed yet: render the scene live, as the package's render will sound.
            var spatial = new SpatialRenderer(scene);
            provider = spatial;
            disposable = spatial;
        }
        else if (track.IsMidi)
        {
            if (!string.Equals(track.Synth ?? KacPiano.Id, KacPiano.Id, StringComparison.OrdinalIgnoreCase))
                throw new MixValidationException($"'{track.Title}' needs the synth '{track.Synth}', which this app does not have.");
            var midi = new KacPianoSampleProvider(KacPiano.Load(path));
            provider = midi;
            disposable = midi;
        }
        else if (extension is ".ogg" or ".oga")
        {
            var vorbis = new VorbisTrackStream(path);
            provider = vorbis.ToSampleProvider();
            disposable = vorbis;
            stream = vorbis;
        }
        else
        {
            var audio = new AudioFileReader(path);
            provider = audio;
            disposable = audio;
            stream = audio;
        }

        if (provider.WaveFormat.SampleRate != PlaybackProfile.SampleRate)
            provider = new WdlResamplingSampleProvider(provider, PlaybackProfile.SampleRate);
        if (provider.WaveFormat.Channels == 1)
            provider = new MonoToStereoSampleProvider(provider);

        // The track's own playback level sits under the transition gain, as in the
        // games: a deck's gain times the track's level.
        if (track.GainDb != 0)
            provider = new VolumeSampleProvider(provider) { Volume = (float)Math.Pow(10, track.GainDb / 20) };

        var volume = new VolumeSampleProvider(new MixerFormatSampleProvider(provider, _mixer!.WaveFormat))
        {
            Volume = 1,
        };
        return new Deck(volume, disposable, stream);
    }

    /// <summary>
    /// A MIDI track as a stereo 44.1 kHz source: the piano's mono output on both
    /// channels, quantised to 16 bits the way the games' MIDI deck writes it.
    /// </summary>
    private sealed class KacPianoSampleProvider(KacPiano.Song song) : ISampleProvider, IDisposable
    {
        private readonly KacPiano.Player _player = new(song);

        public WaveFormat WaveFormat { get; } =
            WaveFormat.CreateIeeeFloatWaveFormat(KacPiano.SampleRate, PlaybackProfile.Channels);

        public int Read(float[] buffer, int offset, int count)
        {
            var written = 0;
            while (written + 1 < count && _player.Active)
            {
                var s = (short)(_player.NextSample() * 32767.0) / 32768f;
                buffer[offset + written] = s;
                buffer[offset + written + 1] = s;
                written += 2;
            }
            return written;
        }

        public void Dispose() { }
    }

    /// <summary>One playing track: its gain stage, what to close, and the file to rewind.</summary>
    private sealed record Deck(VolumeSampleProvider Provider, IDisposable Disposable, WaveStream? Stream);

    private sealed class TapeSampleProvider(WaveFormat format, Func<float[], int, int, int> render) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = format;
        public int Read(float[] buffer, int offset, int count) => render(buffer, offset, count);
    }

    /// <summary>
    /// MixingSampleProvider requires WaveFormat.Equals; NVorbis/NAudio often
    /// differ in extra-size even at the same rate and channels.
    /// </summary>
    private sealed class MixerFormatSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        public MixerFormatSampleProvider(ISampleProvider source, WaveFormat format)
        {
            _source = source;
            WaveFormat = format;
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count) =>
            _source.Read(buffer, offset, count);
    }
}
