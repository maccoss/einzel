using System.Globalization;

using Einzel.Core.Geometry;

namespace Einzel.Commands;

/// <summary>What the field does along a line, as a graph.</summary>
/// <remarks>
/// <see cref="ProbeCommand"/> reads the points; this chooses a line worth looking at and draws what
/// was read, for <c>einzel probe --out</c> and for the window's Line tab alike.
/// </remarks>
public static class ProbeLine
{
    /// <summary>The potential along the line.</summary>
    public const string Potential = "potential";

    /// <summary>The strength of the field along it.</summary>
    public const string Field = "field";

    /// <summary>What can be drawn, in the order it is offered.</summary>
    public static readonly IReadOnlyList<string> Kinds = [Potential, Field];

    /// <summary>A line across the instrument through where its ions start.</summary>
    /// <param name="scene">The instrument, as it is drawn.</param>
    /// <param name="axis"><c>x</c>, <c>y</c> or <c>z</c>, or null for the way the ions set off.</param>
    /// <returns>The two ends, in millimeters, or null for a scene with no field in hand.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is null.</exception>
    /// <remarks>
    /// As long as the instrument is that way, the box a cutting plane covers, and always
    /// reaching the place the ions start. The ends are rounded to a figure somebody would type.
    /// </remarks>
    public static (Vec3 FromMm, Vec3 ToMm)? Across(ViewportOutcome scene, string? axis = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        if (scene.Probe is not { } probe)
        {
            return null;
        }

        var start = probe.Model.SourcePosition * 1e3;
        var way = axis switch
        {
            "x" => new Vec3(1.0, 0.0, 0.0),
            "y" => new Vec3(0.0, 1.0, 0.0),
            "z" => new Vec3(0.0, 0.0, 1.0),
            _ => probe.Model.SourceDirection,
        };

        var (min, max) = CuttingPlane.Extent(probe, scene);
        double[] from = [start.X, start.Y, start.Z];
        double[] along = [way.X, way.Y, way.Z];
        var (low, high) = (double.NegativeInfinity, double.PositiveInfinity);

        for (var i = 0; i < 3; i++)
        {
            if (Math.Abs(along[i]) > 1e-9)
            {
                var (a, b) = ((min[i] - from[i]) / along[i], (max[i] - from[i]) / along[i]);

                (low, high) = (Math.Max(low, Math.Min(a, b)), Math.Min(high, Math.Max(a, b)));
            }
        }

        // Beside the box altogether, the two have crossed: the line is what lies between.
        (low, high) = (Math.Min(Math.Min(low, high), 0.0), Math.Max(Math.Max(low, high), 0.0));

        var step = Math.Pow(10.0, Math.Floor(Math.Log10(Math.Max(high - low, 1e-6))) - 3.0);

        Vec3 At(double far) => new(Tidy(from[0] + (far * along[0])), Tidy(from[1] + (far * along[1])), Tidy(from[2] + (far * along[2])));

        // Adding zero, so that a place that rounds to nothing is not minus nothing.
        static double Tidy(double value) => Math.Round(value, 6) + 0.0;

        var solved = probe.DomainMm();

        // The nearest such figure, or the one short of it where the nearest is outside what was solved.
        double Round(double far, double inward)
        {
            var nearest = Math.Round(far / step) * step;
            var at = At(nearest);

            return solved is not { } box
                || (at.X >= box.Min.X && at.X <= box.Max.X && at.Y >= box.Min.Y && at.Y <= box.Max.Y && at.Z >= box.Min.Z && at.Z <= box.Max.Z)
                || (nearest - far) * inward >= 0.0
                ? nearest
                : nearest + (inward * step);
        }

        return (At(Round(low, 1.0)), At(Round(high, -1.0)));
    }

    /// <summary>Reads the field a scene was drawn from, as <see cref="ProbeCommand.Execute"/> reads a model's.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="request">Where and when.</param>
    /// <returns>What is there, or null for a scene with no field in hand, as a frame of a watched run.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="Einzel.Core.Errors.EinzelException">The request is malformed.</exception>
    /// <remarks>Nothing is solved, so a line follows a model being edited as fast as its picture does.</remarks>
    public static ProbeOutcome? Along(ViewportOutcome scene, ProbeRequest request)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(request);

