using System.Globalization;

using Einzel.Core.Geometry;
using Einzel.Core.Results;

namespace Einzel.Commands;

/// <summary>The ions of a model, drawn as running over its potential surface.</summary>
/// <remarks>
/// <para>
/// <b>An ion is drawn on the surface at the point of the plane it is over</b>, and not at a height of
/// its own: the picture is of a ball on a landscape, and one floating above it or sunk in it reads as
/// neither. Its line is laid on the very triangles the surface is drawn from, so it is not lost under a
/// hill's slope or lifted off it.
/// </para>
/// <para>
/// <b>What that hides is measured and said.</b> An ion off the plane is at another potential than the
/// one drawn under it, so the greatest difference is read from the field at places the ions went, and told
/// from the one a surface of too few samples makes. It is read along the lines as drawn, and not only at the points
/// a flight was recorded at, which may be farther apart than the part of the plane drawn is wide. And in a
/// field that varies the ions flew through all of it, over a surface that is one instant's.
/// </para>
/// </remarks>
public sealed class SurfaceIons
{
    /// <summary>The color of a flight over free space: near black, which no potential is drawn in.</summary>
    internal static readonly (double R, double G, double B) Ink = (0.05, 0.05, 0.08);

    /// <summary>How far, as a share of the range drawn, an ion's own potential may be from the surface under it unremarked.</summary>
    internal const double UnremarkedGap = 0.05;

    /// <summary>The most ions drawn.</summary>
    /// <remarks>Two thousand flights of one beam are a solid black wedge, with the surface it was to be seen on under it.</remarks>
    public const int MostDrawn = 100;

    /// <summary>The most places the ions' own potential is read at.</summary>
    private const int MostReadings = 20_000;

    /// <summary>How wide a flight is drawn, in pixels: in black, and in a color.</summary>
    private const double LineWidthPx = 1.8;

    private const double ColoredWidthPx = 2.4;

    /// <summary>How wide the white under a colored flight is, in pixels.</summary>
    private const double EdgeWidthPx = 4.4;

    /// <summary>How finely the plane is divided to find which lines lie over which: about the width of a line on a picture filled by the longer side.</summary>
    private const int CellsAcross = 500;

    /// <summary>The share of a color's own course that has to be clear of the ones drawn over it for the picture to show it.</summary>
    private const double SeenShare = 0.1;

    private readonly IReadOnlyList<TrajectoryPath> _flown;

    /// <summary>The flights on the picture, and which of them each line is of.</summary>
    private readonly IReadOnlyList<TrajectoryPath> _over;
    private readonly IReadOnlyList<int> _flightOf;

    /// <summary>The length of a cell of the plane, in millimeters; see <see cref="CellsAcross"/>.</summary>
    private readonly double _cellMm;

    /// <summary>What each coloring makes of them, made once: a surface being turned asks at every frame, and from two threads.</summary>
    private readonly Lazy<Colored> _byRatio;
    private readonly Lazy<Colored> _byFate;

    private SurfaceIons(
        PictureLayer layer,
        IReadOnlyList<int> flightOf,
        IReadOnlyList<TrajectoryPath> flown,
        IReadOnlyList<TrajectoryPath> over,
        double cellMm,
        double? offPlaneMm,
        double? heightGap,
        IReadOnlyList<ValidityWarning> warnings)
    {
        Layer = layer;
        _flightOf = flightOf;
        _flown = flown;
        _over = over;
        _cellMm = cellMm;
        _byRatio = new Lazy<Colored>(() => Color(FlightColoring.MassToCharge));
        _byFate = new Lazy<Colored>(() => Color(FlightColoring.Fate));
        OffPlaneMm = offPlaneMm;
        HeightGap = heightGap;
        Warnings = warnings;
    }

    /// <summary>How many ions were flown.</summary>
    public int Flown => _flown.Count;

    /// <summary>How many are drawn: of at most <see cref="MostDrawn"/> taken from those flown, the ones that pass over the surface.</summary>
    public int Drawn => _over.Count;

    /// <summary>The farthest any of them is from the plane while over the surface, in millimeters; null where none is drawn.</summary>
    public double? OffPlaneMm { get; }

