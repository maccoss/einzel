using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Fields;
using Einzel.Io;

namespace Einzel.Cli.Tests;

/// <summary>
/// A picture, a preview or a comparison of a density model says what the run behind it says, and is
/// of the ions the model declares.
/// </summary>
public sealed class DrawnRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-drawn").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_root, name + ".json");
        File.WriteAllText(path, text);

        return path;
    }

    private static string Tube() => ExampleModels.Read("drift-tube-diffusion");

    /// <summary>The drift tube with a light fast ion and a heavy slow one in place of its own.</summary>
    private static string Mixture()
    {
        var model = JsonNode.Parse(Tube())!.AsObject();
        model.Remove("ion");
        model["schemaVersion"] = "0.34";
        model["source"]!["cloud"]!.AsObject().Remove("population");
        model["source"]!["cloud"]!.AsObject().Remove("ions");
        model["transport"]!.AsObject().Remove("mobility");
        model["transport"]!["maximumFlightTime"]!["value"] = 100;

        JsonNode Ion(string name, double mass, double mobility) => JsonNode.Parse(FormattableString.Invariant(
            $$"""
            { "name": "{{name}}", "massToCharge": { "value": {{mass}}, "unit": "Da" }, "chargeNumber": 1, "population": 5000,
              "mobility": { "zeroField": { "value": {{mobility}}, "unit": "m^2/(V s)" } } }
            """))!;

        model["species"] = new JsonArray(Ion("light", 300, 0.13), Ion("heavy", 900, 0.05));

        return model.ToJsonString();
    }

    private static CompiledModel Compiled(string text)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(text));
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return validation.Model!;
    }

    private static string Said(params string[] args)
    {
        var (was, wasError) = (Console.Out, Console.Error);
        using var said = new StringWriter();

        try
        {
            Console.SetOut(TextWriter.Null);
            Console.SetError(said);
            Program.Main(args);

            return said.ToString();
        }
        finally
        {
            Console.SetOut(was);
            Console.SetError(wasError);
        }
    }

    private static (int ExitCode, JsonElement Result) Cli(params string[] args)
    {
        var (was, wasError) = (Console.Out, Console.Error);
        using var said = new StringWriter();
        using var error = new StringWriter();

        try
        {
            Console.SetOut(said);
            Console.SetError(error);
            var code = Program.Main([.. args, "--json"]);

            return (code, code == 0 ? JsonDocument.Parse(said.ToString()).RootElement : default);
        }
        finally
        {
            Console.SetOut(was);
            Console.SetError(wasError);
        }
    }

    private static List<string> Codes(JsonElement drawn) =>
        [.. drawn.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()!)];

    /// <summary>GRD-2: the drift tube's run breaks two limits, and a section of it says both, on the page too.</summary>
    [Fact]
    public void ASectionCarriesWhatTheRunSaid()
    {
        var path = Write("tube", Tube());
        var page = Path.Combine(_root, "tube.svg");
        var (code, drawn) = Cli("render", "section", path, "--out", page);

        Assert.Equal(0, code);
        var codes = Codes(drawn);
        Assert.Contains("mobility.outside-fit", codes);
        Assert.Contains("diffusion.packet-under-resolved", codes);
        Assert.Contains("QUALIFIED", File.ReadAllText(page), StringComparison.Ordinal);

        // Each thing once, though the regime and the run may both say it.
        Assert.Equal(codes.Count, codes.Distinct().Count());
    }

    /// <summary>And so does every frame of a film of it, one ion or several.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFilmCarriesWhatTheRunSaid(bool several)
    {
        Write("tube", several ? Mixture() : Tube());
        var spec = Write("film", """
            { "renderSpecVersion": "0.1", "model": "tube.json",
              "animation": { "framesPerSecond": 2, "phases": [ { "until": { "value": 60, "unit": "us" }, "rate": { "value": 60, "unit": "us/s" } } ] } }
            """);
        var (code, drawn) = Cli("render", "animation", spec, "--out", Path.Combine(_root, "frames"));

        Assert.Equal(0, code);
        Assert.Contains(several ? "mixture.populations" : "mobility.outside-fit", Codes(drawn));
        Assert.Equal(several, Codes(drawn).Contains("render.species-summed"));
    }

    /// <summary>
    /// Asked to film a model, the command shows a spec to write, and that spec reads as one. It had no
    /// version in it, and following the advice was met by the advice.
    /// </summary>
    [Fact]
    public void TheSpecAnAnimationIsRefusedWithIsOneItTakes()
    {
        var model = Write("tube", Tube());
        var refused = Said("render", "animation", model);

        Assert.Contains("reads as a model", refused, StringComparison.Ordinal);

        var spec = refused[refused.IndexOf('{', StringComparison.Ordinal)..(refused.LastIndexOf('}') + 1)]
            .Replace("\"...\"", "\"tube.json\"", StringComparison.Ordinal);

        Assert.DoesNotContain("reads as a model", Said("render", "animation", Write("advised", spec), "--dry-run"), StringComparison.Ordinal);

        // And a file that is no document at all is refused as a model, not thrown on.
        Assert.Contains("reads as a model", Said("render", "animation", Write("list", "[]")), StringComparison.Ordinal);
    }

    /// <summary>
    /// A picture of a mixture is of its own ions added together, and not of the first one's mass with a
    /// mobility nobody declared.
    /// </summary>
    [Fact]
    public void APictureOfAMixtureIsOfTheIonsDeclared()
    {
        var text = Mixture();
        var model = Compiled(text);
        const double At = 60e-6;

        var drawn = ViewportCommand.ExecuteText(Path.Combine(_root, "mix.json"), text, densityAtSeconds: At);

        var run = DiffusionRun.ExecuteMixture(model, FieldAssembly.Build(model), [], snapshotSeconds: [At]);
        var shot = Assert.Single(run.Result.Snapshots);
        var peak = DiffusionRun.Summed(shot.Densities).Peak();

        Assert.Equal(peak, drawn.PeakDensityPerCubicMeter);
        Assert.Contains(drawn.Warnings, w => w.Code == "render.species-summed" && w.Message.Contains("light, heavy", StringComparison.Ordinal));

        // The two have parted by then: the light one is most of the way down and the heavy one is not.
        Assert.True(shot.Densities[0].Centroid().X - shot.Densities[1].Centroid().X > 5e-3);
    }

    /// <summary>A section contours each population apart, at the instant asked for.</summary>
    [Fact]
    public void ASectionOfAMixtureIsAtTheInstantAsked()
    {
        var model = Write("mix", Mixture());

        string Page(string at)
        {
            var page = Path.Combine(_root, $"mix{at}.svg");
            Assert.Equal(0, Cli("render", "section", model, "--at-us", at, "--out", page).ExitCode);

            return File.ReadAllText(page);
        }

        var (early, late) = (Page("20"), Page("60"));

        Assert.Contains("asked for 60 us", late, StringComparison.Ordinal);
        Assert.DoesNotContain("END of the run", late, StringComparison.Ordinal);

        // What is drawn is of the instant and not only what is written under it.
        static List<string> Shapes(string page) =>
            [.. System.Text.RegularExpressions.Regex.Matches(page, " (d|points)=\"[^\"]*\"").Select(m => m.Value)];

        Assert.NotEmpty(Shapes(late));
        Assert.NotEqual(Shapes(early), Shapes(late));
    }

    /// <summary>What steps or compares one ion refuses several, at the list that declares them.</summary>
    [Fact]
    public void OneIonsRunRefusesSeveral()
    {
        var model = Compiled(Mixture());

        var stepped = Assert.Throws<EinzelException>(() => DiffusionRun.Execute(model, FieldAssembly.Build(model), []));
        Assert.Equal("/species", stepped.Error.Path);

        var compared = Assert.Throws<EinzelException>(() => ModeComparison.Execute(Write("mix", Mixture())));
        Assert.Equal("/species", compared.Error.Path);
    }

    /// <summary>A preview reports a flight time, which a density does not have.</summary>
    [Fact]
    public void APreviewOfADensityIsRefused()
    {
        var refused = Assert.Throws<EinzelException>(() => PreviewCommand.Execute(Write("tube", Tube())));

        Assert.Equal("/transport/mode", refused.Error.Path);
        Assert.Contains("render still", refused.Error.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>
    /// RND-8 where only a phase is diffusive: a trajectory model whose sequence steps a density has no
    /// line drawn through it and no regime reported along one.
    /// </summary>
    [Fact]
    public void NoLineIsDrawnThroughADiffusivePhase()
    {
        var model = JsonNode.Parse(SequencedRenderTests.HoldThenPush)!;
        model["transport"]!["mode"] = "trajectory";
        var path = Write("phases", model.ToJsonString());

        var (code, drawn) = Cli("render", "section", path, "--out", Path.Combine(_root, "phases.svg"));

        Assert.Equal(0, code);
        Assert.Equal(0, drawn.GetProperty("trajectoryPoints").GetInt32());
        Assert.Contains("render.no-trajectories", Codes(drawn));

        Assert.Contains(RegimeCommand.Execute(path).Warnings, w => w.Code == "regime.no-trajectory");
    }

    /// <summary>
    /// With no solved field and no flight, the page is as tall as the region the density is stepped over:
    /// the source and the detector are on one line, and a page fitted to them cuts the packet off.
    /// </summary>
    [Theory]
    [InlineData("trajectory")]
    [InlineData("diffusion")]
    public void ASectionIsSizedToTheDensitysRegion(string mode)
    {
        var model = JsonNode.Parse(SequencedRenderTests.HoldThenPush)!;
        model["transport"]!["mode"] = mode;
        var page = Path.Combine(_root, mode + ".svg");

        Assert.Equal(0, Cli("render", "section", Write("sized-" + mode, model.ToJsonString()), "--out", page).ExitCode);

        var box = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(page), "viewBox=\"([^\"]*)\"").Groups[1].Value
            .Split(' ').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

        // The region is 40 mm by 20, and the source and detector alone 32 by nothing.
        Assert.InRange(box[3] / box[2], 0.45, 0.85);
    }

    private sealed class Frames : ViewportCommand.IViewportProgress
    {
        public List<ViewportOutcome> Seen { get; } = [];

        public bool Wants(int steps, double timeSeconds) => steps % 20 == 0;

        public void Reached(ViewportOutcome frame) => Seen.Add(frame);
    }

    /// <summary>
    /// A watched run draws every ion in each frame, as in the last: the slow one had been left out until the
    /// end and then appeared from nowhere.
    /// </summary>
    [Fact]
    public void AWatchedRunDrawsEveryIonInEveryFrame()
    {
        var frames = new Frames();
        var final = ViewportCommand.Watch(Write("mix", Mixture()), frames);

        Assert.True(frames.Seen.Count > 3, $"{frames.Seen.Count} frames");
        Assert.All(frames.Seen, seen => Assert.Single(seen.Warnings, w => w.Code == "render.species-summed"));
        Assert.Single(final.Warnings, w => w.Code == "render.species-summed");

        // The same ions listed the other way round are the same picture at every instant.
        var turned = JsonNode.Parse(Mixture())!;
        var ions = turned["species"]!.AsArray();
        var light = ions[0]!;
        ions.RemoveAt(0);
        ions.Add(light);
        var again = new Frames();
        ViewportCommand.Watch(Write("turned", turned.ToJsonString()), again);

        Assert.Equal(frames.Seen.Select(seen => seen.DensityAtUs), again.Seen.Select(seen => seen.DensityAtUs));
        Assert.Equal(frames.Seen.Select(seen => seen.PeakDensityPerCubicMeter), again.Seen.Select(seen => seen.PeakDensityPerCubicMeter));
        Assert.All(frames.Seen.Zip(again.Seen), pair => Assert.Equal(
            pair.First.Density.SelectMany(shell => shell.VerticesMm), pair.Second.Density.SelectMany(shell => shell.VerticesMm)));
    }
}
