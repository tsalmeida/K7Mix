using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using K7Mix.Core;

namespace K7Mix.Views;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private MixDocument _mix = new();
    private MixPlayer? _player;
    private MediaKeyListener? _mediaKeys;
    private TransportState _sessionState;
    private string? _sessionTitle;
    private RepeatMode _repeat = RepeatMode.Tape;
    private string? _packagePath;
    private int _suppressDepth;

    /// <summary>An opened tape shows its printed track list; the list that edits is a button away.</summary>
    private bool _editingTracks = true;
    private readonly ObservableCollection<TrackRow> _trackRows = [];

    private readonly DispatcherTimer _tick = new()
    {
        Interval = TimeSpan.FromMilliseconds(100),
    };

    /// <summary>
    /// The track the right-hand editors currently hold the text of. Avalonia raises
    /// TextChanged from a queued dispatcher operation, so a field edit can arrive
    /// after the selection has already moved on; writing back through this instead
    /// of the live selection keeps the text with the track it was typed for.
    /// </summary>
    private MixTrack? _editingTrack;

    private bool Suppressed => _suppressDepth > 0;

    /// <summary>
    /// Suppresses the editor write-back handlers for the duration of the scope.
    /// Must nest: these blocks re-enter each other, and a plain bool cleared on
    /// exit would strip the guard from the caller that is still running.
    /// </summary>
    private IDisposable Suppress()
    {
        _suppressDepth++;
        return new SuppressScope(this);
    }

    private sealed class SuppressScope(MainWindow owner) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            owner._suppressDepth--;
        }
    }

    public MainWindow() : this([]) { }

    public MainWindow(string?[] args)
    {
        InitializeComponent();
#if COMPANIONKIT
        Tekhnexos.CompanionKit.Vim.SetEnable(DescriptionBox, true);
#endif
        StatusText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
                StatusBar.IsVisible = !string.IsNullOrWhiteSpace(StatusText.Text);
        };
        FontBox.ItemsSource = CassetteFont.All.Select(f => f.DisplayName).ToList();
        TrackPartBox.ItemsSource = Enum.GetValues<TrackPart>();
        TransitionKindBox.ItemsSource = new[] { "none", "crossfade", "fadeout", "silence" };
        TrackList.ItemsSource = _trackRows;
        BoxPicture.KeyPressed += key =>
        {
            switch (key)
            {
                case WalkmanKey.Stop: OnStopClick(null, null!); break;
                case WalkmanKey.Play: OnPlayPauseClick(null, null!); break;
                case WalkmanKey.Previous: OnPreviousClick(null, null!); break;
                case WalkmanKey.Next: OnNextClick(null, null!); break;
                default: ShowFace(TapeFace.Case); break; // eject
            }
        };
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        Opened += (_, _) =>
        {
            Bind();
            // Before a tape starts, so the system's media session hears of it.
            _mediaKeys = new MediaKeyListener(this, MediaSessionOpen);
            _mediaKeys.Pressed += OnMediaKey;
            if (args.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) is { } startup) OpenFile(startup);
            Program.HandOver?.Deliver(path => Dispatcher.UIThread.Post(() => OpenFile(path)));
        };
        _tick.Tick += OnTick;
        Closed += (_, _) =>
        {
            _tick.Stop();
            _mediaKeys?.Dispose();
            _player?.Dispose();
        };
    }

    /// <summary>A file the app was started with, or one double-clicked while it runs.</summary>
    private void OpenFile(string path)
    {
        if (!File.Exists(path)) StatusText.Text = $"{Path.GetFileName(path)} was not found.";
        else if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) ImportMarkdown(path);
        else if (path.EndsWith(".k7m", StringComparison.OrdinalIgnoreCase)) OpenPackage(path);
    }

    private async Task<IStorageFolder?> StartIn(string? folder) =>
        PickerFolder.Nearest(folder) is { } start ? await StorageProvider.TryGetFolderFromPathAsync(start) : null;

    private void Bind()
    {
        using (Suppress())
        {
            TitleBox.Text = _mix.Title;
            DescriptionBox.Text = _mix.Description;
            SourceBox.Text = _mix.SourceUrl;
            LicenseBox.Text = _mix.License;
            SideABox.Text = _mix.SideALabel;
            SideBBox.Text = _mix.SideBLabel;
            SideBStartBox.Text = _mix.SideBStartTrack?.ToString() ?? "";
            FontBox.SelectedItem = _mix.Appearance.Font.DisplayName;
            TapeColorBox.Text = _mix.Appearance.TapeColor.ToHex();
            StickerColorBox.Text = _mix.Appearance.StickerColor.ToHex();
            TextColorBox.Text = _mix.Appearance.TextColor.ToHex();
            RebuildTracks();
            BoxPicture.Apply(_mix, now: true);
        }
        UpdateStatus();
        BindSelectedTrack();
        ShowTracks();
        ShowRepeat();
        ShowPlays();
        UpdateNowPlaying();
    }

    private void RebuildTracks()
    {
        BoxPicture.Apply(_mix, now: false); // its back lists them
        // Refresh the rows in place. Assigning TrackList.ItemsSource here would reset
        // the selection model and raise SelectionChanged, which lands in
        // BindSelectedTrack, rewrites the editors, and comes back through TextChanged
        // to whichever handler called this — a loop that pegs the UI thread and leaks
        // until the process is killed.
        var selected = TrackList.SelectedIndex;
        while (_trackRows.Count > _mix.Tracks.Count)
            _trackRows.RemoveAt(_trackRows.Count - 1);
        for (var i = 0; i < _mix.Tracks.Count; i++)
        {
            var text = FormatTrackRow(i);
            if (i < _trackRows.Count)
                _trackRows[i].Text = text;
            else
                _trackRows.Add(new TrackRow(text));
        }
        if (selected >= 0 && selected < _mix.Tracks.Count && TrackList.SelectedIndex != selected)
            TrackList.SelectedIndex = selected;
        PrintedCard.Apply(_mix);
    }

    private void OnEditTracksClick(object? sender, RoutedEventArgs e)
    {
        _editingTracks = !_editingTracks;
        ShowTracks();
    }

    private void ShowTracks()
    {
        TrackTools.IsVisible = TrackList.IsVisible = TrackSection.IsVisible = _editingTracks;
        PrintedTracks.IsVisible = !_editingTracks;
        EditTracksIcon.Text = _editingTracks ? Icons.Card : Icons.Edit;
        var name = _editingTracks ? "Track list" : "Edit tracks";
        ToolTip.SetTip(EditTracksButton, name);
        Avalonia.Automation.AutomationProperties.SetName(EditTracksButton, name);
    }

    /// <summary>The case, the tape, the Walkman, and round again.</summary>
    private void OnBoxClick(object? sender, RoutedEventArgs e) => ShowFace(BoxPicture.Face.Next(TapeArt.HasWalkman));

    private void ShowFace(TapeFace face)
    {
        BoxPicture.Face = face;
        Avalonia.Automation.AutomationProperties.SetName(BoxButton, face.Next(TapeArt.HasWalkman).ToString());
    }

    private string FormatTrackRow(int i)
    {
        var t = _mix.Tracks[i];
        var side = _mix.SideOf(i) == 0 ? "A" : "B";
        var code = string.IsNullOrWhiteSpace(t.Codename) ? "" : $" · {t.Codename}";
        var loop = t.Loop ? " ×2" : "";
        var midi = t.IsMidi ? " · MIDI" : t.IsSpatial ? " · Binaural" : "";
        // The transition is drawn pointing in, because that is the track it belongs
        // to. On the loop's first track the arrow curls back: it is the loop to the start.
        var arrow = i == _mix.LoopRange.First ? "↩" : "←";
        var part = t.Part == TrackPart.Main ? "" : $" · {t.Part}";
        return $"{i + 1}. [{side}] {t.Title}{code}{part}{midi}{loop}  " +
               $"{MixValidator.FormatMinutes(t.Duration)}  {arrow} {t.TransitionIn.ToToken()}";
    }

    private MixTrack? SelectedTrack()
    {
        var i = TrackList.SelectedIndex;
        if (i < 0 || i >= _mix.Tracks.Count) return null;
        return _mix.Tracks[i];
    }

    private void BindSelectedTrack()
    {
        using var _ = Suppress();
        var track = SelectedTrack();
        _editingTrack = track;
        TrackTitleBox.Text = track?.Title ?? "";
        TrackCodenameBox.Text = track?.Codename ?? "";
        TrackLicenseBox.Text = track?.License ?? "";
        TrackSourceBox.Text = track?.Source ?? "";
        TrackAudioPathText.Text = track?.OriginalSourcePath is { } p
            ? Path.GetFileName(p)
            : track is null ? "" : "(no audio file set)";
        var audioPath = track?.OriginalSourcePath;
        var audioExists = audioPath is not null && File.Exists(audioPath);
        AudioOpenButton.IsEnabled = audioExists;
        AudioFolderButton.IsEnabled = audioExists;
        TrackLoopBox.IsChecked = track?.Loop ?? false;
        TrackLoopBox.IsEnabled = track?.Part != TrackPart.Outro && track?.Part != TrackPart.Intro;
        TrackPartBox.SelectedItem = track?.Part ?? TrackPart.Main;
        TrackMidiBox.IsVisible = track is not null && MixTrack.IsMidiFile(track.OriginalSourcePath);
        TrackMidiBox.IsChecked = track?.IsMidi ?? false;
        TransitionKindBox.SelectedItem = track?.TransitionIn.Kind switch
        {
            TransitionKind.Crossfade => "crossfade",
            TransitionKind.FadeOut => "fadeout",
            TransitionKind.Silence => "silence",
            _ => "none",
        };
        TransitionDurationBox.Text = track is null || track.TransitionIn.IsInstant
            ? ""
            : track.TransitionIn.Duration.TotalSeconds.ToString("0.###");
        TransitionHintText.Text = track is null
            ? ""
            : TrackList.SelectedIndex == _mix.LoopRange.First
                ? "Loops back from the last track."
                : "";
    }

    private void ReadMetadata()
    {
        if (Suppressed) return;
        _mix.Title = TitleBox.Text ?? "";
        _mix.Description = DescriptionBox.Text ?? "";
        _mix.SourceUrl = SourceBox.Text ?? "";
        _mix.License = LicenseBox.Text ?? "";
        _mix.SideALabel = SideABox.Text ?? "";
        _mix.SideBLabel = SideBBox.Text ?? "";
        if (int.TryParse(SideBStartBox.Text, out var n) && n >= 1)
            _mix.SideBStartTrack = n;
        else
            _mix.SideBStartTrack = null;
        if (HexColor.TryParse(TapeColorBox.Text, out var tape)) _mix.Appearance.TapeColor = tape;
        if (HexColor.TryParse(StickerColorBox.Text, out var sticker)) _mix.Appearance.StickerColor = sticker;
        if (HexColor.TryParse(TextColorBox.Text, out var text)) _mix.Appearance.TextColor = text;
        BoxPicture.Apply(_mix, now: false);
        RebuildTracks();
        UpdateStatus();
    }

    private void OnMetadataChanged(object? sender, TextChangedEventArgs e) => ReadMetadata();

    private void OnFontChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Suppressed) return;
        if (FontBox.SelectedItem is string name && CassetteFont.TryParse(name, out var font))
        {
            _mix.Appearance.Font = font;
            BoxPicture.Apply(_mix, now: true);
            PrintedCard.Apply(_mix);
        }
    }

    private void OnTrackSelected(object? sender, SelectionChangedEventArgs e) => BindSelectedTrack();

    private void OnTrackFieldsChanged(object? sender, TextChangedEventArgs e)
    {
        if (Suppressed) return;
        var track = _editingTrack;
        if (track is null) return;
        track.Title = TrackTitleBox.Text ?? "";
        track.Codename = TrackCodenameBox.Text ?? "";
        track.License = TrackLicenseBox.Text ?? "";
        track.Source = TrackSourceBox.Text ?? "";
        RebuildTracks();
        UpdateStatus();
    }

    private void OnTrackLoopChanged(object? sender, RoutedEventArgs e)
    {
        if (Suppressed) return;
        var track = _editingTrack;
        if (track is null) return;
        track.Loop = TrackLoopBox.IsChecked == true;
        RebuildTracks();
        ShowPlays();
        UpdateStatus();
        UpdateNowPlaying();
    }

    /// <summary>An intro or an outro is outside the loop, so it plays once.</summary>
    private void OnTrackPartChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Suppressed) return;
        var track = _editingTrack;
        if (track is null || TrackPartBox.SelectedItem is not TrackPart part || part == track.Part) return;
        track.Part = part;
        if (part != TrackPart.Main) track.Loop = false;
        RebuildTracks();
        BindSelectedTrack();
        ShowPlays();
        UpdateStatus();
        UpdateNowPlaying();
    }

    /// <summary>
    /// A MIDI file is kept as MIDI unless this is unticked; then it is rendered by
    /// the same piano and packed as Ogg, for players that only read audio tapes.
    /// </summary>
    private void OnTrackMidiChanged(object? sender, RoutedEventArgs e)
    {
        if (Suppressed) return;
        var track = _editingTrack;
        if (track is null || !MixTrack.IsMidiFile(track.OriginalSourcePath)) return;
        if (TrackMidiBox.IsChecked == true)
        {
            track.Kind = TrackKind.Midi;
            track.Synth = KacPiano.Id;
        }
        else
        {
            track.Kind = TrackKind.Audio;
            track.Synth = null;
        }
        _player?.Dispose();
        _player = null;
        RebuildTracks();
        UpdateStatus();
    }

    private void OnTransitionChanged(object? sender, SelectionChangedEventArgs e) => ApplyTransition();

    private void OnTransitionDurationChanged(object? sender, TextChangedEventArgs e) => ApplyTransition();

    private void ApplyTransition()
    {
        if (Suppressed) return;
        var track = _editingTrack;
        if (track is null) return;
        var index = _mix.Tracks.IndexOf(track);
        if (index < 0) return; // the edited track was removed before this event arrived
        var kindToken = TransitionKindBox.SelectedItem as string ?? "none";
        var durationText = TransitionDurationBox.Text ?? "";
        try
        {
            if (kindToken == "none")
                track.TransitionIn = TrackTransition.None;
            else
                track.TransitionIn = TransitionParser.Parse($"{kindToken} {durationText}s", index);
        }
        catch (MixValidationException)
        {
            // Keep typing.
        }
        RebuildTracks();
        UpdateStatus();
    }

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        _player?.Dispose();
        _player = null;
        _mix = new MixDocument();
        _packagePath = null;
        _editingTracks = true;
        Bind();
        StatusText.Text = "";
    }

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Tekhnexos Markdown",
            SuggestedStartLocation = await StartIn(_settings.PickerFolders.GetValueOrDefault("markdown")),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }],
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null) return;
        _settings.RememberFolder("markdown", path);
        ImportMarkdown(path);
    }

    private void ImportMarkdown(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(path) ?? "";
            var result = MarkdownImporter.Import(File.ReadAllText(path), folder);
            foreach (var track in result.Document.Tracks)
            {
                try { track.UseSource(track.OriginalSourcePath!, FfmpegAudioEncoder.ProbeDuration); }
                catch (Exception ex)
                {
                    result.Issues.Error($"Could not read '{track.Title}': {ex.Message}");
                }
            }
            _player?.Dispose();
            _player = null;
            _mix = result.Document;
            _packagePath = null;
            _editingTracks = true;
            Bind();
            StatusText.Text = result.Issues.Items.Count == 0
                ? $"Imported {Path.GetFileName(path)}."
                : result.Issues.ToString().Replace(Environment.NewLine, " · ");
        }
        catch (Exception ex)
        {
            AppLog.Error("Import Markdown", ex);
            StatusText.Text = ex.Message;
        }
    }

    /// <summary>Ctrl+O and Ctrl+S, taken before the box being typed in can have them.</summary>
    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || e.Key is not (Key.O or Key.S)) return;
        e.Handled = true;
        if (e.Key == Key.O) OnOpenClick(sender, e);
        else SaveEdits();
    }

    /// <summary>Saves into the tape's own file once that is confirmed. One with no file yet asks for a place, as the button does.</summary>
    private async void SaveEdits()
    {
        if (_mix.Locked || string.IsNullOrWhiteSpace(_packagePath))
        {
            OnSaveClick(null, null!);
            return;
        }
        var (mix, path) = (_mix, _packagePath);
        if (await ConfirmWindow.AskAsync(this, $"Save edits to {Path.GetFileName(path)}?", "Save", "Cancel") && ReferenceEquals(mix, _mix))
            Save(path, lockedCopy: false);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open .k7m",
            SuggestedStartLocation = await StartIn(_settings.LastFolder),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("K7 Mix") { Patterns = ["*.k7m"] }],
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is not null) OpenPackage(path);
    }

    /// <summary>Opens a tape and plays it, in place of the one that was playing. One that cannot be read leaves that one alone.</summary>
    private void OpenPackage(string path)
    {
        try
        {
            var extractFolder = Path.Combine(AppPaths.UserDataDirectory, "open", Guid.NewGuid().ToString("N"));
            var mix = K7mPackage.Load(path, extractFolder);
            _player?.Dispose();
            _player = null;
            _mix = mix;
            _packagePath = path;
            _settings.Remember(path);
            _editingTracks = false;
            Bind();
            StatusText.Text = _mix.Locked
                ? "This mix is locked."
                : "";
            OnPlayPauseClick(null, null!);
        }
        catch (Exception ex)
        {
            AppLog.Error("Open package", ex);
            StatusText.Text = ex.Message;
        }
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_mix.Locked)
        {
            StatusText.Text = "This mix is locked.";
            return;
        }
        await SaveAsync(lockedCopy: false);
    }

    private async void OnSaveLockedClick(object? sender, RoutedEventArgs e)
    {
        await SaveAsync(lockedCopy: true);
    }

    private async Task SaveAsync(bool lockedCopy)
    {
        ReadMetadata();
        if (!MixValidator.CanExport(_mix, out var issues))
        {
            StatusText.Text = issues.ToString().Replace(Environment.NewLine, " · ");
            return;
        }

        var suggested = lockedCopy
            ? Path.GetFileNameWithoutExtension(_packagePath ?? _mix.Title) + ".locked.k7m"
            : Path.GetFileName(_packagePath) ?? Sanitize(_mix.Title) + ".k7m";

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = lockedCopy ? "Save locked copy" : "Save mix",
            SuggestedStartLocation = await StartIn(_packagePath is null ? _settings.LastFolder : Path.GetDirectoryName(_packagePath)),
            SuggestedFileName = suggested,
            FileTypeChoices = [new FilePickerFileType("K7 Mix") { Patterns = ["*.k7m"] }],
        });
        if (file?.TryGetLocalPath() is { } path) Save(path, lockedCopy);
    }

    private void Save(string path, bool lockedCopy)
    {
        ReadMetadata();
        if (!MixValidator.CanExport(_mix, out var issues))
        {
            StatusText.Text = issues.ToString().Replace(Environment.NewLine, " · ");
            return;
        }
        try
        {
            foreach (var track in _mix.Tracks)
            {
                if (track.Duration <= TimeSpan.Zero && track.OriginalSourcePath is not null)
                    track.Duration = FfmpegAudioEncoder.ProbeDuration(track.OriginalSourcePath);
            }
            K7mPackage.Save(_mix, path, lockedCopy, new FfmpegAudioEncoder());
            if (!lockedCopy)
            {
                _packagePath = path;
                _settings.Remember(path);
            }
            StatusText.Text = lockedCopy
                ? $"Wrote locked copy {Path.GetFileName(path)}."
                : $"Saved {Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            AppLog.Error("Save", ex);
            StatusText.Text = ex.Message;
        }
    }

    private async void OnPrintClick(object? sender, RoutedEventArgs e)
    {
        ReadMetadata();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Print",
            SuggestedStartLocation = await StartIn(_packagePath is null ? _settings.LastFolder : Path.GetDirectoryName(_packagePath)),
            SuggestedFileName = Sanitize(_mix.Title) + " - print.pdf",
            FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
        });
        var path = file?.TryGetLocalPath();
        if (path is null) return;
        try
        {
            var mix = _mix.Clone();
            await File.WriteAllBytesAsync(path, await Task.Run(() => CassetteBox.Pdf(mix)));
            StatusText.Text = $"Wrote {Path.GetFileName(path)} at actual size.";
        }
        catch (Exception ex)
        {
            AppLog.Error("Print", ex);
            StatusText.Text = ex.Message;
        }
    }

    private async void OnAddTracksClick(object? sender, RoutedEventArgs e)
    {
        if (_mix.Locked) { StatusText.Text = "Locked mixes cannot be edited."; return; }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add audio",
            SuggestedStartLocation = await StartIn(_settings.PickerFolders.GetValueOrDefault("audio")),
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Audio") { Patterns = ["*.wav", "*.mp3", "*.flac", "*.ogg", "*.oga", "*.mid", "*.midi", "*.k7s"] },
            ],
        });
        foreach (var file in files)
        {
            var path = file.TryGetLocalPath();
            if (path is null) continue;
            _settings.RememberFolder("audio", path);
            if (!FfmpegAudioEncoder.IsSupportedExtension(path))
            {
                StatusText.Text = $"Unsupported file: {Path.GetFileName(path)}";
                continue;
            }
            try
            {
                var track = new MixTrack { Title = Path.GetFileNameWithoutExtension(path) };
                track.UseSource(path, FfmpegAudioEncoder.ProbeDuration);
                _mix.Tracks.Add(track);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"{Path.GetFileName(path)}: {ex.Message}";
            }
        }
        RebuildTracks();
        UpdateStatus();
    }

    private async void OnSetAudioFileClick(object? sender, RoutedEventArgs e)
    {
        if (_mix.Locked) { StatusText.Text = "Locked mixes cannot be edited."; return; }
        var track = SelectedTrack();
        if (track is null) { StatusText.Text = "Select a track first."; return; }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Set audio file for selected track",
            SuggestedStartLocation = await StartIn(_settings.PickerFolders.GetValueOrDefault("audio")),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Audio") { Patterns = ["*.wav", "*.mp3", "*.flac", "*.ogg", "*.oga", "*.mid", "*.midi", "*.k7s"] },
            ],
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null) return;
        _settings.RememberFolder("audio", path);
        if (!FfmpegAudioEncoder.IsSupportedExtension(path))
        {
            StatusText.Text = $"Unsupported file: {Path.GetFileName(path)}";
            return;
        }
        try
        {
            track.UseSource(path, FfmpegAudioEncoder.ProbeDuration);
            if (string.IsNullOrWhiteSpace(track.Title))
                track.Title = Path.GetFileNameWithoutExtension(path);
            BindSelectedTrack();
            RebuildTracks();
            UpdateStatus();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"{Path.GetFileName(path)}: {ex.Message}";
        }
    }

    private void OnOpenTrackAudioClick(object? sender, RoutedEventArgs e)
    {
        var path = SelectedTrack()?.OriginalSourcePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try
        {
            ShellOpen.Path(path);
        }
        catch (Exception ex)
        {
            AppLog.Error("Opening audio file", ex);
            StatusText.Text = ex.Message;
        }
    }

    private void OnOpenTrackAudioFolderClick(object? sender, RoutedEventArgs e)
    {
        var path = SelectedTrack()?.OriginalSourcePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try
        {
            ShellOpen.ContainingFolder(path);
        }
        catch (Exception ex)
        {
            AppLog.Error("Opening audio file folder", ex);
            StatusText.Text = ex.Message;
        }
    }

    private void OnMoveUpClick(object? sender, RoutedEventArgs e)
    {
        if (_mix.Locked) return;
        var i = TrackList.SelectedIndex;
        if (i <= 0) return;
        _mix.MoveTrack(i, i - 1);
        RebuildTracks();
        TrackList.SelectedIndex = i - 1;
        UpdateStatus();
    }

    private void OnMoveDownClick(object? sender, RoutedEventArgs e)
    {
        if (_mix.Locked) return;
        var i = TrackList.SelectedIndex;
        if (i < 0 || i >= _mix.Tracks.Count - 1) return;
        _mix.MoveTrack(i, i + 1);
        RebuildTracks();
        TrackList.SelectedIndex = i + 1;
        UpdateStatus();
    }

    private void OnRemoveTrackClick(object? sender, RoutedEventArgs e)
    {
        if (_mix.Locked) return;
        var i = TrackList.SelectedIndex;
        if (i < 0) return;
        _mix.Tracks.RemoveAt(i);
        RebuildTracks();
        ShowPlays();
        UpdateStatus();
    }

    private void OnSideBHereClick(object? sender, RoutedEventArgs e)
    {
        if (_mix.Locked) return;
        var i = TrackList.SelectedIndex;
        if (i < 0) return;
        _mix.SideBStartTrack = i + 1;
        SideBStartBox.Text = _mix.SideBStartTrack.ToString();
        RebuildTracks();
    }

    private async void OnFrontArtClick(object? sender, RoutedEventArgs e) =>
        await PickArt(p => _mix.Appearance.FrontArtworkPath = p);

    private async void OnBackArtClick(object? sender, RoutedEventArgs e) =>
        await PickArt(p => _mix.Appearance.BackArtworkPath = p);

    private async Task PickArt(Action<string> assign)
    {
        if (_mix.Locked) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Artwork",
            SuggestedStartLocation = await StartIn(_settings.PickerFolders.GetValueOrDefault("artwork")),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"] }],
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null) return;
        _settings.RememberFolder("artwork", path);
        assign(path);
        Bind();
    }

    private void OnPlayPauseClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_mix.Tracks.Count == 0)
            {
                StatusText.Text = "This mix has no tracks to play.";
                return;
            }
            EnsurePlayer();
            _player?.PlayPause();
            if (!string.IsNullOrWhiteSpace(_player?.LastError))
                StatusText.Text = _player!.LastError;
            UpdateNowPlaying();
        }
        catch (Exception ex)
        {
            AppLog.Error("Play", ex);
            StatusText.Text = ex.Message;
        }
    }

    private void OnStopClick(object? sender, RoutedEventArgs e)
    {
        _player?.Stop();
        UpdateNowPlaying();
    }

    private void OnNextClick(object? sender, RoutedEventArgs e)
    {
        EnsurePlayer();
        if (_player is not null && !_player.Next())
            StatusText.Text = _player.Transport.IsTransitioning
                ? "A transition is running."
                : "No next track.";
        UpdateNowPlaying();
    }

    private void OnPreviousClick(object? sender, RoutedEventArgs e)
    {
        EnsurePlayer();
        if (_player is not null && !_player.Previous())
            StatusText.Text = _player.Transport.IsTransitioning
                ? "A transition is running."
                : "No previous track.";
        UpdateNowPlaying();
    }

    private bool MediaSessionOpen() =>
        _player?.Transport.State is TransportState.Playing or TransportState.Paused;

    private void OnMediaKey(MediaCommand command)
    {
        switch (command)
        {
            case MediaCommand.Play:
                if (_player?.Transport.IsPlaying != true) OnPlayPauseClick(null, null!);
                break;
            case MediaCommand.Pause:
                if (_player?.Transport.IsPlaying == true) OnPlayPauseClick(null, null!);
                break;
            case MediaCommand.PlayPause:
                OnPlayPauseClick(null, null!);
                break;
            case MediaCommand.Stop:
                OnStopClick(null, null!);
                break;
            case MediaCommand.Next:
                OnNextClick(null, null!);
                break;
            case MediaCommand.Previous:
                OnPreviousClick(null, null!);
                break;
        }
    }

    /// <summary>Loop the tape (the default), loop the playing track, or play the tape once.</summary>
    private void OnRepeatClick(object? sender, RoutedEventArgs e)
    {
        _repeat = _repeat switch
        {
            RepeatMode.Tape => RepeatMode.Track,
            RepeatMode.Track => RepeatMode.Off,
            _ => RepeatMode.Tape,
        };
        if (_player is not null) _player.Repeat = _repeat;
        ShowRepeat();
    }

    private void ShowRepeat()
    {
        var (name, label) = _repeat switch
        {
            RepeatMode.Track => ("Loop this track", "1"),
            RepeatMode.Off => ("No loop", "off"),
            _ => ("Loop the tape", ""),
        };
        ToolTip.SetTip(RepeatButton, name);
        Avalonia.Automation.AutomationProperties.SetName(RepeatButton, name);
        RepeatLabel.Text = label;
        RepeatLabel.IsVisible = label.Length > 0;
    }

    /// <summary>How many times the tracks the tape repeats are played.</summary>
    private void OnPlaysClick(object? sender, RoutedEventArgs e)
    {
        _settings.LoopPlays = MixTransport.NextLoopChoice(_settings.LoopPlays);
        _settings.Save();
        if (_player is not null) _player.LoopPlays = _settings.LoopPlays;
        ShowPlays();
        UpdateNowPlaying();
    }

    private void ShowPlays()
    {
        var plays = _settings.LoopPlays;
        var name = plays switch { 1 => "Play once", 2 => "Play twice", _ => $"Play {plays} times" };
        ToolTip.SetTip(PlaysButton, name);
        Avalonia.Automation.AutomationProperties.SetName(PlaysButton, name);
        PlaysLabel.Text = $"{plays}×";
        // Only a tape with tracks to repeat has the choice.
        PlaysButton.IsVisible = _mix.Tracks.Any(t => t.Loop);
    }

    private void EnsurePlayer()
    {
        _player ??= new MixPlayer(_mix) { Repeat = _repeat, LoopPlays = _settings.LoopPlays };
        _player.Changed -= OnPlayerChanged;
        _player.Changed += OnPlayerChanged;
        _tick.Start();
    }

    /// <summary>
    /// Drives the progress bar. MixPlayer raises Changed only when the track or the
    /// transition state changes, which is right for a player but leaves the bar
    /// frozen for the length of a track and then jumping when playback is paused.
    /// Polling the transport from the UI thread keeps the bar moving without
    /// posting twenty cross-thread updates a second from the audio clock.
    /// </summary>
    private void OnTick(object? sender, EventArgs e)
    {
        if (_player?.Transport.IsPlaying != true) return;
        UpdateNowPlaying();
    }

    private void OnPlayerChanged(object? sender, EventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(UpdateNowPlaying);

    private void OnProgressSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateProgress();

    private void UpdateNowPlaying()
    {
        PlayPauseIcon.Text = _player?.Transport.IsPlaying == true ? Icons.Pause : Icons.Play;
        BoxPicture.Playing = _player?.Transport.IsPlaying == true;
        PrintedCard.Playing = _player is { LastError: null or "", Transport: { State: not TransportState.Stopped, CurrentTrack: { } on } }
            ? _mix.Tracks.IndexOf(on)
            : -1;
        if (_player is null)
        {
            NowPlayingTitle.Text = "Nothing playing";
            NowPlayingText.Text = "Stopped.";
            UpdateProgress();
            UpdateMediaSession();
            return;
        }
        if (!string.IsNullOrWhiteSpace(_player.LastError))
        {
            NowPlayingTitle.Text = "Nothing playing";
            NowPlayingText.Text = _player.LastError;
            UpdateProgress();
            UpdateMediaSession();
            return;
        }

        var t = _player.Transport;
        var track = t.CurrentTrack;
        if (track is null)
        {
            NowPlayingTitle.Text = "Nothing playing";
            NowPlayingText.Text = "Stopped.";
            UpdateProgress();
            UpdateMediaSession();
            return;
        }

        var side = t.DisplayedSide == 0 ? "A" : "B";
        var loop = t.CurrentPlays > 1 ? $" · {t.CurrentPlay} of {t.CurrentPlays}" : "";
        var extra = t.IsTransitioning ? " · transition running" : "";
        NowPlayingTitle.Text = track.Title;
        NowPlayingText.Text =
            $"Side {side} · {MixValidator.FormatMinutes(t.PositionInSpan)} " +
            $"of {MixValidator.FormatMinutes(t.CurrentTrackSpan)}{loop}{extra}";
        UpdateProgress();
        UpdateMediaSession();
    }

    private void UpdateMediaSession()
    {
        var state = _player?.Transport.State ?? TransportState.Stopped;
        var title = state == TransportState.Stopped
            ? ""
            : _player?.Transport.CurrentTrack?.Title ?? "";
        if (state == _sessionState && title == _sessionTitle) return;
        _sessionState = state;
        _sessionTitle = title;
        _mediaKeys?.UpdateSession(state, title, state == TransportState.Stopped ? "" : _mix.Title);
    }

    /// <summary>
    /// Draws the playhead across the whole span the current track occupies, so a
    /// looping track fills one bar over all its passes and the marks show where each
    /// repeat begins.
    /// </summary>
    private void UpdateProgress()
    {
        var width = ProgressArea.Bounds.Width;
        var t = _player?.Transport;
        if (t?.CurrentTrack is null || width <= 0)
        {
            ProgressFill.Width = 0;
            LoopMarks.Children.Clear();
            return;
        }

        var span = t.CurrentTrackSpan;
        var fraction = span > TimeSpan.Zero
            ? Math.Clamp(t.PositionInSpan.TotalSeconds / span.TotalSeconds, 0, 1)
            : 0;
        ProgressFill.Width = width * fraction;

        var markers = t.LoopMarkers;
        while (LoopMarks.Children.Count > markers.Count) LoopMarks.Children.RemoveAt(LoopMarks.Children.Count - 1);
        while (LoopMarks.Children.Count < markers.Count)
        {
            LoopMarks.Children.Add(new Avalonia.Controls.Shapes.Rectangle
            {
                Width = 2,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                [!Avalonia.Controls.Shapes.Shape.FillProperty] = this.GetResourceObservable("TkxText").ToBinding(),
            });
        }
        for (var i = 0; i < markers.Count; i++)
            LoopMarks.Children[i].Margin = new Thickness(Math.Clamp(width * markers[i] - 1, 0, width - 2), 0, 0, 0);
    }

    private void UpdateStatus()
    {
        var issues = MixValidator.Validate(_mix);
        var timeline = MixValidator.FormatMinutes(DurationMath.Timeline(_mix));
        var midi = _mix.Tracks.Count(t => t.IsMidi);
        DurationText.Text = midi == 0
            ? $"Playback length {timeline} (preferred 90:00, hard 120:00). {_mix.Tracks.Count} track(s)."
            : $"Playback length {timeline}. Tape time {MixValidator.FormatMinutes(MixValidator.TapeTime(_mix))} " +
              $"(preferred 90:00, hard 120:00): the {midi} MIDI track(s) take none, up to {MixDocument.MaxMidiTracks}. " +
              $"{_mix.Tracks.Count} track(s).";
        var first = issues.Items.FirstOrDefault(i => i.Severity != IssueSeverity.Info);
        StatusText.Text = first?.Message
            ?? (string.IsNullOrWhiteSpace(_packagePath) ? "Unsaved mix." : Path.GetFileName(_packagePath));
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = HasK7m(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var path = FirstK7m(e);
        if (path is not null) OpenPackage(path);
        e.Handled = true;
    }

    private static bool HasK7m(DragEventArgs e) => FirstK7m(e) is not null;

    private static string? FirstK7m(DragEventArgs e)
    {
        if (!e.Data.Contains(DataFormats.Files)) return null;
        foreach (var item in e.Data.GetFiles() ?? [])
        {
            var path = item.TryGetLocalPath();
            if (path is not null && path.EndsWith(".k7m", StringComparison.OrdinalIgnoreCase))
                return path;
        }
        return null;
    }

    private static string Sanitize(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(title.Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "mix" : cleaned;
    }
}
