using Einzel.Core.Model;

using Xunit;

namespace Einzel.Fields.Tests;

/// <summary>Where a line first meets a revolved outline with a hole in it.</summary>
public sealed class RevolveHoleEntryTests
{
    /// <summary>
    /// A line through a ring's wall that passes a hole in the middle of the wall meets the metal before it: the stretch the outline takes up was
    /// judged by its middle, which is in the hole, and the whole of it was taken for open.
    /// </summary>
    [Fact]
    public void MetalBesideAHoleIsMet()
    {
        var hole = new CompiledElectrode3D
        {
            Name = "hole", Shape = Electrode3DShape.Cylinder, Axis = CylinderAxis.Y, CenterX = 0.002, CenterZ = 0.0, Radius = 0.0005, Lower = 0.003, Upper = 0.008,
        };
        var ring = new CompiledElectrode3D
        {
            Name = "ring", Shape = Electrode3DShape.Revolve, Axis = CylinderAxis.X, ToHalfTurns = 2.0,
            Vertices = [(0.004, 0.0), (0.007, 0.0), (0.007, 0.004), (0.004, 0.004)], Holes = [hole],
        };
        var random = new Random(3);
        var past = 0;

        // Along the axis through the wall, and any way at all.
        Assert.Equal(1.0 / 6.0, ring.FirstEntry(-0.001, 0.0055, 0.0, 0.005, 0.0055, 0.0)!.Value, 1e-12);

        for (var i = 0; i < 4000; i++)
        {
            double Any(double middle) => middle + (0.012 * (random.NextDouble() - 0.5));
            double[] p = [Any(0.002), Any(0.0055), Any(0.0)], q = [Any(0.002), Any(0.0055), Any(0.0)];
            const int Steps = 2000;
            int? met = null;

            for (var k = 0; k <= Steps && met is null; k++)
            {
                var s = k / (double)Steps;
                met = ring.SignedDistance(p[0] + (s * (q[0] - p[0])), p[1] + (s * (q[1] - p[1])), p[2] + (s * (q[2] - p[2]))) < 0.0 ? k : null;
            }

            var entry = ring.FirstEntry(p[0], p[1], p[2], q[0], q[1], q[2]);

            // Between one step and the next; a corner cut by less than a step is seen by neither or by the exact one alone.
            if (met is { } step)
            {
                Assert.NotNull(entry);
                Assert.True(entry <= (step / (double)Steps) + 1e-9, $"{entry} and {step}");
                past += step > 0 ? 1 : 0;
            }
        }

        Assert.True(past > 500, $"{past}");
    }
}
