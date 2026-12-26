using Einzel.Core.Model;
using Einzel.Io;

namespace Einzel.Io.Tests;

/// <summary>What a gas may say about how its cross section falls with speed (schema 0.36).</summary>
public sealed class CrossSectionSpeedDocumentTests
{
    private static ModelValidation Validate(string gas) => ModelValidator.Validate(ModelJson.Parse(
        """
        { "schemaVersion": "0.36", "name": "gas",
          "parameters": { "falloff": { "value": 0.24, "unit": "1" } },
          "ion": { "massToCharge": { "value": 524.3, "unit": "Da" }, "chargeNumber": 1 },
          "source": { "accelerationPotential": { "value": 10, "unit": "V" },
                      "position": { "value": [0, 0, 0], "unit": "mm" }, "direction": { "value": [1, 0, 0] } },
          "fields": [{ "type": "uniform", "field": { "value": [100, 0, 0], "unit": "V/m" } }],
          "detector": { "planePoint": { "value": [10, 0, 0], "unit": "mm" }, "normal": { "value": [-1, 0, 0] } },
          "transport": { "maximumFlightTime": { "value": 1, "unit": "ms" }, "gas": {
            "pressure": { "value": 1e-3, "unit": "mbar" }, "mass": { "value": 4.0026, "unit": "Da" },
        """ + gas + "} } }"));

    private const string Sphere = "\"model\": \"hardSphere\", \"crossSection\": { \"value\": 160, \"unit\": \"Å^2\" }";

    [Theory]
    [InlineData("", 0.0)]
    [InlineData(", \"crossSectionSpeedExponent\": { \"value\": 0.24, \"unit\": \"1\" }", 0.24)]
    [InlineData(", \"crossSectionSpeedExponent\": { \"expression\": \"falloff\" }", 0.24)]
    public void ItIsReadAndARigidSphereIsWhatLeavingItOutMeans(string declared, double expected)
    {
        var read = Validate(Sphere + declared);

        Assert.True(read.IsValid, string.Join("; ", read.Errors.Select(e => e.Constraint)));
        Assert.Equal(expected, read.Model!.Gas.CrossSectionSpeedExponent);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.0)]
    public void APowerTheCollisionScheduleCannotBoundIsRefused(double power) => Refused(
        Validate($"{Sphere}, \"crossSectionSpeedExponent\": {{ \"value\": {power:0.0}, \"unit\": \"1\" }}"));

    [Fact]
    public void AModelWithoutACrossSectionHasNoneToFall() => Refused(Validate(
        "\"model\": \"langevin\", \"polarizability\": { \"value\": 0.205, \"unit\": \"Å^3\" }, "
        + "\"crossSectionSpeedExponent\": { \"value\": 0.24, \"unit\": \"1\" }"));

    private static void Refused(ModelValidation read)
    {
        Assert.False(read.IsValid);
        Assert.Contains(read.Errors, e => e.Path == "/transport/gas/crossSectionSpeedExponent");
    }
}
