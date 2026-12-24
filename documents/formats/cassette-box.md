# The plastic case, its sheet and the card box

A cassette lives in a clear plastic case, a printed sheet is folded into that case, and the case slides into a card box. K7 Mix prints the sheet, the labels and the box, and draws the case with the sheet in it. `JewelCaseSheet` and `CassetteBoxDieline` hold the measurements, `CassetteBox` draws everything printed, `JewelCaseShot` traces the plastic, `CassetteShell` draws the cassette. Typst is not used.

| Piece | Size |
| --- | --- |
| Cassette shell (IEC 60094-1) | 100.4 × 63.8 × 12 mm |
| Plastic case | 109.5 × 69.8 × 16.5 mm |
| Sheet: back, spine, front in a row | 65 + 12.5 + 65 mm wide, 101.5 mm high, plus 1.5 mm of bleed |
| Cassette labels | 89 × 16 mm, side A and side B, above the hubs |
| Card box, inside | 71 × 111 × 17.5 mm: the case standing, with room to slide |
| Box, flat | 188 × 172 mm, plus 1.5 mm of bleed |
| Tuck flaps, dust flaps, glue flap | 13, 17 and 11 mm |
| Thumb notch | 7 mm, in the box's front top edge |

Two A4 pages on their side, at real size: the sheet with both labels, and the box, which is built like the tuck boxes Eidokanon lays out (`TuckBoxDieline`). Print at 100 %. The sheet folds back on both sides of its spine; the folds are marked outside it.

## What is on them

The sheet and the box have the same front and back.

- **Front**: the front picture. One narrower than 0.8:1 covers the whole front, cropped to the middle. A wider one, such as a square album cover, lies at the foot across the whole width, under the mark, the title, the subtitle and the stripes. With no picture: the title on the sticker colour.
- **Back**: the track list, set by K7 Mix from the tape: dots up to the times, side A and side B, in the largest type that fits. A track marked `unlisted` is left off. At the foot, the mark and the tape's licence line. A back picture lies faintly under it.
- **Spine, sides, lid and flaps**: the tape's colour, with the title.
- **Faces**: the tape's title face. With `brandFont`, a second one: the words of `brandWords` at the title's ends, the subtitle and the licence line are set in it, and no third face is used. A face that is not on the computer becomes Roboto; Cooper Hewitt travels with K7 Mix.

Keep anything that matters 8 mm below the top of a full front picture: the box's notch is there.

## In the package

Every save draws them again and stores `box/insert.pdf`, `box/box.pdf` and `box/box.webp` (the plastic case beside its cassette). Artwork is stored as JPEG, at most 1200 pixels wide, and one already so is kept byte for byte.

## Without the window

`K7Mix.exe --box tape.k7m [--into folder]` draws a finished tape's case and box again and puts them in the file; the audio is not touched, and a locked tape is refused. With `--into` it also writes both sheets, the box's front and back, the 3D pictures of the case and the box, and the cassette into the folder.
