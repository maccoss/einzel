using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Fields;
using Einzel.Render;
using Einzel.Transport;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>One ion's path, as something can draw it.</summary>
/// <param name="PointsMm">The path, in millimeters, in order.</param>
/// <param name="EnergyEv">Kinetic energy at each point, in electronvolts.</param>
/// <param name="Fate">How it ended, named as the model author named the surface.</param>
/// <remarks>
/// Energy per point rather than per path, because §16 asks for trajectory bundles
/// colored by energy - and an ion that has crossed a mirror twice has had several
/// energies, so one number per path would be a color for a quantity that varied.
/// </remarks>
public sealed record TrajectoryPath(
    IReadOnlyList<IReadOnlyList<double>> PointsMm,
    IReadOnlyList<double> EnergyEv,
    string Fate)
{
    /// <summary>Which of three ways the flight ended, for the mark drawn where it stopped.</summary>
    /// <remarks>
    /// Decided where <see cref="Fate"/> is, from the flight's own outcome, and not read back
    /// out of the name: a surface may be called anything, "arrived" included.
    /// </remarks>
    public PathEnd End { get; init; } = PathEnd.Unfinished;

    /// <summary>
    /// Whether the calculation gave up on the flight part way, so where the path stops is not
    /// anything the ion did.
    /// </summary>
    /// <remarks>
    /// Apart from <see cref="End"/>, which is unfinished both for this and for an ion whose time ran
    /// out. The second is how a trap that works ends; the first says nothing about the ion.
    /// </remarks>
    public bool GaveUp { get; init; }

    /// <summary>
    /// The flight's kinetic energy averaged over its time, in electronvolts: what a path drawn in
    /// one color is colored by. Null where nothing timed the path.
    /// </summary>
    /// <remarks>
    /// Over time and not over <see cref="EnergyEv"/>, whose points are not evenly spaced: a path
    /// has more of them where it bends, which is where the ion is slow, so their plain average
    /// falls with every turn and two flights of one energy would be drawn in two colors.
    /// </remarks>
    public double? MeanEnergyEv { get; init; }

    /// <summary>
    /// When the ion was at each of <see cref="PointsMm"/>, in microseconds on the instrument's clock;
    /// empty where nothing timed the path.
    /// </summary>
    /// <remarks>The instrument's clock and not the ion's: an ion born late sets out late, and the rest are already on their way.</remarks>
    public IReadOnlyList<double> TimesUs { get; init; } = [];

    /// <summary>The ion's mass-to-charge ratio, in daltons per elementary charge; null for a path made by hand.</summary>
    public double? MassToChargeDa { get; init; }

    /// <summary>What the model calls the ion; null where it declares one ion, which has no name.</summary>
    public string? Species { get; init; }

    /// <summary>What it ended on, where that has a name: an electrode, or a detector's further plane; null for the detector's own plane.</summary>
    public string? Surface { get; init; }

    /// <summary>Which of its kind it is, counted from one in the order the run flies them; zero for a path made by hand.</summary>
    public int Member { get; init; }

    /// <summary>How a lost ion ended, as the end of a sentence about it: "ended on rodXPlus", "missed the detector", "left the instrument".</summary>
    public string Ended => Fate.StartsWith("missed", StringComparison.Ordinal) || (Surface is null && Fate == DetectorTally.LeftChannel) ? Fate : "ended on " + Fate;
}

/// <summary>How a drawn flight ended, as a picture tells them apart.</summary>
/// <remarks>
/// <b>Three, and the third is not tidiness.</b> A flight that ran out of time or steps is
/// neither caught nor lost, and folding it into either is how "the run stopped early"
/// comes to look like "the ion was confined" - a conflation this project has already had
/// to take out of its exit codes and its mode comparison.
/// </remarks>
public enum PathEnd
{
    /// <summary>Counted by the detector: a plane within its radius, or a collecting electrode.</summary>
    Arrived,

    /// <summary>Ended on something that does not count it: an electrode, or a plane outside its radius.</summary>
    Lost,

    /// <summary>The integrator stopped first: the time limit, the step limit, an underflow.</summary>
    Unfinished,
}

/// <summary>One conductor, as a surface something can draw.</summary>
/// <param name="Name">The name the model author gave it.</param>
/// <param name="PotentialVolts">What it holds, in volts. The DC part where it is driven.</param>
/// <param name="DriveAmplitudeVolts">Its drive amplitude, or zero where it is static.</param>
/// <param name="VerticesMm">Positions, as consecutive x, y, z triples in millimeters.</param>
/// <param name="Normals">Outward unit normals, one triple per vertex.</param>
/// <param name="Triangles">Vertex indices, three per triangle.</param>
/// <remarks>
/// <b>The DC potential and the drive amplitude both, because reading only the first is a
/// mistake this project has made five times.</b> A quadrupole's rods hold zero volts of DC
/// and all of their potential as drive; an electrode colored by its DC alone would paint
/// a mass filter as a grounded box.
/// </remarks>
public sealed record ConductorSurface(
    string Name,
    double PotentialVolts,
    double DriveAmplitudeVolts,
    IReadOnlyList<double> VerticesMm,
    IReadOnlyList<double> Normals,
    IReadOnlyList<int> Triangles)
{
    /// <summary>
    /// The edges of the surface's open ends, each as consecutive x, y, z triples in
    /// millimeters; empty where the surface has no open end.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A cross-section's conductor is drawn as a prism with no ends</b>, because the solve
    /// says the geometry repeats along z and a cap would draw an end the model does not have.
    /// Seen straight along z such a prism has no projected area at all, so the picture showed
    /// no metal; its outline at each end of the drawn depth is what is left to see there.
    /// These are those outlines: the same traced runs the prism was extruded from, at the two
    /// depths it is drawn between, a closed run closed by repeating its first point. A printed
    /// board, which is a sheet, has the two ends of each of its pieces.
    /// </para>
    /// <para>
    /// <b>Lines, and not caps.</b> An edge says where the drawing stops without claiming the
    /// metal does. A solid of revolution and a surface extracted from a volume are closed and
    /// have none.
    /// </para>
    /// <para>
    /// Every point is a vertex of the surface itself, so a camera that frames
    /// <see cref="VerticesMm"/> has framed these.
    /// </para>
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<double>> RimsMm { get; init; } = [];

    /// <summary>The electrode this is a surface of, and everything it holds.</summary>
    /// <remarks>
    /// Null only for a surface made by hand. A board's pieces and a mirror image carry the same
    /// one, since they are one electrode.
    /// </remarks>
    public ElectrodeHolding? Holding { get; init; }

    /// <summary>
    /// The corners of the box round it as the model declares them, in millimeters, as far as the field is solved; null for a printed board.
    /// Two numbers each for a cross-section, the second of them the distance from the axis where <see cref="Ring"/>.
    /// </summary>
    /// <remarks>The vertices are a drawing: the inner side of a round rod lies between two of them.</remarks>
    internal (double[] Low, double[] High)? CornersMm { get; init; }

    /// <summary>Whether it is a cross-section turned about the x axis.</summary>
    internal bool Ring { get; init; }

    /// <summary>How far a place is from the electrode as the model declares it, in millimeters, less than zero inside; null where <see cref="CornersMm"/> is.</summary>
    internal Func<double, double, double, double>? OffMm { get; init; }

    /// <summary>The volume electrode it is a surface of, as declared; null for a cross-section's.</summary>
    internal CompiledElectrode3D? Solid { get; init; }

    /// <summary>For a mirror image, where along x the mirror is, in millimeters: <see cref="Solid"/> is the other side of it.</summary>
    internal double? MirrorMm { get; init; }
}

/// <summary>Where a flight begins and where it is caught.</summary>
/// <param name="SourceMm">The launch point, as x, y, z in millimeters.</param>
/// <param name="LaunchDirection">Unit vector the ion sets off along.</param>
/// <param name="DetectorMm">A point on the detector plane, in millimeters.</param>
/// <param name="DetectorNormal">The plane normal, pointing back into the flight volume.</param>
/// <param name="SpanMm">
/// How large to draw them, in millimeters - a fraction of the instrument, so a marker is
/// visible on a 600 mm analyzer and not overwhelming on a 20 mm lens.
/// </param>
/// <remarks>
/// <para>
/// <b>A drawing of an instrument with no beginning and no end is hard to read</b>, and this
/// analyzer made it obvious: ions launch 10 mm into a 350 mm drift, reverse, and are caught
/// on a plane behind where they started. Nothing in the picture said which end was which,
/// so a viewer had to infer the direction of travel from the trajectory's own shape.
/// </para>
/// <para>
/// <b>A source's mark and an unbounded plane's tile are drawing conventions rather than
/// dimensions</b> (GRD-12). A source is a point and a plane with no declared radius has no
/// edge; the cross drawn for the one and the square drawn for the other have sizes chosen to
/// be visible, and <see cref="SpanMm"/> is that choice made explicit rather than left in the
/// shell where a reader could mistake it for an extent. <b>A declared radius is a dimension
/// and is drawn as one</b>: the circle of a plane that has a radius is that radius.
/// </para>
/// <para>
/// <see cref="ViewportPicture.EndMarks"/> turns these into the lines both the window and a
/// still draw, and the camera's frame is fitted to them with everything else.
/// </para>
/// </remarks>
public sealed record FlightEnds(
    IReadOnlyList<double> SourceMm,
    IReadOnlyList<double> LaunchDirection,
    IReadOnlyList<double> DetectorMm,
    IReadOnlyList<double> DetectorNormal,
    double SpanMm)
{
    /// <summary>The ion that <see cref="SourceMm"/> is the source of, where it has one of its own; null for the model's.</summary>
    public string? SourceIon { get; init; }

    /// <summary>The detector plane's declared radius, in millimeters, or null where it has none.</summary>
    public double? DetectorRadiusMm { get; init; }

    /// <summary>The detector's further planes, in the order declared; empty where it has one plane.</summary>
    public IReadOnlyList<DetectorPlaneMark> FurtherPlanes { get; init; } = [];

    /// <summary>The other places ions start from, where the species of a mixture have sources of their own; empty otherwise.</summary>
    public IReadOnlyList<SourceMark> FurtherSources { get; init; } = [];

    /// <summary>The planes ions are recorded at as they cross, in the order declared; none has a radius.</summary>
    public IReadOnlyList<DetectorPlaneMark> RecordingPlanes { get; init; } = [];

    /// <summary>The magnets that have sides, in the order declared; empty where the model has none.</summary>
    public IReadOnlyList<MagnetMark> Magnets { get; init; } = [];
}

/// <summary>A magnet's box.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Element">Its place among the model's fields, from 0.</param>
/// <param name="LowMm">Its lowest corner, in millimeters.</param>
/// <param name="HighMm">Its highest.</param>
/// <param name="Direction">The way its field points, or null for one of no strength or read from a file, which points many ways.</param>
/// <param name="Tesla">How strong it is, in tesla; the strongest sample of one read from a file.</param>
/// <param name="TurnRadiusMm">The radius the model's ion goes round in at the speed it is launched at, square to the field; null where there is no telling.</param>
public sealed record MagnetMark(
    string Name, int Element, IReadOnlyList<double> LowMm, IReadOnlyList<double> HighMm, IReadOnlyList<double>? Direction, double Tesla, double? TurnRadiusMm)
{
    /// <summary>Whether it is read from a file, which then says how large it is.</summary>
    public bool FromFile { get; init; }
}

/// <summary>One further place ions start from.</summary>
/// <param name="PointMm">Where, in millimeters.</param>
/// <param name="Direction">The way the nominal ion sets off.</param>
public sealed record SourceMark(IReadOnlyList<double> PointMm, IReadOnlyList<double> Direction)
{
    /// <summary>The ion whose own source it is, or null for the model's.</summary>
    public string? Ion { get; init; }
}

/// <summary>One further plane of a detector, as a picture needs it.</summary>
/// <param name="Name">The plane's declared name.</param>
/// <param name="PointMm">A point on it, in millimeters.</param>
/// <param name="Normal">Its unit normal, toward the side ions arrive from.</param>
/// <param name="RadiusMm">Its declared radius about that point, or null where it has none.</param>
public sealed record DetectorPlaneMark(
    string Name, IReadOnlyList<double> PointMm, IReadOnlyList<double> Normal, double? RadiusMm);

/// <summary>One shell of the density, at a stated level.</summary>
/// <param name="DensityPerCubicMeter">The level this surface sits at, in ions per m3.</param>
/// <param name="DecadesBelowPeak">
/// How far below the packet's peak it is, which is the number a reader actually uses.
/// </param>
/// <param name="VerticesMm">Consecutive x, y, z triples, in millimeters.</param>
/// <param name="Normals">One unit normal per vertex, outward.</param>
/// <param name="Triangles">Vertex indices, three per triangle.</param>
/// <remarks>
/// <b>The level is on the record, not implied by the order</b> (GRD-12). A shell drawn
/// without the density it stands for is a shape rather than a measurement, and a reader
/// looking at three nested surfaces has no way to tell a packet spanning one decade from
/// one spanning six.
/// </remarks>
public sealed record DensityShell(
    double DensityPerCubicMeter,
    int DecadesBelowPeak,
    IReadOnlyList<double> VerticesMm,
    IReadOnlyList<double> Normals,
    IReadOnlyList<int> Triangles);

/// <summary>One equipotential, as polylines on the section plane.</summary>
/// <param name="PotentialVolts">The level, in volts.</param>
/// <param name="PathsMm">Each path as consecutive x, y, z triples in millimeters.</param>
public sealed record Equipotential(
    double PotentialVolts,
    IReadOnlyList<IReadOnlyList<double>> PathsMm);

