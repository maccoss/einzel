using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Io;

namespace Einzel.Cli.Tests;

/// <summary>A flow and a pressure given to a model's gas from a file, and taken out again.</summary>
public sealed class GasFieldCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-gas-files", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>A file of 5 by 3 places over 200 by 10 mm, each array the same number throughout, along x where there are three.</summary>
    internal static string Vti(params (string Name, int Components, double Value)[] arrays)
    {
        var data = arrays.Select(a =>
        {
            var one = a.Value.ToString("R", CultureInfo.InvariantCulture) + (a.Components == 3 ? " 0 0" : string.Empty);

            return $"<DataArray type=\"Float64\" Name=\"{a.Name}\" NumberOfComponents=\"{a.Components}\" format=\"ascii\">{string.Join(' ', Enumerable.Repeat(one, 15))}</DataArray>";
        });

        return "<VTKFile type=\"ImageData\" version=\"1.0\" byte_order=\"LittleEndian\">"
            + "<ImageData WholeExtent=\"0 4 0 2 0 0\" Origin=\"-0.05 0 0\" Spacing=\"0.05 0.005 1\"><Piece Extent=\"0 4 0 2 0 0\"><PointData>"
            + string.Concat(data) + "</PointData></Piece></ImageData></VTKFile>";
    }

    private (string Model, string Beside, string Away) Project(string template = "tims-analyzer")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "project", "models")).FullName;
        var model = Path.Combine(folder, "gas.json");
        Assert.Equal(0, Program.Main(["init", Path.Combine(_root, "project")]));
        Assert.Equal(0, Program.Main(["new", model, "--from-template", template]));

        return (model, folder, Directory.CreateDirectory(Path.Combine(_root, "downloads")).FullName);
    }

    private static string Written(string folder, string name, params (string Name, int Components, double Value)[] arrays)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, Vti(arrays));

        return path;
    }

    private static JsonNode Gas(string model) => JsonNode.Parse(File.ReadAllText(model))!["transport"]!["gas"]!;

    /// <summary>Both are read from one file, each its own array of it, and taken out leave the model as it was.</summary>
    [Fact]
    public void EachIsReadFromItsArrayAndTakenOutAgain()
    {
        var (model, beside, _) = Project();
        var before = ModelJson.Write(ModelJson.Parse(File.ReadAllText(model)));
        var file = Written(beside, "cfd.vti", ("p", 1, 2.5), ("U", 3, 120.0));

        Assert.Equal(0, Program.Main(["gas", "flow", model, "--file", file]));
        Assert.Equal(0, Program.Main(["gas", "pressure", model, "--file", file, "--unit", "mbar"]));
        Assert.Equal("""{"path":"cfd.vti","array":"U"}""", Gas(model)["velocityField"]!.ToJsonString());
        Assert.Equal("""{"path":"cfd.vti","array":"p","unit":"mbar"}""", Gas(model)["pressureField"]!.ToJsonString());
        Assert.Equal(("cfd.vti", "U", null), GasFieldCommand.Of(model, GasField.Flow));
        Assert.Equal(("cfd.vti", "p", "mbar"), GasFieldCommand.Of(model, GasField.Pressure));

        Assert.Equal(0, Program.Main(["gas", "flow", model, "--remove"]));
        Assert.Null(Gas(model)["velocityField"]);
        Assert.NotNull(Gas(model)["pressureField"]);
        Assert.Equal(0, Program.Main(["gas", "pressure", model, "--remove"]));
        Assert.Equal(before, ModelJson.Write(ModelJson.Parse(File.ReadAllText(model))));
        Assert.True(File.Exists(file));
        Assert.NotEqual(0, Program.Main(["gas", "pressure", model, "--remove"]));
    }

    /// <summary>What the file holds is said with where it is, which is how millimeters taken for meters are seen.</summary>
    [Fact]
    public void WhatTheFileHoldsIsSaid()
    {
        var (model, beside, _) = Project();
        var file = Written(beside, "cfd.vti", ("p", 1, 2.5), ("U", 3, -120.0));

        Assert.Equal(
            [
                "the flow of the gas is U in cfd.vti: 120 to 120 m/s, over x -50 to 150 mm, y 0 to 10 mm",
                "the one velocity the model gives the gas everywhere is not used while the flow is read from a file",
            ],
            GasFieldCommand.Import(model, GasField.Flow, file).Outcome.Changed);
        Assert.Equal(
            ["the pressure of the gas is p in cfd.vti: 2.5 to 2.5 Torr, over x -50 to 150 mm, y 0 to 10 mm"],
            GasFieldCommand.Import(model, GasField.Pressure, file, unit: "Torr").Outcome.Changed);
    }

    /// <summary>
    /// A file outside the project is copied to beside the model where that is asked for, and named by the way to it where it is not, which is
    /// said. Another file of the same name is not replaced.
    /// </summary>
    [Fact]
    public void AFileFromElsewhereIsCopiedWhereAsked()
    {
        var (model, beside, away) = Project();
        var file = Written(away, "jet.vti", ("U", 3, 120.0));
        var here = Path.Combine(beside, "jet.vti");

        var left = GasFieldCommand.Import(model, GasField.Flow, file).Outcome;
        Assert.Equal("../../downloads/jet.vti", left.File);
        Assert.Contains("--copy", Assert.Single(left.Notes), StringComparison.Ordinal);
        Assert.Null(left.Copy);

        Assert.Equal(0, Program.Main(["gas", "flow", model, "--file", file, "--copy", "--dry-run"]));
        Assert.False(File.Exists(here));
        Assert.Equal(0, Program.Main(["gas", "flow", model, "--file", file, "--copy"]));
        Assert.Equal(File.ReadAllText(file), File.ReadAllText(here));
        Assert.Equal("jet.vti", GasFieldCommand.Of(model, GasField.Flow)!.Value.File);

        // The same again is there already, and one inside the project is not copied.
        var again = GasFieldCommand.Import(model, GasField.Flow, file, copy: true).Outcome;
        Assert.Equal(("jet.vti", null), (again.File, again.Copy));
        Assert.DoesNotContain(again.Changed, c => c.Contains("copied", StringComparison.Ordinal));
        Assert.Empty(again.Notes);
        Assert.Null(GasFieldCommand.Import(model, GasField.Flow, here, copy: true).Outcome.Copy);
        var data = Written(Directory.CreateDirectory(Path.Combine(_root, "project", "data")).FullName, "cfd.vti", ("U", 3, 120.0));
        var within = GasFieldCommand.Import(model, GasField.Flow, data, copy: true).Outcome;
        Assert.Equal(("../data/cfd.vti", null), (within.File, within.Copy));
        Assert.Empty(within.Notes);

        File.WriteAllText(here, Vti(("U", 3, 1.0)));
        Assert.Contains("another file called jet.vti", Refusal(() => GasFieldCommand.Import(model, GasField.Flow, file, copy: true)), StringComparison.Ordinal);
    }

    private static string Refusal(Action what) => Assert.Throws<EinzelException>(what).Error.Constraint;

    /// <summary>Every unit a refusal says to use is one that is taken.</summary>
    [Fact]
    public void TheUnitsARefusalNamesAreTaken()
    {
        var (model, beside, _) = Project();
        var file = Written(beside, "cfd.vti", ("p", 1, 2.0));
        var refused = Assert.Single(GasFieldCommand.Import(model, GasField.Pressure, file, unit: "psi").Outcome.Errors);
        var units = refused.Suggestion!.Split('\'').Where((_, i) => i % 2 == 1).ToList();

        Assert.Equal(3, units.Count);
        Assert.All(units, unit => Assert.True(GasFieldCommand.Import(model, GasField.Pressure, file, unit: unit).Outcome.Applied, unit));
    }

    /// <summary>What cannot be read is found out here and not by the next run, and the model is as it was.</summary>
    [Fact]
    public void WhatCannotBeReadIsRefusedBeforeTheModelChanges()
    {
        var (model, beside, _) = Project();
        var before = File.ReadAllText(model);
        var file = Written(beside, "cfd.vti", ("p", 1, 2.0), ("T", 1, 300.0), ("U", 3, 120.0));
        var nothing = Written(beside, "empty.vti", ("p", 1, 0.0));
        var words = Path.Combine(beside, "words.vti");
        File.WriteAllText(words, "not a field");

        Assert.Contains("does not say what its numbers are in", Refusal(() => GasFieldCommand.Import(model, GasField.Pressure, file, "p")), StringComparison.Ordinal);
        Assert.Contains("2 arrays this could be", Refusal(() => GasFieldCommand.Import(model, GasField.Pressure, file, unit: "mbar")), StringComparison.Ordinal);
        Assert.Contains("'U' has 3 numbers", Refusal(() => GasFieldCommand.Import(model, GasField.Pressure, file, "U", "mbar")), StringComparison.Ordinal);
        Assert.Contains("three numbers", Refusal(() => GasFieldCommand.Import(model, GasField.Flow, nothing)), StringComparison.Ordinal);
        var wrong = Assert.Throws<EinzelException>(() => GasFieldCommand.Import(model, GasField.Flow, file, "V")).Error;
        Assert.Equal(("/args/--array", "it has p, T, U"), (wrong.Path, wrong.Suggestion));
        Assert.Contains("density must be a positive", Refusal(() => GasFieldCommand.Import(model, GasField.Pressure, nothing, unit: "mbar")), StringComparison.Ordinal);
        Assert.Contains("not a VTK ImageData", Refusal(() => GasFieldCommand.Import(model, GasField.Flow, words)), StringComparison.Ordinal);
        Assert.Contains("there is no file", Refusal(() => GasFieldCommand.Import(model, GasField.Flow, words + "x")), StringComparison.Ordinal);

        // A unit that is not a pressure is the model's to refuse.
        Assert.NotEqual(0, Program.Main(["gas", "pressure", model, "--file", file, "--array", "p", "--unit", "mm"]));
        Assert.NotEqual(0, Program.Main(["gas", "flow", model]));
        Assert.NotEqual(0, Program.Main(["gas", "flow", model, "--file", file, "--remove"]));
        Assert.Equal(before, File.ReadAllText(model));

        var vacuum = Path.Combine(beside, "lens.json");
        Assert.Equal(0, Program.Main(["new", vacuum, "--from-template", "einzel-lens"]));
        Assert.False(GasFieldCommand.HasGas(vacuum));
        Assert.Contains("no gas", Refusal(() => GasFieldCommand.Import(vacuum, GasField.Flow, file)), StringComparison.Ordinal);
    }

    /// <summary>A gas with no velocity of its own has none to be replaced, which one written as nothing is too.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("""{ "value": [0, 0, 0], "unit": "m/s" }""", false)]
    [InlineData("""{ "value": [0, 5, 0], "unit": "m/s" }""", true)]
    public void OnlyAVelocityThereIsIsReplaced(string? velocity, bool moves)
    {
        var (model, beside, _) = Project();
        var root = JsonNode.Parse(File.ReadAllText(model))!;
        root["transport"]!["gas"]!["driftVelocity"] = velocity is null ? null : JsonNode.Parse(velocity);
        File.WriteAllText(model, root.ToJsonString());

        Assert.Equal(moves, GasFieldCommand.Moves(model));
        Assert.Equal(moves ? 2 : 1, GasFieldCommand.Import(model, GasField.Flow, Written(beside, "cfd.vti", ("U", 3, 120.0))).Outcome.Changed.Count);
    }

    /// <summary>A place where a calculation had no answer is refused, and neither the model nor a copy is written.</summary>
    [Theory]
    [InlineData("NaN")]
    [InlineData("INF")]
    public void AFlowWithNoAnswerSomewhereIsRefused(string number)
    {
        var (model, beside, away) = Project();
        var before = File.ReadAllText(model);
        var file = Path.Combine(away, "wall.vti");
        File.WriteAllText(file, Vti(("U", 3, 120.0)).Replace("120 0 0<", number + " 0 0<", StringComparison.Ordinal));

        Assert.Equal(1, Program.Main(["gas", "flow", model, "--file", file, "--copy"]));
        Assert.Equal(before, File.ReadAllText(model));
        Assert.False(File.Exists(Path.Combine(beside, "wall.vti")));
    }

    /// <summary>Where the model cannot be written, the file that was to go with it is not there either.</summary>
    [Fact]
    public void NoCopyIsLeftBesideAModelThatCouldNotBeWritten()
    {
        var (model, beside, away) = Project();
        var file = Written(away, "jet.vti", ("U", 3, 120.0));
        File.SetAttributes(model, FileAttributes.ReadOnly);

        try
        {
            Assert.NotEqual(0, Program.Main(["gas", "flow", model, "--file", file, "--copy"]));
        }
        finally
        {
            File.SetAttributes(model, FileAttributes.Normal);
        }

        Assert.False(File.Exists(Path.Combine(beside, "jet.vti")));
        Assert.Null(GasFieldCommand.Of(model, GasField.Flow));
    }
}
