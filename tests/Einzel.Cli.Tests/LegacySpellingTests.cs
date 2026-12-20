// legacy-spelling: file
// These tests write documents the way they were spelled before schema 0.33, so this file
// holds the old spellings on purpose.

using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;
using Einzel.Project;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// What was written before the names were American still reads, and nothing new may be
/// written that way.
/// </summary>
/// <remarks>
/// Until schema 0.33 the model format, the command line and the stored documents were spelled
/// the British way. Renaming a key under a reader is the same event as removing a field, so
/// each old spelling is held here to reading as the present one: a model that declares an
/// earlier version, a stored manifest, an extension's manifest, a study's direction and the
/// verb. And each is held to the other half, that a document declaring 0.33 is refused the
/// old key by name, since otherwise the old spellings would go on being written.
/// </remarks>
public sealed class LegacySpellingTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-legacy-spelling", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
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

    /// <summary>A shipped template with its version set and, if asked, its keys spelled the old way.</summary>
    private static string Template(string name, string version, bool oldKeys)
    {
        var document = JsonNode.Parse(DeviceTemplates.Read(name))!.AsObject();

        document["schemaVersion"] = version;

        var text = document.ToJsonString();

        if (!oldKeys)
        {
            return text;
        }

        var respelled = text;

        foreach (var (was, now) in LegacySpelling.ModelKeys)
        {
            respelled = respelled.Replace("\"" + now + "\":", "\"" + was + "\":", StringComparison.Ordinal);
        }

        foreach (var (key, values) in LegacySpelling.ModelValues)
        {
            foreach (var (was, now) in values)
            {
                respelled = respelled.Replace(
                    "\"" + key + "\":\"" + now + "\"", "\"" + key + "\":\"" + was + "\"", StringComparison.Ordinal);
            }
        }

        // Asserted, because a replacement that matched nothing would compare a document
        // with itself.
        Assert.NotEqual(text, respelled);

        return respelled;
    }

    [Theory]
    [InlineData("quadrupole", "0.2")]
    [InlineData("quadrupole", "0.32")]
    [InlineData("segmented-quadrupole", "0.32")]
    [InlineData("astral-3d", "0.8")]
    [InlineData("orbital-trap", "0.14")]
    public void AnEarlierDocumentReadsWithItsOldKeys(string template, string version)
    {
        var now = ModelJson.Parse(Template(template, version, oldKeys: false));
        var was = ModelJson.Parse(Template(template, version, oldKeys: true));

        Assert.Equal(ModelJson.Write(now), ModelJson.Write(was));

        // And it validates, so the keys reached the electrodes and were not merely dropped.
        var (compiled, errors) = ModelValidator.Validate(was);

        Assert.Empty(errors);
        Assert.NotNull(compiled);
    }

    [Theory]
    [InlineData("quadrupole", "centreX", "centerX")]
    [InlineData("astral-3d", "tiltCentreX", "tiltCenterX")]
    public void ADocumentAtThePresentVersionIsRefusedAnOldKeyByName(string template, string was, string now)
    {
        var text = Template(template, LegacySpelling.FirstAmericanVersion, oldKeys: true);

        var refused = Assert.Throws<EinzelException>(() => ModelJson.Parse(text));

        output.WriteLine(refused.Error.Constraint);
        output.WriteLine(refused.Error.Suggestion);

        Assert.Equal(ErrorCodes.SchemaInvalid, refused.Error.Code);
        Assert.Contains("'" + was + "' is spelled '" + now + "'", refused.Error.Suggestion, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("quadrupole", "0.32", true)]
    [InlineData("quadrupole", "0.33", false)]
    public void ARoundElectrodesOldShapeReadsOnlyInAnEarlierDocument(string template, string version, bool reads)
    {
        var text = Template(template, version, oldKeys: false);
        var old = text.Replace("\"shape\":\"disk\"", "\"shape\":\"disc\"", StringComparison.Ordinal);

        Assert.NotEqual(text, old);

        var (compiled, errors) = ModelValidator.Validate(ModelJson.Parse(old));

        foreach (var error in errors)
        {
            output.WriteLine($"{error.Path}: {error.Suggestion}");
        }

        if (reads)
        {
            Assert.Empty(errors);
            Assert.NotNull(compiled);
            Assert.Equal(ModelJson.Write(ModelJson.Parse(text)), ModelJson.Write(ModelJson.Parse(old)));
        }
        else
        {
            // Refused where it is, with the new spelling: once for each of the four rods.
            Assert.Equal(4, errors.Count(e => e.Path.EndsWith("/shape", StringComparison.Ordinal)
                && e.Suggestion!.Contains("'disc' is spelled 'disk'", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void AnAuthorsOwnValueOfThatNameIsLeftAlone()
    {
        // A parameter's description may say anything, and an electrode may be called what a
        // shape used to be called: neither is the format's value.
        var document = JsonNode.Parse(Template("quadrupole", "0.32", oldKeys: true))!.AsObject();
        var electrode = First(document, "shape")!;

        electrode["name"] = "disc";

        var parsed = ModelJson.Parse(document.ToJsonString());

        Assert.Contains("\"name\": \"disc\"", ModelJson.Write(parsed), StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyADocumentFromBeforeTheNewSpellingMayUseTheOld()
    {
        Assert.Contains(LegacySpelling.FirstAmericanVersion, ModelSchema.SupportedVersions);
        Assert.False(LegacySpelling.IsBeforeAmerican(ModelSchema.CurrentVersion));
        Assert.True(LegacySpelling.IsBeforeAmerican("0.32"));
        Assert.True(LegacySpelling.IsBeforeAmerican("0.1"));
        Assert.False(LegacySpelling.IsBeforeAmerican("0.33"));

        // A version this build does not read is not an earlier one: its document is refused
        // for its version, and must not be respelled on the way to that refusal.
        Assert.False(LegacySpelling.IsBeforeAmerican("0.0"));
        Assert.False(LegacySpelling.IsBeforeAmerican(null));
    }

    [Fact]
    public void AParameterNamedTheOldWayIsAParameter()
    {
        var document = JsonNode.Parse(Template("quadrupole", "0.32", oldKeys: true))!.AsObject();

        // A parameter may be called anything, and so may what a phase sets. Neither is a key
        // of the format, so neither is respelled.
        document["parameters"]!.AsObject()["centreX"] = JsonNode.Parse("""{ "value": 1.5, "unit": "mm" }""");

        var parsed = ModelJson.Parse(document.ToJsonString());

        Assert.True(parsed.Parameters!.ContainsKey("centreX"));
        Assert.False(parsed.Parameters!.ContainsKey("centerX"));
    }

    [Fact]
    public void BothSpellingsOfOneKeyAreRefused()
    {
        var document = JsonNode.Parse(Template("quadrupole", "0.32", oldKeys: true))!;
        var electrode = First(document, "centreX")!;

        electrode["centerX"] = electrode["centreX"]!.DeepClone();

        var refused = Assert.Throws<EinzelException>(() => ModelJson.Parse(document.ToJsonString()));

        output.WriteLine(refused.Error.Constraint);

        Assert.Contains("centreX", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>The first object under a node that has a property of this name.</summary>
    private static JsonObject? First(JsonNode? node, string key)
    {
        switch (node)
        {
            case JsonObject found when found.ContainsKey(key):
                return found;

            case JsonObject parent:
                return parent.Select(p => First(p.Value, key)).FirstOrDefault(f => f is not null);

            case JsonArray items:
                return items.Select(i => First(i, key)).FirstOrDefault(f => f is not null);

            default:
                return null;
        }
    }

    [Fact]
    public void AStoredManifestReadsWhicheverWayItWasWritten()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        var model = Path.Combine(_root, "models", "reflectron.json");

        Assert.Equal(0, Cli("run", model, "--project", _root, "--progress", "0").ExitCode);

        var manifest = Directory
            .EnumerateFiles(Path.Combine(_root, "results"), "*.manifest.json")
            .Single();

        var text = File.ReadAllText(manifest);
        var old = text.Replace("\"solverBehaviorVersion\"", "\"solverBehaviourVersion\"", StringComparison.Ordinal);

        Assert.NotEqual(text, old);

        var read = RunManifest.FromJson(old);

        Assert.NotNull(read);
        Assert.Equal(RunManifest.FromJson(text)!.SolverBehaviorVersion, read.SolverBehaviorVersion);

        // And through the command that reads it: the run still stands.
        File.WriteAllText(manifest, old);

        var verified = Cli("verify", "--project", _root, "--json");

        output.WriteLine(verified.Stdout.Trim());

        Assert.Equal(0, verified.ExitCode);
    }

    [Fact]
    public void AnExtensionsManifestReadsWithTheOldKey()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);
        Assert.Equal(0, Cli("ext", "register", "kept", "--project", _root).ExitCode);

        var manifest = Directory
            .EnumerateFiles(Path.Combine(_root, "extensions"), "*.json", SearchOption.AllDirectories)
            .Single();

        var text = File.ReadAllText(manifest);
        var old = text.Replace("\"license\"", "\"licence\"", StringComparison.Ordinal);

        Assert.NotEqual(text, old);

        File.WriteAllText(manifest, old);

        var listed = Cli("ext", "list", "--project", _root, "--json");

        Assert.Equal(0, listed.ExitCode);
        Assert.Equal("Apache-2.0", JsonNode.Parse(listed.Stdout)!["extensions"]![0]!["license"]?.GetValue<string>());
    }

    [Theory]
    [InlineData("optimize", "minimize")]
    [InlineData("optimise", "minimise")]
    [InlineData("optimise", "maximise")]
    public void TheOldVerbAndTheOldDirectionStillWork(string verb, string sense)
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        var studies = Path.Combine(_root, "studies");

        Directory.CreateDirectory(studies);

        var study = Path.Combine(studies, "focus.json");

        File.WriteAllText(study, $$"""
            {
              "name": "energy-focus",
              "model": "../models/reflectron.json",
              "figureOfMerit": "flightTime",
              "sense": "{{sense}}",
              "variables": [
                { "parameter": "capPotential", "minimum": 4.2, "maximum": 4.4, "unit": "kV" }
              ],
              "algorithm": "nelderMead",
              "maximumEvaluations": 6
            }
            """);

        var ran = Cli(verb, study, "--project", _root, "--json");

        output.WriteLine(ran.Stderr.Trim());

        using var document = JsonDocument.Parse(ran.Stdout);

        var expected = sense.StartsWith("max", StringComparison.Ordinal) ? "Maximize" : "Minimize";

        Assert.Equal(expected, document.RootElement.GetProperty("sense").GetString());
    }

    [Fact]
    public void TheOldVerbIsNotAdvertised()
    {
        var help = Cli("--help").Stdout;

        Assert.Contains("optimize", help, StringComparison.Ordinal);
        Assert.DoesNotContain("optimise", help, StringComparison.Ordinal);
    }
}
