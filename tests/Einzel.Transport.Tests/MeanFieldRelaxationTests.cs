using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Fields.Solved;
using Einzel.Transport.Collisions;
using Einzel.Transport.Diffusion;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// A mean-field density step never outruns the dielectric relaxation time it starts from.
/// </summary>
/// <remarks>
/// <para>
/// The relaxation time <c>tau = eps0 / (q mu n)</c> is how fast a dense packet's own charge
/// reorganises it, and an explicit scheme coupled to Poisson is often said to need a step below
/// it. The mean-field path has no such limit written down, and does not need one: the drift limit
/// is taken from the total field, the packet's own included, and recomputed at every refresh, and
/// a packet's own field is of order <c>q n R / eps0</c>, so the drift limit <c>h / (mu E)</c> is
/// of order <c>tau h / R</c> - below tau by the ratio of a cell to the packet.
/// </para>
/// <para>
/// Measured step by step, each against the relaxation time at the peak density it started from:
/// a 0.4 mm blob of 1e11 ions in an absorbing box takes steps of 0.017 to 0.25 tau, and the same
/// blob held in an RF quadrupole's pseudopotential at 1e8 to 1e10 ions takes 0.005 to 0.27 tau. A
/// first version of this test compared the last step with the launch's tau and called the run
/// "26 times tau" - the packet expands and loses charge, so tau grows as the run goes.
/// </para>
/// <para>
/// What the default still costs is the refresh tolerance and the step against a reference
/// refreshing every step at a tenth of tau: the RMS size agrees to 0.02 percent and the
/// population on the grid at 20 us is 4.6 percent low for the free blob, 0.3 percent and nothing
/// for the held one. This test pins the cheap half - the default against refresh-every-step at the
/// same step - and the property above.
/// </para>
/// </remarks>
public sealed class MeanFieldRelaxationTests(ITestOutputHelper output)
{
    private static readonly DriftDiffusion.DomainEdges Bore = new(
        Escape.Absorbing, Escape.Absorbing, Escape.Absorbing, Escape.Absorbing);

    [Fact]
    public void NoStepOutrunsTheRelaxationTimeItStartsFrom()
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

        DiffusionResult Fly(DensitySelfField? self, IDensityProgress? progress = null) =>
            DriftDiffusion.Run(Blob(grid, ions), field, gas, mobility, species, 2e-5, Bore, selfField: self, progress: progress);

        // The relaxation time each step started from: the peak density before that step, not
        // the launch's - the packet expands and loses charge, so tau grows as the run goes.
        double Tau(double peak) =>
            DensitySelfField.VacuumPermittivitySi / (species.ChargeSi * mobility.ZeroFieldSi * peak);

        var pairs = new StepPairs(Peak(Blob(grid, ions)));
        var alone = Fly(null);
        var lagged = Fly(new DensitySelfField(grid, false, AbsorbingCells.None, Bore, species.ChargeSi), pairs);
        var fresh = Fly(new DensitySelfField(grid, false, AbsorbingCells.None, Bore, species.ChargeSi, refreshTolerance: 1e-9));

        var (laggedRms, laggedMin) = Moments(lagged.Density);
        var (freshRms, _) = Moments(fresh.Density);
        var laggedLeft = lagged.Remaining + lagged.Collected;
        var freshLeft = fresh.Remaining + fresh.Collected;

        var ratios = pairs.Steps.Select(p => p.Step / Tau(p.PeakBefore)).Order().ToList();
        var past = ratios.Count(r => r > 1.0);

        output.WriteLine($"step over the tau it started from: least {ratios[0]:G3}, median {ratios[ratios.Count / 2]:G3}, most {ratios[^1]:G3}; {past} of {ratios.Count} steps past tau");
        output.WriteLine($"steps: diffusion alone {alone.Steps}, mean field {lagged.Steps} ({lagged.SelfFieldSolves} solves), every step {fresh.Steps}");
        output.WriteLine($"rms {laggedRms * 1e3:F4} against {freshRms * 1e3:F4} mm; on the grid {laggedLeft:E4} against {freshLeft:E4}; least density {laggedMin:E2}");

        // Every step is shorter than the relaxation time at the density it started from.
        Assert.Equal(lagged.Steps, ratios.Count);
        Assert.True(ratios[^1] < 1.0, $"a step of {ratios[^1]:G3} of the tau it started from");

        // The packet's own drift is what sets the step: many more steps than diffusion alone takes.
        Assert.True(lagged.Steps > 3 * alone.Steps, $"{lagged.Steps} steps against {alone.Steps} without the self-field");

        Assert.True(laggedMin >= 0.0, $"a density of {laggedMin:E2}");
        Assert.True(Math.Abs((laggedRms / freshRms) - 1.0) < 1e-3, $"rms {laggedRms} against {freshRms}");
        Assert.True(Math.Abs((laggedLeft / freshLeft) - 1.0) < 0.04, $"{laggedLeft:E4} against {freshLeft:E4}");
    }

    // Every step, with the peak density it started from.
    private sealed class StepPairs(double launchPeak) : IDensityProgress
    {
        private double _peak = launchPeak;

        public List<(double Step, double PeakBefore)> Steps { get; } = [];

        public bool Wants(int steps, double timeSeconds) => true;

        public void Reached(DensityProgressReport report)
        {
            Steps.Add((report.StepSeconds, _peak));
            _peak = Peak(report.Species[0].Density);
        }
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
