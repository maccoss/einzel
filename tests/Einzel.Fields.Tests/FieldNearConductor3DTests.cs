using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Xunit;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// How accurate the interpolated field of a volume solve is as a function of distance from a
/// conductor's surface, against a closed form, and what the continuation that makes it so
/// (<see cref="ConductorExtension3D"/>) has to leave unchanged.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="FieldNearConductorTests"/> is the same measurement for a cross-section. The
/// defect is the same one: beside a conductor the interpolant's stencil reaches nodes inside
/// the metal, which hold the conductor's potential, and a cubic through both sides is fitted
/// through the kink where the potential goes flat. Read from the nodes alone, the field of the
/// geometry here was wrong by 55 to 57 percent a tenth of a cell from the surface and 13 to 16
/// percent one cell out, at 32, 64 and 128 intervals alike.
/// </para>
/// <para>
/// The geometry has a closed form with nothing approximated: a sphere at a potential inside a
/// grounded block with a concentric spherical cavity cut out of it, so between the two
/// surfaces the field is radial and goes as one over the radius squared. Sampled along two
/// thousand directions at set distances from the inner sphere, in cells, so the table reads
/// the same at every mesh.
/// </para>
/// </remarks>
public sealed class FieldNearConductor3DTests(ITestOutputHelper output)
{
    private const double Applied = 1000.0;
    private const double InnerRadius = 0.005;
    private const double CavityRadius = 0.016;
    private const double HalfWidth = 0.02;

    private static readonly double[] DistancesInCells = [0.1, 0.25, 0.5, 0.75, 1.0, 1.5, 2.0, 3.0, 4.0];

    /// <summary>The worst relative error of the field at each distance, over the directions.</summary>
    private double[] WorstFieldError(int intervals)
    {
        var geometry = Spheres(intervals);
        var cell = 2.0 * HalfWidth / intervals;

        var (field, report) = GeometryBuilder3D.Build(geometry);

        Assert.True(report.Converged, $"the solve at {intervals} intervals did not converge");

        // Between concentric spheres at V and 0: E = V / (1/a - 1/b) / r^2, radial.
        var strength = Applied / ((1.0 / InnerRadius) - (1.0 / CavityRadius));
        var random = new Random(7);
        var worst = new double[DistancesInCells.Length];

        for (var n = 0; n < 2000; n++)
        {
            double x, y, z, squared;

            do
            {
                x = (2.0 * random.NextDouble()) - 1.0;
                y = (2.0 * random.NextDouble()) - 1.0;
                z = (2.0 * random.NextDouble()) - 1.0;
                squared = (x * x) + (y * y) + (z * z);
            }
            while (squared > 1.0 || squared < 1e-3);

            var scale = 1.0 / Math.Sqrt(squared);

            x *= scale;
            y *= scale;
            z *= scale;

            for (var d = 0; d < DistancesInCells.Length; d++)
            {
                var radius = InnerRadius + (DistancesInCells[d] * cell);
                var at = new Vec3(radius * x, radius * y, radius * z);
                var measured = field.ElectricFieldAt(in at);
                var exact = strength / (radius * radius);

                var dx = measured.X - (exact * x);
                var dy = measured.Y - (exact * y);
                var dz = measured.Z - (exact * z);

                worst[d] = Math.Max(worst[d], Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) / exact);
            }
        }

        output.WriteLine($"{intervals} intervals, cell {cell * 1e3:F4} mm, {report.Cycles} cycles");

        for (var d = 0; d < DistancesInCells.Length; d++)
        {
            output.WriteLine($"  {DistancesInCells[d],5:F2} cells from the surface: field wrong by up to {worst[d] * 100.0,7:F3} %");
        }

