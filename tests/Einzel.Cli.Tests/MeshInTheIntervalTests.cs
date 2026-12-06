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
        var center = lens.IndexOf("\"centre\"", StringComparison.Ordinal);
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
            "\"centrePotential\": \\{\\s*\"value\": [0-9.]+",
            "\"centrePotential\": { \"value\": 600.0");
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
    /// integrator's alone, four to five orders too narrow, and this fails.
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
        // refinement moves the answer by far more than the integrator's residual.
        Assert.True(moved > 1000.0 * integrator, $"moved {moved:G4} us against an integrator residual of {integrator:G4} us");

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
    /// On a volume solve the closed form lies inside the reported interval, and outside the
    /// integrator's share of it.
    /// </summary>
    /// <remarks>
    /// Two plates 10 mm apart at 1000 V, an ion of m/z 500 released at rest and flown 8 mm:
    /// t = sqrt(2 d m / (q E)), arithmetic the engine has no part in.
    /// </remarks>
    [Fact]
    public void AVolumeSolvesIntervalHoldsTheClosedForm()
    {
        var run = Run("plates", ExampleModels.Read("parallel-plate-gap-3d"));

        const double Dalton = 1.66053906660e-27;
        const double Charge = 1.602176634e-19;

        var exact = Math.Sqrt(2.0 * 8e-3 * 500.0 * Dalton / (Charge * (1000.0 / 10e-3))) * 1e6;
        var error = Math.Abs(run.FlightTime.Value - exact);
        var integrator = run.FlightTime.Evidence.Residual!.Value * 1e6;

        output.WriteLine(
            $"closed form {exact:G10} us, flown {run.FlightTime.Value:G10} us, error {error:G3} us; "
            + $"interval +/- {HalfWidth(run.FlightTime):G3} us of which the integrator is {integrator:G3}");

        Assert.NotNull(run.FlightTime.Evidence.MeshResidual);
        Assert.True(error > integrator, "the control: the integrator's residual alone does not reach the closed form");
        Assert.InRange(exact, run.FlightTime.Uncertainty.Lower, run.FlightTime.Uncertainty.Upper);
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
}
