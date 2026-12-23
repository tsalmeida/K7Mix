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

/// <summary>Two pages in one window: the tapes, and the tape that is open.</summary>
[Activity(Label = "K7 Mix", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataSchemes = ["content", "file"], DataMimeTypes = ["application/octet-stream", "application/zip", "application/x-k7m"])]
public sealed class MainActivity : Activity
{
    private const int PickTape = 1;

    private TextView _title = null!;
    private ImageButton _back = null!, _add = null!, _previous = null!, _play = null!, _next = null!, _repeat = null!;
    private ListView _list = null!;
    private TextView _message = null!;
    private LinearLayout _transport = null!;
    private ProgressBar _busy = null!;
    private bool _onTape;
    private List<FileInfo> _tapes = [];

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
        Refresh();
    }

    protected override void OnPause()
    {
        PlayerService.Changed -= Refresh;
        base.OnPause();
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
        bar.AddView(_back);
        bar.AddView(_title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        bar.AddView(_add);
        root.AddView(bar);

        var middle = new FrameLayout(this);
        _list = new ListView(this) { DividerHeight = 0 };
        _list.ItemClick += (_, e) => { if (!_onTape) OpenTape(_tapes[e.Position].FullName); };
        _list.ItemLongClick += (_, e) => { if (!_onTape) AskDelete(_tapes[e.Position]); };
        _message = new TextView(this) { Gravity = GravityFlags.Center, TextSize = 16 };
        _message.SetPadding(Dp(24), Dp(24), Dp(24), Dp(24));
        _busy = new ProgressBar(this);
        middle.AddView(_list);
        middle.AddView(_message);
        middle.AddView(_busy, new FrameLayout.LayoutParams(Dp(48), Dp(48), GravityFlags.Center));
        root.AddView(middle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));

        _transport = Row();
        _transport.SetGravity(GravityFlags.Center);
        _transport.SetBackgroundColor(new Color(GetColor(Resource.Color.raised)));
        _previous = Icon(Resource.Drawable.previous, "Previous", () => PlayerService.Current?.Player?.Previous());
        _play = Icon(Resource.Drawable.play, "Play", () => PlayerService.Current?.Toggle());
        _play.ImageTintList = Tint(Resource.Color.play);
        _next = Icon(Resource.Drawable.next, "Next", () => PlayerService.Current?.Player?.Next());
        _repeat = Icon(Resource.Drawable.repeat, "Loop the tape", () => PlayerService.Current?.CycleRepeat());
        foreach (var b in new[] { _previous, _play, _next, _repeat })
            _transport.AddView(b, new LinearLayout.LayoutParams(0, Dp(64), 1));
        root.AddView(_transport);
        return root;
    }

    private void Refresh()
    {
        var service = PlayerService.Current;
        if (_onTape && service?.TapePath is null && service is not null) _onTape = false;
        var mix = _onTape ? service?.Mix : null;
        var error = _onTape ? service?.Error : null;

        _back.Visibility = _onTape ? ViewStates.Visible : ViewStates.Gone;
        _add.Visibility = _onTape ? ViewStates.Gone : ViewStates.Visible;
        _title.Text = !_onTape ? "K7 Mix" : mix is { Title.Length: > 0 } ? mix.Title : System.IO.Path.GetFileNameWithoutExtension(service?.TapePath);
        _message.Text = error ?? "";
        _busy.Visibility = _onTape && mix is null && error is null ? ViewStates.Visible : ViewStates.Gone;
        _transport.Visibility = service?.Player is not null ? ViewStates.Visible : ViewStates.Gone;
        _list.Visibility = error is null ? ViewStates.Visible : ViewStates.Gone;

        if (service?.Player is not null)
        {
            _play.SetImageResource(service.IsPlaying ? Resource.Drawable.pause : Resource.Drawable.play);
            Name(_play, service.IsPlaying ? "Pause" : "Play");
            _repeat.SetImageResource(service.Repeat == RepeatMode.Track ? Resource.Drawable.repeat_one : Resource.Drawable.repeat);
            _repeat.ImageTintList = Tint(service.Repeat == RepeatMode.Off ? Resource.Color.faint : Resource.Color.ink);
            Name(_repeat, service.Repeat switch
            {
                RepeatMode.Track => "Loop this track",
                RepeatMode.Off => "No loop",
                _ => "Loop the tape",
            });
        }

        if (_onTape)
        {
            var current = service?.Player?.Transport.DisplayedTrackIndex ?? -1;
            Show(mix?.Tracks.Select((t, i) => (t.Title, Clock(t.Duration), i == current)).ToList() ?? [], current);
        }
        else
        {
            _tapes = Library.Tapes();
            Show(_tapes.Select(f => (System.IO.Path.GetFileNameWithoutExtension(f.Name), $"{f.Length / 1_048_576.0:0.#} MB",
                f.FullName == service?.TapePath)).ToList(), -1);
        }
    }

    private void Show(List<(string Text, string Side, bool Current)> rows, int reveal)
    {
        if (_list.Adapter is Rows same && same.Tape == _onTape && same.Count == rows.Count) same.Set(rows);
        else _list.Adapter = new Rows(this, _onTape, rows);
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

    private sealed class Rows(MainActivity owner, bool tape, List<(string Text, string Side, bool Current)> rows) : BaseAdapter
    {
        private List<(string Text, string Side, bool Current)> _rows = rows;
        public bool Tape { get; } = tape;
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
