using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Fields.Magnetic;
using Einzel.Io;
using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The <c>importedMagnetic</c> element as a document: the file it reads and what is refused
/// about it, the unit it requires, that the file is one of the run's inputs, and that every
/// path which cannot apply v x B refuses a model declaring one by name.
/// </summary>
/// <remarks>
/// The interpolant is pinned in <c>Einzel.Fields.Tests.SampledMagneticFieldTests</c>, the
/// flights in <c>Einzel.Transport.Tests.ImportedMagneticFlightTests</c>, and the whole path
/// end to end by the corpus example <c>magnetic-sector-imported</c>; these pin the format.
/// </remarks>
public sealed class ImportedMagneticModelTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-imported-magnet", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>An ImageData file of one array, every node holding the same numbers.</summary>
    internal static string Vti(
        string sample = "0 0 0.5",
        int nx = 3,
        int ny = 3,
        int nz = 3,
        string format = "ascii",
        int components = 3,
        string name = "B",
        string origin = "-1 -1 -0.25",
        string spacing = "1 1 0.25",
        string? payload = null)
    {
        var text = new StringBuilder();

        text.Append("<?xml version=\"1.0\"?>\n<VTKFile type=\"ImageData\" version=\"1.0\" byte_order=\"LittleEndian\">\n");
        text.Append(CultureInfo.InvariantCulture,
            $"  <ImageData WholeExtent=\"0 {nx - 1} 0 {ny - 1} 0 {nz - 1}\" Origin=\"{origin}\" Spacing=\"{spacing}\">\n");
        text.Append(CultureInfo.InvariantCulture, $"    <Piece Extent=\"0 {nx - 1} 0 {ny - 1} 0 {nz - 1}\">\n      <PointData>\n");
        text.Append(CultureInfo.InvariantCulture,
            $"        <DataArray type=\"Float64\" Name=\"{name}\" NumberOfComponents=\"{components}\" format=\"{format}\">\n");

        if (payload is not null)
        {
            text.Append(payload).Append('\n');
        }
        else
        {
            for (var n = 0; n < nx * ny * nz; n++)
            {
                text.Append("          ").Append(sample).Append('\n');
            }
        }

        text.Append("        </DataArray>\n      </PointData>\n    </Piece>\n  </ImageData>\n</VTKFile>\n");
        return text.ToString();
    }

    /// <summary>The corpus cyclotron with its magnet replaced by a file's, written beside the model.</summary>
    private (JsonObject Document, string Folder) Cyclotron(
        string? vti, string? fileUnit = "T", Action<JsonObject>? element = null)
    {
        var folder = Path.Combine(_root, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);

        if (vti is not null)
        {
            File.WriteAllText(Path.Combine(folder, "map.vti"), vti);
        }

        var magnet = new JsonObject { ["type"] = "importedMagnetic", ["file"] = "map.vti" };

        if (fileUnit is not null)
        {
            magnet["fileUnit"] = fileUnit;
        }

        element?.Invoke(magnet);

        var document = JsonNode.Parse(ExampleModels.Read("cyclotron"))!.AsObject();
        document["schemaVersion"] = "0.30";
        document["fields"] = new JsonArray(magnet);

        return (document, folder);
    }

    private static ModelValidation Validate((JsonObject Document, string Folder) model) =>
        ModelValidator.Validate(ModelJson.Parse(model.Document.ToJsonString()), null, model.Folder);

    private void AssertRefused(ModelValidation validation, string code, string path, string contains)
    {
        foreach (var error in validation.Errors)
        {
            output.WriteLine($"{error.Code} at {error.Path}: {error.Constraint} -- {error.Suggestion}");
        }

        Assert.False(validation.IsValid);
        Assert.Contains(
            validation.Errors,
            e => e.Code == code && e.Path == path && e.Constraint.Contains(contains, StringComparison.Ordinal));

        // AGT-3: a refusal says what to do about it.
        Assert.All(validation.Errors, e => Assert.False(string.IsNullOrWhiteSpace(e.Suggestion)));
    }

    /// <summary>A map read from a file has a grid of its own, which cannot be made finer here, and is not called a formula.</summary>
    [Fact]
    public void ItsMeshIsTheFilesAndCannotBeChecked()
    {
        var (document, folder) = Cyclotron(Vti());
        var path = Path.Combine(folder, "model.json");
        File.WriteAllText(path, document.ToJsonString());

        var refused = Assert.Throws<EinzelException>(() => MeshCommand.Execute(path)).Error;

        Assert.Equal("/fields/0", refused.Path);
        Assert.Contains("read from a file", refused.Constraint, StringComparison.Ordinal);
        Assert.NotEmpty(refused.Suggestion!);
    }

    /// <summary>The file's numbers are in the unit the document says, whichever unit of flux density that is.</summary>
    [Theory]
    [InlineData("T", "0.5", 0.5)]
    [InlineData("mT", "500", 0.5)]
    [InlineData("G", "5000", 0.5)]
    [InlineData("kG", "5", 0.5)]
    [InlineData("uT", "250", 250e-6)]
    public void TheFilesNumbersAreInTheUnitTheDocumentSays(string unit, string z, double tesla)
    {
        var validation = Validate(Cyclotron(Vti($"0 0 {z}"), unit));

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => e.Constraint)));

        var element = Assert.Single(validation.Model!.Fields);
        Assert.Equal(CompiledFieldKind.ImportedMagnetic, element.Kind);
        Assert.True(element.IsMagnetic);

        var field = Assert.IsAssignableFrom<IMagneticField>(FieldAssembly.Build(validation.Model!));

        Assert.Equal(tesla, field.MagneticFieldAt(Vec3.Zero).Z, tesla * 1e-15);
        Assert.Equal(0.0, field.MagneticFieldAt(Vec3.Zero).X);
    }

    /// <summary>The file's Origin and Spacing are meters, and an offset moves the map and its box.</summary>
    [Fact]
    public void TheMapIsWhereItsFileAndOffsetPutIt()
    {
        // The file covers -1 to 1 m in x and y and -0.25 to 0.25 m in z.
        var (document, folder) = Cyclotron(Vti());
        var unmoved = Validate((document, folder));

        document["fields"]![0]!["offset"] = JsonNode.Parse("""{ "value": [3000, 0, 0], "unit": "mm" }""");

        var moved = Validate((document, folder));

        Assert.True(unmoved.IsValid && moved.IsValid);
        Assert.Equal(new FieldRegion(-1.0, 1.0, -1.0, 1.0, -0.25, 0.25), unmoved.Model!.Fields[0].Region);
        Assert.Equal(new FieldRegion(2.0, 4.0, -1.0, 1.0, -0.25, 0.25), moved.Model!.Fields[0].Region);

        var here = (IMagneticField)FieldAssembly.Build(unmoved.Model!);
        var there = (IMagneticField)FieldAssembly.Build(moved.Model!);

        Assert.Equal(0.5, here.MagneticFieldAt(new Vec3(0.5, 0.0, 0.0)).Z);
        Assert.Equal(Vec3.Zero, here.MagneticFieldAt(new Vec3(3.0, 0.0, 0.0)));
        Assert.Equal(Vec3.Zero, there.MagneticFieldAt(new Vec3(0.5, 0.0, 0.0)));
        Assert.Equal(0.5, there.MagneticFieldAt(new Vec3(3.0, 0.0, 0.0)).Z);

        // One file read at one scale is held once, however many times and places it is used.
        Assert.Same(unmoved.Model!.Fields[0].ImportedFlux, moved.Model!.Fields[0].ImportedFlux);
    }

    /// <summary>A named array is the one read, out of a file that holds another first.</summary>
    [Fact]
    public void ANamedArrayIsTheOneRead()
    {
        var two = Vti().Replace(
            "        <DataArray type=\"Float64\" Name=\"B\"",
            "        <DataArray type=\"Float64\" Name=\"H\" NumberOfComponents=\"3\" format=\"ascii\">\n"
            + string.Concat(Enumerable.Repeat("          9 9 9\n", 27))
            + "        </DataArray>\n        <DataArray type=\"Float64\" Name=\"B\"",
            StringComparison.Ordinal);

        var named = Validate(Cyclotron(two, element: magnet => magnet["array"] = "B"));
        var first = Validate(Cyclotron(two));

        Assert.True(named.IsValid && first.IsValid);
        Assert.Equal(0.5, named.Model!.Fields[0].ImportedFlux!.PeakTesla, 1e-15);
        Assert.Equal("H", first.Model!.Fields[0].ImportedFlux!.ArrayName);

        AssertRefused(
            Validate(Cyclotron(two, element: magnet => magnet["array"] = "flux")),
            ErrorCodes.SchemaInvalid, "/fields/0/file", "no array named 'flux'");
    }

    /// <summary>The unit is required, and must be one of flux density.</summary>
    [Fact]
    public void TheUnitIsRequiredAndMustBeAFluxDensity()
    {
        AssertRefused(Validate(Cyclotron(Vti(), fileUnit: null)), ErrorCodes.UnitsRequired, "/fields/0/fileUnit", "carries no unit");
        AssertRefused(Validate(Cyclotron(Vti(), "furlong")), ErrorCodes.UnitsUnknown, "/fields/0/fileUnit", "not a unit");
        AssertRefused(Validate(Cyclotron(Vti(), "V/m")), ErrorCodes.UnitsIncompatible, "/fields/0/fileUnit", "not a magnetic flux density");
    }

    /// <summary>Each thing wrong with the file is refused at the file, saying what.</summary>
    [Fact]
    public void AFileThatCannotBeFlownThroughIsRefusedAtTheFile()
    {
        // No such file.
        AssertRefused(Validate(Cyclotron(null)), ErrorCodes.IoRefused, "/fields/0/file", "could not be read");

        // No file named at all.
        AssertRefused(
            Validate(Cyclotron(Vti(), element: magnet => magnet.Remove("file"))),
            ErrorCodes.SchemaInvalid, "/fields/0/file", "names the file");

        // Binary and appended payloads: the stated subset is ASCII.
        AssertRefused(
            Validate(Cyclotron(Vti(format: "binary", payload: "AQAAAACAAADYAAAA"))),
            ErrorCodes.SchemaInvalid, "/fields/0/file", "only 'ascii' is read");
        AssertRefused(
            Validate(Cyclotron(Vti(format: "appended", payload: string.Empty))),
            ErrorCodes.SchemaInvalid, "/fields/0/file", "only 'ascii' is read");

        // A scalar where a vector is needed.
        AssertRefused(
            Validate(Cyclotron(Vti(sample: "0.5", components: 1))),
            ErrorCodes.SchemaInvalid, "/fields/0/array", "a flux density needs three");

        // A sample that is not a number, which a solver writes where it has no answer.
        var holed = Vti(payload: string.Concat(Enumerable.Range(0, 27).Select(n => n == 14 ? "0 NaN 0.5\n" : "0 0 0.5\n")));

        AssertRefused(
            Validate(Cyclotron(holed)), ErrorCodes.ValueOutOfBounds, "/fields/0/file", "node (2, 1, 1)");
        AssertRefused(
            Validate(Cyclotron(Vti(sample: "0 0 Infinity"))), ErrorCodes.ValueOutOfBounds, "/fields/0/file", "finite number");

        // Not ImageData.
        AssertRefused(
            Validate(Cyclotron("<VTKFile type=\"UnstructuredGrid\"></VTKFile>")),
            ErrorCodes.SchemaInvalid, "/fields/0/file", "not a VTK ImageData document");

        // Cut short.
        AssertRefused(
            Validate(Cyclotron(Vti(payload: "0 0 0.5\n0 0 0.5"))),
            ErrorCodes.SchemaInvalid, "/fields/0/file", "needs 81");

        // One plane of samples.
        AssertRefused(
            Validate(Cyclotron(Vti(nz: 2))), ErrorCodes.ValueOutOfBounds, "/fields/0/file", "at least three nodes");

        // A spacing of nothing.
        AssertRefused(
            Validate(Cyclotron(Vti(spacing: "1 0 0.25"))), ErrorCodes.ValueOutOfBounds, "/fields/0/file", "Spacing must be positive");
    }

    /// <summary>
    /// A model that was not read from a file has no folder to look in, and is refused: it is
    /// never compiled with the magnet left out.
    /// </summary>
    [Fact]
    public void WithNoFolderToLookInTheModelIsRefusedAndNotFlownWithoutItsMagnet()
    {
        var (document, folder) = Cyclotron(Vti());
        var parsed = ModelJson.Parse(document.ToJsonString());

        AssertRefused(
            ModelValidator.Validate(parsed), ErrorCodes.SchemaInvalid, "/fields/0/file", "no folder to look in");

        // The control, and a full path needs no folder.
        Assert.True(ModelValidator.Validate(parsed, null, folder).IsValid);

        document["fields"]![0]!["file"] = Path.Combine(folder, "map.vti");
        Assert.True(ModelValidator.Validate(ModelJson.Parse(document.ToJsonString())).IsValid);

        // And a compiled element put together by hand with no samples is refused by the
        // assembly, the one other way to reach a field without them.
        var model = ModelValidator.Validate(parsed, null, folder).Model!;
        var bare = model with { Fields = [new CompiledField { Kind = CompiledFieldKind.ImportedMagnetic }] };
        var refused = Assert.Throws<EinzelException>(() => FieldAssembly.Build(bare));

        Assert.Equal("/fields/0/file", refused.Error.Path);
    }

    /// <summary>What belongs to one kind of element is refused on the other, and a map takes no region.</summary>
    [Fact]
    public void PropertiesOfOneKindAreRefusedOnTheOther()
    {
        AssertRefused(
            Validate(Cyclotron(Vti(), element: magnet =>
                magnet["fluxDensity"] = JsonNode.Parse("""{ "value": [0, 0, 0.5], "unit": "T" }"""))),
            ErrorCodes.SchemaInvalid, "/fields/0/fluxDensity", "belongs to a uniformMagnetic element");

        var (uniform, folder) = Cyclotron(Vti());
        uniform["fields"] = new JsonArray(JsonNode.Parse(
            """{ "type": "uniformMagnetic", "fluxDensity": { "value": [0, 0, 0.5], "unit": "T" }, "file": "map.vti", "fileUnit": "T" }"""));

        var validation = Validate((uniform, folder));

        AssertRefused(validation, ErrorCodes.SchemaInvalid, "/fields/0/file", "belongs to an importedMagnetic element");
        Assert.Contains(validation.Errors, e => e.Path == "/fields/0/fileUnit");

        AssertRefused(
            Validate(Cyclotron(Vti(), element: magnet => magnet["region"] = JsonNode.Parse(
                """
                { "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 10, "unit": "mm" },
                  "minY": { "value": 0, "unit": "mm" }, "maxY": { "value": 10, "unit": "mm" },
                  "minZ": { "value": 0, "unit": "mm" }, "maxZ": { "value": 10, "unit": "mm" } }
                """))),
            ErrorCodes.SchemaInvalid, "/fields/0/region", "may not declare a region");
    }

    /// <summary>
    /// A map with space charge validates, and a pushed packet flies through it as through the
    /// declared magnet: every ion of the cyclotron example, launched along +x from the plane
    /// x = 0 at one speed in a map holding 0.5 T everywhere, first crosses the detector plane
    /// half a radius behind seven twelfths of a turn later, (7/6) pi m / (q B). One real ion
    /// spread over the trajectories, millimeters apart, so the mutual push is worth parts in
    /// 1e9 of the time.
    /// </summary>
    [Theory]
    [InlineData("direct")]
    [InlineData("pic")]
    public void APushedPacketFliesThroughAMap(string method)
    {
        var model = Cyclotron(Vti());
        model.Document["transport"]!["spaceCharge"] = method;
        model.Document["source"]!["cloud"] = JsonNode.Parse(
            """{ "ions": 24, "population": 1, "seed": 7, "transverseSpread": { "value": 5.0, "unit": "mm" } }""");

        var validation = Validate(model);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => e.Constraint)));

        var path = Path.Combine(model.Folder, "model.json");
        File.WriteAllText(path, model.Document.ToJsonString());

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;
        int exit;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            exit = Program.Main(["run", path, "--json"]);
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }

        Assert.True(exit == 0, stderr.ToString() + stdout);

        var species = Einzel.Transport.IonSpecies.FromMassToCharge(100.0, 1);
        var expectedUs = 1e6 * 7.0 * Math.PI * species.MassSi / (6.0 * species.ChargeSi * 0.5);

        using var result = JsonDocument.Parse(stdout.ToString());
        var ensemble = result.RootElement.GetProperty("ensemble");
        var events = ensemble.GetProperty("events").EnumerateArray().ToList();

        Assert.Equal(24, ensemble.GetProperty("arrived").GetInt32());
        Assert.Contains("spacecharge.modeled", stdout.ToString(), StringComparison.Ordinal);

        foreach (var one in events)
        {
            Assert.Equal("StopConditionMet", one.GetProperty("outcome").GetString());

            // The grid's push, on 24 macroparticles of one real ion, is no larger than the direct
            // sum's; both well under a part in 1e6 of the time. With the map's B ignored no ion
            // arrives at all.
            Assert.Equal(1.0, one.GetProperty("timeUs").GetDouble() / expectedUs, 6);
        }
    }

    /// <summary>The diffusive mode, as the model's own or in a phase, refuses a map by name.</summary>
    [Fact]
    public void TheDiffusiveModeRefusesAMap()
    {
        var folder = Path.Combine(_root, "diffusive");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "map.vti"), Vti());

        var tube = JsonNode.Parse(ExampleModels.Read("drift-tube-diffusion"))!.AsObject();
        tube["schemaVersion"] = "0.30";
        tube["fields"]!.AsArray().Add(JsonNode.Parse("""{ "type": "importedMagnetic", "file": "map.vti", "fileUnit": "T" }"""));

        AssertRefused(Validate((tube, folder)), ErrorCodes.RegimeInvalid, "/fields/1", "diffusive mode");

        var phased = Cyclotron(Vti());
        phased.Document["sequence"] = JsonNode.Parse(
            """
            [
              { "name": "thermalize", "duration": { "value": 1, "unit": "us" }, "mode": "diffusion" },
              { "name": "fly", "duration": { "value": 49, "unit": "us" }, "mode": "trajectory" }
            ]
            """);

        AssertRefused(Validate(phased), ErrorCodes.RegimeInvalid, "/fields/0", "diffusive mode");
    }

    /// <summary>A time of birth is refused beside a map, as beside a declared magnet.</summary>
    [Fact]
    public void ABirthWindowRefusesAMap()
    {
        var model = Cyclotron(Vti());
        model.Document["source"]!["cloud"] = JsonNode.Parse(
            """{ "ions": 8, "seed": 3, "birthWindow": { "value": 2.0, "unit": "us" } }""");

        AssertRefused(Validate(model), ErrorCodes.RegimeInvalid, "/source/cloud/birthWindow", "magnetic field");
    }

    /// <summary>A phase that moves the map is refused: there is no time-varying B.</summary>
    [Fact]
    public void APhaseThatMovesTheMapIsRefused()
    {
        var model = Cyclotron(Vti(), element: magnet =>
            magnet["offset"] = JsonNode.Parse("""{ "expression": ["shift", "0 * shift", "0 * shift"] }"""));

        model.Document["parameters"] = JsonNode.Parse(
            """{ "shift": { "value": 0.0, "unit": "mm", "description": "where the map is put along x" } }""");
        model.Document["sequence"] = JsonNode.Parse(
            """
            [
              { "name": "here", "duration": { "value": 1, "unit": "us" } },
              { "name": "there", "duration": { "value": 49, "unit": "us" },
                "set": { "shift": { "value": 5.0, "unit": "mm" } } }
            ]
            """);

        AssertRefused(Validate(model), ErrorCodes.SchemaInvalid, "/fields/0/offset", "static in this build");

        // The control: the same timeline leaving the map where it is.
        model.Document["sequence"]![1]!["set"] = new JsonObject();
        var held = Validate(model);
        Assert.True(held.IsValid, string.Join("; ", held.Errors.Select(e => e.Constraint)));
    }

    /// <summary>The mode comparison refuses a map by name before either side runs.</summary>
    [Fact]
    public void EinzelCompareRefusesAMapByName()
    {
        var (document, folder) = Cyclotron(Vti());
        var path = Path.Combine(folder, "model.json");
        File.WriteAllText(path, document.ToJsonString());

        var refused = Assert.Throws<EinzelException>(() => ModeComparison.Execute(path, 4));

        Assert.Equal("/fields/0", refused.Error.Path);
        Assert.Contains("cannot apply a magnetic field", refused.Error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// A map can turn an ion launched away from its detector, and a map of zeros cannot.
    /// </summary>
    [Fact]
    public void AMapCountsAsSomethingThatCanTurnAnIonRound()
    {
        (JsonObject, string) Away(string sample)
        {
            var model = Cyclotron(Vti(sample));
            model.Document["detector"]!["planePoint"] = JsonNode.Parse("""{ "value": [-10, 0, 0], "unit": "mm" }""");
            return model;
        }

        Assert.True(Validate(Away("0 0 0.5")).IsValid);
        AssertRefused(
            Validate(Away("0 0 0")), ErrorCodes.ValueOutOfBounds, "/source/direction", "no field element can turn it around");
    }

    /// <summary>
    /// The corpus example runs to the declared sector's closed form, says how large the field
    /// is on the box's faces, and records the file as an input; and the file edited is drift.
    /// </summary>
    [Fact]
    public void TheRunSaysTheEdgeRecordsTheFileAndAnEditedFileIsDrift()
    {
        Assert.Equal(0, Invoke("init", _root).Exit);

        var read = Path.Combine(_root, "models", "read.json");
        var declared = Path.Combine(_root, "models", "declared.json");

        Assert.Equal(0, Invoke("new", read, "--from-example", "magnetic-sector-imported").Exit);
        Assert.Equal(0, Invoke("new", declared, "--from-example", "magnetic-sector-180").Exit);

        var run = Run(read);
        var time = run.GetProperty("flightTime").GetProperty("value").GetDouble();
        var uniform = Run(declared).GetProperty("flightTime").GetProperty("value").GetDouble();

        // t = 15 mm / v + pi m / (|q| B), for m/z 100 from the dalton and the elementary charge.
        const double Mass = 100.0 * 1.66053906892e-27;
        const double Charge = 1.602176634e-19;
        var v = Math.Sqrt(2.0 * Charge * 1000.0 / Mass);
        var exact = ((0.015 / v) + (Math.PI * Mass / (Charge * 0.5))) * 1e6;

        output.WriteLine($"read from the file: {time:R} us; declared: {uniform:R} us; closed form {exact:R} us");

        Assert.Equal(exact, time, exact * 1e-9);
        Assert.Equal(uniform, time, exact * 1e-12);

        // The edge, on the number: Qualified, with the largest |B| on the faces.
        var warning = run.GetProperty("flightTime").GetProperty("warnings").EnumerateArray()
            .Single(w => w.GetProperty("code").GetString() == "field.imported-magnet-edge");

        Assert.Equal("Qualified", warning.GetProperty("severity").GetString());
        Assert.Contains("on that box's faces is 0.5 T", warning.GetProperty("message").GetString(), StringComparison.Ordinal);

        // The file is an input of the run.
        var input = Assert.Single(run.GetProperty("manifest").GetProperty("inputHashes").EnumerateObject().ToList());
        Assert.Equal("models/magnetic-sector-imported.flux.vti", input.Name);

        var (clean, cleanOut, _) = Invoke("verify", "--project", _root);
        Assert.True(clean == 0, cleanOut);

        // The same map a part in five hundred stronger: another magnet.
        var map = Path.Combine(_root, "models", "magnetic-sector-imported.flux.vti");
        File.WriteAllText(map, File.ReadAllText(map).Replace("0 0 500", "0 0 501", StringComparison.Ordinal));

        var (changed, changedOut, changedError) = Invoke("verify", "--project", _root);

        output.WriteLine(changedOut + changedError);
        Assert.NotEqual(0, changed);
        Assert.Contains("magnetic-sector-imported.flux.vti", changedOut + changedError, StringComparison.Ordinal);

        // And the edited map is read, not answered from what was held: a run now is the
        // stronger magnet's, later by the change in half a period.
        var stronger = Run(read).GetProperty("flightTime").GetProperty("value").GetDouble();
        var expected = ((0.015 / v) + (Math.PI * Mass / (Charge * 0.501))) * 1e6;

        Assert.Equal(expected, stronger, expected * 1e-9);
    }

    /// <summary>
    /// <c>einzel probe</c> reports the map's flux density where it is asked, and none outside
    /// the map's box.
    /// </summary>
    [Fact]
    public void AProbeReadsTheMapsFluxDensity()
    {
        var (document, folder) = Cyclotron(Vti("0 0 250"), "mT");
        var path = Path.Combine(folder, "model.json");
        File.WriteAllText(path, document.ToJsonString());

        double[] Flux(string point)
        {
            var (exit, stdout, stderr) = Invoke("probe", path, "--at-mm", point, "--json");

            Assert.True(exit == 0, stdout + stderr);

            using var parsed = JsonDocument.Parse(stdout);
            var sample = parsed.RootElement.GetProperty("samples")[0];

            Assert.Equal(0.0, sample.GetProperty("potentialV").GetDouble());
            return [.. sample.GetProperty("fluxDensityT").EnumerateArray().Select(c => c.GetDouble())];
        }

        Assert.Equal([0.0, 0.0, 0.25], Flux("100,200,50"));

        // The file's box ends at x = 1000 mm.
        Assert.Equal([0.0, 0.0, 0.0], Flux("1500,0,0"));
    }

    /// <summary>
    /// A map beside a solved geometry leaves the geometry's applied range what it was: a magnet
    /// holds no potential, so it takes no part in what the conductors bound.
    /// </summary>
    /// <remarks>
    /// Counted as an element that should hold a potential and has no electrodes, a map made the
    /// range unknown, and a potential surface of the lens lost the bound it is drawn within.
    /// </remarks>
    [Fact]
    public void AMapBesideASolvedGeometryLeavesItsAppliedRangeAlone()
    {
        Directory.CreateDirectory(_root);

        var plain = Path.Combine(_root, "lens.json");
        Assert.Equal(0, Invoke("new", plain, "--from-template", "einzel-lens").Exit);

        var withMap = JsonNode.Parse(File.ReadAllText(plain))!.AsObject();
        withMap["schemaVersion"] = "0.30";
        withMap["fields"]!.AsArray().Add(
            JsonNode.Parse("""{ "type": "importedMagnetic", "file": "map.vti", "fileUnit": "uT" }"""));

        var mapped = Path.Combine(_root, "lens-in-a-field.json");
        File.WriteAllText(mapped, withMap.ToJsonString());
        File.WriteAllText(Path.Combine(_root, "map.vti"), Vti("0 0 50"));

        var bare = FieldProbe.Open(plain).AppliedRange(0.0, cycleMean: false);
        var beside = FieldProbe.Open(mapped).AppliedRange(0.0, cycleMean: false);

        // The lens holds ground and its 500 V center tube.
        Assert.Equal((0.0, 500.0), bare);
        Assert.Equal(bare, beside);
    }

    /// <summary>A map whose samples are zero on every face says the edge is no jump.</summary>
    [Fact]
    public void AMapThatHasDecayedAtItsFacesSaysSo()
    {
        // Zero everywhere but the middle node of 3 x 3 x 3.
        var decayed = Vti(payload: string.Concat(Enumerable.Range(0, 27).Select(n => n == 13 ? "0 0 0.5\n" : "0 0 0\n")));
        var validation = Validate(Cyclotron(decayed));

        Assert.True(validation.IsValid);

        var (_, warnings) = FieldAssembly.BuildReported(validation.Model!);
        var edge = Assert.Single(warnings, w => w.Code == "field.imported-magnet-edge");

        output.WriteLine(edge.Message);
        Assert.Contains("is 0 T", edge.Message, StringComparison.Ordinal);
        Assert.Contains("the edge is not a jump", edge.Message, StringComparison.Ordinal);
        Assert.Equal(Core.Results.WarningSeverity.Qualified, edge.Severity);
    }

    /// <summary>The schema an agent reads carries the element, by reflection.</summary>
    [Fact]
    public void TheSchemaCarriesTheElement()
    {
        var schema = ModelSchemaWriter.Write();

        Assert.Contains("importedMagnetic", schema, StringComparison.Ordinal);
        Assert.Contains("fileUnit", schema, StringComparison.Ordinal);
        Assert.Contains("\"0.30\"", schema, StringComparison.Ordinal);
    }

    private JsonElement Run(string path)
    {
        var (exit, stdout, stderr) = Invoke("run", path, "--json", "--progress", "0", "--project", _root);

        Assert.True(exit == 0 && stdout.TrimStart().StartsWith('{'), $"exit {exit}: {stdout}{stderr}");

        return JsonDocument.Parse(stdout).RootElement.Clone();
    }

    private static (int Exit, string Stdout, string Stderr) Invoke(params string[] args)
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
