using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Fields;
using Einzel.Fields.Solved;
using Einzel.Transport.Integration;
using Einzel.Transport.Interaction;
using Xunit.Abstractions;

namespace Einzel.Transport.Tests;

/// <summary>
/// The charge a packet draws onto the electrodes beside it, against closed forms the engine
/// has no part in.
/// </summary>
/// <remarks>
/// <para>
/// The pairwise sum and the packet's own grid treat a packet as alone in space.
/// <see cref="ImageChargeField"/> adds the field of the charge it induces on the conductors of
/// a volume solve, by solving Laplace's equation for the image potential with minus the
/// packet's free-space potential on every conductor. Every expectation here is the method of
/// images written out in the test: one image for a plane, a series for two planes, the
/// inversion in a sphere for a spherical cavity.
/// </para>
/// <para>
/// The three geometries are cut differently on purpose. The single plane is the face of a
/// slab electrode lying between planes of nodes, so its boundary values are those of cut
/// arms; the pair of planes are grounded faces of the domain, so theirs are those of fixed
/// nodes; and the cavity is a curved surface, cut everywhere.
/// </para>
/// </remarks>
public sealed class ImageChargeTests(ITestOutputHelper output)
{
    private const double K = CoulombInteraction.CoulombConstantSi;
    private const double Q = 1.602176634e-19;
    private const double Dalton = 1.66053906892e-27;
    private const double Mass = 500.0 * Dalton;

    private static readonly EdgeCondition[] Grounded =
    [
        EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
        EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
        EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
    ];

    /// <summary>The image field at one charge, in volts per meter, from one solve.</summary>
    private static Vec3 ImageFieldAtCharge(ImageChargeSolver3D solver, Vec3 at, double softening = 0.0)
    {
        var (field, report) = solver.Solve([at.X], [at.Y], [at.Z], 1, K * Q, softening);

        Assert.True(report.Converged, "the image solve did not converge");
        Assert.Empty(report.Warnings);

        return field.ElectricFieldAt(at);
    }

    // ------------------------------------------------------------------ one plane

    private const double PlaneBox = 0.032;
    private const double PlaneFace = 0.0023;

    /// <summary>
    /// A grounded slab filling one end of a grounded box, its face between planes of nodes at
    /// every mesh used.
    /// </summary>
    private static Geometry3D Slab(int intervals)
    {
        var slab = new CompiledElectrode3D
        {
            Name = "slab",
            Shape = Electrode3DShape.Box,
            MinX = -0.005, MaxX = PlaneFace,
            MinY = -0.03, MaxY = 0.03,
            MinZ = -0.03, MaxZ = 0.03,
            Potential = 0.0,
        };

        return new Geometry3D(
            0.0, -0.5 * PlaneBox, -0.5 * PlaneBox, PlaneBox, 0.5 * PlaneBox, 0.5 * PlaneBox,
            PlaneBox / intervals, [slab], 1e-10);
    }

