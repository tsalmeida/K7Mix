using K7Mix.Core.Spatial;

namespace K7Mix.Core;

public sealed class MixAppearance
{
    public CassetteFont Font { get; set; } = CassetteFont.Default;
    public HexColor TextColor { get; set; } = new(0, 0, 0);
    public HexColor TapeColor { get; set; } = new(0x1E, 0x1E, 0x22);
    public HexColor StickerColor { get; set; } = new(0xCD, 0xBA, 0x9E);
    public string? FrontArtworkPath { get; set; }
    public string? BackArtworkPath { get; set; }

    /// <summary>A maker's mark for the box, on nothing.</summary>
    public string? LogoPath { get; set; }

    /// <summary>The stripes printed on the box and the label. None: the tape's colour and the title's.</summary>
    public List<HexColor> Stripes { get; } = [];

    /// <summary>
    /// A second face for the printed words, the maker's own: the title's <see cref="BrandWords"/>, the
    /// subtitle and the credit. None: everything is in <see cref="Font"/>, and the credit in Roboto.
    /// </summary>
    public CassetteFont? BrandFont { get; set; }

    /// <summary>The words at the title's two ends that take <see cref="BrandFont"/>, such as the maker's name.</summary>
    public List<string> BrandWords { get; } = [];
}

/// <summary>
/// What a track's packaged file is. An audio track is Ogg Vorbis in the playback
/// profile; a MIDI track is the Standard MIDI File itself, played at playback time
/// by the synth profile it names (<see cref="MixTrack.Synth"/>).
/// </summary>
public enum TrackKind
{
    Audio,
    Midi,
}

/// <summary>
/// Where a track stands in the tape. A tape may open on an intro, which builds up from
/// silence, and close on an outro, which goes back into it. Neither is part of the loop.
/// </summary>
public enum TrackPart
{
    Main,
    Intro,
    Outro,
}

public sealed class MixTrack
{
    public string Id { get; set; } = NewId();
    public string Title { get; set; } = "";
    public string Codename { get; set; } = "";
    public string License { get; set; } = "";
    public string Source { get; set; } = "";
    public string? LicenseDocumentPath { get; set; }
    public TimeSpan Duration { get; set; }

    /// <summary>
    /// The boundary that brings playback <em>into</em> this track. On the first
    /// track it is the loop back from the end of the tape, which is the only time
    /// that boundary is ever crossed.
    /// </summary>
    public TrackTransition TransitionIn { get; set; } = TrackTransition.None;

    /// <summary>
    /// A looping track plays through once more before the tape moves on, so it
    /// occupies twice its duration. The repeat is seamless: the track restarts at
    /// zero with no transition, because a transition is a boundary between two
    /// different tracks and the repeat crosses no such boundary.
    /// </summary>
    public bool Loop { get; set; }

    /// <summary>The tape's intro, its outro, or neither: see <see cref="MixDocument.LoopRange"/>.</summary>
    public TrackPart Part { get; set; } = TrackPart.Main;

    /// <summary>Left off the printed track list, as a passage between two tracks is. It still plays.</summary>
    public bool Unlisted { get; set; }

    /// <summary>How long this track occupies the tape, counting the repeat.</summary>
    public TimeSpan TapeSpan => Loop ? Duration + Duration : Duration;

    public string? OriginalSourcePath { get; set; }
    public string? PackagedAudioPath { get; set; }
    public string? SourceExtension { get; set; }
    public string? SourceSha256 { get; set; }
    public string EncodedProfile { get; set; } = PlaybackProfile.Id;

    /// <summary>Audio, or MIDI kept as MIDI. Only a .mid/.midi source can be MIDI.</summary>
    public TrackKind Kind { get; set; } = TrackKind.Audio;

    /// <summary>The synth profile a MIDI track is played with; null on audio tracks.</summary>
    public string? Synth { get; set; }

    /// <summary>
    /// The track's playback level in dB, applied when it plays and never to the
    /// file. A MIDI track gets one when it is added, so the quiet piano reaches the
    /// tape's level.
    /// </summary>
    public double GainDb { get; set; }

