using System.Globalization;

using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>Choosing a part from a CAD program and adding it as an electrode.</summary>
public sealed class PartPickerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-picker").FullName;
    private readonly string _path;
    private readonly string _part;
    private readonly ShellSession _session;
    private readonly ElectrodeEditor _editor;
    private readonly PartPicker _picker = new();

    /// <summary>A model in one folder and a part in another.</summary>
    public PartPickerTests()
    {
        _path = Path.Combine(_root, "work", "b.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        ProjectCommands.New(_path, "template", "empty-3d-box");
        _part = Path.Combine(_root, "my plate.stl");
        Wedge(_part, 40.12345678, -14.0);
        _session = new ShellSession(_path, new JournalAuthor("tester", AuthorKind.Human));
        _editor = new ElectrodeEditor(_session);
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Four corners and four faces: the least a solid can have.
    private static void Wedge(string path, double x, double y)
    {
        double[][] c = [[x, y, 0.0], [x + 6.0, y, 0.0], [x, y + 6.0, 0.0], [x, y, 6.0]];
        string At(int i) => string.Create(CultureInfo.InvariantCulture, $"vertex {c[i][0]:R} {c[i][1]:R} {c[i][2]:R}\n");
        int[][] faces = [[0, 2, 1], [0, 1, 3], [0, 3, 2], [1, 2, 3]];

        File.WriteAllText(path, "solid w\n" + string.Concat(faces.Select(f =>
            "facet normal 0 0 0\nouter loop\n" + string.Concat(f.Select(At)) + "endloop\nendfacet\n")) + "endsolid w\n");
    }

    /// <summary>The unit is asked for before anything is filled in, and then the boxes hold where the file has the part.</summary>
    [Fact]
    public async Task TheUnitIsAskedForFirst()
    {
        Assert.True(await _picker.OfferAsync(_part));
        Assert.True(_picker.AsksUnit);
        Assert.False(_picker.Refused);
        Assert.Contains("does not say", _picker.Says, StringComparison.Ordinal);
        Assert.Empty(ElectrodeEditor.Form(_picker.Look));

        Assert.False(await _picker.InAsync(-1));
        Assert.True(await _picker.InAsync(0));
        Assert.Contains("6 by 6 by 6 mm", _picker.Says, StringComparison.Ordinal);

        var form = ElectrodeEditor.Form(_picker.Look);

        Assert.Equal("my plate", form[0].Value);
        Assert.Equal("43.1235", form.Single(f => f.Key == "at0").Value);
    }

    /// <summary>One left as it was filled in goes exactly where its file has it, and what was done runs again as its line.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("50")]
    public async Task ItIsAddedAndCanBeAddedAgainFromTheJournal(string? x)
    {
        var before = File.ReadAllText(_path);

        await _picker.OfferAsync(_part);
        await _picker.InAsync(0);

        var form = ElectrodeEditor.Form(_picker.Look);

        form.Single(f => f.Key == "volts").Value = "12";
        form.Single(f => f.Key == "at0").Value = x ?? form.Single(f => f.Key == "at0").Value;

        Assert.True(_editor.Add(0, _picker.Look!, _picker.Unit, form), _editor.Status);
        Assert.Equal(("my plate", 0), _editor.Made);

        var stands = ElectrodeCommand.List(_path).Electrodes.Single(e => e.Name == "my plate");
        Assert.Equal(x is null ? 40.12345678 : 47.0, stands.LowMm![0], 5);

        var made = File.ReadAllText(_path);
        var copied = Path.Combine(_root, "work", "my plate.stl");
        Assert.True(File.Exists(copied));

        File.Delete(copied);
        File.WriteAllText(_path, before);

        var command = _session.Actions[^1].Command;
        var words = command.Split('"').SelectMany((part, i) => i % 2 == 1 ? [part] : part.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();

        Assert.Equal(0, Einzel.Cli.Program.Main(words[1..]));
        Assert.Equal(made, File.ReadAllText(_path));
        Assert.True(File.Exists(copied));
    }

    /// <summary>One that cannot stand where it is asked for says where the box is, and leaves no file behind.</summary>
    [Fact]
    public async Task OneOutsideTheBoxSaysWhereTheBoxIs()
    {
        await _picker.OfferAsync(_part);
        await _picker.InAsync(2);

        Assert.False(_editor.Add(0, _picker.Look!, _picker.Unit, ElectrodeEditor.Form(_picker.Look)));
        Assert.Contains("The box runs from", _editor.Status, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_path)!, "*.stl"));
    }

    /// <summary>Where the model cannot be written the copy of the part made beside it is taken away again.</summary>
    [Fact]
    public async Task WhereTheModelIsNotWrittenNorIsThePart()
    {
        // Only Windows keeps a file from being replaced while another program has it open.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await _picker.OfferAsync(_part);
        await _picker.InAsync(0);

        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(_editor.Add(0, _picker.Look!, _picker.Unit, ElectrodeEditor.Form(_picker.Look)));
        }

        Assert.StartsWith("Not done", _editor.Status, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_path)!, "*.stl"));
        Assert.True(File.Exists(_part));
    }

    /// <summary>What is no part says so, and a file chosen after it is asked about afresh.</summary>
    [Fact]
    public async Task WhatIsNoPartSaysSo()
    {
        var junk = Path.Combine(_root, "junk.stl");
        File.WriteAllText(junk, "not a part");

        await _picker.OfferAsync(junk);
        await _picker.InAsync(0);
        Assert.True(_picker.Refused);
        Assert.Null(_picker.Look);

        await _picker.OfferAsync(_part);
        Assert.True(_picker.AsksUnit);
        Assert.Null(_picker.Unit);

        await _picker.OfferAsync(Path.Combine(_root, "gone.stl"));
        Assert.True(_picker.Refused);
    }

    /// <summary>An answer about a file since given up is not shown for the one chosen after it.</summary>
    [Fact]
    public async Task TheLastFileChosenIsTheOneAnswered()
    {
        var first = _picker.OfferAsync(Path.Combine(_root, "gone.stl"));
        var second = _picker.OfferAsync(_part);

        Assert.False(await first);
        Assert.True(await second);
        Assert.Equal(_part, _picker.File);
        Assert.False(_picker.Refused);
    }
}