    /// <summary>
    /// One charge a distance d from a grounded plane is pulled toward it by
    /// q^2 / (16 pi eps0 d^2), the force of one image charge 2d away.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The tolerance is the box and the mesh, added.</b> A plane alone in space is not
    /// something a solve has: the slab's face is 32 mm square in a grounded box whose side
    /// walls are 16 mm from the charge and whose far wall is 30 mm from the face. The side
    /// walls' leading effect is the four images of the plane's image, which push the charge
    /// off the plane by 4 (d/W)^3 / (1 + (d/W)^2)^(3/2) of the force - 0.10, 0.33 and 0.76
    /// percent at the three distances - and the far wall's image pulls it off by
    /// (d / (L - d))^2, 0.12 to 0.52 percent: up to 1.3 percent together, all of one sign.
    /// The mesh's share at the finest mesh, where the charge is 4, 6 and 8 cells from the
    /// face, is under a percent. Two percent holds both; measured, 0.73, 0.13 and 0.32.
    /// </para>
    /// <para>
    /// The worst of the three distances is 4.2, 3.1 and 0.73 percent at 32, 64 and 128
    /// intervals, where the nearest charge is one, two and four cells from the face.
    /// </para>
    /// </remarks>
    [Fact]
    public void OneChargeBesideAGroundedPlaneIsPulledByItsImage()
    {
        double[] distances = [0.001, 0.0015, 0.002];
        int[] meshes = [32, 64, 128];
        var errors = new double[meshes.Length, distances.Length];

        for (var m = 0; m < meshes.Length; m++)
        {
            var solver = new ImageChargeSolver3D(Slab(meshes[m]));

            for (var k = 0; k < distances.Length; k++)
            {
                var d = distances[k];
                var field = ImageFieldAtCharge(solver, new Vec3(PlaneFace + d, 0.0, 0.0));

                var force = Q * field.X;
                var exact = -K * Q * Q / (4.0 * d * d);
                var along = Q * Math.Sqrt((field.Y * field.Y) + (field.Z * field.Z));

                errors[m, k] = (force - exact) / Math.Abs(exact);

                output.WriteLine(
                    $"{meshes[m],4} intervals, d = {d * 1e3:F1} mm ({d * meshes[m] / PlaneBox:F1} cells): "
                    + $"{force:E5} N against {exact:E5}, {errors[m, k]:P2}; along the plane {along / Math.Abs(exact):E1}");

                // Nothing along the plane, by symmetry.
                Assert.True(along < 1e-6 * Math.Abs(exact), $"{along / Math.Abs(exact):E2} along the plane");
            }
        }

        var worst = new double[meshes.Length];

        for (var m = 0; m < meshes.Length; m++)
        {
            for (var k = 0; k < distances.Length; k++)
            {
                worst[m] = Math.Max(worst[m], Math.Abs(errors[m, k]));
            }
        }

        output.WriteLine($"worst of the three distances: {worst[0]:P2}, {worst[1]:P2}, {worst[2]:P2}");

        for (var k = 0; k < distances.Length; k++)
        {
            Assert.True(
                Math.Abs(errors[2, k]) < 0.02,
                $"at {distances[k] * 1e3} mm the finest mesh is {errors[2, k]:P2} from the closed form");
        }

        // Falling with the mesh. Not asked distance by distance: where the charge stands in its
        // cell changes with the mesh, and at one or two cells from the face the error changes
        // sign with it.
        Assert.True(worst[1] < worst[0], "32 to 64 intervals did not reduce the worst error");
        Assert.True(worst[2] < 0.5 * worst[1], "64 to 128 intervals did not halve the worst error");
    }

    // ------------------------------------------------------------------ two planes

    private const double Gap = 0.016;

    /// <summary>Two grounded planes, the x faces of the domain, with the side faces some gaps away.</summary>
    private static Geometry3D Planes(int intervals, double sideGaps = 1.5) =>
        new(0.0, -sideGaps * Gap, -sideGaps * Gap, Gap, sideGaps * Gap, sideGaps * Gap, Gap / intervals, [], 1e-10)
        {
            Faces = Grounded,
        };

    /// <summary>
    /// The field at a charge between two grounded planes from its images, along x, for unit
    /// <c>q / (4 pi eps0)</c>: the images are -q at -d + 2mH for every m and +q at d + 2mH for
    /// every m but zero, summed in pairs of opposite m so the series converges.
    /// </summary>
    private static double SeriesField(double d, double gap)
    {
        var sum = 0.0;

        for (var m = 200_000; m >= 1; m--)
        {
            sum += Pull(d - (-d + (2.0 * m * gap))) + Pull(d - (-d - (2.0 * m * gap)));
            sum -= Pull(d - (d + (2.0 * m * gap))) + Pull(d - (d - (2.0 * m * gap)));
        }

        return sum + Pull(2.0 * d);

        // The field a unit negative charge makes a signed distance r along x from itself.
        static double Pull(double r) => -Math.Sign(r) / (r * r);
    }

    /// <summary>The image potential at the charge itself, for unit <c>q / (4 pi eps0)</c>.</summary>
    private static double SeriesPotential(double d, double gap)
    {
        var sum = 0.0;

        for (var m = 200_000; m >= 1; m--)
        {
            sum += (1.0 / (m * gap))
                - (1.0 / Math.Abs((2.0 * d) - (2.0 * m * gap)))
                - (1.0 / Math.Abs((2.0 * d) + (2.0 * m * gap)));
        }

        return sum - (1.0 / (2.0 * d));
    }

