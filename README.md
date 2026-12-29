# K7 Mix

**Cassette-style mixes for games, packaged as unencrypted `.k7m` files.**

K7 Mix makes mixtapes the way a cassette made them: two sides, a running order, a transition into every track, a tape colour, a sticker and a hand-picked title face, and a sheet for its plastic case, with a card box round that, to print and fold. The result is one self-contained `.k7m` file that K7 Mix plays like a tape, and that a game can play as its soundtrack. The first consumer is Running Wild.

Rose icon (`#ec003f`, Tailwind rose-600). A Tekhnexos companion app for Windows, C# and Avalonia, open source under the MIT licence.

Encoding is not locking. Encoding converts audio into the playback profile. Locking tells K7 Mix and compatible players not to change the published mix. Both editable and locked packages contain encoded audio and can be played. Exporting a locked copy leaves the editable original in place. The lock is application behaviour, not encryption, and not a guarantee against external modification.

Packaging, encoding or saving music as a `.k7m` file does not grant permission to copy, perform or distribute that music.

---

## Part of the Tekhnexos ecosystem

The look follows the Tekhnexos companion design standard (kept with Tekhnexos, not in this repository). Roboto throughout, embedded in `src/K7Mix/Assets/Fonts/`. The rose identity colour (`#ec003f`, Tailwind rose-600) lives on the icon and nowhere else inside the app.

`src/K7Mix/Design/` is copied from Elfwida, the reference implementation.

---

## Playback profile

Chosen to match Running Wild's music device (`frontend/sdl/music.c`: `RWM_SAMPLE_RATE 44100`, stereo S16, stb_vorbis):

| | |
| --- | --- |
| Container | Ogg |
| Codec | Vorbis |
| Sample rate | 44100 Hz |
| Channels | stereo |
| Quality | q5 (ffmpeg `-q:a 5`) |
| Decode target | signed 16-bit PCM |

Every packaged audio track uses that profile. Original sources are kept. Unchanged packaged tracks are not re-encoded when they already match.

A `.mid` file is kept as a **MIDI track**: the package stores the file itself (a few kilobytes) and names the synth that plays it, `kac-piano-1`, the piano Knife and Card and Running Wild play MIDI with. Audio and MIDI tracks can share a tape. Programs, controllers and pitch bend fall back to the piano, and drums (channel 10) are silent. A tape holds at most 300 MIDI tracks, and they take no tape time. A tape with a MIDI track is format version 3; a tape of audio is still version 2. See `documents/formats/k7m-container.md`.

A `.k7s` file is a **spatial track**: sounds placed around the listener and moved along paths, in a room with reflections and reverb, and Ambisonic beds, rendered binaurally for ordinary stereo headphones with an HRTF (SOFA). The track's audio is that render, so every player plays it; the scene and its sounds travel with it for players that render it themselves. See `documents/formats/spatial-audio.md`; a demo to listen to on headphones is `documents/spatial/demo/Spatial demo (binaural).ogg`.

Import is by decoder, not by extension. See `documents/formats/playback-profile.md`.

---

## Cassette appearance

Each mix has:

- a tape (plastic) colour
- a sticker colour
- a title colour
- a title, drawn in one of four bundled faces: **Cousine**, **Roboto**, **Rock Salt**, **Fixedsys**
- optional front and back artwork, a subtitle, a mark and stripes for what is printed

Those identifiers, font files and measurements are shared with Running Wild so a title looks the same in the app, in the game, and on the printed box. After the four bundled faces (Cousine, Roboto, Rock Salt, Fixedsys) the Font list holds every standard Logarktos font from `L:\Sync\logarktos-fonts.json`, installed for the user by `L:\Sync\Install-LogarktosFonts.ps1`, when that catalog is present; without it the list is the four bundled faces. Those are set by family name on screen and on the box, the package records the family beside the id so the mix opens on a computer without the catalog, and a game that does not carry the face shows the title in Roboto.

**Print** writes a PDF of two A4 pages at actual size: the sheet folded into the plastic case, with the track list on its back, and the two cassette labels; then the card box the case slides into. Every saved tape also carries both. See [documents/formats/cassette-box.md](documents/formats/cassette-box.md).

An opened tape shows its plastic case front and back, its cassette or the Walkman playing it, a click changing from one to the next, and its tracks as they are printed on the back of a tape; the pencil above them opens the list that edits. See [documents/tape-pictures.md](documents/tape-pictures.md).

