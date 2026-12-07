using Einzel.Core.Geometry;
using Einzel.Fields;
using Einzel.Fields.Analytic;
using Einzel.Fields.Solved;
using Einzel.Transport;
using Einzel.Transport.Collisions;
using Einzel.Transport.Diffusion;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// That a collecting edge may collect over part of itself, and that saying so changes the
/// ledger and nothing else.
/// </summary>
/// <remarks>
/// <para>
/// A detector with a declared radius reaches the density solver as a window on the collecting
/// face. Three things are checked. The window moves no coefficient, so the density is the
/// same to the bit and what was collected is exactly split between the detector and one named
/// loss. A density uniform across the face is split in the ratio of the cells inside the
/// window, which is counting. And a point release drifting to the face lands in the window
/// with the probability the first-passage problem gives, which is a quadrature of two
/// closed forms the solver contains neither of.
/// </para>
/// </remarks>
public sealed class CollectingWindowTests(ITestOutputHelper output)
{
    private const double Dalton = 1.66053906892e-27;
    private const string Missed = "missed the window";

    private static BackgroundGas Nitrogen(double pressurePa) => new()
    {
        Model = CollisionModel.Langevin,
        PressureSi = pressurePa,
        TemperatureK = 300.0,
        MassSi = 28.0134 * Dalton,
        PolarizabilitySi = 1.74e-30,
        CrossSectionSi = 250e-20,
    };

    private static DriftDiffusion.DomainEdges Tube(Escape walls, DriftDiffusion.CollectingWindow? window) =>
        new(Escape.Absorbing, Escape.Collecting, walls, walls) { Window = window };

    /// <summary>
    /// The window changes which name the ions leave under and nothing about how they move.
    /// </summary>
    /// <remarks>
    /// An exact invariant with no tolerance on the density: every node, the step count and
    /// every other loss are equal to the last bit, and what the open face collected is what
    /// the windowed one collected plus what it itemized as missed. That last is a sum taken
    /// in a different order, so it is asserted to rounding and not to the bit.
    /// </remarks>
    [Fact]
    public void AWindowMovesTheLedgerAndNotTheDensity()
    {
        var grid = Grid2D.OverBox(0.0, -0.01, 0.04, 0.01, 128, 64);
        var gas = Nitrogen(100.0);
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);
        var field = UniformField.Create(new Vec3(1500.0, 0.0, 0.0));

        var start = new DensityField(grid);
        start[grid.CountX / 8, grid.CountY / 2] = 1.0 / (grid.SpacingX * grid.SpacingY);

        // Stopped while the packet is still crossing the face, so the density compared is
        // not an empty box.
        const double Seconds = 2.6e-4;

        var open = DriftDiffusion.Run(
            start, field, gas, mobility, species, Seconds, Tube(Escape.Absorbing, null));
        var windowed = DriftDiffusion.Run(
            start, field, gas, mobility, species, Seconds,
            Tube(Escape.Absorbing, new DriftDiffusion.CollectingWindow(0.0, 1.5e-3, Missed)));

