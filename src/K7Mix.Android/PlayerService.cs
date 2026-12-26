using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using K7Mix.Core;

namespace K7Mix.Droid;

/// <summary>
/// Holds the tape that is playing, so it goes on with the screen off or another app in
/// front. The notification, the lock screen and a headset's buttons all reach it here.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public sealed class PlayerService : Service
{
    private const string Channel = "playing";
    private const int NoticeId = 1;
    private const string Log = "K7Mix";
    private const string ActionToggle = "toggle", ActionNext = "next", ActionPrevious = "previous";

    private readonly Handler _main = new(Looper.MainLooper!);
    private MediaSession? _session;
    private AudioFocusRequestClass? _focus;
    private Noisy? _noisy;
    private PowerManager.WakeLock? _awake;
    private AudioTrackOutput? _output;
    private bool _resumeOnFocus;
    private int _loggedTrack = -1;
    private MixDocument? _picturedMix;
    private Android.Graphics.Bitmap? _picture;

    public static PlayerService? Current { get; private set; }
    public static event Action? Changed;

    public string? TapePath { get; private set; }
    public MixDocument? Mix { get; private set; }
    public MixPlayer? Player { get; private set; }
    public string? Error { get; private set; }
    public RepeatMode Repeat { get; private set; } = RepeatMode.Tape;

    /// <summary>How many times the tracks a tape repeats are played. The listener's choice, kept for every tape.</summary>
    public int LoopPlays { get; private set; } = 2;

    public bool IsPlaying => Player?.Transport.IsPlaying == true;

    public static void Open(Context context, string path)
    {
        var intent = new Intent(context, typeof(PlayerService)).PutExtra("tape", path);
        context.StartForegroundService(intent);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        Current = this;
        var kept = Settings();
        Repeat = (RepeatMode)kept.GetInt("repeat", (int)RepeatMode.Tape);
        LoopPlays = kept.GetInt("plays", kept.GetBoolean("once", false) ? 1 : 2);
        var notices = (NotificationManager)GetSystemService(NotificationService)!;
        notices.CreateNotificationChannel(new NotificationChannel(Channel, "Playing", NotificationImportance.Low));
        _session = new MediaSession(this, "K7 Mix");
        _session.SetCallback(new Remote(this));
        _awake = ((PowerManager)GetSystemService(PowerService)!).NewWakeLock(WakeLockFlags.Partial, "K7Mix:tape");
        _awake!.SetReferenceCounted(false);
        _noisy = new Noisy(this);
        RegisterReceiver(_noisy, new IntentFilter(AudioManager.ActionAudioBecomingNoisy));
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        ShowNotice();
        switch (intent?.Action)
        {
            case ActionToggle: Toggle(); break;
            case ActionNext: Player?.Next(); break;
            case ActionPrevious: Player?.Previous(); break;
            default:
                if (intent?.GetStringExtra("tape") is { } path) Load(path);
                break;
        }
        return StartCommandResult.NotSticky;
    }

    private void Load(string path)
    {
        CloseTape();
        TapePath = path;
        Error = null;
        Raise();
        Task.Run(() =>
        {
            try
            {
                if (Directory.Exists(Library.Scratch)) Directory.Delete(Library.Scratch, true);
                var mix = K7mPackage.Load(path, Path.Combine(Library.Scratch, Guid.NewGuid().ToString("N")));
                if (mix.Tracks.Count == 0) throw new MixValidationException("This tape has no tracks.");
                _main.Post(() =>
                {
                    if (TapePath != path) return;
                    Mix = mix;
                    Player = new MixPlayer(mix, () => _output = new AudioTrackOutput()) { Repeat = Repeat, LoopPlays = LoopPlays };
                    Player.Changed += (_, _) => _main.Post(Raise);
                    Toggle();
                });
            }
            catch (Exception ex)
            {
                _main.Post(() =>
                {
                    if (TapePath != path) return;
                    Error = ex.Message;
                    Raise();
                    StopForeground(StopForegroundFlags.Remove);
                });
            }
        });
    }

    public void Toggle()
    {
        if (Player is null) return;
        if (!IsPlaying && !TakeFocus()) return;
        Player.PlayPause();
        Error = Player.LastError;
        if (Error is not null) Android.Util.Log.Error(Log, Error);
        Raise();
    }

    public void CycleRepeat()
    {
        Repeat = Repeat switch
        {
            RepeatMode.Tape => RepeatMode.Track,
            RepeatMode.Track => RepeatMode.Off,
            _ => RepeatMode.Tape,
        };
        Settings().Edit()!.PutInt("repeat", (int)Repeat)!.Apply();
        if (Player is not null) Player.Repeat = Repeat;
        Raise();
    }

    public void CyclePlays()
    {
        LoopPlays = MixTransport.NextLoopChoice(LoopPlays);
        Settings().Edit()!.PutInt("plays", LoopPlays)!.Apply();
        if (Player is not null) Player.LoopPlays = LoopPlays;
        Raise();
    }

    public void Stop()
    {
        Player?.Stop();
        Raise();
    }

    private ISharedPreferences Settings() => GetSharedPreferences("player", FileCreationMode.Private)!;

    private void Raise()
    {
        if (IsPlaying) _awake?.Acquire();
        else if (_awake?.IsHeld == true) _awake.Release();
        if (Player is { } player && player.Transport.CurrentTrackIndex != _loggedTrack)
        {
            _loggedTrack = player.Transport.CurrentTrackIndex;
            Android.Util.Log.Info(Log, $"track {_loggedTrack + 1} \"{player.Transport.CurrentTrack?.Title}\", underruns {_output?.Underruns ?? 0}");
        }
        if (Mix is not null) ShowNotice();
        Changed?.Invoke();
    }

    private void ShowNotice()
    {
        var title = Player?.Transport.CurrentTrack?.Title ?? Path.GetFileNameWithoutExtension(TapePath) ?? "K7 Mix";
        var tape = Mix?.Title ?? "";
        if (!ReferenceEquals(_picturedMix, Mix))
        {
            _picturedMix = Mix;
            _picture = Mix is null ? null : Cassette.Picture(Mix);
        }
        var about = new MediaMetadata.Builder()
            .PutString(MediaMetadata.MetadataKeyTitle, title)!.PutString(MediaMetadata.MetadataKeyAlbum, tape)!
            .PutString(MediaMetadata.MetadataKeyArtist, tape)!
            .PutLong(MediaMetadata.MetadataKeyDuration, (long)(Player?.Transport.CurrentTrackSpan.TotalMilliseconds ?? 0))!;
        if (_picture is not null) about.PutBitmap(MediaMetadata.MetadataKeyAlbumArt, _picture);
        _session!.SetMetadata(about.Build());
        _session.SetPlaybackState(new PlaybackState.Builder()
            .SetActions(PlaybackState.ActionPlay | PlaybackState.ActionPause | PlaybackState.ActionPlayPause |
                        PlaybackState.ActionSkipToNext | PlaybackState.ActionSkipToPrevious)!
            .SetState(IsPlaying ? PlaybackStateCode.Playing : PlaybackStateCode.Paused, (long)(Player?.Transport.PositionInSpan.TotalMilliseconds ?? 0), IsPlaying ? 1f : 0f)!
            .Build());
        _session.Active = true;

        var open = PendingIntent.GetActivity(this, 0,
            new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.SingleTop), PendingIntentFlags.Immutable);
        var notice = new Notification.Builder(this, Channel)
            .SetSmallIcon(Resource.Drawable.play)!.SetContentTitle(title)!.SetContentText(tape)!
            .SetContentIntent(open)!.SetOngoing(IsPlaying)!.SetVisibility(NotificationVisibility.Public)!
            .AddAction(Button(Resource.Drawable.previous, "Previous", ActionPrevious))!
            .AddAction(IsPlaying ? Button(Resource.Drawable.pause, "Pause", ActionToggle) : Button(Resource.Drawable.play, "Play", ActionToggle))!
            .AddAction(Button(Resource.Drawable.next, "Next", ActionNext))!
            .SetLargeIcon(_picture)!
            .SetStyle(new Notification.MediaStyle().SetMediaSession(_session.SessionToken)!.SetShowActionsInCompactView(0, 1, 2))!
            .Build()!;
        if (OperatingSystem.IsAndroidVersionAtLeast(29)) StartForeground(NoticeId, notice, ForegroundService.TypeMediaPlayback);
        else StartForeground(NoticeId, notice);
    }

    private Notification.Action Button(int icon, string name, string action) =>
        new Notification.Action.Builder(Icon.CreateWithResource(this, icon), name,
            PendingIntent.GetService(this, icon, new Intent(this, typeof(PlayerService)).SetAction(action), PendingIntentFlags.Immutable)).Build()!;

    private bool TakeFocus()
    {
        var audio = (AudioManager)GetSystemService(AudioService)!;
        _focus ??= new AudioFocusRequestClass.Builder(AudioFocus.Gain)
            .SetAudioAttributes(new AudioAttributes.Builder().SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!)!
            .SetOnAudioFocusChangeListener(new Focus(this), _main)!.Build();
        return audio.RequestAudioFocus(_focus!) == AudioFocusRequest.Granted;
    }

    private void CloseTape()
    {
        var player = Player;
        Player = null;
        Mix = null;
        _loggedTrack = -1;
        player?.Dispose();
    }

    /// <summary>Swiping the app away ends a tape that is not playing.</summary>
    public override void OnTaskRemoved(Intent? rootIntent)
    {
        if (!IsPlaying) StopSelf();
    }

    public override void OnDestroy()
    {
        CloseTape();
        if (_focus is not null) ((AudioManager)GetSystemService(AudioService)!).AbandonAudioFocusRequest(_focus);
        if (_noisy is not null) UnregisterReceiver(_noisy);
        if (_awake?.IsHeld == true) _awake.Release();
        _session?.Release();
        Current = null;
        Changed?.Invoke();
        base.OnDestroy();
    }

    private sealed class Remote(PlayerService service) : MediaSession.Callback
    {
        public override void OnPlay() { if (!service.IsPlaying) service.Toggle(); }
        public override void OnPause() { if (service.IsPlaying) service.Toggle(); }
        public override void OnSkipToNext() => service.Player?.Next();
        public override void OnSkipToPrevious() => service.Player?.Previous();
    }

    private sealed class Focus(PlayerService service) : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
    {
        public void OnAudioFocusChange(AudioFocus change)
        {
            if (change == AudioFocus.Gain)
            {
                if (service._resumeOnFocus && !service.IsPlaying) service.Toggle();
                service._resumeOnFocus = false;
            }
            else if (change is AudioFocus.Loss or AudioFocus.LossTransient && service.IsPlaying)
            {
                service._resumeOnFocus = change == AudioFocus.LossTransient; // a call: go on after it
                service.Toggle();
            }
        }
    }

    /// <summary>The headphones came out: pause rather than play to the room.</summary>
    private sealed class Noisy(PlayerService service) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (service.IsPlaying) service.Toggle();
        }
    }
}
