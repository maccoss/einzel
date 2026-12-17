using Einzel.Core.Errors;

namespace Einzel.Cli.Tests;

/// <summary>
/// An extension written for another engine exits with the code documented for it, 5, rather than
/// as a malformed document.
/// </summary>
/// <remarks>
/// <c>ENGINE_PIN_MISMATCH</c> was raised and the exit code for it existed, and the mapping from
/// error to exit code knew two errors: so it exited 1. Checked before any interpreter is looked
/// for, so this needs no Python.
/// </remarks>
public sealed class EnginePinExitTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-pin-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("99.0.0", (int)ExitCode.EnginePinMismatch)]
    [InlineData("0.0.1", -1)]
    public void AnExtensionForAnotherEngineExitsWithItsOwnCode(string engineMinimum, int expected)
    {
        Assert.Equal(0, Run("init", _root).Exit);
        Assert.Equal(0, Run("ext", "register", "shortest", "--project", _root).Exit);

        var manifest = Path.Combine(_root, "extensions", "shortest", "extension.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace(
            // Whatever version this build is: a version typed here broke at the next release.
            $"\"engineMinimum\": \"{Einzel.Project.EngineBuild.Version.Split('+')[0]}\"", $"\"engineMinimum\": \"{engineMinimum}\"", StringComparison.Ordinal));
        Assert.Contains(engineMinimum, File.ReadAllText(manifest), StringComparison.Ordinal);

        var model = Path.Combine(_root, "models", "quad.json");
        Assert.Equal(0, Run("new", model, "--from-template", "quadrupole").Exit);

        var study = Path.Combine(_root, "studies", "obj.json");
        Directory.CreateDirectory(Path.GetDirectoryName(study)!);
        File.WriteAllText(study, """
        {
          "model": "../models/quad.json",
          "figureOfMerit": "ext:shortest",
          "variables": [
            { "parameter": "rodRatio", "minimum": 1.05, "maximum": 1.25, "unit": "1" }
          ],
          "sense": "minimise", "algorithm": "nelderMead",
          "maximumEvaluations": 3, "ions": 5, "seed": 7
        }
        """);

        var (exit, stdout, stderr) = Run("optimise", study, "--project", _root, "--json");

        if (expected >= 0)
        {
            Assert.True(exit == expected, $"exit {exit}: {stdout}{stderr}");
            Assert.Contains(ErrorCodes.EnginePinMismatch, stdout, StringComparison.Ordinal);
        }
        else
        {
            // The control: a range this engine is in does not raise the mismatch, whatever else
            // happens (the machine may have no Python).
            Assert.DoesNotContain(ErrorCodes.EnginePinMismatch, stdout + stderr, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(ErrorCodes.RegimeInvalid, ExitCode.RegimeViolation)]
    [InlineData(ErrorCodes.ConvergenceFailed, ExitCode.ConvergenceFailure)]
    [InlineData(ErrorCodes.EnginePinMismatch, ExitCode.EnginePinMismatch)]
    [InlineData(ErrorCodes.CostGateRefused, ExitCode.CostGateRefused)]
    [InlineData(ErrorCodes.InternalError, ExitCode.InternalError)]
    [InlineData(ErrorCodes.GridTooLarge, ExitCode.ValidationFailure)]
    [InlineData(ErrorCodes.SchemaInvalid, ExitCode.ValidationFailure)]
    public void EveryCodeWithItsOwnExitGetsIt(string code, ExitCode expected)
    {
        // From review: INTERNAL_ERROR - a crashed extension, no interpreter found - exited 1, as a
        // malformed document; docs/cli.md gives it 6. A mesh too large stays on 1, as documented.
        Assert.Equal(expected, Program.ExitFor(new EinzelError { Code = code, Path = "/", Constraint = "x", Suggestion = "y" }));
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
