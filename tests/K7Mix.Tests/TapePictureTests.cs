using K7Mix.Core;
using Xunit;

namespace K7Mix.Tests;

public class TapePictureTests
{
    private static MixDocument Mix(params (string Title, int Seconds)[] tracks)
    {
        var mix = new MixDocument { Title = "Nevermind" };
        foreach (var (title, seconds) in tracks)
            mix.Tracks.Add(new MixTrack { Title = title, Duration = TimeSpan.FromSeconds(seconds) });
        return mix;
    }

    [Fact]
    public void A_track_is_printed_as_its_title_dots_and_time()
    {
        var line = Assert.Single(TrackCard.Lay(Mix(("Smells Like Teen Spirit", 301)), 40, s => s.Length));
        Assert.Equal("Smells Like Teen Spirit.............5:01", line.Text + line.Dots + line.Time);
        Assert.Equal(23, line.DotsX);
        Assert.Equal(36, line.TimeX);
    }

    [Fact]
    public void Times_end_at_the_edge_and_dots_share_one_grid()
    {
        double Width(string s) => s.Sum(c => c == '.' ? 0.7 : c == 'i' ? 0.4 : 1.1);
        var lines = TrackCard.Lay(Mix(("Lithium", 257), ("In Bloom", 1255), ("Something in the Way and a great deal more", 60)), 34, Width);
        foreach (var line in lines.Where(l => l.Time.Length > 0))
        {
            Assert.Equal(34, line.TimeX + Width(line.Time), 6);
            Assert.True(line.DotsX >= Width(line.Text) - 1e-9);
            Assert.True(line.DotsX + Width(line.Dots) <= line.TimeX + 1e-9);
            var steps = (34 - line.DotsX) / 0.7;
            Assert.Equal(Math.Round(steps), steps, 6);
            Assert.True(line.Dots.Length >= 2);
        }
        Assert.Equal(4, lines.Count); // the long title takes two
    }

    [Fact]
    public void Two_sides_are_headed_and_one_side_is_not()
    {
        var mix = Mix(("One", 60), ("Two", 60), ("Three", 60));
        Assert.DoesNotContain(TrackCard.Lay(mix, 40, s => s.Length), l => l.Heading);
        mix.SideBStartTrack = 3;
        mix.SideALabel = "Alpha";
        mix.SideBLabel = "Beta";
        Assert.Equal(["Alpha", "", "Beta"], TrackCard.Lay(mix, 40, s => s.Length).Where(l => l.Heading).Select(l => l.Text));
    }

    [Fact]
    public void A_heading_that_wraps_keeps_side_a_together()
    {
        var mix = Mix(("One", 60), ("Two", 60));
        mix.SideBStartTrack = 2;
        mix.SideALabel = "Valliberum Kids - Side A";
        mix.SideBLabel = "B";
        Assert.Equal("Side\u00A0A", TrackCard.Lay(mix, 23, s => s.Length).First(l => l.Ruled).Text);
    }

    [Fact]
    public void A_passage_between_tracks_is_not_printed_and_the_title_is_not_repeated()
    {
        var mix = Mix(("One", 60), ("Transition 1-2", 30), ("Two", 60));
        mix.SideBStartTrack = 3;
        mix.SideALabel = "Nevermind - Side A";
        mix.SideBLabel = "Nevermind - B";
        mix.Tracks[1].Unlisted = true;
        Assert.Equal(["Side A", "One", "", "Side B", "Two"], TrackCard.Lay(mix, 40, s => s.Length).Select(l => l.Text.Replace('\u00A0', ' ')));
    }

    [Fact]
    public void Every_line_of_a_track_knows_its_place_on_the_tape()
    {
        var mix = Mix(("One", 60), ("Transition 1-2", 30), ("Something in the Way and a great deal more", 60));
        mix.SideBStartTrack = 3;
        mix.Tracks[1].Unlisted = true;
        Assert.Equal([-1, 0, -1, -1, 2, 2], TrackCard.Lay(mix, 34, s => s.Length).Select(l => l.Track));
    }

    [Fact]
    public void The_dots_reach_the_time_however_small_the_unit()
    {
        var line = Assert.Single(TrackCard.Lay(Mix(("One", 60)), 58, s => s.Length * 0.2), l => !l.Heading);
        Assert.InRange(line.TimeX - (line.DotsX + line.Dots.Length * 0.2), -0.01, 0.41);
    }