    /// <summary>
    /// Between two grounded planes the image field at a charge is the sum over its images in
    /// both, and is nothing half way.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The reference has no box in it to a part in ten thousand: between grounded planes a
    /// charge's potential dies along them as exp(-pi rho / H), so side walls 1.5 gaps away
    /// return exp(-3 pi), 8e-5, of it. So this is where the mesh's own error is read: second
    /// order, 9 percent with the charge two cells from a plane, 2 percent at four and half a
    /// percent at eight.
    /// </para>
    /// <para>
    /// Normalized by the pull of the nearer plane alone, q / (16 pi eps0 d^2), so that the
    /// case half way, where the answer is nothing, has something to be small against.
    /// </para>
    /// </remarks>
    [Fact]
    public void BetweenTwoGroundedPlanesTheImageFieldIsTheSeriesOverBoth()
    {
        double[] fractions = [0.125, 0.25, 0.5];
        int[] meshes = [16, 32, 64];
        var errors = new double[meshes.Length, fractions.Length];

        for (var m = 0; m < meshes.Length; m++)
        {
            var solver = new ImageChargeSolver3D(Planes(meshes[m]));

            for (var k = 0; k < fractions.Length; k++)
            {
                var d = fractions[k] * Gap;
                var got = ImageFieldAtCharge(solver, new Vec3(d, 0.0, 0.0)).X;
                var exact = K * Q * SeriesField(d, Gap);
                var scale = K * Q / (4.0 * d * d);

                errors[m, k] = (got - exact) / scale;

                output.WriteLine(
                    $"{meshes[m],3} intervals across the gap, d = H x {fractions[k]} ({fractions[k] * meshes[m]:F0} cells): "
                    + $"{got:E5} V/m against {exact:E5}, {errors[m, k]:P3} of the nearer plane's pull");
            }
        }

        // Half way, nothing, at every mesh: by the symmetry of the mesh itself.
        for (var m = 0; m < meshes.Length; m++)
        {
            Assert.True(Math.Abs(errors[m, 2]) < 1e-9, $"half way the field is {errors[m, 2]:E2} of a plane's pull");
        }

        // An eighth and a quarter of the gap from a plane: 8 and 16 cells at the finest mesh.
        Assert.True(Math.Abs(errors[2, 0]) < 0.008, $"{errors[2, 0]:P3}");
        Assert.True(Math.Abs(errors[2, 1]) < 0.003, $"{errors[2, 1]:P3}");

        // Second order: a halving takes the error down by about four.
        for (var k = 0; k < 2; k++)
        {
            Assert.InRange(errors[0, k] / errors[1, k], 3.0, 5.5);
            Assert.InRange(errors[1, k] / errors[2, k], 3.0, 5.5);
        }
    }

    /// <summary>
    /// An image mesh twice as coarse as the applied field's is the mesh of the geometry at
    /// twice the cell size, and has four times its error.
    /// </summary>
    /// <remarks>
    /// What the default of one was chosen from: an eighth of the nodes, and with the charge
    /// eight applied-field cells from a plane 2.1 percent where the applied mesh has 0.5.
    /// </remarks>
    [Fact]
    public void ACoarserImageMeshCostsFourTimesTheError()
    {
        var at = new Vec3(0.125 * Gap, 0.0, 0.0);

        var fine = new ImageChargeSolver3D(Planes(64, sideGaps: 1.0));
        var coarsened = new ImageChargeSolver3D(Planes(64, sideGaps: 1.0), coarsening: 2.0);
        var coarse = new ImageChargeSolver3D(Planes(32, sideGaps: 1.0));

        Assert.Equal(65, fine.Grid.CountX);
        Assert.Equal(33, coarsened.Grid.CountX);
        Assert.Equal(2.0, coarsened.Coarsening);

        var exact = K * Q * SeriesField(at.X, Gap);
        var scale = K * Q / (4.0 * at.X * at.X);

        var onFine = (ImageFieldAtCharge(fine, at).X - exact) / scale;
        var onCoarsened = (ImageFieldAtCharge(coarsened, at).X - exact) / scale;

        output.WriteLine($"applied mesh {onFine:P2}, twice as coarse {onCoarsened:P2}");

        Assert.Equal(ImageFieldAtCharge(coarse, at).X, ImageFieldAtCharge(coarsened, at).X);
        Assert.InRange(onCoarsened / onFine, 3.0, 5.5);
    }

    // ------------------------------------------------------------------ a spherical cavity

    private const double Cavity = 0.016;

    private static Geometry3D CavityIn(int intervals)
    {
        const double Half = 0.02;

        var block = new CompiledElectrode3D
        {
            Name = "block",
            Shape = Electrode3DShape.Box,
            MinX = -0.025, MinY = -0.025, MinZ = -0.025,
            MaxX = 0.025, MaxY = 0.025, MaxZ = 0.025,
            Potential = 0.0,
            Holes = [new CompiledElectrode3D { Name = "cavity", Shape = Electrode3DShape.Sphere, Radius = Cavity }],
        };

        return new Geometry3D(-Half, -Half, -Half, Half, Half, Half, 2.0 * Half / intervals, [block], 1e-10);
    }

