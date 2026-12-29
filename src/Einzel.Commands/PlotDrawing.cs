using System.Globalization;

using Einzel.Core.Results;

namespace Einzel.Commands;

/// <summary>Which end of a label its anchor is.</summary>
public enum PlotAnchor
{
    /// <summary>The left end.</summary>
    Start,

    /// <summary>The middle.</summary>
    Middle,

    /// <summary>The right end.</summary>
    End,
}

/// <summary>A line or an outline in a drawn plot.</summary>
/// <param name="Points">Its corners, from the top left of the drawing, right and down.</param>
/// <param name="Stroke">The line's color as a hex triplet, or null for none.</param>
/// <param name="Width">How wide the line is.</param>
/// <param name="Fill">The color inside, or null for none.</param>
/// <param name="Closed">Whether the last corner joins the first.</param>
/// <param name="Dashed">Whether the line is dashed.</param>
/// <param name="Opacity">From 0 to 1.</param>
/// <param name="Layer">What it is part of.</param>
public sealed record PlotShape(
    IReadOnlyList<(double X, double Y)> Points,
    string? Stroke,
    double Width = 1.0,
    string? Fill = null,
    bool Closed = false,
    bool Dashed = false,
    double Opacity = 1.0,
    string Layer = "axes");

/// <summary>Words in a drawn plot.</summary>
/// <param name="Text">The words.</param>
/// <param name="X">Where the anchor is, from the left.</param>
/// <param name="Y">Where the baseline is, from the top.</param>
/// <param name="Size">The type size, in the drawing's unit.</param>
/// <param name="Anchor">Which end of the words the anchor is.</param>
/// <param name="Color">As a hex triplet.</param>
public sealed record PlotLabel(
    string Text, double X, double Y, double Size, PlotAnchor Anchor = PlotAnchor.Start, string Color = PlotDrawing.Ink);

/// <summary>The value nearest a place on a drawn plot.</summary>
/// <param name="X">Where it is drawn, from the left.</param>
/// <param name="Y">Where it is drawn, from the top.</param>
/// <param name="Text">What it is, with units.</param>
public sealed record PlotReading(double X, double Y, string Text);

/// <summary>
/// A plot laid out at a size: every line and every word, with where each goes.
/// </summary>
/// <remarks>
/// Worked out here so that the window and a saved figure draw one thing. Neither chooses a tick,
/// a color or a range; each puts these shapes and words on its own surface. The unit is whatever
/// the size was given in - pixels for the window, points of paper for a figure.
/// </remarks>
public sealed class PlotDrawing
{
    /// <summary>The color of axes and words.</summary>
    public const string Ink = "#202428";

    private const string Faint = "#E3E7EA";
    private const string Soft = "#6A737B";
    private const string Caution = "#9A3B00";

    // Told apart by people who do not tell red from green, and in gray (Okabe and Ito).
    private static readonly string[] Colors =
        ["#0072B2", "#D55E00", "#009E73", "#CC79A7", "#E69F00", "#56B4E9", "#505050"];

    private readonly PlotOutcome _plot;
    private readonly double _gapY;
    private readonly (IReadOnlyList<double> X, IReadOnlyList<double> Y) _edges;
    private readonly Scale _x;
    private readonly Scale _y;
    private readonly List<PlotShape> _shapes = [];
    private readonly List<PlotLabel> _labels = [];

