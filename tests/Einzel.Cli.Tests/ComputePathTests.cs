using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Compute;
using Einzel.Fields;
using Einzel.Fields.Solved;
using Einzel.Project;

namespace Einzel.Cli.Tests;

/// <summary>
/// A result says what its fields were computed on, and says the same thing otherwise (PRJ-3, CMP-1).
/// </summary>
public sealed class ComputePathTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-compute-").FullName;

    [Fact]
    public void AManifestNamesTheCardWhereOneTookPartAndTheNumbersAreTheSame()
    {
        var (model, project) = Gap();
        var when = DateTimeOffset.UnixEpoch;

        RunOutcome On(GraphicsCard? card, out string path)
        {
            CardSolve.ForTest.Value = new CardSolve.Forced(card);

            var run = RunCommand.Execute(model, project, exportVtu: false, when).Run!;

            path = Manifest(project).ComputePath;

            return run;
        }

        var reference = On(null, out var onProcessor);
        var answer = On(GraphicsCard.StandIn(), out var onCard);

        Assert.Equal("scalar", onProcessor);
        Assert.Equal("scalar; finest level of volume solves on stand-in", onCard);
        Assert.Equal(reference.FlightTime.Value, answer.FlightTime.Value);
    }

    [Fact]
    public void AStudysManifestNamesItToo()
    {
        var (model, project) = Gap();

        CardSolve.ForTest.Value = new CardSolve.Forced(GraphicsCard.StandIn());

        var parameter = StudyCommand.Choices(model).Parameters[0];

        StudyCommand.Scan(
            model,
            new ScanRequest(parameter.Name, parameter.Value, parameter.Value * 1.01, "flightTime", Points: 2),
            project);

        Assert.Equal("scalar; finest level of volume solves on stand-in", Manifest(project).ComputePath);
    }

    [Fact]
    public void SolveNamesTheDeviceOfEachElement()
    {
        var (model, _) = Gap();

        CardSolve.ForTest.Value = new CardSolve.Forced(GraphicsCard.StandIn());
        Assert.All(SolveCommand.Execute(model).Elements, element => Assert.Equal("stand-in", element.Device));

        CardSolve.ForTest.Value = new CardSolve.Forced(null);
        Assert.All(SolveCommand.Execute(model).Elements, element => Assert.Null(element.Device));
    }

    [Fact]
    public void AskingWithNoLedgerOpenIsAnErrorAndNotAnAnswer() =>
        Assert.Throws<InvalidOperationException>(() => ComputeLedger.Path);

    [Fact]
    public void DoctorSaysWhatIsDoneWithACardAndHavingNoneIsNotAFault()
    {
        var check = ProjectCommands.Doctor(null).Checks.Single(c => c.Check == "graphics card");

        Assert.True(check.Ok);
        Assert.Matches("used for volume meshes of|not used|none found", check.Detail);
    }

    [Fact]
    public void DoctorTellsOfEachCheckAsItIsMadeAndInTheOrderItReturnsThem()
    {
        var told = new List<DoctorCheck>();

        var outcome = ProjectCommands.Doctor(_root, made: told.Add);

        Assert.Equal(outcome.Checks, told);
        Assert.Equal("engine", told[0].Check);
    }

    [Fact]
    public void DoctorChecksTheCardOnlyWhenAsked()
    {
        if (!CardSolve.Allowed || GraphicsCard.Preferred is null)
        {
            return;
        }

        // Another test here may have checked it already, so only the asking one is held to words.
        var asked = ProjectCommands.Doctor(null, checkCard: true).Checks.Single(c => c.Check == "graphics card");

        Assert.Contains("passed its check", asked.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("--check-card", asked.Detail, StringComparison.Ordinal);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        CardSolve.ForTest.Value = null;
        Directory.Delete(_root, recursive: true);
    }

    private static RunManifest Manifest(ProjectLayout project) =>
        RunManifest.FromJson(File.ReadAllText(
            new DirectoryInfo(project.Results).GetFiles("*.manifest.json").MaxBy(f => f.LastWriteTimeUtc)!.FullName))!;

    /// <summary>
    /// A project holding the plate gap on a mesh four times coarser each way: the stand-in is slow,
    /// and nothing here is about the field's accuracy.
    /// </summary>
    private (string Model, ProjectLayout Project) Gap()
    {
        var project = new ProjectLayout(_root);

        Directory.CreateDirectory(project.Models);

        var model = Path.Combine(project.Models, "gap.json");

        var document = JsonNode.Parse(ExampleModels.Read("parallel-plate-gap-3d"))!;
        var solve = document["fields"]!.AsArray().Single()!["solve3d"]!;

        solve["cellSize"]!["value"] = 4.0;
        solve["tolerance"] = 1e-6;
        File.WriteAllText(model, document.ToJsonString());

        return (model, project);
    }
}