    /// <summary>
    /// The greatest difference found between the height an ion is drawn at and the same quantity where it
    /// was, at the instant drawn, in the surface's unit; null where it was read nowhere.
    /// </summary>
    public double? HeightGap { get; }

    /// <summary>What qualifies the flights, and drawing them here; what a coloring adds is in <see cref="WarningsOf"/>.</summary>
    internal IReadOnlyList<ValidityWarning> Warnings { get; }

    /// <summary>The lines in black, in the surface picture's own frame.</summary>
    internal PictureLayer Layer { get; }

    /// <summary>The lines as they are drawn, a color over every edge.</summary>
    /// <param name="by">What they are colored by; null for black.</param>
    /// <remarks>
    /// <b>A colored line has a white edge</b>, because the surface has colors of its own and they mean volts: the red
    /// of a lost ion is nearly that of the mesh lines on a positive hill, and the darkest of the mass-to-charge
    /// colors are lost on a conductor. With white on both sides a line is told from what it crosses, and its color
    /// is the same everywhere: over metal it needs no paler form, as black does.
    /// </remarks>
    internal IReadOnlyList<PictureLayer> Layers(FlightColoring? by) => Of(by)?.Layers ?? [Layer];

    /// <summary>What each color on the picture means, and how many of the ions flown have it.</summary>
    /// <param name="by">What the ions are colored by; null for black.</param>
    /// <returns>An entry for each color drawn; empty for black.</returns>
    /// <remarks>
    /// Counted over the ions flown and not the hundred of them drawn, which are not in proportion where a
    /// kind is rare. A kind that never passes over what is drawn has no entry: its color is not on the picture.
    /// </remarks>
    public IReadOnlyList<ViewportPicture.StopKeyEntry> Key(FlightColoring? by) => Of(by)?.Key ?? [];

    /// <summary>What qualifies a picture of them in these colors: <see cref="Warnings"/>, and any color that is under others.</summary>
    /// <param name="by">What the ions are colored by; null for black.</param>
    internal IReadOnlyList<ValidityWarning> WarningsOf(FlightColoring? by) =>
        Of(by)?.Hidden is { } hidden ? [.. Warnings, hidden] : Warnings;

    /// <summary>The ions in one coloring; null for black.</summary>
    /// <remarks>
    /// Not by energy: the ion's speed changes with every hill, which is what the picture shows, and one color for a
    /// flight is an average over all of them.
    /// </remarks>
    private Colored? Of(FlightColoring? by) => by switch
    {
        null => null,
        FlightColoring.MassToCharge => _byRatio.Value,
        FlightColoring.Fate => _byFate.Value,
        _ => throw new ArgumentException("ions over a surface are black, or colored by mass-to-charge or by how they ended", nameof(by)),
    };

