using Einzel.Core.Geometry;
using Einzel.Core.Results;
using Einzel.Transport.Interaction;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// The particle-in-cell self-field holds the whole packet, and says when it could not.
/// </summary>
/// <remarks>
/// <para>
/// A review found three things it computed or assumed and nobody saw. Its box was a cube sized
/// from the packet's three-dimensional RMS radius, whatever the packet's shape, so a long thin
/// packet could reach past it: the charge outside was counted in <c>ChargeOutside</c>, which
/// nothing read, and a member outside the box was gathered a field of exactly zero. Between
/// solves the box was not checked at all - a refresh is decided by the RMS radius, which one
/// member leaving barely moves. The Poisson solve's own <c>Converged</c> was dropped. And the
/// resolution warning compares the cell with the mean spacing of a ball of that radius, which
/// says nothing about a packet thinner than a cell in one direction.
/// </para>
/// </remarks>
public sealed class ParticleInCellEvidenceTests(ITestOutputHelper output)
{
    private const double Elementary = 1.602176634e-19;
    private const double Dalton = 1.66053906892e-27;

    private static Vec3[] Accelerate(ParticleInCell field, Vec3[] positions)
    {
        var active = new bool[positions.Length];
        var accelerations = new Vec3[positions.Length];

        Array.Fill(active, true);
        field.Accumulate(positions, active, accelerations);

        return accelerations;
    }

    // Evenly along z over [-half, half], with a small transverse jitter.
    private static Vec3[] Line(int count, double half, double across, int seed)
    {
        var random = new Random(seed);
        var points = new Vec3[count];

        for (var k = 0; k < count; k++)
        {
            points[k] = new Vec3(
                across * ((2.0 * random.NextDouble()) - 1.0),
                across * ((2.0 * random.NextDouble()) - 1.0),
                half * ((2.0 * k / (count - 1.0)) - 1.0));
        }

        return points;
    }

    private static Vec3[] Ball(int count, double radius, int seed)
    {
        var random = new Random(seed);
        var points = new Vec3[count];

        for (var k = 0; k < count; k++)
        {
            var cos = (2.0 * random.NextDouble()) - 1.0;
            var phi = 2.0 * Math.PI * random.NextDouble();
            var sin = Math.Sqrt(Math.Max(0.0, 1.0 - (cos * cos)));
            var r = radius * Math.Cbrt(random.NextDouble());

            points[k] = new Vec3(r * sin * Math.Cos(phi), r * sin * Math.Sin(phi), r * cos);
        }

        return points;
    }

    [Fact]
    public void ALongPacketIsHeldWholeAndItsEndsArePushedOutward()
    {
        // A line's RMS radius is its half-length over root three, so at a padding of 1.5 a box
        // of 1.15 x 1.5 x 0.577 = 0.996 half-lengths stops short of its ends.
        var positions = Line(400, 5e-3, 2e-5, seed: 3);
        var grid = new ParticleInCell(1.0e5, positions.Length, Elementary, 500.0 * Dalton, nodes: 32, padding: 1.5);

        var accelerations = Accelerate(grid, positions);

        output.WriteLine($"charge outside {grid.ChargeOutside:P3}; end members a_z = {accelerations[0].Z:G4}, {accelerations[^1].Z:G4} m/s^2");

        Assert.Equal(0.0, grid.ChargeOutside);

        // A uniform line charge pushes its ends outward along itself.
        Assert.True(accelerations[^1].Z > 0.0, $"far end a_z = {accelerations[^1].Z:G4}");
        Assert.True(accelerations[0].Z < 0.0, $"near end a_z = {accelerations[0].Z:G4}");
        Assert.DoesNotContain(grid.Warnings(), w => w.Code == "spacecharge.charge-outside-grid");
    }

    [Fact]
    public void AMemberThatLeavesTheBoxBetweenSolvesForcesASolve()
    {
        // One member of 2,000 leaving the box moves the RMS radius by under one per cent, well
        // inside the 5 per cent that triggers a refresh - so it was gathered from a box it is not
        // in, and a field of zero is what CloudInCell returns there.
        var positions = Ball(2000, 1e-3, seed: 11);
        var grid = new ParticleInCell(1.0e6, positions.Length, Elementary, 500.0 * Dalton, nodes: 16);

        Accelerate(grid, positions);
        Assert.Equal(1, grid.Solves);

        var moved = (Vec3[])positions.Clone();
        moved[0] = new Vec3(4.0e-3, 0.0, 0.0);

        var accelerations = Accelerate(grid, moved);

        output.WriteLine($"{grid.Solves} solves; the escaped member's a_x = {accelerations[0].X:G4} m/s^2");

        Assert.Equal(2, grid.Solves);
        Assert.True(accelerations[0].X > 0.0, $"a_x = {accelerations[0].X:G4}");
    }

    [Fact]
    public void APacketThinnerThanACellIsReported()
    {
        var line = Line(400, 5e-3, 2e-6, seed: 5);
        var thin = new ParticleInCell(1.0e5, line.Length, Elementary, 500.0 * Dalton, nodes: 32, padding: 4.0);
        Accelerate(thin, line);

        var ball = Ball(400, 1e-3, seed: 5);
        var round = new ParticleInCell(1.0e5, ball.Length, Elementary, 500.0 * Dalton, nodes: 32, padding: 4.0);
        Accelerate(round, ball);

        foreach (var w in thin.Warnings())
        {
            output.WriteLine($"{w.Code} [{w.Severity}]: {w.Message}");
        }

        var warning = Assert.Single(thin.Warnings(), w => w.Code == "spacecharge.grid-thin");
        Assert.Equal(WarningSeverity.ValidityViolation, warning.Severity);
        Assert.DoesNotContain(round.Warnings(), w => w.Code == "spacecharge.grid-thin");
    }

    [Fact]
    public void ASolveThatStopsShortOfItsToleranceIsReported()
    {
        var ball = Ball(400, 1e-3, seed: 7);
        var grid = new ParticleInCell(1.0e5, ball.Length, Elementary, 500.0 * Dalton, nodes: 32)
        {
            MaximumCycles = 1,
        };

        Accelerate(grid, ball);

        var warning = Assert.Single(grid.Warnings(), w => w.Code == "spacecharge.solve-unconverged");
        Assert.Equal(WarningSeverity.ValidityViolation, warning.Severity);

        // The control: the same packet at the shipped cycle limit converges and says nothing.
        var shipped = new ParticleInCell(1.0e5, ball.Length, Elementary, 500.0 * Dalton, nodes: 32);
        Accelerate(shipped, ball);
        Assert.Empty(shipped.Warnings());
    }
}
