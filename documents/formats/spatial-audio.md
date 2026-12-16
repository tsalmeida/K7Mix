# Spatial audio — `k7m-spatial` version 1, renderer `k7m-binaural-1`

A `.k7m` track can be a **spatial track**: sounds placed around the listener and moved over time, in a room, rendered binaurally for ordinary stereo headphones. This page is the contract for writing one. The Pregnant Silence soundtrack, the Quiet Rooms album (Utagoki) and Earthbound Gladiator Rally's in-game sounds are meant to use it.

## What a spatial track is

A spatial track is still an **audio track**. Its `audio` file is the scene's binaural render in the ordinary playback profile (Ogg Vorbis, 44.1 kHz, stereo, q5), so every `.k7m` player plays it, including ones written before spatial tracks existed (Running Wild, the iPhone app). The track also carries a `spatial` block, the scene itself, and the scene's sounds, so a player that renders scenes can render it again: with the listener's own HRTF, with head tracking, or with a game moving the listener.

Adding a spatial track does not raise `formatVersion`: a reader that ignores `spatial` loses nothing it could have played. A reader that does not know `spatial` drops it when it re-saves the tape; the render stays.

## Coordinates

- Metres. **x forward, y left, z up**, right-handed: the same as SOFA (AES69) and AmbiX.
- The listener stands at the origin facing +x unless the scene gives the listener a path.
- **Azimuth** is in degrees counter-clockwise from the front seen from above: 0 front, 90 left, 180 behind, −90 (or 270) right. **Elevation** is degrees up from the horizontal plane. Azimuth is never wrapped: a path from 0 to 720 goes round twice.
- **Yaw** turns about +z (counter-clockwise from +x), **pitch** tilts the front up, **roll** lowers the right ear.

A game in a left-handed or y-up engine converts at its edge, for example from Unity (x right, y up, z forward): k7m `(x, y, z) = (z, −x, y)`.

## The scene

Written by hand or by a tool as a `.k7s` file (JSON, UTF-8), and added to a mix like any audio file. Paths in a `.k7s` are relative to it. Inside a `.k7m` the same object is the track's `spatial` field and its paths are relative to the package root.

```json
{
  "format": "k7m-spatial",
  "version": 1,
  "renderer": "k7m-binaural-1",
  "title": "Corridor",
  "durationSeconds": 50,
  "gainDb": 0,
  "doppler": true,
  "speedOfSound": 343,
  "hrtf": "sadie-ii-d1",
  "listener": { "interpolation": "linear", "path": [ { "time": 0, "position": [0, 0, 0], "yaw": 0 } ] },
  "room": {
    "min": [-20, -15, -1.6], "max": [20, 15, 8],
    "walls": { "all": "curtain", "floor": "wood", "ceiling": [0.12, 0.06, 0.04] },
    "reflectionOrder": 2
  },
  "reverb": { "enabled": true, "seconds": null, "gainDb": 0 },
  "sources": [
    {
      "id": "fly", "name": "Fly", "audio": "stems/fly.wav",
      "start": 10.5, "end": 21, "loop": true, "gainDb": -8,
      "referenceDistance": 1, "minDistance": 0.2, "rolloff": 1,
      "spreadDegrees": 0, "directivity": { "dipole": 0, "power": 1 }, "reverbSendDb": 0,
      "interpolation": "smooth",
      "path": [
        { "time": 10.5, "azimuth": 0,   "elevation": 0,  "distance": 0.8 },
        { "time": 15.5, "azimuth": 360, "elevation": -15 },
        { "time": 21,   "azimuth": 720, "elevation": 0,  "distance": 1.2 }
      ]
    }
  ],
  "beds": [
    { "id": "wind", "order": 1, "normalization": "sn3d", "audio": "stems/wind-foa.wav", "loop": true, "gainDb": -14 }
  ]
}
```

Everything but `format`, `version` and at least one source or bed may be left out; the values above are the defaults where a default exists.

### Scene fields

| Field | Meaning |
| --- | --- |
| `durationSeconds` | The track's length. Absent: the last sound's end plus the reverb time plus 0.5 s. A scene in which every sound loops must give it. |
| `gainDb` | Level of the whole render. |
| `doppler` | `true`: sound travels at `speedOfSound`, so far sources arrive late and moving ones change pitch. `false`: every source's direct sound arrives at once; reflections still lag behind it. |
| `hrtf` | `sadie-ii-d1` (the built-in set, the default) or the path of a SOFA file. |
| `listener.path` | Keyframes for the listener: `position` and `yaw`/`pitch`/`roll`. |
| `room` | A shoebox room (below). Absent: free field — no reflections, and no reverb unless `reverb.seconds` is given. |
| `reverb` | `enabled` false turns the late reverb off. `seconds` overrides the room's reverb time (RT60 at mid frequencies). `gainDb` raises or lowers it. |

### Sources

A source is one sound at one point (or a cap, with `spreadDegrees`) moving along a path.

