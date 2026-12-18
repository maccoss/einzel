using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// How large the image charge of a packet is: the field a packet's own charge induces on the
/// electrodes round it, read back at the packet, against the packet's own field.
/// </summary>
/// <remarks>
/// <para>
/// The two space-charge methods that fly trajectories leave the electrodes out. The direct
/// sum is the packet in free space, and particle-in-cell solves on a box of its own that
/// travels with the packet. A packet beside metal also feels the charge it draws onto the
/// metal, and nothing here computes it for a flown packet. Before building that, this
/// measures what is being left out, on the device whose capacity question raised it.
/// </para>
/// <para>
/// One Poisson solve on the instrument's own mesh, with every electrode grounded and the
/// packet's charge as the source, is the packet's field with its images in it. At the middle
/// of a round packet the packet's own field is nothing by symmetry, so the field there is the
/// images' alone. The first test holds that reading to a closed form: a line charge between
/// two grounded planes. The second reads it in the linear ion trap's cross-section.
/// </para>
/// <para>
/// A cross-section's packet is a line: charge per unit length along the rods. That is the
/// trap's own geometry - a cloud tens of millimeters long and a fraction of one across - and
/// it is the limit in which the images are largest, since a line's field falls as one over
/// the distance where a point's falls as its square.
/// </para>
/// </remarks>
public sealed class ImageChargeStudy(ITestOutputHelper output)
{
    private const double Epsilon0 = 8.8541878128e-12;
    private const double LineCharge = 1.0e-12;

    /// <summary>The field at a node, by central differences of the potential.</summary>
    private static (double X, double Y) FieldAt(ScalarField2D potential, int i, int j)
    {
        var grid = potential.Grid;

        return (
            -(potential[i + 1, j] - potential[i - 1, j]) / (2.0 * grid.SpacingX),
            -(potential[i, j + 1] - potential[i, j - 1]) / (2.0 * grid.SpacingY));
    }

