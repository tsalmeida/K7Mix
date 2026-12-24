namespace K7Mix.Core;

/// <summary>
/// The track list as it is printed on the back of a tape: the title, a run of dots and
/// the time, the times and the dots standing in columns. The app draws the lines; only
/// the widths of its own type are asked of it.
/// </summary>
public static class TrackCard
{
    /// <summary>The type and the margin for a card this wide: small enough for a title and its time on a narrow one.</summary>
    public static (double Type, double Edge) Fit(double width, double type, double smallest) =>
        (Math.Clamp(width / 24, smallest, type), Math.Min(type * 1.5, width * 0.065));

    /// <summary>One printed line. A long title takes several, and only its last has the dots and the time.</summary>
    public readonly record struct Line(string Text, bool Heading, bool Ruled, string Dots, double DotsX, string Time, double TimeX);

    public static List<Line> Lay(MixDocument mix, double width, Func<string, double> measure)
    {
        var lines = new List<Line>();
        var dot = Math.Max(0.5, measure("."));
        // Room for the longest time and a few dots before it, on every line, so titles all break at one place.
        var times = mix.Tracks.Select(t => MixValidator.FormatMinutes(t.Duration)).ToList();
        var timeWidth = times.Count == 0 ? 0 : times.Max(measure);
        var room = Math.Max(width * 0.3, width - timeWidth - dot * 4);
        var sides = mix.SideBStartTrack is { } b && b > 1 && b <= mix.Tracks.Count;

        for (var i = 0; i < mix.Tracks.Count; i++)
        {
            if (sides && (i == 0 || mix.SideOf(i) != mix.SideOf(i - 1)))
            {
                if (i > 0) lines.Add(new Line("", true, false, "", 0, "", 0));
                var name = mix.SideLabelOf(i) is { Length: > 0 } label ? label.Trim() : mix.SideOf(i) == 0 ? "Side A" : "Side B";
                // "Side A" stays in one piece when the heading takes two lines.
                if (name.LastIndexOf(' ') is > 0 and var gap && name.Length - gap <= 3) name = name[..gap] + '\u00A0' + name[(gap + 1)..];
                var side = Wrap(name, width, measure);
                for (var n = 0; n < side.Count; n++) lines.Add(new Line(side[n], true, n == side.Count - 1, "", 0, "", 0));
            }
            var title = Wrap(mix.Tracks[i].Title.Trim(), room, measure);
            foreach (var part in title.SkipLast(1)) lines.Add(new Line(part, false, false, "", 0, "", 0));

            var last = title[^1];
            var timeX = width - measure(times[i]);
            // The dots stand on one grid, counted from the right, whatever the title before them.
            var right = Math.Floor((width - timeX) / dot + 0.999) * dot;
            var from = measure(last);
            var count = Math.Max(0, (int)Math.Floor((width - right - from) / dot));
            lines.Add(new Line(last, false, false, new string('.', count), width - right - count * dot, times[i], timeX));
        }
        return lines;
    }

    private static List<string> Wrap(string text, double width, Func<string, double> measure)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (measure(longer) <= width) { line = longer; continue; }
            if (line.Length > 0) lines.Add(line);
            line = word;
            while (line.Length > 1 && measure(line) > width) // one word wider than the card
            {
                var fits = line.Length - 1;
                while (fits > 1 && measure(line[..fits]) > width) fits--;
                lines.Add(line[..fits]);
                line = line[fits..];
            }
        }
        lines.Add(line);
        return lines;
    }

    public const int GrainSize = 160;

    /// <summary>The paper's tooth: a tile of faint light and dark specks, BGRA and not premultiplied, to lay over the card.</summary>
    public static byte[] Grain()
    {
        var random = new Random(1979);
        var tile = new byte[GrainSize * GrainSize * 4];
        for (var i = 0; i < tile.Length; i += 4)
        {
            var tone = (byte)(random.Next(2) * 255);
            tile[i] = tile[i + 1] = tile[i + 2] = tone;
            tile[i + 3] = (byte)random.Next(0, 17);
        }
        return tile;
    }
}
