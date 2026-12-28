using Einzel.Fields.Solved;
using Einzel.Transport.Diffusion;

namespace Einzel.Transport.Tests;

/// <summary>
/// A density step is, to the last bit, the step its definition gives: the flux across each face,
/// summed face by face in the order the operator is assembled in.
/// </summary>
/// <remarks>
/// <para>
/// The stepper works out what an implicit step multiplies by once and keeps it, writes the four
/// faces of an explicit one out, and reads what left from a list of the leaving faces. Each is
/// the same arithmetic in the same order, and a run is a million of them, so close is not enough.
/// </para>
/// <para>
/// The reference is written here from <see cref="FaceCoefficients.Flux"/>,
/// <see cref="FaceCoefficients.In"/>, <see cref="FaceCoefficients.Outward"/> and
/// <see cref="FaceCoefficients.Neighbor"/>, and is how the stepper was written before.
/// </para>
/// </remarks>
public sealed class DensityStepTests
{
    private static readonly DriftDiffusion.DomainEdges Edges =
        new(Escape.Absorbing, Escape.Collecting, Escape.Reflecting, Escape.Absorbing);

    /// <summary>
    /// Explicit and implicit, in a plane and round an axis, among conductors, through a change of
    /// step and back, and after the operator is assembled again in place.
    /// </summary>
    [Theory]
    [InlineData(StepScheme.Explicit, false)]
    [InlineData(StepScheme.Explicit, true)]
    [InlineData(StepScheme.Implicit, false)]
    [InlineData(StepScheme.Implicit, true)]
    public void AStepIsItsDefinitionToTheBit(StepScheme scheme, bool cylindrical)
    {
        var grid = Grid2D.OverBox(0.0, 0.0, 0.032, 0.016, 32, 16);
        var cells = grid.CountX * grid.CountY;
        var random = new Random(20261227);

        double[] Drawn(double low, double high) =>
            [.. Enumerable.Range(0, cells).Select(_ => low + ((high - low) * random.NextDouble()))];

        // Two conductors, one of them on the edge of the grid.
        var owner = Enumerable.Range(0, cells)
            .Select(cell => (cell % grid.CountX, cell / grid.CountX) switch
            {
                ( >= 10 and <= 13, >= 4 and <= 6) => 0,
                ( >= 20 and <= 22, >= 12) => 1,
                _ => -1,
            })
            .ToArray();
        var absorbers = new AbsorbingCells(owner, ["plate", "ring"]);

        var density = new DensityField(grid, cylindrical);
        var next = new DensityField(grid, cylindrical);
        var expected = new double[cells];

        for (var cell = 0; cell < cells; cell++)
        {
            // In the metal too, where a step must neither keep it nor let it out.
            density.Values[cell] = 1e9 * random.NextDouble();
        }

        FaceCoefficients? faces = null;
        var ledger = new StepLedger();
        var steps = 0;
        var step = 0.0;

        for (var assembly = 0; assembly < 2; assembly++)
        {
            faces = FaceCoefficients.Assemble(
                density, grid, Drawn(-50, 50), Drawn(-50, 50), Drawn(-20, 20), Drawn(-20, 20), Drawn(0.5e-3, 2e-3),
                Drawn(-0.1, 0.1), 0.025, Edges, absorbers, faces);

            // The same length after the operator is assembled again, as in a ramp: what was worked
            // out for that length is then of an operator that is gone.
            if (assembly == 0)
            {
                step = (scheme == StepScheme.Explicit ? 0.2 : 30.0) / Enumerable.Range(0, cells).Max(faces.Outward);
            }

            foreach (var dt in (double[])[step, step, 0.3 * step, step])
            {
                var took = DensityStepper.Advance(density, next, faces, absorbers, scheme, dt, ledger);

                var sweeps = scheme == StepScheme.Explicit
                    ? Forward(density.Values, expected, faces, absorbers, dt, grid.CountY)
                    : Backward(density.Values, expected, faces, absorbers, dt, grid.CountY);

                Assert.Equal(sweeps, took.Sweeps);
                Assert.Equal(expected.Select(BitConverter.DoubleToInt64Bits), next.Values.Select(BitConverter.DoubleToInt64Bits));

                var (collected, lost) = Left(
                    scheme == StepScheme.Explicit ? density.Values : expected, density, faces, absorbers, dt, grid);

                Assert.True(collected > 0.0 && lost.ContainsKey("plate") && lost.ContainsKey("ring"));
                Assert.Equal(collected, took.Collected);
                Assert.Equal(lost.Count, ledger.Count);
                Assert.All(ledger, entry => Assert.Equal(lost[entry.Where], entry.Ions));

                (density, next) = (next, density);
                steps++;
            }
        }

        Assert.Equal(8, steps);
    }

