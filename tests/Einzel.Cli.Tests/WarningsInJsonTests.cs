using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;

namespace Einzel.Cli.Tests;

/// <summary>A warning has one shape in <c>--json</c>, whichever verb gives it, and a choice is written as its name.</summary>
public sealed class WarningsInJsonTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-warning-json", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // A lens whose middle tube reaches the grounded wall, which every verb that solves it has to say.
    private string Lens()
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", "lens.json");
        ProjectCommands.New(path, "example", "einzel-lens", dryRun: false);

        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        document["fields"]![0]!["solve"]!["electrodes"]![1]!["maxY"]!["value"] = 20;
        File.WriteAllText(path, document.ToJsonString());

        return path;
    }

    private static (int ExitCode, string Stdout, string Stderr) Cli(params string[] args)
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

    private static JsonElement Asked(params string[] args)
    {
        var (_, stdout, _) = Cli(args);

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    // Everything called "warnings", however deep.
    private static IEnumerable<JsonElement> Warnings(JsonElement at) => at.ValueKind switch
    {
        JsonValueKind.Object => at.EnumerateObject().SelectMany(p => p.Name.EndsWith("arnings", StringComparison.Ordinal) && p.Value.ValueKind == JsonValueKind.Array
            ? p.Value.EnumerateArray() : Warnings(p.Value)),
        JsonValueKind.Array => at.EnumerateArray().SelectMany(Warnings),
        _ => [],
    };

    /// <summary>The severity is a word and whether it may be silenced is said, from every verb that warns.</summary>
    [Theory]
    [InlineData("run")]
    [InlineData("preview")]
    [InlineData("solve")]
    [InlineData("probe", "--at-mm", "0,0,0")]
    [InlineData("scan", "--parameter", "ion/massToCharge", "--from", "500", "--to", "600", "--points", "2", "--figure", "flightTime")]
    public void EveryVerbWritesAWarningTheSameWay(string verb, params string[] more)
    {
        var warnings = Warnings(Asked([verb, Lens(), .. more, "--json"])).ToList();

        Assert.NotEmpty(warnings);
        Assert.All(warnings, warning =>
        {
            Assert.Equal(["code", "message", "severity", "suppressible"], warning.EnumerateObject().Select(p => p.Name));

            var severity = Enum.Parse<WarningSeverity>(warning.GetProperty("severity").GetString()!);
            Assert.Equal(severity == WarningSeverity.Advisory, warning.GetProperty("suppressible").GetBoolean());
        });
    }

    /// <summary>A project does too, which had a wire form of its own for it.</summary>
    [Fact]
    public void AProjectDoesToo()
    {
        Lens();

        var warning = Assert.Single(Warnings(Asked("project", _root, "--json")), w => w.GetProperty("code").GetString() == "project.nothing-run");

        Assert.Equal("Provenance", warning.GetProperty("severity").GetString());
        Assert.False(warning.GetProperty("suppressible").GetBoolean());
    }

    /// <summary>An error's severity is a word too, and a number written by an older build is still read.</summary>
    [Fact]
    public void AnErrorsSeverityIsAWordAndANumberIsStillRead()
    {
        var path = Lens();
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"trajectory\"", "\"trajectry\"", StringComparison.Ordinal));

        Assert.Equal("Error", Asked("validate", path, "--json").GetProperty("errors")[0].GetProperty("severity").GetString());

        Assert.Equal(WarningSeverity.ValidityViolation, JsonSerializer.Deserialize<ValidityWarning>("""{ "code": "c", "message": "m", "severity": 2, "isSuppressible": false }""", CommandJson.Options)!.Severity);
        Assert.Equal(ErrorSeverity.Error, JsonSerializer.Deserialize<ErrorSeverity>("2", CommandJson.Options));
    }
}
