using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Orientation = Android.Widget.Orientation;
using Android.OS;
using Android.Views;
using Android.Widget;
using K7Mix.Core;

namespace K7Mix.Droid;

/// <summary>Two pages in one window: the tapes, under the Walkman playing one of them,
/// and that tape: its case or its cassette, and its printed tracks. Over both, the phone can become the Walkman.</summary>
[Activity(Label = "K7 Mix", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataSchemes = ["content", "file"], DataMimeTypes = ["application/octet-stream", "application/zip", "application/x-k7m"])]
public sealed class MainActivity : Activity
{
    private const int PickTape = 1;

    private TextView _title = null!;
    private ImageButton _back = null!, _add = null!;
    private DeckButton _previous = null!, _play = null!, _stop = null!, _next = null!, _repeat = null!, _plays = null!;
    private ScrollView _tracks = null!;
    private TrackCardView _card = null!;
    private FrameLayout _middle = null!;
    private GridView _shelf = null!;
    private LinearLayout _deck = null!, _body = null!;
    private CassetteView _walkman = null!, _tape = null!;
    private BoxView _box = null!;
    private WalkmanFace _face = null!;
    private View _pages = null!;
    private TextView _track = null!, _side = null!, _clock = null!;
    private ProgressBar _progress = null!;
    private TapeFace _showing; // how the open tape is looked at; as the Walkman, it has the whole phone
    private bool _visible;
    private readonly Handler _ticks = new(Looper.MainLooper!);
    private TextView _message = null!;
    private LinearLayout _transport = null!;
    private ProgressBar _busy = null!;
    private bool _onTape;
    private List<FileInfo> _tapes = [];
    private string _shelved = "";

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        SetContentView(Build());
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([Android.Manifest.Permission.PostNotifications], 0);
        _onTape = PlayerService.Current?.TapePath is not null;
        Take(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Take(intent);
    }

    protected override void OnResume()
    {
        base.OnResume();
        PlayerService.Changed += Refresh;
        _visible = true;
        Refresh();
        Tick();
    }

    protected override void OnPause()
    {
        PlayerService.Changed -= Refresh;
        _visible = false;
        _ticks.RemoveCallbacksAndMessages(null);
        _walkman.Show(PlayerService.Current?.Mix, false);
        _tape.Show(PlayerService.Current?.Mix, false);
        _face.Show(_showing == TapeFace.Walkman ? PlayerService.Current?.Mix : null, false);
        base.OnPause();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        Refresh();
    }

    /// <summary>A tape opened from Files or another app, or named by adb.</summary>
    private void Take(Intent? intent)
    {
        if (intent is null) return;
        if (intent.GetStringExtra("tape") is { } name)
        {
            intent.RemoveExtra("tape");
            var path = System.IO.Path.Combine(Library.Folder, System.IO.Path.GetFileName(name));
            if (File.Exists(path)) OpenTape(path);
        }
        else if (intent.Action == Intent.ActionView && intent.Data is { } uri)
        {
            intent.SetData(null);
            Import([uri], open: true);
        }
    }

    private void Import(List<Android.Net.Uri> uris, bool open)
    {
        Task.Run(() =>
        {
            string? last = null, error = null;
            foreach (var uri in uris)
            {
                try { last = Library.Add(ContentResolver!, uri); }
                catch (Exception ex) { error = ex.Message; }
            }
            RunOnUiThread(() =>
            {
                if (error is not null) Toast.MakeText(this, error, ToastLength.Long)!.Show();
                if (open && last is not null) OpenTape(last);
                else Refresh();
            });
        });
    }

    protected override void OnActivityResult(int request, Result result, Intent? data)
    {
        base.OnActivityResult(request, result, data);
        if (request != PickTape || result != Result.Ok || data is null) return;
        var uris = new List<Android.Net.Uri>();
        if (data.ClipData is { } clip)
            for (var i = 0; i < clip.ItemCount; i++) { if (clip.GetItemAt(i)?.Uri is { } u) uris.Add(u); }
        else if (data.Data is { } one) uris.Add(one);
        Import(uris, open: false);
    }

    private void OpenTape(string path)
    {
        _showing = TapeFace.Case;
        _onTape = true;
        if (PlayerService.Current?.TapePath != path || PlayerService.Current.Player is null) PlayerService.Open(this, path);
        Refresh();
    }

#pragma warning disable CA1422 // the predictive back callback needs Android 13; this works on all
    public override void OnBackPressed()
    {
        if (_onTape && _showing == TapeFace.Walkman) Look(TapeFace.Case);
        else if (_onTape) { _onTape = false; Refresh(); }
        else MoveTaskToBack(true);
    }
#pragma warning restore CA1422