| Field | Meaning |
| --- | --- |
| `id` | 1–40 of `A–Z a–z 0–9 - _`, unique among sources and beds. It names the packed file. |
| `audio` | The sound. Mono is used as it is; more channels are averaged to mono. Any rate; WAV, Ogg Vorbis, MP3, FLAC. |
| `start` / `end` | Seconds on the scene's timeline where the sound begins and where it is cut. |
| `loop` | Repeat the sound until `end` or the end of the scene. |
| `gainDb` | The sound's level at `referenceDistance`. |
| `referenceDistance`, `minDistance`, `rolloff` | Distance gain `(referenceDistance / max(d, minDistance)) ^ rolloff`: 1 is the inverse-distance law, −6 dB per doubling. |
| `spreadDegrees` | 0 a point. Wider sounds are a cap of that width; from 60° on the sound is all cap. Up to 360. |
| `directivity` | `|(1 − dipole) + dipole·cos θ| ^ power`, θ between where the source faces (its `yaw`/`pitch`) and the way to the ear. 0 omnidirectional, 0.5 cardioid, 1 figure of eight. |
| `reverbSendDb` | How much of the source feeds the late reverb. |
| `interpolation` | `linear`, or `smooth` (Catmull–Rom through the keyframes). |
| `path` | Keyframes, in time order. |

### Keyframes

```json
{ "time": 3.0, "position": [2, -1, 0.5], "yaw": 180, "pitch": 0, "gainDb": -3, "occlusion": 0.5 }
{ "time": 3.0, "azimuth": 45, "elevation": 10, "distance": 2 }
```

- A position is `position` [x, y, z], or `azimuth`, `elevation`, `distance` around the origin.
- A path written only in azimuth/elevation/distance is interpolated in those (two keyframes at azimuth 0 and 360 circle at a steady distance). Any other path is interpolated in x, y, z.
- A field left out keeps the value of the keyframe before it. Before the first keyframe the first holds; after the last, the last.
- `gainDb` adds to the source's own. `occlusion` 0–1: something between the source and the listener; at 1 the direct sound is 9 dB quieter and 18 dB duller at 10 kHz. Reflections are not occluded.
- `roll` is read on the listener only.

### Beds (Ambisonics)

A bed is a recorded or pre-mixed sound field: **AmbiX**, ACN channel order, SN3D (or `"normalization": "n3d"`), orders 0 to 3. Give either `audio`, one file with all (order+1)² channels, or `channels`, one mono file per channel in ACN order. A bed turns with the listener's head.

### Rooms

An axis-aligned box from `min` to `max`. The walls are named by the axis they close: **front** +x, **back** −x, **left** +y, **right** −y, **ceiling** +z, **floor** −z. `all` sets every wall not named. A wall is a material name or its absorption: one number, or `[low, mid, high]` for about 400 Hz, 2.5 kHz and 15 kHz (0 reflects everything, 1 absorbs everything).

Materials: `generic` [0.10, 0.20, 0.30], `brick` [0.03, 0.04, 0.07], `concrete` [0.05, 0.07, 0.08], `ceramic` [0.01, 0.02, 0.02], `gravel` [0.60, 0.70, 0.80], `carpet` [0.24, 0.69, 0.73], `glass` [0.06, 0.03, 0.02], `plaster` [0.12, 0.06, 0.04], `wood` [0.11, 0.07, 0.06], `metal` [0.20, 0.07, 0.06], `rock` [0.13, 0.20, 0.24], `curtain` [0.15, 0.55, 0.65], `grass` [0.15, 0.45, 0.70], `sand` [0.40, 0.60, 0.70], `water` [0.01, 0.02, 0.03], `open` [1, 1, 1] (no wall: an arena is a room whose walls and ceiling are `open` and whose floor is `sand`).

`reflectionOrder` (0–4, default 2) is how many bounces are traced per path.

## Inside the package

```
audio/trk_<id>.ogg              the binaural render: what every player plays
spatial/trk_<id>/<source>.ogg   each source, mono Ogg Vorbis 44.1 kHz q5
spatial/trk_<id>/<bed>_NN.ogg   each bed channel NN (ACN, 00–15), mono Ogg Vorbis 44.1 kHz q5
hrtf/<name>.sofa                the HRTF the render was made with (AES69 SimpleFreeFieldHRIR)
```

The track entry in `manifest.json` is an ordinary audio track with `spatial` beside it; inside, `audio`, `channels` and `hrtf` point at the files above, and `renderer` names the renderer that made `audio/trk_<id>.ogg`. Bed channels are always packed one per file, so no player has to know Vorbis' multichannel order. The HRTF is packed once however many tracks use it, so a tape can be rendered again with nothing but itself.

When K7 Mix re-saves a tape it copies the render and the packed sounds; it renders again only when the track's source is a `.k7s` file.

## The built-in HRTF

`sadie-ii-d1`: the SADIE II database's D1, a Neumann KU100 dummy head, measured by the University of York (Apache License 2.0, doi:10.5281/zenodo.12092466; cite doi:10.3390/app8112029). The responses are diffuse-field equalised as published. K7 Mix ships 1819 of its 8802 directions (every elevation ring, about 3° of arc apart) and 192 taps, made by `tools/hrtf/make_builtin_hrtf.py`; licence beside it in `src/K7Mix.Core/Spatial/Hrtf/`. A dummy head is a compromise for everyone; a listener's own SOFA file, named in `hrtf`, is always better.

