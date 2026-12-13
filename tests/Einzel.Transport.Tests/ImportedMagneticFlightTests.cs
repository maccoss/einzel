using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Fields;
using Einzel.Fields.Magnetic;
using Einzel.Transport.Integration;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// Flights through a magnetic field read from samples, against the closed forms of motion in a
/// uniform field and against the declared uniform magnet.
/// </summary>
/// <remarks>
/// The samples are of fields whose flights are textbook arithmetic: a uniform B (a circle of
/// radius <c>m v / (|q| B)</c> walked at <c>|q| B / m</c>) and a box of uniform B crossed from
/// face to face (an arc, then a straight line, the exit point by geometry). The interpolant's
/// own accuracy is in <c>Einzel.Fields.Tests.SampledMagneticFieldTests</c>.
/// </remarks>
public sealed class ImportedMagneticFlightTests(ITestOutputHelper output)
{
    private const double FluxDensity = 0.5;

    private static IonSpecies Light => IonSpecies.FromMassToCharge(100.0, 1);

    private static double Speed(IonSpecies species, double volts) =>
        species.SpeedAfterAcceleration(Quantity.From(volts, "V")).SiValue;

    /// <summary>A map of a uniform field over a box, as many nodes an axis as asked.</summary>
    private static ImportedFluxDensity Uniform(FieldRegion box, Vec3 b, int count = 4)
    {
        var nodes = count * count * count;
        var bx = new double[nodes];
        var by = new double[nodes];
        var bz = new double[nodes];

        Array.Fill(bx, b.X);
        Array.Fill(by, b.Y);
        Array.Fill(bz, b.Z);

        return new ImportedFluxDensity(
            "sampled", "none", "B", count, count, count,
            new Vec3(box.MinX, box.MinY, box.MinZ),
            new Vec3(
                (box.MaxX - box.MinX) / (count - 1), (box.MaxY - box.MinY) / (count - 1), (box.MaxZ - box.MinZ) / (count - 1)),
            bx, by, bz);
    }

    private static TrajectoryResult QuarterTurn(IMagneticField magnet, IonSpecies species, double volts)
    {
        var v = Speed(species, volts);
        var launch = new PhaseState(Vec3.Zero, new Vec3(v, 0.0, 0.0));
        var settings = new IntegrationSettings { MaximumFlightTime = 1.0, RelativeTolerance = 1e-12 };
        TrajectoryStopFunction stop = (in PhaseState s) => s.Velocity.X;

        return TrajectoryIntegrator.Integrate(
            launch, species, MagnetizedField.Around(FieldFreeSpace.Instance, magnet), settings, stop);
    }

    /// <summary>
    /// Samples of a uniform field turn an ion on the circle the closed form gives, and fly it
    /// exactly as the declared uniform magnet in the same box does.
    /// </summary>
    [Theory]
    [InlineData(1000.0)]
    [InlineData(4000.0)]
    public void SamplesOfAUniformFieldFlyTheCyclotronCircle(double volts)
    {
        var species = Light;
        var b = new Vec3(0.0, 0.0, FluxDensity);
        var box = new FieldRegion(-1.0, 1.0, -1.0, 1.0, -0.25, 0.25);
        var v = Speed(species, volts);
        var omega = Math.Abs(species.ChargeSi) * FluxDensity / species.MassSi;
        var radius = v / omega;
        var quarter = Math.PI / (2.0 * omega);

        var read = QuarterTurn(SampledMagneticField.Bounded(Uniform(box, b), Vec3.Zero), species, volts);
        var declared = QuarterTurn(new BoundedMagneticField(new UniformMagneticField(b), box), species, volts);

        output.WriteLine(
            $"{volts} V: r = {read.FinalState.Position.X * 1e3:F9} mm against m v / (q B) = {radius * 1e3:F9}; "
            + $"T/4 = {read.FlightTimeSeconds * 1e9:F6} ns against pi m / (2 q B) = {quarter * 1e9:F6}; "
            + $"{read.AcceptedSteps} steps; against the declared magnet: x {read.FinalState.Position.X - declared.FinalState.Position.X:E2} m, "
            + $"t {read.FlightTimeSeconds - declared.FlightTimeSeconds:E2} s, {declared.AcceptedSteps} steps");

        Assert.Equal(TrajectoryOutcome.StopConditionMet, read.Outcome);
        Assert.Equal(radius, read.FinalState.Position.X, radius * 1e-9);
        Assert.Equal(-radius, read.FinalState.Position.Y, radius * 1e-9);
        Assert.Equal(quarter, read.FlightTimeSeconds, quarter * 1e-9);
        Assert.Equal(0.0, read.AnalyticDriftDistance);

        // Samples of a constant interpolate to that constant to the bit, so the two flights
        // are one flight: same steps, same state.
        Assert.Equal(declared.AcceptedSteps, read.AcceptedSteps);
        Assert.Equal(declared.FlightTimeSeconds, read.FlightTimeSeconds);
        Assert.Equal(declared.FinalState.Position, read.FinalState.Position);
        Assert.Equal(declared.FinalState.Velocity, read.FinalState.Velocity);
    }

