using System.Globalization;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Render;

namespace Einzel.Commands;

/// <summary>
/// A plane through the instrument: the metal on one side of it taken away, and the potential on
/// it drawn in color.
/// </summary>
/// <remarks>
/// <para>
/// <b>The colors are the picture's own.</b> The potential on the plane is painted on the scale the
/// electrodes and the equipotentials are, lit evenly so that a color on the plane is the color in
/// the legend. Metal the plane passes through is drawn darker, as a section drawing shades it.
/// </para>
/// <para>
/// <b>Sampled by <see cref="SurfaceCommand"/></b>, so a cut, a potential surface and
/// <c>einzel probe</c> read one field: metal at what its conductor holds, the field held to what
/// the conductors can give it, and nothing drawn outside what was solved.
/// </para>
/// </remarks>
public sealed record ViewportCut
{
    /// <summary>The plane: <c>xy</c>, <c>xz</c> or <c>yz</c>.</summary>
    public required string Plane { get; init; }

    /// <summary>Where it is along its normal, in millimeters.</summary>
    public required double OffsetMm { get; init; }

    /// <summary>The lowest offset at which there is instrument to cut, in millimeters.</summary>
    public required double LowestOffsetMm { get; init; }

    /// <summary>The highest, likewise.</summary>
    public required double HighestOffsetMm { get; init; }

    /// <summary>The potential on the plane.</summary>
    public required PotentialSurface Surface { get; init; }

    /// <summary>Whether the metal kept is on the side the normal points to.</summary>
    /// <remarks>
    /// Which side to keep is where the viewer stands and not a fact of the model, so it is
    /// chosen by <see cref="Facing"/> when the cut is made and may be turned round.
    /// </remarks>
    public bool KeepsPositive { get; init; }

    /// <summary>Whether the lines on the plane are drawn on the face its normal points out of.</summary>
    /// <remarks>
    /// The viewer's face, so it stays where it is when the other side's metal is kept: lines that
    /// went with the metal would then be on the back of the plane.
    /// </remarks>
    public bool LinesOnPositive { get; init; } = true;

    /// <summary>Whether the plane is colored by the field's strength rather than by the potential.</summary>
    public bool ByStrength => StrengthVPerM is not null;

    /// <summary>
    /// The strength of the electric field at each node of the plane, in volts per meter, in the
    /// order of <see cref="PotentialSurface.Values"/>; zero inside metal and NaN where the plane is
    /// outside what was solved. Null where the plane is colored by the potential.
    /// </summary>
    public IReadOnlyList<double>? StrengthVPerM { get; init; }

    /// <summary>The field strengths the ends of the plane's colors stand for, in volts per meter; null with no strength.</summary>
    /// <remarks>
    /// <para>
    /// <b>On a logarithmic scale, three decades down from a top that is the 99th percentile of the
    /// plane's strengths.</b> A field strength is not one size across an instrument: it is
    /// singular at a sharp corner and falls toward nothing at a saddle, so a linear scale topped
    /// at the largest value paints one corner dark and the rest of the plane the palest color.
    /// The percentile tops it at what most of the plane has; a node past it is drawn at the dark
    /// end, and the legend says the scale stops there.
    /// </para>
    /// </remarks>
    public (double Low, double High)? StrengthScale { get; init; }

    /// <summary>How many decades below its top the strength scale reaches.</summary>
    public const double StrengthDecades = 3.0;

    /// <summary>Where a strength falls on the plane's scale, from zero at its weak end to one at its strong end.</summary>
    /// <param name="vPerM">The strength, in volts per meter.</param>
    /// <returns>The fraction, clamped; zero where there is no scale.</returns>
    public double StrengthFraction(double vPerM) =>
        StrengthScale is { } scale && scale.High > scale.Low && vPerM > 0.0
            ? Math.Clamp(Math.Log(vPerM / scale.Low) / Math.Log(scale.High / scale.Low), 0.0, 1.0)
            : 0.0;

    /// <summary>What sampling the plane found that the scene's own warnings do not say.</summary>
    public IReadOnlyList<ValidityWarning> Warnings { get; init; } = [];

    /// <summary>
    /// The potential farthest from ground that the conductors hold at the instant drawn, in volts;
    /// null where an analytic element leaves the field without such a bound.
    /// </summary>
    internal double? WidestHeldVolts { get; init; }

    /// <summary>The axis the plane is normal to: 0, 1 or 2.</summary>
    internal int Normal => Plane switch { "xy" => 2, "xz" => 1, _ => 0 };