/// <summary>What the interactive viewport draws.</summary>
/// <param name="ModelPath">The model, as an absolute path.</param>
/// <param name="Trajectories">The paths, empty when the mode produces none.</param>
/// <param name="ProducesTrajectories">
/// Whether this model's transport mode produces trajectories at all (RND-8, TRN-2).
/// </param>
/// <param name="LowestEnergyEv">
/// The lowest kinetic energy anywhere in the bundle, or absent when there is no bundle.
/// </param>
/// <param name="HighestEnergyEv">The highest, likewise.</param>
/// <param name="Conductors">The electrodes, as surfaces.</param>
/// <param name="Equipotentials">Level sets of the potential on the section plane.</param>
/// <param name="LowestPotentialVolts">
/// The lowest potential anywhere on the section plane, or absent when there is no field.
/// </param>
/// <param name="HighestPotentialVolts">The highest, likewise.</param>
/// <param name="Density">
/// The density, as nested shells, for a mode that computes one rather than trajectories.
/// </param>
/// <param name="PeakDensityPerCubicMeter">
/// The peak the shells are measured from, or absent where there is no density.
/// </param>
/// <param name="DensityAtUs">
/// The instant the shells are the density at, or absent where there is no density.
/// </param>
/// <param name="Ends">Where the flight begins and where it is caught, or null when
/// the model has no flight to draw ends for.</param>
/// <param name="Warnings">What the viewport must show alongside (GRD-2).</param>
/// <remarks>
/// <para>
/// <b>The energy range is reported once for the whole bundle, and that is the point of
/// its being here at all.</b> §16 asks for trajectory bundles colored by energy, and a
/// color scale taken per path would give every ion the same colors whatever its energy
/// - so two ions a kilovolt apart would look identical and the picture would say they
/// were the same. The scale has to be anchored across everything being drawn.
/// </para>
/// <para>
/// The same failure the animation's contour levels had in the other axis: anchored per
/// frame, a film of a packet spreading showed a packet doing nothing.
/// </para>
/// </remarks>
public sealed record ViewportOutcome(
    string ModelPath,
    IReadOnlyList<TrajectoryPath> Trajectories,
    bool ProducesTrajectories,
    double? LowestEnergyEv,
    double? HighestEnergyEv,
    IReadOnlyList<ConductorSurface> Conductors,
    IReadOnlyList<Equipotential> Equipotentials,
    double? LowestPotentialVolts,
    double? HighestPotentialVolts,
    IReadOnlyList<DensityShell> Density,
    double? PeakDensityPerCubicMeter,
    double? DensityAtUs,
    FlightEnds? Ends,
    IReadOnlyList<ValidityWarning> Warnings)
{
    /// <summary>How many declared electrodes are drawn, which is not how many surfaces.</summary>
    /// <returns>The distinct electrode names among <see cref="Conductors"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>A surface is not an electrode.</b> A printed board arrives as a run of pieces,
    /// each carrying the potential at its own position along the edge, and a reflected
    /// solve arrives twice. Counting surfaces put "200 electrodes" on a mirror pair that
    /// declares three.
    /// </para>
    /// <para>
    /// Here rather than in each window, because two windows counting for themselves is how
    /// they come to say different things about one model.
    /// </para>
    /// </remarks>
    public int ElectrodeCount() =>
        Conductors.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count();

    /// <summary>
    /// Where the potential scale bends from linear to logarithmic, or null where it is linear.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Worked out from the drawn conductors by <see cref="Shading.Knee"/> every time it is
    /// read, never stored, so the contour levels chosen when the outcome was made, the colors
    /// the picture paints them and the electrodes in, and the legend that states the scale all
    /// read one answer from one list. A stored value could be built by one constructor and
    /// left at null by another, and the levels would be spaced on a scale the colors were not.
    /// </para>
    /// </remarks>
    public double? PotentialKneeVolts => Shading.Knee(DrawnConductors(Conductors));

    /// <summary>The field the scene was drawn from, for cutting it open; null for a scene made another way.</summary>
    /// <remarks>
    /// Kept so that moving a cutting plane reads a field already solved. Not part of what a
    /// scene says: a frame of a watched run has none, and nothing writes it out.
    /// </remarks>
    internal FieldProbe? Probe { get; init; }

    /// <summary>The conductors that have anything to draw: what the scale is taken over.</summary>
    /// <param name="conductors">Every conductor surface.</param>
    /// <returns>Those with at least one triangle.</returns>
    public static IReadOnlyList<ConductorSurface> DrawnConductors(IReadOnlyList<ConductorSurface> conductors) =>
        conductors.Where(c => c.Triangles.Count > 0).ToList();
}

/// <summary>
/// The data an interactive viewport draws, for anything that needs it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The third time the window has needed something no command returned.</b> After the
/// model tree needed <c>outline</c>, and for the same reason: UI-1 puts file format
/// knowledge and physics outside the shell, so a viewport cannot fly its own ions any
/// more than a model tree can parse its own document.
/// </para>
/// <para>
/// <b>RND-8 is enforced here rather than trusted to the caller.</b> Above about 1e-2 mbar
/// the model computes a density and no trajectories exist; lines through a funnel then
/// depict something the model never computed. The renderer already asks the mode whether
/// it produces trajectories, and so does this - a viewport that asked the pressure
/// instead would be re-deriving a decision the transport mode already owns.
/// </para>
/// <para>
/// <b>Fly twice, sample for the display.</b> The model's own cadence is chosen for VTU
/// and gives a focusing element three segments; so the flight is scouted once to learn
/// how long it is, then re-flown at a cadence chosen from that. The same pattern the
/// section renderer uses, and for the same reason.
/// </para>
/// </remarks>
public static class ViewportCommand
{
    /// <summary>Reads what a viewport should draw.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="samplesPerPath">How finely to sample each path.</param>
    /// <param name="densityAtSeconds">
    /// The instant to draw a diffusive model's density at, or null to choose one. The
    /// end of a run is the wrong default: a packet whose ions arrived leaves nothing
    /// there, so a viewport anchored to it shows an empty box for every model that works.
    /// </param>
    /// <returns>The paths, or none with a reason.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is blank.</exception>
    /// <exception cref="Core.Errors.EinzelException">The model does not validate.</exception>
    public static ViewportOutcome Execute(
        string modelPath, int samplesPerPath = 256, double? densityAtSeconds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        return ExecuteText(modelPath, File.ReadAllText(Path.GetFullPath(modelPath)), samplesPerPath, densityAtSeconds);
    }

    /// <summary>Reads what a viewport should draw of a document that has not been written.</summary>
    /// <param name="modelPath">Where the document would be, which is where the files it names are looked for.</param>
    /// <param name="text">The document.</param>
    /// <param name="samplesPerPath">How finely to sample each path.</param>
    /// <param name="densityAtSeconds">The instant to draw a diffusive model's density at, or null to choose one.</param>
    /// <returns>What <see cref="Execute"/> gives once the text is in the file.</returns>
    /// <remarks>For showing what a change would do while it is still being made. Nothing is written.</remarks>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is blank.</exception>
    /// <exception cref="Core.Errors.EinzelException">The document does not validate.</exception>
    public static ViewportOutcome ExecuteText(
        string modelPath, string text, int samplesPerPath = 256, double? densityAtSeconds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(samplesPerPath, 2);

        var absolute = Path.GetFullPath(modelPath);
        var model = ModelFile.Compiled(absolute, text);
        var probe = Assembled(model, absolute, text);

        return Scene(model, absolute, probe, samplesPerPath, densityAtSeconds) with { Probe = probe };
    }

    /// <summary>Draws a model through a field already assembled.</summary>
    private static ViewportOutcome Scene(
        CompiledModel model, string absolute, FieldProbe probe, int samplesPerPath, double? densityAtSeconds)
    {
        var warnings = new List<ValidityWarning>();

        // The field's own warnings ride out with the picture, because a viewport is a
        // number a person reads with their eyes: a bundle drawn through a field that
        // never converged looks exactly like one drawn through a field that did.
        var field = probe.Field;

        warnings.AddRange(probe.Warnings);

        if (!HasTrajectories(model))
        {
            // RND-8: not an omission to be filled in later, a statement that there is
            // nothing of this kind to draw. A viewport that drew lines here would be
            // depicting something the model never computed.
            warnings.Add(new ValidityWarning(
                "render.no-trajectories",
                $"the '{model.TransportMode}' transport mode computes a density rather "
                + "than trajectories, so there are no paths to draw. What this model has "
                + "instead is a density field, drawn here as nested shells at decades "
                + "below its peak",
                WarningSeverity.Provenance));

            // A MIXED SEQUENCE IS DRAWN AS HALF OF ITSELF, AND SAYS SO. This arm draws the
            // density and no paths - which is a real improvement on what it did before,
            // since the trajectory arm integrates straight through without knowing a
            // sequence exists and so drew lines across the diffusive stretch, the exact
            // thing RND-8 forbids. But a packet that flies for part of its timeline has
            // paths worth seeing, and they are not here. Stated rather than left as an
            // absence, because an empty half looks the same as a half that was not asked
            // for.
            if (model.Modes.Contains("trajectory") && model.Phases.Count > 0)
            {
                warnings.Add(new ValidityWarning(
                    "render.mixed-sequence",
                    "this sequence crosses between the two transport descriptions, and only "
                    + "its diffusive phases are drawn. The trajectory phases have paths and "
                    + "they are not shown: drawing them would need the viewport to walk the "
                    + "timeline, where it currently steps the density alone",
                    WarningSeverity.Provenance));
            }

            // The geometry is still drawn. RND-8 forbids trajectories through a
            // diffusive region, not the instrument they would have flown through - and a
            // funnel with no rings shown is a picture of nothing at all.
            var (conductors, low, high) = Geometry(model, probe, warnings);

            var (shells, peak, at) = Cloud(model, field, warnings, densityAtSeconds);

            return new ViewportOutcome(
                absolute, [], false, null, null,
                conductors, Levels(model, probe, warnings, low, high, KneeOf(conductors)), low, high,
                shells, peak, at, Ends(model, []), warnings);
        }

        var (paths, parts) = Flown(model, probe, samplesPerPath, warnings);

        // Anchored over everything drawn, not per path. Absent rather than zero when
        // there is no bundle, because zero is a real energy and a reader cannot tell the
        // two apart if both print as zero.
        double? lowest = null;
        double? highest = null;

        foreach (var energy in paths.SelectMany(p => p.EnergyEv))
        {
            lowest = lowest is { } low ? Math.Min(low, energy) : energy;
            highest = highest is { } high ? Math.Max(high, energy) : energy;
        }

        var (surfaces, floor, ceiling) = Geometry(model, probe, warnings, paths);

        using var contouring = PhaseClock.Time("levels");

        return new ViewportOutcome(
            absolute, paths, true, lowest, highest,
            surfaces, Levels(model, probe, warnings, floor, ceiling, KneeOf(surfaces), paths), floor, ceiling,
            [], null, null, Ends(model, paths, parts), warnings);
    }

    /// <summary>Whether every part of a model's run is flown as trajectories, so that it has paths to draw (RND-8).</summary>
    /// <remarks>
    /// Asked of the set of modes the RUN uses rather than the one the document
    /// declares. A model declaring <c>trajectory</c> with a diffusive phase computes a
    /// density and was drawn with none; one declaring <c>diffusion</c> whose sequence never
    /// leaves it was drawn by the wholly diffusive solver, which reads the field once
    /// and never looks at the timeline. <c>einzel run</c> and both render verbs were
    /// corrected the same way; this is the third surface it had to reach.
    /// </remarks>
    private static bool HasTrajectories(CompiledModel model) =>
        (TransportModes.All.FirstOrDefault(m => string.Equals(m.Name, model.TransportMode, StringComparison.Ordinal))?.ProducesTrajectories ?? true)
        && !model.Modes.Contains("diffusion");

    /// <summary>Flies the ions a viewport draws, through a field already assembled, and measures nothing else of the scene.</summary>
    /// <param name="probe">The field, and the model it is of.</param>
    /// <param name="warnings">Where what qualifies the flights is added.</param>
    /// <param name="samplesPerPath">How finely to sample each path.</param>
    /// <returns>The paths <see cref="Execute"/> draws; none, and the reason, for a model that computes a density.</returns>
    internal static IReadOnlyList<TrajectoryPath> Flights(FieldProbe probe, List<ValidityWarning> warnings, int samplesPerPath = 256)
    {
        if (HasTrajectories(probe.Model))
        {
            return Flown(probe.Model, probe, samplesPerPath, warnings).Paths;
        }

        warnings.Add(new ValidityWarning(
            "render.no-trajectories",
            $"the '{probe.Model.TransportMode}' transport mode computes a density rather than trajectories in at least "
            + "part of this run, so there are no ions with paths to draw",
            WarningSeverity.Provenance));

        return [];
    }

    /// <summary>Flies every ion the model declares, as the run flies it.</summary>
    private static (List<TrajectoryPath> Paths, IReadOnlyList<CompiledModel> Parts) Flown(
        CompiledModel model, FieldProbe probe, int samplesPerPath, List<ValidityWarning> warnings)
    {
        var field = probe.Field;
        var detector = DetectorSurface.Of(model);

        var settings = DeclaredFlight.Settings(model);

        // EVERY ION THE MODEL DECLARES. Several species are flown as `einzel run` flies them, each as
        // the model of that ion alone; where they push on each other each starts where the run's packet
        // puts it, and on the gas stream it has there.
        var pushed = model.IsFlownMixture && model.ModelsSpaceCharge;
        IReadOnlyList<CompiledModel> parts = !model.IsFlownMixture
            ? [model]
            : [.. Enumerable.Range(0, model.Species.Count).Select(i => pushed ? FiguresOfMerit.InPacket(model, i) : model.ForSpecies(i))];

        var ions = parts.Select(IonSpecies.FromModel).ToArray();
        var cloud = new List<(PhaseState Launch, int Part, int Member, int Stream)>();

        for (var part = 0; part < parts.Count; part++)
        {
            var nominal = DeclaredFlight.Launch(parts[part]);
            var before = pushed ? cloud.Count : 0;

            cloud.AddRange(IonCloud.Draw(in nominal, ions[part], parts[part].Cloud, parts[part].SourceDirection)
                .Select((launch, member) => (launch, part, member, before + member)));
        }

        var paths = new List<TrajectoryPath>(cloud.Count);

        // THE DRAWN BUNDLE IS THE FLOWN BUNDLE. Each member goes through the gas the model
        // declares, on the stream `einzel run` gives the member of that index, so a drawn
        // ion ends where the reported one does. Before this the bundle was flown with no
        // sampler at all: a picture of a model in gas showed vacuum rays, and on the
        // einzel-lens gallery's pressure series the figures came out almost identical to
        // the vacuum one beside transmissions that had halved.
        var gas = DeclaredFlight.GasFor(parts[0]);
        var thinned = 0;
        var flightWarnings = new Dictionary<string, (ValidityWarning Warning, int Paths)>(StringComparer.Ordinal);

        // One tally for each species, or one for the bundle of one ion, so a picture labeling a
        // crossing "arrived" says, as run does, when an unbounded plane counted it beyond the
        // instrument's shadow. That shadow holds the source, and a species may have its own.
        var tallies = parts.Select(part => new DetectorTally(part)).ToArray();

        // Each member born when the run's member of that index is, so a drawn ion meets a
        // driven field or a sequence as the reported one does.
        // THE FLIGHTS, ACROSS CORES, as a run's cloud is flown (`FiguresOfMerit.FlyCloud`):
        // each member's flight is its own - launch, collision stream, birth - through a field
        // that is only read, so they are handed to every processor and kept by member. What
        // is said about them - the paths in their order, the tally, the warnings and how
        // many paths each was on - is made below on this thread in member order, so the
        // bundle is the one-thread bundle to the bit.
        // FLOWN ONCE, at a cadence found as the flight goes. The cadence a picture wants is
        // the flight's length over the points drawn, and each member used to be flown twice
        // for it: scouted at the model's own cadence - chosen for VTU, which gave an einzel
        // lens a three-segment curve through a focusing element - to learn the length, then
        // flown again. A recorder takes no part in a flight, so the second computed nothing
        // new, and for a model drawn as one long path it was most of a redraw. Now the
        // recorder spaces out what it holds as the flight lengthens (RecordedFlight.FlyOnce).
        //
        // The flight goes through the declared gas on this member's stream, and every
        // collision's point is kept: a ceiling chosen for a smooth path fills part way along
        // a collisional one, and the rest of the flight would be dropped - a path ending
        // short of where the ion went. What is drawn is thinned to the ceiling below.
        var pointsAPath = PointsPerSample * samplesPerPath;
        var flown = new RecordedFlight?[cloud.Count];
        var failures = new System.Runtime.ExceptionServices.ExceptionDispatchInfo?[cloud.Count];

        void FlyOne(int ion)
        {
            try
            {
                var (launch, part, member, stream) = cloud[ion];

                flown[ion] = DeclaredFlight.RecordOnce(
                    parts[part], gas, ions[part], field, settings, detector, in launch, stream,
                    IonCloud.BirthTime(parts[part].Cloud, member), samplesPerPath);

                // Its points were spaced for the whole of a flight that is mostly a straight line far outside, which left
                // three or four in the instrument, and the line through those went through metal the ion had gone round.
                if (tallies[part].HasLeft(flown[ion]!.Result))
                {
                    var gone = tallies[part].UntilGone(flown[ion]!.Fine ?? flown[ion]!.Scout)[^1].TimeSeconds;
                    var drawn = DeclaredFlight.RecordOnce(
                        parts[part], gas, ions[part], field, settings with { MaximumFlightTime = gone }, detector, in launch, stream,
                        IonCloud.BirthTime(parts[part].Cloud, member), samplesPerPath);

                    flown[ion] = flown[ion]! with { Scout = drawn.Scout, Fine = drawn.Fine };
                }
            }
            catch (Exception failure)
            {
                // Kept, not thrown from the pool, so the first member's failure is the one
                // thrown and as itself, which is what a flight on one thread meets.
                failures[ion] = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure);
            }
        }

