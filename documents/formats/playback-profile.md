# Playback profile

Inspected against Running Wild `frontend/sdl/music.c` and `music.h`.

The game opens an SDL audio device at **44100 Hz, stereo, signed 16-bit**. Shipped soundtrack files are Ogg Vorbis, decoded on every platform by vendored **stb_vorbis**. Seek math multiplies seconds by `RWM_SAMPLE_RATE` (44100), so a packaged file at any other rate would play at the wrong speed. Media Foundation, used for MP3/WAV/FLAC on Windows, is configured to the same 44100/stereo target.

K7 Mix therefore encodes every packaged audio track as:

| | |
| --- | --- |
| Container | Ogg |
| Codec | Vorbis (libvorbis) |
| Sample rate | 44100 Hz |
| Channel layout | stereo |
| Quality | q5 (`ffmpeg -q:a 5`) |
| Profile id | `ogg-vorbis-44100-stereo-q5` |

This is gapless under stb_vorbis. MP3 is not used as the packaged format.

## MIDI tracks: the `kac-piano-1` synth

A MIDI track stores the Standard MIDI File and names the synth that plays it. There is one synth profile, `kac-piano-1`: the piano Knife and Card and Running Wild have always played MIDI with. Its normative text is the C in `native/kac_piano_reference.c` (a copy of the games' `rwm_midi_load` and `rwm_midi_render_sample`) together with this section. K7 Mix's port (`src/K7Mix.Core/KacPiano.cs`) is tested against that C sample for sample. Once published, a profile never changes: a different sound is a new id.

**Reading the file.** SMF type 0 or 1 (any track count, all tracks on one timeline). Metrical time division only: SMPTE time cannot be played. Events are sorted by tick, then tempo before note-off before note-on, then file order. Ticks become sample times through the tempo map (default 500000 µs per quarter), rounded to the nearest sample. Running status is honoured; a malformed track ends at the fault.

**The fallbacks.** Everything a general MIDI file can ask for that this piano cannot do falls back to the piano:

- every program on every channel is the same piano voice;
- pitch bend, controllers (sustain pedal included), aftertouch and SysEx are read and ignored;
- the General MIDI percussion channel (channel 10) is **silent**, because drum keys played as piano pitches are noise, not rhythm. A file whose only notes are drums has nothing to play and is refused.

**The voice.** 24 voices. A note-on takes the first free voice, or voice 0 when all 24 sound. A note-off releases every sounding voice on that note, on any channel. Each voice is three sine partials, `0.72·sin(φ) + 0.20·sin(2φ) + 0.08·sin(3φ)`, at `440·2^((n−69)/12)` Hz, with a 220-sample linear attack and a level of `0.035 + velocity/127 × 0.09`. Per sample, gain is `level × attack × (0.45 + 0.55 × brightness)`; then a held voice decays `level ×0.99992`, `brightness ×0.9995`, a released one `×0.9965`, `×0.9930`, and a voice is freed once either falls below 0.00015. The voices are summed, clipped to [−1, 1] and scaled by 0.55. The output is mono, the same on both channels, written as `(int16)(sample × 32767)`.

**Length.** The track lasts until the last note event plus a two-second tail (88200 samples), and ends once every voice is silent. That is its `durationSeconds`. The tail is why consecutive MIDI tracks join with `none`: each piece rings out before the next begins.

**Level.** The synth plays quietly, about −34 LUFS. A MIDI track's `gainDb` is the static gain that brings its render to −19 LUFS (ITU-R BS.1770, integrated), capped so no sample passes −1 dBFS. It is applied at playback, as on any track.

**Seek.** A MIDI track has no cheap seek: it always starts from its beginning, as in the games.

## Import decoders

A matching extension is not a promise that the file will import.

| Extension | Decoder |
| --- | --- |
| `.wav` | PCM / IEEE float via NAudio |
| `.mp3` | MPEG Layer III via Windows Media Foundation |
| `.flac` | FLAC via Media Foundation when present |
| `.ogg` / `.oga` | Ogg Vorbis via NVorbis. Copied without re-encoding when already 44100 Hz stereo |
| `.mid` / `.midi` | Standard MIDI File, kept as a MIDI track. Untick *Keep as MIDI* to render it with the same piano and encode it as an audio track instead |
| `.k7s` | A spatial scene (`spatial-audio.md`). Its sounds are packed as mono Ogg Vorbis, 44100 Hz, q5 (`ogg-vorbis-44100-mono-q5`), and the track's audio is its binaural render in this profile |

Not accepted: Opus-in-Ogg, Speex, MP4/AAC as a packaged format, WMA, tracker modules, encrypted files.

Original source files stay on disk. Re-saving a mix does not re-encode a packaged track that is already on this profile and whose source has not changed.
