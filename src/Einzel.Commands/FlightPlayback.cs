using System.Globalization;

using Einzel.Core.Model;

namespace Einzel.Commands;

/// <summary>A stretch of a flight played at one rate.</summary>
/// <param name="FromUs">Where it begins, in microseconds of flight.</param>
/// <param name="ToUs">Where it ends.</param>
/// <param name="PlaySeconds">How long it takes to play, in seconds, at the ordinary speed.</param>
/// <param name="Label">What the instrument is doing in it, or null where the model gives it no name.</param>
public sealed record PlayedStretch(double FromUs, double ToUs, double PlaySeconds, string? Label)
{
    /// <summary>Microseconds of flight that pass in a second of playing.</summary>
    public double UsPerSecond => (ToUs - FromUs) / PlaySeconds;
}

/// <summary>Where one ion is at an instant of its flight.</summary>
/// <param name="Path">Which of the drawn flights it is.</param>
/// <param name="X">Its place, in millimeters.</param>
/// <param name="Y">Its place, in millimeters.</param>
/// <param name="Z">Its place, in millimeters.</param>
/// <param name="EnergyEv">Its kinetic energy there, in electronvolts.</param>
public readonly record struct PlayedIon(int Path, double X, double Y, double Z, double EnergyEv);

/// <summary>An ion drawn on a picture: a dot, in pixels from its top left corner.</summary>
/// <param name="X">Across, in pixels.</param>
/// <param name="Y">Down, in pixels.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
public readonly record struct PlayedDot(double X, double Y, double R, double G, double B);

/// <summary>A piece of the trail behind an ion: a line, in pixels from the picture's top left corner.</summary>
/// <param name="FromX">Its older end, across.</param>
/// <param name="FromY">Its older end, down.</param>
/// <param name="ToX">Its newer end, across.</param>
/// <param name="ToY">Its newer end, down.</param>
/// <param name="WidthPx">How wide it is, in pixels: widest at the ion.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
public readonly record struct PlayedTrail(double FromX, double FromY, double ToX, double ToY, double WidthPx, double R, double G, double B);

/// <summary>
/// A drawn bundle as something that happens: where every ion is at an instant, and how fast the
/// instants go by.
/// </summary>
/// <remarks>
/// <para>
/// <b>From the flights already drawn.</b> Nothing is flown or solved to play them: each drawn path
/// carries when the ion was at each of its points, and between two points the ion is put on the line
/// drawn between them, in proportion to the time. So a dot is always on its line.
/// </para>
/// <para>
/// <b>The rate is declared and said, always</b> (RND-7). A flight of microseconds is watched over
/// seconds, and a viewer cannot see how much it was slowed, so <see cref="Rate"/> goes on the
/// screen for as long as the ions move and on every picture made of them.
/// </para>
/// <para>
/// <b>Each phase of a sequence gets the same time on the screen</b>, whatever it lasts: a trap that
/// holds for milliseconds and ejects in one is all hold at a single rate, and the ejection, which
/// is what somebody plays it to see, goes by between two frames. The rate said changes with the phase.
/// </para>
/// </remarks>
public sealed class FlightPlayback
{
    /// <summary>How long a flight with no phases takes to play at the ordinary speed, in seconds.</summary>
    public const double WholeSeconds = 8.0;

    /// <summary>The longest a sequence takes to play at the ordinary speed, in seconds.</summary>
    public const double MostSeconds = 40.0;

    // A phase is given this long, where there are few enough of them.
    private const double SecondsAPhase = 3.0;

    private readonly ViewportOutcome _outcome;
    private readonly double _low;
    private readonly double _width;
    private (FlightColoring By, IReadOnlyList<(double R, double G, double B)>? Of)? _colors;

    private FlightPlayback(ViewportOutcome outcome, IReadOnlyList<PlayedStretch> stretches)
    {
        _outcome = outcome;
        Stretches = stretches;

        var (low, high) = ViewportPicture.EnergyEnds(outcome);
        (_low, _width) = (low, high - low);
    }

