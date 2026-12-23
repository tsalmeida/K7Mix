# Looping

Looping is one of K7 Mix's basic functions. There are three forms of it. All three are **seamless**: the repeat lands on the exact sample, with no gap, no click and no transition, because the audio callback renders up to the boundary and re-arms the decks in the same buffer (`MixPlayer`, `MixTransport.UntilNextBoundary`).

| Form | Who sets it | What it does | Stored in the `.k7m` |
| --- | --- | --- | --- |
| **Looping track** (`loop`) | The author, per track | The track plays through **twice**, then the tape moves on. It occupies twice its duration on the tape and in every length shown. | Yes: `loop` on the track |
| **Loop the tape** | The listener, the default | After the last track the tape comes back to the first, crossing the first track's own transition, without stopping. Next on the last track takes the same boundary. | No |
| **Loop this track** | The listener | The playing track starts again at zero, for ever, until the listener presses Next or changes the loop. | No |

The listener's loop is one button beside Play, Stop and Next, on the desktop and on the iPhone. Each press steps through the three settings:

1. **Loop the tape** (the default; the repeat icon alone)
2. **Loop this track** (the repeat icon with a `1`)
3. **No loop** (the tape plays once and stops after its last track; the repeat icon with `off`)

Rules that hold in every setting:

- A track's own `loop` plays twice, whatever the loop button says. Under **Loop this track** it simply never ends.
- The listener can turn that repeat off with **Play once** (`MixTransport.PlayLoopsOnce`), to hear a tape through without waiting. Only the Android player has the button so far. It takes effect at once: a track in its first pass moves on at its end.
- **Next** and **Previous** always honour the configured transition (see `skip-behavior.md`). In **Loop this track** either one leaves the track and the new one then repeats. In **No loop**, Next on the last track wraps to the first, and Previous on the first wraps to the last, like any other skip. The tape stops only when the last track ends on its own.
- With **No loop**, the loop-back transition into the first track is never started; the last track plays to its end and playback stops there.
- The listener's loop is a player setting. It is not written to the file and not read from it. A game that plays a `.k7m` has the default, **Loop the tape**; Running Wild and Knife and Card do not yet honour a track's `loop` (see `runningwild-playback.md`).

Code: `RepeatMode` and `MixTransport.Repeat` in `src/K7Mix.Core/MixTransport.cs`; `MixPlayer.Repeat`. Tests: `TransportTests` and `PlayerRenderTests` (`Looping_the_track_from_the_player_repeats_it_on_the_exact_sample`).
