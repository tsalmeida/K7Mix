using Avalonia;
using Avalonia.Controls;

namespace K7Mix.Views;

/// <summary>Where a button sits in a <see cref="TopBar"/>.</summary>
public enum TopBarZone
{
    /// <summary>Where you are and the way out: the window's views or tabs, back, close, clear.</summary>
    Left,

    /// <summary>The open thing: what acts on the item on screen.</summary>
    Center,

    /// <summary>Tools over the whole: new, import, export, search, reload, settings.</summary>
    Right
}

/// <summary>
/// A copy of CompanionKit's TopBar, kept here because a plain clone of K7 Mix
/// builds without the kit. Keep the two the same.
/// The Tekhnexos top bar: buttons justified left, centred, and right, the same
/// three slots as the site's <c>topBarLeft</c>, <c>topBarCenter</c> and
/// <c>topBarRight</c>. Put a child in a zone with <c>kit:TopBar.Zone="Right"</c>;
/// the default is Left. When the three runs do not fit on one line, each zone
/// takes its own line and wraps inside it, so no button ever leaves the bar.
/// </summary>
public class TopBar : Panel
{
    public const double Gap = 8;

    /// <summary>The least room kept between two zones on one line.</summary>
    public const double ZoneGap = 24;

    public static readonly AttachedProperty<TopBarZone> ZoneProperty =
        AvaloniaProperty.RegisterAttached<TopBar, Control, TopBarZone>("Zone");

    public static TopBarZone GetZone(Control control) => control.GetValue(ZoneProperty);

    public static void SetZone(Control control, TopBarZone zone) => control.SetValue(ZoneProperty, zone);

    static TopBar()
    {
        AffectsParentMeasure<TopBar>(ZoneProperty);
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children)
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var zones = Zones();
        var width = available.Width;
        if (double.IsInfinity(width) || OneLine(zones, width))
        {
            var used = zones.Where(z => z.Count > 0).Sum(RunWidth)
                       + ZoneGap * Math.Max(0, zones.Count(z => z.Count > 0) - 1);
            return new Size(double.IsInfinity(width) ? used : Math.Min(width, used), zones.Max(RunHeight));
        }

        double height = 0;
        foreach (var zone in zones.Where(z => z.Count > 0))
        {
            if (height > 0) height += Gap;
            height += Flow(zone, width, 0, HorizontalZone.Left, arrange: false);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var zones = Zones();
        var width = final.Width;
        if (OneLine(zones, width))
        {
            var height = final.Height;
            var left = zones[0];
            var center = zones[1];
            var right = zones[2];
            var leftEnd = RunWidth(left);
            var rightStart = width - RunWidth(right);
            Place(left, 0, height);
            Place(right, rightStart, height);
            if (center.Count > 0)
            {
                // Centred on the window, nudged only as far as it must be to clear its neighbours.
                var w = RunWidth(center);
                var x = (width - w) / 2;
                var min = left.Count > 0 ? leftEnd + ZoneGap : 0;
                var max = (right.Count > 0 ? rightStart - ZoneGap : width) - w;
                x = Math.Max(min, Math.Min(x, max));
                Place(center, x, height);
            }

            return final;
        }

        double y = 0;
        for (var i = 0; i < zones.Count; i++)
        {
            if (zones[i].Count == 0) continue;
            if (y > 0) y += Gap;
            y += Flow(zones[i], width, y, (HorizontalZone)i, arrange: true);
        }

        return final;
    }

    private enum HorizontalZone { Left, Center, Right }

    private List<List<Control>> Zones()
    {
        var zones = new List<List<Control>> { new(), new(), new() };
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            zones[(int)GetZone(child)].Add(child);
        }

        return zones;
    }

    private static bool OneLine(List<List<Control>> zones, double width)
    {
        var filled = zones.Where(z => z.Count > 0).ToList();
        var needed = filled.Sum(RunWidth) + ZoneGap * Math.Max(0, filled.Count - 1);
        if (needed > width + 0.5) return false;
        // The centre run has to fit between the other two, not just in the sum.
        if (zones[1].Count == 0) return true;
        var w = RunWidth(zones[1]);
        var min = zones[0].Count > 0 ? RunWidth(zones[0]) + ZoneGap : 0;
        var max = (zones[2].Count > 0 ? width - RunWidth(zones[2]) - ZoneGap : width) - w;
        return min <= max + 0.5;
    }

    private static double RunWidth(List<Control> run)
    {
        if (run.Count == 0) return 0;
        return run.Sum(c => c.DesiredSize.Width) + Gap * (run.Count - 1);
    }

    private static double RunHeight(List<Control> run) =>
        run.Count == 0 ? 0 : run.Max(c => c.DesiredSize.Height);

    private static void Place(List<Control> run, double x, double height)
    {
        foreach (var child in run)
        {
            var size = child.DesiredSize;
            child.Arrange(new Rect(x, (height - size.Height) / 2, size.Width, size.Height));
            x += size.Width + Gap;
        }
    }

    /// <summary>Lays a zone out in wrapped lines; returns the height it took.</summary>
    private static double Flow(List<Control> run, double width, double top, HorizontalZone align, bool arrange)
    {
        var lines = new List<List<Control>>();
        var line = new List<Control>();
        double x = 0;
        foreach (var child in run)
        {
            var w = child.DesiredSize.Width;
            if (line.Count > 0 && x + Gap + w > width + 0.5)
            {
                lines.Add(line);
                line = new List<Control>();
                x = 0;
            }

            if (line.Count > 0) x += Gap;
            x += w;
            line.Add(child);
        }

        if (line.Count > 0) lines.Add(line);

        double y = top;
        foreach (var current in lines)
        {
            var h = RunHeight(current);
            if (arrange)
            {
                var w = RunWidth(current);
                var start = align switch
                {
                    HorizontalZone.Center => Math.Max(0, (width - w) / 2),
                    HorizontalZone.Right => Math.Max(0, width - w),
                    _ => 0
                };
                foreach (var child in current)
                {
                    var size = child.DesiredSize;
                    child.Arrange(new Rect(start, y + (h - size.Height) / 2, Math.Min(size.Width, width), size.Height));
                    start += size.Width + Gap;
                }
            }

            y += h;
            if (current != lines[^1]) y += Gap;
        }

        return y - top;
    }
}