    /// <summary>The stretches the flight is played in, in order and without gaps.</summary>
    public IReadOnlyList<PlayedStretch> Stretches { get; }

    /// <summary>How many ions there are to play.</summary>
    public int Flown => _outcome.Trajectories.Count;

    /// <summary>When the first ion sets out, in microseconds.</summary>
    public double StartUs => Stretches[0].FromUs;

    /// <summary>When the last ion stops, in microseconds.</summary>
    public double EndUs => Stretches[^1].ToUs;

    /// <summary>How long the whole of it takes to play at the ordinary speed, in seconds.</summary>
    public double Seconds => Stretches.Sum(s => s.PlaySeconds);

    /// <summary>A bundle's playback, or null where there is no flight in it to play.</summary>
    /// <param name="outcome">The bundle, as it is drawn.</param>
    /// <returns>The playback; null for a density, which has no ions with places, and for a bundle with no timed path.</returns>
    public static FlightPlayback? Of(ViewportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var (start, end) = (double.PositiveInfinity, double.NegativeInfinity);

        foreach (var path in outcome.Trajectories.Where(Timed))
        {
            start = Math.Min(start, path.TimesUs[0]);
            end = Math.Max(end, path.TimesUs[^1]);
        }

        return end > start ? new FlightPlayback(outcome, Divide(outcome.Probe?.Model.Phases ?? [], start, end)) : null;
    }

    internal static bool Timed(TrajectoryPath path) =>
        path.TimesUs.Count >= 2 && path.TimesUs.Count == path.PointsMm.Count && path.TimesUs.Count == path.EnergyEv.Count;

    private static List<PlayedStretch> Divide(IReadOnlyList<CompiledPhase> phases, double start, double end)
    {
        var parts = new List<(double From, double To, string? Label)>();
        var from = start;

        // Only what an ion is in flight for: a phase after the last has landed is an empty picture. The
        // last phase holds after the sequence ends, so what is past it is still that phase.
        for (var i = 0; i < phases.Count && from < end; i++)
        {
            var to = i == phases.Count - 1 ? end : Math.Min(end, phases[i].EndsAtSeconds * 1e6);

            if (to > from)
            {
                parts.Add((from, to, phases[i].Name));
                from = to;
            }
        }

        if (parts.Count == 0)
        {
            parts.Add((start, end, null));
        }

        var seconds = Math.Clamp(SecondsAPhase * parts.Count, WholeSeconds, MostSeconds) / parts.Count;

        return [.. parts.Select(p => new PlayedStretch(p.From, p.To, seconds, p.Label))];
    }

    /// <summary>The instant of the flight shown after so long playing at the ordinary speed.</summary>
    /// <param name="seconds">Seconds since the start; before it is the start and after the end the end.</param>
    /// <returns>The instant, in microseconds.</returns>
    public double AtUs(double seconds)
    {
        var left = Math.Max(seconds, 0.0);

        foreach (var stretch in Stretches)
        {
            if (left < stretch.PlaySeconds)
            {
                return stretch.FromUs + (left * stretch.UsPerSecond);
            }

            left -= stretch.PlaySeconds;
        }

        return EndUs;
    }

    /// <summary>How long into the playing an instant is shown: <see cref="AtUs"/> the other way round.</summary>
    /// <param name="us">The instant, in microseconds.</param>
    /// <returns>Seconds since the start, at the ordinary speed.</returns>
    public double SecondsAt(double us)
    {
        var before = 0.0;

        foreach (var stretch in Stretches)
        {
            if (us < stretch.ToUs)
            {
                return before + (Math.Max(us - stretch.FromUs, 0.0) / stretch.UsPerSecond);
            }

            before += stretch.PlaySeconds;
        }

        return before;
    }

    /// <summary>The stretch an instant is in; one on a boundary is in the later.</summary>
    /// <param name="us">The instant, in microseconds.</param>
    /// <returns>The stretch.</returns>
    public PlayedStretch StretchAt(double us) => Stretches.FirstOrDefault(s => us < s.ToUs) ?? Stretches[^1];

