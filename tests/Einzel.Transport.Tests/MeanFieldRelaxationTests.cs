using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Fields.Solved;
using Einzel.Transport.Collisions;
using Einzel.Transport.Diffusion;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A mean-field density step far longer than the dielectric relaxation time stays bounded.
/// </summary>
/// <remarks>
/// <para>
/// The relaxation time <c>tau = eps0 / (q mu n)</c> is how fast a dense packet's own charge
/// reorganises it. An explicit scheme coupled to Poisson is often said to need a step below
/// <c>tau</c>, and the mean-field path has no such limit: at a hundred billion ions in a 0.4 mm
/// blob the step is 26 times <c>tau</c>. What bounds it instead is the drift limit, which is
/// taken from the total field - the packet's own included - and recomputed whenever that field
/// is refreshed, so no step moves charge further than a cell.
/// </para>
/// <para>
/// Measured against a reference that refreshes the self-field every step at a tenth of
/// <c>tau</c> (11,026 steps at 1e11 ions, 110,254 at 1e12): the RMS size agrees to 0.02 % and the
/// population still on the grid when the 20 us window ends is 4.6 and 4.7 % low. About half of
/// that is the refresh tolerance (refreshing every step at the default step takes it to 2.4 %)
/// and half the step. Nothing goes negative, and the error does not grow from 1e11 to 1e12 as a
/// relaxation instability would. This test pins the cheap half: the default against
/// refresh-every-step at the same step.
/// </para>
/// </remarks>
public sealed class MeanFieldRelaxationTests(ITestOutputHelper output)
{
    private static readonly DriftDiffusion.DomainEdges Bore = new(
        Escape.Absorbing, Escape.Absorbing, Escape.Absorbing, Escape.Absorbing);

    [Fact]
    public void AStepFarLongerThanTheRelaxationTimeStaysBounded()
    {
        var grid = Grid2D.OverBox(-0.004, -0.004, 0.004, 0.004, 64, 64);
        var gas = new BackgroundGas
        {
            Model = CollisionModel.Langevin,
            PressureSi = 300.0,
            TemperatureK = 300.0,
            MassSi = 28.0134 * 1.66053906892e-27,
            PolarizabilitySi = 1.74e-30,
            CrossSectionSi = 250e-20,
        };
        var species = IonSpecies.FromMassToCharge(622.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);
        var field = UniformField.Create(new Vec3(0.0, 0.0, 0.0));
        const double ions = 1e11;

        DiffusionResult Fly(DensitySelfField? self) =>
            DriftDiffusion.Run(Blob(grid, ions), field, gas, mobility, species, 2e-5, Bore, selfField: self);

        var tau = DensitySelfField.VacuumPermittivitySi
            / (species.ChargeSi * mobility.ZeroFieldSi * Peak(Blob(grid, ions)));

        var alone = Fly(null);
        var lagged = Fly(new DensitySelfField(grid, false, AbsorbingCells.None, Bore, species.ChargeSi));
        var fresh = Fly(new DensitySelfField(grid, false, AbsorbingCells.None, Bore, species.ChargeSi, refreshTolerance: 1e-9));

        var (laggedRms, laggedMin) = Moments(lagged.Density);
        var (freshRms, _) = Moments(fresh.Density);
        var laggedLeft = lagged.Remaining + lagged.Collected;
        var freshLeft = fresh.Remaining + fresh.Collected;

        output.WriteLine($"tau {tau:E2} s; steps: diffusion alone {alone.Steps}, mean field {lagged.Steps} ({lagged.SelfFieldSolves} solves), every step {fresh.Steps}");
        output.WriteLine($"rms {laggedRms * 1e3:F4} against {freshRms * 1e3:F4} mm; on the grid {laggedLeft:E4} against {freshLeft:E4}; least density {laggedMin:E2}");

        // In the regime the test is about: the step is far past tau.
        Assert.True(lagged.StepSeconds > 10.0 * tau, $"step {lagged.StepSeconds:E2} s against tau {tau:E2} s");

        // The packet's own drift is what sets the step: many more steps than diffusion alone takes.
        Assert.True(lagged.Steps > 3 * alone.Steps, $"{lagged.Steps} steps against {alone.Steps} without the self-field");

        Assert.True(laggedMin >= 0.0, $"a density of {laggedMin:E2}");
        Assert.True(Math.Abs((laggedRms / freshRms) - 1.0) < 1e-3, $"rms {laggedRms} against {freshRms}");
        Assert.True(Math.Abs((laggedLeft / freshLeft) - 1.0) < 0.04, $"{laggedLeft:E4} against {freshLeft:E4}");
    }

    private static DensityField Blob(Grid2D grid, double ions)
    {
        var d = new DensityField(grid, cylindrical: false);
        var total = 0.0;
        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                var r2 = (grid.X(i) * grid.X(i)) + (grid.Y(j) * grid.Y(j));
                d[i, j] = Math.Exp(-r2 / (2 * 4e-4 * 4e-4));
                total += d[i, j] * d.CellVolume(j);
            }
        }

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                d[i, j] *= ions / total;
            }
        }

        return d;
    }

    private static double Peak(DensityField d)
    {
        var p = 0.0;
        for (var j = 0; j < d.Grid.CountY; j++)
        {
            for (var i = 0; i < d.Grid.CountX; i++)
            {
                p = Math.Max(p, d[i, j]);
            }
        }

        return p;
    }

    private static (double Rms, double Min) Moments(DensityField d)
    {
        double w = 0, s = 0, min = double.MaxValue;
        for (var j = 0; j < d.Grid.CountY; j++)
        {
            for (var i = 0; i < d.Grid.CountX; i++)
            {
                var n = d[i, j] * d.CellVolume(j);
                w += n;
                s += n * ((d.Grid.X(i) * d.Grid.X(i)) + (d.Grid.Y(j) * d.Grid.Y(j)));
                min = Math.Min(min, d[i, j]);
            }
        }

        return (Math.Sqrt(s / w), min);
    }
}