    private static int Forward(
        double[] was, double[] next, FaceCoefficients faces, AbsorbingCells absorbers, double dt, int countY)
    {
        for (var cell = 0; cell < was.Length; cell++)
        {
            var outward = 0.0;

            for (var face = 0; face < FaceCoefficients.Faces; face++)
            {
                var neighbor = faces.Leaves(cell, face) ? -1 : faces.Neighbor(cell, face, countY);
                outward += faces.Flux(cell, face, was[cell], neighbor < 0 ? 0.0 : was[neighbor]);
            }

            next[cell] = absorbers.Blocks(cell) ? 0.0 : Math.Max(0.0, was[cell] - (dt * outward));
        }

        return 0;
    }

    private static int Backward(
        double[] was, double[] next, FaceCoefficients faces, AbsorbingCells absorbers, double dt, int countY)
    {
        var countX = was.Length / countY;

        for (var cell = 0; cell < was.Length; cell++)
        {
            next[cell] = absorbers.Blocks(cell) ? 0.0 : was[cell];
        }

        var largest = next.Max();

        for (var sweep = 1; ; sweep++)
        {
            var change = 0.0;

            for (var color = 0; color < 2; color++)
            {
                for (var cell = 0; cell < was.Length; cell++)
                {
                    if (((cell % countX) + (cell / countX)) % 2 != color || absorbers.Blocks(cell))
                    {
                        continue;
                    }

                    var gathered = was[cell];

                    for (var face = 0; face < FaceCoefficients.Faces; face++)
                    {
                        var neighbor = faces.Leaves(cell, face) ? -1 : faces.Neighbor(cell, face, countY);

                        if (neighbor >= 0)
                        {
                            gathered += dt * faces.In(cell, face) * next[neighbor];
                        }
                    }

                    var updated = gathered / (1.0 + (dt * faces.Outward(cell)));
                    change = Math.Max(change, Math.Abs(updated - next[cell]));
                    next[cell] = updated;
                }
            }

            if (change <= 1e-10 * largest || sweep == DensityStepper.MaximumSweeps)
            {
                return sweep;
            }
        }
    }

    private static (double Collected, Dictionary<string, double> Lost) Left(
        double[] at, DensityField density, FaceCoefficients faces, AbsorbingCells absorbers, double dt, Grid2D grid)
    {
        var collected = 0.0;
        var lost = new Dictionary<string, double>(StringComparer.Ordinal);

        for (var cell = 0; cell < at.Length; cell++)
        {
            for (var face = 0; face < FaceCoefficients.Faces; face++)
            {
                if (absorbers.Blocks(cell) || !faces.Leaves(cell, face) || faces.Flux(cell, face, at[cell], 0.0) is not (> 0.0 and var flux))
                {
                    continue;
                }

                var ions = flux * dt * density.CellVolume(cell / grid.CountX);

                if (faces.Collects(cell, face))
                {
                    collected += ions;
                }
                else
                {
                    var name = faces.NameOf(cell, face)!;
                    lost[name] = lost.GetValueOrDefault(name) + ions;
                }
            }
        }

        return (collected, lost);
    }
}
