using Einzel.Commands;

namespace Einzel.Cli.Tests;

/// <summary>
/// A run's manifest and result are written as one set, so a failure part way leaves the previous
/// pair standing rather than a new manifest beside an old result.
/// </summary>
/// <remarks>
/// Each was written straight into place, the manifest before the artifacts and the result last,
/// so a failure between them left a manifest describing a run whose result was not the one beside
/// it - and a process killed mid-write left one that does not parse. Asserted on three of the four
/// run paths: ordinary trajectories, a wholly diffusive run, and a sequenced one.
/// </remarks>
public sealed class RunPairWriteTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-runpair-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("free-flight")]
    [InlineData("drift-tube-diffusion")]
    [InlineData("sequenced-uniform")]
    public void AFailedWriteLeavesThePreviousPairStanding(string example)
    {
        var project = Path.Combine(_root, example);
        Assert.Equal(0, Run("init", project).Exit);

        var model = Path.Combine(project, "models", "m.json");
        Assert.Equal(0, Run("new", model, "--from-example", example).Exit);

        Assert.Equal(0, Run("run", model).Exit);

        var manifest = Path.Combine(project, "results", "m.manifest.json");
        var result = Path.Combine(project, "results", "m.result.json");
        var manifestBefore = File.ReadAllBytes(manifest);
        var resultBefore = File.ReadAllBytes(result);

        // A different document, so a new manifest would differ from the old in its hash.
        File.AppendAllText(model, "\n");

        ArtifactFiles.Failing.Value = (phase, index) =>
        {
            if (phase == "place" && index == 1)
            {
                throw new IOException("failed on purpose");
            }
        };

        int exit;

        try
        {
            exit = Run("run", model).Exit;
        }
        finally
        {
            ArtifactFiles.Failing.Value = null;
        }

        Assert.NotEqual(0, exit);
        Assert.Equal(manifestBefore, File.ReadAllBytes(manifest));
        Assert.Equal(resultBefore, File.ReadAllBytes(result));
    }

    private static (int Exit, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
