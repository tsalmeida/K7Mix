using System.Text.RegularExpressions;

namespace K7Mix.Core;

public static class MixValidator
{
    private static readonly Regex CodenamePattern = new(
        @"^[a-z0-9]+(?:-[a-z0-9]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static MixIssueList Validate(MixDocument mix)
    {
        var issues = new MixIssueList();
        if (string.IsNullOrWhiteSpace(mix.Title))
            issues.Error("The mix needs a title.", "Title");

        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < mix.Tracks.Count; i++)
        {
            var track = mix.Tracks[i];
            if (string.IsNullOrWhiteSpace(track.Title))
                issues.Warn($"Track {i + 1} has no title.");

            if (!string.IsNullOrWhiteSpace(track.Codename))
            {
                if (!CodenamePattern.IsMatch(track.Codename))
                {
                    issues.Error(
                        $"Track {i + 1} codename '{track.Codename}' must be lowercase letters, digits and hyphens.",
                        "codename");
                }
                if (seen.TryGetValue(track.Codename, out var first))
                {
                    issues.Error(
                        $"Codename '{track.Codename}' is used by track {first + 1} and track {i + 1}. " +
                        "Nonempty codenames must be unique within a mix.",
                        "codename");
                }
                else seen[track.Codename] = i;
            }

            if (track.Duration <= TimeSpan.Zero)
                issues.Error($"Track {i + 1} ('{track.Title}') has no duration.");

            if (track.Part == TrackPart.Intro && i != 0)
                issues.Error($"Track {i + 1} ('{track.Title}') is an intro. Only the first track can be the intro.");
            if (track.Part == TrackPart.Outro && i != mix.Tracks.Count - 1)
                issues.Error($"Track {i + 1} ('{track.Title}') is an outro. Only the last track can be the outro.");
            if (track.Part != TrackPart.Main && track.Loop)
                issues.Error($"Track {i + 1} ('{track.Title}') is outside the loop, so it cannot play twice.");

            if (track.IsMidi)
            {
                if (!string.Equals(track.Synth ?? KacPiano.Id, KacPiano.Id, StringComparison.OrdinalIgnoreCase))
                    issues.Error($"Track {i + 1} ('{track.Title}') asks for the synth '{track.Synth}', which this app does not have.");
                if (track.OriginalSourcePath is { } source && !MixTrack.IsMidiFile(source))
                    issues.Error($"Track {i + 1} ('{track.Title}') is a MIDI track, but its file is not a .mid.");
            }
        }

        if (mix.Tracks.Count > 0 && mix.Tracks.All(t => t.Part != TrackPart.Main))
            issues.Error("The tape needs a track between its intro and its outro.");

        var midiCount = mix.Tracks.Count(t => t.IsMidi);
        if (midiCount > MixDocument.MaxMidiTracks)
        {
            issues.Error(
                $"The mix has {midiCount} MIDI tracks; a tape holds at most {MixDocument.MaxMidiTracks}. Export is blocked.");
        }

        if (mix.SideBStartTrack is { } start)
        {
            if (start < 1 || start > mix.Tracks.Count)
            {
                issues.Error(
                    $"Side B starting track is {start}, which is outside 1..{Math.Max(mix.Tracks.Count, 1)}.",
                    "Side B starting track");
            }
        }

        foreach (var issue in DurationMath.ValidateTransitions(mix).Items)
            issues.Error(issue.Message, issue.Field);

        // MIDI tracks take no tape time: the length limits count the audio alone.
        var timeline = TapeTime(mix);
        if (timeline > PlaybackProfile.HardMaximum)
        {
            issues.Error(
                $"The mix is {FormatMinutes(timeline)}, which is over the 120-minute hard maximum. Export is blocked. " +
                "The limit is the complete playback timeline, including inserted silence and subtracting crossfade overlaps. " +
                "It never changes audio quality.");
        }
        else if (timeline > PlaybackProfile.PreferredMaximum)
        {
            issues.Warn(
                $"The mix is {FormatMinutes(timeline)}, longer than the preferred 90-minute cassette length. " +
                "Export is still allowed up to 120 minutes.");
        }

        if (mix.Locked)
            issues.Info(LegalNotice.LockIsNotEncryption);

        issues.Info(LegalNotice.PackagingDoesNotGrantPermission);
        return issues;
    }

    /// <summary>
    /// The time the tape's limits count: the timeline of its audio tracks alone,
    /// because MIDI tracks take no tape time.
    /// </summary>
    public static TimeSpan TapeTime(MixDocument mix)
    {
        if (!mix.Tracks.Any(t => t.IsMidi)) return DurationMath.Timeline(mix);
        var audio = mix.Clone();
        audio.Tracks.RemoveAll(t => t.IsMidi);
        return DurationMath.Timeline(audio);
    }

    public static string FormatMinutes(TimeSpan time)
    {
        var total = time.TotalMinutes;
        var minutes = (int)Math.Floor(total);
        var seconds = (int)Math.Round((total - minutes) * 60);
        if (seconds == 60)
        {
            minutes++;
            seconds = 0;
        }
        return $"{minutes}:{seconds:00}";
    }

    public static bool CanExport(MixDocument mix, out MixIssueList issues)
    {
        issues = Validate(mix);
        if (mix.Tracks.Count == 0)
        {
            issues.Error("A mix needs at least one track before it can be packaged.");
        }
        return !issues.HasErrors;
    }
}