        return worst;
    }

    private static Geometry3D Spheres(int intervals, double tolerance = 1e-11)
    {
        var inner = new CompiledElectrode3D
        {
            Name = "inner",
            Shape = Electrode3DShape.Sphere,
            Radius = InnerRadius,
            Potential = Applied,
        };

        var outer = new CompiledElectrode3D
        {
            Name = "outer",
            Shape = Electrode3DShape.Box,
            MinX = -0.025, MinY = -0.025, MinZ = -0.025,
            MaxX = 0.025, MaxY = 0.025, MaxZ = 0.025,
            Potential = 0.0,
            Holes = [new CompiledElectrode3D { Name = "cavity", Shape = Electrode3DShape.Sphere, Radius = CavityRadius }],
        };

        return new Geometry3D(
            -HalfWidth, -HalfWidth, -HalfWidth, HalfWidth, HalfWidth, HalfWidth,
            2.0 * HalfWidth / intervals, [inner, outer], tolerance);
    }

    /// <summary>
    /// The field beside the sphere converges with the mesh, where read from the nodes alone it
    /// stayed wrong by tens of percent at every mesh.
    /// </summary>
    [Fact]
    public void TheFieldBesideACurvedSurfaceConverges()
    {
        var coarse = WorstFieldError(32);
        var middle = WorstFieldError(64);
        var fine = WorstFieldError(128);

        var tenth = Array.IndexOf(DistancesInCells, 0.1);
        var four = Array.IndexOf(DistancesInCells, 4.0);

        // The control: away from the surface the solve and the interpolant converge, so what
        // is measured near it is the stencil beside the metal and not the solve.
        Assert.True(middle[four] < 0.5 * coarse[four], $"four cells out: {coarse[four]:P3} then {middle[four]:P3}");
        Assert.True(fine[four] < 0.5 * middle[four], $"four cells out: {middle[four]:P3} then {fine[four]:P3}");
        Assert.True(fine[four] < 0.005, $"four cells out at 128 intervals: {fine[four]:P3}");

        // On the finest mesh the field is good to a percent at every distance from the surface.
        for (var d = 0; d < DistancesInCells.Length; d++)
        {
            Assert.True(
                fine[d] < 0.01,
                $"{DistancesInCells[d]} cells from the surface the field is off by {fine[d]:P2} on the finest mesh");
        }

        // A tenth of a cell from the surface it was 55 to 57 percent at all three. The sphere
        // is four, eight and sixteen cells in radius.
        Assert.True(coarse[tenth] < 0.09, $"a tenth of a cell out at 32 intervals: {coarse[tenth]:P2}");
        Assert.True(middle[tenth] < 0.035, $"a tenth of a cell out at 64 intervals: {middle[tenth]:P2}");
        Assert.True(fine[tenth] < 0.012, $"a tenth of a cell out at 128 intervals: {fine[tenth]:P2}");

        // And it converges there: halving the cell twice takes the error down by more than
        // six, where a kink left it where it was.
        Assert.True(
            coarse[tenth] / fine[tenth] > 6.0,
            $"the error beside the surface fell only from {coarse[tenth]:P2} to {fine[tenth]:P2}");
    }

    /// <summary>
    /// Neighboring cells agree on the metal nodes they share, so the interpolant has no step
    /// where they meet.
    /// </summary>
    /// <remarks>
    /// The plane's continuation was first worked out in each cell's own stencil alone, and the
    /// field stepped by up to 5.9 percent of itself at every cell face beside metal: an energy
    /// error at each face an ion crossed. In a volume a node inside the metal has one value,
    /// whichever cell reads it, so there is nothing for two cells to disagree about; this
    /// holds it to that. The bodies with edges, rims and two-sided nodes are in
    /// <see cref="RoundEdgesAndRimsTheFieldIsContinuousAndWithinWhatIsApplied"/>.
    /// </remarks>
    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public void TheFieldIsContinuousAcrossCellFacesBesideTheSurface(int intervals)
    {
        var geometry = Spheres(intervals, 1e-9);
        var (field, _) = GeometryBuilder3D.Build(geometry);
        var grid = field.Grid;
        var h = grid.SpacingX;
        var strength = Applied / ((1.0 / InnerRadius) - (1.0 / CavityRadius));
        var step = 1e-7 * h;

        var worstField = 0.0;
        var worstPotential = 0.0;
        var faces = 0;

        void Across(double x, double y, double z, int axis)
        {
            var r = Math.Sqrt((x * x) + (y * y) + (z * z));

            if (r < InnerRadius + (0.05 * h) || r > InnerRadius + (3.0 * h))
            {
                return;
            }

            var before = new Vec3(x - (axis == 0 ? step : 0.0), y - (axis == 1 ? step : 0.0), z - (axis == 2 ? step : 0.0));
            var after = new Vec3(x + (axis == 0 ? step : 0.0), y + (axis == 1 ? step : 0.0), z + (axis == 2 ? step : 0.0));

            var scale = strength / (r * r);
            var jump = (field.ElectricFieldAt(in after) - field.ElectricFieldAt(in before)).Length / scale;
            var lift = Math.Abs(field.PotentialAt(in after) - field.PotentialAt(in before)) / (scale * h);

            worstField = Math.Max(worstField, jump);
            worstPotential = Math.Max(worstPotential, lift);
            faces++;
        }

        var reach = (int)Math.Ceiling(InnerRadius / h) + 4;
        var middle = (grid.CountX - 1) / 2;

        // Every face between two cells near the sphere, at a point off its middle and off
        // every line of nodes.
        for (var k = middle - reach; k < middle + reach; k++)
        {
            for (var j = middle - reach; j < middle + reach; j++)
            {
                for (var i = middle - reach; i < middle + reach; i++)
                {
                    Across(grid.X(i), grid.Y(j) + (0.37 * h), grid.Z(k) + (0.71 * h), axis: 0);
                    Across(grid.X(i) + (0.71 * h), grid.Y(j), grid.Z(k) + (0.37 * h), axis: 1);
                    Across(grid.X(i) + (0.37 * h), grid.Y(j) + (0.71 * h), grid.Z(k), axis: 2);
                }
            }
        }

        output.WriteLine(
            $"{intervals,4} intervals, {faces} faces: the field jumps by at most {worstField:E2} of itself, "
            + $"the potential by {worstPotential:E2} of a cell's worth");

        Assert.True(faces > 2000, $"only {faces} faces were crossed");

        // Two points 2e-7 of a cell apart: a continuous field differs between them by its own
        // slope over that distance, and the potential by 2e-7 of a cell's worth.
        Assert.True(worstField < 1e-5, $"the field steps by {worstField:E2} of itself across a cell face");
        Assert.True(worstPotential < 1e-6, $"the potential steps by {worstPotential:E2} of a cell's worth across a cell face");
    }

    /// <summary>
    /// Three parallel plates, the middle one thin and held at a potential, the outer two
    /// grounded at different distances: the exact field is uniform in each gap and different
    /// in the two, right up to each face.
    /// </summary>
    /// <param name="startCells">Where the middle plate's near face is, in cells.</param>
    /// <param name="thickCells">How thick it is, in cells.</param>
    /// <param name="nearest">The nearest to a face the field is asked for, in cells.</param>
    /// <param name="farCells">Where the far grounded plate's face is, in cells.</param>
    /// <remarks>
    /// <para>
    /// The sharp check, since a ramp is reproduced exactly by the solve and by any polynomial
    /// continuation of it: the field beside either face of the thin plate has to be the gap's
    /// own. A node inside the plate has a different continuation for each face, so it is a
    /// node with two sides, and a cell reads it from its own.
    /// </para>
    /// <para>
    /// The second plate is three tenths of a cell thick and lies between two planes of nodes,
    /// so it holds no node at all: the nodes with two sides are then the free ones across it,
    /// which a cell on this side must not read as they are. The cell the plate itself passes
    /// through has corners on both sides and is read from the nodes as solved - wrong, and
    /// said - so that plate is asked from the next cell on.
    /// </para>
    /// <para>
    /// The rest have a face exactly on a plane of nodes, which is where a plate written in
    /// round numbers on a round mesh puts it. No link is cut there - the arm ends on the
    /// surface - so the surface is the node itself, and the line is carried on from it. Read
    /// without that, the field a fiftieth of a cell from such a face was 46 percent out:
    /// -41,097 V/m against -76,190. Two cells thick, both faces on planes, the one node
    /// between them has two sides; one cell thick, both its layers of nodes are on a surface
    /// from one side and inside the metal from the other; half a cell thick from a plane, its
    /// one layer is on the surface for the near gap and behind a cut link for the far one.
    /// </para>
    /// <para>
    /// In the last two the far plate's face is on a plane of nodes as well, so the mesh cuts
    /// no link anywhere - which a first version took to mean there was no surface to continue
    /// from, and built nothing.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(20.96, 1.3, 0.02, 50.72)]
    [InlineData(20.3, 0.3, 0.75, 50.72)]
    [InlineData(21.0, 2.0, 0.02, 50.72)]
    [InlineData(21.0, 1.0, 0.02, 50.72)]
    [InlineData(21.0, 0.5, 0.02, 50.72)]
    [InlineData(20.5, 0.5, 0.02, 50.72)]
    [InlineData(21.0, 2.0, 0.02, 51.0)]
    [InlineData(21.0, 6.0, 0.02, 51.0)]
    [InlineData(21.0, 1.0, 0.02, 64.0)]
    public void TheFieldOnEachSideOfAThinPlateIsThatSidesOwn(
        double startCells, double thickCells, double nearest, double farCells)
    {
        const double Cell = 0.000625;

        var far = farCells * Cell;

        var left = startCells * Cell;
        var right = left + (thickCells * Cell);

        CompiledElectrode3D Plate(string name, double from, double to, double potential) => new()
        {
            Name = name,
            Shape = Electrode3DShape.Box,
            MinX = from, MaxX = to,
            MinY = -0.001, MaxY = 0.006,
            MinZ = -0.001, MaxZ = 0.006,
            Potential = potential,
        };

        var geometry = new Geometry3D(
            0.0, 0.0, 0.0, 0.04, 0.005, 0.005, Cell,
            [Plate("near", -0.001, 0.0, 0.0), Plate("plate", left, right, Applied), Plate("far", far, 0.045, 0.0)],
            1e-13)
        {
            Faces =
            [
                EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
                EdgeCondition.Neumann, EdgeCondition.Neumann,
                EdgeCondition.Neumann, EdgeCondition.Neumann,
            ],
        };

        var (field, report) = GeometryBuilder3D.Build(geometry);
        var h = field.Grid.SpacingX;

        Assert.True(report.Converged, "the three plates did not converge");
        Assert.NotNull(field.Continuation);

        // Six cells thick, no node is reached from both faces.
        Assert.Equal(thickCells < 4.0, field.Continuation.TwoSided > 0);

        // E = -dV/dx: the potential rises to the plate on its near side and falls from it on the far one.
        var nearSide = -Applied / left;
        var farSide = Applied / (far - right);

        output.WriteLine($"cell {h * 1e3:F4} mm; exact field {nearSide:F1} V/m before the plate, {farSide:F1} V/m after");

        foreach (var cells in new[] { nearest, nearest + 0.3, nearest + 0.9, 1.5 + nearest, 2.5 + nearest })
        {
            var before = field.ElectricFieldAt(new Vec3(left - (cells * h), 0.0023, 0.0027));
            var after = field.ElectricFieldAt(new Vec3(right + (cells * h), 0.0023, 0.0027));

            output.WriteLine($"{cells,5:F2} cells from the plate: {before.X:F3} and {after.X:F3} V/m");

            Assert.Equal(nearSide, before.X, Math.Abs(nearSide) * 1e-6);
            Assert.Equal(farSide, after.X, Math.Abs(farSide) * 1e-6);
            Assert.True(Math.Abs(before.Y) + Math.Abs(before.Z) < Math.Abs(nearSide) * 1e-6, "a field across the gap before the plate");
            Assert.True(Math.Abs(after.Y) + Math.Abs(after.Z) < Math.Abs(farSide) * 1e-6, "a field across the gap after the plate");
        }
    }

    /// <summary>
    /// Away from every conductor nothing is continued, and the field is the nodes' own to the bit.
    /// </summary>
    [Fact]
    public void ClearOfEveryConductorTheFieldIsUnchangedToTheBit()
    {
        var geometry = Spheres(64, 1e-9);
        var solve = GeometryBuilder3D.SolveChannels(geometry)[0];

        Assert.NotNull(solve.Continuation);

        var grid = solve.Potential.Grid;
        var h = grid.SpacingX;
        var plain = new TricubicInterpolant(solve.Potential);
        var continued = new TricubicInterpolant(solve.Potential, solve.Continuation);

        output.WriteLine(
            $"{solve.Continuation.Cells} of {(long)(grid.CountX - 1) * (grid.CountY - 1) * (grid.CountZ - 1)} cells are beside metal; "
            + $"the continuation keeps {solve.Continuation.Bytes / (double)grid.NodeCount:F2} bytes a node");

        var random = new Random(11);
        var compared = 0;
        var differed = 0;

        for (var n = 0; n < 60000; n++)
        {
            var x = ((2.0 * random.NextDouble()) - 1.0) * HalfWidth;
            var y = ((2.0 * random.NextDouble()) - 1.0) * HalfWidth;
            var z = ((2.0 * random.NextDouble()) - 1.0) * HalfWidth;
            var r = Math.Sqrt((x * x) + (y * y) + (z * z));

            plain.Gradient(x, y, z, out var px, out var py, out var pz);
            continued.Gradient(x, y, z, out var cx, out var cy, out var cz);

            // Three and a half cells from both surfaces, on a diagonal as along an axis: a
            // stencil reaches two nodes past its cell.
            if (r < InnerRadius + (3.5 * Math.Sqrt(3.0) * h) || r > CavityRadius - (3.5 * Math.Sqrt(3.0) * h))
            {
                differed += px != cx || py != cy || pz != cz ? 1 : 0;
                continue;
            }

            Assert.Equal(plain.Value(x, y, z), continued.Value(x, y, z));
            Assert.Equal(px, cx);
            Assert.Equal(py, cy);
            Assert.Equal(pz, cz);
            compared++;
        }

        output.WriteLine($"{compared} points clear of both surfaces read the same to the bit; {differed} beside them read differently");

        Assert.True(compared > 3000, $"only {compared} points were compared");
        Assert.True(differed > 500, $"only {differed} points beside a surface read differently, so the continuation was not in use");
    }

    /// <summary>One conductor at the applied potential in a grounded box, off every plane of nodes.</summary>
    private static (Geometry3D Geometry, CompiledElectrode3D Body) Alone(
        string kind, double cell = 0.000625, double wide = 0.0041)
    {
        const double Half = 0.01;

        // A cube, a plate under three cells thick, one under a cell thick, and a rod on end,
        // all off the planes of nodes; and a cube with every face on one.
        CompiledElectrode3D Slab(double halfThick) => new()
        {
            Name = kind,
            Shape = Electrode3DShape.Box,
            MinX = -wide + 0.0001, MaxX = wide + 0.0001,
            MinY = -wide - 0.0002, MaxY = wide - 0.0002,
            MinZ = -halfThick + 0.00013, MaxZ = halfThick + 0.00013,
            Potential = Applied,
        };

        var body = kind switch
        {
            "cube on node planes" => new CompiledElectrode3D
            {
                Name = kind,
                Shape = Electrode3DShape.Box,
                MinX = -8 * cell, MaxX = 8 * cell,
                MinY = -8 * cell, MaxY = 8 * cell,
                MinZ = -8 * cell, MaxZ = 8 * cell,
                Potential = Applied,
            },
            "cube" => Slab(0.0053),
            "thick plate" => Slab(0.00085),
            "thin plate" => Slab(0.00021),
            _ => new CompiledElectrode3D
            {
                Name = kind,
                Shape = Electrode3DShape.Cylinder,
                Axis = CylinderAxis.Z,
                Radius = 0.00213,
                Lower = -0.0047, Upper = 0.0044,
                CentreX = 0.0003, CentreY = -0.0002,
                Potential = Applied,
            },
        };

        return (new Geometry3D(-Half, -Half, -Half, Half, Half, Half, cell, [body], 1e-10), body);
    }

    /// <summary>
    /// Round edges, corners and rims the interpolant has no step either, and does not stand
    /// above the potential the conductor holds.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The cases a sphere does not have. A plate under a cell thick is the hard one: beside
    /// it a cell reads the far side's nodes as the near side carried on, and at its rim the two
    /// sides are one space. Worked out cell by cell, a cell under the plate and the cell at
    /// its rim disagreed about a node they share, and the potential stepped by 0.195 of the
    /// field times a cell across the face between them - energy an ion crossing there gains
    /// or loses for nothing. A node's value now belongs to the node.
    /// </para>
    /// <para>
    /// The potential outside a conductor is nowhere above what it holds. A cubic is, a
    /// little: where two lines carried into a corner of the metal disagree, their mean
    /// belongs to neither face, and with such nodes left at the mean the interpolant stood
    /// 1.9 percent above the rod's potential beside the rim of its end.
    /// </para>
    /// <para>
    /// This samples three lines a cell and no nearer the surface than a twentieth of a cell,
    /// and its half a percent is a bound on those lines. A denser scan reads four percent
    /// beside a cube's edges: <c>VolumeOvershootTests</c> holds that measurement.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("cube")]
    [InlineData("cube on node planes")]
    [InlineData("thick plate")]
    [InlineData("thin plate")]
    [InlineData("rod")]
    public void RoundEdgesAndRimsTheFieldIsContinuousAndWithinWhatIsApplied(string kind)
    {
        var (geometry, body) = Alone(kind);
        var (field, report) = GeometryBuilder3D.Build(geometry);

        Assert.True(report.Converged, $"the {kind} did not converge");
        Assert.NotNull(field.Continuation);

        var grid = field.Grid;
        var h = grid.SpacingX;
        var step = 1e-7 * h;

        var worstField = 0.0;
        var worstPotential = 0.0;
        var highest = double.NegativeInfinity;
        var faces = 0;

        void Across(double x, double y, double z, int axis)
        {
            var distance = body.SignedDistance(x, y, z);

            if (distance < 0.05 * h || distance > 3.0 * h)
            {
                return;
            }

            var before = new Vec3(x - (axis == 0 ? step : 0.0), y - (axis == 1 ? step : 0.0), z - (axis == 2 ? step : 0.0));
            var after = new Vec3(x + (axis == 0 ? step : 0.0), y + (axis == 1 ? step : 0.0), z + (axis == 2 ? step : 0.0));

            var here = field.ElectricFieldAt(in after);

            // Against the field there, or the applied potential over the gap to the box
            // where the field is weaker than that.
            var scale = Math.Max(here.Length, Applied / 0.008);

            worstField = Math.Max(worstField, (here - field.ElectricFieldAt(in before)).Length / scale);
            worstPotential = Math.Max(
                worstPotential, Math.Abs(field.PotentialAt(in after) - field.PotentialAt(in before)) / (scale * h));
            highest = Math.Max(highest, field.PotentialAt(new Vec3(x, y, z)));
            faces++;
        }

        for (var k = 2; k < grid.CountZ - 2; k++)
        {
            for (var j = 2; j < grid.CountY - 2; j++)
            {
                for (var i = 2; i < grid.CountX - 2; i++)
                {
                    Across(grid.X(i), grid.Y(j) + (0.37 * h), grid.Z(k) + (0.71 * h), axis: 0);
                    Across(grid.X(i) + (0.71 * h), grid.Y(j), grid.Z(k) + (0.37 * h), axis: 1);
                    Across(grid.X(i) + (0.37 * h), grid.Y(j) + (0.71 * h), grid.Z(k), axis: 2);
                }
            }
        }

        var continuation = field.Continuation;

        output.WriteLine(
            $"{kind}: {faces} faces within three cells; the field jumps by at most {worstField:E2} of itself, "
            + $"the potential by {worstPotential:E2} of a cell's worth; highest {highest:F2} V of {Applied:F0}; "
            + $"{continuation.Nodes} nodes given a value, {continuation.TwoSided} with two sides, "
            + $"{continuation.SidedCells} of {continuation.Cells} cells take their own side");

        Assert.True(faces > 2000, $"only {faces} faces were crossed");
        Assert.True(worstField < 1e-5, $"the field steps by {worstField:E2} of itself across a cell face beside the {kind}");
        Assert.True(worstPotential < 1e-6, $"the potential steps by {worstPotential:E2} of a cell's worth across a cell face beside the {kind}");
        Assert.True(highest < Applied * 1.005, $"the interpolant reads {highest:F2} V beside a {kind} held at {Applied:F0}");

        // The thin plate is the case with two sides, and the cube the case with none.
        Assert.Equal(kind == "thin plate" || kind == "thick plate", continuation.TwoSided > 0);
    }

    /// <summary>
    /// A cell that holds a node with two sides has its stencil worked out when it is first
    /// asked for and kept by the thread that asked: the answer is the same the first time and
    /// the second, on one thread and on many, and after the thread has kept more cells than it
    /// has room for.
    /// </summary>
    [Fact]
    public void TheAnswerDoesNotDependOnWhatAThreadHasKept()
    {
        // A thread keeps 4096 cells. At half the cell of the other tests and nearly twice as
        // wide the plate, still under two cells thick, has more beside it than that.
        var (geometry, body) = Alone("thin plate", cell: 0.0003125, wide: 0.0077);
        var (field, _) = GeometryBuilder3D.Build(geometry);
        var h = field.Grid.SpacingX;

        Assert.True(
            field.Continuation!.SidedCells > 4096,
            $"only {field.Continuation.SidedCells} cells take their own side, which a thread keeps all of");

        // Points within two cells of the plate, on both sides and round its rim: more cells
        // than a thread keeps.
        var random = new Random(5);
        var points = new List<Vec3>();

        while (points.Count < 60000)
        {
            var at = new Vec3(
                ((2.0 * random.NextDouble()) - 1.0) * 0.009,
                ((2.0 * random.NextDouble()) - 1.0) * 0.009,
                ((2.0 * random.NextDouble()) - 1.0) * 0.002);

            var distance = body.SignedDistance(at.X, at.Y, at.Z);

            if (distance > 0.01 * h && distance < 2.0 * h)
            {
                points.Add(at);
            }
        }

        Vec3[] Read(bool backwards)
        {
            var read = new Vec3[points.Count];

            for (var n = 0; n < read.Length; n++)
            {
                var at = backwards ? read.Length - 1 - n : n;
                var point = points[at];

                read[at] = field.ElectricFieldAt(in point);
            }

            return read;
        }

        var first = Read(backwards: false);
        var again = Read(backwards: true);

        Assert.Equal(first, again);

        // On threads that have kept nothing, in the other order, all at once.
        var others = new Vec3[8][];
        var threads = Enumerable.Range(0, others.Length)
            .Select(index => new Thread(() => others[index] = Read(backwards: index % 2 == 0)))
            .ToArray();

        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        foreach (var other in others)
        {
            Assert.Equal(first, other);
        }
    }

    /// <summary>
    /// Reading the field beside a conductor allocates nothing once a thread has what it
    /// keeps, beside a solid body and beside a thin plate, whose cells are worked out as they
    /// are asked for (CMP-1).
    /// </summary>
    [Theory]
    [InlineData("rod")]
    [InlineData("thin plate")]
    public void ReadingBesideAConductorAllocatesNothing(string kind)
    {
        var (geometry, body) = Alone(kind);
        var (field, _) = GeometryBuilder3D.Build(geometry);
        var h = field.Grid.SpacingX;

        var random = new Random(3);
        var points = new List<Vec3>();

        // More points than a thread keeps cells for, so that cells are worked out afresh.
        while (points.Count < 8000)
        {
            var at = new Vec3(
                ((2.0 * random.NextDouble()) - 1.0) * 0.006,
                ((2.0 * random.NextDouble()) - 1.0) * 0.006,
                ((2.0 * random.NextDouble()) - 1.0) * 0.006);

            var distance = body.SignedDistance(at.X, at.Y, at.Z);

            if (distance > 0.01 * h && distance < 1.5 * h)
            {
                points.Add(at);
            }
        }

        long Window()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            foreach (var point in points)
            {
                var at = point;

                field.ElectricFieldAt(in at);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        // The first window makes what the thread keeps; the floor of the rest is the
        // property, since the runtime charges one-off work to whichever window it lands in.
        Window();

        var least = long.MaxValue;

        for (var window = 0; window < 5; window++)
        {
            least = Math.Min(least, Window());
        }

        // The list's enumerator is a struct; nothing else is made.
        Assert.True(least == 0, $"eight thousand reads beside the {kind} allocated {least} bytes");
    }

    /// <summary>
    /// A driven volume's field is continued too: each basis pattern carries its own
    /// continuation, so the driven field at its peak is the static field of the same volts.
    /// </summary>
    /// <remarks>
    /// The driven and the staged builds go through another route than the static one, and a
    /// route that left the continuation behind would fly an RF trap's ions through the old
    /// field while the static test above passed. Read from the nodes alone the two fields
    /// here would still agree with each other, so the driven one is also held to the exact
    /// field.
    /// </remarks>
    [Fact]
    public void ADrivenVolumeIsContinuedAsAStaticOneIs()
    {
        var statik = Spheres(32);

        var driven = statik with
        {
            Electrodes = [statik.Electrodes[0] with { Potential = 0.0, Taps = [new CompiledTap(0, Applied, 0.0)] }, statik.Electrodes[1]],
            Drives = [new CompiledDrive(1.0e6, DriveWaveform.Sinusoid, 0.5)],
        };

        var still = GeometryBuilder3D.Build(statik).Field;
        var moving = (ITimeVaryingField)GeometryBuilder3D.BuildField(driven).Field;

        var h = 2.0 * HalfWidth / 32;
        var radius = InnerRadius + (0.1 * h);
        var exact = Applied / ((1.0 / InnerRadius) - (1.0 / CavityRadius)) / (radius * radius);

        var apart = 0.0;
        var wrong = 0.0;

        var random = new Random(11);

        for (var n = 0; n < 400; n++)
        {
            Vec3 direction;

            do
            {
                direction = new Vec3(
                    (2.0 * random.NextDouble()) - 1.0, (2.0 * random.NextDouble()) - 1.0, (2.0 * random.NextDouble()) - 1.0);
            }
            while (direction.Length > 1.0 || direction.Length < 0.03);

            direction = direction * (1.0 / direction.Length);

            var at = direction * radius;
            var peak = moving.ElectricFieldAt(in at, 0.0);

            apart = Math.Max(apart, (peak - still.ElectricFieldAt(in at)).Length / exact);
            wrong = Math.Max(wrong, (peak - (direction * exact)).Length / exact);
        }

        output.WriteLine($"a tenth of a cell from the sphere the driven field at its peak is {apart:E2} from the static one and {100.0 * wrong:F2} % from exact");

        Assert.True(apart < 1e-6, $"the driven field is {apart:E2} of itself from the static one");
        Assert.True(wrong < 0.09, $"the driven field is {100.0 * wrong:F1} % from exact a tenth of a cell from the surface");
    }

    /// <summary>
    /// An ideal grid is flown through with no step in the potential at either face: inside it
    /// the potential is the grid's own and there is no field, and outside it the field is the
    /// gap's own right up to the face.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A grid between two gaps of different field, so the fields on its two faces differ, read
    /// along a line through it in sixty-fourths of a cell. A step at a face is energy an ion
    /// crossing it gains or loses with no force behind it, and the two faces' steps do not
    /// cancel when their fields differ. Read from the nodes as solved, the inside of a grid
    /// whose face lay half way between two planes of nodes stood 0.1875 of the gap's field
    /// times a cell from the potential just outside it: 9.1 V on a 1000 V grid here.
    /// </para>
    /// <para>
    /// The placements: faces at three tenths and six tenths of a cell, at a half, on planes of
    /// nodes, a grid one cell thick on planes, one barely over a cell thick with a single
    /// layer of nodes in it, and one three tenths of a cell thick between two planes. The
    /// last holds no node and passes through its cells, which are read from the nodes as
    /// solved on both sides of both faces: not the grid's potential, and no step.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(20.3, 2.3)]
    [InlineData(20.5, 2.0)]
    [InlineData(20.0, 2.0)]
    [InlineData(21.0, 1.0)]
    [InlineData(20.7, 1.1)]
    [InlineData(20.3, 0.3)]
    public void ThroughAnIdealGridThePotentialHasNoStep(double startCells, double thickCells)
    {
        const double Cell = 0.000625;
        const double Far = 0.0317;

        var left = startCells * Cell;
        var right = left + (thickCells * Cell);

        CompiledElectrode3D Plate(string name, double from, double to, double potential, bool transparent = false) => new()
        {
            Name = name,
            Shape = Electrode3DShape.Box,
            MinX = from, MaxX = to,
            MinY = -0.001, MaxY = 0.006,
            MinZ = -0.001, MaxZ = 0.006,
            Potential = potential,
            Transparent = transparent,
        };

        var geometry = new Geometry3D(
            0.0, 0.0, 0.0, 0.04, 0.005, 0.005, Cell,
            [Plate("near", -0.001, 0.0, 0.0), Plate("grid", left, right, Applied, transparent: true), Plate("far", Far, 0.045, 0.0)],
            1e-13)
        {
            Faces =
            [
                EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
                EdgeCondition.Neumann, EdgeCondition.Neumann,
                EdgeCondition.Neumann, EdgeCondition.Neumann,
            ],
        };

        var (field, _) = GeometryBuilder3D.Build(geometry);

        double Potential(double x) => field.PotentialAt(new Vec3(x, 0.0023, 0.0027));

        var before = Applied / left;
        var after = Applied / (Far - right);
        var steepest = Math.Max(before, after);

        // No two neighboring readings further apart than the steeper gap's field allows.
        const double Stride = Cell / 64.0;

        var worst = 0.0;
        var last = Potential(left - (2.0 * Cell));

        for (var x = left - (2.0 * Cell) + Stride; x <= right + (2.0 * Cell); x += Stride)
        {
            var here = Potential(x);

            worst = Math.Max(worst, Math.Abs(here - last));
            last = here;
        }

        // And across each face itself, a nanometer either side.
        var nearStep = Potential(left + 1e-9) - Potential(left - 1e-9);
        var farStep = Potential(right - 1e-9) - Potential(right + 1e-9);

        output.WriteLine(
            $"a grid from {startCells} to {startCells + thickCells} cells: the potential steps by {nearStep:E2} V at its near face and {farStep:E2} V at its far one, "
            + $"where the gaps' fields times a cell are {before * Cell:F1} and {after * Cell:F1} V; no two readings a sixty-fourth of a cell apart differ by more than {worst:F4} V");

        Assert.True(worst < 1.5 * steepest * Stride, $"two readings a sixty-fourth of a cell apart differ by {worst:F4} V, where the field allows {steepest * Stride:F4}");
        Assert.True(Math.Abs(nearStep) < 1e-5 * before * Cell, $"the potential steps by {nearStep:F4} V at the near face");
        Assert.True(Math.Abs(farStep) < 1e-5 * after * Cell, $"the potential steps by {farStep:F4} V at the far face");

        if (thickCells < 1.0)
        {
            return;
        }

        // Outside it, a fiftieth of a cell from each face, the gap's own field.
        Assert.Equal(-before, field.ElectricFieldAt(new Vec3(left - (0.02 * Cell), 0.0023, 0.0027)).X, before * 1e-6);
        Assert.Equal(after, field.ElectricFieldAt(new Vec3(right + (0.02 * Cell), 0.0023, 0.0027)).X, after * 1e-6);

        // Inside it, the potential it holds and no field: not the gap's ramp carried on, and
        // not a cubic through the kink at the face.
        foreach (var depth in new[] { 0.02, 0.25, 0.5, 0.75, 0.98 })
        {
            var inside = new Vec3(left + (depth * thickCells * Cell), 0.0023, 0.0027);

            Assert.Equal(Applied, field.PotentialAt(in inside), 1e-6);
            Assert.True(field.ElectricFieldAt(in inside).Length < 1e-6 * steepest, $"a field of {field.ElectricFieldAt(in inside).Length:E2} V/m inside the grid");
        }
    }

    /// <summary>
    /// Where an ideal grid is thinner than a cell and passes between two planes of nodes, its
    /// cells are read from the nodes as solved on both sides of its faces: not the grid's
    /// potential, and no step. And where the field beside a grid is not uniform there is no
    /// step at its faces either.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One grid, 2.3 cells thick over the lower half of the gap and cut back to three tenths
    /// of a cell over the upper half, so that it holds nodes - and so has a potential to be
    /// read as - while its thin half passes through its cells. A cell a conductor passes
    /// through has free corners on both sides and no one side to be continued from; what it
    /// reads beside the grid is wrong, and said, and has to be the same inside the grid as
    /// outside it. Read as the grid's own potential there, the inside would stand some ten
    /// volts from the potential just outside.
    /// </para>
    /// <para>
    /// The thick half is beside the corner where the grid is cut back, so the field at its
    /// far face is not uniform and the interpolant does not read the grid's potential there
    /// exactly: 0.19 V from it, three cells from the corner. Read as the grid's own potential
    /// from the face inward, that was a step of 0.19 V; the inside is joined to what is read
    /// outside over the first quarter of a cell, and there is none.
    /// </para>
    /// </remarks>
    [Fact]
    public void WhereAGridPassesThroughItsCellsThereIsNoStepEither()
    {
        const double Cell = 0.000625;
        const double Far = 0.0317;
        const double Left = 20.3 * Cell;
        const double Thin = 20.6 * Cell;
        const double Right = 22.6 * Cell;

        CompiledElectrode3D Plate(string name, double from, double to, double potential) => new()
        {
            Name = name,
            Shape = Electrode3DShape.Box,
            MinX = from, MaxX = to,
            MinY = -0.001, MaxY = 0.006,
            MinZ = -0.001, MaxZ = 0.006,
            Potential = potential,
        };

        var grid = Plate("grid", Left, Right, Applied) with
        {
            Transparent = true,
            Holes =
            [
                new CompiledElectrode3D
                {
                    Name = "cut back",
                    Shape = Electrode3DShape.Box,
                    MinX = Thin, MaxX = 23.0 * Cell,
                    MinY = 0.0026, MaxY = 0.007,
                    MinZ = -0.002, MaxZ = 0.007,
                },
            ],
        };

        var geometry = new Geometry3D(
            0.0, 0.0, 0.0, 0.04, 0.005, 0.005, Cell,
            [Plate("near", -0.001, 0.0, 0.0), grid, Plate("far", Far, 0.045, 0.0)],
            1e-13)
        {
            Faces =
            [
                EdgeCondition.Dirichlet, EdgeCondition.Dirichlet,
                EdgeCondition.Neumann, EdgeCondition.Neumann,
                EdgeCondition.Neumann, EdgeCondition.Neumann,
            ],
        };

        var (field, _) = GeometryBuilder3D.Build(geometry);

        // The gap's field across the two nanometers between the readings, and no more: a
        // hundred-thousandth of that field times a cell.
        var allowed = 1e-5 * Applied / Left * Cell;

        double Step(double face, double y) =>
            field.PotentialAt(new Vec3(face + 1e-9, y, 0.0027)) - field.PotentialAt(new Vec3(face - 1e-9, y, 0.0027));

        // The thick half, well below where it is cut back: the grid's own potential inside.
        const double Thick = 0.0009;

        Assert.True(Math.Abs(Step(Left, Thick)) < allowed, $"a step of {Step(Left, Thick):F4} V into the thick half");
        Assert.True(Math.Abs(Step(Right, Thick)) < allowed, $"a step of {Step(Right, Thick):F4} V out of the thick half");
        Assert.Equal(Applied, field.PotentialAt(new Vec3(0.5 * (Left + Right), Thick, 0.0027)), 1e-9);

        // In the quarter of a cell where the inside is joined to the outside, the field is
        // the slope of the potential read there: what an ion is pushed by is what it is
        // charged for. A tenth of a cell inside the far face, where the potential outside is
        // not quite the grid's and there is something to join.
        var joined = new Vec3(Right - (0.1 * Cell), Thick, 0.0027);
        var across = 1e-4 * Cell;

        var slope = (field.PotentialAt(new Vec3(joined.X + across, Thick, 0.0027)) - field.PotentialAt(new Vec3(joined.X - across, Thick, 0.0027))) / (2.0 * across);
        var pushed = field.ElectricFieldAt(in joined).X;

        output.WriteLine($"a tenth of a cell inside the thick half's far face the field is {pushed:F1} V/m and the potential's slope {slope:F1} V/m");

        Assert.True(Math.Abs(slope) > 50.0, $"nothing to join: the potential's slope there is {slope:F2} V/m");
        Assert.Equal(-slope, pushed, Math.Abs(slope) * 1e-3);

        // The thin half, well above it: the nodes as solved, on both sides of both faces.
        const double Above = 0.0042;

        var within = field.PotentialAt(new Vec3(0.5 * (Left + Thin), Above, 0.0027));

        output.WriteLine(
            $"through the thin half the potential steps by {Step(Left, Above):E2} V going in and {Step(Thin, Above):E2} V coming out, "
            + $"and reads {within:F3} V inside a grid at {Applied:F0}");

        Assert.True(Math.Abs(Step(Left, Above)) < allowed, $"a step of {Step(Left, Above):F4} V into the thin half");
        Assert.True(Math.Abs(Step(Thin, Above)) < allowed, $"a step of {Step(Thin, Above):F4} V out of the thin half");
        Assert.True(Math.Abs(within - Applied) > 1.0, $"the thin half reads {within:F4} V, the grid's own potential, where its cells are read as solved");
    }
}