    public bool IsMidi => Kind == TrackKind.Midi;

    /// <summary>
    /// A spatial track's scene: the sources, their paths, the room. The track is still
    /// an audio track, and its audio is the scene's binaural render, so any player plays
    /// it; the scene is there for players that render it themselves.
    /// </summary>
    public SpatialScene? Spatial { get; set; }

    public bool IsSpatial => Spatial is not null;

    public static bool IsMidiFile(string? path)
    {
        var extension = Path.GetExtension(path ?? "");
        return extension.Equals(".mid", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".midi", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Point the track at a source file. A MIDI file becomes a MIDI track, with its
    /// length and playback level worked out from the notes; anything else is audio.
    /// </summary>
    public void UseSource(string path, Func<string, TimeSpan> probeAudioDuration)
    {
        OriginalSourcePath = path;
        SourceExtension = Path.GetExtension(path);
        Spatial = null;
        if (SpatialScene.IsSceneFile(path))
        {
            Kind = TrackKind.Audio;
            Synth = null;
            GainDb = 0;
            Spatial = SpatialScene.Load(path);
            Duration = Spatial.Length();
        }
        else if (IsMidiFile(path))
        {
            var song = KacPiano.Load(path);
            Kind = TrackKind.Midi;
            Synth = KacPiano.Id;
            Duration = song.Duration;
            GainDb = KacPiano.SuggestedGainDb(song);
        }
        else
        {
            Kind = TrackKind.Audio;
            Synth = null;
            GainDb = 0;
            Duration = probeAudioDuration(path);
        }
    }

    public static string NewId() => "trk_" + Guid.NewGuid().ToString("N");
}

public sealed class MixDocument
{
    /// <summary>
    /// Version 2 moved each transition from the outgoing track to the incoming one
    /// and added the per-track loop flag. Version 1 files are migrated on load.
    /// Version 3 added MIDI tracks. A package is written as version 3 only when it
    /// holds one, so a tape of audio stays readable by version 2 players.
    /// </summary>
    public const int ManifestVersion = 3;

    public const int AudioOnlyVersion = 2;

    /// <summary>A tape holds at most this many MIDI tracks. They take no tape time.</summary>
    public const int MaxMidiTracks = 300;

    public int RequiredVersion => Tracks.Any(t => t.IsMidi) ? ManifestVersion : AudioOnlyVersion;

    public const string FormatName = "k7m";

    public string Title { get; set; } = "Untitled mix";
    /// <summary>A second line for the box's front, when the title needs one.</summary>
    public string Subtitle { get; set; } = "";
    public string Description { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string License { get; set; } = "";
    public string? LicenseDocumentPath { get; set; }
    public string SideALabel { get; set; } = "";
    public string SideBLabel { get; set; } = "";
    public int? SideBStartTrack { get; set; }
    public bool Locked { get; set; }
    public MixAppearance Appearance { get; } = new();
    public List<MixTrack> Tracks { get; } = [];
    public string? SourceMarkdownSnapshot { get; set; }
    public Dictionary<string, string> UnknownFields { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LicenseDocuments { get; } = [];

    public string EffectiveSideALabel =>
        string.IsNullOrWhiteSpace(SideALabel) ? Title : SideALabel;

    public string EffectiveSideBLabel =>
        string.IsNullOrWhiteSpace(SideBLabel) ? Title : SideBLabel;

    public MixTrack? TrackByCodename(string codename)
    {
        if (string.IsNullOrWhiteSpace(codename)) return null;
        return Tracks.FirstOrDefault(t =>
            string.Equals(t.Codename, codename, StringComparison.OrdinalIgnoreCase));
    }

    public int SideOf(int trackIndex)
    {
        if (SideBStartTrack is null) return 0;
        var start = SideBStartTrack.Value;
        return trackIndex + 1 >= start ? 1 : 0;
    }

    public string SideLabelOf(int trackIndex) =>
        SideOf(trackIndex) == 0 ? EffectiveSideALabel : EffectiveSideBLabel;

    /// <summary>
    /// The first and the last track of the loop: the whole tape, less an intro at its
    /// start and an outro at its end. A tape with nothing else on it loops whole.
    /// </summary>
    public (int First, int Last) LoopRange
    {
        get
        {
            var first = 0;
            var last = Tracks.Count - 1;
            while (first < Tracks.Count && Tracks[first].Part == TrackPart.Intro) first++;
            while (last >= 0 && Tracks[last].Part == TrackPart.Outro) last--;
            return first <= last ? (first, last) : (0, Math.Max(Tracks.Count - 1, 0));
        }
    }

    /// <summary>
    /// The track after this one. While the tape loops, the last track of the loop is
    /// followed by its first, and the outro and the intro are passed over; a tape played
    /// once goes on into its outro. After the very last track comes the very first.
    /// </summary>
    public int NextIndex(int trackIndex, bool loops = true)
    {
        if (Tracks.Count == 0) return 0;
        var (first, last) = LoopRange;
        if (loops && trackIndex == last) return first;
        return trackIndex + 1 >= Tracks.Count ? 0 : trackIndex + 1;
    }

    /// <summary>The track before this one. The mirror of <see cref="NextIndex"/>, and from an intro it is the loop's last track.</summary>
    public int PreviousIndex(int trackIndex, bool loops = true)
    {
        if (Tracks.Count == 0) return 0;
        var (first, last) = LoopRange;
        if (loops && trackIndex <= first) return last;
        return trackIndex - 1 < 0 ? Tracks.Count - 1 : trackIndex - 1;
    }

    public void MoveTrack(int from, int to)
    {
        if (from < 0 || from >= Tracks.Count) return;
        if (to < 0 || to >= Tracks.Count) return;
        if (from == to) return;
        var track = Tracks[from];
        Tracks.RemoveAt(from);
        Tracks.Insert(to, track);
    }

    public MixDocument Clone()
    {
        var copy = new MixDocument
        {
            Title = Title,
            Subtitle = Subtitle,
            Description = Description,
            SourceUrl = SourceUrl,
            License = License,
            LicenseDocumentPath = LicenseDocumentPath,
            SideALabel = SideALabel,
            SideBLabel = SideBLabel,
            SideBStartTrack = SideBStartTrack,
            Locked = Locked,
            SourceMarkdownSnapshot = SourceMarkdownSnapshot,
        };
        copy.Appearance.Font = Appearance.Font;
        copy.Appearance.TextColor = Appearance.TextColor;
        copy.Appearance.TapeColor = Appearance.TapeColor;
        copy.Appearance.StickerColor = Appearance.StickerColor;
        copy.Appearance.FrontArtworkPath = Appearance.FrontArtworkPath;
        copy.Appearance.BackArtworkPath = Appearance.BackArtworkPath;
        copy.Appearance.LogoPath = Appearance.LogoPath;
        copy.Appearance.Stripes.AddRange(Appearance.Stripes);
        copy.Appearance.BrandFont = Appearance.BrandFont;
        copy.Appearance.BrandWords.AddRange(Appearance.BrandWords);
        foreach (var kv in UnknownFields) copy.UnknownFields[kv.Key] = kv.Value;
        copy.LicenseDocuments.AddRange(LicenseDocuments);
        foreach (var track in Tracks)
        {
            copy.Tracks.Add(new MixTrack
            {
                Id = track.Id,
                Title = track.Title,
                Codename = track.Codename,
                License = track.License,
                Source = track.Source,
                LicenseDocumentPath = track.LicenseDocumentPath,
                Duration = track.Duration,
                TransitionIn = track.TransitionIn,
                Loop = track.Loop,
                Part = track.Part,
                Unlisted = track.Unlisted,
                OriginalSourcePath = track.OriginalSourcePath,
                PackagedAudioPath = track.PackagedAudioPath,
                SourceExtension = track.SourceExtension,
                SourceSha256 = track.SourceSha256,
                EncodedProfile = track.EncodedProfile,
                Kind = track.Kind,
                Synth = track.Synth,
                GainDb = track.GainDb,
                Spatial = track.Spatial?.Clone(),
            });
        }
        return copy;
    }
}
