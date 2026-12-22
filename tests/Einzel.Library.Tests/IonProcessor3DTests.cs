using System.Text.Json.Nodes;

using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Library;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// The whole Ion Processor as a volume (<c>ion-processor-3d</c>): that it carries the paper's
/// stated sizes, and that its metal is where those sizes put it.
/// </summary>
/// <remarks>
/// <para>
/// Stewart, Grinfeld, Wagner et al., J. Am. Soc. Mass Spectrom. 35 (2024) 74-81. The paper gives
/// the two lengths, the inscribed radius, the distances across the wedges and across the
/// auxiliary sheets, the slot and the entrance aperture; everything else in the template is
/// marked a guess. These tests ask the compiled electrodes about points either side of each
/// stated surface, so a parameter that no longer reaches the geometry fails here and not only
/// in a picture.
/// </para>
/// </remarks>
public sealed class IonProcessor3DTests(ITestOutputHelper output)
{
    private const double Mm = 1e-3;

    private static readonly CompiledModel Model = Compile();

    private static CompiledModel Compile()
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("ion-processor-3d")));

        Assert.True(validation.IsValid, validation.IsValid ? string.Empty : validation.Errors[0].Constraint);

        return validation.Model!;
    }

    private static double Mms(string name) => Model.Parameters[name].SiValue / Mm;

    private static CompiledElectrode3D Electrode(string name) =>
        Model.Fields.Select(f => f.Solve3D).OfType<CompiledSolvedField3D>().Single()
            .Electrodes.Single(e => e.Name == name);

    private static double Distance(string name, double xMm, double yMm, double zMm) =>
        Electrode(name).SignedDistance(xMm * Mm, yMm * Mm, zMm * Mm);

    /// <summary>The sizes the paper states are the template's.</summary>
    [Fact]
    public void ThePublishedSizesAreThePapers()
    {
        Assert.Equal(100.0, Mms("hpLength"), 12);
        Assert.Equal(80.0, Mms("lpLength"), 12);
        Assert.Equal(2.0, Mms("inscribedRadius"), 12);
        Assert.Equal(1.0, Mms("entranceRadius"), 12);
        Assert.Equal(8.0, Mms("slotLength"), 12);
        Assert.Equal(0.8, Mms("slotWidth"), 12);
        Assert.Equal(4.0, 2 * Mms("wedgeInnerEntrance"), 12);
        Assert.Equal(7.0, 2 * Mms("wedgeInnerExit"), 12);
        Assert.Equal(4.0, 2 * Mms("auxInnerMiddle"), 12);
        Assert.Equal(3.7, 2 * Mms("auxInnerEnds"), 12);
        Assert.Equal(77.5, Mms("auxLength"), 12);
        Assert.Equal(3.7e6, Model.Parameters["driveFrequency"].SiValue, 6);
    }

    /// <summary>The auxiliary sheets fit inside the low-pressure region, and the slot is across the inner pair's stems.</summary>
    [Fact]
    public void TheSheetsFitTheRegionAndTheSlotIsAtTheStems()
    {
        Assert.InRange(Mms("auxStart"), Mms("lpStart"), Mms("lpEnd"));
        Assert.InRange(Mms("auxEnd"), Mms("lpStart"), Mms("lpEnd"));
        Assert.Equal((Mms("stemStart") + Mms("stemEnd")) / 2, Mms("slotZ"), 12);

        // Past the middle of the region, as Figure 1's profile has its lowest point.
        var along = (Mms("slotZ") - Mms("lpStart")) / Mms("lpLength");
        Assert.InRange(along, 0.6, 0.7);
    }

    /// <summary>Each high-pressure wedge's tip is where the 4 to 7 mm across the axis puts it, step by step.</summary>
    /// <param name="step">The step of the staircase.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void TheWedgeTipsStepFromFourToSevenMillimetersApart(int step)
    {
        var tip = Mms("wedgeInnerEntrance") + ((Mms("wedgeInnerExit") - Mms("wedgeInnerEntrance")) * (step + 0.5) / 10.0);
        var z = Mms("hpLength") * (step + 0.5) / 10.0;

        Assert.Equal(10.0, Model.Parameters["wedgeSteps"].SiValue, 12);

        foreach (var (name, sx, sy) in new[] { ("UpperRight", 1, 1), ("UpperLeft", -1, 1), ("LowerLeft", -1, -1), ("LowerRight", 1, -1) })
        {
            var electrode = $"wedge{name}-{step}";

            double At(double r) => Distance(electrode, sx * r / Math.Sqrt(2), sy * r / Math.Sqrt(2), z);

            Assert.True(At(tip - 0.02) > 0, $"{electrode} reaches inside {tip - 0.02:F3} mm of the axis");
            Assert.True(At(tip + 0.02) < 0, $"{electrode} does not reach {tip + 0.02:F3} mm from the axis");
        }
    }

    /// <summary>The outer sheets are 3.7 mm apart at their ends and widen toward the slot; the inner pair reaches 2 mm at the slot.</summary>
    [Fact]
    public void TheSheetsAreWhereFigureThreePutsThem()
    {
        var start = Mms("auxStart");
        var end = Mms("auxEnd");
        var slot = Mms("slotZ");

        foreach (var (side, sx) in new[] { ("Right", 1.0), ("Left", -1.0) })
        {
            // One millimeter in from each end, the V's edge is a hair past 1.85 mm.
            var nearStart = 1.85 + (0.15 * 1.0 / (slot - start));
            var nearEnd = 1.85 + (0.15 * 1.0 / (end - slot));

            Assert.True(Distance($"aux{side}", sx * (nearStart - 0.01), 0, start + 1) > 0);
            Assert.True(Distance($"aux{side}", sx * (nearStart + 0.01), 0, start + 1) < 0);
            Assert.True(Distance($"aux{side}", sx * (nearEnd - 0.01), 0, end - 1) > 0);
            Assert.True(Distance($"aux{side}", sx * (nearEnd + 0.01), 0, end - 1) < 0);

            // Across the slot the outer sheet is cut away and the inner electrode's stem is there.
            Assert.True(Distance($"aux{side}", sx * 2.1, 0, slot) > 0);
            Assert.True(Distance($"auxInner{side}", sx * 1.99, 0, slot) > 0);
            Assert.True(Distance($"auxInner{side}", sx * 2.01, 0, slot) < 0);

            // And the inner electrode does not reach the inner edge away from its stem.
            Assert.True(Distance($"auxInner{side}", sx * 2.01, 0, slot + 6) > 0);
        }
    }

    /// <summary>
    /// The slot goes through the Pull's tooth over its stated length, at the bottom of a V that
    /// runs on past it as an open trench, as Figures 2a and 2d draw the Pull.
    /// </summary>
    /// <remarks>
    /// The trench matters to the ions and not only to the drawing: with the V ended where the slot
    /// ends, its end walls turned an ion 41 mrad for each millimeter it started from the middle,
    /// where the drawn shape turns it 0.2 and a thermal ion's own angle is 2 mrad.
    /// </remarks>
    [Fact]
    public void TheSlotIsAVThroughThePull()
    {
        var slot = Mms("slotZ");
        var half = Mms("slotLength") / 2;
        var r0 = Mms("inscribedRadius");
        var toothTop = Mms("toothTop");
        var slotHalf = Mms("slotWidth") / 2;
        var flare = Mms("slotFlare");
        var tip = Mms("toothTip");
        var baseHalf = Mms("toothBase");
        string[] pieces = ["lpPull", "lpPullSlotRight", "lpPullSlotLeft", "lpPullFloorBefore", "lpPullFloorAfter", "lpPullAfter"];

        // Open across the slot on the axis, solid on the axis either side of it.
        var y = (r0 + toothTop) / 2;
        Assert.All(pieces, n => Assert.True(Distance(n, 0, y, slot) > 0, $"{n} fills the slot"));

        // Past the slot's ends only the trench's thin floor closes it, and above that it is open to
        // the trench's own ends, where the tooth is whole again.
        var trench = Mms("trenchLength") / 2;
        var floor = Mms("slotFloor");

        Assert.True(trench > half + 1.0, "the trench does not run past the slot");
        Assert.True(Distance("lpPullFloorBefore", 0, r0 + (floor / 2), slot - half - 0.5) < 0, "the trench has no floor before the slot");
        Assert.True(Distance("lpPullFloorAfter", 0, r0 + (floor / 2), slot + half + 0.5) < 0, "the trench has no floor after the slot");

        foreach (var z in new[] { slot - trench + 0.5, slot - half - 0.5, slot + half + 0.5, slot + trench - 0.5 })
        {
            Assert.All(pieces, n => Assert.True(Distance(n, 0, r0 + floor + 0.1, z) > 0, $"{n} fills the trench at z = {z}"));
        }

        Assert.True(Distance("lpPull", 0, y, slot - trench - 0.5) < 0, "the Pull is open before the trench");
        Assert.True(Distance("lpPullAfter", 0, y, slot + trench + 0.5) < 0, "the Pull is open after the trench");

        // Across the slot, half a millimeter above the tip: open inside the V's wall, metal between
        // the wall and the tooth's flank, on both sides.
        var at = r0 + 0.5;
        var wall = slotHalf + ((flare - slotHalf) * (at - r0) / (toothTop - r0));
        var flank = tip + ((baseHalf - tip) * (at - r0) / (toothTop - r0));

        Assert.True(wall + 0.1 < flank, "the test's points are not either side of the wall");
        Assert.True(Distance("lpPullSlotRight", (wall + flank) / 2, at, slot) < 0, "the tooth is not there beside the V");

        // And in the plate, where the V is widest and a wrong angle moves its wall furthest.
        var plate = toothTop + (Mms("plateThickness") / 2);
        var plateWall = slotHalf + ((flare - slotHalf) * (plate - r0) / (toothTop - r0));

        foreach (var (side, sx) in new[] { ("Right", 1.0), ("Left", -1.0) })
        {
            Assert.True(Distance($"lpPullSlot{side}", sx * (plateWall - 0.05), plate, slot) > 0, "the V is narrower than drawn in the plate");
            Assert.True(Distance($"lpPullSlot{side}", sx * (plateWall + 0.05), plate, slot) < 0, "the V is wider than drawn in the plate");
        }

        foreach (var (side, sx) in new[] { ("Right", 1.0), ("Left", -1.0) })
        {
            Assert.True(Distance($"lpPullSlot{side}", sx * (wall - 0.05), at, slot) > 0, "the V is narrower than drawn");
            Assert.True(Distance($"lpPullSlot{side}", sx * (wall + 0.05), at, slot) < 0, "the V is wider than drawn");
        }

        Assert.True(Distance("lpPush", 0, -y, slot) < 0, "the Push has a slot it should not");
    }

    /// <summary>
    /// The V through the Pull is a simple outline at every corner of the bounds of the sizes it
    /// is drawn from, so a scan or an edit inside those bounds is never refused for a slot that
    /// crosses itself.
    /// </summary>
    /// <remarks>
    /// Before the V was held inside the tooth, a base of 1.5 mm or a tip of 0.3 mm - both inside
    /// their bounds - put the V's wall across the plate or behind the tip, and the template was
    /// refused at those values.
    /// </remarks>
    [Fact]
    public void TheVIsASimpleOutlineAtEveryCornerOfItsBounds()
    {
        string[] names = ["toothTip", "toothBase", "slotFlare", "slotWidth", "inscribedRadius", "toothTop", "plateThickness", "plateHalfWidth", "slotFloor"];
        var template = JsonNode.Parse(DeviceTemplates.Read("ion-processor-3d"))!;
        var refused = new List<string>();

        // Where in the document the V and its floor are, so an error about either is caught
        // whether or not its message names the electrode.
        var slotPaths = template["fields"]!.AsArray()
            .Select((field, f) => (field, f))
            .Where(x => x.field!["solve3d"] is not null)
            .SelectMany(x => x.field!["solve3d"]!["electrodes"]!.AsArray()
                .Select((electrode, e) => (electrode, path: $"/fields/{x.f}/solve3d/electrodes/{e}")))
            .Where(x => ((string)x.electrode!["name"]!) is "lpPullSlotRight" or "lpPullSlotLeft" or "lpPullFloorBefore" or "lpPullFloorAfter")
            .Select(x => x.path)
            .ToList();

        Assert.Equal(4, slotPaths.Count);

        for (var corner = 0; corner < 1 << names.Length; corner++)
        {
            var model = template.DeepClone();
            var parameters = model["parameters"]!.AsObject();
            var values = new List<string>();

            for (var k = 0; k < names.Length; k++)
            {
                var parameter = parameters[names[k]]!.AsObject();
                var value = (double)parameter[(corner >> k & 1) == 0 ? "minimum" : "maximum"]!;
                parameter["value"] = value;
                values.Add($"{names[k]}={value}");
            }

            var validation = ModelValidator.Validate(ModelJson.Parse(model.ToJsonString()));

            refused.AddRange(validation.Errors
                .Where(e => e.Constraint.Contains("lpPullSlot", StringComparison.Ordinal)
                    || e.Constraint.Contains("lpPullFloor", StringComparison.Ordinal)
                    || slotPaths.Any(path => e.Path == path || e.Path.StartsWith(path + "/", StringComparison.Ordinal)))
                .Select(e => $"{string.Join(", ", values)}: {e.Constraint}"));
        }

        Assert.True(refused.Count == 0, string.Join("\n", refused.Take(5)));
    }

    /// <summary>
    /// Wherever the lengths along the trap put the slot, so long as it is inside the region, the
    /// trench round it is too, and the Pull's pieces lie end to end from one end of the region to the
    /// other.
    /// </summary>
    /// <remarks>
    /// The trench runs 12 mm either side of the slot's middle where the slot runs 4. Before it was
    /// held inside the region, an upstream sheet of 8 mm - inside its bounds, and accepted until
    /// there was a trench - put the end of the Pull's first piece before its beginning.
    /// </remarks>
    [Fact]
    public void TheTrenchStaysInsideTheRegion()
    {
        (string Name, double[] Values)[] lengths =
        [
            ("auxOuterLength", [5, 8, 48, 70]), ("lpLength", [20, 40, 80]), ("trenchLength", [8, 24, 40]),
            ("slotLength", [1, 8]), ("auxStemWidth", [1, 10]), ("auxEntranceGap", [0.1, 3]),
        ];

        var template = JsonNode.Parse(DeviceTemplates.Read("ion-processor-3d"))!;
        var cases = lengths.Aggregate(1, (product, length) => product * length.Values.Length);
        var refused = new List<string>();
        var (inside, cut) = (0, 0);

        for (var number = 0; number < cases; number++)
        {
            var model = template.DeepClone();
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            var rest = number;

            foreach (var (name, choices) in lengths)
            {
                values[name] = choices[rest % choices.Length];
                model["parameters"]![name]!["value"] = values[name];
                rest /= choices.Length;
            }

            // From the region's beginning.
            var slot = values["auxEntranceGap"] + values["auxOuterLength"] + (values["auxStemWidth"] / 2);
            var half = values["slotLength"] / 2;

            if (slot - half < 0.5 || slot + half > values["lpLength"] - 0.5)
            {
                continue;
            }

            inside++;

            var trench = Math.Max(values["trenchLength"], values["slotLength"] + 1.0) / 2;

            if (slot - trench < 0 || slot + trench > values["lpLength"])
            {
                cut++;
            }

            var said = string.Join(", ", values.Select(pair => $"{pair.Key}={pair.Value}"));

            refused.AddRange(ModelValidator.Validate(ModelJson.Parse(model.ToJsonString())).Errors
                .Where(error => error.Constraint.Contains("lpPull", StringComparison.Ordinal))
                .Select(error => $"{said}: {error.Constraint}"));
        }

        output.WriteLine($"{inside} of {cases} have the slot inside the region, {cut} of them near enough an end to cut the trench");

        Assert.True(cut > 20, $"{cut}");
        Assert.True(refused.Count == 0, $"{refused.Count}: " + string.Join("\n", refused.Take(5)));
    }
}
