using System.Globalization;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Solved;
using Einzel.Transport;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>
/// What a solved model's mesh contributes to a flight time's interval, or why that could
/// not be estimated.
/// </summary>
/// <param name="ResidualSi">
/// How far the flight time moved between the declared mesh and the companion solve, in
/// seconds, or null where no estimate was made.
/// </param>
/// <param name="Note">
/// The non-suppressible note that says the interval leaves the mesh out, where
/// <paramref name="ResidualSi"/> is null; null where the estimate was made.
/// </param>
/// <param name="CompanionFlightTimeSeconds">
/// The flight time through the companion solve, or NaN where none was flown.
/// </param>
public sealed record MeshEstimate(
    double? ResidualSi, ValidityWarning? Note, double CompanionFlightTimeSeconds = double.NaN)
{
    /// <summary>
    /// What the companion solve's own mesh was found to do, each message labeled as the
    /// companion's; empty where nothing was found or no estimate was made.
    /// </summary>
    public IReadOnlyList<ValidityWarning> CompanionWarnings { get; init; } = [];
}

/// <summary>
/// Puts the mesh into the interval of a result computed through a solved field (GRD-1).
/// </summary>
/// <remarks>
/// <para>
/// A convergence ladder flown through one solved field refines the integrator and holds the
/// field fixed, so its residual is the integrator's distance from its own limit <em>in that
/// field</em>. On the shipped einzel lens that printed +/- 1.5e-8 us beside a flight time
/// that doubling the mesh moves by four orders of magnitude more: the envelope carried one
/// of two error sources and read as both.
/// </para>
/// <para>
/// <b>The estimate is two-level.</b> The field is solved a second time at twice the cell
/// size - a quarter of the nodes in a plane, an eighth in a volume - and the nominal ion is
/// flown through it at the ladder's finest tolerance. The difference between the two flight
/// times is carried as the mesh component. At a nominal second order that difference is
/// three times the Richardson estimate of the declared mesh's own error, which is Roache's
/// grid convergence index for a two-grid study with its safety factor of three.
/// </para>
/// <para>
/// <b>It is an estimate and not a bound, and says so wherever it is reported.</b> Where a
/// mesh sits against the geometry can move a result as much as its size does (a face on a
/// node plane, a feature thinner than a cell), and two levels cannot see that. Measured
/// against the next real refinement on the einzel lens, whose ladder is not monotone: on
/// the shipped template it covers the movement at 12 and 24 cells per bore radius and is
/// 1.7 times short at 48; on the tutorial's focus model at 600 V it covers at 24, is 4
/// percent short at 48 and ten times short at 12. And it overstates where the coarser
/// level stops resolving a feature the declared one resolves: on the parallel-plate
/// volume example it was 0.035 us against a true error of 6.9e-7 us, which is why such a
/// companion is now declined (<see cref="UnresolvedFeature"/>).
/// </para>
/// <para>
/// <b>Where it cannot be trusted it is not printed.</b> A flight in gas is one collisional
/// history and a second mesh draws a different one; a flight that did not reach the detector
/// has no arrival time to difference; an axis already at the mesh's two-interval minimum does
/// not coarsen; a companion that cannot hold an electrode would measure the electrode's loss;
/// a companion flight that reached the detector over the ACC-4 energy-drift budget is not
/// sound enough to difference. Each of those carries <see cref="NotInIntervalCode"/> instead, naming the
/// cell size - never silence.
/// </para>
/// </remarks>
public static class MeshUncertainty
{
    /// <summary>The warning code carried where the interval leaves the mesh out.</summary>
    public const string NotInIntervalCode = "mesh.not-in-interval";

    /// <summary>The companion solve's cell size over the declared one.</summary>
    public const double CellRatio = 2.0;

    /// <summary>
    /// The confidence level an interval that carries a mesh estimate is quoted at.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ladder's own interval is quoted at one: a residual between two refinements of a
    /// contracting ladder, read as a bound. A two-level difference is not a bound - it is an
    /// estimate of how large the mesh's error is - and an estimate of an error's size is a
    /// standard uncertainty, which this surface quotes at 0.68 wherever it reports a standard
    /// error. Leaving the level at one would have the envelope claim certainty in the same
    /// record whose evidence says "not a bound".
    /// </para>
    /// <para>
    /// It is a convention and not a measured coverage. Of eight rungs checked against the
    /// next real refinement on the einzel lens the estimate covers five, which does not
    /// contradict the level and is far too few to establish it.
    /// </para>
    /// </remarks>
    public const double EstimateConfidence = 0.68;

