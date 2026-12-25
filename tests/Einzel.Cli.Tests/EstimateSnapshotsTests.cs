using Einzel.Commands;
using Einzel.Core.Errors;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The diffusive working set and its recorded instants are billed wherever a run steps a
/// density, and only there.
/// </summary>
/// <remarks>
/// <para>
/// <b>Asked of every mode the run uses, not the model's own.</b> A trajectory model whose
/// sequence enters a diffusive phase steps a density there, through the same arrays a wholly
/// diffusive run holds; routing the estimate on the model's own mode billed it nothing, and
/// <c>--snapshots</c> changed nothing.
/// </para>
/// <para>
/// <b>Refused where it cannot apply.</b> A recorded instant is a copy of a density, so a run that
/// steps none records none; accepting the option and billing nothing would let a caller believe
/// an animation of a trajectory model had been costed.
/// </para>
/// </remarks>
public sealed class EstimateSnapshotsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-estimate-snapshots", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Model(string kind, int intervals = 64)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, kind + ".json");

        File.WriteAllText(path, RunMemoryCases.Document(kind, intervals));

        return path;
    }

    /// <summary>
    /// A trajectory model that enters a diffusive phase is billed the density's working set, and
    /// a recorded instant on top of it.
    /// </summary>
    [Fact]
    public void ATrajectoryModelEnteringADiffusivePhaseIsBilledItsDensity()
    {
        const int Intervals = 64;
        var nodes = (Intervals + 1.0) * (Intervals + 1.0);

        var entered = Model("tube-entered", Intervals);
        var plain = Model("tube-plain", Intervals);

        var bytes = (string path, int snapshots) =>
            EstimateCommand.Execute(path, calibrate: false, snapshots: snapshots).MemoryMiB * 1024.0 * 1024.0;

        var enteredPerNode = bytes(entered, 0) / nodes;
        var plainPerNode = bytes(plain, 0) / nodes;
        var perInstant = (bytes(entered, 60) - bytes(entered, 0)) / nodes / 60.0;

        output.WriteLine(
            $"entered {enteredPerNode:F2} B/node, the diffusive tube {plainPerNode:F2}; each instant {perInstant:F3}");

        Assert.Equal(plainPerNode, enteredPerNode, 6);
        Assert.Equal(sizeof(double), perInstant, 6);
    }

    /// <summary>
    /// A continuous beam is billed its shape: one more density over the grid, held for the run.
    /// </summary>
    [Fact]
    public void ABeamIsBilledItsShape()
    {
        const int Intervals = 64;
        var nodes = (Intervals + 1.0) * (Intervals + 1.0);

        var plain = Model("tube-plain", Intervals);
        var fed = Path.Combine(_root, "tube-fed.json");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(plain))!;

        document["schemaVersion"] = "0.17";
        document["source"]!["cloud"]!["rate"] =
            new System.Text.Json.Nodes.JsonObject { ["value"] = 1e7, ["unit"] = "1/s" };
        File.WriteAllText(fed, document.ToJsonString());

        var bytes = (string path) =>
            EstimateCommand.Execute(path, calibrate: false).MemoryMiB * 1024.0 * 1024.0;

        Assert.Equal(sizeof(double), (bytes(fed) - bytes(plain)) / nodes, 6);
    }

    /// <summary>
    /// <c>--snapshots</c> on a run that steps no density is refused by name, through the command
    /// and through the CLI.
    /// </summary>
    [Fact]
    public void RecordedInstantsAreRefusedForARunThatStepsNoDensity()
    {
        var trajectory = Model("tube-plain");

        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(trajectory))!;

        document["transport"]!["mode"] = "trajectory";
        File.WriteAllText(trajectory, document.ToJsonString());

        var refused = Assert.Throws<EinzelException>(
            () => EstimateCommand.Execute(trajectory, calibrate: false, snapshots: 3));

        output.WriteLine(refused.Error.ToString());

        Assert.Equal(ErrorCodes.SchemaInvalid, refused.Error.Code);
        Assert.Equal("/args/--snapshots", refused.Error.Path);
        Assert.Contains("no diffusive mode", refused.Error.Constraint, StringComparison.Ordinal);

        // None asked for is the ordinary estimate.
        Assert.True(EstimateCommand.Execute(trajectory, calibrate: false).MemoryMiB >= 0.0);

        var (exit, _, stderr) = Run("estimate", trajectory, "--snapshots", "3", "--no-calibrate");

        output.WriteLine($"exit {exit}: {stderr.Trim()}");

        Assert.Equal(1, exit);
        Assert.Contains("no diffusive mode", stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>--snapshots</c> named without a number is refused by name, not read as none and billed
    /// as nothing.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SnapshotsWithoutANumberAreRefused(bool followedByAnotherFlag)
    {
        var model = Model("tube-plain");

        // Followed by --json, the refusal is the JSON on stdout; alone, prose on stderr.
        var (exit, stdout, stderr) = followedByAnotherFlag
            ? Run("estimate", model, "--no-calibrate", "--snapshots", "--json")
            : Run("estimate", model, "--no-calibrate", "--snapshots");
        var said = followedByAnotherFlag ? stdout : stderr;

        output.WriteLine($"exit {exit}: {said.Trim()}");

        // The command line's own reader refuses a value flag given no value, at the flag, before
        // the estimate reads it.
        Assert.Equal(1, exit);
        Assert.Contains("--snapshots takes a value, and none was given", said, StringComparison.Ordinal);
        Assert.Contains("/args/--snapshots", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A mixture walked through a timeline does record instants, and is billed a copy a species
    /// and one more for each: the populations copied at the instant, and their sum.
    /// </summary>
    /// <remarks>
    /// The expectation is arithmetic on the grid: the difference between an estimate with
    /// instants and one without is instants x (species + 1) x 8 bytes a node.
    /// </remarks>
    [Fact]
    public void RecordedInstantsAreBilledForAMixtureWalkedThroughATimeline()
    {
        var path = Model("tube-mixture");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;

        document["sequence"] = System.Text.Json.Nodes.JsonNode.Parse("""
            [ { "name": "first", "duration": { "value": 2, "unit": "us" }, "mode": "diffusion" },
              { "name": "second", "duration": { "value": 2, "unit": "us" }, "mode": "diffusion" } ]
            """);

        var sequenced = Path.Combine(_root, "tube-mixture-sequenced.json");

        File.WriteAllText(sequenced, document.ToJsonString());

        var none = EstimateCommand.Execute(sequenced, calibrate: false);
        var three = EstimateCommand.Execute(sequenced, calibrate: false, snapshots: 3);

        var model = Core.Model.ModelValidator.Validate(Io.ModelJson.Parse(File.ReadAllText(sequenced)), null, _root).Model!;
        var grid = DiffusionRun.GridFor(model);
        var expected = 3.0 * (model.Species.Count + 1) * sizeof(double) * grid.NodeCount / (1024.0 * 1024.0);

        output.WriteLine($"{model.Species.Count} species, {grid.NodeCount} nodes: {three.MemoryMiB - none.MemoryMiB:F4} MiB for three instants against {expected:F4}");

        Assert.Equal(2, model.Species.Count);
        Assert.Equal(expected, three.MemoryMiB - none.MemoryMiB, 6);
    }

    /// <summary>A mixture with no timeline is billed for its instants as one with a timeline is: a copy a species, and their sum.</summary>
    [Fact]
    public void RecordedInstantsAreBilledForAMixtureWithNoTimeline()
    {
        var mixture = Model("tube-mixture");
        var none = EstimateCommand.Execute(mixture, calibrate: false);
        var two = EstimateCommand.Execute(mixture, calibrate: false, snapshots: 2);

        var model = Core.Model.ModelValidator.Validate(Io.ModelJson.Parse(File.ReadAllText(mixture)), null, _root).Model!;
        var expected = 2.0 * (model.Species.Count + 1) * sizeof(double) * DiffusionRun.GridFor(model).NodeCount / (1024.0 * 1024.0);

        Assert.False(model.NeedsSequencedTransport);
        Assert.Equal(expected, two.MemoryMiB - none.MemoryMiB, 6);
    }

    /// <summary>
    /// A study is refused a number of instants because it records none, and refused what is not a
    /// number because it is not one - the number parsed first, so <c>00</c> is read as none - and
    /// either way told to leave the flag out.
    /// </summary>
    /// <param name="instants">What follows the flag.</param>
    /// <param name="says">What the refusal says.</param>
    [Theory]
    [InlineData("3", "a study records none")]
    [InlineData("three", "'three' is not one")]
    public void AStudyIsRefusedSnapshotsWhateverTheyAre(string instants, string says)
    {
        Directory.CreateDirectory(_root);

        var study = Path.Combine(_root, "study.json");

        File.WriteAllText(study, """{ "schemaVersion": "0.1", "model": "model.json", "figureOfMerit": "transitTime" }""");

        var (exit, _, stderr) = Run("estimate", study, "--snapshots", instants);

        output.WriteLine($"exit {exit}: {stderr.Trim()}");

        Assert.Equal(1, exit);
        Assert.Contains(says, stderr, StringComparison.Ordinal);
        Assert.Contains("leave out --snapshots", stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// A bare <c>--snapshots</c> on a study is told to leave the flag out, as every other refusal of
    /// it on a study is - not to give it a value, which would only be refused next.
    /// </summary>
    /// <remarks>
    /// After the command line's own reader took the case, a bare flag on a study was told to give it
    /// a value, and the study's sentence lived in a branch nothing reached. The reader now asks, but
    /// only of an argument that can name a file, and the asking cannot throw.
    /// </remarks>
    /// <param name="followedByAnotherFlag">Whether another flag follows it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABareSnapshotsOnAStudyIsToldToLeaveItOut(bool followedByAnotherFlag)
    {
        Directory.CreateDirectory(_root);

        var study = Path.Combine(_root, "study.json");

        File.WriteAllText(study, """{ "schemaVersion": "0.1", "model": "model.json", "figureOfMerit": "transitTime" }""");

        var (exit, _, stderr) = followedByAnotherFlag
            ? Run("estimate", study, "--snapshots", "--no-calibrate")
            : Run("estimate", study, "--snapshots");

        output.WriteLine($"exit {exit}: {stderr.Trim()}");

        Assert.Equal(1, exit);
        Assert.Contains("/args/--snapshots", stderr, StringComparison.Ordinal);
        Assert.Contains("leave out --snapshots: a study records no instants", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("give --snapshots its value", stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// A model argument that names no file - empty, spaces, a NUL - is refused as that argument,
    /// exit 1, whatever else the command line says: the flags are read without opening it.
    /// </summary>
    /// <remarks>
    /// Telling a study from a model inside the flag reader parsed the file there, and an empty or NUL
    /// path threw out of it as an internal error, exit 6. A blank argument is now the refusal, and a
    /// NUL in a path makes it no study rather than a throw.
    /// </remarks>
    /// <param name="argument">The model argument.</param>
    /// <param name="refusedAt">Where the refusal is located.</param>
    [Theory]
    [InlineData("", "/args/0")]
    [InlineData("   ", "/args/0")]
    [InlineData("a\0b.json", "/args/--snapshots")]
    public void AnArgumentThatNamesNoFileIsRefusedAsTheArgument(string argument, string refusedAt)
    {
        var (exit, _, stderr) = Run("estimate", argument, "--snapshots");

        output.WriteLine($"exit {exit}: {stderr.Trim()}");

        Assert.Equal(1, exit);
        Assert.Contains($"at {refusedAt}:", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("INTERNAL", stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// Under <c>--json</c> every refusal of <c>--snapshots</c> is an AGT-3 error on stdout, located at
    /// the flag - the CLI's own and the estimate's alike.
    /// </summary>
    [Theory]
    [InlineData("three", "takes a whole number")]
    [InlineData("3", "no diffusive mode")]
    public void ARefusalOfSnapshotsIsJsonUnderJson(string instants, string says)
    {
        var model = Model("tube-plain");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(model))!;

        document["transport"]!["mode"] = "trajectory";
        File.WriteAllText(model, document.ToJsonString());

        var (exit, stdout, _) = Run("estimate", model, "--no-calibrate", "--snapshots", instants, "--json");

        output.WriteLine($"exit {exit}: {stdout.Trim()}");

        Assert.Equal(1, exit);

        var error = System.Text.Json.Nodes.JsonNode.Parse(stdout)!["errors"]![0]!;

        Assert.Equal("/args/--snapshots", error["path"]!.GetValue<string>());
        Assert.Contains(says, error["constraint"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>A study asked for no recorded instants is asked for what a study records, and runs.</summary>
    /// <remarks>
    /// The number is what is asked, not its spelling: <c>00</c> is none as well as <c>0</c> is, and
    /// one instant is refused.
    /// </remarks>
    /// <param name="instants">What follows the flag.</param>
    /// <param name="refused">Whether the study is refused for it.</param>
    [Theory]
    [InlineData("0", false)]
    [InlineData("00", false)]
    [InlineData("1", true)]
    public void AStudyAskedForNoInstantsIsEstimated(string instants, bool refused)
    {
        var model = Model("tube-plain");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(model))!;

        document["parameters"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "spare": { "value": 1.0, "unit": "mm" } }""");
        File.WriteAllText(model, document.ToJsonString());

        var study = Path.Combine(_root, "study.json");

        File.WriteAllText(study, $$"""
            { "schemaVersion": "0.1", "name": "zero", "model": "{{Path.GetFileName(model)}}",
              "figureOfMerit": "transitTime", "ions": 9,
              "scan": { "parameter": "spare", "from": 1.0, "to": 2.0, "unit": "mm", "points": 3 } }
            """);

        var (exit, _, stderr) = Run("estimate", study, "--no-calibrate", "--snapshots", instants);

        output.WriteLine($"exit {exit}: {stderr.Trim()}");

        if (refused)
        {
            Assert.Equal(1, exit);
            Assert.Contains("a study records none", stderr, StringComparison.Ordinal);
        }
        else
        {
            Assert.NotEqual(1, exit);
        }
    }

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var exitCode = Program.Main(args);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
