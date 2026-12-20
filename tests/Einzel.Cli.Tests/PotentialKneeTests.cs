using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Library;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The potential scale bends where the drawn electrodes fall into groups more than a decade
/// apart, so a low-voltage trap beside a kilovolt detector still has its field drawn.
/// </summary>
/// <remarks>
/// <para>
/// <b>The defect.</b> The viewport spaced twelve equipotential levels evenly across the whole
/// potential range. On the three-section linear ion trap that range is set by its -15 kV
/// conversion dynodes, so the levels were 2.6 kV apart and none fell inside the trap, whose RF
/// is 257 V: the picture showed the detectors' field and not the instrument's.
/// </para>
/// <para>
/// <b>What must not move.</b> A model whose electrodes all lie within a decade - the einzel lens,
/// a quadrupole, a graded ring stack - is drawn on the linear scale it always was, levels and
/// colors to the bit.
/// </para>
/// </remarks>
public sealed class PotentialKneeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-knee-").FullName;

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Electrodes within a decade of each other leave the scale linear.</summary>
    [Fact]
    public void ElectrodesWithinADecadeKeepALinearScale()
    {
        // A lens: one potential beside ground.
        Assert.Null(Shading.Knee([Rod("entrance", 0, 0), Rod("center", 500, 0), Rod("exit", 0, 0)]));

        // A quadrupole in antiphase: one magnitude.
        Assert.Null(Shading.Knee([Rod("x", 0, 500), Rod("y", 0, -500)]));

        // A graded chain from half a volt to forty: neighbors never a decade apart, however far
        // the ends are. The smallest potential is not the knee - a funnel is not bent.
        var chain = Enumerable.Range(1, 80).Select(k => Rod($"ring-{k}", 0.5 * k, 0)).ToArray();

        Assert.Null(Shading.Knee(chain));
    }

    /// <summary>
    /// A gap of more than a decade bends the scale a tenth of the way up the lower group.
    /// </summary>
    /// <remarks>
    /// The three-section trap's drawn electrodes: center rods at +-257 V of RF, end rods at
    /// 3 V of DC on that RF (peaks 260 and -254), 20 V lenses, grounded housing and shields, and
    /// -15 kV dynodes. The widest gap between neighbors is 260 V to 15 kV, a factor of 58, so
    /// the knee is 26 V; the 20 V to 254 V step, a factor of 12.7, is the smaller gap and is not
    /// the one chosen.
    /// </remarks>
    [Fact]
    public void AGapOfMoreThanADecadeSetsTheKnee()
    {
        ConductorSurface[] trap =
        [
            Rod("centerX", 0, 257), Rod("centerY", 0, -257),
            Rod("endX", 3, 257), Rod("endY", 3, -257),
            Rod("lens", 20, 0), Rod("housing", 0, 0), Rod("shield", 0, 0),
            Rod("dynode", -15000, 0),
        ];

        var knee = Shading.Knee(trap);

        output.WriteLine($"knee {knee} V");

        Assert.Equal(26.0, knee!.Value, 12);
    }

    /// <summary>On a bent scale ground stays neutral, antiphase stays opposite, and the ends are the ends.</summary>
    [Fact]
    public void TheBentScaleIsOddAndMonotone()
    {
        const double span = 15000.0;
        const double knee = 26.0;

        Assert.Equal(0.5, Shading.Fraction(0.0, span, knee), 15);
        Assert.Equal(1.0, Shading.Fraction(span, span, knee), 12);
        Assert.Equal(0.0, Shading.Fraction(-span, span, knee), 12);

        var previous = -1.0;

        foreach (var volts in new[] { -15000.0, -2000, -257, -26, -1, 0, 1, 26, 257, 2000, 15000 })
        {
            var at = Shading.Fraction(volts, span, knee);

            Assert.True(at > previous, $"{volts} V at {at} is not past {previous}");
            Assert.Equal(1.0 - at, Shading.Fraction(-volts, span, knee), 12);

            previous = at;
        }

        // The point of it: the trap's rods are no longer a pale sliver beside ground. Linear,
        // 257 V of 15 kV is 0.509 of the way along; bent at 26 V it is past 0.69.
        Assert.True(Shading.Fraction(257.0, span, null) < 0.51);
        Assert.True(Shading.Fraction(257.0, span, knee) > 0.69);
    }

    /// <summary>Without a knee the fraction is the expression every picture used before it existed.</summary>
    [Fact]
    public void ALinearScaleIsTheOldExpressionToTheBit()
    {
        foreach (var span in new[] { 1.0, 500.0, 15000.0 })
        {
            foreach (var volts in new[] { -2 * span, -span, -0.3 * span, 0.0, 0.1234567 * span, span, 3 * span })
            {
                var old = 0.5 + (0.5 * Math.Clamp(volts / span, -1.0, 1.0));

                Assert.Equal(old, Shading.Fraction(volts, span, null));
            }
        }
    }

    /// <summary>
    /// Without a knee the levels are the twelve evenly spaced ones; with one, the same twelve and
    /// three more either side of ground inside the lower group.
    /// </summary>
    /// <remarks>
    /// The evenly spaced levels are kept where they were whatever the knee, because the first
    /// version respaced them on the arcsinh scale and, on the Astral analyzer, took the mirrors'
    /// own field lines away to draw the fringe of its few-volt stripes.
    /// </remarks>
    [Fact]
    public void TheEvenLevelsStayAndTheLowerGroupGetsItsOwn()
    {
        var even = Enumerable.Range(1, 12).Select(n => -15000.0 + (15280.0 * n / 13.0)).ToList();

        Assert.Equal(even, ViewportCommand.LevelValues(-15000.0, 280.0, 15000.0, null));

        var bent = ViewportCommand.LevelValues(-15000.0, 280.0, 15000.0, 26.0);

        output.WriteLine(string.Join(", ", bent.Select(v => v.ToString("F1"))));

        Assert.All(even, v => Assert.Contains(v, bent));
        Assert.Equal([-195.0, -130.0, -65.0, 65.0, 130.0, 195.0], bent.Except(even).ToList());

        // A lower group past the picture's range adds nothing outside it.
        Assert.DoesNotContain(ViewportCommand.LevelValues(-15000.0, 100.0, 15000.0, 26.0), v => v > 100.0);
    }

    /// <summary>
    /// A low-voltage trap beside a kilovolt electrode gets equipotentials inside the trap.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The 2-D linear ion trap, solved in seconds, with its cage (the two detector walls and the housing) put at -15 kV:
    /// the same mix of potentials as the three-section trap, which takes minutes. Linear, its
    /// twelve levels are 2.5 kV apart and at most one can fall within the rods' 257 V. Bent,
    /// several do.
    /// </para>
    /// <para>
    /// The control is the template as shipped, every wall grounded: no knee, and its levels are
    /// exactly the evenly spaced ones between the range's ends.
    /// </para>
    /// </remarks>
    [Fact]
    public void AKilovoltCageDoesNotHideTheTrapsField()
    {
        var shipped = Write("shipped", DeviceTemplates.Read("linear-ion-trap"));
        var walled = Write("walled", WithWallAt(DeviceTemplates.Read("linear-ion-trap"), -15000.0));

        var plain = ViewportCommand.Execute(shipped, samplesPerPath: 16);
        var bent = ViewportCommand.Execute(walled, samplesPerPath: 16);

        var inTrap = bent.Equipotentials.Count(e => Math.Abs(e.PotentialVolts) < 257.0);
        var inTrapLinear = plain.Equipotentials.Count(e => Math.Abs(e.PotentialVolts) < 257.0);

        output.WriteLine($"shipped: knee {plain.PotentialKneeVolts?.ToString() ?? "none"}, "
            + $"levels {string.Join(", ", plain.Equipotentials.Select(e => e.PotentialVolts.ToString("F1")))}");
        output.WriteLine($"walled: knee {bent.PotentialKneeVolts}, levels "
            + string.Join(", ", bent.Equipotentials.Select(e => e.PotentialVolts.ToString("F1"))));

        Assert.Null(plain.PotentialKneeVolts);
        Assert.Equal(25.7, bent.PotentialKneeVolts!.Value, 6);
        Assert.True(inTrap >= 4, $"{inTrap} levels within the rods' 257 V on the bent scale");

        // The shipped picture is the linear one: every level where even spacing puts it.
        var floor = plain.LowestPotentialVolts!.Value;
        var ceiling = plain.HighestPotentialVolts!.Value;
        var evenly = Enumerable.Range(1, 12).Select(n => floor + ((ceiling - floor) * n / 13.0)).ToList();

        Assert.All(plain.Equipotentials, e => Assert.Contains(e.PotentialVolts, evenly));
        Assert.True(inTrapLinear >= 4, "the shipped trap, with no kilovolt wall, already draws its own field");

        // And with the cage but a linear scale, the trap would have had at most one line.
        var walledFloor = bent.LowestPotentialVolts!.Value;
        var walledCeiling = bent.HighestPotentialVolts!.Value;
        var linearInTrap = Enumerable.Range(1, 12)
            .Select(n => walledFloor + ((walledCeiling - walledFloor) * n / 13.0))
            .Count(v => Math.Abs(v) < 257.0);

        Assert.True(linearInTrap <= 1, $"{linearInTrap} linear levels within 257 V");

        // And the bent picture still draws every evenly spaced level it can trace: nothing the
        // linear picture showed is taken away.
        var drawn = bent.Equipotentials.Select(e => e.PotentialVolts).ToList();
        var walledEvenly = ViewportCommand.LevelValues(walledFloor, walledCeiling, 15000.0, null);

        Assert.True(walledEvenly.Count(v => drawn.Contains(v)) >= 10, "the evenly spaced levels are still drawn");
    }

    /// <summary>The legend states the knee wherever the picture uses one.</summary>
    [Fact]
    public void EveryPotentialRowCarriesTheKnee()
    {
        var walled = Write("legend", WithWallAt(DeviceTemplates.Read("linear-ion-trap"), -15000.0));
        var outcome = ViewportCommand.Execute(walled, samplesPerPath: 16);

        var rows = ViewportPicture.Scales(outcome).Where(s => s.Unit == "V").ToList();

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(outcome.PotentialKneeVolts, r.Knee));
    }

    /// <summary>
    /// The field lines and the electrodes are painted on the bent scale, the one the levels were
    /// spaced on, so a line and an electrode at one potential are still one color.
    /// </summary>
    [Fact]
    public void TheLinesAndTheMetalArePaintedOnTheBentScale()
    {
        var walled = Write("paint", WithWallAt(DeviceTemplates.Read("linear-ion-trap"), -15000.0));
        var outcome = ViewportCommand.Execute(walled, samplesPerPath: 16);
        var knee = outcome.PotentialKneeVolts;
        var layers = ViewportPicture.Compose(outcome);

        var span = Math.Max(Math.Abs(outcome.LowestPotentialVolts!.Value), Math.Abs(outcome.HighestPotentialVolts!.Value));
        var lines = layers.Single(l => l.Name == "field").Lines;

        Assert.NotNull(knee);

        foreach (var level in outcome.Equipotentials.Where(e => Math.Abs(e.PotentialVolts) < 257.0))
        {
            var bent = ColorRamp.Diverging(Shading.Fraction(level.PotentialVolts, span, knee));
            var linear = ColorRamp.Diverging(Shading.Fraction(level.PotentialVolts, span, null));

            Assert.Contains(lines, l => (l.R, l.G, l.B) == bent);
            Assert.DoesNotContain(lines, l => (l.R, l.G, l.B) == linear);
        }

        // A y rod reaches +257 V. On the bent scale over the cage's 15 kV it is well along the
        // red side; linear, it would be within a hundredth of the neutral.
        var metal = Shading.Widest(ViewportOutcome.DrawnConductors(outcome.Conductors));
        var rodColor = ColorRamp.Diverging(Shading.Fraction(257.0, metal, knee));
        var meshes = layers.Single(l => l.Name == "conductors").Meshes;

        Assert.Contains(meshes, m => (m.R, m.G, m.B) == rodColor);
    }

    private static string WithWallAt(string model, double volts)
    {
        var node = JsonNode.Parse(model)!;

        foreach (var electrode in node["fields"]![0]!["solve"]!["electrodes"]!.AsArray())
        {
            // The whole cage, not one wall: the walls touch the housing, and two conductors
            // touching at two potentials is a model the validator refuses.
            if ((string?)electrode!["name"] is "detectorLeft" or "detectorRight" or "housingTop" or "housingBottom")
            {
                electrode["potential"] = new JsonObject { ["value"] = volts, ["unit"] = "V" };
            }
        }

        return node.ToJsonString();
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_root, name + ".json");

        File.WriteAllText(path, text);

        return path;
    }

    private static ConductorSurface Rod(string name, double dc, double drive) =>
        new(name, dc, drive, VerticesMm: [], Normals: [], Triangles: []);
}