The top bar is icons named in their tooltips, in the site's three zones: Open (amber) and Import Markdown (orange) on the left; Save (lime), Save locked copy (violet) and Print case and box (pink) in the centre; New mix (emerald) on the right. It is a copy of CompanionKit's `TopBar` in `Views/TopBar.cs`, because a plain clone builds without the kit; keep the two the same. Ctrl+O opens a mix, starting in the folder of the last one. An opened mix plays at once, in place of the one that was playing, and so does a `.k7m` double-clicked in a folder: a second launch hands its file to the window that is already there (`HandOver.cs`), and `install.ps1` registers the file type. Ctrl+S asks, then saves the edits into the mix's own file; a mix with no file yet asks for a place, as Save does. The window explains nothing on screen, and the status bar appears only when an action has something to say.

---

## Duration and transitions

Preferred maximum 90 minutes, hard maximum 120 minutes, for the whole mix. Exceeding 90 minutes is a non-blocking notice; exceeding 120 minutes blocks export. The limits never change audio quality.

Each boundary is `none`, `crossfade Ds`, `fadeout Ds` or `silence Ds`. Skip always honours that boundary, and never cuts: into a track marked `none` it crossfades, while the tape reaching that boundary by itself stays gapless. Further skip requests while a transition is running are ignored. Play/Pause and Stop remain available. Previous is the same kind of skip, into the previous track (and from the first track back to the last); it does not seek inside the current one. There is no seeking or direct track selection, and no way to disable transition-honouring skip. The keyboard's media keys (play, pause, stop, next, previous) drive those controls.

**Looping** takes three forms, all seamless to the sample: a track marked `loop` plays twice, or 1, 3, 5, 7 or 10 times when the listener chooses so; the listener's loop button beside Play, Stop and Next cycles *loop the tape* (the default: after the last track the tape comes back to the first), *loop this track*, and *no loop* (stop after the last track). A tape can have an intro and an outro, which are left out of the loop. See `documents/formats/looping.md`.

---

## Install (Tekhnexos workstations)

```powershell
cd L:\Library\Coding\CSharp\K7Mix
.\install.bat
```

That publishes a self-contained `K7Mix.exe` to `C:\TKHN\K7Mix\K7Mix.exe`, rewrites the Start Menu shortcut and puts the folder on the user `PATH`. Mixes stay wherever you save them.

Not `%LOCALAPPDATA%\Programs` and not `L:\Apps`. `install.bat` is the Tekhnexos family's installer and needs that family's scripts; anyone else builds with `dotnet publish` (below).

## Build

```powershell
dotnet build K7Mix.slnx -c Release
dotnet test  K7Mix.slnx -c Release
```

```powershell
dotnet publish src\K7Mix\K7Mix.csproj -c Release -r win-x64 --self-contained true -o publish
```

Requirements: [.NET 9 SDK](https://dotnet.microsoft.com/download). Encoding packaged audio needs `ffmpeg` with libvorbis on `PATH`. On the author's machine the build also picks up CompanionKit, the family's private UI kit, when it sits beside the repository, and the Description box then takes Vim motions; without it the box is a plain text box and nothing else changes.

---

## Layout

| Path | Role |
| --- | --- |
| `src/K7Mix.Core` | Format, Markdown import, encoding, transport — no Avalonia |
| `src/K7Mix` | Companion UI |
| `src/K7Mix.Ios` | iPhone player: lists and plays `.k7m` files (built unsigned by GitHub, see `documents/iphone.md`) |
| `src/K7Mix.Android` | Android player: lists and plays `.k7m` files without gaps (see `documents/android.md`) |
| `native/k7m_playback.h` | C surface Running Wild should grow toward |
| `documents/formats/` | Markdown contract and `.k7m` container, versioned separately |
| `fixtures/` | Representative Tekhnexos exports |
| `documents/game-integration/` | How a game plays `.k7m` tapes; the games' own assets and code stay with the games |

---

## Credits

Roboto, Roboto Slab, Roboto Condensed, Roboto Mono, Cousine and Cooper Hewitt (SIL Open Font License 1.1); Rock Salt (Apache License 2.0); Fixedsys Excelsior (public domain / CC0); Font Awesome Free 6 (font under the SIL OFL 1.1, icons under CC BY 4.0). Each notice sits beside its font. Audio through [NAudio](https://github.com/naudio/NAudio) and [NVorbis](https://github.com/NVorbis/NVorbis); SOFA files read with [PureHDF](https://github.com/Apollo3zehn/PureHDF) (MIT); the built-in HRTF is the SADIE II D1 (Neumann KU100) set, University of York (Apache License 2.0, licence in `src/K7Mix.Core/Spatial/Hrtf/`); encoding through `ffmpeg`, printing through [Typst](https://typst.app), both installed separately.

The software is open source; the music you put in a mix is not covered by it. Keep each track's licence, source and attribution with the mix (see `documents/formats/legal.md`).

## Licence

MIT. See [LICENSE](LICENSE). Contributions are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md).
