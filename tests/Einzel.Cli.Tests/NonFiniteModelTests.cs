using System.Text.Json.Nodes;
using Einzel.Commands;

namespace Einzel.Cli.Tests;

/// <summary>
/// A model whose expression is not a finite number is refused by <c>einzel validate</c>, at the
/// path of the expression.
/// </summary>
/// <remarks>
/// The free-flight example with its acceleration potential written as
/// <c>volts * gap / gap</c>, <c>gap</c> declared zero: before the fix <c>validate</c> said OK and
/// <c>einzel run</c> had not finished after five minutes. The control is the same model with
/// <c>gap</c> at one millimeter, which must still validate.
/// </remarks>
public sealed class NonFiniteModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-nonfinite-" + Guid.NewGuid().ToString("N"));

    public NonFiniteModelTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(0.0, 1, "/source/accelerationPotential")]
    [InlineData(1.0, 0, null)]
    public void AnExpressionThatIsNotFiniteFailsValidationAtItsPath(double gapMm, int exitCode, string? path)
    {
        var model = JsonNode.Parse(ExampleModels.Read("free-flight"))!.AsObject();
        model["schemaVersion"] = Einzel.Core.Model.ModelSchema.CurrentVersion;
        model["parameters"] = new JsonObject
        {
            ["volts"] = new JsonObject { ["value"] = 4000, ["unit"] = "V" },
            ["gap"] = new JsonObject { ["value"] = gapMm, ["unit"] = "mm" },
        };
        model["source"]!["accelerationPotential"] = new JsonObject
        {
            ["value"] = 0, ["unit"] = "V", ["expression"] = "volts * gap / gap",
        };

        var file = Path.Combine(_root, "model.json");
        File.WriteAllText(file, model.ToJsonString());

        var (exit, stdout, _) = Run("validate", file, "--json");

        Assert.Equal(exitCode, exit);

        if (path is not null)
        {
            Assert.Contains($"\"path\": \"{path}\"", stdout, StringComparison.Ordinal);
            Assert.Contains("VALUE_OUT_OF_BOUNDS", stdout, StringComparison.Ordinal);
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
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
