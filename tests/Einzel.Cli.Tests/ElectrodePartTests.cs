using System.Globalization;
using System.Text;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>A part drawn in a CAD program is added to a model without the model's text being touched.</summary>
public sealed class ElectrodePartTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-part-").FullName;
    private readonly string _elsewhere = Directory.CreateTempSubdirectory("einzel-drawings-").FullName;
    private readonly string _model;

    /// <summary>A project with an empty box in it.</summary>
    public ElectrodePartTests()
    {
        Assert.Equal(0, Program.Main(["init", _root]));
        _model = Path.Combine(_root, "models", "b.json");
        Assert.Equal(0, Program.Main(["new", _model, "--from-template", "empty-3d-box"]));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        Directory.Delete(_elsewhere, recursive: true);
    }

    /// <summary>A block as text STL, by its corners.</summary>
    internal static string Block(double[] low, double[] high)
    {
        // Two triangles a face, wound so that every edge is shared by two.
        int[][] faces = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]];
        var text = new StringBuilder("solid block\n");

        string Corner(int c) => string.Create(
            CultureInfo.InvariantCulture,
            $"vertex {((c & 1) == 0 ? low : high)[0]} {((c & 2) == 0 ? low : high)[1]} {((c & 4) == 0 ? low : high)[2]}\n");

        foreach (var f in faces)
        {
            foreach (var t in new[] { new[] { f[0], f[1], f[2] }, [f[0], f[2], f[3]] })
            {
                text.Append("facet normal 0 0 0\nouter loop\n").Append(string.Concat(t.Select(Corner))).Append("endloop\nendfacet\n");
            }
        }

        return text.Append("endsolid block\n").ToString();
    }

    private string Drawn(string name, double[] low, double[] high)
    {
        var path = Path.Combine(_elsewhere, name);
        File.WriteAllText(path, Block(low, high));

        return path;
    }

    private (double[] Low, double[] High) Stands(string name)
    {
        var e = ElectrodeCommand.List(_model).Electrodes.Single(e => e.Name == name);

        return ([.. e.LowMm!], [.. e.HighMm!]);
    }

    private static void Close(double[] expected, double[] got)
    {
        for (var a = 0; a < 3; a++)
        {
            Assert.Equal(expected[a], got[a], 6);
        }
    }

    /// <summary>Left alone it is where its drawing has it, under its file's name, and the file goes with the project.</summary>
    [Fact]
    public void APartGoesWhereItsFilePutsItAndIsCopiedWithTheModel()
    {
        var file = Drawn("repeller plate.stl", [40.0, -12.0, -5.0], [44.0, -6.0, 5.0]);

        Assert.Equal(0, Program.Main(["electrode", "add", _model, "--shape", "mesh", "--file", file, "--file-unit", "mm", "--volts", "30", "--copy"]));

        var (low, high) = Stands("repeller plate");

        Close([40.0, -12.0, -5.0], low);
        Close([44.0, -6.0, 5.0], high);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(_root, "models", "repeller plate.stl")));

        Assert.Contains("\"file\": \"repeller plate.stl\"", File.ReadAllText(_model), StringComparison.Ordinal);
        Assert.Equal(30.0, Compiled().Potential, 9);
    }

    private CompiledElectrode3D Compiled() =>
        ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(_model)), null, Path.GetDirectoryName(_model)).Model!
            .Fields.Single().Solve3D!.Electrodes.Single(e => e.Shape == Electrode3DShape.Mesh);

    /// <summary>A place is its middle's, as every other shape's is, and moving it afterwards changes the settings it was given.</summary>
    [Fact]
    public void APlaceGivenIsItsMiddles()
    {
        var file = Drawn("guard.stl", [-2.0, -3.0, 0.0], [2.0, 3.0, 10.0]);

        Assert.Equal(0, Program.Main(
            ["electrode", "add", _model, "--shape", "mesh", "--file", file, "--file-unit", "mm", "--volts", "0", "--at-mm", "50,-9,1", "--copy"]));
        Close([48.0, -12.0, -4.0], Stands("guard").Low);

        Assert.Equal(0, Program.Main(["electrode", "move", _model, "--name", "guard", "--by-mm", "1,0,0"]));
        Close([49.0, -12.0, -4.0], Stands("guard").Low);
        Assert.Equal(51.0, ModelJson.Parse(File.ReadAllText(_model)).Parameters!["guardOffsetX"].Value!.Value, 9);
    }

    /// <summary>A part with no offset written stands where its file has it, and a row of it steps from there.</summary>
    [Fact]
    public void ARowOfItStepsFromWhereItsFileHasIt()
    {
        var file = Drawn("guard.stl", [20.0, -12.0, -4.0], [22.0, -6.0, 4.0]);

        Assert.Equal(0, Program.Main(["electrode", "add", _model, "--shape", "mesh", "--file", file, "--file-unit", "mm", "--volts", "0", "--copy"]));

        // As somebody writes one by hand.
        var model = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(_model))!;
        var part = model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray().Single(e => (string?)e!["shape"] == "mesh")!.AsObject();
        "XYZ".ToList().ForEach(a => part.Remove("offset" + a));
        File.WriteAllText(_model, model.ToJsonString());

        Assert.Equal(0, Program.Main(["electrode", "repeat", _model, "--name", "guard", "--count", "3", "--by-mm", "10,0,0"]));

        var row = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(_model)), null, Path.GetDirectoryName(_model)).Model!
            .Fields.Single().Solve3D!.Electrodes.Where(e => e.Shape == Electrode3DShape.Mesh).Select(e => Math.Round(1e3 * e.Bounds.MinX, 9));
        Assert.Equal([20.0, 30.0, 40.0], row);
    }

    /// <summary>An STL file does not say its unit, so it is asked for; inches are turned into what the format has.</summary>
    [Theory]
    [InlineData("in", 25.4)]
    [InlineData("cm", 10.0)]
    [InlineData("um", 0.001)]
    public void AUnitIsAskedForAndKept(string unit, double mm)
    {
        var file = Drawn("p.stl", [39.0 / mm, -12.0 / mm, 0.0], [44.0 / mm, -6.0 / mm, 5.0 / mm]);

        Assert.True(ElectrodeCommand.LookAtPart(file).AsksUnit);

        var refused = Assert.Throws<EinzelException>(() => ElectrodeCommand.Add(_model, new NewElectrode("mesh", []) { File = file }));

        Assert.Equal("/args/--file-unit", refused.Error.Path);
        Assert.Equal(0, Program.Main(["electrode", "add", _model, "--shape", "mesh", "--file", file, "--file-unit", unit, "--volts", "0", "--copy"]));

        var (low, high) = Stands("p");

        Assert.Equal(39.0, low[0], 4);
        Assert.Equal(-6.0, high[1], 4);
        Assert.Equal(5.0, high[2], 4);
    }

    /// <summary>A STEP file says its own.</summary>
    [Fact]
    public void AStepFileSaysItsOwnUnit()
    {
        var look = ElectrodeCommand.LookAtPart(Path.Combine(AppContext.BaseDirectory, "Data", "solidcraft", "Center.step"));

        Assert.False(look.AsksUnit);
        Assert.True(look.Triangles > 100);
        Assert.True(look.HighMm[0] - look.LowMm[0] > 1.0);
    }

    /// <summary>What cannot stand changes neither the model nor the folder.</summary>
    [Fact]
    public void WhatIsRefusedLeavesNothingBehind()
    {
        var before = File.ReadAllText(_model);
        var far = Drawn("far.stl", [900.0, 0.0, 0.0], [901.0, 1.0, 1.0]);
        var junk = Path.Combine(_elsewhere, "junk.stl");
        File.WriteAllText(junk, "not a part");

        Assert.NotEqual(0, Program.Main(["electrode", "add", _model, "--shape", "mesh", "--file", far, "--file-unit", "mm", "--volts", "0", "--copy"]));
        Assert.NotEqual(0, Program.Main(["electrode", "add", _model, "--shape", "mesh", "--file", junk, "--file-unit", "mm", "--volts", "0", "--copy"]));
        Assert.NotEqual(0, Program.Main(["electrode", "add", _model, "--shape", "box", "--file", far, "--at-mm", "50,-9,1", "--size-mm", "1,1,1", "--volts", "0"]));

        // One that would stand, but for the size given with it.
        var stands = Drawn("stands.stl", [40.0, -12.0, -5.0], [44.0, -6.0, 5.0]);
        Assert.NotEqual(0, Program.Main(["electrode", "add", _model, "--shape", "mesh", "--file", stands, "--file-unit", "mm", "--radius-mm", "3", "--volts", "0"]));

        Assert.Equal(before, File.ReadAllText(_model));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_model)!, "*.stl"));
    }

    /// <summary>A part left where the project does not reach is said to be, and one copied beside the model is not.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APartLeftOutsideTheProjectIsSaidToBe(bool copy)
    {
        var file = Drawn("a.stl", [40.0, -12.0, -5.0], [44.0, -6.0, 5.0]);
        var added = ElectrodeCommand.Add(_model, new NewElectrode("mesh", []) { File = file, FileUnit = "mm", CopyFile = copy }).Outcome;

        Assert.Equal(!copy, added.Notes.Any(n => n.Contains("is outside the project", StringComparison.Ordinal)));
    }

    /// <summary>A file of the same name that is another part is not written over, and the same part twice is one file.</summary>
    [Fact]
    public void AnotherFileOfItsNameIsNotReplaced()
    {
        var file = Drawn("a.stl", [40.0, -12.0, -5.0], [44.0, -6.0, 5.0]);
        string[] add = ["electrode", "add", _model, "--shape", "mesh", "--file", file, "--file-unit", "mm", "--volts", "0", "--copy"];

        Assert.Equal(0, Program.Main(add));
        Assert.Equal(0, Program.Main([.. add, "--at-mm", "60,-9,0"]));
        Assert.Contains(ElectrodeCommand.List(_model).Electrodes, e => e.Name == "a2");

        Drawn("a.stl", [40.0, -12.0, -5.0], [44.0, -5.0, 5.0]);
        Assert.NotEqual(0, Program.Main([.. add, "--at-mm", "70,-9,0"]));
    }
}