## The reference renderer, `k7m-binaural-1`

What `src/K7Mix.Core/Spatial/SpatialRenderer.cs` does, so that another renderer (a game's, in C) can sound the same. Everything runs at 44.1 kHz in 512-sample blocks; parameters are taken at the end of each block and ramped across it.

1. **HRTF preparation.** Each measured response is split into a delay and a time-aligned filter. For each direction the interaural delay is the lag that best lines up the two ears' responses low-passed at 1.5 kHz (cross-correlation within ±1 ms, fractional by parabola); the two ears sit half of it either side of one common onset for the whole set, 8 samples before the median peak of the low-passed responses (every response was measured from one distance, so the sound reaches the middle of the head at the same moment from every direction). The filter is the response moved by a band-limited sinc so that its ear's delay sits at 32 samples. (Estimating each response's onset on its own jumps by several samples between neighbouring directions on a diffuse-field equalised set such as SADIE II, and the blended filters comb.)
2. **Direct sound.** Per ear, the direction is taken from that ear (ears ±0.0875 m on the y axis), so a source at arm's length is heard at each ear's own angle. The three nearest measured directions are blended, each weight falling to zero as it becomes as far as the fourth nearest; filters are blended time-aligned and the interaural delay is blended as a delay. Each ear's gain is the distance gain at that ear's distance. The signal is read from a per-source delay line at the propagation delay plus the ear's delay (4-point cubic interpolation, so Doppler is continuous), through a one-pole low-pass for air absorption (0.1 dB per metre at 10 kHz) and occlusion, and convolved with the previous block's and this block's filters, crossfaded.
3. **Early reflections.** Image sources of the shoebox up to `reflectionOrder`. Each image's gain is the product of √(1 − α_mid) of every wall it touched, its distance gain and the source's directivity in the direction the sound left the source (the image's direction, mirrored back); its high-frequency loss is the walls' `high` against `mid` plus air absorption, as a one-pole low-pass. First-order images are encoded into a third-order Ambisonic bus at their direction; higher orders at first order.
4. **Late reverb.** A 16-line feedback delay network with a Hadamard matrix, line lengths around the room's mean free path, and per-line filters that set the decay at mid (Eyring, from the walls' `mid` absorption) and high frequencies (`high` absorption plus air). The input is every source at its direct delay, at its own level (not its distance gain) and its `reverbSendDb`. The level is set so the reverb equals the direct sound at the critical distance 0.057·√(V/RT60). The 16 outputs come from 16 directions spread over the sphere, encoded at third order.
5. **Beds** are brought to SN3D, turned by the listener's orientation (a rotation matrix solved by least squares over a spread of directions) and added to the bus.
6. **Decoding the bus.** Third-order AmbiX to two ears through filters fitted to the HRTF by magnitude least squares (MagLS): complex least squares below 2 kHz, magnitude only above, the phase carried up from the bin below; quadrature weights from the density of the measured directions.
7. **Output.** Direct and decoded bus summed, times `gainDb`, clipped to ±1. The renderer does not normalise.

Measured on this workstation: the 50-second demo (15 sources, a bed, a 40 × 30 m hall) renders at about 20× real time; 16 sources all sounding in a room with second-order reflections, about 3× real time, on one core.

## What it does not do yet

- **Head tracking.** The format carries the listener's orientation, and the renderer turns everything by it, but K7 Mix's player plays the packed render, and nothing reads a head tracker.
- **Choosing an HRTF in the app.** A scene can name any SOFA file; there is no setting yet to re-render every spatial track with the listener's own.
- **Geometry.** Rooms are boxes. Occlusion is authored per keyframe rather than traced through walls; there is no transmission, diffraction or portals.
- **Higher-order beds.** Beds above third order are refused: the bus and its decoder are third order.
- **Interaural coherence correction** of the bus decode (the "covariance constraint") is not applied; the late reverb is slightly less wide than it could be.

## For the three projects

- **Pregnant Silence** and **Quiet Rooms**: write each piece's sounds as stems, place them in a `.k7s`, add the `.k7s` to a mix in K7 Mix. The tape carries the render for every player and the scene for re-rendering.
- **Earthbound Gladiator Rally**: positions come from the game, not from a file. Use the scene format for authored cues and ambiences (an arena: walls `open`, floor `sand`), and render live game sounds with the same steps as the reference renderer, in C: libmysofa reads the packed or built-in SOFA file, and steps 1–6 above are the algorithm. The listener's path is the camera.

To render a scene to a file without the app: `dotnet run -c Release --project tools/SpatialRender -- scene.k7s out.wav` (32-bit float stereo, 44.1 kHz; exit code 3 if anything clipped).

The binaural demo: `documents/spatial/demo/Spatial demo (binaural).ogg` (listen on headphones), its scene `demo.k7s` and sounds `stems/`, built by `tools/SpatialDemo`.