    /// <summary>Colors the ions.</summary>
    /// <remarks>
    /// <b>The colors lie over each other in one order, the rarest on top.</b> Ions of any mass follow one path through a
    /// static field, and of lines in one place rounding chose which was seen, sample by sample: three species from one
    /// source were a line dotted in three colors, and the few lost out of a beam were specks in it. The rarest is the
    /// one a common color would hide. What is under it is still hidden, and is named.
    /// </remarks>
    private Colored Color(FlightColoring by)
    {
        var paint = FlightColors.Painter(_flown, by)!;
        var colors = _over.Select(paint).ToList();
        var key = (by == FlightColoring.Fate ? ViewportPicture.EndKey(_flown) : FlightColors.RatioKey(_flown))
            .Where(entry => colors.Contains((entry.R, entry.G, entry.B)))
            .ToList();

        // One layer to a color, the commonest first and lowest.
        var layers = new List<PictureLayer>
        {
            new("ion-edges", [], [.. Layer.Lines.Select(l => new PictureLine(l.PointsMm, 1.0, 1.0, 1.0))], 1.0, WritesDepth: false) { LineWidthPx = EdgeWidthPx, Rank = 1 },
        };

        foreach (var entry in key.OrderByDescending(entry => entry.Count))
        {
            layers.Add(Layer with
            {
                Lines = [.. Layer.Lines.Where((_, k) => colors[_flightOf[k]] == (entry.R, entry.G, entry.B)).Select(l => new PictureLine(l.PointsMm, entry.R, entry.G, entry.B))],
                LineWidthPx = ColoredWidthPx,
                Rank = layers.Count + 1,
            });
        }

        // From the top down, what of each color's course no color over it has taken.
        var taken = new HashSet<(int U, int V)>();
        var hidden = new List<string>();

        foreach (var (entry, layer) in key.OrderByDescending(entry => entry.Count).Zip(layers.Skip(1)).Reverse())
        {
            var course = layer.Lines.SelectMany(line => Cells(line.PointsMm)).ToHashSet();

            if (course.Count(cell => !taken.Contains(cell)) < SeenShare * course.Count)
            {
                hidden.Add(entry.Label);
            }

            // With the cells beside it, since a line has a width and two along one path can be a cell apart.
            foreach (var (u, v) in course)
            {
                for (var k = 0; k < 9; k++)
                {
                    taken.Add((u + (k % 3) - 1, v + (k / 3) - 1));
                }
            }
        }

        hidden.Reverse();

        return new Colored(layers, key, hidden.Count == 0 ? null : new ValidityWarning(
            "render.ion-colors-overlap",
            $"ions of different colors ran along the same path, so the picture hardly shows {string.Join(", ", hidden)}: a line there has the color of the rarest ions on it",
            WarningSeverity.Qualified));
    }

    /// <summary>The cells of the plane a line passes over.</summary>
    private IEnumerable<(int U, int V)> Cells(IReadOnlyList<double> pointsMm)
    {
        for (var p = 3; p < pointsMm.Count; p += 3)
        {
            var (u, v) = (pointsMm[p - 3] / _cellMm, pointsMm[p - 1] / _cellMm);
            var (du, dv) = ((pointsMm[p] / _cellMm) - u, (pointsMm[p + 2] / _cellMm) - v);
            var pieces = Math.Max(1, (int)Math.Ceiling(2.0 * Math.Max(Math.Abs(du), Math.Abs(dv))));

            for (var k = 0; k <= pieces; k++)
            {
                yield return ((int)Math.Floor(u + (du * k / pieces)), (int)Math.Floor(v + (dv * k / pieces)));
            }
        }
    }

    /// <summary>The ions in one coloring: the lines, what the colors mean, and which of them the others hide.</summary>
    private sealed record Colored(IReadOnlyList<PictureLayer> Layers, IReadOnlyList<ViewportPicture.StopKeyEntry> Key, ValidityWarning? Hidden);