    // ---------------------------------------------------------------- the window

    private View Build()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetFitsSystemWindows(true);

        var bar = Row();
        _back = Icon(Resource.Drawable.back, "Tapes", () => { _onTape = false; Refresh(); });
        _title = new TextView(this) { TextSize = 20, Ellipsize = Android.Text.TextUtils.TruncateAt.End };
        _title.SetSingleLine(true);
        _title.SetTypeface(null, TypefaceStyle.Bold);
        _title.SetPadding(Dp(20), 0, Dp(12), 0);
        _add = Icon(Resource.Drawable.add, "Add a tape", Pick);
        _add.ImageTintList = Tint(Resource.Color.play);
        bar.AddView(_back);
        bar.AddView(_title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        bar.AddView(_add);
        root.AddView(bar);
        _body = new LinearLayout(this);
        _body.AddView(BuildDeck());

        _middle = new FrameLayout(this);
        _card = new TrackCardView(this);
        _tracks = new ScrollView(this);
        _tracks.SetPadding(Dp(16), Dp(4), Dp(16), Dp(16));
        _tracks.SetClipToPadding(false);
        _tracks.AddView(_card);
        _shelf = new GridView(this) { NumColumns = -1, StretchMode = StretchMode.StretchColumnWidth };
        _shelf.SetColumnWidth(Dp(160));
        _shelf.SetHorizontalSpacing(Dp(16));
        _shelf.SetVerticalSpacing(Dp(20));
        _shelf.SetPadding(Dp(16), Dp(12), Dp(16), Dp(12));
        _shelf.ItemClick += (_, e) => OpenTape(_tapes[e.Position].FullName);
        _shelf.ItemLongClick += (_, e) => AskDelete(_tapes[e.Position]);
        _message = new TextView(this) { Gravity = GravityFlags.Center, TextSize = 16 };
        _message.SetPadding(Dp(24), Dp(24), Dp(24), Dp(24));
        _busy = new ProgressBar(this);
        _middle.AddView(_tracks);
        _middle.AddView(_shelf);
        _middle.AddView(_message);
        _middle.AddView(_busy, new FrameLayout.LayoutParams(Dp(48), Dp(48), GravityFlags.Center));
        _body.AddView(_middle);
        root.AddView(_body, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));

        _transport = Row();
        _transport.SetGravity(GravityFlags.Center);
        _transport.SetBackgroundColor(new Color(GetColor(Resource.Color.raised)));
        _previous = new DeckButton(this, () => PlayerService.Current?.Player?.Previous());
        _play = new DeckButton(this, () => PlayerService.Current?.Toggle());
        _stop = new DeckButton(this, () => PlayerService.Current?.Stop());
        _next = new DeckButton(this, () => PlayerService.Current?.Player?.Next());
        _repeat = new DeckButton(this, () => PlayerService.Current?.CycleRepeat());
        _plays = new DeckButton(this, () => PlayerService.Current?.CyclePlays());
        _previous.Set(Resource.Drawable.previous, "Previous");
        _stop.Set(Resource.Drawable.stop, "Stop");
        _next.Set(Resource.Drawable.next, "Next");
        foreach (var b in new[] { _previous, _play, _stop, _next, _repeat, _plays })
            _transport.AddView(b, new LinearLayout.LayoutParams(0, Dp(72), 1));
        root.AddView(_transport);

        _pages = root;
        _face = new WalkmanFace(this) { Visibility = ViewStates.Gone };
        _face.KeyPressed += Press;
        var window = new FrameLayout(this);
        window.AddView(root);
        window.AddView(_face, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return window;
    }

    private void Press(WalkmanKey? key)
    {
        var service = PlayerService.Current;
        switch (key)
        {
            case WalkmanKey.Stop: service?.Stop(); break;
            case WalkmanKey.Play: service?.Toggle(); break;
            case WalkmanKey.Previous: service?.Player?.Previous(); break;
            case WalkmanKey.Next: service?.Player?.Next(); break;
            default: Look(TapeFace.Case); break; // eject, or the Walkman itself: back to the case
        }
    }

    private void Look(TapeFace face)
    {
        _showing = face;
        Refresh();
    }