        Assert.Equal(open.Steps, windowed.Steps);
        Assert.InRange(open.Remaining, 0.05, 0.95);

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                Assert.Equal(open.Density[i, j], windowed.Density[i, j]);
            }
        }

        Assert.False(open.Lost.ContainsKey(Missed));

        var missed = windowed.Lost[Missed];

        Assert.InRange(missed, 1e-3, 1.0);
        Assert.InRange(windowed.Collected, 1e-3, open.Collected);
        Assert.Equal(open.Collected, windowed.Collected + missed, 1e-12);

        foreach (var (name, ions) in open.Lost)
        {
            Assert.Equal(ions, windowed.Lost[name]);
        }

        // The arrival record is the detector's, so it holds what the window collected.
        Assert.Equal(windowed.Collected, windowed.Arrivals.Sum(a => a.Ions), 1e-12);

        output.WriteLine(
            $"open collected {open.Collected:F6}; windowed {windowed.Collected:F6} + missed {missed:F6}");
    }

    /// <summary>
    /// A density uniform across the face is split in the ratio of the cells inside.
    /// </summary>
    /// <remarks>
    /// Between reflecting walls a density that starts uniform across the tube stays uniform
    /// - every row is the same problem and no flux crosses between them - so each row
    /// delivers the same number of ions to the face whenever it delivers them. The fraction
    /// the window collects is then the number of rows inside it over the number of rows,
    /// which is counting: 33 rows half a millimeter apart, of which the nine within 2.25 mm
    /// of the middle are inside.
    /// </remarks>
    [Fact]
    public void AUniformDensityIsSplitByCountingCells()
    {
        var grid = Grid2D.OverBox(0.0, -0.008, 0.02, 0.008, 64, 32);

        Assert.Equal(33, grid.CountY);
        Assert.Equal(0.5e-3, grid.SpacingY, 12);

        var gas = Nitrogen(100.0);
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);
        var field = UniformField.Create(new Vec3(2000.0, 0.0, 0.0));

        var start = new DensityField(grid);

        for (var j = 0; j < grid.CountY; j++)
        {
            start[grid.CountX / 2, j] = 1.0;
        }

        var launched = start.Population();

        var result = DriftDiffusion.Run(
            start, field, gas, mobility, species, 2e-3,
            Tube(Escape.Reflecting, new DriftDiffusion.CollectingWindow(0.0, 2.25e-3, Missed)));

        var through = result.Collected + result.Lost[Missed];

        // Nearly all of it has left through the far face, or the ratio is of a remnant.
        Assert.InRange(through / launched, 0.999, 1.0 + 1e-9);
        Assert.Equal(9.0 / 33.0, result.Collected / through, 1e-12);

        output.WriteLine($"collected {result.Collected / through:F12} of what crossed, against 9/33 = {9.0 / 33.0:F12}");
    }

    /// <summary>
    /// A point release drifting to the face lands inside the window with the probability
    /// the first-passage problem gives.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An ion released a distance d from an absorbing plane, drifting toward it at v and
    /// diffusing at D, reaches it at a time with the inverse-Gaussian density
    /// <c>d / sqrt(4 pi D t^3) exp(-(d - v t)^2 / 4 D t)</c>, and by then has spread across
    /// the plane as a Gaussian of variance <c>2 D t</c>. The fraction inside a strip of
    /// half-width R is the integral over arrival times of <c>erf(R / sqrt(4 D t))</c>
    /// against that density. Both are textbook closed forms and the integral is taken here
    /// by quadrature; none of it is in the solver, which knows the flux between two cells.
    /// </para>
    /// <para>
    /// <b>What the tolerance is made of.</b> The release is one cell and not a point, which
    /// adds a twelfth of a cell squared to the variance (0.03 percent of it here). The
    /// density is held at zero one cell beyond the last node, so the plane is within a cell
    /// of where it is declared (0.4 percent of the distance, and the variance goes as the
    /// distance). The window's own edge is put on a cell boundary so that it adds nothing.
    /// Together those move the fraction by about two parts in a thousand, and five are
    /// asserted - a quarter of what moving the window's edge by half a cell would do.
    /// </para>
    /// </remarks>
    [Fact]
    public void APointReleaseLandsInTheWindowWithTheFirstPassageProbability()
    {
        var grid = Grid2D.OverBox(0.0, -0.01, 0.04, 0.01, 256, 128);
        var gas = Nitrogen(100.0);
        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var mobility = Mobility.FromCrossSection(gas, species);
        var diffusion = Mobility.DiffusionSi(gas.TemperatureK, species.ChargeSi, mobility.ZeroFieldSi);

        const double Strength = 500.0;
        var speed = mobility.ZeroFieldSi * Strength;

        var source = grid.CountX / 8;
        var middle = grid.CountY / 2;

        Assert.Equal(0.0, grid.Y(middle), 15);

        // Twelve and a half cells either side of the middle row: the edge of the window is
        // the boundary between the twelfth cell and the thirteenth.
        var halfWidth = 12.5 * grid.SpacingY;

        var start = new DensityField(grid);
        start[source, middle] = 1.0 / (grid.SpacingX * grid.SpacingY);

        var result = DriftDiffusion.Run(
            start, UniformField.Create(new Vec3(Strength, 0.0, 0.0)), gas, mobility, species, 1.6e-3,
            Tube(Escape.Absorbing, new DriftDiffusion.CollectingWindow(0.0, halfWidth, Missed)));

        var through = result.Collected + result.Lost[Missed];

        // The walls are far enough away and the run long enough that the face took it all.
        Assert.InRange(through, 0.999, 1.0 + 1e-9);

        // To where the density is held at zero, one cell past the last node.
        var distance = grid.X(grid.CountX - 1) + grid.SpacingX - grid.X(source);
        var expected = FirstPassageFraction(distance, speed, diffusion, halfWidth);
        var measured = result.Collected / through;

        output.WriteLine(
            $"v = {speed:F2} m/s, D = {diffusion:E3} m^2/s, d = {distance * 1e3:F3} mm, "
            + $"R = {halfWidth * 1e3:F4} mm, cell Peclet {speed * grid.SpacingX / diffusion:F2}");
        output.WriteLine($"inside the window: measured {measured:F5}, first passage {expected:F5}");

        // Not near zero or one, or the test would pass whatever the window did.
        Assert.InRange(expected, 0.3, 0.9);
        Assert.InRange(Math.Abs(measured - expected), 0.0, 0.005);
    }

    /// <summary>
    /// The integral of erf(R / sqrt(4 D t)) against the inverse-Gaussian arrival density.
    /// </summary>
    /// <remarks>
    /// Simpson's rule over twelve standard deviations of the arrival time about its mean,
    /// which holds all of the density that double precision can see. The error function is
    /// itself taken by Simpson's rule on the Gaussian, so no approximation formula is leaned
    /// on anywhere.
    /// </remarks>
    private static double FirstPassageFraction(double distance, double speed, double diffusion, double halfWidth)
    {
        var mean = distance / speed;
        var deviation = Math.Sqrt(2.0 * diffusion * distance / (speed * speed * speed));

        var from = Math.Max(mean - (12.0 * deviation), mean * 1e-6);
        var to = mean + (12.0 * deviation);

        const int Panels = 4000;
        var h = (to - from) / Panels;
        var sum = 0.0;
        var norm = 0.0;

        for (var k = 0; k <= Panels; k++)
        {
            var t = from + (k * h);
            var weight = k == 0 || k == Panels ? 1.0 : (k % 2 == 1 ? 4.0 : 2.0);

            var arrival = distance / Math.Sqrt(4.0 * Math.PI * diffusion * t * t * t)
                * Math.Exp(-(distance - (speed * t)) * (distance - (speed * t)) / (4.0 * diffusion * t));

            sum += weight * arrival * Erf(halfWidth / Math.Sqrt(4.0 * diffusion * t));
            norm += weight * arrival;
        }

        // The arrival density integrates to one; dividing by what the quadrature made of it
        // removes the quadrature's own error from the ratio.
        return sum / norm;
    }

    private static double Erf(double x)
    {
        const int Panels = 400;
        var h = x / Panels;
        var sum = 1.0 + Math.Exp(-x * x);

        for (var i = 1; i < Panels; i++)
        {
            var t = i * h;
            sum += (i % 2 == 1 ? 4.0 : 2.0) * Math.Exp(-t * t);
        }

        return 2.0 / Math.Sqrt(Math.PI) * sum * h / 3.0;
    }
}