    /// <summary>
    /// How the mesh component is measured, in the words every surface that shows it uses.
    /// </summary>
    public const string TwoLevelMeasure =
        "a two-level estimate, the same ion through a solve at twice the cell size - not a bound";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Whether any field element of the model is solved on a mesh.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>True where there is a mesh for an interval to leave out.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    public static bool HasSolvedElement(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return model.Fields.Any(f => f.Solve is not null || f.Solve3D is not null);
    }

    /// <summary>
    /// Whether a run of this model solves and flies the companion, which is what the cost
    /// estimate bills.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <returns>
    /// True for a single-description trajectory run in vacuum through at least one solved
    /// element whose mesh coarsens on every axis.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>
    /// The same conditions <see cref="Estimate"/> tests before it solves anything, so the
    /// estimate bills the companion exactly where a run would attempt it. A run can still
    /// decline afterwards - the ion did not arrive - and has then paid for nothing.
    /// </remarks>
    public static bool Attempted(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return HasSolvedElement(model)
            && !model.NeedsSequencedTransport
            && model.TransportMode != "diffusion"
            && !model.Gas.IsPresent
            && UnchangedAxis(model) is null
            && UnresolvedFeature(model) is null;
    }

    /// <summary>
    /// Names an electrode the companion solve's mesh is too coarse to resolve, or null where
    /// every electrode is resolved at twice the cell size.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <returns>A phrase naming the electrode, its size and the companion's cell, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// <b>A difference against a solve that lost a feature measures the loss, not the
    /// mesh.</b> On the parallel-plate volume example, 1 mm plates at a 1 mm cell, the 2 mm
    /// companion moved the flight time 0.035 us where refining to 0.5 mm moves it 1.1e-7 us:
    /// an interval three hundred thousand times too wide, which happened to contain the
    /// closed form because it contained nearly everything.
    /// </para>
    /// <para>
    /// The test is the volume solver's own rule for how far its multigrid hierarchy may
    /// coarsen: a conductor is resolved while the cell's largest spacing is no larger than
    /// the conductor's smallest half-extent. Asked of the companion's grid. A conductor of no
    /// thickness - a sheet - is left out, since no mesh resolves it better than another. It
    /// is a screen and not a proof: an electrode is measured by its bounding box, which a
    /// thin limb of a large outline passes.
    /// </para>
    /// </remarks>
    public static string? UnresolvedFeature(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        for (var index = 0; index < model.Fields.Count; index++)
        {
            var element = model.Fields[index];

            if (element.Solve is { } plane)
            {
                var coarse = GeometryBuilder.BuildGrid(plane with { CellSize = plane.CellSize * CellRatio });
                var spacing = Math.Max(coarse.SpacingX, coarse.SpacingY);

                foreach (var electrode in plane.Electrodes)
                {
                    if (Unresolved(electrode.CharacteristicSize, spacing))
                    {
                        return Feature(index, "solved2d", electrode.Name, electrode.CharacteristicSize, spacing);
                    }
                }
            }

            if (element.Solve3D is { } volume)
            {
                var spacing = GeometryBuilder3D.BuildGrid(Declared(volume, CellRatio)).MaximumSpacing;

                foreach (var electrode in volume.Electrodes)
                {
                    if (Unresolved(electrode.CharacteristicSize, spacing))
                    {
                        return Feature(index, "solved3d", electrode.Name, electrode.CharacteristicSize, spacing);
                    }
                }
            }
        }

        return null;
    }

    private static bool Unresolved(double halfExtent, double spacing) =>
        halfExtent > 0.0 && double.IsFinite(halfExtent) && spacing > halfExtent;

    private static string Feature(int index, string kind, string name, double halfExtent, double spacing) =>
        string.Create(
            Inv,
            $"field element {index} ({kind}): electrode '{name}' is {2.0 * halfExtent * 1e3:G4} mm across "
            + $"at its thinnest, and a solve at twice the cell size spaces its nodes {spacing * 1e3:G4} mm "
            + $"apart, more than half of that");

    /// <summary>The same model with every solved element's cell size doubled.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The companion model; analytic elements are carried over untouched.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    public static CompiledModel Coarsened(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        // The same list for the same model, by which its field is known to be the one already built.
        return model with { Fields = Coarser.GetValue(model.Fields, _ => AtCells(model, CellRatio).Fields) };
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CompiledField>, IReadOnlyList<CompiledField>> Coarser = [];

