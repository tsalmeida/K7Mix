# K7 Mix on an Android phone

A player for `.k7m` tapes made on the computer. The tapes on the phone stand on a shelf in their own plastic cases. Each case is drawn once, away from the screen, and kept in the app's cache until its tape or the app changes. The Walkman stays above the shelf, playing the tape in it, with its track and progress; tapping it goes to that tape, and it changes only when another tape is tapped.

An open tape shows its plastic case, front and back; tapping it shows the cassette, its reels turning while it plays; tapping that shows the Walkman; and tapping that, the case again. With the case or the cassette on screen there are also the track that is playing and how far it is, and the tracks printed on their card, which is paper and does not answer a finger. As the Walkman the phone is the whole screen, always on its side, reels turning, the cassette's colour in the window. Its keys work: from the top, eject (back to the case), stop, play and pause, previous, next. Tapping the Walkman itself, or going back, also returns to the case. How they are drawn is in `tape-pictures.md`. The buttons are Previous, Play/Pause, Stop, Next, the loop (see `formats/looping.md`) and how many times the tracks the tape repeats are played: 1×, 2×, 3×, 5×, 7× or 10×. The last two are remembered. It plays a tape in order and strictly without gaps, transitions included, and a skip never cuts from one track to the next (`formats/skip-behavior.md`). It keeps playing with the screen off or another app in front, and the notification, the lock screen and a headset have Previous, Play/Pause and Next. Taking the headphones out pauses it, and so does a call, after which it goes on. The notification and the lock screen show the cassette. No editing, encoding or printing.

## How it stays gapless

It is the same `MixPlayer` the desktop and the iPhone use, so loops and boundaries are placed on the exact sample by the same code. Only the sound output differs: `AudioTrackOutput` keeps one stream open for the whole tape, with half a second of buffer, and never stops it between tracks. The log line `K7Mix: track 3 "…", underruns 0` appears at every change of track; an underrun count above 0 would be a gap that was heard.

## Building and installing

The .NET 9 SDK with the Android workload, JDK 17 and the Android SDK (platform 35) are needed. `global.json` in the project folder picks the SDK. It is not in `K7Mix.slnx`, so the desktop app builds without the workload.

```text
cd src\K7Mix.Android
dotnet build -c Release -p:AndroidSdkDirectory=%LOCALAPPDATA%\Android\Sdk
adb install -r bin\Release\net9.0-android\org.tekhnexos.k7mix-Signed.apk
```

Android 8 or later, 64-bit. It is signed with this computer's debug key: an APK built on another computer will not install over it until the first one is removed, which also removes its tapes.

## Putting tapes on the phone

- The **+** button picks `.k7m` files from anywhere on the phone.
- Opening a `.k7m` from Files with *K7 Mix* copies it in.
- By cable: `adb push "Quiet Rooms.k7m" /sdcard/Android/data/org.tekhnexos.k7mix/files/`

Tapping a tape opens it and plays from the first track. Holding a tape, on the shelf or in the player, offers to delete it.

To start a tape from the computer: `adb shell "am start -n $(adb shell cmd package resolve-activity --brief org.tekhnexos.k7mix | tail -1) --es tape 'Quiet Rooms.k7m'"`.

## Far future: playing with the stems

The idea is to control a tape's elements live, as in Ableton: bring the rain up, drop the bass, let one track's birds go on over the next one's music, on the desktop and on the phone. It is not planned. It would need tapes that carry their stems and scenes rather than a finished mix (a `.k7s` track already carries its scene), and a renderer fast enough to run live on a phone.