    /// <summary>
    /// The box of a map is a hard edge and both its faces are landed on: straight up to the
    /// box, an arc inside it, straight after it, and the exit point and time by geometry.
    /// </summary>
    /// <remarks>
    /// Entering at the origin going +x into B along +z, a cation moves on the circle of radius
    /// <c>r</c> centered on (0, -r). A box of depth <c>L</c> less than <c>r</c> is left
    /// through its far face after turning through <c>theta = asin(L / r)</c>, at
    /// <c>y = -r (1 - cos theta)</c>, and the ion then goes straight at that angle. To a plane
    /// a distance <c>D</c> past the box that is <c>D tan theta</c> further down, after
    /// <c>D / (v cos theta)</c>.
    /// </remarks>
    [Fact]
    public void BothFacesOfTheBoxAreLandedOnAndTheExitIsWhereGeometryPutsIt()
    {
        var species = Light;
        var v = Speed(species, 1000.0);
        var omega = Math.Abs(species.ChargeSi) * FluxDensity / species.MassSi;
        var radius = v / omega;

        const double Before = 0.012;
        const double Depth = 0.040;
        const double After = 0.025;

        Assert.True(Depth < radius);

        var box = new FieldRegion(0.0, Depth, -0.2, 0.2, -0.05, 0.05);
        var magnet = SampledMagneticField.Bounded(Uniform(box, new Vec3(0.0, 0.0, FluxDensity)), Vec3.Zero);
        var field = MagnetizedField.Around(FieldFreeSpace.Instance, magnet);

        var theta = Math.Asin(Depth / radius);
        var exitY = -radius * (1.0 - Math.Cos(theta));
        var endY = exitY - (After * Math.Tan(theta));
        var time = (Before / v) + (theta / omega) + (After / (v * Math.Cos(theta)));

        // A cadence no flight reaches, so the only samples are the launch, each landing and the end.
        var recorder = new TrajectoryRecorder(1e9);
        TrajectoryStopFunction detector = (in PhaseState s) => Depth + After - s.Position.X;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(new Vec3(-Before, 0.0, 0.0), new Vec3(v, 0.0, 0.0)), species, field,
            new IntegrationSettings { MaximumFlightTime = 1.0, RelativeTolerance = 1e-12 }, detector, recorder);

        var onEntry = recorder.Samples.Where(s => Math.Abs(s.Position.X) < 1e-12).ToList();
        var onExit = recorder.Samples.Where(s => Math.Abs(s.Position.X - Depth) < 1e-12).ToList();

        output.WriteLine(
            $"end y = {result.FinalState.Position.Y * 1e3:F9} mm against {endY * 1e3:F9}; t = {result.FlightTimeSeconds * 1e9:F6} ns "
            + $"against {time * 1e9:F6}; exit angle {Math.Atan2(-result.FinalState.Velocity.Y, result.FinalState.Velocity.X):F12} rad "
            + $"against {theta:F12}; landed on the entry face {onEntry.Count} time(s) and the exit face {onExit.Count} time(s); "
            + $"exit y there {(onExit.Count > 0 ? onExit[0].Position.Y * 1e3 : double.NaN):F9} mm against {exitY * 1e3:F9}; "
            + $"{result.AnalyticDriftDistance * 1e3:F6} mm taken as straight flight against "
            + $"{(Before + (After / Math.Cos(theta))) * 1e3:F6}; {result.AcceptedSteps} steps, {result.RejectedSteps} rejected");