    /// <summary>The same model with every solved element's cell size multiplied.</summary>
    /// <param name="model">The validated model.</param>
    /// <param name="ratio">The new cell size over the declared one.</param>
    /// <returns>The model on the other mesh; analytic elements are carried over untouched.</returns>
    internal static CompiledModel AtCells(CompiledModel model, double ratio)
    {
        return model with { Fields = [.. model.Fields.Select(At)] };

        CompiledField At(CompiledField field) => field with
        {
            Solve = field.Solve is { } plane ? plane with { CellSize = plane.CellSize * ratio } : null,
            Solve3D = field.Solve3D is { } volume ? volume with { CellSize = volume.CellSize * ratio } : null,
            Phases = [.. field.Phases.Select(At)],
        };
    }

    /// <summary>
    /// Names a solved element and axis whose mesh a doubled cell size leaves as it was, or
    /// null where every axis of every solved element really coarsens.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <returns>A phrase naming the first axis that does not coarsen, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>
    /// Asked of the grids themselves rather than assumed from the cell sizes. Each axis
    /// rounds its interval count up to a power of two, so a doubled cell halves the count
    /// exactly - until an axis reaches the two-interval minimum, where it stays. A companion
    /// that kept one axis would difference a partly refined mesh and call the result the
    /// mesh's contribution.
    /// </remarks>
    public static string? UnchangedAxis(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        for (var index = 0; index < model.Fields.Count; index++)
        {
            var element = model.Fields[index];

            if (element.Solve is { } plane)
            {
                var fine = GeometryBuilder.BuildGrid(plane);
                var coarse = GeometryBuilder.BuildGrid(plane with { CellSize = plane.CellSize * CellRatio });

                var axis = fine.CountX == coarse.CountX ? "x" : fine.CountY == coarse.CountY ? "y" : null;

                if (axis is not null)
                {
                    return $"field element {index} (solved2d) along {axis}";
                }
            }

            if (element.Solve3D is { } volume)
            {
                var fine = GeometryBuilder3D.BuildGrid(Declared(volume, 1.0));
                var coarse = GeometryBuilder3D.BuildGrid(Declared(volume, CellRatio));

                var axis = fine.CountX == coarse.CountX ? "x"
                    : fine.CountY == coarse.CountY ? "y"
                    : fine.CountZ == coarse.CountZ ? "z"
                    : null;

                if (axis is not null)
                {
                    return $"field element {index} (solved3d) along {axis}";
                }
            }
        }

        return null;
    }

    /// <summary>Nodes the companion solve holds for each solved element, by element index.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>Element index, whether it is a volume, and the companion's node count.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>Arithmetic on the declared boxes; nothing is solved. What the cost estimate bills.</remarks>
    public static IReadOnlyList<(int Index, bool Volume, long Nodes)> CompanionNodes(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var nodes = new List<(int, bool, long)>();

        for (var index = 0; index < model.Fields.Count; index++)
        {
            var element = model.Fields[index];

            if (element.Solve is { } plane)
            {
                nodes.Add((
                    index,
                    false,
                    GeometryBuilder.BuildGrid(plane with { CellSize = plane.CellSize * CellRatio }).NodeCount));
            }
            else if (element.Solve3D is { } volume)
            {
                nodes.Add((index, true, GeometryBuilder3D.BuildGrid(Declared(volume, CellRatio)).NodeCount));
            }
        }

        return nodes;
    }