    private PlotDrawing(PlotOutcome plot, double width, double height, double size)
    {
        _plot = plot;
        Width = width;
        Height = height;

        var line = 1.35 * size;
        var margin = 0.4 * size;
        var top = margin;

        void Paragraph(string text, double type, string color)
        {
            foreach (var said in Wrapped(text, width - (2.0 * margin), type))
            {
                Say(said, margin, top + type, type, color);
                top += 1.3 * type;
            }
        }

        Paragraph(plot.Title, 1.1 * size, Ink);

        // What the numbers are of, and what is wrong with them, both in sight: a figure travels
        // without the page it was on (GRD-2).
        Paragraph(string.Join("  -  ", plot.Notes), 0.88 * size, Soft);

        var caveats = plot.Warnings.Where(w => w.Severity is not ("Provenance" or "Advisory"))
            .Select(w => WarningWords.Of(w.Code, w.Severity == nameof(WarningSeverity.ValidityViolation))?.Says ?? w.Code).Distinct(StringComparer.Ordinal).ToList();

        if (caveats.Count > 0)
        {
            Paragraph(string.Join(" ", caveats), 0.88 * size, Caution);
        }

        top = Legend(top, size) + (0.25 * size);

        _edges = plot.Map is { } cells ? (Edges(cells.X, plot.X.Logarithmic), Edges(cells.Y, plot.Y.Logarithmic)) : ([], []);

        var (xLow, xHigh) = Range(
            plot.Series.SelectMany(s => s.X).Concat(plot.Gaps.Select(g => g.X)).Concat(plot.X.Reaches).Concat(_edges.X)
                .Concat(plot.Upright is { } mark ? [mark.Value] : []),
            plot.X.Logarithmic,
            plot.Map is not null || plot.Series.Any(s => s.Mark == PlotMark.Bars) ? 0.0 : 0.03);

        // A count or a rate is read by its height, so it stands on zero; a figure of merit is
        // read by how it moves.
        var fromZero = plot.Map is null
            && (plot.Series.Any(s => s.Mark == PlotMark.Bars) || plot.Y.Unit.StartsWith("per ", StringComparison.Ordinal));

        var values = plot.Series.SelectMany(s => s.Y).OfType<double>().Concat(_edges.Y).Concat(plot.Y.Reaches)
            .Concat(plot.Reference is { } across ? [across.Value] : [])
            .Concat(fromZero ? [0.0] : Array.Empty<double>());

        var (yLow, yHigh) = Range(values, plot.Y.Logarithmic, plot.Map is null ? 0.06 : 0.0);
        yLow = fromZero ? 0.0 : yLow;

        // Both ways across a detector are lengths, and a round spot is drawn round. A few times over, as the numbers
        // beside the axis take some of the width.
        for (var pass = 0; pass < 4 && plot.Of == PlotCommand.Landing; pass++)
        {
            var beside = Ticks(yLow, yHigh, logarithmic: false, 5);
            var wide = Math.Max(size, width - (1.6 * size) - margin - (0.5 * size) - beside.Select(t => TextWidth(Tick(t, beside, logarithmic: false), size)).DefaultIfEmpty(0.0).Max());
            var tall = Math.Max(size, height - (2.0 * line) - (0.5 * size) - top - (1.8 * size));
            var each = Math.Max((xHigh - xLow) / wide, (yHigh - yLow) / tall);

            (xLow, xHigh) = About(xLow, xHigh, each * wide);
            (yLow, yHigh) = About(yLow, yHigh, each * tall);
        }

        static (double, double) About(double low, double high, double span) => (0.5 * (low + high - span), 0.5 * (low + high + span));

        var yTicks = Ticks(yLow, yHigh, plot.Y.Logarithmic, 5);
        var yText = yTicks.Select(t => Tick(t, yTicks, plot.Y.Logarithmic)).ToList();

        // A map's color is measured beside it, by a key as an axis measures a height.
        var depths = plot.Map?.Values.OfType<double>().ToList() ?? [];
        var (least, most) = Range(depths, logarithmic: false, 0.0);
        var keyTicks = depths.Count > 0 ? Ticks(least, most, logarithmic: false, 5) : [];
        var keyText = keyTicks.Select(t => Tick(t, keyTicks, logarithmic: false)).ToList();
        var key = depths.Count > 0 ? (2.6 * size) + keyText.Select(t => TextWidth(t, size)).DefaultIfEmpty(0.0).Max() : 0.0;

        if (depths.Count > 0)
        {
            var named = plot.Map!.Value.Text;

            Say(named, width - margin, top + size, size, Ink, PlotAnchor.End);

            if (TextWidth(named, size) + TextWidth(plot.Y.Text, size) + (3.0 * margin) > width)
            {
                top += 1.3 * size;
            }
        }

        Say(plot.Y.Text, margin, top + size, size, Ink);
        top += 1.8 * size;

        Left = margin + yText.Select(t => TextWidth(t, size)).DefaultIfEmpty(0.0).Max() + (0.5 * size);
        Right = Math.Max(Left + size, width - (1.6 * size) - key);
        Top = top;
        Bottom = Math.Max(Top + size, height - (2.0 * line) - (0.5 * size));

        _gapY = Bottom - (0.5 * size);
        _x = new Scale(xLow, xHigh, Left, Right, plot.X.Logarithmic);
        _y = new Scale(yLow, yHigh, Bottom, Top, plot.Y.Logarithmic);

        for (var i = 0; i < yTicks.Count; i++)
        {
            var at = _y.At(yTicks[i]);
            _shapes.Add(new PlotShape([(Left, at), (Right, at)], Faint, 0.07 * size, Layer: "grid"));
            Say(yText[i], Left - (0.4 * size), at + (0.35 * size), size, Ink, PlotAnchor.End);
        }

        var xTicks = Ticks(xLow, xHigh, plot.X.Logarithmic, Math.Max(2, (int)((Right - Left) / (6.5 * size))));

        foreach (var tick in xTicks)
        {
            var at = _x.At(tick);
            _shapes.Add(new PlotShape([(at, Bottom), (at, Bottom + (0.35 * size))], Ink, 0.08 * size));
            Say(Tick(tick, xTicks, plot.X.Logarithmic), at, Bottom + (1.35 * size), size, Ink, PlotAnchor.Middle);
        }

        Say(plot.X.Text, (Left + Right) / 2.0, Bottom + (2.7 * size), size, Ink, PlotAnchor.Middle);

        if (plot.Map is { } map)
        {
            Paint(map, least, most, size);
        }

        if (depths.Count > 0)
        {
            Key(least, most, [.. keyTicks.Zip(keyText)], size);
        }

        if (plot.Reference is { } reference)
        {
            var at = _y.At(reference.Value);
            _shapes.Add(new PlotShape([(Left, at), (Right, at)], Soft, 0.1 * size, Dashed: true, Layer: "reference"));
        }

        if (plot.Upright is { } upright)
        {
            var at = _x.At(upright.Value);
            _shapes.Add(new PlotShape([(at, Top), (at, Bottom)], Ink, 0.12 * size, Layer: "reference"));
        }

        for (var s = 0; s < plot.Series.Count; s++)
        {
            Draw(plot.Series[s], Color(s), size);
        }

        foreach (var gap in plot.Gaps)
        {
            if (gap.Y is { } up)
            {
                var (wide, high) = CellAt(gap.X, up);
                Cross(_x.At(gap.X), _y.At(up), Math.Min(size, Math.Min(wide, high)));
            }
            else
            {
                Cross(_x.At(gap.X), _gapY, size);
            }
        }

        _shapes.Add(new PlotShape([(Left, Top), (Left, Bottom), (Right, Bottom)], Ink, 0.1 * size));
    }

