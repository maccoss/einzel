using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// What a model gives about its field - how strong a uniform one is, what drives an RF one, the box and the
/// mesh of a solved one - can be read, set and varied without opening the file.
/// </summary>
public sealed class FieldSettingsTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-field-settings", Guid.NewGuid().ToString("N"));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Example(string name) => New("example", name);

    private string New(string kind, string name)
    {
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        var path = Path.Combine(_root, "models", $"{kind}-{name}.json");
        ProjectCommands.New(path, kind, name, dryRun: false);

        return path;
    }

    private static Dictionary<string, SettingOutline> Settings(string path, string? text = null) =>
        OutlineCommand.Execute(path, text).Settings.ToDictionary(s => s.Path, StringComparer.Ordinal);

    /// <summary>
    /// A setting that a warning says to change is named as the window lists it, with a value it can be given. The
    /// advice named keys of the file, which somebody at the window has nowhere to look up.
    /// </summary>
    [Fact]
    public void AdviceNamesSettingsAsTheyAreListed()
    {
        var density = Example("drift-tube-diffusion");
        var settings = Settings(density).Values.Concat(Settings(Example("single-stage-reflectron")).Values).ToList();
        var longSteps = ModelSettings.With(File.ReadAllText(density), "transport/densityStep/scheme", "implicit");

        settings.AddRange(ModelSettings.Of(ModelJson.Parse(longSteps), null));
        var advised = 0;

        foreach (var code in WarningWords.Codes)
        {
            var words = WarningWords.Of(code)!.Text;
            Assert.DoesNotContain("einzel ", words, StringComparison.Ordinal);

            foreach (System.Text.RegularExpressions.Match named in System.Text.RegularExpressions.Regex.Matches(words, "\"([^\"]+)\"(?: back)?(?: to ([a-zA-Z]+))?"))
            {
                advised++;
                var value = named.Groups[2].Value;
                Assert.True(settings.Exists(s => s.Label == named.Groups[1].Value && (value.Length > 0 ? s.Choices?.Contains(value) == true : s.Choices is null)), $"{code}: {named.Value}");
            }
        }

        Assert.True(advised >= 30, $"{advised}");
    }

    /// <summary>
    /// Whatever number any shipped model writes in its field has a row, but for those that are not one number
    /// a person tries others of. This is what found the group missing.
    /// </summary>
    [Fact]
    public void EveryNumberAFieldIsGivenHasARow()
    {
        var seen = 0;

        foreach (var (kind, name) in ExampleModels.Names.Select(n => ("example", n)).Concat(Library.DeviceTemplates.Names().Select(n => ("template", n))))
        {
            var path = New(kind, name);
            var rows = Settings(path).Keys.ToList();

            foreach (var leaf in Numbers(JsonNode.Parse(File.ReadAllText(path))!["fields"], "fields"))
            {
                // Metal is moved and set on the picture, a timed state on the Sequence tab, and a radius starts at the axis. A tilt is
                // of the whole cross-section, and moves everything in it.
                if (leaf.Contains("/electrodes/", StringComparison.Ordinal) || leaf.Contains("/stages/", StringComparison.Ordinal)
                    || leaf.EndsWith("/tolerance", StringComparison.Ordinal) || leaf.EndsWith("/solve/minY", StringComparison.Ordinal)
                    || leaf.Contains("/solve/tilt", StringComparison.Ordinal))
                {
                    continue;
                }

                seen++;
                Assert.True(rows.Exists(r => r == leaf || r.StartsWith(leaf + "/", StringComparison.Ordinal)), $"{name} gives {leaf}, and nothing lists it");
            }
        }

        output.WriteLine($"{seen} numbers");
        Assert.True(seen > 200, $"{seen}");
    }

    // What the document writes a number for, or a formula: the places a unit stands beside.
    private static IEnumerable<string> Numbers(JsonNode? node, string at) => node switch
    {
        JsonObject o when o.ContainsKey("value") || o.ContainsKey("expression") => [at],
        JsonObject o => o.SelectMany(m => Numbers(m.Value, at + "/" + m.Key)),
        JsonArray a => a.SelectMany((item, i) => Numbers(item, string.Create(CultureInfo.InvariantCulture, $"{at}/{i}"))),
        _ => [],
    };

    /// <summary>What an example lists can be set, reads back, and is journaled as a command that makes the same document.</summary>
    [Fact]
    public void WhatAnExampleListsCanBeSetAndPutBack()
    {
        var tried = 0;

        foreach (var name in ExampleModels.Names)
        {
            var path = Example(name);
            var text = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));

            foreach (var setting in Settings(path).Values.Where(s => s.Editable && (s.Group == ModelSettings.Field || s.Label.StartsWith("gas flow", StringComparison.Ordinal))))
            {
                var value = setting.Choices?.First(c => c != setting.Choice)
                    ?? (setting.Value is 0.0 or null ? 0.25 : setting.Value.Value * 1.5).ToString("R", CultureInfo.InvariantCulture);
                var edited = ModelSettings.With(text, setting.Path, value);
                Assert.NotEqual(text, edited);

                var sets = OutlineCommand.SetsBetween(text, edited);
                Assert.True(sets is not null, $"{name}: no command sets {setting.Path}");
                Assert.Equal(edited, sets.Aggregate(text, (t, s) => OutlineCommand.With(path, s.Name, s.Value, t)));

                var now = Settings(path, edited)[setting.Path];
                if (now.Expression is null)
                {
                    Assert.Equal(value, now.Choice ?? now.Value!.Value.ToString("R", CultureInfo.InvariantCulture));
                    Assert.True(OutlineCommand.SetsBetween(edited, text) is not null, $"{name}: no command puts {setting.Path} back");
                }

                // Which generator is the model's to say, and a name alone has only its number.
                Assert.Equal(setting.Label.Split(" of ")[0], ModelSettings.LabelOf(setting.Path).Split(" of ")[0]);
                tried++;
            }
        }

        output.WriteLine($"{tried} settings");
        Assert.True(tried > 100);
    }

    /// <summary>A drift tube's field set to twice as much carries its ions across in half the time.</summary>
    [Fact]
    public void TwiceTheFieldIsHalfTheTransit()
    {
        var path = Example("drift-tube-diffusion");
        var field = Settings(path)["fields/0/field/x"];
        Assert.Equal(("field x", "V/m", true), (field.Label, field.Unit, field.Variable));

        double Transit(double volts)
        {
            File.WriteAllText(path, ModelSettings.With(File.ReadAllText(path), "fields/0/field/x", volts.ToString("R", CultureInfo.InvariantCulture)));

            return ResultsCommand.Execute(path).Classes.SelectMany(c => c.Figures).Single(f => f.Name == "transitTime").Measured!.Value;
        }

        var (once, twice) = (Transit(field.Value!.Value), Transit(2.0 * field.Value.Value));
        output.WriteLine($"{once:G6} us, {twice:G6} us");
        Assert.InRange(once / twice, 1.97, 2.03);
    }

    /// <summary>A lens that declares nothing to change is scanned over its mesh, which is how an answer is shown not to be the mesh's.</summary>
    [Fact]
    public void AMeshIsScannedLikeAnyOtherSetting()
    {
        var path = Example("einzel-lens");
        var cell = Settings(path)["fields/0/solve/cellSize"];
        Assert.Equal(("mesh cell size", 0.5, true), (cell.Label, cell.Value, cell.Variable));

        var points = StudyCommand.Scan(
            path, new ScanRequest("fields/0/solve/cellSize", 0.5, 1.0, "axisCrossing", 2), new Project.ProjectLayout(_root)).Points;
        var crossings = points.Select(p => p.FigureOfMerit!.Value).ToList();
        output.WriteLine(string.Join(", ", crossings.Select(c => c.ToString("G8", CultureInfo.InvariantCulture))));
        Assert.Equal(2, crossings.Count);
        Assert.NotEqual(crossings[0], crossings[1]);
        Assert.Equal(crossings[0], crossings[1], 0);
    }

    /// <summary>A gas given a flow carries the ions with it, as one declared in the file does, and nothing along an axis writes nothing.</summary>
    [Fact]
    public void AGasIsMadeToFlow()
    {
        var path = Example("drift-tube-diffusion");
        var still = ModelJson.Write(ModelJson.Parse(File.ReadAllText(path)));
        Assert.Equal(0.0, Settings(path)["transport/gas/driftVelocity/x"].Value);
        Assert.Equal(still, ModelSettings.With(still, "transport/gas/driftVelocity/x", "0"));

        var flowing = ModelSettings.With(still, "transport/gas/driftVelocity/x", "120");
        Assert.Equal([120.0, 0.0, 0.0], ModelJson.Parse(flowing).Transport!.Gas!.DriftVelocity!.Value);
        Assert.Equal(still, ModelSettings.With(flowing, "transport/gas/driftVelocity", ModelSettings.None));
        Assert.Equal([("transport/gas/driftVelocity", "none")], OutlineCommand.SetsBetween(flowing, still)!);
        Assert.Equal([("transport/gas", "none")], OutlineCommand.SetsBetween(flowing, ModelSettings.With(flowing, "transport/gas", "none"))!);

        // Varied from standing still, where the file says nothing of it.
        Assert.True(Settings(path)["transport/gas/driftVelocity/x"].Variable);
        var varying = ModelSettings.Varying(ModelJson.Parse(still), ["transport/gas/driftVelocity/x"]);
        Assert.Equal((0.0, "m/s"), (varying.Parameters!["transport/gas/driftVelocity/x"].Value, varying.Parameters["transport/gas/driftVelocity/x"].Unit));
        Assert.True(Core.Model.ModelValidator.Validate(varying).IsValid);
    }

    /// <summary>A flow read from a file is the one used, so none is offered to type beside it.</summary>
    [Fact]
    public void AFlowReadFromAFileLeavesNoneToType()
    {
        var path = Example("drift-tube-diffusion");
        var document = JsonNode.Parse(File.ReadAllText(path))!;
        document["transport"]!["gas"]!["velocityField"] = new JsonObject { ["path"] = "jet.vti" };

        Assert.Contains("transport/gas/driftVelocity/x", Settings(path).Keys);
        Assert.DoesNotContain(ModelSettings.Of(ModelJson.Parse(document.ToJsonString()), null), s => s.Path.Contains("driftVelocity", StringComparison.Ordinal));
    }

    /// <summary>A number put beside formulas gets a setting of its own, named after what it is of.</summary>
    [Fact]
    public void ANumberPutBesideFormulasIsNamedAfterItsField()
    {
        var path = Example("drift-tube-diffusion");
        var given = ModelJson.Parse(File.ReadAllText(path));
        var tied = ModelJson.Write(given with
        {
            Parameters = new Dictionary<string, Core.Model.ParameterDocument>(given.Parameters ?? new Dictionary<string, Core.Model.ParameterDocument>())
            {
                ["push"] = new() { Value = 2000, Unit = "V/m" },
            },
            Fields = [given.Fields![0] with { Field = new([], "V/m") { Expression = ["push", "0", "0"] } }],
        });

        var edited = ModelJson.Parse(ModelSettings.With(tied, "fields/0/field/y", "50"));

        Assert.Equal(["push", "fieldY", "0"], edited.Fields![0].Field!.Expression!);
        Assert.Equal(50.0, edited.Parameters!["fieldY"].Value);
    }

    /// <summary>
    /// The lower edge of a half-plane is its axis, which is not somewhere to move it from, and that of a cross-section is a wall like
    /// the others. A field says which it is where there are several.
    /// </summary>
    [Fact]
    public void ARadiusStartsAtTheAxisAndACrossSectionAnywhere()
    {
        var round = Settings(Example("einzel-lens"));
        Assert.Contains("fields/0/solve/maxY", round.Keys);
        Assert.DoesNotContain("fields/0/solve/minY", round.Keys);
        Assert.DoesNotContain(round.Values, s => s.Label.Contains(" of field", StringComparison.Ordinal));

        Assert.Contains("fields/0/solve/minY", Settings(New("template", "quadrupole")).Keys);

        var two = Settings(Example("wien-filter")).Values.Where(s => s.Group == ModelSettings.Field).ToList();
        Assert.Contains(two, s => s.Label.EndsWith(" of field 1", StringComparison.Ordinal));
        Assert.Contains(two, s => s.Label.EndsWith(" of field 2", StringComparison.Ordinal));
    }

    /// <summary>
    /// The way into a mirror may be a formula, as every other placement may. It alone was read without the parameters, so a model
    /// that wrote one was told its normal had not three components.
    /// </summary>
    [Fact]
    public void TheWayIntoAMirrorMayBeAFormula()
    {
        var given = ModelJson.Parse(File.ReadAllText(Example("single-stage-reflectron")));
        var tied = given with
        {
            Parameters = new Dictionary<string, Core.Model.ParameterDocument>(given.Parameters!) { ["lean"] = new() { Value = 0.5, Unit = "1" } },
            Fields = [given.Fields![0] with { InwardNormal = new([]) { Expression = ["1", "lean", "0"] } }],
        };

        var read = Core.Model.ModelValidator.Validate(tied);
        Assert.True(read.IsValid, string.Join("; ", read.Errors.Select(e => e.Constraint)));
        Assert.Equal(0.5, read.Model!.Fields[0].InwardNormal.Y / read.Model.Fields[0].InwardNormal.X, 1e-12);

        // Two formulas are two directions.
        Assert.NotEqual(tied.Fields[0].InwardNormal, new([]) { Expression = ["1", "0", "lean"] });
    }

    /// <summary>Two generators are told apart by the names the model gives them, and a square wave has a share of the cycle to set.</summary>
    [Fact]
    public void EachGeneratorHasItsOwnRows()
    {
        var path = Example("linear-ion-trap-held");
        var rows = Settings(path).Values.Where(s => s.Label.StartsWith("waveform of", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows.Select(r => r.Label).Distinct().Count());
        Assert.DoesNotContain(Settings(path).Keys, k => k.EndsWith("dutyCycle", StringComparison.Ordinal));

        var square = ModelSettings.With(File.ReadAllText(path), rows[0].Path, "rectangular");
        var share = Settings(path, square)[rows[0].Path.Replace("waveform", "dutyCycle", StringComparison.Ordinal)];
        Assert.Equal(0.5, share.Value);

        Assert.Equal("frequency of generator 2", ModelSettings.LabelOf("fields/0/solve/drives/1/frequency"));
        Assert.Equal("field x of field 3", ModelSettings.LabelOf("fields/2/field/x"));
        Assert.Equal("fields/0/nothing", ModelSettings.LabelOf("fields/0/nothing"));
        Assert.Throws<EinzelException>(() => ModelSettings.With(square, "fields/7/field/x", "1"));
    }

    /// <summary>What a field may do without can be taken out again, so an edit that puts it in has a line that undoes it.</summary>
    [Fact]
    public void WhatAFieldMayDoWithoutCanBeTakenOut()
    {
        var text = CatalogCommand.Read("template", "quadrupole-rf");
        var switched = ModelSettings.With(ModelSettings.With(text, "fields/0/solve/drive/waveform", "rectangular"), "fields/0/solve/drive/dutyCycle", "0.4");

        Assert.Equal(
            ModelJson.Write(ModelJson.Parse(switched)).Replace("0.4", "x", StringComparison.Ordinal).Length > 0,
            ModelSettings.Of(ModelJson.Parse(switched), null).Any(s => s.Path == "fields/0/solve/drive/dutyCycle"));

        // Back at a sinusoid the part of the cycle does nothing, and is still listed to be taken out.
        var back = ModelSettings.With(switched, "fields/0/solve/drive/waveform", "sinusoid");
        Assert.Contains(ModelSettings.Of(ModelJson.Parse(back), null), s => s.Path == "fields/0/solve/drive/dutyCycle");
        Assert.DoesNotContain("dutyCycle", ModelSettings.With(back, "fields/0/solve/drive/dutyCycle", "none"), StringComparison.Ordinal);
        Assert.DoesNotContain("\"waveform\"", ModelSettings.With(back, "fields/0/solve/drive/waveform", "none"), StringComparison.Ordinal);
    }
}
