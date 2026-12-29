# Skip behaviour

This is a product rule. It is not optional and there is no setting to disable it.

**A skip never cuts.** On a real Walkman the next song was found by winding the tape; nothing jumped from one track to another. Every Next, Previous and codename request therefore crosses a transition that can be heard.

A transition belongs to the track it leads **into**, not the one it leaves. Track *i*'s transition is the boundary from track *i*−1 to track *i*, so it stays with that track through a reorder. The first track's transition is the **loop back to the start**: the only time it is crossed is when the tape reaches the end.

When Next is pressed, K7 Mix (and any compatible player, including Running Wild once it loads `.k7m` files) starts the transition belonging to the track being moved into.

- `none` has two readings. When the tape reaches the boundary by itself, it is gapless: the next track begins on the sample after the last one, no decoder gap is added, and silence already in the recording is kept. When someone skips across it, in the middle of the music, that would be a cut, so the skip crossfades for 4 seconds (`MixTransport.SkipCrossfade`), or for half of the next track when that is shorter.
- `crossfade Ds` starts immediately and lasts D seconds. The displayed current track and side change when that crossfade finishes.
- `fadeout Ds` fades the outgoing track over D seconds, then the next track begins.
- `silence Ds` inserts D seconds of silence, then the next track begins. On a skip, the music fades out over the first second of it.

While a transition is running, further Next or Previous requests are **ignored**, not queued. Play/Pause and Stop remain available. If Next or Previous is pressed during an automatic end-of-track transition, that transition is allowed to finish; it is not restarted.

Previous is the same kind of skip as Next. It starts the transition belonging to the track being moved into (the previous one), and from the first track it wraps to the last. It does not seek inside the current track. The games' Walkman still restarts the current track when previous is pressed more than 3 seconds in; that is the Walkman, not this transport.

Listener controls: Play/Pause, Stop, Next, Previous and the loop button (see `looping.md`). The keyboard's media keys drive play, pause, stop, next and previous. They do so while another window is in front for as long as the tape is playing or paused; while it is stopped they do so only when K7 Mix is the window in front, so another player keeps the keys. No seeking, no direct track selection.

## The end of the tape

By default, after the final track the tape **loops back to the first**, crossing the first track's own transition. Playback does not stop and does not need to be restarted. Next on the last track takes the same boundary, so it wraps rather than being ignored. A tape with an intro or an outro loops between them, and Next and Previous pass over them the same way. The listener can instead choose *no loop* (the tape stops after the last track) or *loop this track*; see `looping.md`.

## Looping tracks

A track marked `loop` plays through **twice**, or as often as the listener chose (see `looping.md`), and then moves on. The repeat is seamless: the track restarts at zero with no transition, because a transition is a boundary between two different tracks and the repeat crosses none. Its incoming transition and the one leaving it apply once, at the start of the first pass and the end of the last.

Next before the last pass abandons the repeats and takes the boundary normally.

## Game-driven codenames

`RequestCodename` is the same rule as Next. A nonempty codename is unique within a mix. Asking for `desert` while `deep-forest` is playing starts the transition belonging to `desert`, the track being moved into. It is never treated as an instantaneous skip, even when that transition is `none`. A request received while a transition is already running is ignored.