    /// <summary>Gives the whole screen, lying on its side, to the Walkman, or gives it back.</summary>
    private void Become(bool walkman)
    {
        if (_face.Visibility == ViewStates.Visible == walkman) return;
        _face.Visibility = walkman ? ViewStates.Visible : ViewStates.Gone;
        _pages.Visibility = walkman ? ViewStates.Invisible : ViewStates.Visible;
        RequestedOrientation = walkman ? ScreenOrientation.SensorLandscape : ScreenOrientation.Unspecified;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var bars = Window!.InsetsController!;
            Window.Attributes!.LayoutInDisplayCutoutMode = walkman ? LayoutInDisplayCutoutMode.Always : LayoutInDisplayCutoutMode.Default;
            Window.Attributes = Window.Attributes;
#pragma warning disable CA1422 // from Android 15 every window is so already
            Window.SetDecorFitsSystemWindows(!walkman);
#pragma warning restore CA1422
            bars.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            if (walkman) bars.Hide(WindowInsets.Type.SystemBars());
            else bars.Show(WindowInsets.Type.SystemBars());
        }
        else
        {
#pragma warning disable CA1422, CS0618 // the only way before Android 11
            Window!.DecorView.SystemUiVisibility = walkman
                ? (StatusBarVisibility)(SystemUiFlags.ImmersiveSticky | SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation |
                                        SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutStable)
                : 0;
#pragma warning restore CA1422, CS0618
        }
    }

    /// <summary>The Walkman, or the open tape's case or cassette, the track that is playing and how far it is.</summary>
    private View BuildDeck()
    {
        _deck = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _deck.SetPadding(Dp(16), Dp(4), Dp(16), Dp(8));
        _walkman = WalkmanView.Available ? new WalkmanView(this, 0.4) : new CassetteView(this, 0.4);
        _box = new BoxView(this, 0.3);
        _tape = new CassetteView(this, 0.3);
        // The case, the tape, the Walkman, and round again.
        _box.Click += (_, _) => Look(TapeFace.Case.Next(true));
        _tape.Click += (_, _) => Look(TapeFace.Tape.Next(true));
        Name(_box, "Tape");
        Name(_tape, "Walkman");
        _track = new TextView(this) { TextSize = 20, Gravity = GravityFlags.CenterHorizontal, Ellipsize = Android.Text.TextUtils.TruncateAt.End };
        _track.SetSingleLine(true);
        _track.SetTypeface(null, TypefaceStyle.Bold);
        _track.SetTextColor(new Color(GetColor(Resource.Color.ink)));
        _track.SetPadding(0, Dp(12), 0, Dp(8));
        _progress = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 1000, ProgressTintList = Tint(Resource.Color.play), ProgressBackgroundTintList = Tint(Resource.Color.faint),
        };
        var under = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _side = new TextView(this) { TextSize = 13 };
        _clock = new TextView(this) { TextSize = 13 };
        foreach (var t in new[] { _side, _clock }) t.SetTextColor(new Color(GetColor(Resource.Color.faint)));
        under.AddView(_side, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        under.AddView(_clock);
        foreach (var v in new View[] { _walkman, _box, _tape, _track, _progress, under }) _deck.AddView(v);
        _deck.Click += (_, _) => { (_onTape, _showing) = (true, TapeFace.Case); Refresh(); };
        _deck.LongClick += (_, _) => { if (PlayerService.Current?.TapePath is { } path) AskDelete(new FileInfo(path)); };
        return _deck;
    }

    private void Tick()
    {
        if (!_visible) return;
        ShowPosition();
        _ticks.PostDelayed(Tick, 500);
    }

    private void ShowPosition()
    {
        if (PlayerService.Current?.Player?.Transport is not { } t) return;
        var (at, of) = (t.PositionInSpan, t.CurrentTrackSpan);
        _progress.Progress = of > TimeSpan.Zero ? (int)(1000 * (at / of)) : 0;
        _clock.Text = $"{Clock(at)} / {MixValidator.FormatMinutes(of)}";
    }

    private void Refresh()
    {
        var service = PlayerService.Current;
        if (_onTape && service?.TapePath is null && service is not null) _onTape = false;
        var mix = service?.Mix;
        var watching = _onTape && _showing == TapeFace.Walkman && mix is not null;
        var error = _onTape ? service?.Error : null;

        _back.Visibility = _onTape ? ViewStates.Visible : ViewStates.Gone;
        _add.Visibility = _onTape ? ViewStates.Gone : ViewStates.Visible;
        _deck.Visibility = mix is null ? ViewStates.Gone : ViewStates.Visible;
        _walkman.Visibility = _onTape ? ViewStates.Gone : ViewStates.Visible;
        _box.Visibility = _onTape && _showing != TapeFace.Tape ? ViewStates.Visible : ViewStates.Gone;
        _tape.Visibility = _onTape && _showing == TapeFace.Tape ? ViewStates.Visible : ViewStates.Gone;
        _walkman.Show(mix, _visible && !_onTape && service?.IsPlaying == true);
        _tape.Show(mix, _visible && _onTape && _showing == TapeFace.Tape && service?.IsPlaying == true);
        if (_onTape) _box.Show(mix);
        if (watching) _face.Show(mix, _visible && service?.IsPlaying == true);
        Become(watching);
        // Upright, the picture is above the tracks or the shelf. On its side, the phone has them side by side.
        const int full = ViewGroup.LayoutParams.MatchParent;
        var wide = Resources!.Configuration!.Orientation == Android.Content.Res.Orientation.Landscape;
        _body.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
        _deck.LayoutParameters = wide ? new LinearLayout.LayoutParams(0, full, 1)
            : new LinearLayout.LayoutParams(full, ViewGroup.LayoutParams.WrapContent);
        _middle.LayoutParameters = wide ? new LinearLayout.LayoutParams(0, full, 1) : new LinearLayout.LayoutParams(full, 0, 1);
        _deck.SetGravity(wide ? GravityFlags.CenterVertical : GravityFlags.Top);
        _walkman.Tallest = 0.38;
        _deck.Clickable = _deck.LongClickable = _deck.Focusable = !_onTape;
        _deck.ContentDescription = _onTape || mix is null ? null : Cassette.Title(mix);
        _title.Text = !_onTape ? "K7 Mix" : mix is { Title.Length: > 0 } ? mix.Title : System.IO.Path.GetFileNameWithoutExtension(service?.TapePath);
        _message.Text = error ?? "";
        _busy.Visibility = _onTape && mix is null && error is null ? ViewStates.Visible : ViewStates.Gone;
        _transport.Visibility = service?.Player is not null ? ViewStates.Visible : ViewStates.Gone;
        _tracks.Visibility = _onTape && error is null ? ViewStates.Visible : ViewStates.Gone;
        _shelf.Visibility = _onTape ? ViewStates.Gone : ViewStates.Visible;

        if (service?.Player is not null)
        {
            _play.Set(service.IsPlaying ? Resource.Drawable.pause : Resource.Drawable.play, service.IsPlaying ? "Pause" : "Play", Resource.Color.play);
            _repeat.Set(service.Repeat == RepeatMode.Track ? Resource.Drawable.repeat_one : Resource.Drawable.repeat,
                service.Repeat switch
                {
                    RepeatMode.Track => "Loop track",
                    RepeatMode.Off => "No loop",
                    _ => "Loop tape",
                },
                service.Repeat == RepeatMode.Off ? Resource.Color.faint : Resource.Color.ink);
            _plays.Set($"{service.LoopPlays}×", service.LoopPlays switch { 1 => "Play once", 2 => "Play twice", var n => $"Play {n} times" });
            // Only a tape with tracks to repeat has the choice.
            _plays.Visibility = service.Mix?.Tracks.Any(t => t.Loop) == true ? ViewStates.Visible : ViewStates.Gone;
        }

        var current = service?.Player?.Transport.DisplayedTrackIndex ?? -1;
        if (mix is not null && current >= 0)
        {
            _track.Text = mix.Tracks[current].Title;
            _side.Text = mix.SideLabelOf(current);
            ShowPosition();
        }

        if (_onTape)
        {
            if (_card.Show(mix)) _tracks.ScrollTo(0, 0);
            _card.Playing = service?.Player?.Transport.State is null or TransportState.Stopped ? -1 : current;
        }
        else
        {
            // The tape in the player stands above the shelf, not on it.
            _tapes = Library.Tapes().Where(f => mix is null || f.FullName != service?.TapePath).ToList();
            var state = string.Join("|", _tapes.Select(f => $"{f.FullName}{f.LastWriteTimeUtc.Ticks}"));
            if (state != _shelved) _shelf.Adapter = new Shelf(this, _tapes);
            _shelved = state;
        }
    }

    private void Pick()
    {
        var intent = new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("*/*")!
            .PutExtra(Intent.ExtraAllowMultiple, true);
        StartActivityForResult(intent, PickTape);
    }

    private void AskDelete(FileInfo tape) =>
        new AlertDialog.Builder(this)
            .SetTitle(System.IO.Path.GetFileNameWithoutExtension(tape.Name))!
            .SetPositiveButton("Delete", (_, _) =>
            {
                if (PlayerService.Current?.TapePath == tape.FullName) StopService(new Intent(this, typeof(PlayerService)));
                tape.Delete();
                Refresh();
            })!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Show();

    private static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    private int Dp(int v) => (int)(v * Resources!.DisplayMetrics!.Density + 0.5f);
    private ColorStateList Tint(int color) => ColorStateList.ValueOf(new Color(GetColor(color)));

    private LinearLayout Row()
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Dp(56));
        return row;
    }

    private static void Name(View v, string name)
    {
        v.ContentDescription = name;
        v.TooltipText = name;
    }

    private ImageButton Icon(int drawable, string name, Action tap)
    {
        var b = new ImageButton(this);
        b.SetImageResource(drawable);
        b.SetBackgroundResource(Android.Resource.Color.Transparent);
        b.ImageTintList = Tint(Resource.Color.ink);
        b.SetMinimumWidth(Dp(56));
        b.SetMinimumHeight(Dp(56));
        Name(b, name);
        b.Click += (_, _) => tap();
        return b;
    }

    /// <summary>A transport button: the icon with its name under it.</summary>
    private sealed class DeckButton : LinearLayout
    {
        private readonly MainActivity _owner;
        private readonly ImageView _icon;
        private readonly TextView _figure, _name;

        public DeckButton(MainActivity owner, Action tap) : base(owner)
        {
            _owner = owner;
            Orientation = Orientation.Vertical;
            SetGravity(GravityFlags.Center);
            _icon = new ImageView(owner);
            _name = new TextView(owner) { TextSize = 11, Gravity = GravityFlags.Center };
            _name.SetSingleLine(true);
            _name.SetPadding(0, owner.Dp(4), 0, 0);
            _name.SetTextColor(new Color(owner.GetColor(Resource.Color.faint)));
            _figure = new TextView(owner) { TextSize = 19, Gravity = GravityFlags.Center, Visibility = ViewStates.Gone };
            _figure.SetSingleLine(true);
            _figure.SetIncludeFontPadding(false);
            _figure.SetTypeface(null, TypefaceStyle.Bold);
            _figure.SetTextColor(new Color(owner.GetColor(Resource.Color.ink)));
            AddView(_icon);
            AddView(_figure, new LayoutParams(ViewGroup.LayoutParams.WrapContent, owner.Dp(28)));
            AddView(_name);
            Clickable = true;
            Focusable = true;
            Click += (_, _) => tap();
        }

        public void Set(int icon, string name, int colour = Resource.Color.ink)
        {
            _icon.SetImageResource(icon);
            _icon.ImageTintList = _owner.Tint(colour);
            _name.Text = name;
            ContentDescription = name;
        }

        /// <summary>A figure where the icon would be.</summary>
        public void Set(string figure, string name)
        {
            _icon.Visibility = ViewStates.Gone;
            _figure.Visibility = ViewStates.Visible;
            _figure.Text = figure;
            _name.Text = name;
            ContentDescription = name;
        }
    }

    /// <summary>The tapes on the phone, each in its own case.</summary>
    private sealed class Shelf(MainActivity owner, List<FileInfo> tapes) : BaseAdapter
    {
        public override int Count => tapes.Count;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View? convert, ViewGroup? parent)
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(tapes[position].Name);
            var cell = convert as LinearLayout;
            if (cell is null)
            {
                cell = new LinearLayout(owner) { Orientation = Orientation.Vertical };
                cell.AddView(new CaseView(owner));
                var under = new TextView(owner) { TextSize = 15, Gravity = GravityFlags.CenterHorizontal };
                under.SetPadding(0, owner.Dp(8), 0, 0);
                under.SetTextColor(new Color(owner.GetColor(Resource.Color.ink)));
                cell.AddView(under);
            }
            ((CaseView)cell.GetChildAt(0)!).Show(tapes[position]);
            ((TextView)cell.GetChildAt(1)!).Text = name;
            return cell;
        }
    }
}
