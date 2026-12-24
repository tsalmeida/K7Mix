# The cassette box

A tape's box is one piece of card to print, cut and fold, built like the tuck boxes Eidokanon lays out (`TuckBoxDieline`). `CassetteBoxDieline` holds its measurements, `CassetteBox` draws it, `CassetteShell` draws the cassette. It replaced the jewel-case insert on 24 December 2026; Typst is no longer used.

| Piece | Size |
| --- | --- |
| Cassette shell (IEC 60094-1) | 100.4 × 63.8 × 12 mm |
| Box | 66 × 102.5 × 14 mm, the cassette standing on its short side |
| Flat piece | 171 × 156.5 mm, plus 1.5 mm of bleed |
| Tuck flaps, dust flaps, glue flap | 13, 17 and 11 mm |
| Thumb notch | 7 mm, in the front's top edge |
| Cassette labels | 89 × 16 mm, side A and side B, above the hubs |

The box and both labels fit one A4 page on its side, 4.2 mm clear of the edge, at real size. Print at 100 %.

## What is on it

- **Front**: the front picture. One narrower than 0.8:1 covers the whole front, cropped to the middle. A wider one, such as a square album cover, lies at the foot across the whole width, under the mark, the title, the subtitle and the stripes. With no picture: the title on the sticker colour.
- **Back**: the track list, set by K7 Mix from the tape: dots up to the times, side A and side B, in the largest type that fits. A track marked `unlisted` is left off. At the foot, the mark and the tape's licence line. A back picture lies faintly under it.
- **Sides, lid and flaps**: the tape's colour, with the title.
- **Title face**: the tape's. A face that is not on the computer becomes Roboto.

Keep anything that matters 8 mm below the top of a full front picture: the notch is there.

## In the package

Every save draws the box again and stores `box/box.pdf` and `box/box.webp` (the box beside its cassette). Artwork is stored as JPEG, at most 1200 pixels wide, and one already so is kept byte for byte.

## Without the window

`K7Mix.exe --box tape.k7m [--into folder]` draws a finished tape's box again and puts it in the file; the audio is not touched, and a locked tape is refused. With `--into` it also writes the sheet, the front, the back, the 3D pictures and the cassette into the folder.