    /// <summary>The name of that axis.</summary>
    public string NormalAxis => Normal switch { 0 => "x", 1 => "y", _ => "z" };

    /// <summary>The same cut with the metal on the far side kept, so the plane faces a viewer.</summary>
    /// <param name="matrix">The matrix the picture is drawn with: column-major, millimeters to clip space.</param>
    /// <returns>The cut, keeping the side farther from the viewer.</returns>
    /// <remarks>
    /// Clip depth grows away from the viewer, so where it grows along the normal the positive side
    /// is the far one and is kept. Seen edge on neither side is in front, and the positive side
    /// is taken away.
    /// </remarks>
    public ViewportCut Facing(IReadOnlyList<double> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        var along = matrix[2 + (4 * Normal)];
        var scale = Math.Abs(matrix[2]) + Math.Abs(matrix[6]) + Math.Abs(matrix[10]);

        var farther = along > 1e-9 * scale;

        return this with { KeepsPositive = farther, LinesOnPositive = !farther };
    }
}

/// <summary>Makes a <see cref="ViewportCut"/> and takes the metal away from in front of it.</summary>
public static class CuttingPlane
{
    /// <summary>Samples along the plane's longer side.</summary>
    /// <remarks>
    /// Finer than a potential surface's, because the edge of the metal is drawn by them: a cell is
    /// metal or it is field, so the edge is a stair of this step, about two pixels in the window.
    /// </remarks>
    public const int Samples = 401;

    /// <summary>
    /// How far behind the plane a flight may be and still be drawn over it, as a fraction of the
    /// plane's longer side.
    /// </summary>
    /// <remarks>
    /// A beam lies along the plane that cuts the instrument open, so half its ions are a hair
    /// behind it and the colors would hide them. The flights are drawn moved forward, along the
    /// normal, by how far behind the plane they come within this reach - the beam's own
    /// half-width - so looking square on at the plane nothing has moved at all.
    /// </remarks>
    public const double FlightReach = 0.03;

    /// <summary>How far beside the place asked for the plane is read, as a fraction of the instrument along its normal.</summary>
    private const double SeamClearance = 1e-6;

    /// <summary>Cuts a scene.</summary>
    /// <param name="scene">The scene, as <see cref="ViewportCommand.Execute"/> drew it.</param>
    /// <param name="plane"><c>xy</c>, <c>xz</c> or <c>yz</c>; null for a cross-section's own plane, or the one holding a volume's two longer sides.</param>
    /// <param name="offsetMm">
    /// Where along the normal, in millimeters; null for zero where the instrument is built round it,
    /// and otherwise its middle.
    /// </param>
    /// <returns>The cut, keeping the negative side until <see cref="ViewportCut.Facing"/> is asked.</returns>
    /// <exception cref="EinzelException">
    /// The plane is not one, or the offset is past the instrument, located at <c>--cut</c> or
    /// <c>--offset-mm</c>.
    /// </exception>
    /// <exception cref="ArgumentException">The scene is a frame of a run, which carries no field.</exception>
    /// <param name="strength">
    /// Whether to color the plane by the strength of the electric field rather than by the potential.
    /// The field is read at every node as well as the potential, so it takes about twice as long.
    /// </param>
    public static ViewportCut Make(ViewportOutcome scene, string? plane = null, double? offsetMm = null, bool strength = false)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var probe = Field(scene);

        if (plane is not (null or "xy" or "xz" or "yz"))
        {
            throw Refused("cut", $"the plane is xy, xz or yz; got '{plane}'", "for example --cut xy");
        }

        var (min, max) = Extent(probe, scene);
        var chosen = plane ?? DefaultPlane(probe.Model, min, max);
        var (a, b, n) = chosen switch { "xy" => (0, 1, 2), "xz" => (0, 2, 1), _ => (1, 2, 0) };
        var offset = offsetMm ?? Middle(min[n], max[n]);

        if (!(offset >= min[n] && offset <= max[n]))
        {
            var axis = n switch { 0 => "x", 1 => "y", _ => "z" };

            throw Refused(
                "offset-mm",
                string.Create(CultureInfo.InvariantCulture, $"a plane at {axis} = {offset:G6} mm does not meet the instrument, which runs from {axis} = {min[n]:G6} to {max[n]:G6} mm"),
                string.Create(CultureInfo.InvariantCulture, $"choose an offset between {min[n]:G6} and {max[n]:G6}, or leave it out to have it chosen"));
        }

        // Read a hair beside where it was asked for. An electrode written as two halves meets on
        // the instrument's own middle, and there a point is in one half, the other or neither by
        // the last bit: the rod came out as squiggles where it is solid metal. A millionth of
        // the instrument is tens of nanometers, and beyond every rounding.
        var beside = SeamClearance * (max[n] - min[n]);
        var read = offset + beside <= max[n] ? offset + beside : offset - beside;