        var threads = FiguresOfMerit.CloudThreads(cloud.Count);

        using (PhaseClock.Time("flights"))
        {
            if (threads > 1)
            {
                Parallel.For(0, cloud.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, FlyOne);
            }
            else
            {
                for (var ion = 0; ion < cloud.Count; ion++)
                {
                    FlyOne(ion);
                    failures[ion]?.Throw();
                }
            }
        }

        Array.Find(failures, failure => failure is not null)?.Throw();

        for (var ion = 0; ion < cloud.Count; ion++)
        {
            var (_, part, member, _) = cloud[ion];

            if (PathOf(flown[ion]!, IonCloud.BirthTime(parts[part].Cloud, member), ions[part], pointsAPath, ref thinned, flightWarnings, tallies[part]) is { } path)
            {
                paths.Add(path with { Species = model.IsFlownMixture ? model.Species[part].Name : null, Member = member + 1 });
            }
        }

        // Of several species, each code from the first that earned it and saying which, as the run has it.
        void Said(int part, ValidityWarning warning)
        {
            if (!model.IsFlownMixture)
            {
                warnings.Add(warning);
            }
            else if (warnings.TrueForAll(held => held.Code != warning.Code))
            {
                warnings.Add(warning with { Message = $"species '{model.Species[part].Name}': {warning.Message}" });
            }
        }

        for (var part = 0; part < parts.Count; part++)
        {
            var of = part;
            tallies[part].Report(warning => Said(of, warning));
        }

        // AND THE EVIDENCE ABOUT THE FLIGHT TRAVELS WITH IT (GRD-2). A bundle that is the
        // run's flight carries what the run says about that flight: REG-2's verdict on the
        // trajectory mode in this gas, and what each member's collision stream said about
        // its own quality. Before, the bundle was flown in vacuum and neither applied; once
        // it flew the gas, a picture claiming to be the run's flight dropped both.
        for (var part = 0; part < parts.Count; part++)
        {
            foreach (var warning in DeclaredFlight.RegimeWarnings(parts[part], gas, () => field))
            {
                Said(part, warning);
            }
        }

        if (model.IsFlownMixture && !pushed)
        {
            warnings.Add(new ValidityWarning(
                "mixture.flown-apart",
                $"the {model.Species.Count} species drawn ({string.Join(", ", model.Species.Select(member => member.Name))}) were each "
                + "flown alone through the same field, so they do not act on one another",
                WarningSeverity.Provenance));
        }

        foreach (var (warning, count) in flightWarnings.Values.OrderBy(w => w.Warning.Code, StringComparer.Ordinal))
        {
            warnings.Add(warning with
            {
                Message = $"on {count} of {cloud.Count} drawn paths: {warning.Message}",
            });
        }

        if (model.ModelsSpaceCharge && cloud.Count > 1)
        {
            // The run flies a pushed packet together, through the packet integrator; the
            // picture flies each member alone. So here, and only here, a drawn ion does not
            // end where the run's ion of that index ends.
            warnings.Add(new ValidityWarning(
                "render.no-space-charge",
                "this model declares space charge, and the drawn paths are flown one member "
                + "at a time without the packet's mutual force. 'einzel run' flies the members "
                + "together, so a drawn path is the flight each ion would have alone, not the "
                + "one the run reports for it",
                WarningSeverity.Qualified));
        }

        if (thinned > 0)
        {
            // GRD-12: a path drawn with fewer points than were recorded says so.
            warnings.Add(new ValidityWarning(
                "render.path-thinned",
                $"{thinned} of {cloud.Count} drawn paths recorded more points than a path "
                + $"carries ({PointsPerSample * samplesPerPath}), because every collision is "
                + "a kink that has to be recorded, as is each end of a straight advance "
                + "through a region with no field, and were thinned evenly to fit. Each still "
                + "starts and ends where the ion did; the points between are a sample of "
                + "those recorded and not all of them",
                WarningSeverity.Provenance));
        }

        if (paths.Count == 0)
        {
            warnings.Add(new ValidityWarning(
                "render.no-path",
                "no ion produced a path with two points in it, so there is nothing to "
                + "draw. An ion that fails at its first step has a position and no "
                + "trajectory",
                WarningSeverity.Provenance));
        }

