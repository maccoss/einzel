using System.Globalization;

using Einzel.Render;

namespace Einzel.Commands;

/// <summary>Where to look at one instrument from, given the way it runs.</summary>
/// <param name="Along">The axis its length is along, <c>x</c> or <c>z</c>.</param>
/// <param name="Iso">From above and to one side, its length running left to right.</param>
/// <param name="Side">Square to its length, with y up.</param>
/// <param name="Top">Straight down.</param>
/// <param name="End">Straight along its length.</param>
public sealed record InstrumentViews(
    char Along,
    (double Azimuth, double Elevation) Iso,
    (double Azimuth, double Elevation) Side,
    (double Azimuth, double Elevation) Top,
    (double Azimuth, double Elevation) End);

/// <summary>One colored triangle mesh in a composed picture.</summary>
/// <param name="VerticesMm">Positions as consecutive x, y, z triples, in millimeters.</param>
/// <param name="Normals">Unit normals, one triple per vertex.</param>
/// <param name="Triangles">Vertex indices, three per triangle.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
/// <param name="Colors">
/// Per-vertex red, green and blue triples, interpolated across each triangle; null colors the
/// whole mesh one color. A potential surface is colored by the potential at each node.
/// </param>
public sealed record PictureMesh(
    IReadOnlyList<double> VerticesMm,
    IReadOnlyList<double> Normals,
    IReadOnlyList<int> Triangles,
    double R,
    double G,
    double B,
    IReadOnlyList<double>? Colors = null);

/// <summary>One colored polyline in a composed picture.</summary>
/// <param name="PointsMm">Consecutive x, y, z triples, in millimeters.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
/// <param name="SegmentColors">
/// A color for each segment, three numbers each, in place of <paramref name="R"/>,
/// <paramref name="G"/> and <paramref name="B"/>; null for one color along the whole line.
/// Drawn by the still's rasterizer; the window draws a line in its one color.
/// </param>
public sealed record PictureLine(
    IReadOnlyList<double> PointsMm, double R, double G, double B, IReadOnlyList<double>? SegmentColors = null);

/// <summary>One layer of a composed picture, drawn whole before the next.</summary>
/// <param name="Name">What the layer is: field, paths, ends, stops, rims, selection, cut, conductors or density.</param>
/// <param name="Meshes">Its surfaces.</param>
/// <param name="Lines">Its polylines.</param>
/// <param name="Alpha">How opaque it is, from zero to one.</param>
/// <param name="WritesDepth">Whether it occludes what is drawn after it.</param>
/// <param name="DepthBias">
/// How much nearer than its geometry the layer is depth-tested, in clip-space depth; a wire mesh
/// lying on its own surface needs one so the lines are not lost to rounding.
/// </param>
public sealed record PictureLayer(
    string Name,
    IReadOnlyList<PictureMesh> Meshes,
    IReadOnlyList<PictureLine> Lines,
    double Alpha,
    bool WritesDepth,
    double DepthBias = 0.0)
{
    /// <summary>Whether the layer is drawn only where one listed before it is in front of it.</summary>
    public bool Behind { get; init; }

    /// <summary>The width of its lines, in pixels, where the command draws the picture; null for the picture's own.</summary>
    public double? LineWidthPx { get; init; }

    /// <summary>Which layer lying on a surface is seen where two are; see <see cref="Einzel.Render.RasterLayer.Rank"/>.</summary>
    public int Rank { get; init; }
}

/// <summary>One color scale, as the picture actually draws it.</summary>
/// <param name="Quantity">What the colors mean: <c>energy</c> or <c>potential</c>.</param>
/// <param name="Unit">The unit the ends are in, <c>eV</c> or <c>V</c>.</param>
/// <param name="Low">The value the low end of the ramp stands for.</param>
/// <param name="High">The value the high end stands for.</param>
/// <param name="Diverging">
/// Whether the ramp is the diverging one, which is symmetric about zero, rather than the
/// sequential one. A caller drawing the swatch samples
/// <see cref="ColorRamp.Diverging"/> or <see cref="ColorRamp.At"/> accordingly.
/// </param>
/// <param name="Knee">
/// Null where the ramp is linear in the value. Otherwise the potential, in the row's unit, at
/// which the scale bends from linear to logarithmic: a value <c>V</c> sits at
/// <c>asinh(V / Knee) / asinh(High / Knee)</c> of the way from the middle to the end
/// (<see cref="Shading.Knee"/>). A legend must say so, since the ends alone no longer tell a
/// reader where a color falls.
/// </param>
/// <remarks>
/// <para>
/// <b>GRD-1's argument applied to a picture.</b> A trajectory bundle and a field are drawn
/// in colors that stand for numbers, and a color with no number beside it is a bare
/// quantity in the one place a reader cannot recompute it. The viewport anchors both ramps
/// once across everything shown, so the ends are a property of the whole picture rather
/// than of any one path or contour - which is exactly what makes them statable.
/// </para>
/// <para>
/// <b>Here rather than in the window, because the ends are not the observed range.</b> The
/// potential ramp is symmetric about ground: a legend reading the lowest and highest
/// potentials would not describe the picture, since a lens holding 0 and 500 V is drawn on
/// a ramp running -500 to +500. The window that computed that for itself had the rule in a
/// comment in its code-behind, which is how two surfaces come to say different things about
/// one model.
/// </para>
/// </remarks>
public sealed record ColorScale(
    string Quantity,
    string Unit,
    double Low,
    double High,
    bool Diverging,
    double? Knee = null)
{
    /// <summary>True where the two ends are one value, as for a monoenergetic bundle.</summary>
    /// <remarks>
    /// Every path of such a bundle is painted at the ramp's midpoint, so the scale it states
    /// is one value on one color and not a gradient across a range nothing is drawn over.
    /// </remarks>
    public bool IsSingleValue => Low == High;

    /// <summary>
    /// Whether the row is the field-strength scale (<see cref="ColorRamp.Strength"/>), which is
    /// sequential and logarithmic: a value <c>E</c> sits at <c>log(E / Low) / log(High / Low)</c> of
    /// the bar, and one stronger than <see cref="High"/> at its end.
    /// </summary>
    public bool Strength { get; init; }
}

/// <summary>
/// What the viewport draws, decided once, for everything that draws it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The window and <c>einzel render still</c> draw from this and from nothing else.</b> A
/// still is only worth having if it is the picture the window shows: what colors an electrode
/// takes, which layers exist and in what order, which are translucent and whether they hide
/// what is behind them. Each of those was a decision inside the shell's GL control, and a
/// still that made them again would drift from the window the first time one of them
/// changed - the same way <c>run</c> and <c>test</c> came to disagree twice, by computing
/// one quantity two ways.
/// </para>
/// <para>
/// <b>In the command layer because UI-1 draws the line there.</b> The shell may reach the
/// engine through <c>Einzel.Commands</c> only, and may not produce render output; the
/// rasterizer that makes a still lives in <c>Einzel.Render</c>, which may not reference this
/// assembly. So the decisions live here, and the rasterizer is handed plain triangles, lines
/// and a matrix with no choices left in them.
/// </para>
/// </remarks>
public static class ViewportPicture
{
    /// <summary>The direction the scene is lit from, in world coordinates, not yet unit length.</summary>
    /// <remarks>
    /// In world space rather than eye space, which is what the window's shader has always
    /// done: the light does not follow the camera, so turning the instrument changes how its
    /// faces are lit, the way turning a real one under a lamp does.
    /// </remarks>
    public static readonly (double X, double Y, double Z) Light = (0.4, 0.7, 1.0);

    /// <summary>The share of each color a surface keeps however it faces the light.</summary>
    /// <remarks>
    /// A quarter, so a face turned edge-on to the light is dark rather than black and a
    /// conductor never disappears into the ground behind it.
    /// </remarks>
    public const double Ambient = 0.25;

    /// <summary>How opaque the conductors are when a reader asks to see through them.</summary>
    public const double SeeThroughOpacity = 0.35;

    /// <summary>The color of a flight where metal hides it: pale, over electrodes that are red, blue and gray.</summary>
    /// <remarks>
    /// One color and not the flight's own. The energy ramp is dark, chosen against a white
    /// ground, and disappears on dark metal; and a line that is not where it looks to be has
    /// to look different from one that is. Flights colored by which ion they are or how they
    /// ended are drawn in <see cref="FlightColors.BehindMetal"/> instead: an instrument is metal
    /// round a beam, so one color here would leave most of a picture saying nothing of either.
    /// </remarks>
    public static readonly (double R, double G, double B) ThroughMetal = (1.0, 0.95, 0.55);

    /// <summary>How opaque the density shells are.</summary>
    /// <remarks>
    /// Translucent always, because they are nested: an opaque outer contour would hide the
    /// core, which is the part of a packet a reader is looking for.
    /// </remarks>
    public const double DensityOpacity = 0.30;

