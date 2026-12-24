# K7 Mix on an iPhone

A bare player for `.k7m` tapes made on the computer: a list of the tapes on the phone, and for each the tracks, Play/Pause, Next and the loop button (see `formats/looping.md`). It keeps playing with the screen locked, and the lock screen has Play/Pause and Next. Nothing else: no editing, encoding or printing.

## How it is built

No Mac is involved. `.github/workflows/ios.yml` builds `src/K7Mix.Ios` on a GitHub macOS runner (Xcode 26.0, .NET 10 with the iOS workload) and uploads **K7Mix.ipa**, which is **unsigned**. The repository is public, so the minutes are free. It runs on every push that touches `src/K7Mix.Ios` or `src/K7Mix.Core`, and by hand from the Actions tab (*iPhone* → *Run workflow*).

The app is plain UIKit on the same `MixPlayer` the desktop uses; only the sound output differs (`AudioQueueOutput`, three 100 ms buffers), so loops and gapless boundaries are the same code, placed on the exact sample.

## Installing it (free Apple ID)

1. On Windows, install **iTunes** or **Apple Devices** (Microsoft Store) and **Sideloadly** (sideloadly.io). Plug the iPhone in and tap *Trust*.
2. Download the artifact: `gh run download --repo tsalmeida/K7Mix -n K7Mix-ipa`, or from the run's page on GitHub.
3. Drag `K7Mix.ipa` into Sideloadly, enter your Apple ID, press *Start*. Sideloadly signs it and installs it.
4. On the iPhone: *Settings → General → VPN & Device Management* → your Apple ID → *Trust*. On iOS 16 and later also switch on *Settings → Privacy & Security → Developer Mode* and restart.

A free Apple ID signs for **7 days**. When the app stops opening, press *Start* in Sideloadly again: it reinstalls in place and the tapes stay. The $99 Developer Program would make that a year (or TestFlight, 90 days per build) and the same workflow could upload to it.

## Putting tapes on the phone

Tapes live in the app's folder, which the **Files** app shows under *On My iPhone → K7 Mix*.

- Save or AirDrop a `.k7m` to that folder, or use the **+** button in the app to pick files from iCloud Drive or anywhere Files reaches.
- Opening a `.k7m` from Files, Mail or AirDrop with *K7 Mix* copies it in.
- Swipe a tape left to delete it. Pull down to refresh.

Tapping a tape opens it and starts playing from the first track.

Going back to the list closes the tape. Still to do, as on Android (`android.md`): the tape goes on playing, the Walkman stays above the list as the way back to it, and a tape shows its case, its printed tracks and the full-screen Walkman. The drawing itself is already in `K7Mix.Core` (`tape-pictures.md`).
