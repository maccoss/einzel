using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Model;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>The gas is compared with the space it is in, and not with a slot or with the box the field is solved in.</summary>
public sealed class GasSpaceTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-gasspace-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, true);

    /// <summary>The shipped trap: helium between rods 8 mm apart, whose ions leave by a slot of a quarter of one.</summary>
    [Fact]
    public void ATrapsHeliumIsAskedAboutTheSpaceBetweenItsRods()
    {
        var model = New("--from-template", "linear-ion-trap");

        var profile = RegimeCommand.Execute(model, 16);

        output.WriteLine($"{profile.ApertureMm:F2} mm, Kn {profile.Samples[0].Knudsen:F2}, ion {profile.Samples.Min(s => s.MeanFreePathMm):F2} mm");
        Assert.InRange(profile.ApertureMm, 6.0, 9.0);
        Assert.All(profile.Samples, s => Assert.Equal(s.GasMeanFreePathMm / profile.ApertureMm, s.Knudsen, 1e-9 * s.Knudsen));
        Assert.DoesNotContain(profile.Excursions, e => e.Code == "regime.knudsen-continuum");
    }

    /// <summary>Where the way is clear of metal it is the way itself, or the box.</summary>
    [Fact]
    public void WithNoMetalItIsTheWayToTheDetector()
    {
        var model = New("--from-example", "gas-flow-carry");
        var profile = RegimeCommand.Execute(model, 8);
        var compiled = Compiled(model);

        output.WriteLine($"{profile.ApertureMm:F3} mm");
        Assert.Equal((compiled.DetectorPoint - compiled.SourcePosition).Length * 1e3, profile.ApertureMm, 1e-9);
    }

    /// <summary>Of several boxes it is the widest one's shortest side, and never more than that where the metal is further.</summary>
    [Fact]
    public void OfSeveralBoxesItIsTheWidest()
    {
        var model = Compiled(New("--from-template", "linear-ion-trap-3d"));
        var sides = model.Fields.Select(f => f.Solve3D!)
            .Select(b => new[] { b.MaxX - b.MinX, b.MaxY - b.MinY, b.MaxZ - b.MinZ }.Min()).ToList();

        output.WriteLine(string.Join(", ", sides.Select(s => $"{s * 1e3:F2} mm")));
        Assert.True(sides.Max() > 1.1 * sides.Min());
        Assert.Equal(sides.Max(), RunCommand.GasSpace(model, Fields.FieldFreeSpace.Instance), 1e-12);
    }

    /// <summary>A round box is solved for half of what it is across, and one with a mirror in it for half of what it is long.</summary>
    /// <param name="template">The template.</param>
    /// <param name="round">Whether it is of revolution.</param>
    /// <param name="mirrored">Whether it is reflected.</param>
    [Theory]
    [InlineData("empty-round-box", true, false)]
    [InlineData("empty-flat-box", false, false)]
    [InlineData("empty-flat-box", false, true)]
    [InlineData("empty-round-box", true, true)]
    public void AHalfIsTakenWhole(string template, bool round, bool mirrored)
    {
        var path = New("--from-template", template);

        if (mirrored)
        {
            var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            document["fields"]![0]!["solve"]!["reflectAboutX"] = document["fields"]![0]!["solve"]!["maxX"]!.DeepClone();
            File.WriteAllText(path, document.ToJsonString());
        }

        var model = Compiled(path);
        var box = model.Fields.Single(f => f.Solve is not null).Solve!;
        var expected = Math.Min(box.MaxX - box.MinX, box.MaxY - box.MinY);

        // Narrow enough along x for its length to be what counts.
        model = model with { Fields = [.. model.Fields.Select(f => f.Solve is null ? f : f with { Solve = f.Solve with { MinX = f.Solve.MaxX - (0.5 * f.Solve.MaxY) } })] };
        expected = Math.Min((mirrored ? 1.0 : 0.5) * box.MaxY, round ? 2.0 * box.MaxY : expected);

        Assert.Equal(round, box.Symmetry == SolveSymmetry.Cylindrical);
        Assert.Equal(expected, RunCommand.GasSpace(model, Fields.FieldFreeSpace.Instance), 1e-12);
        Assert.Equal((round ? 2.0 : 1.0) * (box.MaxY - box.MinY), RunCommand.GasSpace(Compiled(path), Fields.FieldFreeSpace.Instance), 1e-12);
    }

    /// <summary>What a run, a preview and an inspection say of a gas that moves is of how fast the ion goes through it.</summary>
    [Fact]
    public void AMovingGasIsMetAtTheSpeedBetweenTheTwo()
    {
        var path = New("--from-example", "gas-flow-carry");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var gas = document["transport"]!["gas"]!;
        gas["model"] = "hardSphere";
        gas["crossSection"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 250, "unit": "angstrom^2" }""");
        gas["driftVelocity"]!["value"] = new System.Text.Json.Nodes.JsonArray(3000.0, 0.0, 0.0);
        File.WriteAllText(path, document.ToJsonString());

        var model = Compiled(path);
        var (declared, ion) = (DeclaredFlight.GasFor(model), Transport.IonSpecies.FromModel(model));
        var through = (model.SourceDirection * model.LaunchSpeedSi() - new Core.Geometry.Vec3(3000.0, 0.0, 0.0)).Length;
        var expected = declared.MeanFreePathSi(ion.MassSi, ion.ChargeSi, through) * 1e3;

        Assert.Equal(expected, RegimeCommand.Execute(path, 8).Samples[0].MeanFreePathMm, 1e-9 * expected);

        var (run, _) = RunCommand.Execute(path, new Project.ProjectLayout(_root), exportVtu: false, DateTimeOffset.UnixEpoch);
        Assert.Equal(expected, run!.Regime!.MeanFreePathMm, 1e-9 * expected);
        Assert.True(Math.Abs(expected - (declared.MeanFreePathSi(ion.MassSi, ion.ChargeSi, model.LaunchSpeedSi()) * 1e3)) > 0.05 * expected);
    }

    /// <summary>A study of ions in a gas too thick for them to have trajectories says so, whatever its figure, and a run's own figures do not each say it again.</summary>
    /// <param name="figure">The figure.</param>
    [Theory]
    [InlineData("flightTime")]
    [InlineData("transmission")]
    [InlineData("confined")]
    public void AStudySaysWhatGasItsIonsWereIn(string figure)
    {
        var path = New("--from-example", "gas-flow-carry");
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        document["transport"]!["gas"]!["pressure"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 0.05, "unit": "mbar" }""");
        document["transport"]!["maximumFlightTime"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "value": 20, "unit": "us" }""");
        File.WriteAllText(path, document.ToJsonString());

        var model = Compiled(path);
        var said = new List<Core.Results.ValidityWarning>();

        FiguresOfMerit.Evaluator(figure, ions: 4, report: said.Add)(model);

        var thick = said.First(w => w.Code == "regime.trajectory-above-validity");
        output.WriteLine(thick.Message);
        Assert.Contains("over the longest flight allowed", thick.Message, StringComparison.Ordinal);

        // How many of four are still in it, which there is an answer to whether or not any arrive.
        var heard = new List<Core.Results.ValidityWarning>();
        var (_, _, _, warnings) = FiguresOfMerit.Measure("confined", model with { Cloud = model.Cloud with { Ions = 4 } }, ions: 4, report: heard.Add)!;
        Assert.Contains(heard, w => w.Code == "regime.trajectory-above-validity");
        Assert.DoesNotContain(warnings, w => w.Code.StartsWith("regime.", StringComparison.Ordinal));

        Assert.Contains("over this flight", PreviewCommand.Execute(path).FlightTime.Warnings.First(w => w.Code == "regime.trajectory-above-validity").Message, StringComparison.Ordinal);
    }

    private static CompiledModel Compiled(string path) =>
        ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(File.ReadAllText(path), Io.ModelJson.Options)!).Model!;

    private string New(string from, string name)
    {
        InitCommand.Execute(_root, withGit: false);
        var model = Path.Combine(_root, "models", "one.json");
        Assert.Equal(0, Program.Main(["new", model, from, name]));

        return model;
    }
}
