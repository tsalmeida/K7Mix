using AVFoundation;
using Foundation;
using K7Mix.Core;
using MediaPlayer;
using UIKit;

namespace K7Mix.Ios;

public sealed class PlayerController : UIViewController, IUITableViewDataSource, IUITableViewDelegate
{
    private readonly string _path;
    private readonly string _scratch = Path.Combine(Library.Scratch, Guid.NewGuid().ToString("N"));
    private readonly UITableView _table = new(CGRect.Empty, UITableViewStyle.Plain);
    private readonly UIActivityIndicatorView _busy = new(UIActivityIndicatorViewStyle.Large);
    private readonly UILabel _message = new() { TextAlignment = UITextAlignment.Center, Lines = 0 };
    private RepeatMode _repeat = RepeatMode.Tape;
    private MixDocument? _mix;
    private MixPlayer? _player;
    private NSObject? _interruption;
    private bool _pausedByInterruption;
    private readonly List<(MPRemoteCommand Command, NSObject Token)> _remote = [];

    public PlayerController(string path)
    {
        _path = path;
        Title = Path.GetFileNameWithoutExtension(path);
    }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.SystemBackground;

        _table.DataSource = this;
        _table.Delegate = this;
        _table.RegisterClassForCellReuse(typeof(UITableViewCell), "track");
        _table.Frame = View.Bounds;
        _table.AutoresizingMask = UIViewAutoresizing.FlexibleDimensions;
        _table.Hidden = true;
        View.AddSubview(_table);

        _busy.Center = View.Center;
        _busy.AutoresizingMask = UIViewAutoresizing.FlexibleMargins;
        _busy.StartAnimating();
        View.AddSubview(_busy);

        _message.Frame = new CGRect(24, 0, View.Bounds.Width - 48, View.Bounds.Height);
        _message.AutoresizingMask = UIViewAutoresizing.FlexibleDimensions;
        _message.Hidden = true;
        View.AddSubview(_message);

        BuildToolbar();

