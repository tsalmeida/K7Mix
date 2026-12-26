# The tape, its case, the Walkman and the printed tracks

Four pictures of a tape, the same on the desktop and on Android. `K7Mix.Core` makes them; each app shows the result, and letters the tracks itself.

- **The cassette** (`CassetteBox.Tape`, drawn by `CassetteShell` from its real measurements) is in the tape's colour, with its label. It is the only cassette in the apps; the games keep their own plate. The hubs turn while it plays: `LeftHub` and `RightHub` say where they are.
- **The case** (`CassetteBox.Cases`) is the clear plastic case with its printed sheet folded inside, from the front and from the back, where the track list is. The sheet is the same one the PDF prints (`formats/cassette-box.md`); `JewelCaseShot` traces the plastic. `CassetteBox.Pair` is the case beside its cassette, for a page.
- **The Walkman** (`WalkmanPlate`) is the games' own (`game-integration/K7Mix-in-games.md`), with the tape's shell colour in the window and the hubs turning. `WalkmanPlate.Face` grows it to a phone's screen by mirroring strips of its leather, so nothing is stretched. The keys are eject, stop, play, previous and next.
- **The tracks** (`TrackCard`) are printed in the tape's title face and colours: title, dots, time. A track marked `unlisted` is left off. Dots and times stand in columns. The line of the track the tape is on is in bold, paused or playing, and none is once it stops; during a passage between tracks, which is not printed, none is. The bold is a thicker inking of the same letters, so no line moves. The printed sheet never has it. On the phone a face that is only on the computer becomes Cousine.

## The Walkman's picture is not in this repository

It belongs to the games, which are not released. The builds take it from `game-integration/assets/walkman/walkman-large.png` when it is there. Without it the desktop goes from the cassette straight back to the case, and the phone shows the cassette in its place. The file is the cut that `game-integration/tools/make_walkman_art.py` makes of `TT-Sony-Walkman-plate.png`, with `OUT_WIDTH = 1349` (the plate's own size).

## On the desktop

At the top left is the case. A click on it shows the cassette, another the Walkman, whose keys work, and another the case again (`TapeFace`), as on the phone. Eject goes straight to the case. The order and the pictures are the same on both. An opened tape shows its printed tracks, and the pencil above them shows the list that edits. A new or imported mix starts in that list.