    /// <summary>
    /// A charge a distance s from the center of a grounded spherical cavity of radius a is
    /// pulled toward the nearest wall by q^2 a s / (4 pi eps0 (a^2 - s^2)^2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The inversion in a sphere (Jackson, Classical Electrodynamics, section 2.2, which works
    /// it for a charge outside a grounded sphere and notes that the same image serves with the
    /// charge inside): the image is -q a / s at a^2 / s from the center, on the charge's own
    /// radius, and the force between the two is the expression above. It is exact for the
    /// cavity alone, and the cavity is all there is: the metal round it is the solve's whole
    /// boundary, so this reference has no box in it at all, and the surface is curved, so
    /// every boundary value is a cut arm's.
    /// </para>
    /// <para>
    /// The charge is put along a direction that is no axis or diagonal of the mesh.
    /// </para>
    /// </remarks>
    [Fact]
    public void InAGroundedSphericalCavityTheImageIsTheInversionInTheSphere()
    {
        var direction = new Vec3(0.6, 0.48, 0.64);
        double[] fractions = [0.25, 0.5, 0.75];

        foreach (var intervals in new[] { 32, 64 })
        {
            var solver = new ImageChargeSolver3D(CavityIn(intervals));

            foreach (var fraction in fractions)
            {
                var s = fraction * Cavity;
                var field = ImageFieldAtCharge(solver, direction * s);
                var exact = K * Q * Cavity * s / Math.Pow((Cavity * Cavity) - (s * s), 2.0);

                var radial = (field.X * direction.X) + (field.Y * direction.Y) + (field.Z * direction.Z);
                var across = (field - (direction * radial)).Length;

                output.WriteLine(
                    $"{intervals,3} intervals, s = a x {fraction}: {radial:E5} V/m outward against {exact:E5}, "
                    + $"{(radial - exact) / exact:P3}; across the radius {across / exact:E1}");

                Assert.True(
                    Math.Abs(radial - exact) < (intervals == 32 ? 3e-3 : 8e-4) * exact,
                    $"{(radial - exact) / exact:P3} at {intervals} intervals, s = a x {fraction}");

                Assert.True(across < (intervals == 32 ? 1e-2 : 2e-3) * exact, $"{across / exact:E2} across the radius");
            }
        }
    }

    // ------------------------------------------------------------------ the field as a self-field

    private static ImageChargeField Field(
        Geometry3D geometry, double population, int macroparticles, double softening = 1e-9,
        double moveFraction = ImageChargeField.DefaultMoveFraction, int maximumCycles = 200)
    {
        var inner = new CoulombInteraction(population, macroparticles, Q, Mass, softening);

        return new ImageChargeField(
            inner, new ImageChargeSolver3D(geometry, maximumCycles: maximumCycles), Q, Mass, softening, moveFraction);
    }

    private static Vec3[] Push(ISelfField field, Vec3[] positions, bool[]? active = null)
    {
        active ??= [.. positions.Select(_ => true)];

        var accelerations = new Vec3[positions.Length];
        field.Accumulate(positions, active, accelerations);

        return accelerations;
    }

    /// <summary>
    /// The image force is what the inner self-field leaves out, added once: the acceleration
    /// with images, less the inner one, is the image field times the charge-to-mass ratio.
    /// </summary>
    [Fact]
    public void TheImageForceIsAddedOnceToWhatTheInnerFieldGives()
    {
        var geometry = Planes(16, sideGaps: 1.0);
        Vec3[] packet =
        [
            new(0.25 * Gap, 0.0, 0.0),
            new((0.25 * Gap) + 2e-4, 1e-4, 0.0),
            new((0.25 * Gap) - 1e-4, -2e-4, 1e-4),
        ];

        var image = Field(geometry, 3e4, 3, softening: 2e-5);
        var alone = new CoulombInteraction(3e4, 3, Q, Mass, 2e-5);

        var with = Push(image, packet);
        var without = Push(alone, packet);

        for (var k = 0; k < packet.Length; k++)
        {
            var expected = image.ImageFieldAt(packet[k]) * (Q / Mass);
            var added = with[k] - without[k];

            Assert.True(expected.Length > 0.0);
            Assert.True(
                (added - expected).Length <= 1e-9 * expected.Length,
                $"member {k}: {added} added, {expected} expected");
        }

        // The weight is the inner field's: three macroparticles standing for thirty thousand ions.
        Assert.Equal(1e4, image.Weight);
        Assert.Equal(1, image.Solves);
    }