    /// <summary>Flies a model's ions and lays them on a surface.</summary>
    /// <param name="probe">The field the surface was sampled from.</param>
    /// <param name="surface">The surface.</param>
    /// <param name="request">What it was sampled for.</param>
    /// <param name="mmPerUnit">The height scale.</param>
    internal static SurfaceIons Over(FieldProbe probe, PotentialSurface surface, SurfaceRequest request, double mmPerUnit)
    {
        var warnings = new List<ValidityWarning>();
        var flown = ViewportCommand.Flights(probe, warnings);

        var flights = Chosen(flown);
        var ground = new Ground(surface);
        var lines = new List<PictureLine>();
        var flightOf = new List<int>();
        var over = new List<TrajectoryPath>();

        foreach (var flight in flights)
        {
            var before = lines.Count;

            Lay(ground, flight.PointsMm, mmPerUnit, lines);

            if (lines.Count > before)
            {
                flightOf.AddRange(Enumerable.Repeat(over.Count, lines.Count - before));
                over.Add(flight);
            }
        }

        var drawn = over.Count;

        var layer = new PictureLayer("ions", [], lines, 1.0, WritesDepth: false) { LineWidthPx = LineWidthPx };
        var (off, gap, beside, coarse) = Astray(probe, ground, over, request);

        if (flown.Count > flights.Count)
        {
            var (species, shown) = (flown.DistinctBy(f => f.Species).Count(), flights.DistinctBy(f => f.Species).Count());
            var mixed = species == 1 ? string.Empty
                : shown == species ? $", with some of each of the {species} species"
                : $", of {shown} of the {species} species";

            warnings.Add(new ValidityWarning(
                "render.ions-sampled",
                $"{flown.Count} ions were flown and {flights.Count} of them, taken evenly{mixed}, are drawn: all of them would hide the surface",
                WarningSeverity.Provenance));
        }

        if (flights.Count > drawn)
        {
            warnings.Add(new ValidityWarning(
                "render.ions-beside-surface",
                $"{flights.Count - drawn} of the {flights.Count} ions to be drawn never pass over the part of the plane drawn, so they are not on the picture",
                WarningSeverity.Provenance));
        }

        var (low, high) = SurfaceCommand.Range(surface);
        var span = Math.Max(high, 0.0) - Math.Min(low, 0.0);

        var unremarked = UnremarkedGap * Math.Max(span, SurfaceCommand.NoiseFloor * surface.ReferenceScale);

        if (beside > unremarked)
        {
            warnings.Add(new ValidityWarning(
                "render.ions-off-plane",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the ions are drawn on the surface under them and do not fly in its plane: they are up to {off:G4} mm from it, where what they feel differs by up to {beside:G4} {surface.Unit} from what the plane holds under them, of the {span:G4} {surface.Unit} the surface spans"),
                WarningSeverity.Qualified));
        }

        if (coarse > unremarked)
        {
            warnings.Add(new ValidityWarning(
                "render.ions-over-coarse-surface",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"under the ions the surface is drawn up to {coarse:G4} {surface.Unit} from what the field holds there, of the {span:G4} {surface.Unit} it spans: its samples are {ground.StepU:G4} by {ground.StepV:G4} mm apart, too far for the hills the ions cross; give more --samples, or a smaller --box-mm"),
                WarningSeverity.Qualified));
        }

        if (probe.TimeVarying && drawn > 0)
        {
            warnings.Add(new ValidityWarning(
                "render.ions-over-one-instant",
                "the ions flew through the field as it changes, and the surface under them is "
                + (request.CycleMean ? "its mean over a drive cycle" : "one instant of it")
                + ": the hills an ion is drawn crossing are not all the ones it met",
                WarningSeverity.Qualified));
        }

        var cellMm = Math.Max(surface.Across[^1] - surface.Across[0], surface.Deep[^1] - surface.Deep[0]) / CellsAcross;

