using System.Text.Json.Nodes;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;

namespace Einzel.Cli.Tests;

/// <summary>
/// A plane solve or density grid too large to solve is refused by validation at its own path,
/// and by the builder for a caller that never validated.
/// </summary>
/// <remarks>
/// Reproduced on the shipped einzel lens before the fix: at 100,000 cells across the bore radius
/// <c>validate</c> said OK to a 4,194,305 by 262,145 mesh and <c>estimate</c> priced it at
/// 574.8 MiB, the int product having wrapped; at a billion, <c>estimate</c> exited 6 as a defect
/// in the engine. The shipped lens at its declared 24 cells is the control.
/// </remarks>
public sealed class PlaneMeshLimitTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-planemesh-" + Guid.NewGuid().ToString("N"));

    public PlaneMeshLimitTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(24.0, 0)]
    [InlineData(1e5, 1)]
    [InlineData(1e9, 1)]
    public void ALensMeshTooLargeIsRefusedAtItsCellSize(double cellsPerRadius, int exitCode)
    {
        var model = JsonNode.Parse(Library.DeviceTemplates.Read("einzel-lens"))!.AsObject();
        var parameter = model["parameters"]!["cellsPerRadius"]!.AsObject();
        parameter["value"] = cellsPerRadius;
        parameter.Remove("maximum");

        var file = Path.Combine(_root, "lens.json");
        File.WriteAllText(file, model.ToJsonString());

        foreach (var verb in new[] { "validate", "estimate" })
        {
            var (exit, stdout, stderr) = verb == "estimate"
                ? Run(verb, file, "--json", "--threshold", "1e9")
                : Run(verb, file, "--json");

            Assert.True(exit == exitCode, $"{verb} exited {exit}: {stdout}{stderr}");

            if (exitCode != 0)
            {
                Assert.Contains(ErrorCodes.GridTooLarge, stdout, StringComparison.Ordinal);
                Assert.Contains("\"path\": \"/fields/0/solve/cellSize\"", stdout, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void BoundsAnInfiniteSpanApartAreRefusedAsAnExtent()
    {
        // Each bound is finite and their difference is not: 1e308 m less -1e308 m overflows. The
        // plane's rounding was asked to count the intervals across that span, which is not a
        // mesh; the extent check now refuses it before the mesh is counted.
        var model = JsonNode.Parse(Library.DeviceTemplates.Read("einzel-lens"))!.AsObject();
        var solve = model["fields"]![0]!["solve"]!.AsObject();
        solve["minX"] = new JsonObject { ["value"] = -1e308, ["unit"] = "m" };
        solve["maxX"] = new JsonObject { ["value"] = 1e308, ["unit"] = "m" };

        var file = Path.Combine(_root, "wide.json");
        File.WriteAllText(file, model.ToJsonString());

        var (exit, stdout, stderr) = Run("validate", file, "--json");

        Assert.True(exit == 1, $"validate exited {exit}: {stdout}{stderr}");
        Assert.Contains(ErrorCodes.ValueOutOfBounds, stdout, StringComparison.Ordinal);
        Assert.Contains("\"path\": \"/fields/0/solve\"", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(ErrorCodes.GridTooLarge, stdout, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(256, 128, 0)]
    [InlineData(20_000, 20_000, 1)]
    [InlineData(int.MaxValue, 8, 1)]
    public void ADensityGridTooLargeIsRefused(int intervalsX, int intervalsY, int exitCode)
    {
        // int.MaxValue was an endless loop: the doubling round-up overflowed past 2^30.
        var model = JsonNode.Parse(ExampleModels.Read("drift-tube-diffusion"))!.AsObject();
        var grid = model["transport"]!["densityGrid"]!.AsObject();
        grid["intervalsX"] = intervalsX;
        grid["intervalsY"] = intervalsY;

        var file = Path.Combine(_root, "tube.json");
        File.WriteAllText(file, model.ToJsonString());

        var (exit, stdout, stderr) = Run("validate", file, "--json");

        Assert.True(exit == exitCode, $"validate exited {exit}: {stdout}{stderr}");

        if (exitCode != 0)
        {
            Assert.Contains("\"path\": \"/transport/densityGrid\"", stdout, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheBuilderRefusesForACallerThatNeverValidated()
    {
        // A compiled solve changed after validation, as a study or a library caller might.
        var model = ModelValidator.Validate(
            Io.ModelJson.Parse(Library.DeviceTemplates.Read("einzel-lens")), null, null).Model!;
        var solve = model.Fields.First(field => field.Solve is not null).Solve! with { CellSize = 1e-12 };

        var failure = Assert.Throws<EinzelException>(() => Fields.Solved.GeometryBuilder.BuildGrid(solve));

        Assert.Equal(ErrorCodes.GridTooLarge, failure.Error.Code);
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
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