        Assert.Equal(TrajectoryOutcome.StopConditionMet, result.Outcome);

        // Landed on each face once, at the place geometry puts the crossing.
        Assert.Single(onEntry);
        Assert.Single(onExit);
        Assert.Equal(0.0, onEntry[0].Position.Y, 1e-12);
        Assert.Equal(exitY, onExit[0].Position.Y, radius * 1e-9);

        Assert.Equal(endY, result.FinalState.Position.Y, radius * 1e-9);
        Assert.Equal(time, result.FlightTimeSeconds, time * 1e-9);
        Assert.Equal(v * Math.Cos(theta), result.FinalState.Velocity.X, v * 1e-9);
        Assert.Equal(-v * Math.Sin(theta), result.FinalState.Velocity.Y, v * 1e-9);

        // The approach is taken as an exact straight flight, which stops at the box's face, and
        // nothing inside the box is: the straight flight taken is never more than there is
        // outside it. (After the exit face the integrator steps before it drifts again, here
        // for 1.4 mm, as it does leaving a declared magnet at an angle.)
        Assert.InRange(result.AnalyticDriftDistance, Before - 1e-12, Before + (After / Math.Cos(theta)) + 1e-12);
    }

    /// <summary>
    /// A field that grows linearly across the ion's path bends it by the closed form of that
    /// field, which a map samples exactly: the interpolated field, not only a uniform one, is
    /// what the ion feels.
    /// </summary>
    /// <remarks>
    /// With <c>B_z = g x</c> and an ion entering at x = 0 going +x, <c>dv_y/dt = -(q/m) g x v_x</c>,
    /// so <c>v_y = -(q g / 2m) x^2</c> at any x reached: the transverse velocity is the flux
    /// through the strip the ion has crossed, whatever its path. At a depth where
    /// <c>|v_y| = v sin(phi)</c> the direction is <c>phi</c>.
    /// </remarks>
    [Fact]
    public void ALinearGradientBendsTheIonByItsClosedForm()
    {
        var species = Light;
        var v = Speed(species, 1000.0);
        const double Gradient = 4.0;
        const double Depth = 0.05;

        var count = 6;
        var nodes = count * count * count;
        var bz = new double[nodes];
        var spacing = new Vec3(Depth / (count - 1), 0.4 / (count - 1), 0.1 / (count - 1));

        for (var n = 0; n < nodes; n++)
        {
            bz[n] = Gradient * (n % count) * spacing.X;
        }

        var samples = new ImportedFluxDensity(
            "sampled", "none", "B", count, count, count, new Vec3(0.0, -0.2, -0.05), spacing,
            new double[nodes], new double[nodes], bz);

        var field = MagnetizedField.Around(FieldFreeSpace.Instance, SampledMagneticField.Bounded(samples, Vec3.Zero));
        TrajectoryStopFunction exit = (in PhaseState s) => Depth - s.Position.X;

        var result = TrajectoryIntegrator.Integrate(
            new PhaseState(new Vec3(-0.01, 0.0, 0.0), new Vec3(v, 0.0, 0.0)), species, field,
            new IntegrationSettings { MaximumFlightTime = 1.0, RelativeTolerance = 1e-12 }, exit);

        var expected = -(species.ChargeSi / species.MassSi) * Gradient * Depth * Depth / 2.0;

        output.WriteLine(
            $"v_y at {Depth * 1e3} mm = {result.FinalState.Velocity.Y:F6} m/s against -(q g / 2m) x^2 = {expected:F6} "
            + $"({Math.Abs((result.FinalState.Velocity.Y / expected) - 1.0):E2}); speed kept to "
            + $"{Math.Abs((result.FinalState.Velocity.Length / v) - 1.0):E2}");

        Assert.Equal(TrajectoryOutcome.StopConditionMet, result.Outcome);
        Assert.Equal(expected, result.FinalState.Velocity.Y, Math.Abs(expected) * 1e-9);
        Assert.Equal(v, result.FinalState.Velocity.Length, v * 1e-10);
    }
}