    [Fact]
    public void The_box_and_the_labels_fit_one_a4_sheet_inside_the_printers_margin()
    {
        var (left, top, right, bottom) = CassetteBox.PrintedArea;
        Assert.True(left >= CassetteBox.PrinterMarginMm && top >= CassetteBox.PrinterMarginMm);
        Assert.True(right <= CassetteBox.PaperWidthMm - CassetteBox.PrinterMarginMm);
        Assert.True(bottom <= CassetteBox.PaperHeightMm - 11); // clear of the line at the foot
        using var outline = CassetteBoxDieline.Outline();
        using var printed = CassetteBoxDieline.Printed();
        Assert.Equal(CassetteBoxDieline.SheetWidth, outline.TightBounds.Width, 1);
        Assert.Equal(CassetteBoxDieline.SheetHeight, outline.TightBounds.Height, 1);
        Assert.Equal(CassetteBoxDieline.SheetWidth + 2 * CassetteBoxDieline.Bleed, printed.TightBounds.Width, 1);
        Assert.True(CassetteBoxDieline.Width > CassetteLayout.CassetteHeightMm && CassetteBoxDieline.Height > CassetteLayout.CassetteWidthMm
                    && CassetteBoxDieline.Depth > CassetteLayout.CassetteThicknessMm);
    }

    [Fact]
    public void The_box_stands_beside_its_tape_on_an_empty_ground()
    {
        var mix = Mix(("One", 60));
        mix.Appearance.StickerColor = new HexColor(220, 0, 0);
        mix.Appearance.TapeColor = new HexColor(0, 0, 220);
        var shot = CassetteBox.Pair(mix, 300);
        int red = 0, blue = 0;
        for (var i = 0; i < shot.Bgra.Length; i += 4)
        {
            if (shot.Bgra[i + 3] < 250) continue;
            if (shot.Bgra[i + 2] > shot.Bgra[i] + 100) red++;
            if (shot.Bgra[i] > shot.Bgra[i + 2] + 80) blue++;
        }
        var all = shot.Width * shot.Height;
        Assert.InRange(red, all * 0.12, all * 0.5);
        Assert.InRange(blue, all * 0.12, all * 0.5);
        foreach (var corner in new[] { 0, shot.Width - 1, all - shot.Width, all - 1 })
            Assert.True(shot.Bgra[corner * 4 + 3] < 40);
    }

    [Theory]
    [InlineData(2424.0 / 1080)]
    [InlineData(1920.0 / 1080)]
    [InlineData(1.6)]
    [InlineData(2.6)]
    public void The_walkman_grows_to_a_screen_and_its_parts_stay_where_they_are_shown(double aspect)
    {
        var plate = new byte[900 * 521 * 4];
        void Mark(double x, double y, byte tone) => plate[((int)(y * 521) * 900 + (int)(x * 900)) * 4] = tone;
        Mark(WalkmanPlate.LeftReel.X, WalkmanPlate.LeftReel.Y, 11);
        Mark(WalkmanPlate.RightReel.X, WalkmanPlate.RightReel.Y, 22);
        foreach (var k in WalkmanPlate.Keys) Mark((k.Left + k.Right) / 2, (k.Top + k.Bottom) / 2, (byte)(100 + k.Key));

        var face = new WalkmanPlate.Face(new CassetteBox.Picture(plate, 900, 521), aspect);
        var (w, h) = (face.Picture.Width, face.Picture.Height);
        if (aspect is > 1.75 and < 2.3) Assert.Equal(aspect, w / (double)h, 1);
        int At(double x, double y) => Enumerable.Range(-1, 3).SelectMany(dx => Enumerable.Range(-1, 3), (dx, dy) =>
            (int)face.Picture.Bgra[(((int)(y * h) + dy) * w + (int)(x * w) + dx) * 4]).Max();
        var left = face.Place(WalkmanPlate.LeftReel);
        var right = face.Place(WalkmanPlate.RightReel);
        Assert.Equal(11, At(left.X, left.Y));
        Assert.Equal(22, At(right.X, right.Y));
        foreach (var k in WalkmanPlate.Keys)
        {
            var (x, y) = face.Place((k.Left + k.Right) / 2, (k.Top + k.Bottom) / 2);
            Assert.Equal(100 + (int)k.Key, At(x, y));
            Assert.Equal(k.Key, face.KeyAt(x, y));
        }
        Assert.Null(face.KeyAt(0.3, 0.5));
    }

    [Fact]
    public void The_tape_colours_the_walkman_window_and_nothing_else()
    {
        var plate = new byte[900 * 521 * 4];
        Array.Fill(plate, (byte)80);
        var tinted = WalkmanPlate.Tint(plate, 900, 521, new HexColor(255, 0, 0));
        int At(int x, int y) => tinted[(y * 900 + x) * 4 + 2];
        Assert.True(At(388, 330) > 150);   // the shell between the reels
        Assert.Equal(80, At(231, 252));    // a hub
        Assert.Equal(80, At(400, 60));     // the Walkman's own body
        Assert.Equal(80, At(850, 260));    // a key
    }
}