    /// <summary>A round Gaussian line charge centered on a node, as the source of grad^2 phi = source.</summary>
    private static ScalarField2D Source(Grid2D grid, int ci, int cj, double sigma)
    {
        var source = new ScalarField2D(grid);
        var (cx, cy) = (grid.X(ci), grid.Y(cj));
        var sum = 0.0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                var (dx, dy) = (grid.X(i) - cx, grid.Y(j) - cy);
                var weight = Math.Exp(-((dx * dx) + (dy * dy)) / (2.0 * sigma * sigma));

                source[i, j] = weight;
                sum += weight;
            }
        }

        // Normalized on the mesh, so the charge deposited is the charge declared whatever the cell.
        var scale = -LineCharge / (Epsilon0 * sum * grid.SpacingX * grid.SpacingY);

        foreach (ref var value in source.Values)
        {
            value *= scale;
        }

        return source;
    }

    /// <summary>The largest field of a round Gaussian line charge alone: at 1.585 sigma from its middle.</summary>
    private static double OwnPeakField(double sigma) => 0.4513 * LineCharge / (2.0 * Math.PI * Epsilon0 * sigma);

    /// <summary>
    /// A line charge between two grounded planes: the field at the charge is its images', and
    /// their sum is a cotangent.
    /// </summary>
    /// <remarks>
    /// Images of alternating sign at <c>-d + 2nH</c> and <c>d + 2nH</c>; the second family
    /// cancels in pairs and the first sums to <c>-(lambda / 4 epsilon0 H) cot(pi d / H)</c>, toward
    /// the nearer plane. As <c>H</c> grows it is the single image of a plane,
    /// <c>lambda / (4 pi epsilon0 d)</c>. The box is eight times wider than it is tall, so its
    /// side walls, whose reach falls as <c>exp(-pi x / H)</c>, are out of it.
    /// </remarks>
    [Theory]
    [InlineData(5.0)]
    [InlineData(10.0)]
    [InlineData(20.0)]
    public void ALineChargeBetweenGroundedPlanesFeelsItsImages(double millimeters)
    {
        const double Height = 0.04;
        const double HalfWidth = 0.16;
        const double Cell = 0.00025;

        var solve = new CompiledSolvedField
        {
            MinX = -HalfWidth, MaxX = HalfWidth, MinY = 0.0, MaxY = Height, CellSize = Cell, Tolerance = 1e-11, Electrodes = [],
        };

        var grid = GeometryBuilder.BuildGrid(solve);
        var mask = GeometryBuilder.BuildMask(solve, grid);

        var ci = (grid.CountX - 1) / 2;
        var cj = (int)Math.Round(millimeters * 1e-3 / grid.SpacingY);
        var d = grid.Y(cj);

        var (potential, report) = PoissonSolver2D.Solve(mask, 1e-11, maximumCycles: 400, source: Source(grid, ci, cj, sigma: 0.001));

        Assert.True(report.Converged);

        var (ex, ey) = FieldAt(potential, ci, cj);
        var expected = -(LineCharge / (4.0 * Epsilon0 * Height)) / Math.Tan(Math.PI * d / Height);
        var plane = -LineCharge / (4.0 * Math.PI * Epsilon0 * d);

        output.WriteLine(
            $"{d * 1e3:F2} mm above the lower plane: image field {ey:E5} V/m against {expected:E5} by the cotangent "
            + $"({(ey / expected) - 1.0:E2} apart), {plane:E4} for one plane alone; across, {ex:E2}");

        // Half way up the two planes pull equally and the field is nothing: there the test is
        // an absolute one, against the scale of a single image.
        if (Math.Abs(expected) < 1e-3 * Math.Abs(plane))
        {
            Assert.True(Math.Abs(ey) < 1e-3 * Math.Abs(plane), $"half way between the planes the field is {ey:E3} V/m");
        }
        else
        {
            Assert.Equal(expected, ey, Math.Abs(expected) * 5e-3);
        }

        Assert.True(Math.Abs(ex) < 1e-6 * Math.Abs(plane), "the field across is nothing by symmetry");
    }

    /// <summary>
    /// In the linear ion trap's cross-section: the image field at a packet's middle, against
    /// the packet's own largest field, as the packet moves off the axis toward a rod.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A round wire of charge at distance <c>d</c> from the axis of a grounded pipe of radius
    /// <c>R</c> is pulled outward by <c>lambda d / (2 pi epsilon0 (R^2 - d^2))</c>. Four
    /// hyperbolic rods with gaps between them are not a pipe, and the closed form is printed
    /// beside the measurement for scale, not asserted.
    /// </para>
    /// <para>
    /// What is asserted is what the measurement has to satisfy whatever its size: nothing on
    /// the axis, by symmetry; outward and growing with the offset; and the same for a packet
    /// of twice the width, since the images are far from the packet and see its charge and
    /// not its shape.
    /// </para>
    /// </remarks>
    [Fact]
    public void InTheLinearIonTrapTheImagesAreASmallPartOfThePacketsOwnField()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("linear-ion-trap"))).Model!;
        var declared = model.Fields.Single(f => f.Solve is not null).Solve!;

        // Every conductor grounded: the charge is the only thing in the solve.
        var solve = declared with
        {
            Electrodes = [.. declared.Electrodes.Select(e => e with { Potential = 0.0, Taps = [] })],
            Drives = [],
            Stages = [],
        };

        var grid = GeometryBuilder.BuildGrid(solve);
        var mask = GeometryBuilder.BuildMask(solve, grid);
        var coarsen = GeometryBuilder.Coarsener(solve);

        var cj = (int)Math.Round((0.0 - grid.OriginY) / grid.SpacingY);
        var axis = (int)Math.Round((0.0 - grid.OriginX) / grid.SpacingX);

        Assert.Equal(0.0, grid.X(axis), 1e-12);
        Assert.Equal(0.0, grid.Y(cj), 1e-12);

        // The x rods' faces are at the field radius plus the stretch: 4.75 mm.
        const double Pipe = 0.00475;

        double Image(double offset, double sigma, out double at)
        {
            var ci = axis + (int)Math.Round(offset / grid.SpacingX);
            at = grid.X(ci);

            var (potential, report) = PoissonSolver2D.Solve(
                mask, 1e-10, maximumCycles: 400, coarsen: coarsen, source: Source(grid, ci, cj, sigma));

            Assert.True(report.Converged, $"the solve with the packet at {at * 1e3:F2} mm did not converge");

            var (ex, ey) = FieldAt(potential, ci, cj);

            Assert.True(Math.Abs(ey) < 1e-6 * OwnPeakField(sigma), "the field across the line to the rod is nothing by symmetry");

            return ex;
        }

        const double Narrow = 0.00025;
        const double Wide = 0.0005;

        output.WriteLine($"mesh {grid.CountX} x {grid.CountY}, cell {grid.SpacingX * 1e3:F4} mm; the packet's own largest field is 0.4513 lambda / (2 pi epsilon0 sigma)");
        output.WriteLine("offset   image field, 0.25 mm packet   of its own largest   image field, 0.5 mm packet   of its own   a pipe of 4.75 mm");

        var previous = 0.0;

        foreach (var offset in new[] { 0.0, 0.0005, 0.001, 0.002, 0.003, 0.004 })
        {
            var narrow = Image(offset, Narrow, out var at);
            var wide = Image(offset, Wide, out _);
            var pipe = LineCharge * at / (2.0 * Math.PI * Epsilon0 * ((Pipe * Pipe) - (at * at)));

            output.WriteLine(
                $"{at * 1e3,5:F2} mm   {narrow,12:E4} V/m   {narrow / OwnPeakField(Narrow),8:P2}   "
                + $"{wide,12:E4} V/m   {wide / OwnPeakField(Wide),8:P2}   {pipe,12:E4} V/m");

            if (offset == 0.0)
            {
                Assert.True(Math.Abs(narrow) < 1e-4 * OwnPeakField(Narrow), $"on the axis the image field is {narrow:E3} V/m");
                continue;
            }

            Assert.True(narrow > previous, "the image field grows as the packet nears the rod, and points at the rod");
            previous = narrow;

            // Clear of the rod by several widths the images see the charge and not its shape.
            if (offset <= 0.003)
            {
                Assert.Equal(narrow, wide, Math.Abs(narrow) * 0.05);
            }
        }

        // Within a millimeter of the axis, where a cooled cloud sits and where it is when the
        // scan begins to move it: a few percent of the packet's own field.
        var nearAxis = Image(0.001, Narrow, out _) / OwnPeakField(Narrow);

        Assert.InRange(nearAxis, 0.005, 0.06);
    }
}