        return scene.Probe is { } probe ? ProbeCommand.Read(probe, request) : null;
    }

    /// <summary>Whether a scene has a field in hand to read.</summary>
    /// <param name="scene">The scene, or null.</param>
    /// <returns>False for none, and for a frame of a watched run.</returns>
    public static bool HasField(ViewportOutcome? scene) => scene?.Probe is not null;

    /// <summary>Whether the field of a scene is different at different times.</summary>
    /// <param name="scene">The scene, or null.</param>
    /// <returns>True for a driven or a sequenced field.</returns>
    public static bool Varies(ViewportOutcome? scene) => scene?.Probe is { TimeVarying: true };

    /// <summary>What was read along a line, as a graph.</summary>
    /// <param name="outcome">What was read.</param>
    /// <param name="of">One of <see cref="Kinds"/>, or null for the potential.</param>
    /// <returns>The graph.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outcome"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="of"/> is not one of <see cref="Kinds"/>.</exception>
    /// <remarks>
    /// <para>
    /// Against the coordinate a line along an axis moves in, since that is how the instrument is
    /// dimensioned, and against the distance from its start otherwise.
    /// </para>
    /// <para>
    /// <b>A point inside metal, outside what was solved or where the field has no value is a gap.</b> The number read there is
    /// the interpolant carried on past the last place it means anything, and drawn it is a curve that
    /// goes smoothly through an electrode to a value nothing holds.
    /// </para>
    /// </remarks>
    public static PlotOutcome Graph(ProbeOutcome outcome, string? of = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (of is not null && !Kinds.Contains(of))
        {
            throw new ArgumentOutOfRangeException(nameof(of), of, "not something drawn along a line");
        }

        var strength = of == Field;
        var samples = outcome.Samples;
        var (from, to) = (samples[0].PositionMm, samples[^1].PositionMm);
        var moves = Enumerable.Range(0, 3).Where(i => from[i] != to[i]).ToList();

        double Where(ProbeSample s) => moves.Count == 1
            ? s.PositionMm[moves[0]]
            : Math.Sqrt(Enumerable.Range(0, 3).Sum(i => (s.PositionMm[i] - from[i]) * (s.PositionMm[i] - from[i])));

        double? Value(ProbeSample s) => s.Status != ProbeStatus.Ok ? null
            : strength ? s.FieldMagnitudeVPerM * 1e-3
            : s.PotentialV;

        static string Place(IReadOnlyList<double> mm) => string.Create(CultureInfo.InvariantCulture, $"({mm[0]:G6}, {mm[1]:G6}, {mm[2]:G6})");

        var metal = samples.Where(s => s.Status == ProbeStatus.InsideConductor).Select(s => s.Conductor).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var notes = new List<string>();

        if (outcome.InstantUs is { } at)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"the field at {at:G6} us; it changes with time"));
        }

        if (metal.Count > 0)
        {
            notes.Add("the line goes through " + Listed(metal) + ", where nothing is drawn");
        }

        if (samples.Any(s => s.Status == ProbeStatus.OutsideDomain))
        {
            notes.Add("nothing is drawn where the line is outside what was solved");
        }

        if (samples.Any(s => s.Status == ProbeStatus.Refused))
        {
            notes.Add("nothing is drawn where the field has no value");
        }

        var name = strength ? "Field strength" : "Potential";

        return new PlotOutcome
        {
            Of = strength ? Field : Potential,
            Available = Kinds,
            Title = moves.Count == 1
                ? $"{name} along {"xyz"[moves[0]]} at " + string.Join(", ", Enumerable.Range(0, 3).Where(i => i != moves[0]).Select(i => string.Create(CultureInfo.InvariantCulture, $"{"xyz"[i]} {from[i]:G6}"))) + " mm"
                : $"{name} from {Place(from)} to {Place(to)} mm",
            X = new PlotAxis(moves.Count == 1 ? "xyz"[moves[0]].ToString() : "Distance along the line", "mm"),
            Y = new PlotAxis(name, strength ? "V/mm" : "V"),
            Series = [new PlotSeries(name, PlotMark.Line, [.. samples.Select(Where)], [.. samples.Select(Value)])],
            Notes = notes,

            // What a warning about points that are not drawn says, the notes have said of the line.
            Warnings = [.. PlotCommand.Said([.. outcome.Warnings.Where(w => !ProbeCommand.IsOfPointsWithNoValue(w.Code))])],
            SourcePath = outcome.ModelPath,
            ModelPath = outcome.ModelPath,
            ModelHash = outcome.ModelHash,
        };
    }

    // A stack of rings is a name each, and a line through all of them is a paragraph.
    private static string Listed(List<string> names) =>
        names.Count <= 3 ? string.Join(", ", names) : string.Create(CultureInfo.InvariantCulture, $"{names[0]}, {names[1]} and {names.Count - 2} more");
}