    /// <summary>The named views, as azimuth and elevation in degrees.</summary>
    /// <remarks>
    /// <para>
    /// <b>Named rather than only the gestures.</b> Ion optics is read as an axial section and
    /// two transverse ones, and getting to one by dragging is approximate where a name is
    /// exact.
    /// </para>
    /// <para>
    /// <b>Iso first, because a cross-section is uncapped.</b> A translational solve's
    /// conductors are prisms with no ends, so looking straight down the invariant axis - the
    /// side view - shows no face of them, only the outline of each at its two ends
    /// (<see cref="Rims"/>). The window opens here and a still defaults here.
    /// </para>
    /// <para>
    /// <b>A view from above has a negative elevation.</b> The direction toward the viewer is
    /// (cos e sin a, -sin e, cos e cos a), so a positive one looks up from underneath. The
    /// first version had 24 and 90 here, and "top" showed the floor of an instrument and hid
    /// its roof.
    /// </para>
    /// </remarks>
    public static readonly IReadOnlyDictionary<string, (double Azimuth, double Elevation)> Views =
        new Dictionary<string, (double, double)>(StringComparer.Ordinal)
        {
            ["iso"] = (-32.0, -24.0),
            ["side"] = (0.0, 0.0),
            ["top"] = (0.0, -90.0),
            ["front"] = (90.0, 0.0),
        };