    /// <summary>
    /// A macroparticle's image force goes as the charge it stands for: its acceleration, as
    /// its weight.
    /// </summary>
    [Fact]
    public void TheImageOfAMacroparticleIsTheImageOfEveryIonItStandsFor()
    {
        var geometry = Planes(16, sideGaps: 1.0);
        Vec3[] one = [new(0.25 * Gap, 0.0, 0.0)];

        var single = Push(Field(geometry, 1.0, 1), one)[0];
        var heavy = Push(Field(geometry, 250.0, 1), one)[0];

        Assert.True(single.X < 0.0, "the charge is not pulled toward the nearer plane");
        Assert.Equal(250.0, heavy.X / single.X, 9);
    }

    /// <summary>
    /// A member that has been absorbed draws no image and feels none.
    /// </summary>
    [Fact]
    public void AnAbsorbedMemberDrawsNoImageAndFeelsNone()
    {
        var geometry = Planes(16, sideGaps: 1.0);
        Vec3[] both = [new(0.25 * Gap, 0.0, 0.0), new(0.6 * Gap, 1e-3, 0.0)];
        Vec3[] first = [both[0]];

        var withAbsorbed = Push(Field(geometry, 2.0, 2), both, [true, false]);
        var alone = Push(Field(geometry, 1.0, 1), first);

        Assert.Equal(Vec3.Zero, withAbsorbed[1]);
        Assert.True(
            (withAbsorbed[0] - alone[0]).Length <= 1e-12 * alone[0].Length,
            $"{withAbsorbed[0]} with an absorbed neighbor, {alone[0]} alone");
    }

    /// <summary>
    /// The potential the conductors cancel is the potential of the charges the sum pushes
    /// with: softened as the sum softens it, and read on a conductor as exactly its negative.
    /// </summary>
    [Fact]
    public void TheFreePotentialIsThePairwiseSumsOwn()
    {
        const double Softening = 1.5e-3;

        var random = new Random(11);
        var packet = new Vec3[37];

        for (var k = 0; k < packet.Length; k++)
        {
            packet[k] = new Vec3(
                (0.3 + (0.2 * random.NextDouble())) * Gap,
                (random.NextDouble() - 0.5) * 2e-3,
                (random.NextDouble() - 0.5) * 2e-3);
        }

        var active = packet.Select(_ => true).ToArray();
        var sum = new CoulombInteraction(packet.Length * 100.0, packet.Length, Q, Mass, Softening);

        var x = packet.Select(p => p.X).ToArray();
        var y = packet.Select(p => p.Y).ToArray();
        var z = packet.Select(p => p.Z).ToArray();

        foreach (var at in new[] { new Vec3(0.0, 0.0, 0.0), new Vec3(0.004, 0.001, -0.002), new Vec3(0.0061, 0.0, 0.0003) })
        {
            var free = ImageChargeSolver3D.FreePotential(at.X, at.Y, at.Z, x, y, z, K * Q * 100.0, Softening);
            var summed = sum.PotentialAt(at, packet, active);

            Assert.True(Math.Abs(free - summed) < 1e-12 * Math.Abs(summed), $"{free} against the sum's {summed}");
        }

        // And through the field: at a node of a grounded face the image potential held is minus
        // the softened sum, which at this softening is far from minus the unsoftened one.
        var geometry = Planes(16, sideGaps: 1.0);
        var image = new ImageChargeField(sum, new ImageChargeSolver3D(geometry), Q, Mass, Softening);

        image.Accumulate(packet, active, new Vec3[packet.Length]);

        var node = new Vec3(0.0, 0.002, -0.001);
        var held = image.ImagePotentialAt(node);
        var softened = sum.PotentialAt(node, packet, active);
        var unsoftened = new CoulombInteraction(packet.Length * 100.0, packet.Length, Q, Mass, 1e-12)
            .PotentialAt(node, packet, active);

        Assert.True(Math.Abs(unsoftened - softened) > 1e-3 * softened, "the softening does not show at this node");
        Assert.True(Math.Abs(held + softened) < 1e-9 * softened, $"{held} held, {-softened} expected");
    }

    /// <summary>
    /// The notice a magnet gives a self-field reaches the method the images are added to, so a
    /// grid under images in a magnet still re-solves when the packet turns.
    /// </summary>
    [Fact]
    public void AMagnetsNoticeReachesTheFieldUnderTheImages()
    {
        var inner = new NoticedField();
        var image = new ImageChargeField(inner, new ImageChargeSolver3D(Planes(16, sideGaps: 1.0)), Q, Mass, 1e-6);

        Assert.False(inner.Noticed);
        image.FollowOrientation();
        Assert.True(inner.Noticed);
    }