    /// <summary>Lays a plot out at a size.</summary>
    /// <param name="plot">The plot.</param>
    /// <param name="width">How wide.</param>
    /// <param name="height">How high.</param>
    /// <param name="textSize">The type size, in the same unit.</param>
    /// <returns>The drawing.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plot"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is not positive.</exception>
    public static PlotDrawing For(PlotOutcome plot, double width, double height, double textSize)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(textSize);

        return new PlotDrawing(plot, width, height, textSize);
    }

    /// <summary>How wide the drawing is.</summary>
    public double Width { get; }

    /// <summary>How high it is.</summary>
    public double Height { get; }

    /// <summary>The left edge of the plotted area.</summary>
    public double Left { get; }

    /// <summary>The right edge of the plotted area.</summary>
    public double Right { get; }

    /// <summary>The top edge of the plotted area.</summary>
    public double Top { get; }

    /// <summary>The bottom edge of the plotted area, where the horizontal axis is.</summary>
    public double Bottom { get; }

    /// <summary>Every line and outline, in the order they are painted.</summary>
    public IReadOnlyList<PlotShape> Shapes => _shapes;

    /// <summary>Every label, painted over the shapes.</summary>
    public IReadOnlyList<PlotLabel> Labels => _labels;

    /// <summary>The color a series is drawn in.</summary>
    /// <param name="index">Its place in the plot.</param>
    /// <returns>A hex triplet.</returns>
    public static string Color(int index) => Colors[index % Colors.Length];

    /// <summary>Where a pair of values is drawn.</summary>
    /// <param name="x">On the horizontal axis.</param>
    /// <param name="y">On the vertical axis.</param>
    /// <returns>The place, from the top left.</returns>
    public (double X, double Y) At(double x, double y) => (_x.At(x), _y.At(y));

    /// <summary>The value nearest a place, for somebody pointing at the plot.</summary>
    /// <param name="x">From the left.</param>
    /// <param name="y">From the top.</param>
    /// <returns>The value, or null outside the plotted area or where there is none.</returns>
    /// <remarks>
    /// A histogram is read by the bin under the pointer, whatever the height; anything else by
    /// the nearest mark. A place a scan got nothing from is read as its reason.
    /// </remarks>
    public PlotReading? Nearest(double x, double y)
    {
        var slack = 0.02 * Width;

        if (x < Left - slack || x > Right + slack || y < Top - slack || y > Bottom + slack)
        {
            return null;
        }

        if (_plot.Map is { } map)
        {
            return Cell(map, x, y);
        }

        // Which is nearest first, and what it says once: this is asked at every move of the
        // pointer, and a landing pattern may have a hundred thousand places on it.
        var least = double.PositiveInfinity;
        var (bestSeries, bestAt) = (-1, -1);

        bool Nearer(double far)
        {
            if (!(far < least))
            {
                return false;
            }

            least = far;

            return true;
        }

        for (var s = 0; s < _plot.Series.Count; s++)
        {
            var series = _plot.Series[s];

            for (var i = 0; i < series.Y.Count; i++)
            {
                if (series.Y[i] is not { } value)
                {
                    continue;
                }

                double far;

                if (series.Mark == PlotMark.Bars)
                {
                    if (x < _x.At(series.X[i]) || x > _x.At(series.X[i + 1]))
                    {
                        continue;
                    }

                    // Of two histograms over the same bins, the one whose top is nearer.
                    far = Math.Abs(_y.At(value) - y);
                }
                else
                {
                    var (px, py) = At(series.X[i], value);
                    far = ((px - x) * (px - x)) + ((py - y) * (py - y));
                }

                if (Nearer(far))
                {
                    (bestSeries, bestAt) = (s, i);
                }
            }
        }

        PlotGap? reason = null;

        foreach (var gap in _plot.Gaps)
        {
            var across = _x.At(gap.X) - x;

            if (Nearer((across * across) + ((_gapY - y) * (_gapY - y))))
            {
                reason = gap;
            }
        }

        if (reason is not null)
        {
            return new PlotReading(_x.At(reason.X), _gapY, $"{Number(reason.X)}{Unit(_plot.X)}: {reason.Why}");
        }

        return bestAt < 0 ? null : Said(bestSeries, bestAt);
    }

    /// <summary>What a map holds in the cell under the pointer.</summary>
    private PlotReading? Cell(PlotMap map, double x, double y)
    {
        var (i, j) = (Between(_edges.X, _x, x), Between(_edges.Y, _y, y));

        if (i < 0 || j < 0)
        {
            return null;
        }

        var place = $"{Number(map.X[i])}{Unit(_plot.X)}, {Number(map.Y[j])}{Unit(_plot.Y)}";

        var said = map.Values[(j * map.X.Count) + i] is { } value
            ? Number(value) + Unit(map.Value)
            : _plot.Gaps.FirstOrDefault(g => g.X == map.X[i] && g.Y == map.Y[j])?.Why;

        // One a scan has not come to yet has nothing to say.
        return said is null ? null : new PlotReading(_x.At(map.X[i]), _y.At(map.Y[j]), $"{place}: {said}");
    }

    private static int Between(IReadOnlyList<double> edges, Scale scale, double at)
    {
        for (var i = 0; i + 1 < edges.Count; i++)
        {
            var (a, b) = (scale.At(edges[i]), scale.At(edges[i + 1]));

            if (at >= Math.Min(a, b) && at <= Math.Max(a, b))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Where the cells round a row of places meet: half way between, and as far beyond each end.</summary>
    private static List<double> Edges(IReadOnlyList<double> places, bool logarithmic)
    {
        // Half way by ratio on an axis spaced by ratio, of negative values as of positive ones.
        double Half(double a, double b) => logarithmic ? Math.Sign(a) * Math.Sqrt(a * b) : 0.5 * (a + b);
        double Beyond(double end, double inner) => logarithmic ? end * end / inner : (2.0 * end) - inner;

        if (places.Count < 2)
        {
            return [.. places];
        }

        return
        [
            Beyond(places[0], Half(places[0], places[1])),
            .. places.Zip(places.Skip(1), Half),
            Beyond(places[^1], Half(places[^1], places[^2])),
        ];
    }

    private (double Wide, double High) CellAt(double x, double y)
    {
        static double Size(IReadOnlyList<double> edges, Scale scale, double at)
        {
            var i = Between(edges, scale, scale.At(at));

            return i < 0 ? 0.0 : Math.Abs(scale.At(edges[i + 1]) - scale.At(edges[i]));
        }

        return (Size(_edges.X, _x, x), Size(_edges.Y, _y, y));
    }

    private void Paint(PlotMap map, double least, double most, double size)
    {
        for (var k = 0; k < map.Values.Count; k++)
        {
            if (map.Values[k] is not { } value)
            {
                continue;
            }

            var (i, j) = (k % map.X.Count, k / map.X.Count);
            var (left, right) = (_x.At(_edges.X[i]), _x.At(_edges.X[i + 1]));
            var (low, high) = (_y.At(_edges.Y[j]), _y.At(_edges.Y[j + 1]));
            var color = Hex((value - least) / (most - least));

            // Stroked in its own color, or the paper shows between one cell and the next.
            _shapes.Add(new PlotShape([(left, low), (right, low), (right, high), (left, high)], color, 0.05 * size, color, Closed: true, Layer: "data"));
        }
    }

    private void Key(double least, double most, IReadOnlyList<(double At, string Text)> ticks, double size)
    {
        const int steps = 48;

        var left = Right + (1.0 * size);
        var right = left + (0.9 * size);
        var scale = new Scale(least, most, Bottom, Top, Logarithmic: false);

        for (var i = 0; i < steps; i++)
        {
            var (low, high) = (Bottom + ((Top - Bottom) * i / steps), Bottom + ((Top - Bottom) * (i + 1) / steps));
            var color = Hex((i + 0.5) / steps);

            _shapes.Add(new PlotShape([(left, low), (right, low), (right, high), (left, high)], color, 0.05 * size, color, Closed: true, Layer: "key"));
        }

        foreach (var (at, text) in ticks)
        {
            var y = scale.At(at);
            _shapes.Add(new PlotShape([(right, y), (right + (0.3 * size), y)], Ink, 0.08 * size, Layer: "key"));
            Say(text, right + (0.5 * size), y + (0.35 * size), size, Ink);
        }
    }

    private static string Hex(double fraction)
    {
        var (r, g, b) = ColorRamp.Depth(fraction);

        static int Of(double part) => (int)Math.Round(255.0 * part);

        return string.Create(CultureInfo.InvariantCulture, $"#{Of(r):X2}{Of(g):X2}{Of(b):X2}");
    }

    private PlotReading Said(int s, int i)
    {
        var series = _plot.Series[s];
        var named = _plot.Series.Count > 1 ? series.Name + ", " : string.Empty;
        var value = series.Y[i]!.Value;
        var said = $": {Number(value)}{Unit(_plot.Y)}";

        if (series.Mark != PlotMark.Bars)
        {
            var (px, py) = At(series.X[i], value);

            return new PlotReading(px, py, $"{named}{Number(series.X[i])}{Unit(_plot.X)}{said}");
        }

        var (from, to) = (series.X[i], series.X[i + 1]);

        return new PlotReading(
            (_x.At(from) + _x.At(to)) / 2.0, _y.At(value), $"{named}{Number(from)} to {Number(to)}{Unit(_plot.X)}{said}");
    }

    private static string Unit(PlotAxis axis) => axis.Unit is "1" or "" ? string.Empty : " " + axis.Unit;

    private static string Number(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

    private void Say(string text, double x, double y, double size, string color, PlotAnchor anchor = PlotAnchor.Start) =>
        _labels.Add(new PlotLabel(text, x, y, size, anchor, color));

    private double Legend(double top, double size)
    {
        var entries = new List<(string Text, string Color, bool Dashed, bool Cross)>();

        if (_plot.Series.Count > 1)
        {
            entries.AddRange(_plot.Series.Select((s, i) => (s.Name, Color(i), false, false)));
        }

        if (_plot.Reference is { } reference)
        {
            entries.Add((reference.Name, Soft, true, false));
        }

        if (_plot.Upright is { } upright)
        {
            entries.Add((upright.Name, Ink, false, false));
        }

        if (_plot.Gaps.Count > 0)
        {
            entries.Add(("no value there", Caution, false, true));
        }

        if (entries.Count == 0)
        {
            return top;
        }

        var start = 0.4 * size;
        var x = start;
        var y = top + (1.1 * size);

        foreach (var (text, color, dashed, cross) in entries)
        {
            var wide = (1.9 * size) + TextWidth(text, size) + size;

            if (x > start && x + wide > Width)
            {
                x = start;
                y += 1.3 * size;
            }

            if (cross)
            {
                Cross(x + (0.75 * size), y - (0.35 * size), size);
            }
            else
            {
                _shapes.Add(new PlotShape(
                    [(x, y - (0.35 * size)), (x + (1.5 * size), y - (0.35 * size))], color, (dashed ? 0.1 : 0.22) * size, Dashed: dashed, Layer: "legend"));
            }

            Say(text, x + (1.9 * size), y, 0.92 * size, Ink);
            x += wide;
        }

        return y + (0.6 * size);
    }

    private void Cross(double x, double y, double size)
    {
        var arm = 0.28 * size;

        _shapes.Add(new PlotShape([(x - arm, y - arm), (x + arm, y + arm)], Caution, 0.11 * size, Layer: "gaps"));
        _shapes.Add(new PlotShape([(x - arm, y + arm), (x + arm, y - arm)], Caution, 0.11 * size, Layer: "gaps"));
    }

    // How many values a curve may have and still show each as a mark.
    private const int MostMarked = 60;

    private void Draw(PlotSeries series, string color, double size)
    {
        if (series.Mark == PlotMark.Bars)
        {
            var outline = new List<(double X, double Y)> { At(series.X[0], 0.0) };

            for (var i = 0; i < series.Y.Count; i++)
            {
                outline.Add(At(series.X[i], series.Y[i] ?? 0.0));
                outline.Add(At(series.X[i + 1], series.Y[i] ?? 0.0));
            }

            outline.Add(At(series.X[^1], 0.0));

            _shapes.Add(new PlotShape(outline, null, 0.0, color, Closed: true, Opacity: 0.28, Layer: "data"));
            _shapes.Add(new PlotShape(outline, color, 0.12 * size, Layer: "data"));

            return;
        }

        if (series.Mark == PlotMark.Line)
        {
            var run = new List<(double X, double Y)>();

            for (var i = 0; i <= series.Y.Count; i++)
            {
                if (i < series.Y.Count && series.Y[i] is { } value)
                {
                    run.Add(At(series.X[i], value));
                    continue;
                }

                // A place with no value breaks the line: joining across it would draw values
                // nobody computed.
                if (run.Count > 1)
                {
                    _shapes.Add(new PlotShape([.. run], color, 0.16 * size, Layer: "data"));
                }
                else if (run.Count == 1 && series.Y.Count > MostMarked)
                {
                    // A value alone between two gaps has no line to be on, and no mark below.
                    Dot(run[0], 0.16 * size, color, 1.0);
                }

                run.Clear();
            }

            // A mark at each value too, while there are few enough to tell apart.
            if (series.Y.Count > MostMarked)
            {
                return;
            }
        }

        // Smaller where there are many, so a packet of thousands keeps its shape.
        var radius = series.Mark == PlotMark.Line
            ? 0.26 * size
            : Math.Clamp(6.0 / Math.Sqrt(Math.Max(1, series.Y.Count)), 0.1, 0.28) * size;

        for (var i = 0; i < series.Y.Count; i++)
        {
            if (series.Y[i] is { } value)
            {
                Dot(At(series.X[i], value), radius, color, series.Mark == PlotMark.Line ? 1.0 : 0.7);
            }
        }
    }

    private void Dot((double X, double Y) at, double radius, string color, double opacity)
    {
        const int sides = 10;

        _shapes.Add(new PlotShape(
            [.. Enumerable.Range(0, sides).Select(i => (
                at.X + (radius * Math.Cos(2.0 * Math.PI * i / sides)),
                at.Y + (radius * Math.Sin(2.0 * Math.PI * i / sides))))],
            null,
            0.0,
            color,
            Closed: true,
            Opacity: opacity,
            Layer: "data"));
    }

    // A fair width for a sans-serif face: enough to leave room by, not to set type by.
    private static double TextWidth(string text, double size) => 0.56 * size * text.Length;

    private static IEnumerable<string> Wrapped(string text, double width, double size)
    {
        var line = string.Empty;

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : line + " " + word;

            if (line.Length > 0 && TextWidth(longer, size) > width)
            {
                yield return line;
                line = word;
            }
            else
            {
                line = longer;
            }
        }

        if (line.Length > 0)
        {
            yield return line;
        }
    }

    /// <summary>The ends of an axis: the values' own, with a margin.</summary>
    private static (double Low, double High) Range(IEnumerable<double> values, bool logarithmic, double margin)
    {
        var low = double.PositiveInfinity;
        var high = double.NegativeInfinity;

        if (logarithmic)
        {
            var all = values.Where(double.IsFinite).ToList();

            // A range below zero is spaced by ratio as well as one above it, -100 V to -10 kV:
            // the same axis by magnitude, with its signs, and still rising to the right.
            if (all.Count > 0 && all.TrueForAll(v => v < 0.0))
            {
                var (least, most) = Range(all.Select(v => -v), logarithmic: true, margin);

                return (-most, -least);
            }

            values = all;
        }

        foreach (var value in values)
        {
            if (double.IsFinite(value) && (!logarithmic || value > 0.0))
            {
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }
        }

        if (low > high)
        {
            return logarithmic ? (0.1, 10.0) : (0.0, 1.0);
        }

        if (logarithmic)
        {
            var wide = Math.Max(Math.Log10(high / low), 1.0) * Math.Max(margin, 0.01);

            return (low * Math.Pow(10.0, -wide), high * Math.Pow(10.0, wide));
        }

        // One value everywhere still needs an axis: a tenth of it either side, or one.
        if (high - low <= 1e-12 * Math.Max(Math.Abs(low), Math.Abs(high)))
        {
            var half = low == 0.0 ? 1.0 : 0.1 * Math.Abs(low);

            return (low - half, high + half);
        }

        return (low - (margin * (high - low)), high + (margin * (high - low)));
    }

    /// <summary>Round values across a range, about as many as asked for.</summary>
    private static List<double> Ticks(double low, double high, bool logarithmic, int wanted)
    {
        var ticks = new List<double>();

        if (logarithmic && high < 0.0)
        {
            return [.. Ticks(-high, -low, logarithmic: true, wanted).Select(t => -t).Reverse()];
        }

        if (logarithmic)
        {
            var decades = Math.Log10(high / low);
            double[] within = decades < 2.0 ? [1.0, 2.0, 5.0] : [1.0];
            var skip = Math.Max(1, (int)Math.Ceiling(decades / wanted));

            for (var decade = (int)Math.Floor(Math.Log10(low)); decade <= Math.Ceiling(Math.Log10(high)); decade += skip)
            {
                ticks.AddRange(within.Select(w => w * Math.Pow(10.0, decade)).Where(t => t >= low && t <= high));
            }

            return ticks;
        }

        var rough = (high - low) / wanted;
        var power = Math.Pow(10.0, Math.Floor(Math.Log10(rough)));
        var step = (rough / power) switch { <= 1.0 => 1.0, <= 2.0 => 2.0, <= 5.0 => 5.0, _ => 10.0 } * power;

        // Counted from the first rather than added up, so the last is as round as the first.
        for (var i = Math.Ceiling((low / step) - 1e-9); i * step <= high + (1e-9 * step); i++)
        {
            ticks.Add(i * step);
        }

        return ticks;
    }

    private static string Tick(double value, List<double> ticks, bool logarithmic)
    {
        if (logarithmic || ticks.Count < 2)
        {
            return value.ToString("G4", CultureInfo.InvariantCulture);
        }

        var step = ticks[1] - ticks[0];
        var most = ticks.Max(Math.Abs);

        if (most >= 1e6 || most < 1e-3)
        {
            var figures = Math.Clamp((int)Math.Ceiling(Math.Log10(most / step)), 0, 8);

            return Math.Abs(value) < 1e-9 * step
                ? "0"
                : value.ToString("0." + new string('#', figures) + "e0", CultureInfo.InvariantCulture);
        }

        var decimals = Math.Clamp(-(int)Math.Floor(Math.Log10(step) + 1e-9), 0, 10);
        var text = value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        // A tick a rounding below zero is zero.
        return text.Trim('-', '0', '.').Length == 0 ? text.TrimStart('-') : text;
    }

    /// <summary>Maps values along an axis to places along it.</summary>
    private readonly record struct Scale(double Low, double High, double From, double To, bool Logarithmic)
    {
        public double At(double value)
        {
            var along = Logarithmic
                // A ratio, so that an axis of negative values works as one of positive ones does.
                ? Math.Log(Math.Max(value / Low, double.Epsilon)) / Math.Log(High / Low)
                : (value - Low) / (High - Low);

            return From + (along * (To - From));
        }
    }
}
