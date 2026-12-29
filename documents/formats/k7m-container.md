# `.k7m` container — format version 3

A `.k7m` file is a ZIP archive. It is not encrypted. It is self-contained: after the source folder is removed, the package still plays.

```
manifest.json          authoritative for playback and editing
audio/trk_<id>.ogg     one file per audio track, playback profile
midi/trk_<id>.mid      one file per MIDI track, the Standard MIDI File itself
spatial/trk_<id>/…     a spatial track's sources and bed channels, mono Ogg Vorbis
hrtf/<name>.sofa       the HRTF a spatial track was rendered with
artwork/front.jpg      optional (front.png in older packages)
artwork/back.jpg       optional
artwork/logo.png       optional, a maker's mark on nothing
box/insert.pdf         the plastic case's sheet and the two labels, to print
box/box.pdf            the card box the case slides into, to print, cut and fold
box/box.webp           the plastic case beside its cassette
source/entry.md        imported Markdown snapshot (may be stale)
licenses/NOTICE.txt    packaging is not a licence grant
licenses/…             accompanying licence documents
```

Internal paths and track ids are stable across re-saves. Track ids are assigned when a track is added and survive reordering.

`manifest.json` names format `k7m` and a `formatVersion` from 1 to 3. A version beyond the one a reader knows is rejected with a clear message.

Each track carries `transitionIn`, the boundary that brings playback into it, and `loop`, which plays the track through twice before moving on. The first track's `transitionIn` is the loop back from the end of the tape. An optional `part`, `"intro"` on the first track or `"outro"` on the last, keeps that track out of the loop (see `looping.md`); the loop back then belongs to the first track after the intro. It needs no newer format version: a reader that does not know it plays the track in its place.

The case and the box are described in `cassette-box.md`. Optional fields print it: `subtitle` on the tape; `logo` and `stripes` (a list of colours) in `appearance`; `brandFont`, `brandFontFamily` and `brandWords` in `appearance` (the maker's own face, and the words at the title's ends set in it); `unlisted: true` on a track that plays but is not printed in the track list, as a passage between two tracks. A reader that does not know them ignores them.

## Track kinds (version 3)

A track is audio or MIDI, and one tape may hold both, in any order.

| Field | Audio track | MIDI track |
| --- | --- | --- |
| `kind` | absent, or `"audio"` | `"midi"` |
| `audio` | `audio/trk_<id>.ogg` | absent |
| `midi` | absent | `midi/trk_<id>.mid` |
| `synth` | absent | the synth profile, `kac-piano-1` |
| `encodedProfile` | `ogg-vorbis-44100-stereo-q5` | absent |
| `gainDb` | optional playback level | optional playback level |
| `durationSeconds` | the audio's length | the notes' length, derived from the file |

A MIDI track is played when the tape plays: the reader hands the file to the synth profile it names, which turns it into 44100 Hz stereo PCM. From there it is a deck like any other, so `transitionIn`, `loop`, skip and `gainDb` behave exactly as on an audio track. A reader that does not have the named synth must say so rather than play the file with another one, because the synth is the sound. See `playback-profile.md`.

A MIDI track's `durationSeconds` is a convenience. A reader recomputes it from the file (the last note plus the synth's two-second tail), and the computed value wins.

`gainDb` is the track's playback level in dB, applied as the track plays and never to the file. K7 Mix sets it when a MIDI file is added, so the quiet piano reaches the tape's level (−19 LUFS, never past −1 dBFS); the games' tape builders set it the same way.

A tape holds at most **300 MIDI tracks**. MIDI tracks take no tape time: the 90-minute preferred and 120-minute hard limits count the audio tracks alone.

## Spatial tracks

An audio track may also carry `spatial`: a scene of sounds placed and moved around the listener, in a room. Its `audio` is the scene's binaural render, so a player that ignores `spatial` still plays the track as it was meant to sound on headphones. Spatial tracks need no new version. See `spatial-audio.md`.

## Versions

A writer uses the lowest version that holds the tape: version 3 when it has a MIDI track, version 2 otherwise. A tape of audio is therefore still readable by a version 2 player; only a tape that needs MIDI asks for a version 3 one.

Version 2 moved each boundary onto the track it leads into and added `loop`.

Version 1 stored the boundary as `transitionOut` on the *outgoing* track, leaving the last track's value unused. Such a file still opens: each value is shifted one place onto the track it led into, and the loop back is left at `none`, because a version 1 tape stopped at the end rather than looping.

## Saving and locking

Saving writes a temporary file and replaces the destination only after success; a previous file is preserved if saving fails.

`locked: true` instructs K7 Mix and compatible players not to change the mix. It is not DRM.

See `playback-profile.md` for the audio inside `audio/` and the synth that plays `midi/`.