    private sealed class NoticedField : ISelfField
    {
        public bool Noticed { get; private set; }

        public double Weight => 1.0;

        public string Method => "direct";

        public void FollowOrientation() => Noticed = true;

        public void Accumulate(ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations)
        {
        }
    }

    // ------------------------------------------------------------------ when it is solved again

    /// <summary>A grounded box of sixteen cells with nothing in it: a solve takes milliseconds.</summary>
    private static Geometry3D Box() =>
        new(0.0, 0.0, 0.0, 0.016, 0.016, 0.016, 0.001, [], 1e-10) { Faces = Grounded };

    /// <summary>
    /// The image potential is solved once, held while the packet stays near where it was, and
    /// solved again between steps when the packet has moved a tenth of its clearance, changed
    /// size or lost members.
    /// </summary>
    [Fact]
    public void TheImagePotentialIsHeldUntilThePacketHasChanged()
    {
        var field = Field(Box(), 4.0, 4);
        var active = new[] { true, true, true, true };

        // Centered some way from the nearest wall, RMS radius 0.2 mm.
        static Vec3[] At(double x, double spread = 2e-4) =>
        [
            new(x + spread, 0.008, 0.008), new(x - spread, 0.008, 0.008),
            new(x, 0.008 + spread, 0.008), new(x, 0.008 - spread, 0.008),
        ];

        Push(field, At(0.004));
        Assert.Equal(1, field.Solves);

        // A further evaluation, and a step that ends 0.3 mm on: under a tenth of 4 mm.
        Push(field, At(0.0041));
        field.StepTaken(At(0.0043), active);
        Assert.Equal(1, field.Solves);

        // 0.45 mm on: past a tenth, so solved between steps, and the clearance is now 3.55 mm.
        field.StepTaken(At(0.00355), active);
        Assert.Equal(2, field.Solves);

        field.StepTaken(At(0.00355 - 0.0003), active);
        Assert.Equal(2, field.Solves);

        // The same place, six percent larger: past the five percent a change of size is allowed.
        field.StepTaken(At(0.00355, spread: 2.12e-4), active);
        Assert.Equal(3, field.Solves);

        // One of four lost.
        field.StepTaken(At(0.00355, spread: 2.12e-4), [true, true, true, false]);
        Assert.Equal(4, field.Solves);

        Assert.Equal(0, field.MidStepSolves);
    }

    /// <summary>
    /// What a step may travel is half the move criterion, so that a step ends near where the
    /// criterion is met.
    /// </summary>
    [Fact]
    public void AStepMayTravelHalfTheMoveCriterion()
    {
        var field = Field(Box(), 1.0, 1, moveFraction: 0.2);

        Assert.Equal(double.PositiveInfinity, field.TravelLimit);

        Push(field, [new Vec3(0.004, 0.008, 0.008)]);

        Assert.Equal(0.5 * 0.2 * 0.004, field.TravelLimit, 12);

        // Never against less than a cell of the image mesh, however near a wall the packet is.
        var near = Field(Box(), 1.0, 1, moveFraction: 0.2);

        Push(near, [new Vec3(0.0002, 0.008, 0.008)]);

        Assert.Equal(0.5 * 0.2 * 0.001, near.TravelLimit, 12);
    }

    /// <summary>
    /// An evaluation in the middle of a step reads the potential held, and solves again only
    /// where the step has outrun the criterion twice over.
    /// </summary>
    [Fact]
    public void AStepThatOutrunsTheCriterionIsSolvedForWhereItIs()
    {
        var field = Field(Box(), 1.0, 1);

        Push(field, [new Vec3(0.004, 0.008, 0.008)]);
        Push(field, [new Vec3(0.004 + 0.0007, 0.008, 0.008)]);

        Assert.Equal(1, field.Solves);

        Push(field, [new Vec3(0.004 + 0.0009, 0.008, 0.008)]);

        Assert.Equal(2, field.Solves);
        Assert.Equal(1, field.MidStepSolves);
    }