        return (paths, parts);
    }

    /// <summary>The model's field and what its solves said, timed as a phase.</summary>
    private static FieldProbe Assembled(CompiledModel model, string absolute, string text)
    {
        using var timed = PhaseClock.Time("field");

        return FieldProbe.Assemble(model, absolute, text);
    }

    /// <summary>
    /// Handed a drawable bundle while the run that produced it is still going.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A viewport bundle rather than a density, deliberately.</b> UI-1 keeps physics and
    /// file-format knowledge out of the shell, and a window handed a <c>DensityField</c>
    /// would have to contour it - which is the whole of what <see cref="ViewportCommand"/>
    /// exists to do on the other side of that line. What crosses is the same
    /// <see cref="ViewportOutcome"/> a finished run produces, so a frame of a run in flight
    /// and the same instant drawn afterwards are the same record drawn by the same code.
    /// </para>
    /// <para>
    /// <b>Two methods for the same reason <c>IDensityProgress</c> has two.</b>
    /// <see cref="Wants"/> is asked every step and must be cheap; <see cref="Reached"/>
    /// carries the expensive part, which here is contouring the packet and revolving its
    /// shells - hundreds of times what a centroid costs, and wasted on a step nobody will
    /// look at.
    /// </para>
    /// </remarks>
    public interface IViewportProgress
    {
        /// <summary>Whether a frame is wanted now.</summary>
        /// <param name="steps">Steps taken so far.</param>
        /// <param name="timeSeconds">Where the run has reached on its own clock.</param>
        /// <returns>Whether to build a frame for this step.</returns>
        bool Wants(int steps, double timeSeconds);

        /// <summary>A frame of the run as it stands.</summary>
        /// <param name="frame">Everything a viewport draws, at this instant.</param>
        void Reached(ViewportOutcome frame);
    }

    /// <summary>Runs a model's transport, handing out a drawable frame as it goes.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="watcher">Told each frame.</param>
    /// <param name="phaseLimit">
    /// How many phases of a sequence to walk, or null for all of them. Unlike a redraw,
    /// which stops after the first phase because somebody is waiting on it, a watched run
    /// defaults to the whole timeline - watching is what one does instead of waiting.
    /// </param>
    /// <returns>The bundle the finished run leaves, with every warning it earned.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="watcher"/> is null.</exception>
    /// <exception cref="Core.Errors.EinzelException">
    /// The model does not validate, or it computes no density and so has nothing to watch.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>The geometry is built once and every frame shares it.</b> The sequencer already
    /// refuses a stage that moves an electrode - it may change what one holds, not where it
    /// is - so the conductor meshes are the same at every instant of a run by construction,
    /// and extracting them per frame would be the dominant cost of watching. What does move
    /// is the packet, which is the thing being watched.
    /// </para>
    /// <para>
    /// <b>Trajectories are refused rather than watched</b>, and not because they could not
    /// be: an ion flight is seconds where a driven diffusive window is hundreds of thousands
    /// of steps, so there is nothing to watch that is not over before a window could draw
    /// it. A caller who asks is told to use <see cref="Execute"/>, which is the same answer
    /// arriving sooner.
    /// </para>
    /// <para>
    /// <b>Watching does not change the answer.</b> The densities in a report are the
    /// solver's own buffers; they are read to build a frame and nothing goes back, so a run
    /// with a watcher and one without are bit-identical. Asserted rather than assumed, the
    /// same way the checkpoint writer's are.
    /// </para>
    /// </remarks>
    public static ViewportOutcome Watch(
        string modelPath, IViewportProgress watcher, int? phaseLimit = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(watcher);

        var absolute = Path.GetFullPath(modelPath);
        var text = File.ReadAllText(absolute);
        var model = ModelFile.Compiled(absolute, text);

        if (!model.Modes.Contains("diffusion"))
        {
            throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.RegimeInvalid,
                Path = "/transport/mode",
                Constraint = "this model computes trajectories rather than a density, and a "
                    + "flight finishes faster than a viewport could draw it part way through",
                Suggestion = "draw it with the ordinary viewport instead - the whole bundle "
                    + "arrives at once, which for a trajectory model is sooner than the first "
                    + "frame of a watch would be",
            });
        }

        var warnings = new List<ValidityWarning>();
        var probe = Assembled(model, absolute, text);
        var field = probe.Field;

        warnings.AddRange(probe.Warnings);

        warnings.Add(new ValidityWarning(
            "render.no-trajectories",
            $"the '{model.TransportMode}' transport mode computes a density rather than "
            + "trajectories, so there are no paths to draw. What this model has instead is "
            + "a density field, drawn here as nested shells at decades below its peak",
            WarningSeverity.Provenance));

        // ONCE, AND SHARED BY EVERY FRAME. A stage may change what an electrode holds and
        // not where it is, so the meshes are the same at every instant of the run.
        var (conductors, low, high) = Geometry(model, probe, warnings);
        var levels = Levels(model, probe, warnings, low, high, KneeOf(conductors));
        var ends = Ends(model, []);

        // One packet of every ion, in each frame as in the last: the finished picture is of all of them,
        // and one that arrived only there would seem to come from nowhere.
        if (DiffusionRun.DrawnSummed(model) is { } together)
        {
            warnings.Add(together);
        }

        var relay = new ViewportRelay(
            watcher, absolute, conductors, levels, low, high, ends, [.. warnings]);

        IReadOnlyList<ValidityWarning> runWarnings;
        Transport.Diffusion.DensityField? last;
        double elapsedSeconds;

        if (model.NeedsSequencedTransport)
        {
            var walk = SequencedRun.Execute(
                model,
                field,
                DeclaredFlight.GasFor(model),
                relay,
                phaseLimit: phaseLimit);

            runWarnings = walk.Warnings;
            last = walk.FinalDensity;
            elapsedSeconds = walk.Phases.Count > 0 ? walk.Phases[^1].EndsAtSeconds : 0.0;
        }
        else
        {
            var run = DiffusionRun.ForDrawing(model, field, progress: relay);

            runWarnings = run.Warnings;
            last = run.Last;
            elapsedSeconds = run.ElapsedSeconds;
        }

        warnings.AddRange(runWarnings);

        IReadOnlyList<DensityShell> shells = [];
        double? peak = null;
        double? at = null;

        if (last is not null)
        {
            (shells, peak, at) = Shells(last, elapsedSeconds, elapsedSeconds, true, warnings);
        }

        return new ViewportOutcome(
            absolute, [], false, null, null,
            conductors, levels, low, high,
            shells, peak, at, ends, warnings);
    }

    /// <summary>Turns each density report into a frame a viewport can draw.</summary>
    /// <remarks>
    /// <para>
    /// <b>Each frame carries its own warning list.</b> A frame is a whole
    /// <see cref="ViewportOutcome"/>, and every one earns the provenance line saying which
    /// instant it is - appending those to one shared list would grow it without bound over a
    /// run of hundreds of thousands of steps, and would put every earlier frame's instant on
    /// the current frame's picture.
    /// </para>
    /// <para>
    /// <b>The phase methods do nothing here.</b> They are on <c>IRunProgress</c> because a
    /// checkpoint file records which of eight phases a run is in; a viewport shows the
    /// packet, and which phase it belongs to is the shell's to display from the sequence it
    /// already has. Implemented rather than thrown from, because a sequenced run calls them.
    /// </para>
    /// </remarks>
    private sealed class ViewportRelay(
        IViewportProgress watcher,
        string modelPath,
        IReadOnlyList<ConductorSurface> conductors,
        IReadOnlyList<Equipotential> levels,
        double? low,
        double? high,
        FlightEnds ends,
        IReadOnlyList<ValidityWarning> standing) : IRunProgress
    {
        /// <summary>Where the phase now running began, on the run's own clock.</summary>
        /// <remarks>
        /// <b>The transport reports its own leg's clock, and it is right to.</b> A leg does
        /// not know it is one of eight - the checkpoint writer prints "phase 2/3, 12.0 of
        /// 40.0 us", which is exactly what a reader wants when the phase is named on the
        /// same line. A picture has no such line: a frame carrying a leg's clock would send
        /// the instant back to zero at every phase boundary, and the provenance stamped on
        /// it would name an instant the packet passed through long before.
        /// </remarks>
        private double _started;

        private int _index;
        private int _count;
        private string _phase = string.Empty;

        public bool Wants(int steps, double timeSeconds) => watcher.Wants(steps, timeSeconds);

        public void Reached(Transport.Diffusion.DensityProgressReport report)
        {
            if (report.Species.Count == 0)
            {
                return;
            }

            var frame = new List<ValidityWarning>(standing);

            if (_count > 0)
            {
                // WHICH PHASE THIS IS, because on a sequenced instrument the instant alone
                // does not say what the instrument is doing at it - and a person watching a
                // hold-then-ramp wants to know which of the two they are looking at.
                frame.Add(new ValidityWarning(
                    "render.phase",
                    $"phase {_index} of {_count}, '{_phase}'",
                    WarningSeverity.Provenance));
            }

            var (shells, peak, at) = Shells(
                report.Species.Count == 1
                    ? report.Species[0].Density
                    : DiffusionRun.Summed([.. report.Species.Select(member => member.Density)]),
                _started + report.TimeSeconds,
                _started + report.UntilSeconds,
                true,
                frame);

            watcher.Reached(new ViewportOutcome(
                modelPath, [], false, null, null,
                conductors, levels, low, high,
                shells, peak, at, ends, frame));
        }

        public void Entering(string phase, int index, int count, double ofSeconds)
        {
            _phase = phase ?? string.Empty;
            _index = index;
            _count = count;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The offset comes from what the phase <em>did</em> rather than from what it
        /// declared: a phase can end early - everything collected, or a stop condition met -
        /// and accumulating declared durations would then run the clock ahead of the packet
        /// for the whole rest of the sequence.
        /// </remarks>
        public void Completed(PhaseOutcome phase)
        {
            ArgumentNullException.ThrowIfNull(phase);

            _started = phase.EndsAtSeconds;
        }
    }

    /// <summary>Where the flight begins and ends, with a size to draw them at.</summary>
    /// <remarks>
    /// <b>The span is a fraction of what is drawn, not a fixed length.</b> A marker sized in
    /// millimeters is invisible on a 600 mm analyzer and swallows a 20 mm lens; taken from
    /// the extent, one number works for both. Measured over the trajectories where there are
    /// any and the geometry otherwise, which is the same extent the camera frames.
    /// </remarks>
    private static FlightEnds Ends(CompiledModel model, IReadOnlyList<TrajectoryPath> paths, IReadOnlyList<CompiledModel>? parts = null)
    {
        // Of several species the model's own source may start nothing, or not be declared at all.
        // One mark for each source the model declares, since each is moved by itself wherever it stands.
        var sources = (parts ?? [model])
            .Select((part, i) => (
                Ion: model.IsMixture && parts is not null && model.Species[i].Source is not null ? model.Species[i].Name : null,
                part.SourcePosition,
                part.SourceDirection))
            .Distinct().ToList();
        var low = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
        var high = new[] { double.MinValue, double.MinValue, double.MinValue };

        void Cover(double x, double y, double z)
        {
            Span<double> at = [x, y, z];

            for (var i = 0; i < 3; i++)
            {
                low[i] = Math.Min(low[i], at[i]);
                high[i] = Math.Max(high[i], at[i]);
            }
        }

        foreach (var point in paths.SelectMany(p => p.PointsMm))
        {
            Cover(point[0], point[1], point[2]);
        }

        foreach (var (_, at, _) in sources)
        {
            Cover(at.X * 1e3, at.Y * 1e3, at.Z * 1e3);
        }

        Cover(model.DetectorPoint.X * 1e3, model.DetectorPoint.Y * 1e3, model.DetectorPoint.Z * 1e3);

        foreach (var plane in model.FurtherDetectorPlanes)
        {
            Cover(plane.Point.X * 1e3, plane.Point.Y * 1e3, plane.Point.Z * 1e3);
        }

        foreach (var plane in model.RecordingPlanes)
        {
            Cover(plane.Point.X * 1e3, plane.Point.Y * 1e3, plane.Point.Z * 1e3);
        }

        var extent = 0.0;

        for (var i = 0; i < 3; i++)
        {
            extent = Math.Max(extent, high[i] - low[i]);
        }

        // A fortieth of the instrument: large enough to find, small enough not to hide the
        // geometry it sits in. Floored so a degenerate extent still draws something.
        var span = Math.Max(extent / 40.0, 0.5);

        var marks = sources
            .Select(source => new SourceMark(
                [source.SourcePosition.X * 1e3, source.SourcePosition.Y * 1e3, source.SourcePosition.Z * 1e3],
                [source.SourceDirection.X, source.SourceDirection.Y, source.SourceDirection.Z]) { Ion = source.Ion })
            .ToList();

        return new FlightEnds(
            marks[0].PointMm,
            marks[0].Direction,
            [model.DetectorPoint.X * 1e3, model.DetectorPoint.Y * 1e3, model.DetectorPoint.Z * 1e3],
            [model.DetectorNormal.X, model.DetectorNormal.Y, model.DetectorNormal.Z],
            span)
        {
            SourceIon = marks[0].Ion,
            DetectorRadiusMm = model.DetectorRadiusSi * 1e3,
            FurtherPlanes =
            [
                .. model.FurtherDetectorPlanes.Select(plane => new DetectorPlaneMark(
                    plane.Name,
                    [plane.Point.X * 1e3, plane.Point.Y * 1e3, plane.Point.Z * 1e3],
                    [plane.Normal.X, plane.Normal.Y, plane.Normal.Z],
                    plane.RadiusSi * 1e3)),
            ],
            FurtherSources = [.. marks.Skip(1)],
            RecordingPlanes =
            [
                .. model.RecordingPlanes.Select(plane => new DetectorPlaneMark(
                    plane.Name,
                    [plane.Point.X * 1e3, plane.Point.Y * 1e3, plane.Point.Z * 1e3],
                    [plane.Normal.X, plane.Normal.Y, plane.Normal.Z],
                    null)),
            ],
            Magnets = MagnetCommand.Marks(model),
        };
    }

    /// <summary>The density, as nested shells at decades below its peak.</summary>
    /// <remarks>
    /// <para>
    /// <b>The half of TRN-2 the window was missing.</b> RND-8 says never to draw
    /// trajectories through a diffusive region, which the viewport already honored - and
    /// on its own that is entirely negative. The mode's principal result could be
    /// summarized into a transmission and a transit time and looked at in no other form,
    /// so the honest picture of a funnel at a millibar was an empty box. The 2-D section
    /// has drawn density contours since the mode was wired up; the viewport drew nothing,
    /// while its own warning said the density "is drawn as contours".
    /// </para>
    /// <para>
    /// <b>Decades, and the same rule the section uses</b>, because a density spans orders
    /// of magnitude - a packet's tail is a millionth of its core, not a small fraction of
    /// it - so evenly spaced shells draw the top decade several times over and the extent
    /// not at all.
    /// </para>
    /// <para>
    /// <b>Extruded or revolved by what the solve claims about the third dimension</b>,
    /// which is the rule the conductors already follow: a cross-section says the geometry
    /// repeats along z, an axisymmetric half-plane says it repeats all the way round. A
    /// density computed on a half-plane grid really is a solid of revolution, and drawing
    /// it flat would understate where the ions are by a whole dimension. The flag is taken
    /// from the density the solver produced rather than re-derived from the model, so the
    /// drawing cannot disagree with the thing it draws.
    /// </para>
    /// <para>
    /// <b>Drawn at an instant, and the default is not the end of the run.</b> A diffusive
    /// run reports the density it <em>ended</em> with, which for any model whose packet
    /// actually arrives is empty: the shipped drift tube collects 9,999.76 of 10,000 ions
    /// and leaves 1.8e-302 behind. Drawing that is drawing nothing, for exactly the models
    /// that work. The 2-D section learned this and gained an instant to draw at; this is
    /// the same lesson met a second time, caught by its own test rather than shipped.
    /// </para>
    /// <para>
    /// So the run is asked for snapshots across its flight and the drawing is taken from
    /// the <b>middle of those that hold a drawable density</b> - mid-flight while there is
    /// still a packet to see. The instant is reported rather than implied, because a
    /// density drawn without saying when is a shape rather than a measurement, and the
    /// caller may name its own to scrub through the flight.
    /// </para>
    /// <para>
    /// <b>Recording does not perturb what it records</b> - asserted where the snapshots
    /// were built, not assumed here - so asking for them costs the memory of the clones
    /// and nothing in the answer.
    /// </para>
    /// <para>
    /// <b>This runs the transport</b>, which a camera move must not. It is on the same
    /// explicit redraw the rest of the viewport is, and the cost is the run's - a number
    /// GRD-8 makes available before the work starts for exactly this mode.
    /// </para>
    /// </remarks>
    private static (IReadOnlyList<DensityShell> Shells, double? Peak, double? AtUs) Cloud(
        CompiledModel model,
        IElectrostaticField field,
        List<ValidityWarning> warnings,
        double? atSeconds)
    {
        // A SEQUENCED MODEL IS WALKED ALONG ITS OWN TIMELINE, and the window is the
        // sequence's rather than `maximumFlightTime` - which for a timed instrument is a
        // ceiling on a leg and says nothing about how long the instrument runs. Spread
        // over the wrong window every requested instant lands outside the run, and the
        // viewport draws the geometry beside an empty box.
        var sequenced = model.NeedsSequencedTransport;

        // AS FAR AS IT HAS TO GO AND NO FURTHER. A viewport redraw is a thing somebody is
        // waiting on and a TIMS elution is twenty minutes of transport, so a walk that ran
        // the whole timeline would hang the window on the models this most exists for -
        // including when an instant early in the sequence was named, where every phase
        // after it is paid for and thrown away.
        //
        // The default is the FIRST phase, which is the right one rather than merely the
        // cheap one: a timed instrument prepares its packet in its first phase, and a
        // packet parked against the gas at its balance point is the state worth opening on.
        var limit = sequenced
            ? (atSeconds is { } target ? Reaching(model, target) : 1)
            : (int?)null;

        var ceiling = sequenced
            ? model.Phases[limit!.Value - 1].EndsAtSeconds
            : model.MaximumFlightTimeSi;

        var wanted = atSeconds is { } named
            ? (IReadOnlyList<double>)[Math.Clamp(named, 0.0, ceiling)]
            : [.. Enumerable.Range(1, DensityInstants).Select(
                i => ceiling * i / (DensityInstants + 1.0))];

        // What the drawing needs, whichever transport produced it. Locals rather than two
        // copies of everything below: this file's own history is that writing a helper a
        // second time got two of four wrong.
        IReadOnlyList<ValidityWarning> runWarnings;
        IReadOnlyList<Transport.Diffusion.DensitySnapshot> snapshots;
        Transport.Diffusion.DensityField last;
        double elapsedSeconds;

        try
        {
            if (sequenced)
            {
                var walk = SequencedRun.Execute(
                    model,
                    field,
                    DeclaredFlight.GasFor(model),
                    snapshotSeconds: wanted,
                    phaseLimit: limit);

                // THE END STATE IS THE FALLBACK, NOT THE SOURCE. A sequence ending in the
                // trajectory description has no final density - and may still have had one
                // at the instant that was asked for, which is the whole reason an instant
                // can be named. Bailing on a null end discarded exactly the packet the
                // caller wanted to look at, on the one kind of model where naming an
                // instant is the only way to see it.
                if (walk.FinalDensity is null && walk.Snapshots.Count == 0)
                {
                    warnings.Add(new ValidityWarning(
                        "render.no-density",
                        "this sequence holds no density at any instant asked for, and ends "
                        + "in the trajectory description. Name an instant inside a "
                        + "diffusive phase to see the packet while it exists",
                        WarningSeverity.Provenance));

                    return ([], null, null);
                }

                runWarnings = walk.Warnings;
                snapshots = walk.Snapshots;
                last = walk.FinalDensity ?? walk.Snapshots[^1].Density;
                elapsedSeconds = walk.Phases.Count > 0 ? walk.Phases[^1].EndsAtSeconds : 0.0;

                if (walk.Phases.Count < walk.PhasesDeclared)
                {
                    // GRD-12 again: the reader is looking at part of an instrument, and
                    // nothing else on the screen would say so.
                    warnings.Add(new ValidityWarning(
                        "render.sequence-truncated",
                        $"drawn after {walk.Phases.Count} of this model's "
                        + $"{walk.PhasesDeclared} phases - through '{walk.Phases[^1].Name}' "
                        + "and no further. A viewport redraw runs the transport, and a "
                        + "whole timed sequence is minutes to hours of it; name a later "
                        + "instant to walk further, or use 'einzel render section --at-us' "
                        + "for a figure of one",
                        WarningSeverity.Provenance));
                }
            }
            else
            {
                var run = DiffusionRun.ForDrawing(model, field, wanted);

                runWarnings = run.Warnings;
                snapshots = run.Snapshots;
                last = run.Last;
                elapsedSeconds = run.ElapsedSeconds;
            }
        }
        catch (Core.Errors.EinzelException failure)
        {
            // A refusal is a thing to say, not a thing to draw nothing about. The
            // viewport is where somebody looks when they cannot tell why a model shows
            // them an empty box, so the reason has to arrive with the emptiness.
            warnings.Add(new ValidityWarning(
                "render.no-density",
                "this model computes a density but the transport refused, so there is "
                + $"nothing to draw: {failure.Error.Constraint}",
                WarningSeverity.Provenance));

            return ([], null, null);
        }

        warnings.AddRange(runWarnings);

        if (DiffusionRun.DrawnSummed(model) is { } together)
        {
            warnings.Add(together);
        }

        // The middle of the instants that hold something, so the packet is as far along
        // as it can be while still being a packet. The final density is the fallback
        // rather than the default, which is the way round this was wrong first.
        var usable = snapshots
            .Where(snapshot => snapshot.Density.Peak() > Floor(snapshot.Density))
            .ToList();

        var chosen = usable.Count > 0 ? usable[usable.Count / 2] : null;

        return Shells(
            chosen?.Density ?? last,
            chosen?.AtSeconds ?? elapsedSeconds,
            elapsedSeconds,
            atSeconds is not null,
            warnings);
    }

    /// <summary>How faint a density has to be before contouring it draws the round-off.</summary>
    /// <param name="density">The field to judge.</param>
    /// <returns>A density per cubic meter below which there is nothing to draw.</returns>
    /// <remarks>
    /// Not merely positive: a run that collected everything leaves a residue orders below
    /// one ion in the whole domain, and contouring that draws the shape of the round-off.
    /// The same floor the section renderer uses, for the same reason.
    /// </remarks>
    private static double Floor(Transport.Diffusion.DensityField density)
    {
        var grid = density.Grid;
        var area = Math.Max(
            (grid.MaxX - grid.OriginX) * (grid.MaxY - grid.OriginY), 1e-12);

        return 1e-6 * Math.Max(1.0, density.Population()) / area;
    }

    /// <summary>Draws one density as nested shells at decades below its peak.</summary>
    /// <param name="density">The packet to draw.</param>
    /// <param name="atSecondsDrawn">The instant it is, on the run's own clock.</param>
    /// <param name="elapsedSeconds">How far the run goes, for the provenance line.</param>
    /// <param name="asked">Whether the caller named the instant or it was chosen.</param>
    /// <param name="warnings">Where the provenance and the empty cases are recorded.</param>
    /// <returns>The shells, the peak they are measured from, and the instant in microseconds.</returns>
    /// <remarks>
    /// <b>Separated from choosing WHICH density to draw, because a run being watched has
    /// no choice to make</b> - a live report hands over the packet as it stands at that
    /// step, where a finished run has a list of instants to pick the most informative
    /// from. Two callers, one drawing, so a frame of a run in flight cannot come out
    /// looking different from the same instant drawn afterwards.
    /// </remarks>
    private static (IReadOnlyList<DensityShell> Shells, double? Peak, double? AtUs) Shells(
        Transport.Diffusion.DensityField density,
        double atSecondsDrawn,
        double elapsedSeconds,
        bool asked,
        List<ValidityWarning> warnings)
    {
        var grid = density.Grid;

        var spanU = grid.MaxX - grid.OriginX;
        var spanV = grid.MaxY - grid.OriginY;

        var peak = density.Peak();
        var floor = Floor(density);

        if (!(peak > floor))
        {
            warnings.Add(new ValidityWarning(
                "render.no-density",
                "no instant of this run holds a density worth drawing, so there are no "
                + "shells. A packet that has been collected or has left the grid is a "
                + "result rather than a failure - what it means is that the ions arrived",
                WarningSeverity.Provenance));

            return ([], peak, atSecondsDrawn * 1e6);
        }

        // GRD-12: the instant is part of the measurement. Three shells of a packet say
        // nothing at all without it, since a density that has spread for a microsecond
        // and one that has spread for a millisecond are the same three shells at
        // different sizes.
        warnings.Add(new ValidityWarning(
            "render.density-at-instant",
            $"the density is drawn at t = {atSecondsDrawn * 1e6:G6} us of a "
            + $"{elapsedSeconds * 1e6:G6} us run"
            + (asked
                ? ", as asked for"
                : ", chosen as the middle of the instants that still hold a packet. The "
                  + "end of a run is empty whenever the ions arrived"),
            WarningSeverity.Provenance));

        var columns = Math.Max(8, DensityColumns);
        var rows = Math.Max(8, (int)Math.Round(columns * spanV / spanU));

        var stepU = spanU / (columns - 1);
        var stepV = spanV / (rows - 1);

        // [column, row] - u first, then v - which is the convention Contours.Sample
        // builds and Contours.Trace reads. Transposed, the contour comes out somewhere
        // the density is not, and every normal is exactly zero because the field being
        // differenced is flat there. That is what the unit-normal test caught.
        var values = new double[columns, rows];

        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                values[column, row] = density.SampleAt(
                    grid.OriginX + (column * stepU), grid.OriginY + (row * stepV));
            }
        }

        var cylindrical = density.Cylindrical;
        var shells = new List<DensityShell>();

        for (var k = 1; k <= DensityShellCount; k++)
        {
            var level = peak * Math.Pow(10.0, -k);

            if (level <= floor)
            {
                break;
            }

            var traced = Contours.Trace(
                values, grid.OriginX, grid.OriginY, stepU, stepV, level);

            if (traced.Count == 0)
            {
                continue;
            }

            // The run itself rather than its points, so a closed shell keeps its closing
            // segment: Contours does not repeat a closed run's first point.
            var mesh = Join(traced.Select(contour => cylindrical
                ? Surfaces.Revolve(contour, RevolutionFacets)
                : Surfaces.Extrude(contour, grid.OriginY, grid.MaxY)));

            if (mesh.Triangles.Count == 0)
            {
                continue;
            }

            // Outward means away from the denser side, so a shell is lit from the side a
            // viewer is on. Negative inside, which is the convention a conductor's own
            // signed distance already uses, so Orient needs no second rule.
            //
            // The step is the density's own cell, not the meter-scale one a conductor
            // uses. Orient differences the function it is given, and a signed distance
            // changes by the step itself while a density changes by whatever it happens
            // to change by - so a 1 um step across a packet spanning millimeters lands on
            // the rounding floor, the gradient comes back exactly zero, and Orient leaves
            // the normal at zero. That renders as a black facet, which reads as structure
            // in the density. Same shape as reading an analytic field's infinite
            // ResolutionLength as a differencing step.
            var oriented = Surfaces.Orient(
                mesh,
                cylindrical
                    ? (x, y, z) => level - density.SampleAt(x, Math.Sqrt((y * y) + (z * z)))
                    : (x, y, _) => level - density.SampleAt(x, y),
                0.5 * Math.Min(grid.SpacingX, grid.SpacingY));

            shells.Add(new DensityShell(
                level,
                k,
                [.. oriented.Vertices.Select(v => v * 1e3)],
                oriented.Normals,
                oriented.Triangles));
        }

        return (shells, peak, atSecondsDrawn * 1e6);
    }

    /// <summary>The box the drawing covers, in meters.</summary>
    /// <remarks>
    /// The union of every solve domain and the flight itself. The flight matters because
    /// an analytic model declares no domain at all - the scaffolded reflectron's only
    /// declared points are its source and its detector, which in a reflectron are the same
    /// point, and a page chosen from those alone put its turning point 105 meters off.
    /// </remarks>
    private static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)?
        Extent(CompiledModel model, IReadOnlyList<TrajectoryPath> paths)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        var any = false;

        void Cover(double x, double y, double z)
        {
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            minZ = Math.Min(minZ, z);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
            maxZ = Math.Max(maxZ, z);
            any = true;
        }

        foreach (var element in model.Fields)
        {
            if (element.Solve is { } plane)
            {
                // A cylindrical half-plane is a solid of revolution, so the instrument
                // reaches its outer radius in every transverse direction rather than only
                // in the positive half of one.
                var radius = plane.Symmetry == SolveSymmetry.Cylindrical
                    ? Math.Max(Math.Abs(plane.MinY), Math.Abs(plane.MaxY))
                    : 0.0;

                Cover(plane.MinX, Math.Min(plane.MinY, -radius), -radius);
                Cover(plane.MaxX, Math.Max(plane.MaxY, radius), radius);

                // The mirrored half is part of the instrument, so it is part of what is
                // drawn - and the field is sampled over this box, so leaving it out would
                // draw equipotentials through one mirror of a pair.
                if (plane.ReflectAboutX is { } mirror)
                {
                    Cover((2.0 * mirror) - plane.MaxX, Math.Min(plane.MinY, -radius), -radius);
                    Cover((2.0 * mirror) - plane.MinX, Math.Max(plane.MaxY, radius), radius);
                }
            }

            if (element.Solve3D is { } volume)
            {
                Cover(volume.MinX, volume.MinY, volume.MinZ);
                Cover(volume.MaxX, volume.MaxY, volume.MaxZ);

                if (volume.ReflectAboutX is { } mirror)
                {
                    Cover((2.0 * mirror) - volume.MaxX, volume.MinY, volume.MinZ);
                    Cover((2.0 * mirror) - volume.MinX, volume.MaxY, volume.MaxZ);
                }
            }
        }

        // A diffusive run has no paths and its region is the density grid, which is the
        // one thing that says where such a model reaches. Without it a drift tube in a
        // uniform field - no solve domain, no trajectories - has no extent at all, and
        // the viewport would draw the field over nothing.
        if (model.DensityGrid is { } density)
        {
            Cover(density.MinX, density.MinY, 0.0);
            Cover(density.MaxX, density.MaxY, 0.0);
        }

        foreach (var path in paths)
        {
            foreach (var point in path.PointsMm)
            {
                Cover(point[0] * 1e-3, point[1] * 1e-3, point[2] * 1e-3);
            }
        }

        if (!any)
        {
            return null;
        }

        // A degenerate axis is padded rather than left flat. An analytic reflectron flies
        // straight down x, so its transverse extent is exactly zero and the field would be
        // sampled on a grid one row deep - the equipotentials of such a model are vertical
        // lines, which is correct and informative, and there has to be somewhere to draw
        // them.
        var widest = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
        var floor = 0.05 * widest;

        void Widen(ref double low, ref double high)
        {
            if (high - low >= floor)
            {
                return;
            }

            var middle = 0.5 * (low + high);

            low = middle - (0.5 * floor);
            high = middle + (0.5 * floor);
        }

        Widen(ref minX, ref maxX);
        Widen(ref minY, ref maxY);
        Widen(ref minZ, ref maxZ);

        return (minX, minY, minZ, maxX, maxY, maxZ);
    }

    /// <summary>The conductors, and the potential range they and the field cover.</summary>
    /// <remarks>
    /// <para>
    /// <b>Every conductor is the zero level set of its own signed distance</b>, which is
    /// what keeps this free of device knowledge (architecture invariant 2). What differs
    /// between a cross-section, an axisymmetric half-plane and a volume is not the shape
    /// but what the solve claims about the third dimension - repeats along it, repeats
    /// round it, or says nothing - so the same contour becomes a prism, a solid of
    /// revolution, or a genuine extracted surface.
    /// </para>
    /// <para>
    /// The potential range is anchored across every conductor and the sampled field at
    /// once, for the same reason the energy scale is: a color scale taken per electrode
    /// would paint a rod at +500 V and one at -500 V identically.
    /// </para>
    /// <para>
    /// <b>The sampled field counts only as far as the electrodes can take it</b>
    /// (<see cref="FieldProbe.HeldToApplied"/>): read inside metal the interpolant is past what
    /// anything holds, and levels spread over that are levels the field never reaches.
    /// </para>
    /// </remarks>
    private static (IReadOnlyList<ConductorSurface> Conductors, double? Low, double? High)
        Geometry(
            CompiledModel model,
            FieldProbe probe,
            List<ValidityWarning> warnings,
            IReadOnlyList<TrajectoryPath>? paths = null)
    {
        using var timed = PhaseClock.Time("geometry");

        var surfaces = new List<ConductorSurface>();
        double? low = null;
        double? high = null;

        // Once, not once per element: a bundle of four thousand ions is a million points
        // to walk, and every translational element would walk all of them again.
        var flight = Along(paths, model);

        void Cover(double potential)
        {
            low = low is { } l ? Math.Min(l, potential) : potential;
            high = high is { } h ? Math.Max(h, potential) : potential;
        }

        for (var index = 0; index < model.Fields.Count; index++)
        {
            var element = model.Fields[index];

            if (element.Solve is { } plane)
            {
                // A prism has to stop somewhere and the model does not say where: a
                // translational solve asserts the geometry is invariant along z, so the
                // conductor genuinely extends past anything drawn.
                //
                // Drawn as far as the ions go, because that is the part of an infinite
                // structure anybody is looking at - the invariant axis is the one the beam
                // travels along, so a quadrupole's rods should run the length of the
                // flight. The transverse span is the fallback for a model with no flight
                // to measure, and it is a poor one: it made the rods 32 mm of a 200 mm
                // instrument and put them in the corner of the picture.
                //
                // Either way it is a drawing convention and not a dimension, which is what
                // the warning says (GRD-12).
                var half = 0.5 * (plane.MaxY - plane.MinY);
                var (nearZ, farZ) = flight ?? (-half, half);

                // Ions thrown out across a trap keep to a tenth of a millimeter of its length, and metal that thin is an outline.
                var thin = flight is not null && farZ - nearZ < ShallowestDrawn * 2.0 * half;

                if (thin)
                {
                    var middle = 0.5 * (nearZ + farZ);
                    (nearZ, farZ) = (middle - (ShallowestDrawn * half), middle + (ShallowestDrawn * half));
                }

                if (plane.Symmetry == SolveSymmetry.Translational && plane.Electrodes.Count > 0)
                {
                    warnings.Add(new ValidityWarning(
                        "render.extruded-depth",
                        "this is a cross-section, so its electrodes have no declared extent "
                        + $"along z. They are drawn from {nearZ * 1e3:F1} to {farZ * 1e3:F1} mm, "
                        + (flight is null
                            ? "which is the transverse span of the solve domain because "
                                + "nothing was flown to measure"
                            : thin ? "which is a quarter of the height of the solve domain because the ions keep to less"
                            : "which is as far as the ions reach, and from where they start to a detector that faces along it")
                        + " - a drawing convention rather than a dimension of the instrument",
                        WarningSeverity.Provenance));
                }

                var drawn = new List<Drawn>();
                var holdings = ViewportElectrodes.Of(plane, index);

                foreach (var (electrode, holding) in plane.Electrodes.Zip(holdings))
                {
                    // A printed board has no interior, so the level-set extraction every
                    // other shape goes through finds nothing - which is how the planar
                    // mirror pair was drawn as its end cap and nothing else. It is drawn
                    // from its declaration instead: a sheet lying on the domain edge.
                    if (electrode.Shape == ElectrodeShape.EdgeProfile)
                    {
                        foreach (var (mesh, potential, edges) in Board(electrode, plane, nearZ, farZ))
                        {
                            Cover(potential);
                            Cover(potential + electrode.DriveAmplitude);
                            Cover(potential - electrode.DriveAmplitude);

                            drawn.Add(new Drawn(holding, potential, electrode.DriveAmplitude, mesh, edges));
                        }

                        continue;
                    }

                    Cover(electrode.Potential);
                    Cover(electrode.Potential + electrode.DriveAmplitude);
                    Cover(electrode.Potential - electrode.DriveAmplitude);

                    // A solid of revolution is closed and has no rim; a prism has one at each
                    // end of the depth it is drawn over.
                    var (solid, rims) = plane.Symmetry == SolveSymmetry.Cylindrical
                        ? (Revolved(electrode, plane), NoRims)
                        : Extruded(electrode, plane, nearZ, farZ);

                    if (solid.TriangleCount > 0)
                    {
                        drawn.Add(new Drawn(holding, electrode.Potential, electrode.DriveAmplitude, solid, rims)
                        {
                            Corners = ElectrodeCommand.PlaneBounds(electrode) is { } corners
                                ? (
                                    [Math.Max(corners.Low[0], 1e3 * plane.MinX), Math.Max(corners.Low[1], 1e3 * plane.MinY)],
                                    [Math.Min(corners.High[0], 1e3 * plane.MaxX), Math.Min(corners.High[1], 1e3 * plane.MaxY)])
                                : null,
                            Ring = plane.Symmetry == SolveSymmetry.Cylindrical,
                            Off = (x, y, _) => 1e3 * electrode.SignedDistance(1e-3 * x, 1e-3 * y),
                        });
                    }
                }

                AddWithReflection(drawn, plane.ReflectAboutX, surfaces);
            }

            if (element.Solve3D is { } volume)
            {
                var drawn = new List<Drawn>();
                var holdings = ViewportElectrodes.Of(volume, index);

                foreach (var (electrode, holding) in volume.Electrodes.Zip(holdings))
                {
                    Cover(electrode.Potential);
                    Cover(electrode.Potential + electrode.DriveAmplitude);
                    Cover(electrode.Potential - electrode.DriveAmplitude);

                    // The electrode's own box, not the solve domain. Extracting over the
                    // domain misses anything thinner than a cell - a 1 mm plate in a
                    // 60 mm box at 48 cells falls between lattice planes and produces no
                    // surface at all, silently. Padded so the surface is strictly inside
                    // and the extraction is not clipped by its own box.
                    var around = electrode.Bounds;

                    // Padded per axis by a fraction of THAT axis, not of the largest.
                    // A stripe 4 mm thick and 635 mm long was being padded by 8 percent
                    // of 635 - inflating its thinnest direction twenty-six-fold, so the
                    // metal occupied a fortieth of the box being sampled and disappeared.
                    // The padding exists to keep the surface strictly inside the box, and
                    // for that each axis only needs a fraction of itself.
                    var padX = Pad(around.MaxX - around.MinX);
                    var padY = Pad(around.MaxY - around.MinY);
                    var padZ = Pad(around.MaxZ - around.MinZ);

                    // AN ELECTRODE THAT HAS NOT MOVED IS THE SURFACE IT WAS. The surface is made
                    // from where the metal is and from nothing else, so where the flow holds
                    // a session's fields - a window's redraw - the one extracted the first
                    // time is drawn again, in whatever color the electrode now holds.
                    // Asked by ElectrodePlacement, the question a stage that moves metal is
                    // refused by, so "has not moved" means one thing. With no session in the
                    // flow - every command line - it is extracted, as it always was.
                    var kept = Fields.Solved.SolveReuse.Current;

                    if (kept is null
                        || !kept.TryKept<CompiledElectrode3D, SurfaceMesh>(electrode, ElectrodePlacement.Same, out var mesh))
                    {
                        using var extracting = PhaseClock.Time("surface-extracted");

                        mesh = Surfaces.FromSignedDistance(
                            electrode.SignedDistance,
                            around.MinX - padX, around.MinY - padY, around.MinZ - padZ,
                            around.MaxX + padX, around.MaxY + padY, around.MaxZ + padZ,
                            VolumeCells);

                        // Six doubles a vertex and three ints a triangle.
                        kept?.KeepBeside(
                            electrode, mesh,
                            (mesh.Vertices.Count + mesh.Normals.Count) * (long)sizeof(double)
                            + (mesh.Triangles.Count * (long)sizeof(int)));
                    }

                    // Extracted whole from the electrode's own signed distance: a closed
                    // surface, so there is no open end to edge.
                    if (mesh!.TriangleCount > 0)
                    {
                        drawn.Add(new Drawn(holding, electrode.Potential, electrode.DriveAmplitude, mesh, NoRims)
                        {
                            Corners = (
                                [1e3 * around.MinX, 1e3 * around.MinY, 1e3 * around.MinZ],
                                [1e3 * around.MaxX, 1e3 * around.MaxY, 1e3 * around.MaxZ]),
                            Off = (x, y, z) => 1e3 * electrode.SignedDistance(1e-3 * x, 1e-3 * y, 1e-3 * z),
                            Solid = electrode,
                        });
                    }
                }

                AddWithReflection(drawn, volume.ReflectAboutX, surfaces);
            }
        }

        // An analytic field has no electrodes and still has a potential, so the range has
        // to come from the field as well - otherwise a reflectron's equipotentials would
        // have no scale to sit on.
        if (Extent(model, paths ?? []) is { } box)
        {
            if (Reached(probe, box, Plane(probe.Field, box, PlaneColumns)) is { } reached)
            {
                Cover(reached.Low);
                Cover(reached.High);
            }
        }

        return (surfaces, low, high);
    }

    /// <summary>The least depth a cross-section is drawn to, as a part of its height.</summary>
    private const double ShallowestDrawn = 0.25;

    /// <summary>Where the ions reach along the invariant axis, in meters.</summary>
    /// <remarks>
    /// <para>
    /// The range they actually occupy, not a half-span about the origin: a flight running
    /// from zero to 400 mm would otherwise be drawn as a rod from -420 to +420, with half
    /// its length somewhere no ion goes. Nothing says an instrument is centered on the
    /// origin, and several are not.
    /// </para>
    /// <para>
    /// Padded past the outermost ion by a twentieth of the span, so a rod ends beyond the
    /// beam rather than flush with it. Absent when nothing was flown.
    /// </para>
    /// <para>
    /// As far as the detector too, where it faces along the axis and the ions fly along it. The rods of a mass filter that loses every ion
    /// halfway were drawn half as long as with the voltages that pass them, so the metal changed with the voltage.
    /// </para>
    /// </remarks>
    private static (double Min, double Max)? Along(IReadOnlyList<TrajectoryPath>? paths, CompiledModel model)
    {
        if (paths is null || paths.Count == 0)
        {
            return null;
        }

        var low = double.MaxValue;
        var high = double.MinValue;

        foreach (var point in paths.SelectMany(p => p.PointsMm))
        {
            low = Math.Min(low, point[2] * 1e-3);
            high = Math.Max(high, point[2] * 1e-3);
        }

        if (high > low)
        {
            low = Math.Min(low, model.SourcePosition.Z);
            high = Math.Max(high, model.SourcePosition.Z);

            if (Math.Abs(model.DetectorNormal.Z) > Math.Max(Math.Abs(model.DetectorNormal.X), Math.Abs(model.DetectorNormal.Y)))
            {
                low = Math.Min(low, model.DetectorPoint.Z);
                high = Math.Max(high, model.DetectorPoint.Z);
            }
        }

        var pad = 0.05 * (high - low);

        return high - low > 0.0 ? (low - pad, high + pad) : null;
    }

    /// <summary>One conductor surface on its way out, before the reflection is taken.</summary>
    /// <param name="Holding">The electrode it is a surface of.</param>
    /// <param name="Potential">What this surface holds, in volts.</param>
    /// <param name="Amplitude">Its drive amplitude, in volts.</param>
    /// <param name="Mesh">The surface, in meters.</param>
    /// <param name="Rims">
    /// The edges of its open ends, each as x, y, z triples in meters; none for a closed surface.
    /// </param>
    private sealed record Drawn(
        ElectrodeHolding Holding, double Potential, double Amplitude, SurfaceMesh Mesh, IReadOnlyList<double[]> Rims)
    {
        /// <summary>See <see cref="ConductorSurface.CornersMm"/>.</summary>
        public (double[] Low, double[] High)? Corners { get; init; }

        /// <summary>See <see cref="ConductorSurface.Ring"/>.</summary>
        public bool Ring { get; init; }

        /// <summary>See <see cref="ConductorSurface.OffMm"/>.</summary>
        public Func<double, double, double, double>? Off { get; init; }

        /// <summary>See <see cref="ConductorSurface.Solid"/>.</summary>
        public CompiledElectrode3D? Solid { get; init; }
    }

    /// <summary>What a closed surface has for rims.</summary>
    private static readonly IReadOnlyList<double[]> NoRims = [];

    /// <summary>Adds an element's surfaces, and their mirror image if the solve declares one.</summary>
    /// <remarks>
    /// <para>
    /// <b>A reflected solve is the instrument and its mirror image, and the field already
    /// says so.</b> <c>GeometryBuilder</c> composes the half with <c>ReflectedField</c>
    /// about the declared plane, so the ion flies through both mirrors of a mirror pair -
    /// and the viewport drew only the one that was declared, a mirror pair with one mirror
    /// in it. The two templates that reflect are the two whose whole subject is the pair.
    /// </para>
    /// <para>
    /// Mirrored exactly as the field is, <c>x -> 2p - x</c>, so the drawing and the solve
    /// cannot disagree about where the second half sits. A reflection reverses orientation,
    /// so each triangle's winding is reversed with it and the normal's x component flips -
    /// otherwise the image is lit from inside.
    /// </para>
    /// </remarks>
    private static void AddWithReflection(
        List<Drawn> drawn, double? reflectAboutX, List<ConductorSurface> surfaces)
    {
        foreach (var d in drawn)
        {
            surfaces.Add(Surface(d.Holding, d.Potential, d.Amplitude, d.Mesh, d.Rims) with { CornersMm = d.Corners, Ring = d.Ring, OffMm = d.Off, Solid = d.Solid });
        }

        if (reflectAboutX is not { } plane)
        {
            return;
        }

        // The image's rims with its mesh: a mirrored prism is open at the same two depths.
        foreach (var d in drawn)
        {
            surfaces.Add(Surface(
                d.Holding, d.Potential, d.Amplitude, Mirrored(d.Mesh, plane), [.. d.Rims.Select(rim => Mirrored(rim, plane))]) with
            {
                CornersMm = d.Corners is { } c
                    ? ([(2e3 * plane) - c.High[0], .. c.Low[1..]], [(2e3 * plane) - c.Low[0], .. c.High[1..]])
                    : null,
                Ring = d.Ring,
                OffMm = d.Off is { } off ? (x, y, z) => off((2e3 * plane) - x, y, z) : null,
                Solid = d.Solid,
                MirrorMm = 1e3 * plane,
            });
        }
    }

    /// <summary>A polyline reflected about the plane <c>x = plane</c>.</summary>
    /// <param name="points">Consecutive x, y, z triples, in meters.</param>
    /// <param name="plane">Where the mirror plane crosses the x axis, in meters.</param>
    /// <returns>The image, by the same <c>x -> 2p - x</c> the mesh is mirrored with.</returns>
    private static double[] Mirrored(double[] points, double plane)
    {
        var image = (double[])points.Clone();

        for (var i = 0; i + 2 < image.Length; i += 3)
        {
            image[i] = (2.0 * plane) - points[i];
        }

        return image;
    }

    /// <summary>A mesh reflected about the plane <c>x = plane</c>.</summary>
    /// <param name="mesh">The mesh, in meters.</param>
    /// <param name="plane">Where the mirror plane crosses the x axis, in meters.</param>
    /// <returns>The image, with its winding and normals reversed to match.</returns>
    internal static SurfaceMesh Mirrored(SurfaceMesh mesh, double plane)
    {
        var vertices = new double[mesh.Vertices.Count];
        var normals = new double[mesh.Normals.Count];

        for (var i = 0; i + 2 < vertices.Length; i += 3)
        {
            vertices[i] = (2.0 * plane) - mesh.Vertices[i];
            vertices[i + 1] = mesh.Vertices[i + 1];
            vertices[i + 2] = mesh.Vertices[i + 2];
        }

        for (var i = 0; i + 2 < normals.Length; i += 3)
        {
            normals[i] = -mesh.Normals[i];
            normals[i + 1] = mesh.Normals[i + 1];
            normals[i + 2] = mesh.Normals[i + 2];
        }

        var triangles = new int[mesh.Triangles.Count];

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            triangles[t] = mesh.Triangles[t];
            triangles[t + 1] = mesh.Triangles[t + 2];
            triangles[t + 2] = mesh.Triangles[t + 1];
        }

        return new SurfaceMesh(vertices, normals, triangles);
    }

    /// <summary>
    /// A printed board, drawn as the sheet on the domain edge it is, in pieces colored by
    /// the potential along it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Over the whole edge, because that is what the solve holds.</b>
    /// <c>RasterizeEdgeProfile</c> fixes every node of the edge from
    /// <see cref="CompiledElectrode.ProfileAt"/>, which continues the end values past the
    /// first and last profile points - so a board drawn only between its knots would be
    /// shorter than the boundary condition actually applied.
    /// </para>
    /// <para>
    /// <b>In pieces, because one surface carries one potential.</b> A board is a resistive
    /// divider whose potential varies continuously, and the surface record a window draws
    /// holds a single value. Broken at every profile knot - where the slope changes - and
    /// subdivided between them, each piece taking the profile at its midpoint, so a
    /// mirror's ramp reads as a ramp rather than as one flat color at its mean.
    /// </para>
    /// <para>
    /// <b>A sheet with no thickness, because the model declares none.</b> Drawing a slab
    /// would invent a dimension; the edge is where the metal begins and the model says
    /// nothing about where it ends. Its normal faces into the domain, which is the side a
    /// reader is looking at it from.
    /// </para>
    /// </remarks>
    private static IEnumerable<(SurfaceMesh Mesh, double Potential, IReadOnlyList<double[]> Rims)> Board(
        CompiledElectrode electrode, CompiledSolvedField plane, double nearZ, double farZ)
    {
        var alongX = electrode.Edge is GridEdge.Top or GridEdge.Bottom;
        var (start, end) = alongX ? (plane.MinX, plane.MaxX) : (plane.MinY, plane.MaxY);

        var fixedAt = electrode.Edge switch
        {
            GridEdge.Top => plane.MaxY,
            GridEdge.Bottom => plane.MinY,
            GridEdge.Left => plane.MinX,
            GridEdge.Right => plane.MaxX,
            _ => throw new InvalidOperationException($"unhandled edge {electrode.Edge}"),
        };

        // Zero on the sheet, positive on the domain's side of it, so Orient points each
        // normal into the domain.
        Func<double, double, double> distance = electrode.Edge switch
        {
            GridEdge.Top => (_, y) => plane.MaxY - y,
            GridEdge.Bottom => (_, y) => y - plane.MinY,
            GridEdge.Left => (x, _) => x - plane.MinX,
            _ => (x, _) => plane.MaxX - x,
        };

        var breaks = new List<double> { start, end };
        breaks.AddRange(electrode.Profile.Select(k => k.At).Where(at => at > start && at < end));
        breaks.Sort();

        var longest = (end - start) / BoardPieces;
        var cylindrical = plane.Symmetry == SolveSymmetry.Cylindrical;

        for (var k = 0; k + 1 < breaks.Count; k++)
        {
            var span = breaks[k + 1] - breaks[k];

            if (span <= 0.0)
            {
                continue;
            }

            // The profile is linear between two breaks, so two equal values are one
            // potential throughout and one piece says so: a cap written as a board, or the
            // grounded stretch of a mirror's board, is a single sheet and not ninety-six
            // alike. Asked at the middle and the far end and not at the near end: where two
            // knots share a place the profile steps, and at the step it answers with the
            // value before it, which belongs to the stretch on the other side.
            var flat = electrode.ProfileAt(0.5 * (breaks[k] + breaks[k + 1])) == electrode.ProfileAt(breaks[k + 1]);
            var pieces = flat ? 1 : Math.Max(1, (int)Math.Ceiling(span / longest));

            for (var n = 0; n < pieces; n++)
            {
                var a = breaks[k] + (span * n / pieces);
                var b = breaks[k] + (span * (n + 1) / pieces);

                (double, double)[] line = alongX
                    ? [(a, fixedAt), (b, fixedAt)]
                    : [(fixedAt, a), (fixedAt, b)];

                var raw = cylindrical
                    ? Surfaces.Revolve(line, RevolutionFacets)
                    : Surfaces.Extrude(line, nearZ, farZ);

                // A board on the axis of an axisymmetric solve revolves into a line and
                // has no area; Revolve drops the degenerate triangles, and so does this.
                if (raw.TriangleCount == 0)
                {
                    continue;
                }

                var mesh = cylindrical
                    ? Surfaces.Orient(raw, (x, y, z) => distance(x, Math.Sqrt((y * y) + (z * z))), OrientStepMeters)
                    : Surfaces.Orient(raw, (x, y, _) => distance(x, y), OrientStepMeters);

                // A sheet seen along z is a line, so its two end edges are all there is of
                // it from there: each piece's own stretch of the edge, at both depths, which
                // carries the piece's potential as the piece does. Revolved, a board closes
                // on itself and has no end.
                IReadOnlyList<double[]> rims = cylindrical ? NoRims : Rims(line, closed: false, nearZ, farZ);

                yield return (mesh, electrode.ProfileAt(0.5 * (a + b)), rims);
            }
        }
    }

    /// <summary>
    /// A cross-section's conductor, drawn as the prism the solve says it is, and the outline
    /// of the prism's two open ends.
    /// </summary>
    /// <remarks>
    /// Oriented by the same distance it was traced from: for a conductor ended against the
    /// domain edge only that distance points outward through the face on the edge, while the
    /// electrode's own may point back into the metal there.
    /// </remarks>
    private static (SurfaceMesh Mesh, IReadOnlyList<double[]> Rims) Extruded(
        CompiledElectrode electrode, CompiledSolvedField plane, double nearZ, double farZ)
    {
        var (runs, distance) = Trace(electrode, plane);

        var mesh = Join(runs.Select(run => Surfaces.Extrude(run, nearZ, farZ)));

        // The rims are the runs the walls were extruded from, so an end's edge is the
        // conductor as the solve holds it and lies on the wall it ends.
        var rims = new List<double[]>(2 * runs.Count);

        foreach (var run in runs)
        {
            rims.AddRange(Rims(run.Points, run.Closed, nearZ, farZ));
        }

        return (Surfaces.Orient(mesh, (x, y, _) => distance(x, y), OrientStepMeters), rims);
    }

    /// <summary>An outline in the section plane as the edge of a prism's two ends.</summary>
    /// <param name="outline">The outline, as (x, y) in meters.</param>
    /// <param name="closed">
    /// Whether it closes on itself. Asked of the run and never inferred from a repeated first
    /// point, which <see cref="Contours"/> does not emit.
    /// </param>
    /// <param name="nearZ">One end of the drawn depth, in meters.</param>
    /// <param name="farZ">The other.</param>
    /// <returns>
    /// Two polylines of x, y, z triples, the near end's first; none for an outline with no
    /// segment in it.
    /// </returns>
    private static double[][] Rims(
        IReadOnlyList<(double X, double Y)> outline, bool closed, double nearZ, double farZ)
    {
        if (outline.Count < 2)
        {
            return [];
        }

        // A closed outline's last point is its first again, so the line drawn is closed.
        var count = closed ? outline.Count + 1 : outline.Count;

        double[] At(double z)
        {
            var rim = new double[3 * count];

            for (var p = 0; p < count; p++)
            {
                var (x, y) = outline[p % outline.Count];

                (rim[3 * p], rim[(3 * p) + 1], rim[(3 * p) + 2]) = (x, y, z);
            }

            return rim;
        }

        return [At(nearZ), At(farZ)];
    }

    /// <summary>An axisymmetric conductor, drawn as the solid of revolution it is.</summary>
    private static SurfaceMesh Revolved(CompiledElectrode electrode, CompiledSolvedField plane)
    {
        var (runs, distance) = Trace(electrode, plane);

        var mesh = Join(runs.Select(run => Surfaces.Revolve(run, RevolutionFacets)));

        return Surfaces.Orient(
            mesh,
            (x, y, z) => distance(x, Math.Sqrt((y * y) + (z * z))),
            OrientStepMeters);
    }

    /// <summary>
    /// The zero contour of one electrode in the section plane, as its solve holds it, and the
    /// distance it was traced from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Ended against the domain edge, not left open at it.</b> Traced over the domain alone,
    /// a face lying on a grounded edge has no sample outside it to cross to, so the einzel
    /// lens's tubes - which reach the domain's outer radius and both its ends - were drawn as
    /// their bores with an annulus at each gap. <see cref="HeldConductor"/> clips the electrode
    /// to the domain at every edge that is not a mirror, the same intersection the solve's
    /// mask is.
    /// </para>
    /// <para>
    /// <b>An axisymmetric domain reaching below the axis needs no guard here</b>, which was
    /// worth finding out rather than assuming. Revolving a profile found at a negative
    /// radius would draw the same surface a second time, coincident with the first - but
    /// <c>ModelValidator</c> refuses such a document outright, naming the path and saying
    /// that y is the radius. Clamping here as well would be a second, weaker copy of a rule
    /// that already holds for every consumer.
    /// </para>
    /// </remarks>
    private static (IReadOnlyList<Contours.Run> Runs, Func<double, double, double> Distance) Trace(
        CompiledElectrode electrode, CompiledSolvedField plane)
    {
        var minV = plane.MinY;

        var spanU = plane.MaxX - plane.MinX;
        var spanV = plane.MaxY - minV;

        var columns = SectionColumns;
        var rows = Math.Max(16, (int)Math.Round(columns * spanV / spanU));

        var stepU = spanU / (columns - 1);
        var stepV = spanV / (rows - 1);

        double[,] Sample(Func<double, double, double> distance)
        {
            var values = new double[columns, rows];

            for (var j = 0; j < rows; j++)
            {
                for (var i = 0; i < columns; i++)
                {
                    values[i, j] = distance(plane.MinX + (i * stepU), minV + (j * stepV));
                }
            }

            return values;
        }

        var (sampled, traced) = HeldConductor.Sample(
            plane, electrode, Math.Min(stepU, stepV), Sample);

        return (Contours.Trace(sampled, plane.MinX, minV, stepU, stepV, 0.0), traced);
    }

    /// <summary>The scale's knee for these conductors, as the outcome will report it.</summary>
    private static double? KneeOf(IReadOnlyList<ConductorSurface> conductors) =>
        Shading.Knee(ViewportOutcome.DrawnConductors(conductors));

    /// <summary>Equipotentials on the section plane, at the levels <see cref="LevelValues"/> gives.</summary>
    /// <remarks>
    /// <para>
    /// <b>Lines on a plane rather than surfaces in space</b>, which is the half of section
    /// 16's "equipotential surfaces or slices" a reader can see through. A nest of closed
    /// surfaces hides everything inside the outermost one, including the trajectories the
    /// viewport exists to show.
    /// </para>
    /// <para>
    /// <b>Spaced over what the field reaches on this plane, and colored on the scene's scale.</b>
    /// A contour and an electrode at one potential are one color whatever the levels are, so the
    /// levels need not run to what the electrodes reach off the plane: the C-trap's negative rods
    /// are above and below it, and half the levels were at potentials it has nowhere.
    /// </para>
    /// <para>
    /// <b>Evenly spaced, with the lower group's own levels added</b> where the electrodes fall
    /// into groups more than a decade apart (<see cref="LevelValues"/>): on the three-section
    /// linear ion trap, whose 257 V RF sits beside -15 kV conversion dynodes, even levels 2.6 kV
    /// apart put no line in the trap at all.
    /// </para>
    /// </remarks>
    private static List<Equipotential> Levels(
        CompiledModel model,
        FieldProbe probe,
        List<ValidityWarning> warnings,
        double? low,
        double? high,
        double? knee,
        IReadOnlyList<TrajectoryPath>? paths = null)
    {
        if (low is not { } lowest || high is not { } highest || highest - lowest <= 0.0
            || Extent(model, paths ?? []) is not { } box)
        {
            return [];
        }

        var field = probe.Field;

        // The contours are sampled at one instant, and for a driven or sequenced field that is
        // t = 0 - the top of the RF cycle, or the first phase - which no instrument holds for any
        // length of time. `render section` says so on its figure (render.field-at-instant); a
        // viewport and a still are the same kind of picture and said nothing. Said once, here,
        // where the instant is chosen, so a still and the window cannot disagree about it.
        if (field is ITimeVaryingField)
        {
            warnings.Add(new ValidityWarning(
                "render.field-at-instant",
                "this field varies with time, so the equipotential contours are the field at "
                + "t = 0 us and not a field the instrument holds. A picture of a driven structure "
                + "is a frame of a film whether or not it is drawn as one; `einzel probe --at-us` "
                + "reads the field at any other instant",
                WarningSeverity.Provenance));
        }

        var values = Plane(field, box, PlaneColumns);

        // A plane midway between two electrodes at opposite potentials is at ground but for the
        // solve's rounding, and levels spread over that would draw the rounding.
        var span = Math.Max(Math.Abs(lowest), Math.Abs(highest));

        if (Reached(probe, box, values) is not { } reached
            || reached.High - reached.Low <= SurfaceCommand.NoiseFloor * span)
        {
            return [];
        }

        var (floor, ceiling) = reached;

        var columns = values.GetLength(0);
        var rows = values.GetLength(1);

        var stepU = (box.MaxX - box.MinX) / (columns - 1);
        var stepV = (box.MaxY - box.MinY) / (rows - 1);

        var levels = new List<Equipotential>();

        foreach (var level in LevelValues(floor, ceiling, LineReach(lowest, highest), knee))
        {

            var traced = new List<IReadOnlyList<double>>();

            foreach (var run in Contours.Trace(values, box.MinX, box.MinY, stepU, stepV, level))
            {
                var flat = new List<double>(3 * (run.Points.Count + 1));

                foreach (var (u, v) in run.Points)
                {
                    flat.Add(u * 1e3);
                    flat.Add(v * 1e3);
                    flat.Add(0.0);
                }

                if (run.Closed && run.Points.Count > 0)
                {
                    flat.Add(run.Points[0].U * 1e3);
                    flat.Add(run.Points[0].V * 1e3);
                    flat.Add(0.0);
                }

                traced.Add(flat);
            }

            if (traced.Count > 0)
            {
                levels.Add(new Equipotential(level, traced));
            }
        }

        return levels;
    }

    /// <summary>The potentials the equipotentials are drawn at, in ascending order.</summary>
    /// <param name="floor">The lowest potential on the plane the lines are drawn on.</param>
    /// <param name="ceiling">The highest.</param>
    /// <param name="reach">The volts a full set of lines is spread over (<see cref="LineReach"/>).</param>
    /// <param name="knee">The scale's knee (<see cref="Shading.Knee"/>), or null.</param>
    /// <returns>
    /// <see cref="EquipotentialCount"/> levels evenly spaced between the two, fewer where the plane
    /// has only a small part of the picture's potentials, and where there is a knee, the lower
    /// group's own levels as well.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Never closer together than a field of one sign running to <paramref name="reach"/> has
    /// them.</b> A plane across the middle of a lens's 500 V tube varies by a fraction of a volt,
    /// and twelve lines over that would draw a field where there is none to speak of. There the
    /// levels are whole steps from ground, so they stay put as a cutting plane is moved.
    /// </para>
    /// <para>
    /// <b>The evenly spaced levels are always drawn, where they always were.</b> Where the
    /// electrodes fall into groups more than a decade apart, a further
    /// <see cref="LowerGroupLevels"/> either side of ground are added inside the lower group - at a
    /// quarter, a half and three quarters of its top, which is ten knees - so the lower group's
    /// field is drawn as well as the higher's. On the three-section linear ion trap that is
    /// +-65, +-130 and +-195 V among the rods, beside twelve levels 2.6 kV apart around the dynodes.
    /// </para>
    /// <para>
    /// <b>Added rather than respaced, because respacing lost the other picture.</b> The first
    /// version of this spaced all twelve evenly in <c>asinh(V / knee)</c>, which drew the trap
    /// and, on the Astral analyzer - whose few-volt ion-foil stripes sit beside kilovolt mirrors -
    /// spent the lines on the mirrors' fringe in the drift region and left the mirrors' own
    /// focusing field with three. Which group a picture is about is not something the potentials
    /// say, so both are drawn.
    /// </para>
    /// </remarks>
    internal static IReadOnlyList<double> LevelValues(double floor, double ceiling, double reach, double? knee)
    {
        var values = new List<double>(EquipotentialCount + (2 * LowerGroupLevels));

        // To a rounding, so that 0 to 500 V in a 500 V picture is the even case.
        if (ceiling - floor >= reach * (1.0 - 1e-9))
        {
            for (var n = 1; n <= EquipotentialCount; n++)
            {
                values.Add(floor + ((ceiling - floor) * n / (EquipotentialCount + 1.0)));
            }
        }
        else
        {
            // Wherever the plane is: an instrument floated to a kilovolt has its lines up there.
            // Under thirteen of them, since the plane has less than the reach.
            var step = reach / (EquipotentialCount + 1.0);

            for (var n = (long)Math.Floor(floor / step); n <= (long)Math.Ceiling(ceiling / step); n++)
            {
                var level = reach * n / (EquipotentialCount + 1.0);

                if (level > floor && level < ceiling)
                {
                    values.Add(level);
                }
            }
        }

        if (knee is { } k && k > 0.0)
        {
            var top = 10.0 * k;

            for (var i = 1; i <= LowerGroupLevels; i++)
            {
                foreach (var level in new[] { -top * i / (LowerGroupLevels + 1.0), top * i / (LowerGroupLevels + 1.0) })
                {
                    // Only inside the picture's range, and not on top of an evenly spaced level.
                    if (level > floor && level < ceiling
                        && values.All(v => Math.Abs(v - level) > 1e-9 * Math.Max(1.0, Math.Abs(ceiling - floor))))
                    {
                        values.Add(level);
                    }
                }
            }
        }

        values.Sort();

        return values;
    }

    /// <summary>The volts a full set of equipotentials is spread over in a picture.</summary>
    /// <param name="lowest">The lowest potential in the picture.</param>
    /// <param name="highest">The highest.</param>
    /// <returns>
    /// The potential farthest from ground, or the whole range where that is less: with rods at 500 V
    /// either way a plane that has only one sign still has a full set, and electrodes at 950 and
    /// 1000 V, with no ground between them, have one over their 50.
    /// </returns>
    internal static double LineReach(double lowest, double highest) =>
        Math.Min(Math.Max(Math.Abs(lowest), Math.Abs(highest)), highest - lowest);

    /// <summary>The potential sampled over the section plane, z = 0.</summary>
    /// <remarks>
    /// <b>Asked at an instant explicitly.</b> A driven field implements the time-free
    /// interface too and answers at t = 0 through it without failing - which is how a
    /// section, a solve report, a summed field and a diffusive run have each ended up
    /// describing an arbitrary moment of an RF cycle. Zero is still the instant drawn; what
    /// differs is that it is chosen rather than fallen into, and said so on the figure.
    /// </remarks>
    private static double[,] Plane(
        IElectrostaticField field,
        (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) box,
        int columns)
    {
        var spanU = Math.Max(box.MaxX - box.MinX, 1e-9);
        var spanV = Math.Max(box.MaxY - box.MinY, 1e-9);

        var rows = Math.Clamp((int)Math.Round(columns * spanV / spanU), 8, columns);

        var values = new double[columns, rows];

        for (var j = 0; j < rows; j++)
        {
            for (var i = 0; i < columns; i++)
            {
                var point = PlanePoint(box, columns, rows, i, j);

                values[i, j] = field is ITimeVaryingField driven
                    ? driven.PotentialAt(in point, 0.0)
                    : field.PotentialAt(in point);
            }
        }

        return values;
    }

    /// <summary>The lowest and highest potential the field reaches on the section plane.</summary>
    /// <param name="probe">The field, and what its electrodes hold.</param>
    /// <param name="box">The box the plane was sampled over.</param>
    /// <param name="values">What <see cref="Plane"/> read there.</param>
    /// <returns>The two ends in volts, or null where nothing finite was read.</returns>
    private static (double Low, double High)? Reached(
        FieldProbe probe,
        (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) box,
        double[,] values)
    {
        int columns = values.GetLength(0), rows = values.GetLength(1);
        double? low = null, high = null;

        for (var j = 0; j < rows; j++)
        {
            for (var i = 0; i < columns; i++)
            {
                var value = values[i, j];

                // Asked only of a reading that would widen the range, which is few of them.
                if (!double.IsFinite(value) || (low <= value && value <= high))
                {
                    continue;
                }

                value = probe.HeldToApplied(PlanePoint(box, columns, rows, i, j), 0.0, value);

                if (double.IsFinite(value))
                {
                    low = low is { } l ? Math.Min(l, value) : value;
                    high = high is { } h ? Math.Max(h, value) : value;
                }
            }
        }

        return low is { } floor && high is { } ceiling ? (floor, ceiling) : null;
    }

    /// <summary>Where one sample of <see cref="Plane"/> is, in meters.</summary>
    private static Vec3 PlanePoint(
        (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) box,
        int columns,
        int rows,
        int i,
        int j) =>
        new(
            box.MinX + (i * (Math.Max(box.MaxX - box.MinX, 1e-9) / (columns - 1))),
            box.MinY + (j * (Math.Max(box.MaxY - box.MinY, 1e-9) / (rows - 1))),
            0.0);

    /// <summary>Concatenates meshes into one, offsetting each one's indices.</summary>
    private static SurfaceMesh Join(IEnumerable<SurfaceMesh> parts)
    {
        var vertices = new List<double>();
        var triangles = new List<int>();

        foreach (var part in parts)
        {
            var offset = vertices.Count / 3;

            vertices.AddRange(part.Vertices);
            triangles.AddRange(part.Triangles.Select(i => i + offset));
        }

        return new SurfaceMesh(vertices, new double[vertices.Count], triangles);
    }

    /// <summary>A mesh in meters, as a conductor in millimeters.</summary>
    private static ConductorSurface Surface(
        ElectrodeHolding holding, double potential, double amplitude, SurfaceMesh mesh, IReadOnlyList<double[]> rims) =>
        new(holding.Name,
            potential,
            amplitude,
            [.. mesh.Vertices.Select(v => v * 1e3)],
            mesh.Normals,
            mesh.Triangles)
        {
            // Scaled exactly as the vertices are, so a rim's points are the mesh's own.
            RimsMm = [.. rims.Select(rim => (IReadOnlyList<double>)[.. rim.Select(v => v * 1e3)])],
            Holding = holding,
        };

    /// <summary>Flies one ion and returns its path, sampled for display.</summary>
    private static TrajectoryPath? PathOf(
        RecordedFlight flown,
        double bornSeconds,
        IonSpecies species,
        int ceiling,
        ref int thinned,
        Dictionary<string, (ValidityWarning Warning, int Paths)> flightWarnings,
        DetectorTally tally)
    {
        // Asked of every flight, drawn or not, so the tally counts what the bundle flew.
        var arrived = tally.Counts(flown.Result.Outcome, flown.Result.FinalState.Position, flown.Result.StruckSurface);

        foreach (var warning in flown.CollisionWarnings)
        {
            flightWarnings[warning.Code] = flightWarnings.TryGetValue(warning.Code, out var seen)
                ? (seen.Warning, seen.Paths + 1)
                : (warning, 1);
        }

        if (flown.Scout.Count < 2)
        {
            return null;
        }

        var left = tally.HasLeft(flown.Result.Outcome, flown.Result.StruckSurface, flown.Result.FinalState);
        var recorded = left ? tally.UntilGone(flown.Fine ?? flown.Scout) : flown.Fine ?? flown.Scout;

        double Energy(in TrajectorySample sample) =>
            0.5 * species.MassSi * sample.Velocity.LengthSquared / ElementaryCharge;

        // Before thinning, which would leave out some of the time. The velocity is taken as going
        // evenly from one point's to the next's, whose square averages (a.a + a.b + b.b) / 3: exact
        // in a uniform field, and right between two points either side of a turn, where the energies
        // at the points themselves say nothing of the ion having stopped.
        var overTime = 0.0;

        for (var k = 1; k < recorded.Count; k++)
        {
            var (a, b) = (recorded[k - 1].Velocity, recorded[k].Velocity);

            overTime += 0.5 * species.MassSi * (a.LengthSquared + Vec3.Dot(a, b) + b.LengthSquared) / 3.0
                / ElementaryCharge * (recorded[k].TimeSeconds - recorded[k - 1].TimeSeconds);
        }

        var lasted = recorded[^1].TimeSeconds - recorded[0].TimeSeconds;

        if (recorded.Count > ceiling)
        {
            recorded = RecordedFlight.Thin(recorded, ceiling);
            thinned++;
        }

        recorded = Between(recorded, ceiling);

        var points = new List<IReadOnlyList<double>>(recorded.Count);
        var energies = new List<double>(recorded.Count);
        var times = new List<double>(recorded.Count);

        foreach (var sample in recorded)
        {
            points.Add([
                sample.Position.X * 1e3,
                sample.Position.Y * 1e3,
                sample.Position.Z * 1e3,
            ]);

            energies.Add(Energy(sample));
            times.Add((bornSeconds + sample.TimeSeconds) * 1e6);
        }

        var (end, gaveUp) = left ? (PathEnd.Lost, false) : EndOf(flown.Result.Outcome, arrived);

        return new TrajectoryPath(
            points, energies, left ? DetectorTally.LeftChannel : Fate(flown.Result, arrived, tally.MissedChannelAt(flown.Result.FinalState.Position)))
        {
            End = end,
            GaveUp = gaveUp,
            Surface = tally.SurfaceOf(flown.Result.Outcome, flown.Result.FinalState.Position, flown.Result.StruckSurface),
            MeanEnergyEv = lasted > 0.0 ? overTime / lasted : null,
            TimesUs = times,

            // To nine figures, so that two species declared alike are one value whatever their charges.
            MassToChargeDa = double.Parse(
                (species.Mass().In("u") / Math.Abs(species.Charge().In("e"))).ToString("G9", System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>A record with points put in where the ion's own steps are too few to draw it by.</summary>
    /// <param name="recorded">The recorded points, each with the ion's velocity there.</param>
    /// <param name="ceiling">The most points there may be.</param>
    /// <returns>The same points in the same places, and more between them where a straight line would not do.</returns>
    /// <remarks>
    /// <para>
    /// A flight through a smooth field is exact in a handful of steps, and a line through a handful of
    /// points is not the flight: a parabola came out as three straight pieces, and an ion played along
    /// them at an even speed between the points was half a step from where it was.
    /// </para>
    /// <para>
    /// <b>Only where the two ends say what is between them.</b> A steady push takes the ion a distance that
    /// is its time by the mean of its two velocities. Where it went anywhere else something happened
    /// between the points - a collision, a cycle of the RF - and it is left as the straight line that says no more than is known.
    /// </para>
    /// </remarks>
    internal static IReadOnlyList<TrajectorySample> Between(IReadOnlyList<TrajectorySample> recorded, int ceiling)
    {
        double Side(Func<Vec3, double> axis) => recorded.Max(s => axis(s.Position)) - recorded.Min(s => axis(s.Position));

        if (recorded.Count < 2 || recorded.Count >= ceiling)
        {
            return recorded;
        }

        var tolerance = TrajectoryRecorder.ShapeFraction * Math.Max(Side(p => p.X), Math.Max(Side(p => p.Y), Side(p => p.Z)));
        var bows = new double[recorded.Count];

        for (var k = 1; k < recorded.Count; k++)
        {
            var (a, b) = (recorded[k - 1], recorded[k]);
            var lasted = b.TimeSeconds - a.TimeSeconds;

            // How far a steady push takes the ion from the straight line, at the middle; and how far from steady it was.
            var bow = lasted * (b.Velocity - a.Velocity).Length / 8.0;
            var astray = (b.Position - a.Position - ((a.Velocity + b.Velocity) * (0.5 * lasted))).Length;

            bows[k] = astray < 0.25 * bow ? bow : 0.0;
        }

        // Into how many each span is divided: its bow goes as one over the square of that.
        int Parts(double bow) => bow > tolerance ? Math.Min(MostBetween, (int)Math.Ceiling(Math.Sqrt(bow / tolerance))) : 1;

        // Coarser everywhere where there is not room for all of them, and not the first ones in full.
        while (recorded.Count + bows.Sum(b => Parts(b) - 1) > ceiling)
        {
            tolerance *= 1.5;
        }

        var filled = new List<TrajectorySample>(recorded.Count) { recorded[0] };

        for (var k = 1; k < recorded.Count; k++)
        {
            var parts = Parts(bows[k]);

            for (var n = 1; n < parts; n++)
            {
                filled.Add(At(recorded[k - 1], recorded[k], (double)n / parts));
            }

            filled.Add(recorded[k]);
        }

        return filled;
    }

    private const int MostBetween = 32;

    /// <summary>The cubic that has both points' places and velocities, which is exact for a steady push.</summary>
    private static TrajectorySample At(in TrajectorySample a, in TrajectorySample b, double f)
    {
        var lasted = b.TimeSeconds - a.TimeSeconds;
        var (f2, f3) = (f * f, f * f * f);

        return new TrajectorySample(
            a.TimeSeconds + (f * lasted),
            (a.Position * ((2.0 * f3) - (3.0 * f2) + 1.0)) + (b.Position * ((3.0 * f2) - (2.0 * f3)))
                + (a.Velocity * (lasted * (f3 - (2.0 * f2) + f))) + (b.Velocity * (lasted * (f3 - f2))),
            ((b.Position - a.Position) * (6.0 * (f - f2) / lasted))
                + (a.Velocity * ((3.0 * f2) - (4.0 * f) + 1.0)) + (b.Velocity * ((3.0 * f2) - (2.0 * f))));
    }

    /// <summary>
    /// Points a drawn path may carry, per sample asked for: one for the sample, three for the
    /// points an integrator forces (a collision, the end of a straight advance), and what the
    /// path's shape may add.
    /// </summary>
    /// <remarks>
    /// The shape's share is on top of the rest. Taken out of it, a path with a few hundred
    /// collisions would go over because its turns had been kept, and thinning drops points evenly
    /// by index, turns and collisions alike.
    /// </remarks>
    internal const int PointsPerSample = TrajectoryRecorder.PicturePoints;

    /// <summary>Which of the three ways a flight ended, and whether the calculation gave up on it.</summary>
    /// <param name="outcome">What the integrator said.</param>
    /// <param name="arrived">Whether the detector counted it.</param>
    /// <returns>The ending its mark is drawn for, and whether it is an ending of the ion's at all.</returns>
    internal static (PathEnd End, bool GaveUp) EndOf(TrajectoryOutcome outcome, bool arrived) =>
        (outcome switch
        {
            TrajectoryOutcome.StopConditionMet or TrajectoryOutcome.StruckElectrode =>
                arrived ? PathEnd.Arrived : PathEnd.Lost,
            _ => PathEnd.Unfinished,
        },
        !outcome.Completed());

    /// <summary>How an ion ended, by the name the model author wrote where there is one.</summary>
    /// <remarks>
    /// §16 asks for bundles colored by fate, and "struck rodYPlus" is a thing to move
    /// while "lost" is not - which is ACC-5's argument applied to a picture.
    /// </remarks>
    private static string Fate(TrajectoryResult result, bool arrived, string missed) => result.Outcome switch
    {
        // A strike on an electrode the model collects on is an arrival too.
        TrajectoryOutcome.StopConditionMet or TrajectoryOutcome.StruckElectrode when arrived => "arrived",
        TrajectoryOutcome.StopConditionMet => missed,
        TrajectoryOutcome.StruckElectrode => result.StruckSurface ?? "an electrode",
        _ => result.Outcome.ToString(),
    };

    /// <summary>The elementary charge, in coulombs: the transport's own constant, not a second copy.</summary>
    private const double ElementaryCharge = Einzel.Transport.IonSpecies.ElementaryChargeSi;

    /// <summary>Cells along the longest axis when extracting a volume conductor.</summary>
    internal const int VolumeCells = 48;

    /// <summary>How far to pad one axis of an electrode's box, in meters.</summary>
    /// <remarks>
    /// A fraction of the axis's own span, with a floor so a degenerate axis still gets a
    /// box with something in it: a perfectly flat electrode has zero extent one way, and
    /// zero padding there would ask for a sample box of no volume, which the extractor
    /// refuses rather than meshes.
    /// </remarks>
    private static double Pad(double span) => Math.Max(0.08 * span, 1e-6);

    /// <summary>Columns when contouring a conductor in the section plane.</summary>
    /// <remarks>
    /// Finer than the field sampling, because a conductor edge is a hard line and the eye
    /// reads a polygonal circle immediately where it forgives a polygonal equipotential.
    /// </remarks>
    private const int SectionColumns = 240;

    /// <summary>Columns when sampling the potential over the section plane.</summary>
    private const int PlaneColumns = 160;

    /// <summary>Facets around a solid of revolution.</summary>
    private const int RevolutionFacets = 48;

    /// <summary>
    /// How many pieces a printed board's edge is cut into at most, before its knots are
    /// added. Enough that a mirror's potential ramp reads as a ramp.
    /// </summary>
    private const int BoardPieces = 96;

    /// <summary>Columns the density is resampled onto before contouring.</summary>
    /// <remarks>
    /// The density solver's own grid is usually coarser than this and is what the values
    /// come from; resampling is about the smoothness of the extracted shell, not about
    /// inventing resolution the run does not have.
    /// </remarks>
    private const int DensityColumns = 160;

    /// <summary>How many decades below the peak to draw.</summary>
    /// <remarks>
    /// Three shells reach a thousandth of the peak, which is the useful extent of a
    /// packet; a fourth is mostly the numerical tail and, drawn as a solid, hides the
    /// three inside it.
    /// </remarks>
    private const int DensityShellCount = 3;

    /// <summary>How many instants of a diffusive run to look at.</summary>
    /// <remarks>
    /// Enough that the middle of the usable ones is somewhere near mid-flight whatever
    /// fraction of the run the packet survives, and few enough that the clones they cost
    /// are not worth counting.
    /// </remarks>
    private const int DensityInstants = 7;

    /// <summary>Equipotential levels drawn between the lowest and highest potential.</summary>
    private const int EquipotentialCount = 12;

    /// <summary>Levels added either side of ground inside a lower group of electrodes (<see cref="LevelValues"/>).</summary>
    private const int LowerGroupLevels = 3;

    /// <summary>Differencing step for the outward normal, in meters.</summary>
    /// <remarks>
    /// A micron: small against any electrode this platform models and large against the
    /// rounding in a signed distance built from a chain of arithmetic.
    /// </remarks>
    private const double OrientStepMeters = 1e-6;

    /// <summary>How many phases must run for an instant to have happened.</summary>
    /// <param name="model">The model, whose phases carry the timeline.</param>
    /// <param name="atSeconds">The instant, on the instrument's own clock.</param>
    /// <returns>A phase count, at least one and at most the whole sequence.</returns>
    /// <remarks>
    /// Counted rather than clamped to the end, because the phases after the one holding the
    /// instant are work whose result is discarded - and on a timed instrument each of them
    /// is minutes.
    /// </remarks>
    private static int Reaching(CompiledModel model, double atSeconds)
    {
        for (var i = 0; i < model.Phases.Count; i++)
        {
            if (atSeconds <= model.Phases[i].EndsAtSeconds)
            {
                return i + 1;
            }
        }

        return model.Phases.Count;
    }

}