    /// <summary>Where every ion in flight is at an instant.</summary>
    /// <param name="us">The instant, in microseconds.</param>
    /// <returns>The ions that have set out and not yet stopped, in the order of their paths.</returns>
    public IReadOnlyList<PlayedIon> Ions(double us)
    {
        var ions = new List<PlayedIon>(_outcome.Trajectories.Count);

        for (var p = 0; p < _outcome.Trajectories.Count; p++)
        {
            var path = _outcome.Trajectories[p];

            if (!Timed(path) || us < path.TimesUs[0] || Stopped(path, us))
            {
                continue;
            }

            ions.Add(On(path, p, us).Ion);
        }

        return ions;
    }

    // Where an ion is on its path at an instant, and the last of the path's points at or before it.
    internal static (PlayedIon Ion, int Before) On(TrajectoryPath path, int which, double us)
    {
        int low = 0, high = path.TimesUs.Count - 1;

        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            (low, high) = path.TimesUs[middle] <= us ? (middle, high) : (low, middle);
        }

        var span = path.TimesUs[high] - path.TimesUs[low];
        var f = span > 0.0 ? Math.Clamp((us - path.TimesUs[low]) / span, 0.0, 1.0) : 1.0;
        var (a, b) = (path.PointsMm[low], path.PointsMm[high]);

