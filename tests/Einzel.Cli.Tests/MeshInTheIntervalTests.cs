using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;
using Einzel.Library;
using Einzel.Transport;
using Einzel.Transport.Integration;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The interval on a flight time through a solved field carries the mesh as well as the
/// integrator (GRD-1).
/// </summary>
/// <remarks>
/// <para>
/// A tolerance ladder flown through one solved field refines the integrator and holds the
/// field fixed. The einzel lens printed +/- 1.5e-8 us beside a flight time that doubling the
/// mesh moves by 1.07e-3 us, and nothing on the run said the mesh was not in the interval.
/// </para>
/// <para>
/// <b>No expectation here is a number this engine produced and had enshrined.</b> The lens
/// tests compare a run's interval against a real refinement made in the same test; the
/// volume test compares it against a closed form; the grid test is arithmetic on interval
/// counts.
/// </para>
/// </remarks>
public sealed class MeshInTheIntervalTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-mesh-interval", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Write(string name, string text)
    {
        var models = Path.Combine(_root, "models");
        Directory.CreateDirectory(models);

        var path = Path.Combine(models, name + ".json");
        File.WriteAllText(path, text);

        return path;
    }

    private RunOutcome Run(string name, string text)
    {
        var path = Write(name, text);

        var (run, validation) = RunCommand.Execute(
            path, new Project.ProjectLayout(_root), exportVtu: false, DateTimeOffset.UnixEpoch);

        Assert.True(validation.Valid, string.Join("; ", validation.Errors.Select(e => e.Constraint)));

        return run!;
    }

    /// <summary>Replaces exactly one match, and fails the test if the edit did not happen.</summary>
    private static string Edit(string text, string pattern, string replacement)
    {
        var regex = new Regex(pattern, RegexOptions.Singleline);

        Assert.Single(regex.Matches(text));

        return regex.Replace(text, replacement);
    }

    private static string Cells(string lens, int cellsPerRadius) => Edit(
        lens,
        "\"cellsPerRadius\": \\{\\s*\"value\": [0-9.]+",
        $"\"cellsPerRadius\": {{ \"value\": {cellsPerRadius}.0");

    /// <summary>
    /// The tutorial's focus model: the center tube carried past the grounded edge, the
    /// detector plane laid along the axis so the flight ends where the ray crosses it, and
    /// 600 V on the center tube. This is the model the 1.07e-3 us movement was measured on.
    /// </summary>
    private static string Focus(string lens)
    {
        var center = lens.IndexOf("\"center\"", StringComparison.Ordinal);
        const string Outer = "\"maxY\": { \"expression\": \"outerRadius\", \"unit\": \"mm\" }";
        var at = lens.IndexOf(Outer, center, StringComparison.Ordinal);

        Assert.True(center > 0 && at > center);

        lens = lens[..at]
            + "\"maxY\": { \"expression\": \"outerRadius + wallThickness\", \"unit\": \"mm\" }"
            + lens[(at + Outer.Length)..];

        lens = Edit(
            lens,
            "\"detector\": \\{.*?\\n  \\}",
            "\"detector\": {\n    \"planePoint\": { \"value\": [0, 0, 0], \"unit\": \"mm\" },\n"
            + "    \"normal\": { \"value\": [0, 1, 0] }\n  }");

        return Edit(
            lens,
            "\"centerPotential\": \\{\\s*\"value\": [0-9.]+",
            "\"centerPotential\": { \"value\": 600.0");
    }

    private static double HalfWidth(MeasuredJson measured) =>
        (measured.Uncertainty.Upper - measured.Uncertainty.Lower) / 2.0;

    /// <summary>
    /// The reported interval covers what a real refinement moves the flight time by, on the
    /// shipped lens and on the tutorial's focus model.
    /// </summary>
    /// <remarks>
    /// The expectation is the refinement itself, run here: the same model at twice the
    /// cells per bore radius. With the mesh component removed the interval is the
    /// integrator's alone, about three orders too narrow on the shipped lens and five on the
    /// focus model, and this fails.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLensIntervalCoversWhatDoublingTheMeshMoves(bool focus)
    {
        var lens = DeviceTemplates.Read("einzel-lens");

        if (focus)
        {
            lens = Focus(lens);
        }

        var declared = Run("declared", Cells(lens, 24));
        var refined = Run("refined", Cells(lens, 48));

        Assert.Equal("StopConditionMet", declared.Outcome);
        Assert.Equal("StopConditionMet", refined.Outcome);

        // Microseconds throughout: the envelope's own unit.
        var moved = Math.Abs(refined.FlightTime.Value - declared.FlightTime.Value);
        var halfWidth = HalfWidth(declared.FlightTime);
        var integrator = declared.FlightTime.Evidence.Residual!.Value * 1e6;
        var mesh = declared.FlightTime.Evidence.MeshResidual!.Value * 1e6;

        output.WriteLine(
            $"focus={focus}: doubling the mesh moved the flight time {moved:G4} us; interval +/- {halfWidth:G4} us "
            + $"= integrator {integrator:G4} + mesh {mesh:G4}");

        // The defect, so the test cannot pass on a model where the mesh did not matter: the
        // refinement moves the answer by far more than the integrator's residual. A hundred
        // times, not a thousand: the residual is the disagreement of the tolerance ladder's
        // rungs, a noise-floor quantity set by the last bits of the step sequence, and those
        // follow the platform's libm (Math.Pow in the step controller). On the shipped lens it
        // is 1.485e-8 us on Windows and 3.592e-8 us on Linux (CI run 47683123221) - 1,650 and
        // 682 times under the 2.45e-5 us the refinement moves, which is the same on both to
        // three figures, as is the mesh's share (3.017e-5 and 3.019e-5 us). So the mesh
        // estimate is made on both; only the floor under it moves. A hundred still means the
        // integrator alone would leave the move outside the interval by two orders.
        Assert.True(moved > 100.0 * integrator, $"moved {moved:G4} us against an integrator residual of {integrator:G4} us");

        // The claim.
        Assert.True(moved <= halfWidth, $"the mesh moved the flight time {moved:G4} us, outside +/- {halfWidth:G4} us");

        // And the evidence says which component it is, and that the two add up to the width.
        Assert.Equal("mesh", declared.FlightTime.Evidence.Dominant);
        Assert.Equal(integrator + mesh, halfWidth, halfWidth * 1e-6);

        // And that the mesh's share is an estimate, in the evidence itself and not only in
        // the terminal - while the flight time does not also claim the mesh is left out.
        Assert.Contains("not a bound", declared.FlightTime.Evidence.MeshMeasure, StringComparison.Ordinal);

        // Nor does the envelope claim certainty for an interval its own evidence calls an
        // estimate: the ladder's level of one is for the integrator's share alone.
        Assert.Equal(MeshUncertainty.EstimateConfidence, declared.FlightTime.Uncertainty.ConfidenceLevel);
        Assert.True(MeshUncertainty.EstimateConfidence < 1.0);
        Assert.DoesNotContain(declared.FlightTime.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);
    }

    /// <summary>
    /// The parallel-plate volume example with plates thick enough for the companion to hold:
    /// 4 mm plates, a 1 mm cell, so a 2 mm companion still has a cell inside each half-plate.
    /// The domain is pulled in so that a real refinement to 0.5 mm is affordable in a test,
    /// and the flight is kept 3 mm clear of each plate rather than 1 mm. At 1 mm the
    /// companion's interpolation stencil around the launch point reaches into the plate, its
    /// flight time is 3 percent out (0.88211 against 0.91046 us at 0.5 mm), and the estimate
    /// overstates the real refinement 4,600 times: safe, but a measure of the companion
    /// rather than of the declared mesh.
    /// </summary>
    private static string ThickPlates(double cellMm)
    {
        var plates = ExampleModels.Read("parallel-plate-gap-3d");

        plates = Edit(plates, "\"plateThickness\": \\{\\s*\"value\": 1.0", "\"plateThickness\": { \"value\": 4.0");
        plates = Edit(plates, "\"plateHalfWidth\": \\{\\s*\"value\": 20.0", "\"plateHalfWidth\": { \"value\": 12.0");
        plates = Edit(plates, "\"behind\": \\{\\s*\"value\": 10.0", "\"behind\": { \"value\": 4.0");
        plates = Edit(plates, "\"flightHalf\": \\{\\s*\"value\": 4.0", "\"flightHalf\": { \"value\": 2.0");

        return Edit(
            plates,
            "\"cellSize\": \\{\\s*\"value\": 1.0",
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"\"cellSize\": {{ \"value\": {cellMm:R}"));
    }

    /// <summary>
    /// On a volume solve the reported interval covers what a real refinement moves the flight
    /// time by, and the integrator's share alone does not.
    /// </summary>
    /// <remarks>
    /// The expectation is the refinement, run here: the same plates at half the cell. A
    /// first version checked the shipped example against its closed form and passed for the
    /// wrong reason - its 2 mm companion lost the 1 mm plates and inflated the interval three
    /// hundred thousand times past the mesh's real error, wide enough to hold almost anything.
    /// </remarks>
    [Fact]
    public void AVolumeSolvesIntervalCoversARealRefinement()
    {
        var declared = Run("plates", ThickPlates(1.0));
        var refined = Run("plates-refined", ThickPlates(0.5));

        Assert.Equal("StopConditionMet", declared.Outcome);
        Assert.Equal("StopConditionMet", refined.Outcome);

        var moved = Math.Abs(refined.FlightTime.Value - declared.FlightTime.Value);
        var halfWidth = HalfWidth(declared.FlightTime);
        var integrator = declared.FlightTime.Evidence.Residual!.Value * 1e6;
        var mesh = declared.FlightTime.Evidence.MeshResidual!.Value * 1e6;

        output.WriteLine(
            $"refining 1 -> 0.5 mm moved the flight time {moved:G4} us; interval +/- {halfWidth:G4} us "
            + $"= integrator {integrator:G4} + mesh {mesh:G4} (mesh over movement {mesh / moved:G3})");

        Assert.True(moved > 100.0 * integrator, $"moved {moved:G4} us against an integrator residual of {integrator:G4} us");
        Assert.True(moved <= halfWidth, $"the mesh moved the flight time {moved:G4} us, outside +/- {halfWidth:G4} us");
        Assert.DoesNotContain(declared.FlightTime.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        // And it is an estimate of the right size, not merely a wide one. At order p the
        // difference 2h -> h is (2^p - 1) C h^p and h -> h/2 is (1 - 2^-p) C h^p, a ratio of
        // 2^p: four at the nominal second order, and 2 to 8 between orders one and three.
        Assert.InRange(mesh / moved, 2.0, 8.0);
    }

    /// <summary>
    /// Where the companion's mesh cannot hold an electrode the declared mesh does, the
    /// estimate is declined and the result says so, naming the electrode.
    /// </summary>
    /// <remarks>
    /// The shipped example: 1 mm plates on a 1 mm cell, so a 2 mm companion spaces its nodes
    /// twice the plate's thickness apart. Differencing against it measured the plate it lost,
    /// 0.035 us, where refining to 0.5 mm moves the answer 1.1e-7 us.
    /// </remarks>
    [Fact]
    public void ACompanionThatLosesAnElectrodeIsNotDifferenced()
    {
        var run = Run("plates", ExampleModels.Read("parallel-plate-gap-3d"));

        var note = Assert.Single(run.FlightTime.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        output.WriteLine(note.Message);

        Assert.Null(run.FlightTime.Evidence.MeshResidual);
        Assert.Equal(1.0, run.FlightTime.Uncertainty.ConfidenceLevel);
        Assert.Contains("electrode 'lower' is 1 mm across", note.Message, StringComparison.Ordinal);
        Assert.Contains("1 mm cell", note.Message, StringComparison.Ordinal);

        var model = ModelValidator.Validate(ModelJson.Parse(ExampleModels.Read("parallel-plate-gap-3d"))).Model!;

        Assert.NotNull(MeshUncertainty.UnresolvedFeature(model));
        Assert.False(MeshUncertainty.Attempted(model));

        // The control: plates four times as thick are held, and the estimate is made.
        var thick = ModelValidator.Validate(ModelJson.Parse(ThickPlates(1.0))).Model!;

        Assert.Null(MeshUncertainty.UnresolvedFeature(thick));
        Assert.True(MeshUncertainty.Attempted(thick));
    }

    /// <summary>A model with nothing solved has no mesh, and its envelope is not touched.</summary>
    [Fact]
    public void AnAnalyticModelIsUntouched()
    {
        var text = ExampleModels.Read("accelerating-gap");
        var run = Run("gap", text);

        Assert.Null(run.FlightTime.Evidence.MeshResidual);
        Assert.Null(run.FlightTime.Evidence.MeshMeasure);
        Assert.Equal(1.0, run.FlightTime.Uncertainty.ConfidenceLevel);
        Assert.Null(run.FlightTime.Evidence.Dominant);
        Assert.DoesNotContain(run.FlightTime.Warnings, w => w.Code.StartsWith("mesh.", StringComparison.Ordinal));

        var model = ModelValidator.Validate(ModelJson.Parse(text)).Model!;

        Assert.False(MeshUncertainty.HasSolvedElement(model));
        Assert.False(MeshUncertainty.Attempted(model));

        // To the bit: no estimate is made, and combining nothing hands back the same object.
        var envelope = new Measured(
            Core.Units.Quantity.From(1.0, "us"),
            UncertaintyInterval.Symmetric(
                Core.Units.Quantity.From(1.0, "us"), Core.Units.Quantity.From(1e-9, "us"), 1.0),
            new Evidence.Convergence("integrator tolerance", 1.0, 1.0, 1e-15),
            []);

        Assert.Same(envelope, MeshUncertainty.Combine(envelope, null));
    }

    /// <summary>
    /// Twice the cell size is a different mesh on every axis - half the intervals, by the
    /// grid's own rounding - and where an axis cannot coarsen the estimate is declined.
    /// </summary>
    [Fact]
    public void TwiceTheCellIsADifferentMeshOnEveryAxisOrSaysItIsNot()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("einzel-lens"))).Model!;
        var plane = model.Fields.Single(f => f.Solve is not null).Solve!;

        var fine = Fields.Solved.GeometryBuilder.BuildGrid(plane);
        var coarse = Fields.Solved.GeometryBuilder.BuildGrid(
            MeshUncertainty.Coarsened(model).Fields.Single(f => f.Solve is not null).Solve!);

        Assert.Equal(((fine.CountX - 1) / 2) + 1, coarse.CountX);
        Assert.Equal(((fine.CountY - 1) / 2) + 1, coarse.CountY);
        Assert.Null(MeshUncertainty.UnchangedAxis(model));
        Assert.True(MeshUncertainty.Attempted(model));

        // A cell as tall as the domain: two intervals along y, the minimum, at this size and
        // at twice it. The companion would share that axis with the declared mesh.
        var squat = model with
        {
            Fields = [.. model.Fields.Select(f => f.Solve is { } s
                ? f with { Solve = s with { CellSize = s.MaxY - s.MinY } }
                : f)],
        };

        Assert.Contains("along y", MeshUncertainty.UnchangedAxis(squat), StringComparison.Ordinal);
        Assert.False(MeshUncertainty.Attempted(squat));

        // And in a volume, along the third axis alone: a box a millimeter deep at a 1 mm
        // cell is at two intervals along z at this size and at twice it, while x and y halve.
        var plates = ModelValidator.Validate(ModelJson.Parse(ThickPlates(1.0))).Model!;
        var flat = plates with
        {
            Fields = [.. plates.Fields.Select(f => f.Solve3D is { } v
                ? f with { Solve3D = v with { MinZ = -0.5e-3, MaxZ = 0.5e-3 } }
                : f)],
        };

        Assert.Null(MeshUncertainty.UnchangedAxis(plates));
        Assert.Contains("(solved3d) along z", MeshUncertainty.UnchangedAxis(flat), StringComparison.Ordinal);

        var arrived = new TrajectoryResult
        {
            FinalState = default,
            FlightTimeSeconds = 1e-6,
            Outcome = TrajectoryOutcome.StopConditionMet,
            TimeCompensation = 0.0,
            AcceptedSteps = 1,
            RejectedSteps = 0,
            FieldEvaluations = 0,
            AnalyticDriftDistance = 0.0,
            MaximumRelativeEnergyDrift = 0.0,
        };

        var declined = MeshUncertainty.Estimate(
            squat, default, IonSpecies.FromModel(squat), new IntegrationSettings(), (in PhaseState _) => 1.0, arrived);

        Assert.NotNull(declined);
        Assert.Null(declined!.ResidualSi);
        Assert.Equal(MeshUncertainty.NotInIntervalCode, declined.Note!.Code);
        Assert.Equal(WarningSeverity.Qualified, declined.Note.Severity);
        Assert.False(declined.Note.IsSuppressible);

        // It names the cell size, in millimeters.
        Assert.Contains(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(plane.MaxY - plane.MinY) * 1e3:G4} mm cell"),
            declined.Note.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the two-level difference would not measure the mesh - a flight in gas, a flight
    /// that did not arrive - the result says the interval leaves the mesh out.
    /// </summary>
    [Fact]
    public void WhereNoEstimateIsMadeTheResultSaysTheMeshIsNotInTheInterval()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("einzel-lens"))).Model!;

        var result = new TrajectoryResult
        {
            FinalState = default,
            FlightTimeSeconds = 1e-6,
            Outcome = TrajectoryOutcome.StopConditionMet,
            TimeCompensation = 0.0,
            AcceptedSteps = 1,
            RejectedSteps = 0,
            FieldEvaluations = 0,
            AnalyticDriftDistance = 0.0,
            MaximumRelativeEnergyDrift = 0.0,
        };

        var inGas = model with
        {
            Gas = model.Gas with { Model = "hardSphere", PressureSi = 0.1 },
        };

        Assert.True(inGas.Gas.IsPresent);
        Assert.False(MeshUncertainty.Attempted(inGas));

        foreach (var (subject, flight, phrase) in new[]
        {
            (inGas, result, "collisional"),
            (model, result with { Outcome = TrajectoryOutcome.StruckElectrode }, "StruckElectrode"),
        })
        {
            var estimate = MeshUncertainty.Estimate(
                subject, default, IonSpecies.FromModel(subject), new IntegrationSettings(), (in PhaseState _) => 1.0, flight);

            Assert.Null(estimate!.ResidualSi);
            Assert.Equal(MeshUncertainty.NotInIntervalCode, estimate.Note!.Code);
            Assert.Contains(phrase, estimate.Note.Message, StringComparison.Ordinal);

            // And it reaches the envelope, with the interval left as the ladder made it.
            var envelope = new Measured(
                Core.Units.Quantity.From(1.0, "us"),
                UncertaintyInterval.Symmetric(
                    Core.Units.Quantity.From(1.0, "us"), Core.Units.Quantity.From(1e-9, "us"), 1.0),
                new Evidence.Convergence("integrator tolerance", 1.0, 1.0, 1e-15),
                []);

            var (_, uncertainty, evidence, warnings) = MeshUncertainty.Combine(envelope, estimate);

            Assert.Equal(envelope.Uncertainty.WidthSi, uncertainty.WidthSi);
            Assert.Equal(envelope.Uncertainty.ConfidenceLevel, uncertainty.ConfidenceLevel);
            Assert.Null(((Evidence.Convergence)evidence).MeshResidualSi);
            Assert.Contains(warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);
        }
    }

    /// <summary>
    /// A cloud flies the declared mesh alone, so its figures say their intervals leave the
    /// mesh out - and the flight time above them, whose interval carries it, does not.
    /// </summary>
    /// <remarks>
    /// The control is an analytic cloud, which has no mesh and carries no such note.
    /// </remarks>
    [Fact]
    public void ACloudsFiguresSayTheMeshIsNotInTheirIntervals()
    {
        var trap = Edit(DeviceTemplates.Read("rectilinear-trap"), "\"ions\": 2000", "\"ions\": 120");

        var solved = Run("trap", trap);
        var analytic = Run("cloud", ExampleModels.Read("turn-around-time"));

        Assert.NotNull(solved.Ensemble);
        Assert.NotNull(analytic.Ensemble);

        Assert.NotNull(solved.FlightTime.Evidence.MeshResidual);
        Assert.DoesNotContain(solved.FlightTime.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        var note = Assert.Single(
            solved.Ensemble!.Transmission.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        Assert.Equal("Qualified", note.Severity);
        Assert.Contains("0.1 mm cell", note.Message, StringComparison.Ordinal);
        Assert.Contains(
            solved.Ensemble.ResolvingPower!.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        // A trap's confinement is a cloud figure too, and the one most likely read alone.
        Assert.Contains(
            solved.Ensemble.Confined.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        Assert.DoesNotContain(
            analytic.Ensemble!.Transmission.Warnings, w => w.Code.StartsWith("mesh.", StringComparison.Ordinal));
    }

    /// <summary>A preview skips the companion solve, and says its number leaves the mesh out.</summary>
    [Fact]
    public void APreviewSaysTheMeshIsNotInItsNumber()
    {
        var solved = PreviewCommand.Execute(Write("lens", DeviceTemplates.Read("einzel-lens")));
        var analytic = PreviewCommand.Execute(Write("gap", ExampleModels.Read("accelerating-gap")));

        Assert.Contains(solved.FlightTime.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);
        Assert.Null(solved.FlightTime.Evidence.MeshResidual);
        Assert.DoesNotContain(analytic.FlightTime.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);
    }

    /// <summary>
    /// The cost estimate bills the companion solve and its flight, at the declared solve's
    /// rate and the companion's own node count, and bills nothing where none is made.
    /// </summary>
    [Fact]
    public void TheEstimateBillsTheCompanionSolve()
    {
        var text = DeviceTemplates.Read("einzel-lens");
        var lens = EstimateCommand.Execute(Write("lens", text), calibrate: false);
        var gap = EstimateCommand.Execute(Write("gap", ExampleModels.Read("accelerating-gap")), calibrate: false);

        var model = ModelValidator.Validate(ModelJson.Parse(text)).Model!;
        var plane = model.Fields.Single(f => f.Solve is not null).Solve!;
        var fine = Fields.Solved.GeometryBuilder.BuildGrid(plane);

        // Half the intervals on each of two axes.
        long companionNodes = (((fine.CountX - 1) / 2) + 1) * (((fine.CountY - 1) / 2) + 1);

        Assert.Equal(companionNodes, Assert.Single(MeshUncertainty.CompanionNodes(model)).Nodes);

        var solve = lens.Elements.Sum(e => e.Seconds);
        var expected = (solve * companionNodes / fine.NodeCount) + lens.TrajectorySeconds;

        output.WriteLine($"solve {solve:G4} s, companion billed {lens.MeshCompanionSeconds:G4} s, total {lens.Seconds:G4} s");

        Assert.True(lens.MeshCompanionSeconds > 0.0);
        Assert.Equal(expected, lens.MeshCompanionSeconds, expected * 1e-9);
        Assert.Equal(solve + lens.TrajectorySeconds + lens.MeshCompanionSeconds, lens.Seconds, lens.Seconds * 1e-9);
        Assert.Contains("mesh's share", lens.Basis, StringComparison.Ordinal);

        Assert.Equal(0.0, gap.MeshCompanionSeconds);
        Assert.DoesNotContain("mesh's share", gap.Basis, StringComparison.Ordinal);
    }

    private static TrajectoryResult Arrived() => new()
    {
        FinalState = default,
        FlightTimeSeconds = 1e-6,
        Outcome = TrajectoryOutcome.StopConditionMet,
        TimeCompensation = 0.0,
        AcceptedSteps = 1,
        RejectedSteps = 0,
        FieldEvaluations = 0,
        AnalyticDriftDistance = 0.0,
        MaximumRelativeEnergyDrift = 0.0,
    };

    /// <summary>
    /// A companion that cannot be trusted is not differenced: one whose solve carries a
    /// validity violation, one the geometry could not be solved at, and one the ion does not
    /// reach the detector through. Each costs the result its mesh component and says so;
    /// none costs the run.
    /// </summary>
    [Fact]
    public void ACompanionThatCannotBeTrustedIsNotDifferenced()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("einzel-lens"))).Model!;

        Assert.True(MeshUncertainty.Attempted(model));

        // The ion flies away from a plane it can never reach, so a companion built from
        // nothing at all keeps it from arriving.
        var launch = new PhaseState(default, new Core.Geometry.Vec3(-1000.0, 0.0, 0.0));
        var settings = new IntegrationSettings { MaximumFlightTime = 1e-6, MaximumSteps = 10_000 };
        TrajectoryStopFunction detector = (in PhaseState state) => state.Position.X - 1.0;

        IReadOnlyList<ValidityWarning> none = [];
        var unconverged = new ValidityWarning(
            "field.not-converged", "the companion solve stopped short of its tolerance", WarningSeverity.ValidityViolation);

        var cases = new (string Name, Func<CompiledModel, (Fields.IElectrostaticField, IReadOnlyList<ValidityWarning>)> Build, string Phrase)[]
        {
            ("violation", _ => ((Fields.IElectrostaticField)Fields.FieldFreeSpace.Instance, (IReadOnlyList<ValidityWarning>)[unconverged]), "field.not-converged"),
            ("refused", _ => throw new InvalidOperationException("no mesh fits"), "could not be solved"),
            ("not arriving", _ => ((Fields.IElectrostaticField)Fields.FieldFreeSpace.Instance, none), "MaximumFlightTimeReached"),
        };

        foreach (var (name, build, phrase) in cases)
        {
            var estimate = MeshUncertainty.EstimateWith(
                model, launch, IonSpecies.FromModel(model), settings, detector, Arrived(), build);

            output.WriteLine($"{name}: {estimate?.Note?.Message}");

            Assert.NotNull(estimate);
            Assert.Null(estimate!.ResidualSi);
            Assert.Equal(MeshUncertainty.NotInIntervalCode, estimate.Note!.Code);
            Assert.Contains(phrase, estimate.Note.Message, StringComparison.Ordinal);
        }

        // The control: the same companion, clean, and arriving, IS differenced.
        TrajectoryStopFunction behind = (in PhaseState state) => state.Position.X + 1.0e-3;
        var made = MeshUncertainty.EstimateWith(
            model, launch, IonSpecies.FromModel(model), settings, behind, Arrived(),
            _ => ((Fields.IElectrostaticField)Fields.FieldFreeSpace.Instance, none));

        Assert.NotNull(made!.ResidualSi);
        Assert.Null(made.Note);

        // A companion flight that reaches the detector over the ACC-4 energy-drift budget is
        // not differenced either. The field pushes the ion while its potential says nothing
        // happened, so energy is not conserved by construction: 1 V/m over half a millimeter
        // is 5e-4 eV against the 2.6 eV of an m/z 500 ion at 1000 m/s, a drift of 2e-4.
        TrajectoryStopFunction halfway = (in PhaseState state) => state.Position.X + 0.5e-3;
        var drifted = MeshUncertainty.EstimateWith(
            model, launch, IonSpecies.FromModel(model), settings, halfway, Arrived(),
            _ => ((Fields.IElectrostaticField)new Nonconservative(1.0), none));

        output.WriteLine($"drifted: {drifted?.Note?.Message}");

        Assert.Null(drifted!.ResidualSi);
        Assert.Equal(MeshUncertainty.NotInIntervalCode, drifted.Note!.Code);
        Assert.Contains("ACC-4", drifted.Note.Message, StringComparison.Ordinal);

        // Its control: the same field held conservative, the same flight, is differenced.
        var held = MeshUncertainty.EstimateWith(
            model, launch, IonSpecies.FromModel(model), settings, halfway, Arrived(),
            _ => ((Fields.IElectrostaticField)Fields.UniformField.Create(new Core.Geometry.Vec3(1.0, 0.0, 0.0)), none));

        Assert.NotNull(held!.ResidualSi);
    }

    /// <summary>
    /// A flight that crosses the detector plane outside the detector's declared radius is a
    /// loss, not an arrival, so it is not differenced - whether it is the declared flight that
    /// misses or the companion's - and an arrival on the detector is.
    /// </summary>
    /// <remarks>
    /// Both meet the detector plane and end as StopConditionMet, so the outcome alone counts
    /// them arrived: what makes them losses is the radius, which arrived beside the mesh
    /// estimate in one merge and had no test of its own there. The detector here is the plane
    /// x = -1 mm with its normal along x, and the ion crosses it 3 mm off its center, so a
    /// radius of 1 mm misses it and one of 10 mm catches it - the control.
    /// </remarks>
    [Fact]
    public void AFlightThatMissesTheDetectorsRadiusIsNotDifferenced()
    {
        var lens = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("einzel-lens"))).Model!;

        CompiledModel Detector(double radiusM) => lens with
        {
            DetectorPoint = new Core.Geometry.Vec3(-1.0e-3, 0.0, 0.0),
            DetectorNormal = new Core.Geometry.Vec3(1.0, 0.0, 0.0),
            DetectorRadiusSi = radiusM,
        };

        // 1 us at 1000 m/s along -x reaches the plane; 3000 m/s across puts the crossing 3 mm off center.
        var launch = new PhaseState(default, new Core.Geometry.Vec3(-1000.0, 3000.0, 0.0));
        var settings = new IntegrationSettings { MaximumFlightTime = 1e-5, MaximumSteps = 10_000 };
        TrajectoryStopFunction plane = (in PhaseState state) => state.Position.X + 1.0e-3;
        IReadOnlyList<ValidityWarning> none = [];

        (Fields.IElectrostaticField, IReadOnlyList<ValidityWarning>) FreeSpace(CompiledModel _) =>
            (Fields.FieldFreeSpace.Instance, none);

        var onCenter = Arrived() with { FinalState = new PhaseState(new Core.Geometry.Vec3(-1.0e-3, 0.0, 0.0), default) };
        var offCenter = Arrived() with { FinalState = new PhaseState(new Core.Geometry.Vec3(-1.0e-3, 3.0e-3, 0.0), default) };

        // The declared flight misses: declined before any companion is solved.
        var solved = 0;
        var declared = MeshUncertainty.EstimateWith(
            Detector(1.0e-3), launch, IonSpecies.FromModel(lens), settings, plane, offCenter,
            model => { solved++; return FreeSpace(model); });

        output.WriteLine($"declared misses: {declared?.Note?.Message}");

        Assert.Null(declared!.ResidualSi);
        Assert.Equal(MeshUncertainty.NotInIntervalCode, declared.Note!.Code);
        Assert.Contains("outside the detector's declared radius", declared.Note.Message, StringComparison.Ordinal);
        Assert.Equal(0, solved);

        // The declared flight arrives on the detector and the companion's misses it.
        var companion = MeshUncertainty.EstimateWith(
            Detector(1.0e-3), launch, IonSpecies.FromModel(lens), settings, plane, onCenter, FreeSpace);

        output.WriteLine($"companion misses: {companion?.Note?.Message}");

        Assert.Null(companion!.ResidualSi);
        Assert.Equal(MeshUncertainty.NotInIntervalCode, companion.Note!.Code);
        Assert.Contains("through a solve at twice the cell size the same ion crossed the detector plane",
            companion.Note.Message, StringComparison.Ordinal);

        // The control: a radius that holds the crossing, and the same companion is differenced.
        var caught = MeshUncertainty.EstimateWith(
            Detector(10.0e-3), launch, IonSpecies.FromModel(lens), settings, plane, onCenter, FreeSpace);

        Assert.NotNull(caught!.ResidualSi);
        Assert.Null(caught.Note);
    }

    /// <summary>A uniform field whose potential is zero everywhere: the field does work the potential does not account for.</summary>
    private sealed class Nonconservative(double fieldVoltsPerMeter) : Fields.IElectrostaticField
    {
        public Core.Geometry.Vec3 ElectricFieldAt(in Core.Geometry.Vec3 position) => new(fieldVoltsPerMeter, 0.0, 0.0);

        public double PotentialAt(in Core.Geometry.Vec3 position) => 0.0;
    }

    /// <summary>
    /// What the companion's own mesh was found to do travels with the estimate, labeled as the
    /// companion's, and reaches the flight time's warnings; what is not a mesh finding stays
    /// behind, since the declared field reports it already.
    /// </summary>
    [Fact]
    public void TheCompanionsMeshFindingsTravelWithTheEstimate()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("einzel-lens"))).Model!;
        var launch = new PhaseState(default, new Core.Geometry.Vec3(-1000.0, 0.0, 0.0));
        var settings = new IntegrationSettings { MaximumFlightTime = 1e-6, MaximumSteps = 10_000 };
        TrajectoryStopFunction behind = (in PhaseState state) => state.Position.X + 0.5e-3;

        var face = new ValidityWarning(
            Fields.Solved.SharedFaceNodes.Code, "a face on a node plane", WarningSeverity.Qualified);
        var region = new ValidityWarning(
            "field.region-step", "a bounded element's potential steps", WarningSeverity.Qualified);

        var estimate = MeshUncertainty.EstimateWith(
            model, launch, IonSpecies.FromModel(model), settings, behind, Arrived(),
            _ => ((Fields.IElectrostaticField)Fields.FieldFreeSpace.Instance, (IReadOnlyList<ValidityWarning>)[face, region]));

        Assert.NotNull(estimate!.ResidualSi);

        var carried = Assert.Single(estimate.CompanionWarnings);

        Assert.Equal(Fields.Solved.SharedFaceNodes.Code, carried.Code);
        Assert.Equal(WarningSeverity.Qualified, carried.Severity);
        Assert.StartsWith("in the companion solve at twice the cell size", carried.Message, StringComparison.Ordinal);
        Assert.EndsWith("a face on a node plane", carried.Message, StringComparison.Ordinal);

        var time = Core.Units.Quantity.Si(1e-6, Core.Units.Dimension.TimeDimension);
        var ladder = new Measured(
            time,
            UncertaintyInterval.Symmetric(time, Core.Units.Quantity.Si(1e-15, Core.Units.Dimension.TimeDimension), 1.0),
            new Evidence.Convergence("integrator tolerance", 1.0, 1.0, 1e-15),
            []);

        var combined = MeshUncertainty.Combine(ladder, estimate);

        Assert.Contains(combined.Warnings, w => w == carried);
    }

    /// <summary>
    /// A figure of merit made through a solved field says its interval leaves the mesh out
    /// wherever it is made - the shell's results view builds its figures through
    /// <c>FiguresOfMerit.Measure</c>, not through the run's ensemble.
    /// </summary>
    [Fact]
    public void AFigureOfMeritMeasuredAnywhereSaysTheMeshIsNotInItsInterval()
    {
        var trap = ModelValidator.Validate(ModelJson.Parse(
            Edit(DeviceTemplates.Read("rectilinear-trap"), "\"ions\": 2000", "\"ions\": 60"))).Model!;
        var analytic = ModelValidator.Validate(ModelJson.Parse(ExampleModels.Read("turn-around-time"))).Model!;

        var transmission = FiguresOfMerit.Measure("transmission", trap);

        Assert.NotNull(transmission);
        Assert.Contains(transmission!.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        var control = FiguresOfMerit.Measure("transmission", analytic);

        Assert.NotNull(control);
        Assert.DoesNotContain(control!.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);
    }

    /// <summary>
    /// A study through a solved field says, counted per evaluation, that nothing it reports
    /// holds the mesh - a scan here, and a sweep, an optimization and a boundary search by
    /// the same evaluator.
    /// </summary>
    [Fact]
    public void AStudyThroughASolvedFieldSaysTheMeshIsNotInIt()
    {
        Write("lens", DeviceTemplates.Read("einzel-lens"));
        Write("mirror", ExampleModels.Read("single-stage-reflectron"));

        ScanOutcome Scan(string model, string parameter, string unit, double from, double to)
        {
            var path = Path.Combine(_root, "studies", model + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $$"""{ "schemaVersion": "0.1", "name": "{{model}}", "model": "../models/{{model}}.json", "figureOfMerit": "flightTime", "scan": { "parameter": "{{parameter}}", "from": {{from}}, "to": {{to}}, "unit": "{{unit}}", "points": 2 } }"""));

            return StudyCommand.Scan(path, new Project.ProjectLayout(_root));
        }

        var lens = Scan("lens", "centerPotential", "V", 490.0, 510.0);
        var gap = Scan("mirror", "turningDepth", "mm", 45.0, 55.0);

        var note = Assert.Single(lens.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);

        output.WriteLine(note.Message);

        Assert.Equal(WarningSeverity.Qualified, note.Severity);
        // On every evaluation the scan made, the nominal included, however many that is.
        Assert.Matches(@"\(on ([0-9]+) of \1 evaluations\)$", note.Message);
        Assert.DoesNotContain(gap.Warnings, w => w.Code == MeshUncertainty.NotInIntervalCode);
    }

    /// <summary>
    /// What the terminal and the report page say about a solved run's interval: its two
    /// components and which dominates, and that the mesh's share is an estimate. And the
    /// companion solve is announced before it starts.
    /// </summary>
    [Fact]
    public void TheTerminalAndTheReportSayWhatTheIntervalIsMadeOf()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;
        int code;

        int initialized;
        string path;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            initialized = Program.Main(["init", _root]);
            path = Write("lens", DeviceTemplates.Read("einzel-lens"));
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            code = Program.Main(["run", path]);
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }

        output.WriteLine(stdout.ToString());

        Assert.Equal(0, initialized);
        Assert.Equal(0, code);
        Assert.Matches("interval = integrator [0-9.E+-]+ \\+ mesh [0-9.E+-]+ us; the mesh dominates", stdout.ToString());
        Assert.Contains("solving the field again at twice the cell size", stderr.ToString(), StringComparison.Ordinal);

        var report = ReportCommand.Execute(_root);
        var flight = report.Runs.SelectMany(r => r.Numbers).Single(n => n.Name == "flight time");

        Assert.Contains("includes the mesh by a two-level estimate, not a bound", flight.Evidence, StringComparison.Ordinal);
    }

    /// <summary>
    /// The companion's flight is billed at the ladder's finest tolerance, two decades tighter
    /// than the pilot's, by the step controller's one-fifth power; a volume's companion at
    /// the volume rate; and a study's evaluation does not pay for a companion at all.
    /// </summary>
    [Fact]
    public void TheEstimateBillsTheCompanionFlightVolumeAndStudyCorrectly()
    {
        // The factor is arithmetic: (10^2)^(1/5).
        Assert.Equal(Math.Pow(100.0, 0.2), EstimateCommand.CompanionFlightFactor, 12);

        var text = DeviceTemplates.Read("einzel-lens");
        var lensPath = Write("lens", text);
        var model = ModelValidator.Validate(ModelJson.Parse(text)).Model!;
        var fine = Fields.Solved.GeometryBuilder.BuildGrid(model.Fields.Single(f => f.Solve is not null).Solve!);
        var companionNodes = Assert.Single(MeshUncertainty.CompanionNodes(model)).Nodes;

        const double PilotSeconds = 2.0;

        EstimateOutcome piloted;

        using (EstimateCommand.PilotsForTestBy(_ => new EstimateCommand.Pilot(PilotSeconds, "forced", true, 1e-6)))
        {
            piloted = EstimateCommand.Execute(lensPath, calibrate: true);
        }

        var solve = piloted.Elements.Sum(e => e.Seconds);
        var expected = (solve * companionNodes / fine.NodeCount) + (PilotSeconds * EstimateCommand.CompanionFlightFactor);

        output.WriteLine($"companion billed {piloted.MeshCompanionSeconds:G6} s against {expected:G6} s");

        Assert.Equal(PilotSeconds, piloted.TrajectorySeconds, 12);
        Assert.Equal(expected, piloted.MeshCompanionSeconds, expected * 1e-9);

        // A volume: billed at the volume rate, which is not the plane's.
        var platesText = ThickPlates(1.0);
        var platesPath = Write("plates", platesText);
        var plates = ModelValidator.Validate(ModelJson.Parse(platesText)).Model!;
        var volume = plates.Fields.Single(f => f.Solve3D is not null).Solve3D!;
        var volumeFine = Fields.Solved.GeometryBuilder3D.BuildGrid(new Fields.Solved.Geometry3D(
            volume.MinX, volume.MinY, volume.MinZ, volume.MaxX, volume.MaxY, volume.MaxZ,
            volume.CellSize, volume.Electrodes, volume.Tolerance));
        var volumeCompanion = Assert.Single(MeshUncertainty.CompanionNodes(plates));

        Assert.True(volumeCompanion.Volume);

        var costed = EstimateCommand.Execute(platesPath, calibrate: false);
        var volumeSolve = costed.Elements.Sum(e => e.Seconds);
        var volumeExpected = volumeSolve * volumeCompanion.Nodes / volumeFine.NodeCount;

        Assert.True(volumeExpected > 0.0);
        Assert.Equal(volumeExpected, costed.MeshCompanionSeconds, volumeExpected * 1e-9);

        // A study: one evaluation solves the declared mesh and flies its figure, and makes
        // no companion. With no calibration the model's own cost is its solve and its
        // companion alone, so what an evaluation costs beyond its flights is the solve and
        // the document's compilation - milliseconds - and not the companion on top.
        var studyPath = Path.Combine(_root, "studies", "lens-scan.json");
        Directory.CreateDirectory(Path.GetDirectoryName(studyPath)!);
        File.WriteAllText(
            studyPath,
            """{ "schemaVersion": "0.1", "name": "lens", "model": "../models/lens.json", "figureOfMerit": "flightTime", "scan": { "parameter": "centerPotential", "from": 490, "to": 510, "unit": "V", "points": 3 } }""");

        var single = EstimateCommand.Execute(lensPath, calibrate: false);
        var study = EstimateCommand.ForStudy(studyPath, calibrate: false);
        var beyondFlights = study.Study!.SecondsPerEvaluation - (study.Study.FlightsBilled * study.TrajectorySeconds);
        var lensSolve = single.Elements.Sum(e => e.Seconds);

        output.WriteLine(
            $"evaluation beyond its flights {beyondFlights:G4} s; solve {lensSolve:G4} s; companion {single.MeshCompanionSeconds:G4} s");

        Assert.True(single.MeshCompanionSeconds > 0.0);
        Assert.True(
            beyondFlights - lensSolve < 0.5 * single.MeshCompanionSeconds,
            $"an evaluation was billed {beyondFlights - lensSolve:G4} s beyond its solve, against a companion of {single.MeshCompanionSeconds:G4} s");

        // And the breakdown says so: the study's total leaves the companion out, so a cost
        // field naming it would not add up to the operation costed.
        Assert.Equal(0.0, study.MeshCompanionSeconds);
    }

    /// <summary>
    /// A study's memory is the declared mesh's, even where the run's own peak is the
    /// companion's: no evaluation builds the companion.
    /// </summary>
    /// <remarks>
    /// The companion sets a run's peak only on a model with many elements, since it is built on
    /// top of everything the declared ones retain. For N copies of the lens's solve the
    /// declared timeline peaks at (N-1) r + p and the companion at N r + (N-1) r' + p', with p
    /// and r what one declared solve peaks at and retains and p', r' the companion's - all
    /// arithmetic on the declaration. N is the smallest for which the companion is the larger.
    /// </remarks>
    [Fact]
    public void AStudysMemoryLeavesOutTheCompanionThatSetTheRunsPeak()
    {
        var lensText = DeviceTemplates.Read("einzel-lens");
        var lens = ModelValidator.Validate(ModelJson.Parse(lensText)).Model!;
        var plane = lens.Fields.Single(f => f.Solve is not null).Solve!;

        var declared = Fields.Solved.GeometryBuilder.Memory(plane);
        var companion = Fields.Solved.GeometryBuilder.Memory(plane with { CellSize = plane.CellSize * MeshUncertainty.CellRatio });

        var copies = 1 + (int)Math.Floor(
            (declared.PeakBytes - companion.PeakBytes - declared.RetainedBytes) / companion.RetainedBytes) + 1;

        const double Mebibyte = 1024.0 * 1024.0;

        var declaredPeak = (((copies - 1) * declared.RetainedBytes) + declared.PeakBytes) / Mebibyte;
        var companionPeak =
            ((copies * declared.RetainedBytes) + ((copies - 1) * companion.RetainedBytes) + companion.PeakBytes) / Mebibyte;

        output.WriteLine($"{copies} copies: declared {declaredPeak:G6} MiB, with the companion {companionPeak:G6} MiB");

        Assert.True(companionPeak > declaredPeak);

        var document = System.Text.Json.Nodes.JsonNode.Parse(lensText)!;
        var fields = document["fields"]!.AsArray();
        var element = fields.Single()!.ToJsonString();

        for (var copy = 1; copy < copies; copy++)
        {
            fields.Add(System.Text.Json.Nodes.JsonNode.Parse(element));
        }

        Write("many", document.ToJsonString());

        var studyPath = Path.Combine(_root, "studies", "many-scan.json");
        Directory.CreateDirectory(Path.GetDirectoryName(studyPath)!);
        File.WriteAllText(
            studyPath,
            """{ "schemaVersion": "0.1", "name": "many", "model": "../models/many.json", "figureOfMerit": "flightTime", "maxParallelism": 1, "scan": { "parameter": "centerPotential", "from": 490, "to": 510, "unit": "V", "points": 3 } }""");

        var run = EstimateCommand.Execute(Path.Combine(_root, "models", "many.json"), calibrate: false);
        var study = EstimateCommand.ForStudy(studyPath, calibrate: false);

        output.WriteLine($"run {run.MemoryMiB:G6} MiB; study, one evaluation {study.Study!.MemoryMiBPerEvaluation:G6} MiB");

        Assert.Equal(companionPeak, run.MemoryMiB, companionPeak * 1e-9);
        Assert.Equal(declaredPeak, study.Study.MemoryMiBPerEvaluation, declaredPeak * 1e-9);
    }

    /// <summary>
    /// The run's peak memory holds the companion's build on top of what the declared mesh
    /// retains, because the declared field is still live when the companion is solved.
    /// </summary>
    /// <remarks>
    /// On the shipped lens that is 0.51 + 2.18 MiB against the declared solve's own 8.59 MiB
    /// peak, so the companion does not set the run's peak - nor can it on any single-element
    /// model, since a companion holds a quarter of the nodes in a plane and an eighth in a
    /// volume while what a solve retains is a small part of what it peaks at. What is
    /// checked is that the arithmetic is the timeline's and that the peak is the larger.
    /// </remarks>
    [Fact]
    public void TheEstimatesMemoryHoldsTheCompanionOnTopOfTheDeclaredField()
    {
        var text = DeviceTemplates.Read("einzel-lens");
        var model = ModelValidator.Validate(ModelJson.Parse(text)).Model!;
        var plane = model.Fields.Single(f => f.Solve is not null).Solve!;

        var declared = Fields.Solved.GeometryBuilder.Memory(plane);
        var companion = Fields.Solved.GeometryBuilder.Memory(plane with { CellSize = plane.CellSize * MeshUncertainty.CellRatio });

        const double Mebibyte = 1024.0 * 1024.0;

        var onTop = (declared.RetainedBytes + companion.PeakBytes) / Mebibyte;
        var costed = EstimateCommand.Execute(Write("lens", text), calibrate: false);

        output.WriteLine(
            $"declared peak {declared.PeakBytes / Mebibyte:G4} MiB, retained {declared.RetainedBytes / Mebibyte:G4}, "
            + $"companion peak {companion.PeakBytes / Mebibyte:G4}; estimate {costed.MemoryMiB:G4} MiB");

        Assert.Equal(onTop, EstimateCommand.CompanionPeakMiB(model, [declared]), onTop * 1e-12);
        Assert.Equal(Math.Max(declared.PeakBytes / Mebibyte, onTop), costed.MemoryMiB, costed.MemoryMiB * 1e-9);
    }
}