    /// <summary>The views of one instrument, turned to the way it runs.</summary>
    /// <param name="outcome">The scene.</param>
    /// <returns>Where to look from for each, and which axis the instrument runs along.</returns>
    /// <remarks>
    /// <para>
    /// <b>"Side" has to show the length of the thing.</b> The names in <see cref="Views"/> are
    /// fixed to the axes, which is right for a command that has to draw the same picture of any
    /// model, and most models run along x. One built along z - a linear trap, the Ion
    /// Processor - shows its end plate from that side view and nothing else.
    /// </para>
    /// <para>
    /// The instrument runs along z where its metal and its flights reach half as far again along z
    /// as along x, and as along y. A ring is as wide as it is high, so its width says nothing of
    /// which way the instrument runs: one thin ring was taken for an instrument along z, and its
    /// side view looked down the bore. A cross-section's drawn depth is a convention and not a length,
    /// so its conductors are left out.
    /// </para>
    /// </remarks>
    public static InstrumentViews ViewsFor(ViewportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        double[] low = [double.MaxValue, double.MaxValue, double.MaxValue];
        double[] high = [double.MinValue, double.MinValue, double.MinValue];

        void Take(IReadOnlyList<double> from, int at)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                low[axis] = Math.Min(low[axis], from[at + axis]);
                high[axis] = Math.Max(high[axis], from[at + axis]);
            }
        }

        foreach (var conductor in outcome.Conductors.Where(c => c.RimsMm.Count == 0))
        {
            for (var i = 0; i + 2 < conductor.VerticesMm.Count; i += 3)
            {
                Take(conductor.VerticesMm, i);
            }
        }

        // A thin plate the ions fly through is wider than it is thick, and they say which way the instrument runs. Through a
        // cross-section they drift along the depth it has not got.
        if (outcome.Conductors.All(c => c.RimsMm.Count == 0))
        {
            foreach (var point in outcome.Trajectories.SelectMany(t => t.PointsMm).Where(p => p.Count >= 3))
            {
                Take(point, 0);
            }
        }

        var alongZ = high[2] > low[2] && high[2] - low[2] > 1.5 * Math.Max(high[0] - low[0], high[1] - low[1]);

        return alongZ
            ? new InstrumentViews('z', Iso: (-58.0, -24.0), Side: (-90.0, 0.0), Top: (-90.0, -90.0), End: (0.0, 0.0))
            : new InstrumentViews('x', Views["iso"], Views["side"], Views["top"], Views["front"]);
    }

    /// <summary>How brightly a surface is drawn, given its normal.</summary>
    /// <param name="nx">Normal, x.</param>
    /// <param name="ny">Normal, y.</param>
    /// <param name="nz">Normal, z.</param>
    /// <returns>The factor its color is multiplied by, from <see cref="Ambient"/> to one.</returns>
    /// <remarks>
    /// <b>Two-sided</b>: the absolute value of the lambert term, because a surface's winding
    /// says which way is out and a viewport should not go dark because one normal is
    /// backwards - and because a printed board and a zero-width cap are sheets, lit from
    /// whichever side a reader looks at them. A zero normal is no direction at all and gets
    /// the ambient term alone.
    /// </remarks>
    public static double Brightness(double nx, double ny, double nz)
    {
        var length = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));

        if (!(length > 0.0))
        {
            return Ambient;
        }

        var (lx, ly, lz) = Light;
        var light = Math.Sqrt((lx * lx) + (ly * ly) + (lz * lz));
        var lambert = Math.Abs(((nx * lx) + (ny * ly) + (nz * lz)) / (length * light));

        return Ambient + ((1.0 - Ambient) * lambert);
    }

    /// <summary>How brightly a line is drawn.</summary>
    /// <remarks>
    /// A line has no surface, so it is given the constant normal the window has always
    /// uploaded with its paths - one shader for both, rather than two to keep in step.
    /// </remarks>
    public static double LineBrightness => Brightness(0.0, 0.0, 1.0);

    /// <summary>Composes what the viewport draws, in the order it is drawn.</summary>
    /// <param name="outcome">What the command layer measured.</param>
    /// <param name="conductorOpacity">How opaque the conductors are, from zero to one.</param>
    /// <param name="hidden">
    /// Names of electrodes to leave out, or null for none. An electrode left out is not drawn and
    /// nothing else changes: the others keep their colors, the legend its ends and the camera its
    /// frame, because the metal is still there and the field and the flights are still its.
    /// </param>
    /// <param name="cut">
    /// A plane to cut the instrument open on, or null for the whole instrument. The metal on one
    /// side of it goes, the potential on it is drawn in color, and the equipotentials are drawn
    /// on it where they were drawn on the plane z = 0.
    /// </param>
    /// <param name="selected">
    /// The electrode a person clicked, or null. The others are drawn faded toward the background and
    /// a box is drawn round it, so its own colors - which stand for its potential - are not changed.
    /// </param>
    /// <param name="throughMetal">Whether to draw the part of a flight that metal hides, as a pale line over the metal.</param>
    /// <param name="coloredBy">What the flights are colored by.</param>
    /// <returns>
    /// The field, the paths, the marks, the rims of open ends, the box round the selected electrode,
    /// the cutting plane, the conductors and the density, as layers.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>The paths and the field first, and the order is the point.</b> An ion flies down
    /// the bore, so it is inside every electrode it passes; drawn after opaque metal it sits
    /// behind the near wall at every pixel. Drawn first, into depth, the metal blends over it
    /// and the flight reads through. The field is drawn on the section plane through the
    /// bore, for the same reason.
    /// </para>
    /// <para>
    /// <b>Translucent layers write no depth.</b> A translucent surface that writes depth hides
    /// everything drawn behind it afterwards, so "see through the metal" would reveal only
    /// what happened to be drawn first. They are still depth-TESTED, so the paths drawn
    /// before them still read through.
    /// </para>
    /// <para>
    /// <b>RND-8 is not decided here.</b> A diffusive model has no paths in its bundle at all,
    /// so an empty layer is the transport mode's answer carried through.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<PictureLayer> Compose(
        ViewportOutcome outcome,
        double conductorOpacity = 1.0,
        IReadOnlySet<string>? hidden = null,
        ViewportCut? cut = null,
        ElectrodeHolding? selected = null,
        bool throughMetal = false,
        FlightColoring coloredBy = FlightColoring.Energy)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var opacity = Math.Clamp(conductorOpacity, 0.0, 1.0);
        var knee = outcome.PotentialKneeVolts;
        var span = cut is null ? 0.0 : CutSpan(outcome, cut);
        var rims = Rims(outcome, hidden, selected);
        IReadOnlyList<PictureLine> paths = Paths(outcome, coloredBy);
        var ends = EndMarks(outcome);

        // The flights, and the source and plane marks with them, in front of the plane they run along.
        if (cut is not null)
        {
            var lift = CuttingPlane.Lift(cut, paths);

            paths = CuttingPlane.Lifted(cut, paths, lift);
            ends = CuttingPlane.Lifted(cut, ends, lift);
        }

        var field = new PictureLayer(
            "field", [], cut is null ? Field(outcome) : CuttingPlane.Equipotentials(cut, span, LineReach(outcome, span), knee), 1.0, WritesDepth: true);
        var flights = new PictureLayer("paths", [], paths, 1.0, WritesDepth: true);
        var marks = new PictureLayer("ends", [], ends, 1.0, WritesDepth: true);
        var box = new PictureLayer("selection", [], Marked(outcome, hidden, selected), 1.0, WritesDepth: true);
        var outlines = new PictureLayer("rims", [], cut is null ? rims : CuttingPlane.Clip(cut, rims), 1.0, WritesDepth: true);
        var plane = new PictureLayer("cut", cut is null ? [] : CuttingPlane.Meshes(cut, hidden, span, knee), [], 1.0, WritesDepth: true);
        var metal = new PictureLayer("conductors", Conductors(outcome, hidden, cut, selected), [], opacity, WritesDepth: opacity >= 1.0);
        var density = new PictureLayer("density", Density(outcome), [], DensityOpacity, WritesDepth: false);

        // In the rasterizer's pass order, so the window - which draws its layers in list order -
        // draws them as the still does: one rule, not two that happen to agree today.
        if (!throughMetal)
        {
            return InDrawOrder([field, flights, marks, box, outlines, plane, metal, density]);
        }

        // The metal first, then what it hides, then everything else over both. Hidden by the
        // metal and by nothing else: listed after the flights, one flight passing behind another
        // would be drawn as though metal were in the way. Metal that is seen through writes no
        // depth and so hides nothing, and this layer then draws nothing.
        var behind = new PictureLayer(
            "through",
            [],
            [
                .. paths.Select(l =>
                {
                    var (r, g, b) = FlightColors.BehindMetal((l.R, l.G, l.B), coloredBy);

                    return new PictureLine(l.PointsMm, r, g, b);
                }),
                // Where ions start is inside something in most instruments, and what cannot be seen cannot be taken hold of.
                .. ends.Select(l => new PictureLine(l.PointsMm, MarkBehindMetal.R, MarkBehindMetal.G, MarkBehindMetal.B)),
            ],
            1.0,
            WritesDepth: false) { Behind = true };

        return InDrawOrder([outlines, metal, behind, plane, field, flights, marks, box, density]);
    }

    /// <summary>How far the flights are drawn from where they flew, in millimeters: in front of the plane a picture is cut on.</summary>
    /// <param name="outcome">The scene.</param>
    /// <param name="cut">The cut, or null.</param>
    /// <returns>The shift, which is nothing for a picture that is not cut.</returns>
    /// <remarks>
    /// Seen square to the plane it does not show. From any other side a mark put where an ion
    /// was stands beside the line of its flight, by the width of the beam.
    /// </remarks>
    public static (double X, double Y, double Z) FlightShift(ViewportOutcome outcome, ViewportCut? cut)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (cut is null)
        {
            return (0.0, 0.0, 0.0);
        }

        var lift = CuttingPlane.Lift(cut, Paths(outcome));

        return (lift * cut.Facet.X, lift * cut.Facet.Y, lift * cut.Facet.Z);
    }

    /// <summary>The picture's matrix for marks drawn over it that belong on the flights.</summary>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <param name="shift">What <see cref="FlightShift"/> gave.</param>
    /// <returns>A matrix that puts a place on a flight where the flight is drawn.</returns>
    public static double[] OnFlights(IReadOnlyList<double> matrix, (double X, double Y, double Z) shift)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        double[] moved = [.. matrix];

        for (var row = 0; row < 4; row++)
        {
            moved[12 + row] += (matrix[row] * shift.X) + (matrix[4 + row] * shift.Y) + (matrix[8 + row] * shift.Z);
        }

        return moved;
    }

    /// <summary>Layers in the order a still draws them (<see cref="Rasterizer.DrawOrder{T}"/>).</summary>
    /// <param name="layers">The layers.</param>
    /// <returns>Them, opaque first, then depth-biased, then translucent, list order kept within each.</returns>
    /// <remarks>
    /// The window draws in list order and does not read <see cref="PictureLayer.DepthBias"/>, so the
    /// two agree because what the window draws carries no bias: the window draws only
    /// <see cref="Compose"/> and <see cref="DensityLayer"/>, neither of which makes a biased layer,
    /// and the one biased layer there is - <c>render surface</c>'s wire mesh - is drawn by stills
    /// alone. Pinned by a test, so a biased layer reaching the window is caught rather than drawn
    /// unbiased.
    /// </remarks>
    public static IReadOnlyList<PictureLayer> InDrawOrder(IEnumerable<PictureLayer> layers) =>
        Rasterizer.DrawOrder(layers, l => l.Alpha, l => l.DepthBias);

    /// <summary>The density layer alone, for a frame of a run that is still going.</summary>
    /// <param name="outcome">The frame.</param>
    /// <returns>The layer <see cref="Compose"/> would give for it.</returns>
    /// <remarks>
    /// Only the density changes between frames - the sequencer refuses a stage that moves an
    /// electrode - so re-composing a whole trap's metal per frame would be work the window
    /// then throws away.
    /// </remarks>
    public static PictureLayer DensityLayer(ViewportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        return new PictureLayer("density", Density(outcome), [], DensityOpacity, WritesDepth: false);
    }

    /// <summary>The scales the colors in this picture mean, each one that means something.</summary>
    /// <param name="outcome">The bundle the picture is composed from.</param>
    /// <param name="cut">The plane it is cut open on, or null.</param>
    /// <param name="coloredBy">What the flights are colored by; only energy is a scale, and <see cref="FlightColors.Key"/> has the key to mass-to-charge.</param>
    /// <returns>
    /// Energy where there are trajectories, then the potential scales, in drawing order;
    /// empty for a picture whose layers carry no quantity, such as bare geometry at ground.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>A null outcome, meaning no picture, has no scales.</b>
    /// </para>
    /// <para>
    /// <b>Shown only where it means something</b>, which is the rule the viewport draws by: a
    /// diffusive model has no trajectories, so an energy scale under it would state a range
    /// over an empty set. Every end here comes from the helper the matching layer is colored
    /// with, so a legend cannot describe a ramp the picture is not using.
    /// </para>
    /// <para>
    /// <b>One row per span rather than one row per quantity</b>, because the field and the
    /// metal anchor separately: contour levels are chosen inside the domain and generally do
    /// not reach the electrodes, and a driven electrode is colored by the peak it reaches
    /// rather than the DC it sits at. Where the two agree this collapses to one row saying
    /// <c>potential</c>; where they differ, saying one number for both would be describing a
    /// ramp neither layer uses. Whether the two layers should share a span is a separate
    /// question about the picture and is recorded in <c>docs/shell.md</c>.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<ColorScale> Scales(
        ViewportOutcome? outcome, ViewportCut? cut = null, FlightColoring coloredBy = FlightColoring.Energy)
    {
        // No picture, no scales: what a window shows when it has cleared its viewport or has
        // not drawn one yet. Decided here so it is not a second rule in code-behind.
        if (outcome is null)
        {
            return [];
        }

        var scales = new List<ColorScale>(3);

        if (coloredBy == FlightColoring.Energy && outcome.Trajectories.Count > 0 && outcome.LowestEnergyEv is not null)
        {
            var (low, high) = EnergyEnds(outcome);

            scales.Add(new ColorScale("energy", "eV", low, high, Diverging: false));
        }

        var field = outcome.Equipotentials.Count > 0 ? PotentialSpan(outcome) : 0.0;

        // One knee for every potential row: the field and the metal are colored on the same
        // scale, bent where the electrodes fall into groups a decade apart.
        var knee = outcome.PotentialKneeVolts;

        // The TRUE widest rather than Shading.Span, whose fallback of one volt exists so the
        // fraction it feeds cannot divide by zero. A geometry entirely at ground has no
        // potential scale to state, and stating a one-volt one would invent a range. Over the
        // conductors that are DRAWN, as the paint's span is: metal with no triangles is not
        // on the screen and must not widen a scale stated for what is.
        var metal = Shading.Widest(Drawn(outcome));

        // ONE ROW WHERE THE TWO ARE THE SAME RAMP TO LOOK AT, which is what a legend is
        // read against. The tolerance is relative and perceptual rather than a rounding: on
        // the shipped einzel lens the metal reaches 500 V and the field 502 - the interpolant
        // overshooting a conductor's step, which it does by construction - and two rows
        // apart by four parts in a thousand are two rows nobody can tell apart, inviting a
        // reader to go looking for the difference between them. The WIDER is reported, so
        // nothing drawn falls outside the scale that is stated.
        var wider = Math.Max(field, metal);

        // Cut open and colored by the field's strength: the electrodes keep their potential scale,
        // and the plane has its own.
        if (cut is { ByStrength: true })
        {
            if (metal > 0.0)
            {
                scales.Add(new ColorScale("electrodes", "V", -metal, metal, Diverging: true, knee));
            }

            if (cut.StrengthScale is { } strength)
            {
                scales.Add(new ColorScale("field strength", "V/m", strength.Low, strength.High, Diverging: false) { Strength = true });
            }

            return scales;
        }

        // Cut open, the plane is most of what is colored, and it and the lines on it have one span.
        if (cut is not null)
        {
            var span = CutSpan(outcome, cut);

            if (metal > 0.0 && metal != span)
            {
                scales.Add(new ColorScale("electrodes", "V", -metal, metal, Diverging: true, knee));
            }

            if (span > 0.0)
            {
                scales.Add(new ColorScale(
                    metal > 0.0 && metal != span ? "field" : "potential", "V", -span, span, Diverging: true, knee));
            }

            return scales;
        }

        if (field > 0.0 && metal > 0.0 && Math.Abs(field - metal) <= 0.01 * wider)
        {
            scales.Add(new ColorScale("potential", "V", -wider, wider, Diverging: true, knee));

            return scales;
        }

        if (field > 0.0)
        {
            scales.Add(new ColorScale("field", "V", -field, field, Diverging: true, knee));
        }

        if (metal > 0.0)
        {
            scales.Add(new ColorScale("electrodes", "V", -metal, metal, Diverging: true, knee));
        }

        return scales;
    }

    /// <summary>
    /// How far either way the diverging ramp runs: symmetric about ground, because stretching
    /// it across the observed range puts the neutral color at the arithmetic middle and a
    /// grounded electrode would be painted like a negative one.
    /// </summary>
    private static double PotentialSpan(ViewportOutcome outcome) => Math.Max(
        Math.Abs(outcome.LowestPotentialVolts ?? 0.0),
        Math.Abs(outcome.HighestPotentialVolts ?? 0.0));

    /// <summary>The volts a cut's lines are spread over: the scene's, and no more than its colors run to.</summary>
    private static double LineReach(ViewportOutcome outcome, double span) =>
        outcome.LowestPotentialVolts is { } low && outcome.HighestPotentialVolts is { } high
            ? Math.Min(span, high - low)
            : span;

    private static double CutSpan(ViewportOutcome outcome, ViewportCut cut) =>
        CuttingPlane.Span(cut, PotentialSpan(outcome), Shading.Widest(Drawn(outcome)));

    /// <summary>The ends of the sequential ramp, anchored once across the whole bundle.</summary>
    /// <remarks>
    /// One value where they are as near as the integrator keeps an energy (ACC-4): in a magnet no ion's changes, and stretched over what is left the
    /// ramp would color a path by rounding.
    /// </remarks>
    internal static (double Low, double High) EnergyEnds(ViewportOutcome outcome)
    {
        var low = outcome.LowestEnergyEv ?? 0.0;

        var high = outcome.HighestEnergyEv ?? low;

        if (high == low || high - low > 1e-6 * high)
        {
            return (low, high);
        }

        var one = double.Parse(high.ToString("G7", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        return (one, one);
    }

    private static List<PictureLine> Field(ViewportOutcome outcome)
    {
        var span = PotentialSpan(outcome);
        var knee = outcome.PotentialKneeVolts;

        var lines = new List<PictureLine>();

        foreach (var level in outcome.Equipotentials)
        {
            var fraction = Shading.Fraction(level.PotentialVolts, span, knee);

            var (r, g, b) = ColorRamp.Diverging(fraction);

            foreach (var polyline in level.PathsMm)
            {
                if (polyline.Count >= 6)
                {
                    lines.Add(new PictureLine(polyline, r, g, b));
                }
            }
        }

        return lines;
    }

    /// <summary>How many sides the circle of a detector's radius is drawn with.</summary>
    public const int RadiusSides = 72;

    /// <summary>
    /// Half the side of the square drawn for a plane with no radius, in units of
    /// <see cref="FlightEnds.SpanMm"/>.
    /// </summary>
    public const double TileSpans = 3.0;

    /// <summary>The length of the arrow drawn along the launch direction, in the same units.</summary>
    public const double ArrowSpans = 4.0;

    /// <summary>
    /// Where the flight begins and where it is caught, as lines: a cross and an arrow at the
    /// source, and for each plane of the detector the circle of its radius, or a square
    /// where it has none.
    /// </summary>
    /// <param name="outcome">What the command layer produced.</param>
    /// <returns>The lines, in the picture's ink; none where the model has no flight ends.</returns>
    /// <remarks>
    /// <para>
    /// <b>A picture with no beginning and no end is hard to read</b>: a reflectron's ion is
    /// caught on a plane behind where it started, and nothing else in the drawing says which
    /// end is which. The Windows-only window drew a sphere and a quad for these and the
    /// window that replaced it drew nothing, which no test noticed, since neither was a
    /// required view.
    /// </para>
    /// <para>
    /// <b>A radius is drawn as the dimension it is</b>, a circle of that radius about the
    /// plane's point, inscribed in <see cref="RadiusSides"/> sides. A plane with no radius
    /// has no edge to draw, so it gets a square of <see cref="TileSpans"/> spans a side with
    /// a cross through its point: a convention (GRD-12), and drawn differently from a radius
    /// so the two are not mistaken for each other. A plane ions are only recorded at is that square
    /// with no cross in it, since an ion goes through, and a short arrow the way its normal
    /// points, since the two ways through are counted apart. Every plane of the detector is drawn, the
    /// further ones as the first.
    /// </para>
    /// <para>
    /// Public so that the camera fits its frame to these as it does to everything else drawn
    /// (<see cref="Framing"/>): a detector's disk can be the widest thing in a picture.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<PictureLine> EndMarks(ViewportOutcome outcome) => [.. Marks(outcome).SelectMany(mark => mark.Lines)];

    /// <summary>The same lines, each mark's by itself with what it marks.</summary>
    /// <param name="outcome">What the command layer produced.</param>
    /// <returns>The marks, in the order drawn.</returns>
    internal static IReadOnlyList<(PlacedMark Mark, IReadOnlyList<PictureLine> Lines)> Marks(ViewportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (outcome.Ends is not { } ends)
        {
            return [];
        }

        var (r, g, b) = ScaleIndicator.Ink;
        var marks = new List<(PlacedMark Mark, IReadOnlyList<PictureLine> Lines)>();
        var lines = new List<PictureLine>();
        var span = ends.SpanMm;

        PictureLine Line(params (double X, double Y, double Z)[] points)
        {
            var flat = new double[3 * points.Length];

            for (var p = 0; p < points.Length; p++)
            {
                (flat[3 * p], flat[(3 * p) + 1], flat[(3 * p) + 2]) = points[p];
            }

            return new PictureLine(flat, r, g, b);
        }

        // A source: a cross along the three axes, and an arrow the way the nominal ion leaves.
        void Source(IReadOnlyList<double> pointMm, IReadOnlyList<double> direction)
        {
            var s = (X: pointMm[0], Y: pointMm[1], Z: pointMm[2]);

            lines.Add(Line((s.X - span, s.Y, s.Z), (s.X + span, s.Y, s.Z)));
            lines.Add(Line((s.X, s.Y - span, s.Z), (s.X, s.Y + span, s.Z)));
            lines.Add(Line((s.X, s.Y, s.Z - span), (s.X, s.Y, s.Z + span)));

            Arrow(s, (direction[0], direction[1], direction[2]));
        }

        void Arrow((double X, double Y, double Z) s, (double X, double Y, double Z) d)
        {
            var length = Math.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z));

            if (length <= 0.0)
            {
                return;
            }

            d = (d.X / length, d.Y / length, d.Z / length);

            var (au, av) = Across(d);
            var reach = ArrowSpans * span;
            var tip = (X: s.X + (reach * d.X), Y: s.Y + (reach * d.Y), Z: s.Z + (reach * d.Z));
            var neck = (X: tip.X - (span * d.X), Y: tip.Y - (span * d.Y), Z: tip.Z - (span * d.Z));
            var barb = 0.4 * span;

            lines.Add(Line(s, tip));
            lines.Add(Line(
                (neck.X + (barb * au.X), neck.Y + (barb * au.Y), neck.Z + (barb * au.Z)),
                tip,
                (neck.X - (barb * au.X), neck.Y - (barb * au.Y), neck.Z - (barb * au.Z))));
            lines.Add(Line(
                (neck.X + (barb * av.X), neck.Y + (barb * av.Y), neck.Z + (barb * av.Z)),
                tip,
                (neck.X - (barb * av.X), neck.Y - (barb * av.Y), neck.Z - (barb * av.Z))));
        }

        // What was drawn since the last is this one's.
        void Done(PlacedMark mark)
        {
            marks.Add((mark, lines));
            lines = [];
        }

        Source(ends.SourceMm, ends.LaunchDirection);
        Done(new PlacedMark(PlaceKind.Source, ends.SourceIon, ends.SourceMm, ends.LaunchDirection, null));

        foreach (var source in ends.FurtherSources)
        {
            Source(source.PointMm, source.Direction);
            Done(new PlacedMark(PlaceKind.Source, source.Ion, source.PointMm, source.Direction, null));
        }

        void Plane(IReadOnlyList<double> pointMm, IReadOnlyList<double> normal, double? radiusMm, bool through = false)
        {
            var c = (X: pointMm[0], Y: pointMm[1], Z: pointMm[2]);
            var n = (X: normal[0], Y: normal[1], Z: normal[2]);
            var size = Math.Sqrt((n.X * n.X) + (n.Y * n.Y) + (n.Z * n.Z));

            if (size <= 0.0)
            {
                return;
            }

            n = (n.X / size, n.Y / size, n.Z / size);

            var (u, v) = Across(n);

            (double X, double Y, double Z) At(double a, double c2) =>
                (c.X + (a * u.X) + (c2 * v.X), c.Y + (a * u.Y) + (c2 * v.Y), c.Z + (a * u.Z) + (c2 * v.Z));

            if (radiusMm is { } radius)
            {
                var circle = new (double X, double Y, double Z)[RadiusSides + 1];

                for (var k = 0; k <= RadiusSides; k++)
                {
                    // Half turns, whose cosine and sine are exact at a whole turn: the last
                    // point is the first, and not a rounding short of where the line began.
                    var turn = 2.0 * k / RadiusSides;

                    circle[k] = At(radius * double.CosPi(turn), radius * double.SinPi(turn));
                }

                lines.Add(Line(circle));
                return;
            }

            var half = TileSpans * span;

            lines.Add(Line(At(-half, -half), At(half, -half), At(half, half), At(-half, half), At(-half, -half)));

            if (through)
            {
                (double X, double Y, double Z) Ahead(double a, double by) =>
                    (c.X + (by * n.X) + (a * u.X), c.Y + (by * n.Y) + (a * u.Y), c.Z + (by * n.Z) + (a * u.Z));

                lines.Add(Line(c, Ahead(0.0, 2.0 * span)));
                lines.Add(Line(Ahead(0.4 * span, 1.4 * span), Ahead(0.0, 2.0 * span), Ahead(-0.4 * span, 1.4 * span)));
                return;
            }

            lines.Add(Line(At(-half, 0.0), At(half, 0.0)));
            lines.Add(Line(At(0.0, -half), At(0.0, half)));
        }

        Plane(ends.DetectorMm, ends.DetectorNormal, ends.DetectorRadiusMm);
        Done(new PlacedMark(PlaceKind.Detector, null, ends.DetectorMm, ends.DetectorNormal, ends.DetectorRadiusMm));

        foreach (var plane in ends.FurtherPlanes)
        {
            Plane(plane.PointMm, plane.Normal, plane.RadiusMm);
            Done(new PlacedMark(PlaceKind.Detector, plane.Name, plane.PointMm, plane.Normal, plane.RadiusMm));
        }

        foreach (var plane in ends.RecordingPlanes)
        {
            Plane(plane.PointMm, plane.Normal, radiusMm: null, through: true);
            Done(new PlacedMark(PlaceKind.Plane, plane.Name, plane.PointMm, plane.Normal, null));
        }

        foreach (var magnet in ends.Magnets)
        {
            var (low, high) = (magnet.LowMm, magnet.HighMm);

            // Round the two ends across x, and the four edges that join them.
            foreach (var x in new[] { low[0], high[0] })
            {
                lines.Add(Line((x, low[1], low[2]), (x, high[1], low[2]), (x, high[1], high[2]), (x, low[1], high[2]), (x, low[1], low[2])));
            }

            foreach (var (y, z) in new[] { (low[1], low[2]), (high[1], low[2]), (high[1], high[2]), (low[1], high[2]) })
            {
                lines.Add(Line((low[0], y, z), (high[0], y, z)));
            }

            double[] middle = [.. low.Zip(high, (a, b) => 0.5 * (a + b))];

            if (magnet.Direction is { } way)
            {
                Arrow((middle[0], middle[1], middle[2]), (way[0], way[1], way[2]));
            }

            Done(new PlacedMark(PlaceKind.Magnet, magnet.Name, middle, magnet.Direction ?? [0.0, 0.0, 0.0], null) { Magnet = magnet });
        }

        return marks;
    }

    /// <summary>The color of the mark where a flight the detector counted ended.</summary>
    public static readonly (double R, double G, double B) Arrived = (0.10, 0.52, 0.22);

    /// <summary>The color of the mark where a flight ended on something that does not count it.</summary>
    /// <remarks>
    /// Darker than the green: a red as light as it is the same color to a reader who does not tell red from
    /// green, about one man in twelve, and whole flights are drawn in these.
    /// </remarks>
    public static readonly (double R, double G, double B) Lost = (0.60, 0.04, 0.07);

    /// <summary>The color of the mark where the integrator stopped a flight first.</summary>
    public static readonly (double R, double G, double B) Unfinished = (0.84, 0.62, 0.02);

    /// <summary>A stop mark's arm, in pixels, for a picture of this size.</summary>
    /// <param name="widthPx">The picture's width, in pixels.</param>
    /// <param name="heightPx">The picture's height, in pixels.</param>
    /// <returns>Six tenths of a percent of the smaller side, and never under four pixels.</returns>
    /// <remarks>
    /// One rule for the window and the still, as the ruler's text height is, so a still of a
    /// window-sized picture carries the marks the window does.
    /// </remarks>
    public static double StopArmPxFor(double widthPx, double heightPx) =>
        Math.Max(4.0, Math.Round(0.006 * Math.Min(widthPx, heightPx)));

    /// <summary>The width of a stop mark's lines, in pixels: two, so one row or column of pixels is always wholly the mark's color.</summary>
    public const double StopLineWidthPx = 2.0;

    /// <summary>Where each drawn flight stopped, as a small cross on the screen colored by how it ended.</summary>
    /// <param name="outcome">What the command layer produced.</param>
    /// <param name="matrix">Column-major 4x4 from millimeters to clip space, as the picture is drawn with.</param>
    /// <param name="widthPx">The picture's width, in pixels.</param>
    /// <param name="heightPx">The picture's height, in pixels.</param>
    /// <returns>
    /// Two strokes for each path whose last point lands within an arm of the picture, crossing at
    /// that point on the screen.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The matrix is not 4x4.</exception>
    /// <remarks>
    /// <para>
    /// A count reading "12 arrived" is true and does not answer what a viewer is asking,
    /// which is whether <em>that</em> path reached <em>that</em> plane. Green is counted by
    /// the detector, red ended on something that does not count it, and amber is a flight
    /// the integrator stopped first (<see cref="PathEnd"/>).
    /// </para>
    /// <para>
    /// <b>A size on the screen, not in the model.</b> The marks were three arms along the model's
    /// axes, each a fraction of the whole instrument's extent. On a device 190 mm long that is a
    /// cross 4 mm across, as wide as its whole bore, and twelve of them at the detector buried the
    /// last few millimeters of every flight - and zooming in made them larger with the picture.
    /// Drawn over the finished picture at a few pixels, with the ruler, they mark the end of a
    /// flight at every size and every zoom and cover nothing but that end. Over the picture means
    /// a flight that ended behind metal is still marked, which is what a reader looking for where
    /// the ions went wants.
    /// </para>
    /// <para>
    /// <b>A cross with no part on the picture is not handed out.</b> Zoomed in, most flights end
    /// off the screen, and a window draws an overlay wherever it is told: a cross out there would
    /// be drawn over the panels beside the picture. One that reaches into the picture is kept
    /// whole, and its drawer clips the rest.
    /// </para>
    /// </remarks>
    /// <param name="atUs">An instant to draw the marks for, in microseconds: those of the flights that have stopped by then. Null for all of them.</param>
    public static IReadOnlyList<StopCross> StopCrosses(
        ViewportOutcome outcome, IReadOnlyList<double> matrix, double widthPx, double heightPx, double? atUs = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(matrix);

        if (matrix.Count != 16)
        {
            throw new ArgumentException("a projection is a 4x4 matrix", nameof(matrix));
        }

        if (outcome.Ends is null || !(widthPx > 0.0) || !(heightPx > 0.0))
        {
            return [];
        }

        var arm = StopArmPxFor(widthPx, heightPx);
        var crosses = new List<StopCross>(2 * outcome.Trajectories.Count);

        foreach (var path in outcome.Trajectories)
        {
            if (path.PointsMm.Count == 0 || path.PointsMm[^1].Count < 3
                || (atUs is { } us && !FlightPlayback.Stopped(path, us)))
            {
                continue;
            }

            var (r, g, b) = FlightColors.OfEnd(path.End);

            var (x, y, z) = (path.PointsMm[^1][0], path.PointsMm[^1][1], path.PointsMm[^1][2]);

            var (px, py) = OnScreen(matrix, x, y, z, widthPx, heightPx);

            if (!double.IsFinite(px) || !double.IsFinite(py)
                || px + arm < 0.0 || px - arm > widthPx || py + arm < 0.0 || py - arm > heightPx)
            {
                continue;
            }

            crosses.Add(new StopCross([px - arm, py, px + arm, py], r, g, b));
            crosses.Add(new StopCross([px, py - arm, px, py + arm], r, g, b));
        }

        return crosses;
    }

    /// <summary>Where a place of the model is on a picture, in pixels from its top left corner.</summary>
    /// <remarks>
    /// Orthographic, so clip space is the matrix applied with w = 1; clip y runs up where a
    /// picture's rows run down.
    /// </remarks>
    internal static (double X, double Y) OnScreen(
        IReadOnlyList<double> matrix, double x, double y, double z, double widthPx, double heightPx)
    {
        var clipX = (matrix[0] * x) + (matrix[4] * y) + (matrix[8] * z) + matrix[12];
        var clipY = (matrix[1] * x) + (matrix[5] * y) + (matrix[9] * z) + matrix[13];

        return ((clipX + 1.0) * widthPx / 2.0, (1.0 - clipY) * heightPx / 2.0);
    }

    /// <summary>The color of a source's or a plane's mark where metal is in front of it: lighter than any flight, since it is not one.</summary>
    public static readonly (double R, double G, double B) MarkBehindMetal = (0.93, 0.95, 0.97);

    /// <summary>How opaque the lines of the flights are while their ions are played along them.</summary>
    public const double PlayedPathOpacity = 0.35;

    /// <summary>A composed picture as it is drawn while its ions move: the flights' lines faint, so the ions show on them.</summary>
    /// <param name="layers">The picture, from <see cref="Compose"/>.</param>
    /// <returns>The same layers, in the order they are then drawn.</returns>
    public static IReadOnlyList<PictureLayer> WhilePlayed(IReadOnlyList<PictureLayer> layers) =>
        InDrawOrder(layers.Select(l => l.Name == "paths" ? l with { Alpha = PlayedPathOpacity } : l));

    /// <summary>Two unit vectors across a unit vector, the three at right angles.</summary>
    /// <remarks>
    /// The first is taken across the coordinate axis the vector lies least along, so a plane
    /// facing down an axis gets a square with its sides along the other two.
    /// </remarks>
    internal static ((double X, double Y, double Z) U, (double X, double Y, double Z) V) Across((double X, double Y, double Z) n)
    {
        var (ax, ay, az) = (Math.Abs(n.X), Math.Abs(n.Y), Math.Abs(n.Z));
        var axis = ax <= ay && ax <= az ? (X: 1.0, Y: 0.0, Z: 0.0)
            : ay <= az ? (X: 0.0, Y: 1.0, Z: 0.0)
            : (X: 0.0, Y: 0.0, Z: 1.0);

        // u = axis less its part along n, so u lies along that axis as nearly as it can.
        var along = (axis.X * n.X) + (axis.Y * n.Y) + (axis.Z * n.Z);
        var u = (X: axis.X - (along * n.X), Y: axis.Y - (along * n.Y), Z: axis.Z - (along * n.Z));
        var size = Math.Sqrt((u.X * u.X) + (u.Y * u.Y) + (u.Z * u.Z));

        u = (u.X / size, u.Y / size, u.Z / size);

        var v = (X: (n.Y * u.Z) - (n.Z * u.Y), Y: (n.Z * u.X) - (n.X * u.Z), Z: (n.X * u.Y) - (n.Y * u.X));

        return (u, v);
    }

    private static List<PictureLine> Paths(ViewportOutcome outcome, FlightColoring coloredBy = FlightColoring.Energy)
    {
        var colors = FlightColors.Of(outcome, coloredBy);
        var (low, high) = EnergyEnds(outcome);

        // A degenerate range gives a half, not a division: a monoenergetic beam in a
        // field-free drift is the simplest model anyone writes, and dividing by a zero width
        // paints the bundle NaN.
        var width = high - low;

        var lines = new List<PictureLine>();

        for (var k = 0; k < outcome.Trajectories.Count; k++)
        {
            var path = outcome.Trajectories[k];

            if (path.PointsMm.Count < 2)
            {
                continue;
            }

            var mean = path.MeanEnergyEv ?? (path.EnergyEv.Count > 0 ? path.EnergyEv.Average() : low);
            var fraction = width > 0.0 ? Math.Clamp((mean - low) / width, 0.0, 1.0) : 0.5;
            var (r, g, b) = colors is null ? ColorRamp.At(fraction) : colors[k];

            var flat = new double[3 * path.PointsMm.Count];

            for (var p = 0; p < path.PointsMm.Count; p++)
            {
                flat[3 * p] = path.PointsMm[p][0];
                flat[(3 * p) + 1] = path.PointsMm[p][1];
                flat[(3 * p) + 2] = path.PointsMm[p][2];
            }

            lines.Add(new PictureLine(flat, r, g, b));
        }

        return lines;
    }

    /// <summary>How much of a conductor's own color the edge of its open end is drawn in.</summary>
    /// <remarks>
    /// <para>
    /// <b>Darker than any face square to an axis, and still the conductor's hue.</b> Under
    /// <see cref="Light"/> a face whose normal lies along x, y or z is drawn at 0.48, 0.66 or
    /// 0.83 of its color, and a line at 0.83 of its own (<see cref="LineBrightness"/>). At
    /// 0.45 a rim is drawn at 0.375 of the conductor's color: under the darkest of those
    /// faces, so the edge of a plate's open end shows against the walls on both sides of it,
    /// and well above black, so ground's gray, a positive plate's red and a negative one's
    /// blue are still three colors.
    /// </para>
    /// <para>
    /// A first version used 0.6, which draws the rim at 0.50 - within a few levels of the
    /// 0.48 a wall facing along x is drawn at, so a side plate's rim could not be told from
    /// the plate.
    /// </para>
    /// </remarks>
    public const double RimShade = 0.45;

    /// <summary>
    /// The edge of every open end a conductor is drawn with, as lines: a cross-section's
    /// outline at both ends of its drawn depth.
    /// </summary>
    /// <param name="outcome">What the command layer produced.</param>
    /// <param name="hidden">Names of electrodes left out, or null for none.</param>
    /// <param name="selected">
    /// The electrode clicked, or null: the others' outlines are faded as their faces are
    /// (<see cref="Faded"/>), since seen along a cross-section's length the outlines are all of them
    /// there is.
    /// </param>
    /// <returns>
    /// One line for each rim of each drawn conductor (<see cref="ConductorSurface.RimsMm"/>);
    /// none for a picture of closed surfaces.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>A prism with no ends has no area seen along its axis.</b> A cross-section's
    /// conductors are extruded along z and left uncapped, so the side view - straight along z,
    /// the section the model is written in - drew the flights, the field and no metal at all.
    /// The outline at each end is drawn as a line, so the electrodes are there as their
    /// outlines, and from any other direction an open end reads as open, with an edge.
    /// <b>Not a cap</b>: the model has no end to draw, and where the prism stops is a drawing
    /// convention the picture already says is one (<c>render.extruded-depth</c>).
    /// </para>
    /// <para>
    /// <b>In the conductor's own color, darkened by <see cref="RimShade"/>, and not in the
    /// ink the marks are drawn in.</b> End-on the rim is all that is drawn of an electrode, so
    /// it has to say which electrode it is: a trap's plates at two potentials are two colors
    /// there, as they are from any other side. The source's cross and a detector's tile are
    /// ink, and a plate's outline in ink beside a tile in ink would be two rectangles with
    /// nothing to tell them apart. The fraction on the ramp is the one the conductor's faces
    /// are painted with, so an edge cannot disagree with the face it ends.
    /// </para>
    /// <para>
    /// <b>Drawn before the conductors, into depth, with no bias.</b> A rim lies on the edge
    /// of its own wall, and the depth test is strict: drawn first, the line keeps every sample
    /// where the wall is no nearer than it, which at the end facing the camera is every sample
    /// of it, and loses the far end's to whatever wall stands in front. A depth bias would do
    /// as much for a still and nothing for the window, which does not read one.
    /// </para>
    /// <para>
    /// Opaque whatever the conductors' opacity: seen through, the metal is a veil and its
    /// edges are what is left to read its shape by.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<PictureLine> Rims(
        ViewportOutcome outcome, IReadOnlySet<string>? hidden = null, ElectrodeHolding? selected = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var drawn = Drawn(outcome);
        var span = Shading.Span(drawn);
        var knee = outcome.PotentialKneeVolts;
        var lines = new List<PictureLine>();

        foreach (var conductor in Shown(outcome, hidden))
        {
            if (conductor.RimsMm.Count == 0)
            {
                continue;
            }

            var (r, g, b) = Unselected(ColorRamp.Diverging(Shading.Fraction(conductor, span, knee)), conductor, selected);

            foreach (var rim in conductor.RimsMm)
            {
                // Two points make a segment; fewer is nothing to draw.
                if (rim.Count >= 6)
                {
                    lines.Add(new PictureLine(rim, RimShade * r, RimShade * g, RimShade * b));
                }
            }
        }

        return lines;
    }

    /// <summary>The conductors that have anything to draw: what both the paint and the legend span.</summary>
    private static IReadOnlyList<ConductorSurface> Drawn(ViewportOutcome outcome) =>
        ViewportOutcome.DrawnConductors(outcome.Conductors);

    /// <summary>The conductors a picture draws, in the order of its meshes.</summary>
    /// <param name="outcome">What the command layer measured.</param>
    /// <param name="hidden">Names of electrodes left out, or null for none.</param>
    /// <returns>One surface for each mesh of the conductors layer, at the same place in the list.</returns>
    public static IReadOnlyList<ConductorSurface> Shown(ViewportOutcome outcome, IReadOnlySet<string>? hidden)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var drawn = Drawn(outcome);

        return hidden is null || hidden.Count == 0 ? drawn : [.. drawn.Where(c => !hidden.Contains(c.Name))];
    }

    /// <summary>How far toward the background the electrodes not selected are drawn, from zero to one.</summary>
    /// <remarks>
    /// <para>
    /// <b>The others fade, and the one clicked keeps its color.</b> An electrode's color stands for
    /// its potential, so tinting the selected one to mark it would draw a voltage it does not hold,
    /// beside a legend that says what the colors mean. Fading the rest toward the white they are
    /// drawn on says "not this one" without saying anything about volts.
    /// </para>
    /// <para>
    /// Most of the way, because the light takes half of a face's color however it is drawn: in the
    /// window at two thirds, the trap's gray plates went from 67 to 105 of 255 and the plate clicked
    /// could not be told from the rest. At 0.85 a faded electrode is still there to see the selected
    /// one against, and is plainly not the one that was clicked.
    /// </para>
    /// </remarks>
    public const double Faded = 0.85;

    /// <summary>A conductor's color, faded toward the background where another electrode is selected.</summary>
    /// <remarks>
    /// One rule for its faces and its outlines: a cross-section seen along its length is drawn as
    /// outlines alone, and there the outlines are all the fading has to work on.
    /// </remarks>
    private static (double R, double G, double B) Unselected(
        (double R, double G, double B) color, ConductorSurface conductor, ElectrodeHolding? selected)
    {
        if (selected is null || IsSelected(conductor, selected))
        {
            return color;
        }

        var (gr, gg, gb) = ColorRamp.Ground;

        return (color.R + (Faded * (gr - color.R)), color.G + (Faded * (gg - color.G)), color.B + (Faded * (gb - color.B)));
    }

    /// <summary>The color of the box round the electrode clicked.</summary>
    /// <remarks>
    /// <b>A color nothing else in the picture is drawn in.</b> The box lies on the edges of the
    /// electrode it marks, and in the picture's ink it could not be told from the darkened rims along
    /// the same edges. Magenta is on neither ramp - the diverging one runs blue to white to red, and
    /// viridis purple to yellow through blue and green - and is none of the three stop marks.
    /// </remarks>
    public static readonly (double R, double G, double B) Highlight = (0.85, 0.0, 0.80);

    /// <summary>Whether a conductor is part of the electrode selected.</summary>
    /// <param name="conductor">The surface.</param>
    /// <param name="selected">The electrode, or null for none.</param>
    /// <returns>True where it is; false where nothing is selected.</returns>
    /// <remarks>
    /// By element and name together: a name need be unique only within one solve, and two elements
    /// may each have a <c>plate</c>. A board's pieces and a mirror image are one electrode and are
    /// all selected.
    /// </remarks>
    public static bool IsSelected(ConductorSurface conductor, ElectrodeHolding? selected)
    {
        ArgumentNullException.ThrowIfNull(conductor);

        return selected is not null
            && conductor.Holding is { } holding
            && holding.Element == selected.Element
            && string.Equals(holding.Name, selected.Name, StringComparison.Ordinal);
    }

    /// <summary>A box round each part of the selected electrode, in <see cref="Highlight"/>.</summary>
    /// <param name="outcome">What the command layer measured.</param>
    /// <param name="hidden">Names of electrodes left out, or null for none.</param>
    /// <param name="selected">The electrode clicked, or null.</param>
    /// <returns>
    /// The twelve edges of each box, as four lines a box; none where nothing is selected or the
    /// selected electrode is not drawn.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>A box as well as the fading</b>, because an electrode drawn inside others - a rod behind
    /// a housing, a ring of a stack seen end on - can be clicked through a cut and then not be found
    /// again once the cursor moves. The box is drawn with depth, before the metal and before the
    /// rims, and stood off the metal by <see cref="BoxStandoff"/> so it is not drawn on the
    /// electrode's own edges.
    /// </para>
    /// <para>
    /// <b>One box for each part that touches no other</b>: a printed board's pieces lie end to end
    /// and are one box, and a mirror image across the instrument is a second box rather than one
    /// spanning everything between the two.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<PictureLine> Selection(
        ViewportOutcome outcome, IReadOnlySet<string>? hidden, ElectrodeHolding? selected)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (selected is null)
        {
            return [];
        }

        var boxes = new List<(double[] Low, double[] High)>();

        foreach (var conductor in Shown(outcome, hidden))
        {
            if (!IsSelected(conductor, selected) || conductor.VerticesMm.Count < 3)
            {
                continue;
            }

            double[] low = [double.MaxValue, double.MaxValue, double.MaxValue];
            double[] high = [double.MinValue, double.MinValue, double.MinValue];

            for (var i = 0; i + 2 < conductor.VerticesMm.Count; i += 3)
            {
                for (var axis = 0; axis < 3; axis++)
                {
                    low[axis] = Math.Min(low[axis], conductor.VerticesMm[i + axis]);
                    high[axis] = Math.Max(high[axis], conductor.VerticesMm[i + axis]);
                }
            }

            boxes.Add((low, high));
        }

        // Parts whose boxes meet are one part: merged until no two meet.
        for (var merged = true; merged;)
        {
            merged = false;

            for (var a = 0; a < boxes.Count && !merged; a++)
            {
                for (var b = a + 1; b < boxes.Count && !merged; b++)
                {
                    if (Meet(boxes[a], boxes[b]))
                    {
                        boxes[a] = (
                            [.. Enumerable.Range(0, 3).Select(i => Math.Min(boxes[a].Low[i], boxes[b].Low[i]))],
                            [.. Enumerable.Range(0, 3).Select(i => Math.Max(boxes[a].High[i], boxes[b].High[i]))]);
                        boxes.RemoveAt(b);
                        merged = true;
                    }
                }
            }
        }

        return [.. boxes.SelectMany(box => Edges(box.Low, box.High, null))];
    }

    /// <summary>The same boxes as the picture has them: round an electrode that is turned, turned with it.</summary>
    /// <param name="outcome">What the command layer measured.</param>
    /// <param name="hidden">Names of electrodes left out, or null for none.</param>
    /// <param name="selected">The electrode clicked, or null.</param>
    /// <returns>Four lines a box.</returns>
    /// <remarks>
    /// An upright box round a plate at 40 degrees touches it at four edges and is mostly empty. <see cref="Selection"/> stays upright, for what works from the
    /// place an electrode takes up along the axes.
    /// </remarks>
    public static IReadOnlyList<PictureLine> Marked(
        ViewportOutcome outcome, IReadOnlySet<string>? hidden, ElectrodeHolding? selected)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var turned = selected is null ? [] : Shown(outcome, hidden)
            .Where(c => IsSelected(c, selected) && c.VerticesMm.Count >= 3)
            .Select(c => (Surface: c, Turn: c.Solid?.TurnedBy(aboutMiddle: true)))
            .ToList();

        if (turned.Count == 0 || turned.Any(c => c.Turn is null))
        {
            return Selection(outcome, hidden, selected);
        }

        return
        [
            .. turned.SelectMany(c =>
            {
                var (minX, minY, minZ, maxX, maxY, maxZ) = c.Surface.Solid!.Unturned(aboutMiddle: true).Bounds;

                return Edges([1e3 * minX, 1e3 * minY, 1e3 * minZ], [1e3 * maxX, 1e3 * maxY, 1e3 * maxZ], p =>
                {
                    var (x, y, z) = c.Turn!.Value.Apply(1e-3 * p.X, 1e-3 * p.Y, 1e-3 * p.Z);

                    // An image is the electrode seen across its mirror.
                    return (c.Surface.MirrorMm is { } mirror ? (2.0 * mirror) - (1e3 * x) : 1e3 * x, 1e3 * y, 1e3 * z);
                });
            }),
        ];
    }

    // The twelve edges of a box stood off its metal, as four lines, and where each corner of it is drawn if that is not where it is.
    private static List<PictureLine> Edges(
        double[] tight, double[] wide, Func<(double X, double Y, double Z), (double X, double Y, double Z)>? placed)
    {
        var (r, g, b2) = Highlight;
        var lines = new List<PictureLine>(4);

        // Stood off the metal by a share of the box's longest side, so its edges are in free
        // space and not on the electrode's own edges, where which of the two is drawn depends
        // on the last bit of each one's depth. A plate of a cross-section is as deep as the picture,
        // which has nothing to do with the plate, so no further than a share of the next longest.
        var standoff = StandoffOf([.. Enumerable.Range(0, 3).Select(i => wide[i] - tight[i])]);
        double[] low = [tight[0] - standoff, tight[1] - standoff, tight[2] - standoff];
        double[] high = [wide[0] + standoff, wide[1] + standoff, wide[2] + standoff];

        // A box with no thickness along an axis - a sheet - is still drawn, as its outline.
        double X(int i) => i == 0 ? low[0] : high[0];
        double Y(int i) => i == 0 ? low[1] : high[1];
        double Z(int i) => i == 0 ? low[2] : high[2];

        // The bottom and top rings, and two of the uprights as part of a third line; the other two uprights.
        lines.Add(new PictureLine(
            [X(0), Y(0), Z(0), X(1), Y(0), Z(0), X(1), Y(1), Z(0), X(0), Y(1), Z(0), X(0), Y(0), Z(0),
             X(0), Y(0), Z(1), X(1), Y(0), Z(1), X(1), Y(1), Z(1), X(0), Y(1), Z(1), X(0), Y(0), Z(1)],
            r, g, b2));
        lines.Add(new PictureLine([X(1), Y(0), Z(0), X(1), Y(0), Z(1)], r, g, b2));
        lines.Add(new PictureLine([X(1), Y(1), Z(0), X(1), Y(1), Z(1)], r, g, b2));
        lines.Add(new PictureLine([X(0), Y(1), Z(0), X(0), Y(1), Z(1)], r, g, b2));

        return placed is null ? lines
            : [.. lines.Select(line => line with
            {
                PointsMm = [.. line.PointsMm.Chunk(3).SelectMany(p => placed((p[0], p[1], p[2])) is var (x, y, z) ? new[] { x, y, z } : p)],
            })];
    }

    /// <summary>How far the box stands off the electrode it marks, as a share of the box's longest side.</summary>
    /// <remarks>
    /// <b>Off the metal, because on it the box was drawn dashed.</b> Drawn on the electrode's own
    /// edges, a line and the faces meeting there have the same depth to a rounding, and which is
    /// drawn changes from pixel to pixel: in the window the box came out as a dashed line along a
    /// plate. Three percent is clear of that at any size and still reads as the electrode's own box.
    /// </remarks>
    public const double BoxStandoff = 0.03;

    /// <summary>The most the box stands off, as a share of the box's second longest side: what keeps the box of a long rod close to the rod.</summary>
    public const double BoxStandoffAcross = 0.1;

    private static double Standoff(double[] sides, double ofLongest, double ofNext)
    {
        double[] sorted = [.. sides.Order()];

        return sorted[1] > 0.0 ? Math.Min(ofLongest * sorted[2], ofNext * sorted[1]) : ofLongest * sorted[2];
    }

    /// <summary>How far a drawn box stands off its metal.</summary>
    /// <param name="sides">The metal's three sides.</param>
    internal static double StandoffOf(double[] sides) => Standoff(sides, BoxStandoff, BoxStandoffAcross);

    /// <summary>How far a drawn box stands off its metal, worked out from the drawn box's own sides.</summary>
    /// <param name="outerSides">The box's three sides, each the metal's and the standoff twice over.</param>
    internal static double StandoffWithin(double[] outerSides) =>
        Standoff(outerSides, BoxStandoff / (1.0 + (2.0 * BoxStandoff)), BoxStandoffAcross / (1.0 + (2.0 * BoxStandoffAcross)));

    /// <summary>Whether two boxes meet, allowing a millionth of the larger one's size for rounding.</summary>
    private static bool Meet((double[] Low, double[] High) a, (double[] Low, double[] High) b)
    {
        var size = 0.0;

        for (var i = 0; i < 3; i++)
        {
            size = Math.Max(size, Math.Max(a.High[i] - a.Low[i], b.High[i] - b.Low[i]));
        }

        var slack = 1e-6 * size;

        for (var i = 0; i < 3; i++)
        {
            if (a.Low[i] > b.High[i] + slack || b.Low[i] > a.High[i] + slack)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>One entry of the key to the marks where flights stopped.</summary>
    /// <param name="Label">What the color means, in a word or two.</param>
    /// <param name="R">Red, zero to one.</param>
    /// <param name="G">Green, zero to one.</param>
    /// <param name="B">Blue, zero to one.</param>
    /// <param name="Count">How many drawn flights ended that way.</param>
    public sealed record StopKeyEntry(string Label, double R, double G, double B, int Count);

    /// <summary>What the colors of the marks where flights stopped mean, for those the picture has.</summary>
    /// <param name="outcome">What is on screen, or null when nothing is.</param>
    /// <returns>
    /// Arrived, lost, still flying when the time ran out, and given up on by the calculation, in that order, each only where a drawn
    /// flight ended that way; empty where no flight is drawn.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The last two are one color and two entries: ions still flying are what a trap that works has at the end, and a flight given up on says
    /// nothing of the ion.
    /// </para>
    /// <para>
    /// <b>The colors of the stop marks are three categories, and a category with no key is a
    /// guess.</b> Green, red and amber read as good, bad and a warning to most people and to nobody
    /// as "the integrator stopped first". The legend's other rows are ramps standing for numbers; this
    /// one is the meaning of each mark's color, with how many flights it is on.
    /// </para>
    /// <para>
    /// Counted over the flights drawn, which is what the marks are on, and decided here from the same
    /// <see cref="PathEnd"/> the marks are colored by, so the key and the marks cannot disagree.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<StopKeyEntry> StopKey(ViewportOutcome? outcome) =>
        outcome?.Ends is null ? [] : EndKey(outcome.Trajectories);

    /// <summary>What the colors of the ways flights ended mean, for those a bundle has.</summary>
    internal static IReadOnlyList<StopKeyEntry> EndKey(IReadOnlyList<TrajectoryPath> bundle)
    {
        var counts = new int[4];

        foreach (var path in bundle)
        {
            if (path.PointsMm.Count == 0 || path.PointsMm[^1].Count < 3)
            {
                continue;
            }

            counts[path.End switch { PathEnd.Arrived => 0, PathEnd.Lost => 1, _ => path.GaveUp ? 3 : 2 }]++;
        }

        var key = new List<StopKeyEntry>(4);

        void Add(int i, string label, (double R, double G, double B) color)
        {
            if (counts[i] > 0)
            {
                key.Add(new StopKeyEntry(label, color.R, color.G, color.B, counts[i]));
            }
        }

        Add(0, "arrived", Arrived);
        Add(1, "lost", Lost);
        Add(2, "still flying", Unfinished);
        Add(3, "given up on", Unfinished);

        return key;
    }

    private static List<PictureMesh> Conductors(
        ViewportOutcome outcome, IReadOnlySet<string>? hidden, ViewportCut? cut, ElectrodeHolding? selected)
    {
        var drawn = Drawn(outcome);
        var span = Shading.Span(drawn);
        var knee = outcome.PotentialKneeVolts;
        var meshes = new List<PictureMesh>();

        // The span over every conductor and the meshes over those shown, so hiding the one at
        // the highest potential does not repaint the rest.
        foreach (var conductor in Shown(outcome, hidden))
        {
            var (r, g, b) = Unselected(ColorRamp.Diverging(Shading.Fraction(conductor, span, knee)), conductor, selected);

            var mesh = new PictureMesh(conductor.VerticesMm, conductor.Normals, conductor.Triangles, r, g, b);

            meshes.Add(cut is null ? mesh : CuttingPlane.Clip(cut, mesh));
        }

        return meshes;
    }

    private static List<PictureMesh> Density(ViewportOutcome outcome)
    {
        // Anchored on the decade rather than on this frame's own peak. A diffusing packet's
        // peak falls as it spreads, so levels taken per frame would fall with it and a film
        // of a packet spreading would show a packet doing nothing.
        var deepest = outcome.Density.Count == 0 ? 1 : outcome.Density.Max(d => d.DecadesBelowPeak);
        var meshes = new List<PictureMesh>();

        foreach (var shell in outcome.Density)
        {
            if (shell.Triangles.Count == 0)
            {
                continue;
            }

            var fraction = deepest > 0
                ? 1.0 - (Math.Clamp(shell.DecadesBelowPeak, 0, deepest) / (double)deepest)
                : 1.0;

            var (r, g, b) = ColorRamp.At(fraction);

            meshes.Add(new PictureMesh(shell.VerticesMm, shell.Normals, shell.Triangles, r, g, b));
        }

        return meshes;
    }
}

/// <summary>One stroke of a stop mark, in the picture's pixels.</summary>
/// <param name="PointsPx">The stroke's two ends, x and y, in pixels from the top left.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
public sealed record StopCross(IReadOnlyList<double> PointsPx, double R, double G, double B);
