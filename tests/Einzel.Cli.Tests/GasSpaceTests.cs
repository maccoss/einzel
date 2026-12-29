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
        var compiled = ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(File.ReadAllText(model), Io.ModelJson.Options)!).Model!;

        output.WriteLine($"{profile.ApertureMm:F3} mm");
        Assert.Equal((compiled.DetectorPoint - compiled.SourcePosition).Length * 1e3, profile.ApertureMm, 1e-9);
    }

    private string New(string from, string name)
    {
        InitCommand.Execute(_root, withGit: false);
        var model = Path.Combine(_root, "models", "one.json");
        Assert.Equal(0, Program.Main(["new", model, from, name]));

        return model;
    }
}