        return (new PlayedIon(
            which,
            a[0] + (f * (b[0] - a[0])),
            a[1] + (f * (b[1] - a[1])),
            a[2] + (f * (b[2] - a[2])),
            path.EnergyEv[low] + (f * (path.EnergyEv[high] - path.EnergyEv[low]))), low);
    }

    /// <summary>
    /// Whether an ion has stopped by an instant. One still flying when the time ran out has not, at any
    /// instant: a trap's ions are in it at the end. One the calculation gave up on has, where it was
    /// lost track of: nothing says where it is after, and standing still in the picture it would be a trapped ion.
    /// </summary>
    internal static bool Stopped(TrajectoryPath path, double us) =>
        path.TimesUs.Count > 0 && us >= path.TimesUs[^1] && (path.GaveUp || path.End != PathEnd.Unfinished);

    /// <summary>The ions in flight at an instant, as dots on a picture.</summary>
    /// <param name="us">The instant, in microseconds.</param>
    /// <param name="matrix">Column-major 4x4 from millimeters to clip space, as the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width, in pixels.</param>
    /// <param name="heightPx">The picture's height, in pixels.</param>
    /// <param name="coloredBy">What the dots are colored by: what the paths are.</param>
    /// <returns>One dot for each ion on the picture, by default colored by its energy there on the paths' own scale.</returns>
    /// <remarks>Over the picture, as the marks where flights stopped are: an ion inside a tube is what is being watched.</remarks>
    public IReadOnlyList<PlayedDot> Dots(
        double us, IReadOnlyList<double> matrix, double widthPx, double heightPx, FlightColoring coloredBy = FlightColoring.Energy)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        var colors = Colors(coloredBy);
        var dots = new List<PlayedDot>();
        var radius = DotRadiusPxFor(widthPx, heightPx, Flown);

        foreach (var ion in Ions(us))
        {
            var (px, py) = ViewportPicture.OnScreen(matrix, ion.X, ion.Y, ion.Z, widthPx, heightPx);

            if (px >= -radius && py >= -radius && px <= widthPx + radius && py <= heightPx + radius)
            {
                var (r, g, b) = Color(colors, ion.Path, ion.EnergyEv);

                dots.Add(new PlayedDot(px, py, r, g, b));
            }
        }

        return dots;
    }

    // Thirty times a second for one choice of coloring: worked out when it changes.
    private IReadOnlyList<(double R, double G, double B)>? Colors(FlightColoring by) =>
        _colors is { } held && held.By == by ? held.Of : (_colors = (by, FlightColors.Of(_outcome, by))).Value.Of;

    private (double R, double G, double B) Color(IReadOnlyList<(double R, double G, double B)>? colors, int path, double energyEv) =>
        colors is not null
            ? colors[path]
            : ColorRamp.At(_width > 0.0 ? Math.Clamp((energyEv - _low) / _width, 0.0, 1.0) : 0.5);

    /// <summary>How far back a trail goes, in seconds of playing at the ordinary speed.</summary>
    /// <remarks>
    /// Of the ordinary speed whatever is chosen, so a film's frame at any speed is the still at its instant.
    /// </remarks>
    public const double TrailSeconds = 0.6;

    /// <summary>The most of a trail there is, in radii of the ion's dot along the line it is drawn on.</summary>
    /// <remarks>
    /// An ion held in a trap goes to and fro many times in a tenth of a second of playing, and all of it drawn would be
    /// a scribble over the trap and no trail.
    /// </remarks>
    public const double TrailRadii = 12.0;

    /// <summary>The ions a picture may have and still draw their trails; past it they are a fog over the packet's shape.</summary>
    public const int MostTrailed = 400;

    /// <summary>Which way each ion in flight has come: a short piece of its own path, narrowing away from it.</summary>
    /// <param name="us">The instant, in microseconds.</param>
    /// <param name="matrix">Column-major 4x4 from millimeters to clip space, as the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width, in pixels.</param>
    /// <param name="heightPx">The picture's height, in pixels.</param>
    /// <param name="coloredBy">What they are colored by: what the paths are.</param>
    /// <returns>The pieces, the oldest of each trail first; none for more than <see cref="MostTrailed"/> ions.</returns>
    /// <remarks>
    /// A dot says where an ion is and not which way it goes, and in one picture of a film, or a paused one,
    /// nothing else does. Drawn under the dots.
    /// </remarks>
    public IReadOnlyList<PlayedTrail> Trails(
        double us, IReadOnlyList<double> matrix, double widthPx, double heightPx, FlightColoring coloredBy = FlightColoring.Energy)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        var trails = new List<PlayedTrail>();

        if (Flown > MostTrailed)
        {
            return trails;
        }

        var colors = Colors(coloredBy);
        var radius = DotRadiusPxFor(widthPx, heightPx, Flown);
        var most = TrailRadii * radius;
        var since = AtUs(SecondsAt(us) - TrailSeconds);
        var line = new List<(double X, double Y, double Back, double EnergyEv)>();

        for (var p = 0; p < _outcome.Trajectories.Count; p++)
        {
            var path = _outcome.Trajectories[p];

            if (!Timed(path) || us < path.TimesUs[0] || Stopped(path, us))
            {
                continue;
            }

            var (ion, at) = On(path, p, us);
            var (x, y) = ViewportPicture.OnScreen(matrix, ion.X, ion.Y, ion.Z, widthPx, heightPx);

            if (!(x >= -most && y >= -most && x <= widthPx + most && y <= heightPx + most))
            {
                continue;
            }

            line.Clear();
            line.Add((x, y, 0.0, ion.EnergyEv));

            // Back along the path, from point to point, to the place it was at when the trail begins.
            for (var k = at; line[^1].Back < most; k--)
            {
                var first = k < 0 || path.TimesUs[k] <= since;
                var was = first
                    ? On(path, p, Math.Max(since, path.TimesUs[0])).Ion
                    : new PlayedIon(p, path.PointsMm[k][0], path.PointsMm[k][1], path.PointsMm[k][2], path.EnergyEv[k]);
                var (nx, ny) = ViewportPicture.OnScreen(matrix, was.X, was.Y, was.Z, widthPx, heightPx);
                var (lx, ly, back, energy) = line[^1];
                var step = Math.Sqrt(((nx - lx) * (nx - lx)) + ((ny - ly) * (ny - ly)));

                // Nothing a pixel wide is a bend; a path has far more points than a picture has room for.
                if (step >= 1.0 || first)
                {
                    var f = step > 0.0 ? Math.Min(1.0, (most - back) / step) : 0.0;

                    line.Add((lx + (f * (nx - lx)), ly + (f * (ny - ly)), back + (f * step), energy + (f * (was.EnergyEv - energy))));
                }

                if (first)
                {
                    break;
                }
            }

            Narrowing(trails, line, 2.0 * DotColored * radius, colors, p);
        }

        return trails;
    }

    // The line as pieces, each its own width: from the dot's at the ion to nothing where the trail ends.
    private void Narrowing(
        List<PlayedTrail> trails, List<(double X, double Y, double Back, double EnergyEv)> line, double widest,
        IReadOnlyList<(double R, double G, double B)>? colors, int path)
    {
        const int Pieces = 10;

        var whole = line[^1].Back;

        for (var k = line.Count - 1; k > 0; k--)
        {
            var (older, newer) = (line[k], line[k - 1]);
            var length = older.Back - newer.Back;
            var parts = Math.Max(1, (int)Math.Ceiling(Pieces * length / whole));

            for (var i = 0; i < parts && length > 0.0; i++)
            {
                var (a, b) = ((double)i / parts, (i + 1.0) / parts);
                double Between(double from, double to, double f) => from + (f * (to - from));
                var middle = 0.5 * (a + b);
                var (r, g, bl) = Color(colors, path, Between(older.EnergyEv, newer.EnergyEv, middle));

                trails.Add(new PlayedTrail(
                    Between(older.X, newer.X, a), Between(older.Y, newer.Y, a), Between(older.X, newer.X, b), Between(older.Y, newer.Y, b),
                    widest * (1.0 - (Between(older.Back, newer.Back, middle) / whole)), r, g, bl));
            }
        }
    }

    /// <summary>A dot's radius, in pixels, for a picture of this size, its dark edge included.</summary>
    /// <param name="widthPx">The picture's width, in pixels.</param>
    /// <param name="heightPx">The picture's height, in pixels.</param>
    /// <param name="ions">How many ions there are in all; past a hundred the dots are smaller, or a packet of thousands is one blot.</param>
    /// <returns>Seven tenths of a percent of the smaller side, and never under four pixels for a few ions or two and a half for many.</returns>
    public static double DotRadiusPxFor(double widthPx, double heightPx, int ions)
    {
        var few = Math.Max(4.0, 0.007 * Math.Min(widthPx, heightPx));

        return ions <= 100 ? few : Math.Max(2.5, few * Math.Pow(100.0 / ions, 0.25));
    }

    /// <summary>How much of a dot's radius is its color; the rest is a dark edge, so a pale dot shows on white and a dark one on metal.</summary>
    public const double DotColored = 0.72;

    /// <summary>The instant in words, with what the instrument is doing: "12.35 µs, extract".</summary>
    /// <param name="us">The instant, in microseconds.</param>
    /// <returns>The words, to a two-hundredth of the stretch the instant is in.</returns>
    public string Clock(double us)
    {
        var stretch = StretchAt(us);
        var places = Math.Clamp((int)Math.Ceiling(-Math.Log10((stretch.ToUs - stretch.FromUs) / 200.0)), 0, 6);
        var time = us.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + " \u00b5s";

        return stretch.Label is { } label ? time + ", " + label : time;
    }

    /// <summary>How fast the instants go by, in words: "1 second shows 237 ns, slowed 4.2 million times".</summary>
    /// <param name="us">The instant, in microseconds.</param>
    /// <param name="speed">How many times the ordinary speed it is played at.</param>
    /// <returns>The words.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="speed"/> is not above zero.</exception>
    public string Rate(double us, double speed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(speed);

        var shown = StretchAt(us).UsPerSecond * speed;
        var slowed = 1e6 / shown;
        var (amount, unit) = shown < 1e-3 ? (shown * 1e6, "ps") : shown < 1.0 ? (shown * 1e3, "ns") : shown < 1e3 ? (shown, "\u00b5s") : (shown / 1e3, "ms");
        var times = slowed >= 1e9 ? $"{(slowed / 1e9).ToString("G3", CultureInfo.InvariantCulture)} billion"
            : slowed >= 1e6 ? $"{(slowed / 1e6).ToString("G3", CultureInfo.InvariantCulture)} million"
            : slowed.ToString("N0", CultureInfo.InvariantCulture);

        return $"1 second shows {amount.ToString("G3", CultureInfo.InvariantCulture)} {unit}, slowed {times} times";
    }
}