        return new SurfaceIons(layer, flightOf, flown, over, cellMm, off, gap, warnings);
    }

    /// <summary>The flights to draw: all of them, or <see cref="MostDrawn"/> taken evenly, with some of every species and of every way its ions ended.</summary>
    /// <param name="flown">Every flight, one species after another.</param>
    /// <remarks>
    /// Evenly over all of them at once lost a species: ten ions of a trace among five thousand fall between
    /// two that are taken, and a picture without them says that they are not there. So each species has its share,
    /// and at least one. So has each way its ions ended: the few that were lost are what a picture of many that arrived
    /// is looked at for. More species than ions to draw is the one case that cannot be, and one ion of every so many is drawn.
    /// Where each way each species ended is more than there are ions to draw, each species is, and each way that any ion ended.
    /// </remarks>
    internal static IReadOnlyList<TrajectoryPath> Chosen(IReadOnlyList<TrajectoryPath> flown) =>
        flown.Count <= MostDrawn ? flown : WithEveryEnd(Shared(flown), flown);

    /// <summary>Puts in one ion of each way of ending that none of those chosen has, for one of a way that others have, and of its own species where there is one.</summary>
    private static List<TrajectoryPath> WithEveryEnd(List<TrajectoryPath> chosen, IReadOnlyList<TrajectoryPath> flown)
    {
        foreach (var missing in flown.GroupBy(f => f.End).Where(g => chosen.All(c => c.End != g.Key)).ToList())
        {
            var spare = Enumerable.Range(0, chosen.Count).Where(k => chosen.Count(c => c.End == chosen[k].End) > 1).ToList();
            var (of, at) = missing.DistinctBy(f => f.Species)
                .SelectMany(f => spare.Where(k => chosen[k].Species == f.Species).Take(1).Select(k => (f, k)))
                .FirstOrDefault((missing.First(), spare[0]));

            chosen[at] = of;
        }

        return chosen;
    }

    /// <summary>The hundred, shared out.</summary>
    private static List<TrajectoryPath> Shared(IReadOnlyList<TrajectoryPath> flown)
    {

        static IEnumerable<T> Evenly<T>(IReadOnlyList<T> from, int take) =>
            Enumerable.Range(0, take).Select(k => from[(int)((long)k * from.Count / take)]);

        var species = flown.GroupBy(f => f.Species).Select(g => g.ToList()).ToList();
        var kinds = flown.GroupBy(f => (f.Species, f.End)).Select(g => g.ToList()).ToList();

        if (species.Count > MostDrawn)
        {
            return [.. Evenly(species, MostDrawn).Select(s => s[0])];
        }

        // Too many for one of each: every species before every way its ions ended.
        if (kinds.Count > MostDrawn)
        {
            kinds = species;
        }

        var shares = kinds.Select(s => Math.Max(1, (int)((long)s.Count * MostDrawn / flown.Count))).ToArray();

        // What rounding left over goes to whichever is farthest short of its share, and what the ones of the
        // rare kinds took comes from whichever is farthest over it.
        double Short(int i) => ((double)kinds[i].Count * MostDrawn / flown.Count) - shares[i];

        for (var left = MostDrawn - shares.Sum(); left != 0; left -= Math.Sign(left))
        {
            var most = left > 0
                ? Enumerable.Range(0, shares.Length).Where(i => shares[i] < kinds[i].Count).MaxBy(Short)
                : Enumerable.Range(0, shares.Length).Where(i => shares[i] > 1).MinBy(Short);

            shares[most] += Math.Sign(left);
        }

        return [.. kinds.SelectMany((s, i) => Evenly(s, shares[i]))];
    }

    /// <summary>
    /// The places one flight is drawn through, in the model's own coordinates, and which of them begin a line
    /// because the flight was off the rectangle drawn before it.
    /// </summary>
    /// <remarks>
    /// One walk for the drawing and for the measuring, so nothing is drawn that is not measured. Each step is cut
    /// to the rectangle before it is divided: a step far longer than a small rectangle is wide otherwise passes
    /// over it between two places, or needs a great many of them.
    /// </remarks>
    private static IEnumerable<(Vec3 Mm, bool Begins)> Along(Ground ground, IReadOnlyList<IReadOnlyList<double>> pointsMm)
    {
        var joined = false;

        for (var p = 1; p < pointsMm.Count; p++)
        {
            var from = new Vec3(pointsMm[p - 1][0], pointsMm[p - 1][1], pointsMm[p - 1][2]);
            var to = new Vec3(pointsMm[p][0], pointsMm[p][1], pointsMm[p][2]);

            if (ground.Within(from, to) is not var (enter, leave))
            {
                joined = false;
                continue;
            }

            if (!joined || enter > 0.0)
            {
                yield return (from + (enter * (to - from)), true);
            }

            // Twice to a cell, so a long straight step follows the ground and does not tunnel through it.
            var (fromU, fromV) = ground.Under(from);
            var (toU, toV) = ground.Under(to);
            var cells = (leave - enter) * Math.Max(Math.Abs(toU - fromU) / ground.StepU, Math.Abs(toV - fromV) / ground.StepV);
            var pieces = Math.Max(1, (int)Math.Ceiling(2.0 * cells));

            for (var k = 1; k <= pieces; k++)
            {
                var t = enter + ((leave - enter) * k / pieces);

                yield return (t < 1.0 ? from + (t * (to - from)) : to, false);
            }

            joined = leave >= 1.0;
        }
    }

    /// <summary>Lays one flight on the surface, broken where it leaves it.</summary>
    private static void Lay(Ground ground, IReadOnlyList<IReadOnlyList<double>> pointsMm, double mmPerUnit, List<PictureLine> lines)
    {
        var points = new List<double>();
        var colors = new List<double>();

        void Flush()
        {
            if (points.Count > 3)
            {
                lines.Add(new PictureLine([.. points], Ink.R, Ink.G, Ink.B, [.. colors]));
            }

            points.Clear();
            colors.Clear();
        }

        foreach (var (place, begins) in Along(ground, pointsMm))
        {
            if (begins)
            {
                Flush();
            }

            var (u, v) = ground.Under(place);
            var (height, metal) = ground.At(u, v);

            // A hole in the surface.
            if (!double.IsFinite(height))
            {
                Flush();
                continue;
            }

            if (points.Count > 0)
            {
                var (r, g, b) = metal ? ViewportPicture.ThroughMetal : Ink;

                colors.AddRange([r, g, b]);
            }

            points.AddRange([u, height * mmPerUnit, ground.Surface.DeepSign * v]);
        }

        Flush();
    }

    /// <summary>
    /// How far the ions are from the plane, and from the height they are drawn at; and of the second, how much
    /// is the field's changing from the plane to the ion, and how much the surface's from the field it is of.
    /// </summary>
    private static (double? OffPlaneMm, double? HeightGap, double Beside, double Coarse) Astray(
        FieldProbe probe, Ground ground, IReadOnlyList<TrajectoryPath> flights, SurfaceRequest request)
    {
        var factor = ground.Surface.ChargeNumber ?? 1.0;
        var at = (request.AtUs ?? 0.0) * 1e-6;
        double? off = null;
        double? gap = null;
        var (beside, coarse) = (0.0, 0.0);
        var open = 0;

        double? Read(Vec3 mm) =>
            probe.SamplePotential(FieldProbe.MillimetersToMeters(mm), at, request.CycleMean, out var potential, out _, out _, out _, out _) == ProbeStatus.Ok
                && double.IsFinite(potential)
                ? factor * potential
                : null;

        IEnumerable<(Vec3 Place, double Height, bool Open)> Over()
        {
            foreach (var (place, _) in flights.SelectMany(f => Along(ground, f.PointsMm)))
            {
                var (u, v) = ground.Under(place);
                var (height, metal) = ground.At(u, v);

                if (double.IsFinite(height))
                {
                    // Beside metal the surface is a wall a cell wide, and a point on it is at no one height.
                    yield return (place, height, !metal && !ground.BesideMetal(u, v));
                }
            }
        }

        // Counted first, so that the readings are spread over the places there are and not over ones off the picture.
        foreach (var (place, _, clear) in Over())
        {
            off = Math.Max(off ?? 0.0, Math.Abs(ground.Off(place)));
            open += clear ? 1 : 0;
        }

        var every = Math.Max(1, (open + MostReadings - 1) / MostReadings);

        foreach (var (place, height, _) in Over().Where(o => o.Open).Where((_, index) => index % every == 0))
        {
            var felt = Read(place);
            var under = Read(ground.Foot(place));

            if (felt is { } there)
            {
                gap = Math.Max(gap ?? 0.0, Math.Abs(there - height));
                beside = Math.Max(beside, Math.Abs(there - (under ?? there)));
            }

            coarse = Math.Max(coarse, Math.Abs((under ?? height) - height));
        }

        return (off, gap, beside, coarse);
    }

    /// <summary>The surface as drawn, read between its nodes on the triangles it is drawn from.</summary>
    private sealed class Ground(PotentialSurface surface)
    {
        /// <summary>How far past the edge, in cells, is still the edge.</summary>
        private const double Rounding = 1e-6;

        private readonly int _across = Axis(surface.AcrossAxis);
        private readonly int _deep = Axis(surface.DeepAxis);

        public PotentialSurface Surface => surface;

        public double StepU { get; } = (surface.Across[^1] - surface.Across[0]) / (surface.Across.Count - 1);

        public double StepV { get; } = (surface.Deep[^1] - surface.Deep[0]) / (surface.Deep.Count - 1);

        /// <summary>The point of the plane a place is over.</summary>
        public (double U, double V) Under(Vec3 placeMm) => (Along(placeMm, _across), Along(placeMm, _deep));

        /// <summary>How far a place is from the plane, in millimeters.</summary>
        public double Off(Vec3 placeMm) => Along(placeMm, 3 - _across - _deep) - surface.OffsetMm;

        /// <summary>The point of the plane a place is over, in the model's own coordinates.</summary>
        public Vec3 Foot(Vec3 placeMm)
        {
            double On(int axis) => axis == _across || axis == _deep ? Along(placeMm, axis) : surface.OffsetMm;

            return new Vec3(On(0), On(1), On(2));
        }

        /// <summary>The part of a straight step over the rectangle drawn, as shares of the step; null where none is.</summary>
        public (double Enter, double Leave)? Within(Vec3 fromMm, Vec3 toMm)
        {
            var (fromU, fromV) = Under(fromMm);
            var (toU, toV) = Under(toMm);
            var (enter, leave) = (0.0, 1.0);

            void Cut(double from, double to, double low, double high)
            {
                if (from == to)
                {
                    leave = from >= low && from <= high ? leave : -1.0;
                    return;
                }

                var (a, b) = ((low - from) / (to - from), (high - from) / (to - from));

                enter = Math.Max(enter, Math.Min(a, b));
                leave = Math.Min(leave, Math.Max(a, b));
            }

            Cut(fromU, toU, surface.Across[0], surface.Across[^1]);
            Cut(fromV, toV, surface.Deep[0], surface.Deep[^1]);

            return enter <= leave ? (enter, leave) : null;
        }

        /// <summary>The height drawn at a point of the plane, and whether that is a conductor's; NaN off the surface or in a hole of it.</summary>
        public (double Height, bool Metal) At(double u, double v)
        {
            if (Cell(u, v) is not var (i, j, s, t))
            {
                return (double.NaN, false);
            }

            // The two triangles of a cell, as SurfaceCommand.Compose cuts it: along its (0,0) to (1,1) diagonal.
            double h00 = surface.Drawn(i, j), h11 = surface.Drawn(i + 1, j + 1);
            var height = s >= t
                ? h00 + (s * (surface.Drawn(i + 1, j) - h00)) + (t * (h11 - surface.Drawn(i + 1, j)))
                : h00 + (t * (surface.Drawn(i, j + 1) - h00)) + (s * (h11 - surface.Drawn(i, j + 1)));

            // A cell with a hole at any corner is not drawn.
            var whole = double.IsFinite(surface.Drawn(i + 1, j)) && double.IsFinite(surface.Drawn(i, j + 1));

            return (whole ? height : double.NaN, Corners(i, j).All(name => name is not null));
        }

        /// <summary>Whether any corner of the cell a point is in is a conductor's.</summary>
        public bool BesideMetal(double u, double v) => Cell(u, v) is var (i, j, _, _) && Corners(i, j).Any(name => name is not null);

        private static double Along(Vec3 placeMm, int axis) => axis switch { 0 => placeMm.X, 1 => placeMm.Y, _ => placeMm.Z };

        private static int Axis(string name) => name switch { "x" => 0, "y" => 1, _ => 2 };

        private string?[] Corners(int i, int j)
        {
            var n = surface.Deep.Count;

            return [surface.Inside[(i * n) + j], surface.Inside[((i + 1) * n) + j], surface.Inside[(i * n) + j + 1], surface.Inside[((i + 1) * n) + j + 1]];
        }

        private (int I, int J, double S, double T)? Cell(double u, double v)
        {
            var a = (u - surface.Across[0]) / StepU;
            var b = (v - surface.Deep[0]) / StepV;

            var (lastA, lastB) = (surface.Across.Count - 1, surface.Deep.Count - 1);

            // A step cut at the edge ends on it to rounding, which is not off it.
            if (!(a >= -Rounding && b >= -Rounding && a <= lastA + Rounding && b <= lastB + Rounding))
            {
                return null;
            }

            (a, b) = (Math.Clamp(a, 0.0, lastA), Math.Clamp(b, 0.0, lastB));

            var i = Math.Min((int)a, surface.Across.Count - 2);
            var j = Math.Min((int)b, surface.Deep.Count - 2);

            return (i, j, a - i, b - j);
        }
    }
}
