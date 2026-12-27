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
/// from the one a surface of too few samples makes. And in a field that varies the ions flew through all of it, over a surface that is one instant's.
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

    private SurfaceIons(PictureLayer layer, int flown, int drawn, double? offPlaneMm, double? heightGap, IReadOnlyList<ValidityWarning> warnings)
    {
        Layer = layer;
        Flown = flown;
        Drawn = drawn;
        OffPlaneMm = offPlaneMm;
        HeightGap = heightGap;
        Warnings = warnings;
    }

    /// <summary>How many ions were flown.</summary>
    public int Flown { get; }

    /// <summary>How many are drawn: of at most <see cref="MostDrawn"/> taken evenly from those flown, the ones that pass over the surface.</summary>
    public int Drawn { get; }

    /// <summary>The farthest any of them is from the plane while over the surface, in millimeters; null where none is drawn.</summary>
    public double? OffPlaneMm { get; }

    /// <summary>
    /// The greatest difference found between the height an ion is drawn at and the same quantity where it
    /// was, at the instant drawn, in the surface's unit; null where it was read nowhere.
    /// </summary>
    public double? HeightGap { get; }

    /// <summary>What qualifies the flights, and drawing them here.</summary>
    internal IReadOnlyList<ValidityWarning> Warnings { get; }

    /// <summary>The lines, in the surface picture's own frame.</summary>
    internal PictureLayer Layer { get; }

    /// <summary>Flies a model's ions and lays them on a surface.</summary>
    /// <param name="probe">The field the surface was sampled from.</param>
    /// <param name="surface">The surface.</param>
    /// <param name="request">What it was sampled for.</param>
    /// <param name="mmPerUnit">The height scale.</param>
    internal static SurfaceIons Over(FieldProbe probe, PotentialSurface surface, SurfaceRequest request, double mmPerUnit)
    {
        var warnings = new List<ValidityWarning>();
        var flown = ViewportCommand.Flights(probe, warnings);

        // Evenly by index, so that every species of a mixture, flown one after the other, is among them.
        IReadOnlyList<TrajectoryPath> flights = flown.Count <= MostDrawn
            ? flown
            : [.. Enumerable.Range(0, MostDrawn).Select(k => flown[(int)((long)k * flown.Count / MostDrawn)])];
        var ground = new Ground(surface);
        var lines = new List<PictureLine>();
        var drawn = 0;

        foreach (var flight in flights)
        {
            var before = lines.Count;

            Lay(ground, flight.PointsMm, mmPerUnit, lines);

            if (lines.Count > before)
            {
                drawn++;
            }
        }

        var layer = new PictureLayer("ions", [], lines, 1.0, WritesDepth: false) { LineWidthPx = 1.8 };
        var (off, gap, beside, coarse) = Astray(probe, ground, flights, request);

        if (flown.Count > flights.Count)
        {
            warnings.Add(new ValidityWarning(
                "render.ions-sampled",
                $"{flown.Count} ions were flown and {flights.Count} of them, taken evenly, are drawn: all of them would hide the surface",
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

        return new SurfaceIons(layer, flown.Count, drawn, off, gap, warnings);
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

        void Visit(double u, double v)
        {
            var (height, metal) = ground.At(u, v);

            if (!double.IsFinite(height))
            {
                Flush();
                return;
            }

            if (points.Count > 0)
            {
                var (r, g, b) = metal ? ViewportPicture.ThroughMetal : Ink;

                colors.AddRange([r, g, b]);
            }

            points.AddRange([u, height * mmPerUnit, ground.Surface.DeepSign * v]);
        }

        for (var p = 0; p < pointsMm.Count; p++)
        {
            var (u, v) = ground.Under(pointsMm[p]);

            if (p > 0)
            {
                // Twice to a cell, so a long straight step follows the ground and does not tunnel through it.
                var (fromU, fromV) = ground.Under(pointsMm[p - 1]);
                var pieces = (int)Math.Clamp(
                    Math.Ceiling(2.0 * Math.Max(Math.Abs(u - fromU) / ground.StepU, Math.Abs(v - fromV) / ground.StepV)),
                    1.0,
                    4.0 * (ground.Surface.Across.Count + ground.Surface.Deep.Count));

                for (var k = 1; k < pieces; k++)
                {
                    var t = (double)k / pieces;

                    Visit(fromU + (t * (u - fromU)), fromV + (t * (v - fromV)));
                }
            }

            Visit(u, v);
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
        var every = Math.Max(1, (flights.Sum(f => f.PointsMm.Count) + MostReadings - 1) / MostReadings);
        var factor = ground.Surface.ChargeNumber ?? 1.0;
        var at = (request.AtUs ?? 0.0) * 1e-6;
        double? off = null;
        double? gap = null;
        var (beside, coarse) = (0.0, 0.0);
        var seen = 0;

        double? Read(Vec3 mm) =>
            probe.SamplePotential(FieldProbe.MillimetersToMeters(mm), at, request.CycleMean, out var potential, out _, out _, out _, out _) == ProbeStatus.Ok
                && double.IsFinite(potential)
                ? factor * potential
                : null;

        foreach (var point in flights.SelectMany(f => f.PointsMm))
        {
            var (u, v) = ground.Under(point);
            var (height, metal) = ground.At(u, v);

            if (!double.IsFinite(height))
            {
                continue;
            }

            off = Math.Max(off ?? 0.0, Math.Abs(ground.Off(point)));

            // Beside metal the surface is a wall a cell wide, and a point on it is at no one height.
            if (metal || ground.BesideMetal(u, v) || seen++ % every != 0)
            {
                continue;
            }

            var felt = Read(new Vec3(point[0], point[1], point[2]));
            var under = Read(ground.Foot(point));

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
        private readonly int _across = Axis(surface.AcrossAxis);
        private readonly int _deep = Axis(surface.DeepAxis);

        public PotentialSurface Surface => surface;

        public double StepU { get; } = (surface.Across[^1] - surface.Across[0]) / (surface.Across.Count - 1);

        public double StepV { get; } = (surface.Deep[^1] - surface.Deep[0]) / (surface.Deep.Count - 1);

        /// <summary>The point of the plane a place is over.</summary>
        public (double U, double V) Under(IReadOnlyList<double> pointMm) => (pointMm[_across], pointMm[_deep]);

        /// <summary>How far a place is from the plane, in millimeters.</summary>
        public double Off(IReadOnlyList<double> pointMm) => pointMm[3 - _across - _deep] - surface.OffsetMm;

        /// <summary>The point of the plane a place is over, in the model's own coordinates.</summary>
        public Vec3 Foot(IReadOnlyList<double> pointMm)
        {
            double Along(int axis) => axis == _across || axis == _deep ? pointMm[axis] : surface.OffsetMm;

            return new Vec3(Along(0), Along(1), Along(2));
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

            if (!(a >= 0.0 && b >= 0.0 && a <= surface.Across.Count - 1 && b <= surface.Deep.Count - 1))
            {
                return null;
            }

            var i = Math.Min((int)a, surface.Across.Count - 2);
            var j = Math.Min((int)b, surface.Deep.Count - 2);

            return (i, j, a - i, b - j);
        }
    }
}