    /// <summary>
    /// A packet whose centroid is outside the solved box prompts no solve and feels no image
    /// force, and the run is told how often.
    /// </summary>
    [Fact]
    public void OutsideTheSolvedBoxThereIsNoImageForce()
    {
        var field = Field(Box(), 1.0, 1);
        var pushed = Push(field, [new Vec3(0.02, 0.008, 0.008)]);

        Assert.Equal(Vec3.Zero, pushed[0]);
        Assert.Equal(0, field.Solves);

        var warning = Assert.Single(field.Warnings(), w => w.Code == "spacecharge.image-charges");

        Assert.Contains("outside the solved box", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every run says the images were in its self-field, how many solves that took and on what
    /// mesh; a solve that stopped short is a validity violation.
    /// </summary>
    [Fact]
    public void TheRunIsToldWhatWasSolvedAndWhetherItConverged()
    {
        Vec3[] packet = [new(0.004, 0.008, 0.008), new(0.0043, 0.0081, 0.008)];

        var good = Field(Box(), 2.0, 2);
        Push(good, packet);

        var said = Assert.Single(good.Warnings(), w => w.Code == "spacecharge.image-charges");

        Assert.Equal(WarningSeverity.Qualified, said.Severity);
        Assert.Contains("solved 1 time(s)", said.Message, StringComparison.Ordinal);
        Assert.Contains("17 x 17 x 17 mesh", said.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(good.Warnings(), w => w.Code == "spacecharge.solve-unconverged");
        Assert.True(good.LargestImageField > 0.0);
        Assert.True(good.LargestRatio > 0.0);
        Assert.True(good.SolveSeconds > 0.0);
        Assert.Equal("direct with image charges", good.Method);

        var cut = Field(Box(), 2.0, 2, maximumCycles: 1);
        Push(cut, packet);

        var stopped = Assert.Single(cut.Warnings(), w => w.Code == "spacecharge.solve-unconverged");

        Assert.Equal(WarningSeverity.ValidityViolation, stopped.Severity);
        Assert.Contains("1 of 1 image-charge solve(s)", stopped.Message, StringComparison.Ordinal);
    }

    /// <summary>Reading the image potential held allocates nothing (CMP-1).</summary>
    [Fact]
    public void AnEvaluationBetweenSolvesAllocatesNothing()
    {
        var field = Field(Box(), 3.0, 3);
        Vec3[] packet = [new(0.004, 0.008, 0.008), new(0.0043, 0.0081, 0.008), new(0.0039, 0.0079, 0.0082)];
        bool[] active = [true, true, true];
        var accelerations = new Vec3[3];

        // Warmed: the first evaluation solves, and the first few compile.
        for (var warm = 0; warm < 50; warm++)
        {
            field.Accumulate(packet, active, accelerations);
            field.StepTaken(packet, active);
        }

        var least = long.MaxValue;

        for (var window = 0; window < 5; window++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            for (var pass = 0; pass < 200; pass++)
            {
                field.Accumulate(packet, active, accelerations);
                field.StepTaken(packet, active);
            }

            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(1, field.Solves);
        Assert.Equal(0L, least);
    }

    // ------------------------------------------------------------------ flown

    /// <summary>
    /// One macroparticle released at rest between two grounded planes falls toward the nearer
    /// one, and the kinetic energy it has gained is the image energy it has given up.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The energy of a charge in the field of the charge it induces is half the charge times
    /// the image potential where it stands - for one plane, -q^2 / (16 pi eps0 d) - so a
    /// charge that has gone from d0 to d1 has gained (q / 2)(phi(d0) - phi(d1)), with phi the
    /// series over the images in both planes. Released a quarter of the gap from a plane and
    /// stopped an eighth from it.
    /// </para>
    /// <para>
    /// <b>What is asserted is the bias of holding the potential between solves, measured.</b>
    /// A potential solved where the packet was and read where it is, is the image of a packet
    /// further from the plane than this one is, so a packet falling toward a plane is pulled
    /// too weakly: the energy gained is short by about 0.65 of the move criterion - 6.8
    /// percent at a tenth, 2.8 at a twentieth, 0.9 at a fiftieth - of which about one percent
    /// either way is this mesh's own error, the charge being four to eight cells from the
    /// plane. Receding, it is pulled too strongly by as much.
    /// </para>
    /// <para>
    /// The number of solves is the criterion's own: closing the clearance twofold a tenth at a
    /// time is ln 2 / 0.1, seven, and a fortieth at a time twenty-eight. None is made in the
    /// middle of a step, which is the reason the potential is renewed between steps.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(0.1, 0.10, 4, 9)]
    [InlineData(0.025, 0.03, 20, 36)]
    public void AChargeFallsToAPlaneAtTheRateItsImageEnergySets(
        double moveFraction, double tolerance, int fewestSolves, int mostSolves)
    {
        const double Weight = 1e4;

        var species = IonSpecies.FromMassToCharge(500.0, 1);
        var geometry = Planes(32, sideGaps: 1.0);

        var inner = new CoulombInteraction(Weight, 1, species.ChargeSi, species.MassSi, 1e-9);
        var image = new ImageChargeField(
            inner, new ImageChargeSolver3D(geometry), species.ChargeSi, species.MassSi, 0.0, moveFraction);

        const double From = 0.25 * Gap;
        const double To = 0.125 * Gap;

        // Stopped an eighth of the gap from the plane it falls to - or half way across, which a
        // charge pushed the wrong way reaches instead of flying on for the whole time allowed.
        TrajectoryStopFunction stop = (in PhaseState state) =>
            Math.Min(state.Position.X - To, (0.5 * Gap) - state.Position.X);

        var flight = PacketIntegrator.Fly(
            [new PhaseState(new Vec3(From, 0.0, 0.0), Vec3.Zero)],
            species, FieldFreeSpace.Instance, image,
            new IntegrationSettings { MaximumFlightTime = 1.0, RelativeTolerance = 1e-8 },
            stop);

        var member = Assert.Single(flight.Members);

        Assert.Equal(TrajectoryOutcome.StopConditionMet, member.Outcome);
        Assert.True(
            Math.Abs(member.FinalState.Position.X - To) < 1e-9, "the charge went away from the nearer plane");

        // (1/2) M v^2 = (Q / 2)(phi(d0) - phi(d1)), with Q = w q and M = w m.
        var strength = K * Weight * species.ChargeSi;
        var expected = species.ChargeSi / species.MassSi
            * strength * (SeriesPotential(From, Gap) - SeriesPotential(To, Gap));

        var gained = member.FinalState.Velocity.LengthSquared;
        var error = (gained - expected) / expected;

        output.WriteLine(
            $"move fraction {moveFraction}: v = {member.FinalState.Velocity.X:F4} m/s against {-Math.Sqrt(expected):F4}, "
            + $"energy {error:P2}; {image.Solves} solves, {image.MidStepSolves} in the middle of a step, "
            + $"{flight.Steps} steps and {flight.RejectedSteps} refused, {member.FlightTimeSeconds * 1e6:F2} us");

        Assert.True(member.FinalState.Velocity.X < 0.0, "the charge did not fall toward the nearer plane");
        Assert.True(Math.Abs(error) < tolerance, $"energy gained is {error:P2} from the image energy given up");

        // Pulled too weakly on the way in, never too strongly: the sign of the bias is what a
        // held potential does, and a potential never renewed would be short by far more.
        Assert.True(error < 0.01, $"{error:P2}: the held potential pulled a closing charge too strongly");

        Assert.InRange(image.Solves, fewestSolves, mostSolves);
        Assert.Equal(0, image.MidStepSolves);
    }

    /// <summary>
    /// A packet beside a plane: the image force on its center of mass is the pull on its whole
    /// charge, and the pairwise sum alone leaves the center of mass where it was.
    /// </summary>
    /// <remarks>
    /// Newton's third law holds for the inner sum and not for the images, which is the
    /// difference this measures. Two charges a tenth of a millimeter apart, a quarter of the
    /// gap from one plane, accelerate as one body toward it at the rate the series gives for a
    /// point charge of both, to well inside the two percent allowed (measured, under a
    /// hundredth of a percent: the pair straddles a node, and the errors of the two cancel).
    /// </remarks>
    [Fact]
    public void APacketsCenterOfMassIsPulledAsOneCharge()
    {
        var geometry = Planes(32, sideGaps: 1.0);
        const double At = 0.25 * Gap;

        Vec3[] pair = [new(At, 5e-5, 0.0), new(At, -5e-5, 0.0)];

        var alone = Push(new CoulombInteraction(2.0, 2, Q, Mass, 1e-9), pair);
        var withImages = Push(Field(geometry, 2.0, 2), pair);

        var sumAlone = alone[0] + alone[1];
        var sumWith = withImages[0] + withImages[1];

        Assert.True(sumAlone.Length < 1e-9 * alone[0].Length, "the pairwise sum moved the center of mass");

        // Each of the two feels the images of both: twice the single charge's image field.
        var expected = 2.0 * K * Q * SeriesField(At, Gap) * (Q / Mass);
        var centre = 0.5 * sumWith.X;

        output.WriteLine($"center of mass: {centre:E5} m/s^2 against {expected:E5}, {(centre - expected) / expected:P2}");

        Assert.True(Math.Abs(centre - expected) < 0.02 * Math.Abs(expected), $"{(centre - expected) / expected:P2}");
    }
}
