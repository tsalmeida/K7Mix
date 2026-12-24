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

/// <summary>Two pages in one window: the tapes, with the one in the player above them, and that tape with its tracks.</summary>
[Activity(Label = "K7 Mix", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataSchemes = ["content", "file"], DataMimeTypes = ["application/octet-stream", "application/zip", "application/x-k7m"])]
public sealed class MainActivity : Activity
{
    private const int PickTape = 1;

    private TextView _title = null!;
    private ImageButton _back = null!, _add = null!, _case = null!;
    private DeckButton _previous = null!, _play = null!, _stop = null!, _next = null!, _repeat = null!, _once = null!;
    private ListView _list = null!;
    private GridView _shelf = null!;
    private LinearLayout _deck = null!;
    private CassetteView _cassette = null!;
    private CaseView _insert = null!;
    private TextView _track = null!, _side = null!, _clock = null!;
    private ProgressBar _progress = null!;
    private bool _showCase;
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
        _cassette.Show(PlayerService.Current?.Mix, false);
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
        _onTape = true;
        if (PlayerService.Current?.TapePath != path || PlayerService.Current.Player is null) PlayerService.Open(this, path);
        Refresh();
    }

#pragma warning disable CA1422 // the predictive back callback needs Android 13; this works on all
    public override void OnBackPressed()
    {
        if (_onTape) { _onTape = false; Refresh(); }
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
        _case = Icon(Resource.Drawable.insert, "Case", () => { _showCase = !_showCase; Refresh(); });
        bar.AddView(_back);
        bar.AddView(_title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        bar.AddView(_case);
        bar.AddView(_add);
        root.AddView(bar);
        root.AddView(BuildDeck());

        var middle = new FrameLayout(this);
        _list = new ListView(this) { DividerHeight = 0 };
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
        middle.AddView(_list);
        middle.AddView(_shelf);
        middle.AddView(_message);
        middle.AddView(_busy, new FrameLayout.LayoutParams(Dp(48), Dp(48), GravityFlags.Center));
        root.AddView(middle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));

        _transport = Row();
        _transport.SetGravity(GravityFlags.Center);
        _transport.SetBackgroundColor(new Color(GetColor(Resource.Color.raised)));
        _previous = new DeckButton(this, () => PlayerService.Current?.Player?.Previous());
        _play = new DeckButton(this, () => PlayerService.Current?.Toggle());
        _stop = new DeckButton(this, () => PlayerService.Current?.Stop());
        _next = new DeckButton(this, () => PlayerService.Current?.Player?.Next());
        _repeat = new DeckButton(this, () => PlayerService.Current?.CycleRepeat());
        _once = new DeckButton(this, () => PlayerService.Current?.ToggleOnce());
        _previous.Set(Resource.Drawable.previous, "Previous");
        _stop.Set(Resource.Drawable.stop, "Stop");
        _next.Set(Resource.Drawable.next, "Next");
        foreach (var b in new[] { _previous, _play, _stop, _next, _repeat, _once })
            _transport.AddView(b, new LinearLayout.LayoutParams(0, Dp(72), 1));
        root.AddView(_transport);
        return root;
    }

    /// <summary>The cassette (or its case), the track that is playing and how far it is.</summary>
    private View BuildDeck()
    {
        _deck = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _deck.SetPadding(Dp(16), Dp(4), Dp(16), Dp(8));
        _cassette = new CassetteView(this, 0.4);
        _insert = new CaseView(this, 0.4);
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
        foreach (var v in new View[] { _cassette, _insert, _track, _progress, under }) _deck.AddView(v);
        _deck.Click += (_, _) => { _onTape = true; Refresh(); };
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
        _clock.Text = $"{Clock(at)} / {Clock(of)}";
    }

    private void Refresh()
    {
        var service = PlayerService.Current;
        if (_onTape && service?.TapePath is null && service is not null) _onTape = false;
        var mix = service?.Mix;
        var showCase = _onTape && _showCase;
        var error = _onTape ? service?.Error : null;

        _back.Visibility = _onTape ? ViewStates.Visible : ViewStates.Gone;
        _add.Visibility = _onTape ? ViewStates.Gone : ViewStates.Visible;
        _case.Visibility = !_onTape || mix is null ? ViewStates.Gone : ViewStates.Visible;
        _case.SetImageResource(_showCase ? Resource.Drawable.cassette : Resource.Drawable.insert);
        Name(_case, _showCase ? "Cassette" : "Case");
        _deck.Visibility = mix is null ? ViewStates.Gone : ViewStates.Visible;
        _cassette.Visibility = showCase ? ViewStates.Gone : ViewStates.Visible;
        _insert.Visibility = showCase ? ViewStates.Visible : ViewStates.Gone;
        _cassette.Show(mix, _visible && !showCase && service?.IsPlaying == true);
        _insert.Show(mix);
        // On its side the phone is too low for the whole cassette and the shelf under it.
        _cassette.Tallest = !_onTape && Resources!.Configuration!.Orientation == Android.Content.Res.Orientation.Landscape ? 0.15 : 0.4;
        _deck.Clickable = _deck.LongClickable = _deck.Focusable = !_onTape;
        _deck.ContentDescription = _onTape || mix is null ? null : Cassette.Title(mix);
        _title.Text = !_onTape ? "K7 Mix" : mix is { Title.Length: > 0 } ? mix.Title : System.IO.Path.GetFileNameWithoutExtension(service?.TapePath);
        _message.Text = error ?? "";
        _busy.Visibility = _onTape && mix is null && error is null ? ViewStates.Visible : ViewStates.Gone;
        _transport.Visibility = service?.Player is not null ? ViewStates.Visible : ViewStates.Gone;
        _list.Visibility = _onTape && error is null ? ViewStates.Visible : ViewStates.Gone;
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
            _once.Set(service.PlayLoopsOnce ? Resource.Drawable.once : Resource.Drawable.twice, service.PlayLoopsOnce ? "Play once" : "Play twice");
            // Only a tape with tracks to repeat has the choice.
            _once.Visibility = service.Mix?.Tracks.Any(t => t.Loop) == true ? ViewStates.Visible : ViewStates.Gone;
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
            var twice = service?.PlayLoopsOnce == false;
            Show(mix?.Tracks.Select((t, i) => (t.Title, Clock(t.Duration) + (t.Loop && twice ? " × 2" : ""), i == current)).ToList() ?? [], current);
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

    private void Show(List<(string Text, string Side, bool Current)> rows, int reveal)
    {
        if (_list.Adapter is Rows same && same.Count == rows.Count) same.Set(rows);
        else _list.Adapter = new Rows(this, rows);
        if (reveal >= 0 && (reveal < _list.FirstVisiblePosition || reveal > _list.LastVisiblePosition))
            _list.SetSelection(Math.Max(0, reveal - 2));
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
        private readonly TextView _name;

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
            AddView(_icon);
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
    }

    /// <summary>The tapes on the phone, each as its own cassette.</summary>
    private sealed class Shelf(MainActivity owner, List<FileInfo> tapes) : BaseAdapter
    {
        private readonly MixDocument?[] _mixes = new MixDocument?[tapes.Count];
        public override int Count => tapes.Count;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View? convert, ViewGroup? parent)
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(tapes[position].Name);
            var mix = _mixes[position] ??= K7mPackage.Peek(tapes[position].FullName) ?? new MixDocument { Title = name };
            var cell = convert as LinearLayout;
            if (cell is null)
            {
                cell = new LinearLayout(owner) { Orientation = Orientation.Vertical };
                cell.AddView(new CassetteView(owner));
                var under = new TextView(owner) { TextSize = 15, Gravity = GravityFlags.CenterHorizontal };
                under.SetPadding(0, owner.Dp(8), 0, 0);
                under.SetTextColor(new Color(owner.GetColor(Resource.Color.ink)));
                cell.AddView(under);
            }
            ((CassetteView)cell.GetChildAt(0)!).Show(mix, false);
            ((TextView)cell.GetChildAt(1)!).Text = name;
            return cell;
        }
    }

    private sealed class Rows(MainActivity owner, List<(string Text, string Side, bool Current)> rows) : BaseAdapter
    {
        private List<(string Text, string Side, bool Current)> _rows = rows;
        public override int Count => _rows.Count;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;

        public void Set(List<(string Text, string Side, bool Current)> next)
        {
            if (_rows.SequenceEqual(next)) return;
            _rows = next;
            NotifyDataSetChanged();
        }

        public override View GetView(int position, View? convert, ViewGroup? parent)
        {
            var row = convert as LinearLayout;
            if (row is null)
            {
                row = owner.Row();
                row.SetPadding(owner.Dp(20), owner.Dp(6), owner.Dp(20), owner.Dp(6));
                row.AddView(new TextView(owner) { TextSize = 17 }, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
                row.AddView(new TextView(owner) { TextSize = 13 });
            }
            var (text, side, current) = _rows[position];
            var name = (TextView)row.GetChildAt(0)!;
            var extra = (TextView)row.GetChildAt(1)!;
            name.Text = text;
            name.SetTypeface(null, current ? TypefaceStyle.Bold : TypefaceStyle.Normal);
            name.SetTextColor(new Color(owner.GetColor(current ? Resource.Color.play : Resource.Color.ink)));
            extra.Text = side;
            extra.SetTextColor(new Color(owner.GetColor(Resource.Color.faint)));
            return row;
        }
    }
}