        Task.Run(Open);
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        NavigationController?.SetToolbarHidden(false, animated);
    }

    public override void ViewWillDisappear(bool animated)
    {
        base.ViewWillDisappear(animated);
        NavigationController?.SetToolbarHidden(true, animated);
        if (IsMovingFromParentViewController) Close();
    }

    private void Open()
    {
        try
        {
            if (Directory.Exists(Library.Scratch)) Directory.Delete(Library.Scratch, true);
            var mix = K7mPackage.Load(_path, _scratch);
            if (mix.Tracks.Count == 0) throw new MixValidationException("This tape has no tracks.");
            var player = new MixPlayer(mix, () => new AudioQueueOutput()) { Repeat = _repeat };
            player.Changed += (_, _) => InvokeOnMainThread(Refresh);
            InvokeOnMainThread(() => Opened(mix, player));
        }
        catch (Exception ex)
        {
            InvokeOnMainThread(() => Failed(ex.Message));
        }
    }

    private void Opened(MixDocument mix, MixPlayer player)
    {
        if (!IsViewLoaded || View!.Window is null && ParentViewController is null)
        {
            player.Dispose();
            return;
        }
        _mix = mix;
        _player = player;
        _busy.StopAnimating();
        _busy.Hidden = true;
        _table.Hidden = false;
        _table.ReloadData();
        Title = string.IsNullOrWhiteSpace(mix.Title) ? Title : mix.Title;

        AVAudioSession.SharedInstance().SetActive(true, out NSError? _);
        _interruption = AVAudioSession.Notifications.ObserveInterruption((_, e) =>
        {
            if (e.InterruptionType == AVAudioSessionInterruptionType.Began)
            {
                _pausedByInterruption = _player?.Transport.IsPlaying == true;
                if (_pausedByInterruption) _player?.PlayPause();
            }
            else if (_pausedByInterruption)
            {
                _pausedByInterruption = false;
                AVAudioSession.SharedInstance().SetActive(true, out NSError? _);
                if (_player?.Transport.IsPlaying == false) _player.PlayPause();
            }
        });
        WireRemote();
        player.PlayPause();
        if (player.LastError is { } error) Failed(error);
    }

    /// <summary>Play or pause, next, and loop: the tape (default), the track, or none.</summary>
    private void BuildToolbar()
    {
        var playing = _player?.Transport.IsPlaying == true;
        var playPause = new UIBarButtonItem(
            playing ? UIBarButtonSystemItem.Pause : UIBarButtonSystemItem.Play, (_, _) => TogglePlay());
        var next = new UIBarButtonItem(UIBarButtonSystemItem.FastForward, (_, _) => _player?.Next());
        var symbol = _repeat == RepeatMode.Track ? "repeat.1" : "repeat";
        var loop = new UIBarButtonItem(UIImage.GetSystemImage(symbol), UIBarButtonItemStyle.Plain, (_, _) => CycleRepeat())
        {
            TintColor = _repeat == RepeatMode.Off ? UIColor.SystemGray : null,
            AccessibilityLabel = _repeat switch
            {
                RepeatMode.Track => "Loop this track",
                RepeatMode.Off => "No loop",
                _ => "Loop the tape",
            },
        };
        var space = new UIBarButtonItem(UIBarButtonSystemItem.FlexibleSpace);
        SetToolbarItems([space, playPause, space, next, space, loop, space], false);
    }

    private void CycleRepeat()
    {
        _repeat = _repeat switch
        {
            RepeatMode.Tape => RepeatMode.Track,
            RepeatMode.Track => RepeatMode.Off,
            _ => RepeatMode.Tape,
        };
        if (_player is not null) _player.Repeat = _repeat;
        BuildToolbar();
    }

    private void Failed(string message)
    {
        _busy.StopAnimating();
        _busy.Hidden = true;
        _table.Hidden = true;
        _message.Text = message;
        _message.Hidden = false;
    }

    private void TogglePlay()
    {
        _player?.PlayPause();
        if (_player?.LastError is { } error) Failed(error);
    }

    private void Refresh()
    {
        if (_player is null || _mix is null) return;
        BuildToolbar();
        _table.ReloadData();
        UpdateNowPlaying();
    }

    private void UpdateNowPlaying()
    {
        if (_player is null || _mix is null) return;
        var track = _player.Transport.CurrentTrack;
        MPNowPlayingInfoCenter.DefaultCenter.NowPlaying = new MPNowPlayingInfo
        {
            Title = track?.Title ?? _mix.Title,
            AlbumTitle = _mix.Title,
            PlaybackRate = _player.Transport.IsPlaying ? 1.0 : 0.0,
        };
    }

    private void WireRemote()
    {
        var center = MPRemoteCommandCenter.Shared;
        void Hook(MPRemoteCommand command, Action action)
        {
            command.Enabled = true;
            var token = command.AddTarget(_ =>
            {
                InvokeOnMainThread(action);
                return MPRemoteCommandHandlerStatus.Success;
            });
            _remote.Add((command, token));
        }
        Hook(center.PlayCommand, () => { if (_player?.Transport.IsPlaying == false) TogglePlay(); });
        Hook(center.PauseCommand, () => { if (_player?.Transport.IsPlaying == true) TogglePlay(); });
        Hook(center.TogglePlayPauseCommand, TogglePlay);
        Hook(center.NextTrackCommand, () => _player?.Next());
        Hook(center.PreviousTrackCommand, () => _player?.Previous());
    }

    private void Close()
    {
        foreach (var (command, token) in _remote) command.RemoveTarget(token);
        _remote.Clear();
        _interruption?.Dispose();
        _interruption = null;
        var player = _player;
        _player = null;
        MPNowPlayingInfoCenter.DefaultCenter.NowPlaying = null;
        Task.Run(() =>
        {
            try { player?.Dispose(); } catch { /* ignore */ }
            try { if (Directory.Exists(_scratch)) Directory.Delete(_scratch, true); } catch { /* ignore */ }
        });
    }

    [Export("tableView:numberOfRowsInSection:")]
    public nint RowsInSection(UITableView tableView, nint section) => _mix?.Tracks.Count ?? 0;

    [Export("tableView:cellForRowAtIndexPath:")]
    public UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        var cell = tableView.DequeueReusableCell("track", indexPath);
        var track = _mix!.Tracks[indexPath.Row];
        var current = _player is not null && _player.Transport.DisplayedTrackIndex == indexPath.Row;
        var config = cell.DefaultContentConfiguration;
        config.Text = (track.Loop ? "↻ " : "") + track.Title;
        config.TextProperties.Font = current
            ? UIFont.BoldSystemFontOfSize(UIFont.LabelFontSize)
            : UIFont.SystemFontOfSize(UIFont.LabelFontSize);
        cell.ContentConfiguration = config;
        cell.Accessory = current ? UITableViewCellAccessory.Checkmark : UITableViewCellAccessory.None;
        return cell;
    }
}
