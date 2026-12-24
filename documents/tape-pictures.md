# The box, the Walkman and the printed tracks

Three pictures of a tape, the same on the desktop and on Android. `K7Mix.Core` makes them from raw pixels; each app only paints the letters and shows the result.

- **The box** (`TapeBox`) follows the tuck boxes' packshot in Eidokanon (`TuckBoxPictures.BoxShot`, used by Project Releases): front, side and lid from a little above, a soft shadow, no background. A tape's box is clear plastic round a printed card, so it is traced instead of laid: a rounded clear shell of the Norelco size in `JewelCaseLayout`, the front card (the front picture, or the title on the sticker colour) and the spine (the title on the tape colour) behind it, and a smoked tray. The spine lies along the long edge, as in a real box. The printed insert still has it along the short edge.
- **The Walkman** (`WalkmanPlate`) is the games' own (`game-integration/K7Mix-in-games.md`), with the tape's shell colour in the window and the hubs turning. `WalkmanPlate.Face` grows it to a phone's screen by mirroring strips of its leather, so nothing is stretched. The keys are eject, stop, play, previous and next.
- **The tracks** (`TrackCard`) are printed in the tape's title face and colours: title, dots, time. Dots and times stand in columns. On the phone a face that is only on the computer becomes Cousine.

## The Walkman's picture is not in this repository

It belongs to the games, which are not released. The builds take it from `game-integration/assets/walkman/walkman-large.png` when it is there. Without it the desktop's box does not open into the Walkman, and the phone shows the cassette in its place. The file is the cut that `game-integration/tools/make_walkman_art.py` makes of `TT-Sony-Walkman-plate.png`, with `OUT_WIDTH = 1349` (the plate's own size).

## On the desktop

The box is under the cassette. A click shows the Walkman, whose keys work; another click, or eject, shows the box. An opened tape shows its printed tracks, and the pencil above them shows the list that edits. A new or imported mix starts in that list.