        var (surface, warnings) = SurfaceCommand.Sample(
            probe,
            new SurfaceRequest(Plane: chosen, OffsetMm: read, BoxMm: [min[a], min[b], max[a], max[b]], Samples: Samples));

        var cut = new ViewportCut
        {
            Plane = chosen,
            OffsetMm = offset,
            LowestOffsetMm = min[n],
            HighestOffsetMm = max[n],
            Surface = surface,
            Warnings = Own(surface, warnings),
            WidestHeldVolts = probe.WidestHeld(0.0),
        };

        return strength ? Strengths(cut, probe, read) : cut;
    }

    /// <summary>The same cut, with the field's strength read at every node of its plane.</summary>
    /// <remarks>
    /// <para>
    /// The whole field and not its part in the plane: a gradient taken across the sampled potential
    /// would leave out the field along the normal, which is most of it on a plane laid across a
    /// beam's axis. Read where the potential was read, a hair off the asked-for plane, at the instant
    /// the potential was, which for a driven field is the start of its first phase.
    /// </para>
    /// <para>
    /// <b>Zero inside metal</b>, which is the field there, and not what the interpolant would give
    /// beside a conductor carried on into it. A metal node at a conductor's edge is painted as the
    /// field beside it all the same (<see cref="StrengthDrawn"/>). NaN where the plane is outside what was solved.
    /// </para>
    /// </remarks>
    private static ViewportCut Strengths(ViewportCut cut, FieldProbe probe, double read)
    {
        var surface = cut.Surface;
        int nu = surface.Across.Count, nv = surface.Deep.Count;
        var strength = new double[nu * nv];

        Parallel.For(0, nu, i =>
        {
            for (var j = 0; j < nv; j++)
            {
                var k = (i * nv) + j;

                if (Hole(surface, k))
                {
                    strength[k] = double.NaN;
                    continue;
                }

                if (surface.Inside[k] is not null)
                {
                    strength[k] = 0.0;
                    continue;
                }

                var (x, y, z) = Point(cut, surface.Across[i], surface.Deep[j], read);
                var point = FieldProbe.MillimetersToMeters(new Vec3(x, y, z));

                probe.Sample(in point, 0.0, out _, out var field);

                var magnitude = Math.Sqrt((field.X * field.X) + (field.Y * field.Y) + (field.Z * field.Z));
                strength[k] = double.IsFinite(magnitude) ? magnitude : double.NaN;
            }
        });

        // The top at the 99th percentile of the field where there is field, so one corner's
        // singularity does not set the scale for the whole plane.
        var free = strength.Where(v => double.IsFinite(v) && v > 0.0).Order().ToArray();
        (double, double)? scale = null;

        if (free.Length > 0)
        {
            var high = free[(int)Math.Floor(0.99 * (free.Length - 1))];
            scale = (high * Math.Pow(10.0, -ViewportCut.StrengthDecades), high);
        }

        return cut with { StrengthVPerM = strength, StrengthScale = scale };
    }

    /// <summary>How far along its normal a plane can be and still meet the instrument.</summary>
    /// <param name="scene">The scene, as <see cref="ViewportCommand.Execute"/> drew it.</param>
    /// <param name="plane">The plane, or null for the one <see cref="Make"/> would choose.</param>
    /// <returns>The lowest and highest offsets <see cref="Make"/> takes, in millimeters.</returns>
    public static (double LowMm, double HighMm) Range(ViewportOutcome scene, string? plane = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var probe = Field(scene);
        var (min, max) = Extent(probe, scene);
        var n = (plane ?? DefaultPlane(probe.Model, min, max)) switch { "xy" => 2, "xz" => 1, _ => 0 };

        return (min[n], max[n]);
    }

    private static FieldProbe Field(ViewportOutcome scene) => scene.Probe
        ?? throw new ArgumentException("this scene was not drawn from a field it still has, so there is nothing to read on a plane", nameof(scene));

    /// <summary>The electrode whose metal a pick on the plane landed in.</summary>
    internal static ElectrodeHolding? At(ViewportOutcome scene, IReadOnlySet<string>? hidden, ViewportCut cut, int mesh)
    {
        var metal = Metal(cut, hidden);

        // The first mesh is the field; the rest are the metal, in this order.
        if (mesh < 1 || mesh > metal.Count)
        {
            return null;
        }

        var plateau = metal[mesh - 1];
        var electrodes = ViewportElectrodes.Of(scene);

        return electrodes.FirstOrDefault(h => h.Name == plateau.Name && h.Element == plateau.Element)
            ?? electrodes.FirstOrDefault(h => h.Name == plateau.Name);
    }

    /// <summary>The plane, as meshes: the field, then each conductor it passes through.</summary>
    internal static List<PictureMesh> Meshes(ViewportCut cut, IReadOnlySet<string>? hidden, double span, double? knee)
    {
        var surface = cut.Surface;
        int nu = surface.Across.Count, nv = surface.Deep.Count;
        var metal = Metal(cut, hidden);
        var places = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var m = 0; m < metal.Count; m++)
        {
            places[metal[m].Conductor] = m;
        }

        var vertices = new double[3 * nu * nv];
        var normals = new double[3 * nu * nv];
        var colors = new double[3 * nu * nv];

        // Facing the light itself, so the brightness is one and a color on the plane is the
        // legend's color, whichever way the plane lies.
        var (lx, ly, lz) = ViewportPicture.Light;

        for (var i = 0; i < nu; i++)
        {
            for (var j = 0; j < nv; j++)
            {
                var k = 3 * ((i * nv) + j);

                (vertices[k], vertices[k + 1], vertices[k + 2]) = Point(cut, surface.Across[i], surface.Deep[j], cut.OffsetMm);
                (normals[k], normals[k + 1], normals[k + 2]) = (lx, ly, lz);
                (colors[k], colors[k + 1], colors[k + 2]) = cut.StrengthVPerM is { } strengths
                    ? ColorRamp.Strength(cut.StrengthFraction(StrengthDrawn(cut, strengths, i, j)))
                    : ColorRamp.Diverging(Shading.Fraction(surface.Drawn(i, j), span, knee));
            }
        }

        var field = new List<int>();
        var sections = metal.Select(_ => new List<int>()).ToList();

        for (var i = 0; i + 1 < nu; i++)
        {
            for (var j = 0; j + 1 < nv; j++)
            {
                int k00 = (i * nv) + j, k10 = k00 + nv, k01 = k00 + 1, k11 = k10 + 1;

                if (Hole(surface, k00) || Hole(surface, k10) || Hole(surface, k01) || Hole(surface, k11))
                {
                    continue;
                }

                // Metal only where all four corners are in one conductor: at its edge the color
                // runs up to what the conductor holds, which is what the field does.
                var into = surface.Inside[k00] is { } name && places.TryGetValue(name, out var place)
                    && name == surface.Inside[k10] && name == surface.Inside[k01] && name == surface.Inside[k11]
                        ? sections[place]
                        : field;

                into.AddRange([k00, k10, k11, k00, k11, k01]);
            }
        }

        var meshes = new List<PictureMesh> { new(vertices, normals, field, 1.0, 1.0, 1.0, colors) };

        for (var m = 0; m < metal.Count; m++)
        {
            var (r, g, b) = SurfaceCommand.Plateau(
                ColorRamp.Diverging(Shading.Fraction(metal[m].PotentialV, span, knee)));

            meshes.Add(Compact(vertices, normals, sections[m], r, g, b));
        }

        return meshes;
    }

    /// <summary>The strength a node of the plane is painted with.</summary>
    /// <remarks>
    /// <para>
    /// <b>A node in metal beside the field is painted as the field beside it.</b> A cell is drawn
    /// as metal only where all four corners are in one conductor, so the cells along a conductor's
    /// edge are field cells with metal at some corners - and the field there is zero, the weak end
    /// of the ramp. Painted so, every electrode had a pale band round it exactly where the field is
    /// strongest. Such a node takes the mean of the free nodes round it, which is the field at the
    /// surface; the strength stored for it stays zero, because that is the field in the metal.
    /// </para>
    /// <para>A node in metal with no free node round it is inside a metal section and is never painted.</para>
    /// </remarks>
    internal static double StrengthDrawn(ViewportCut cut, IReadOnlyList<double> strengths, int i, int j)
    {
        var surface = cut.Surface;
        int nu = surface.Across.Count, nv = surface.Deep.Count;
        var k = (i * nv) + j;

        if (surface.Inside[k] is null)
        {
            return strengths[k];
        }

        var (sum, count) = (0.0, 0);

        for (var di = -1; di <= 1; di++)
        {
            for (var dj = -1; dj <= 1; dj++)
            {
                int a = i + di, b = j + dj;

                if ((di == 0 && dj == 0) || a < 0 || b < 0 || a >= nu || b >= nv)
                {
                    continue;
                }

                var n = (a * nv) + b;

                if (surface.Inside[n] is null && double.IsFinite(strengths[n]))
                {
                    sum += strengths[n];
                    count++;
                }
            }
        }

        return count > 0 ? sum / count : strengths[k];
    }

    /// <summary>The equipotentials on the plane, spaced over what the field reaches on it.</summary>
    /// <remarks>
    /// Over this plane's own range and not the scene's, whose lines are on z = 0: what the
    /// electrodes reach somewhere else is nothing a line here can show.
    /// </remarks>
    /// <param name="cut">The plane.</param>
    /// <param name="span">The volts the ends of its colors stand for.</param>
    /// <param name="reach">The volts a full set of lines is spread over (<see cref="ViewportCommand.LineReach"/>).</param>
    /// <param name="knee">The scale's knee, or null.</param>
    internal static List<PictureLine> Equipotentials(ViewportCut cut, double span, double reach, double? knee)
    {
        var lines = new List<PictureLine>();

        var surface = cut.Surface;
        int nu = surface.Across.Count, nv = surface.Deep.Count;
        var values = new double[nu, nv];
        double low = double.PositiveInfinity, high = double.NegativeInfinity;

        for (var i = 0; i < nu; i++)
        {
            for (var j = 0; j < nv; j++)
            {
                values[i, j] = Hole(surface, (i * nv) + j) ? double.NaN : surface.Drawn(i, j);

                if (double.IsFinite(values[i, j]))
                {
                    low = Math.Min(low, values[i, j]);
                    high = Math.Max(high, values[i, j]);
                }
            }
        }

        // Not the solve's rounding, on a plane midway between opposite potentials.
        if (!(high - low > SurfaceCommand.NoiseFloor * surface.ReferenceScale))
        {
            return lines;
        }

        var lifted = cut.OffsetMm + Forward(cut, Hair(surface));

        foreach (var level in ViewportCommand.LevelValues(Math.Max(low, -span), Math.Min(high, span), reach, knee))
        {
            // Darker than the color it lies on, which is the same color. On a plane colored by the
            // field's strength the lines are not on their own ramp, so they are drawn in ink.
            var (r, g, b) = cut.ByStrength
                ? (0.45, 0.45, 0.45)
                : ColorRamp.Diverging(Shading.Fraction(level, span, knee));

            foreach (var run in Contours.Trace(
                values, surface.Across[0], surface.Deep[0],
                surface.Across[1] - surface.Across[0], surface.Deep[1] - surface.Deep[0], level))
            {
                var points = new List<double>();

                void Add((double U, double V) at)
                {
                    var (x, y, z) = Point(cut, at.U, at.V, lifted);
                    points.AddRange([x, y, z]);
                }

                foreach (var at in run.Points)
                {
                    Add(at);
                }

                if (run.Closed && run.Points.Count > 0)
                {
                    Add(run.Points[0]);
                }

                if (points.Count >= 6)
                {
                    lines.Add(new PictureLine(points, 0.55 * r, 0.55 * g, 0.55 * b));
                }
            }
        }

        return lines;
    }

    /// <summary>The potential either way of ground that the ends of the plane's colors stand for, in volts.</summary>
    /// <remarks>
    /// What the electrodes reach, where the field is only theirs: a field with no charge in it is
    /// nowhere outside what its boundary holds, and the plane is held to that. With an
    /// analytic element in the model there is no such bound, and it is the wider of the two.
    /// <para>
    /// The electrodes are painted by their declared potentials and the plane is the field at the
    /// instant drawn, which is in a sequence's first phase. Where that phase, or a second supply,
    /// takes metal past what was declared, the scale runs to what it holds then: colors stopped
    /// at the declared value would paint the whole of it one red under a legend saying less.
    /// </para>
    /// </remarks>
    internal static double Span(ViewportCut cut, double field, double metal)
    {
        if (cut.WidestHeldVolts is not { } held || !(Math.Max(held, metal) > 0.0))
        {
            return Math.Max(field, metal);
        }

        // To a rounding the same number, so a plain static model keeps one scale and not two.
        return held > metal * (1.0 + 1e-9) ? held : metal;
    }

    /// <summary>How far the lines on the plane are brought in front of it, along the normal.</summary>
    internal static double Lift(ViewportCut cut, IReadOnlyList<PictureLine> paths)
    {
        var reach = FlightReach * Longer(cut.Surface);
        var n = cut.Normal;
        var behind = 0.0;

        foreach (var path in paths)
        {
            for (var p = n; p < path.PointsMm.Count; p += 3)
            {
                var depth = cut.LinesOnPositive ? cut.OffsetMm - path.PointsMm[p] : path.PointsMm[p] - cut.OffsetMm;

                if (depth <= reach)
                {
                    behind = Math.Max(behind, depth);
                }
            }
        }

        return Forward(cut, behind + Hair(cut.Surface));
    }

    /// <summary>Lines moved along the plane's normal.</summary>
    internal static List<PictureLine> Lifted(ViewportCut cut, IReadOnlyList<PictureLine> lines, double shift) =>
    [
        .. lines.Select(line => line with
        {
            PointsMm = [.. line.PointsMm.Select((v, p) => p % 3 == cut.Normal ? v + shift : v)],
        }),
    ];

    /// <summary>A surface with the part in front of the plane taken away.</summary>
    /// <remarks>
    /// A triangle that crosses is cut at the plane, each new corner at its place along the edge
    /// with the normal interpolated there, so the metal ends on the plane and not at the nearest
    /// vertex. A face lying in the plane goes as well: the half of a rod that is kept has its
    /// seam there, the plane shows that metal already, and two surfaces in one place come through
    /// one another in stripes.
    /// </remarks>
    internal static PictureMesh Clip(ViewportCut cut, PictureMesh mesh)
    {
        var n = cut.Normal;
        var flat = Hair(cut.Surface);
        var side = new List<double>(mesh.VerticesMm.Count / 3);
        var (kept, removed) = (0, 0);

        for (var v = n; v < mesh.VerticesMm.Count; v += 3)
        {
            side.Add(Side(cut, mesh.VerticesMm[v]));

            if (side[^1] >= 0.0)
            {
                kept++;
            }
            else
            {
                removed++;
            }
        }

        bool Lies(int t) =>
            Math.Abs(side[mesh.Triangles[t]]) < flat
            && Math.Abs(side[mesh.Triangles[t + 1]]) < flat
            && Math.Abs(side[mesh.Triangles[t + 2]]) < flat;

        if (removed == 0 && !Enumerable.Range(0, mesh.Triangles.Count / 3).Any(t => Lies(3 * t)))
        {
            return mesh;
        }

        if (kept == 0)
        {
            // Nothing left, and still in its place in the list: a pick counts meshes.
            return mesh with { VerticesMm = [], Normals = [], Triangles = [] };
        }

        var vertices = mesh.VerticesMm.ToList();
        var normals = mesh.Normals.ToList();
        var triangles = new List<int>(mesh.Triangles.Count);
        var corners = new List<int>(4);

        int Cross(int from, int to)
        {
            var t = side[from] / (side[from] - side[to]);

            for (var c = 0; c < 3; c++)
            {
                vertices.Add(c == n
                    ? cut.OffsetMm
                    : vertices[(3 * from) + c] + (t * (vertices[(3 * to) + c] - vertices[(3 * from) + c])));
                normals.Add(normals[(3 * from) + c] + (t * (normals[(3 * to) + c] - normals[(3 * from) + c])));
            }

            return (vertices.Count / 3) - 1;
        }

        for (var t = 0; t + 2 < mesh.Triangles.Count; t += 3)
        {
            if (Lies(t))
            {
                continue;
            }

            corners.Clear();

            for (var e = 0; e < 3; e++)
            {
                int from = mesh.Triangles[t + e], to = mesh.Triangles[t + ((e + 1) % 3)];

                if (side[from] >= 0.0)
                {
                    corners.Add(from);
                }

                if ((side[from] > 0.0 && side[to] < 0.0) || (side[from] < 0.0 && side[to] > 0.0))
                {
                    corners.Add(Cross(from, to));
                }
            }

            for (var c = 1; c + 1 < corners.Count; c++)
            {
                triangles.AddRange([corners[0], corners[c], corners[c + 1]]);
            }
        }

        return mesh with { VerticesMm = vertices, Normals = normals, Triangles = triangles };
    }

    /// <summary>Lines with the part in front of the plane taken away.</summary>
    internal static List<PictureLine> Clip(ViewportCut cut, IReadOnlyList<PictureLine> lines)
    {
        var n = cut.Normal;
        var kept = new List<PictureLine>();

        foreach (var line in lines)
        {
            var points = line.PointsMm;
            var run = new List<double>();

            void End()
            {
                if (run.Count >= 6)
                {
                    kept.Add(line with { PointsMm = [.. run] });
                }

                run.Clear();
            }

            for (var p = 0; p + 2 < points.Count; p += 3)
            {
                var here = Side(cut, points[p + n]);
                var before = p > 0 ? Side(cut, points[p - 3 + n]) : here;

                if ((before > 0.0 && here < 0.0) || (before < 0.0 && here > 0.0))
                {
                    var t = before / (before - here);

                    for (var c = 0; c < 3; c++)
                    {
                        run.Add(points[p - 3 + c] + (t * (points[p + c] - points[p - 3 + c])));
                    }
                }

                if (here >= 0.0)
                {
                    run.AddRange([points[p], points[p + 1], points[p + 2]]);
                }
                else
                {
                    End();
                }
            }

            End();
        }

        return kept;
    }

    /// <summary>The conductors the plane shows metal of, in the order of their meshes.</summary>
    private static List<SurfacePlateau> Metal(ViewportCut cut, IReadOnlySet<string>? hidden) =>
        [.. cut.Surface.Plateaus.Where(p => hidden is null || !hidden.Contains(p.Name ?? p.Conductor))];

    private static bool Hole(PotentialSurface surface, int node) =>
        !double.IsFinite(surface.Values[node]) || (surface.Outside is { } outside && outside[node]);

    /// <summary>How far a place along the normal is into the side that is kept.</summary>
    private static double Side(ViewportCut cut, double along) =>
        cut.KeepsPositive ? along - cut.OffsetMm : cut.OffsetMm - along;

    /// <summary>A distance out of the face the lines are drawn on, signed along the normal.</summary>
    private static double Forward(ViewportCut cut, double distance) => cut.LinesOnPositive ? distance : -distance;

    /// <summary>A distance too small to see, that keeps a line on the plane from being lost in it.</summary>
    private static double Hair(PotentialSurface surface) => 5e-4 * Longer(surface);

    /// <summary>The plane's longer side, in millimeters, whichever axis it is along.</summary>
    private static double Longer(PotentialSurface surface) =>
        Math.Max(surface.Across[^1] - surface.Across[0], surface.Deep[^1] - surface.Deep[0]);

    private static (double X, double Y, double Z) Point(ViewportCut cut, double across, double deep, double offset)
    {
        double On(string axis) =>
            cut.Surface.AcrossAxis == axis ? across : cut.Surface.DeepAxis == axis ? deep : offset;

        return (On("x"), On("y"), On("z"));
    }

    /// <summary>A mesh over only the vertices its triangles use.</summary>
    private static PictureMesh Compact(double[] vertices, double[] normals, List<int> triangles, double r, double g, double b)
    {
        var places = new Dictionary<int, int>();
        var ownVertices = new List<double>();
        var ownNormals = new List<double>();
        var remapped = new List<int>(triangles.Count);

        foreach (var node in triangles)
        {
            if (!places.TryGetValue(node, out var place))
            {
                place = ownVertices.Count / 3;
                places[node] = place;
                ownVertices.AddRange([vertices[3 * node], vertices[(3 * node) + 1], vertices[(3 * node) + 2]]);
                ownNormals.AddRange([normals[3 * node], normals[(3 * node) + 1], normals[(3 * node) + 2]]);
            }

            remapped.Add(place);
        }

        return new PictureMesh(ownVertices, ownNormals, remapped, r, g, b);
    }

    /// <summary>The box the plane is cut across, in millimeters.</summary>
    /// <remarks>
    /// <para>
    /// What is drawn of the instrument, within what was solved of it: the picture is framed to
    /// the first, so a plane over the whole of a solve's box ran off the window, and the field is
    /// known only inside the second. Along z a cross-section has no bound of its own - the solve
    /// says the geometry repeats - and the box is as deep as its metal is drawn, whatever is
    /// drawn beyond it: an ion that escaped along z is two meters off in a picture of plates
    /// ten millimeters deep, and a plane out to it would have no sample in the plates.
    /// </para>
    /// <para>
    /// A model with nothing solved is boxed by what is drawn alone, padded on each axis by a tenth
    /// of the longest, since a flight along a line has no width of its own.
    /// </para>
    /// </remarks>
    private static (double[] Min, double[] Max) Extent(FieldProbe probe, ViewportOutcome scene)
    {
        double[] min = [double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity];
        double[] max = [double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity];

        foreach (var (x, y, z) in Framing.Points(scene))
        {
            (min[0], min[1], min[2]) = (Math.Min(min[0], x), Math.Min(min[1], y), Math.Min(min[2], z));
            (max[0], max[1], max[2]) = (Math.Max(max[0], x), Math.Max(max[1], y), Math.Max(max[2], z));
        }

        if (probe.DomainMm() is { } domain)
        {
            double[] low = [domain.Min.X, domain.Min.Y, domain.Min.Z];
            double[] high = [domain.Max.X, domain.Max.Y, domain.Max.Z];
            var repeats = probe.Model.Fields.Any(f => f.Solve is { Symmetry: SolveSymmetry.Translational });

            if (repeats && MetalAlongZ(scene) is { } metal)
            {
                (min[2], max[2]) = metal;
            }

            for (var axis = 0; axis < 3; axis++)
            {
                if (!(axis == 2 && repeats))
                {
                    (min[axis], max[axis]) = (Math.Max(min[axis], low[axis]), Math.Min(max[axis], high[axis]));
                }

                // Nothing drawn, or nothing drawn with any width along this axis.
                if (!(max[axis] > min[axis]))
                {
                    (min[axis], max[axis]) = (low[axis], high[axis]);
                }
            }

            return (min, max);
        }

        if (!double.IsFinite(min[0]))
        {
            throw Refused(
                "cut",
                "there is nothing here to cut: no element of this model is solved in a box, and nothing is drawn to take one from",
                "leave --cut out");
        }

        var longest = Math.Max(max[0] - min[0], Math.Max(max[1] - min[1], max[2] - min[2]));
        var pad = longest > 0.0 ? 0.1 * longest : 1.0;

        return ([min[0] - pad, min[1] - pad, min[2] - pad], [max[0] + pad, max[1] + pad, max[2] + pad]);
    }

    /// <summary>How far along z the metal is drawn, or null where none is.</summary>
    private static (double Low, double High)? MetalAlongZ(ViewportOutcome scene)
    {
        var (low, high) = (double.PositiveInfinity, double.NegativeInfinity);

        foreach (var conductor in scene.Conductors)
        {
            for (var v = 2; v < conductor.VerticesMm.Count; v += 3)
            {
                (low, high) = (Math.Min(low, conductor.VerticesMm[v]), Math.Max(high, conductor.VerticesMm[v]));
            }
        }

        return high > low ? (low, high) : null;
    }

    /// <summary>Where along its normal a plane is put when nobody says.</summary>
    /// <remarks>
    /// Through zero where the instrument is built round it - at least a quarter of it on either
    /// side - which is where its beam is: the
    /// three-section trap's drawn box is 5 mm taller on one side than the other, and the middle
    /// of it cuts the rods and misses the ions. Along a beam that starts at zero and runs one
    /// way, zero is the instrument's end, and the middle is the place to open it.
    /// </remarks>
    private static double Middle(double low, double high) =>
        Math.Min(-low, high) > 0.25 * (high - low) ? 0.0 : 0.5 * (low + high);

    /// <summary>A cross-section's own plane; otherwise the one holding the two longer sides.</summary>
    private static string DefaultPlane(CompiledModel model, double[] min, double[] max)
    {
        if (model.Fields.Any(f => f.Solve is not null) && !model.Fields.Any(f => f.Solve3D is not null))
        {
            return "xy";
        }

        var (sx, sy, sz) = (max[0] - min[0], max[1] - min[1], max[2] - min[2]);

        return sy <= sx && sy <= sz ? "xz" : sx <= sz ? "yz" : "xy";
    }

    /// <summary>What the plane's samples said that bears on a picture of them.</summary>
    /// <remarks>
    /// The scene already carries what the solves and the instant said. What is left is about the
    /// plane, and a potential surface's words for it are about a height and a file of readings
    /// that a colored plane does not have.
    /// </remarks>
    private static List<ValidityWarning> Own(PotentialSurface surface, IReadOnlyList<ValidityWarning> sampled)
    {
        var own = new List<ValidityWarning>();

        foreach (var warning in sampled)
        {
            var message = warning.Code switch
            {
                "render.plateau-disagrees" => warning.Message,
                "render.interpolant-overshoot" => string.Create(
                    CultureInfo.InvariantCulture,
                    $"the field read on the cutting plane runs from {surface.SampledLowest:G6} to {surface.SampledHighest:G6} V, past the {surface.AppliedLowest:G6} to {surface.AppliedHighest:G6} V the conductors hold: that is the interpolant beside a conductor's face and not the field, and it is colored as the end of the conductors' range"),
                "probe.refused" => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{surface.Refused} point(s) of the cutting plane were refused by the field (a singular axis, say) and are left as holes in it"),
                _ => null,
            };

            if (message is not null)
            {
                own.Add(new ValidityWarning(warning.Code, message, warning.Severity));
            }
        }

        return own;
    }

    private static EinzelException Refused(string flag, string constraint, string suggestion) =>
        new(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = FlagPath.Of(flag),
            Constraint = constraint,
            Suggestion = suggestion,
        });
}
