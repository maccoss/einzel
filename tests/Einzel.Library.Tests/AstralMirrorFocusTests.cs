using System.Text.Json;

using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Library;
using Einzel.Transport;
using Einzel.Transport.Integration;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// That each of the Astral template's two mirrors sends back ions of 3900 to 4100 eV at one time.
/// </summary>
/// <remarks>
/// <para>
/// The condition the design paper states, and the one the board gap and the third and fourth
/// electrodes' voltages are solved for: the drift period stationary at 3900, 4000 and 4100 eV.
/// Nothing checked it. The voltages shipped for three months had been solved on a layout whose
/// far mirror lacked the back wall and the gap beside electrode 0, timing one reflection off
/// that mirror; with both mirrors as they ship the period fell by 1.4 parts per million an
/// electronvolt, which a flight of one ion does not show and a packet does, as a peak seven
/// times too wide.
/// </para>
/// <para>
/// <b>Each mirror by itself</b>, for that reason: a whole period with one mirror focused and
/// one not is only half wrong.
/// </para>
/// </remarks>
public sealed class AstralMirrorFocusTests(ITestOutputHelper output)
{
    /// <summary>The time of one reflection is level across the window for the near mirror and the far one.</summary>
    /// <param name="asShipped">
    /// The template's own voltages; or, as the control, the ones it shipped with before.
    /// </param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EachMirrorReturnsEveryEnergyAtOnce(bool asShipped)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(DeviceTemplates.Read("astral-3d"), Io.ModelJson.Options)!;

        // The two cross-sections alone: the foil steers the drift, and these ions have none.
        var validation = ModelValidator.Validate(
            document with { Fields = [.. document.Fields!.Take(2)] },
            asShipped
                ? null
                : new Dictionary<string, Quantity>
                {
                    ["boardGap"] = Quantity.From(41.43, "mm"),
                    ["mirrorU3"] = Quantity.From(0.9740, "1"),
                    ["mirrorU4"] = Quantity.From(1.4815, "1"),
                });

        Assert.True(validation.IsValid, validation.IsValid ? string.Empty : validation.Errors[0].Constraint);

        var model = validation.Model!;
        var field = FieldAssembly.Build(model);
        var species = IonSpecies.FromModel(model);
        var middle = new Vec3(model.SourcePosition.X, 0.0, 0.225);

        foreach (var (mirror, way) in new[] { ("near", -1.0), ("far", 1.0) })
        {
            var times = new List<double>();

            for (var energy = 3900.0; energy <= 4100.0; energy += 25.0)
            {
                var speed = Math.Sqrt(2.0 * energy * species.ChargeSi / species.MassSi);

                // From a tenth of a millimeter past the mid-plane, into the mirror and back to the plane.
                var flown = TrajectoryIntegrator.Integrate(
                    new PhaseState(middle + new Vec3(way * 1e-4, 0.0, 0.0), new Vec3(way * speed, 0.0, 0.0)),
                    species,
                    field,
                    new IntegrationSettings { RelativeTolerance = 1e-11, MaximumFlightTime = 100e-6 },
                    (in PhaseState state) => way * (state.Position.X - middle.X));

                Assert.Equal(TrajectoryOutcome.StopConditionMet, flown.Outcome);
                times.Add(flown.FlightTimeSeconds);
            }

            var apart = (times.Max() - times.Min()) / times[times.Count / 2] * 1e6;

            output.WriteLine(
                $"{mirror} mirror: {times[times.Count / 2] * 1e6:F6} us at 4000 eV; 3900 to 4100 eV within {apart:F2} ppm: "
                + string.Join(" ", times.Select(t => $"{((t / times[times.Count / 2]) - 1.0) * 1e6:+0.00;-0.00;0}")));

            // A peak at a resolving power of 100,000 is 5 ppm wide. The voltages this replaced
            // gave 283 ppm on both mirrors.
            Assert.True(asShipped ? apart <= 5.0 : apart >= 100.0, $"{mirror}: {apart:F2} ppm");
        }
    }
}