    /// <summary>
    /// Estimates the mesh's share of a flight time's interval from a companion solve at
    /// twice the cell size, or says why it could not.
    /// </summary>
    /// <param name="model">The validated model the flight was flown through.</param>
    /// <param name="launch">The nominal ion's launch state.</param>
    /// <param name="species">The ion.</param>
    /// <param name="finestSettings">The settings of the ladder's finest rung.</param>
    /// <param name="detector">The stopping surface.</param>
    /// <param name="finest">The ladder's finest flight, through the declared mesh.</param>
    /// <returns>
    /// Null for a model with no solved element, which has no mesh and is untouched;
    /// otherwise the estimate, or the note that stands in for it.
    /// </returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public static MeshEstimate? Estimate(
        CompiledModel model,
        PhaseState launch,
        IonSpecies species,
        IntegrationSettings finestSettings,
        TrajectoryStopFunction detector,
        TrajectoryResult finest) =>
        EstimateWith(model, launch, species, finestSettings, detector, finest, coarser =>
        {
            // A sharing of its own, so that a run which shares its field still holds the declared
            // mesh's for what it measures after this.
            using var apart = FieldAssembly.ShareWithin();

            return FieldAssembly.BuildReported(coarser);
        });

    /// <summary>
    /// <see cref="Estimate(CompiledModel, PhaseState, IonSpecies, IntegrationSettings, TrajectoryStopFunction, TrajectoryResult)"/>
    /// with the companion's field built by <paramref name="build"/>, so a test can hand it a
    /// companion that is unconverged, refused or does not let the ion arrive.
    /// </summary>
    internal static MeshEstimate? EstimateWith(
        CompiledModel model,
        PhaseState launch,
        IonSpecies species,
        IntegrationSettings finestSettings,
        TrajectoryStopFunction detector,
        TrajectoryResult finest,
        Func<CompiledModel, (IElectrostaticField Field, IReadOnlyList<ValidityWarning> Warnings)> build)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(finestSettings);
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentNullException.ThrowIfNull(finest);

        if (!HasSolvedElement(model))
        {
            return null;
        }

        if (model.Gas.IsPresent)
        {
            return Without(
                model,
                "the flight is one collisional history, and the same ion through a second mesh "
                + "meets different collisions, so a difference between two meshes would measure "
                + "the dice");
        }

        if (finest.Outcome != TrajectoryOutcome.StopConditionMet)
        {
            return Without(
                model,
                $"the flight ended as {finest.Outcome} rather than at the detector, so there is no "
                + "arrival time to difference between two meshes");
        }

        if (DetectorTally.OfOneIon(model, finest.Outcome, finest.FinalState.Position).Missed)
        {
            return Without(
                model,
                "the flight crossed the detector plane outside the detector's declared radius, so "
                + "it is a loss rather than an arrival and there is no arrival time to difference "
                + "between two meshes");
        }

        if (UnchangedAxis(model) is { } stuck)
        {
            return Without(
                model,
                $"a solve at twice the cell size has the same mesh as the declared one for {stuck} - "
                + "that axis is already at the two-interval minimum - so there is no coarser level "
                + "to difference against");
        }

        if (UnresolvedFeature(model) is { } lost)
        {
            return Without(
                model,
                $"{lost}, so a difference against that solve would measure the feature it lost "
                + "rather than the declared mesh's error. The declared mesh has fewer than four "
                + "cells across that electrode itself");
        }

        TrajectoryResult companion;
        IReadOnlyList<ValidityWarning> companionWarnings;

        try
        {
            var (field, warnings) = build(Coarsened(model));

            if (warnings.FirstOrDefault(w => w.Severity == WarningSeverity.ValidityViolation) is { } defect)
            {
                return Without(
                    model,
                    $"the companion solve at twice the cell size is itself in question ({defect.Code}), "
                    + "so a difference against it would not measure the mesh");
            }

            // A face two conductors share, or a grounded face a conductor lies in, sampled by
            // the companion's mesh: which side a node or an arm falls is the last bit of
            // arithmetic, so the companion's field carries a step its declared counterpart
            // may not, and a difference against it could measure that coin toss. Only
            // Qualified, so the check above lets it through; the declared mesh's own
            // instance of it is already on the result, but not the companion's.
            //
            // Not declined but carried, labeled as the companion's, with the estimate (GRD-2):
            // the shipped einzel lens carries a grounded-face finding on both its meshes, one
            // measured to move nothing, and declining on it would take the estimate from the
            // model it was built for. Every mesh finding the companion's build reports goes,
            // not only this code - a reader decides what it is worth, and cannot if it is gone.
            companionWarnings = OfTheCompanion(warnings);

            companion = TrajectoryIntegrator.Integrate(launch, species, field, finestSettings, detector);
        }
        catch (Exception refusal) when (
            refusal is Core.Errors.EinzelException or ArgumentException or InvalidOperationException)
        {
            // The companion is an auxiliary estimate: a geometry the coarser mesh cannot
            // hold must cost the run its mesh component, never the run.
            return Without(
                model,
                "the geometry could not be solved at twice the cell size "
                + $"({refusal.Message.Split('\n')[0].Trim()}), so there is no coarser level to "
                + "difference against");
        }

        if (companion.Outcome != TrajectoryOutcome.StopConditionMet)
        {
            return Without(
                model,
                $"through a solve at twice the cell size the same ion ended as {companion.Outcome} "
                + "rather than at the detector, so the two meshes disagree about whether it arrives "
                + "at all and no difference in arrival time exists. That disagreement is itself "
                + "evidence the declared mesh is too coarse for this flight");
        }

        if (DetectorTally.OfOneIon(model, companion.Outcome, companion.FinalState.Position).Missed)
        {
            return Without(
                model,
                "through a solve at twice the cell size the same ion crossed the detector plane "
                + "outside the detector's declared radius, so the two meshes disagree about whether "
                + "it arrives at all and no difference in arrival time exists");
        }

        // A model may have more than one detector plane, and a time to one is not a time to
        // another: two meshes that send the ion to different planes have no arrival time in
        // common to difference.
        if (!ReferenceEquals(
            model.DetectorPlaneAt(finest.FinalState.Position),
            model.DetectorPlaneAt(companion.FinalState.Position)))
        {
            return Without(
                model,
                "through a solve at twice the cell size the same ion arrived at a different "
                + "detector plane, so the two meshes disagree about where it arrives and no "
                + "difference in arrival time exists");
        }

        // Reaching the detector says the companion flight ended where it should, not that it
        // was integrated soundly: the integrator records its energy drift and still reports
        // StopConditionMet past the budget. The ladder checks this for every rung; a flight
        // flown beside the ladder is held to the same ACC-4 budget, or it would supply an
        // unqualified mesh component from a defective flight. NaN for a driven field, which
        // conserves no energy, and a comparison with NaN is false - no budget to fail.
        if (companion.MaximumRelativeEnergyDrift > FlightTimeStudy.EnergyDriftBudget)
        {
            return Without(
                model,
                "through a solve at twice the cell size the same ion drifted "
                + companion.MaximumRelativeEnergyDrift.ToString("G3", Inv)
                + " in relative energy, over the ACC-4 budget of "
                + FlightTimeStudy.EnergyDriftBudget.ToString("G3", Inv)
                + ", so that flight is not sound enough to difference against");
        }

        return new MeshEstimate(
            Math.Abs(companion.FlightTimeSeconds - finest.FlightTimeSeconds),
            null,
            companion.FlightTimeSeconds)
        {
            CompanionWarnings = companionWarnings,
        };
    }

    /// <summary>The note a preview carries: it flies one mesh and estimates nothing.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The note, or null for a model with no solved element.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    public static ValidityWarning? PreviewNote(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return HasSolvedElement(model)
            ? Without(
                model,
                "a preview solves one mesh and flies it once, and skips the companion solve a run "
                + "uses to estimate the mesh's share").Note
            : null;
    }

    /// <summary>
    /// The note a figure of merit carries: its interval is over the ions it flew or the fit
    /// it made, through one mesh.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The note, or null for a model with no solved element.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>
    /// The single-ion flight time beside these figures carries a mesh component; a
    /// transmission or a resolving power printed with it carries a sampling interval and
    /// nothing about the mesh, and would otherwise be read the same way. Estimating it
    /// would mean flying the whole cloud through the companion solve, which is not done.
    /// Attached wherever such a figure is made - <c>einzel run</c>'s ensemble and every
    /// figure <c>FiguresOfMerit.Measure</c> returns - so no surface that shows one shows it
    /// without this.
    /// </remarks>
    public static ValidityWarning? CloudNote(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return HasSolvedElement(model)
            ? new ValidityWarning(
                NotInIntervalCode,
                "the interval on this figure is over the ions it flew or the fit it made, and "
                + $"leaves out the mesh the field was solved on ({Cells(model)}): every ion flew "
                + "the one declared mesh, and the companion solve that puts the mesh into the "
                + "single-ion flight time's interval is not flown for this figure. Do not read the "
                + "interval as the uncertainty of the number - refine the cell size and compare",
                WarningSeverity.Qualified)
            : null;
    }

    /// <summary>What the coarser solve found of its own mesh, labeled as its and not the declared one's.</summary>
    /// <param name="warnings">What building the coarser field reported.</param>
    /// <returns>The mesh findings among them.</returns>
    internal static IReadOnlyList<ValidityWarning> OfTheCompanion(IEnumerable<ValidityWarning> warnings) =>
    [
        .. warnings
            .Where(w => w.Severity != WarningSeverity.Advisory
                && w.Code.StartsWith("mesh.", StringComparison.Ordinal))
            .Select(w => w with
            {
                Message = "in the companion solve at twice the cell size that estimates the "
                    + "mesh's share of this interval, not in the declared one: " + w.Message,
            }),
    ];

    /// <summary>
    /// The note a figure of a density carries where its field was solved: its interval is over
    /// the density's own grid.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The note, or null for a model with no solved element.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    public static ValidityWarning? DensityNote(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return HasSolvedElement(model)
            ? new ValidityWarning(
                NotInIntervalCode,
                "the interval on this figure is how far it moves on a density grid half as fine, and "
                + $"leaves out the mesh the field was solved on ({Cells(model)}), which both runs "
                + "shared. Refine the cell size and compare before reading the interval as the "
                + "uncertainty of the number",
                WarningSeverity.Qualified)
            : null;
    }

    /// <summary>
    /// The note a study, scan, optimization or boundary search carries for every evaluation
    /// it made through a solved field.
    /// </summary>
    /// <param name="model">The model as the evaluation compiled it.</param>
    /// <returns>The note, or null for a model with no solved element.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>
    /// A boundary is reported as a bracket and an optimum as the spread of its final simplex,
    /// both printed as GRD-1 intervals and both computed through one declared mesh. Nothing
    /// in a study estimates the mesh - doing so would double every evaluation's solve - so
    /// each evaluation says so, and the ledger counts how many did.
    /// </remarks>
    public static ValidityWarning? StudyNote(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return HasSolvedElement(model)
            ? new ValidityWarning(
                NotInIntervalCode,
                "every number this study reports, and every interval on one - a bracket, a "
                + "spread, a distribution - was computed through the one mesh the field was "
                + $"solved on ({Cells(model)}) and leaves that mesh's discretization error out: "
                + "no evaluation solves a second mesh to estimate it. Refine the cell size and "
                + "compare before reading an interval as the uncertainty of the number",
                WarningSeverity.Qualified)
            : null;
    }

    /// <summary>
    /// Widens a flight time's interval by the mesh component and records it in the evidence.
    /// </summary>
    /// <param name="flightTime">The flight time as the convergence ladder reported it.</param>
    /// <param name="estimate">The mesh estimate, or null for a model with no mesh.</param>
    /// <returns>
    /// The same envelope for a null estimate, to the bit; the envelope with the note for an
    /// estimate that could not be made; otherwise the envelope with its half-width the sum
    /// of the two components, quoted at <see cref="EstimateConfidence"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="flightTime"/> is null.</exception>
    /// <remarks>
    /// Summed rather than added in quadrature: both components are deterministic distances
    /// from a limit, not independent random errors, and nothing says they do not point the
    /// same way.
    /// </remarks>
    public static Measured Combine(Measured flightTime, MeshEstimate? estimate)
    {
        ArgumentNullException.ThrowIfNull(flightTime);

        if (estimate is null)
        {
            return flightTime;
        }

        if (estimate.ResidualSi is not { } mesh)
        {
            return estimate.Note is { } note ? flightTime.WithWarning(note) : flightTime;
        }

        var (value, uncertainty, evidence, warnings) = flightTime;

        if (evidence is not Evidence.Convergence convergence)
        {
            return flightTime;
        }

        var halfWidth = convergence.ResidualSi + mesh;

        return new Measured(
            value,
            UncertaintyInterval.Symmetric(
                value,
                Quantity.Si(halfWidth, value.Dimension),
                Math.Min(uncertainty.ConfidenceLevel, EstimateConfidence)),
            convergence with { MeshResidualSi = mesh, MeshMeasure = TwoLevelMeasure },
            [.. warnings, .. estimate.CompanionWarnings]);
    }

    private static MeshEstimate Without(CompiledModel model, string reason) => new(
        null,
        new ValidityWarning(
            NotInIntervalCode,
            "the interval on this flight time covers the integrator alone and leaves out the "
            + $"mesh the field was solved on ({Cells(model)}): {reason}. Discretization error is "
            + "usually the larger of the two by orders of magnitude, so do not read the interval "
            + "as the uncertainty of the number - refine the cell size and compare",
            WarningSeverity.Qualified));

    private static string Cells(CompiledModel model)
    {
        var cells = new List<string>();

        for (var index = 0; index < model.Fields.Count; index++)
        {
            var cell = model.Fields[index].Solve?.CellSize ?? model.Fields[index].Solve3D?.CellSize;

            if (cell is { } size)
            {
                cells.Add(string.Create(Inv, $"field element {index} at a {size * 1e3:G4} mm cell"));
            }
        }

        return string.Join(", ", cells);
    }

    private static Geometry3D Declared(CompiledSolvedField3D volume, double ratio) =>
        Geometry3D.Of(volume) with { CellSize = volume.CellSize * ratio };
}
