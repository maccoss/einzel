using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// Every shipped solved element, asked where a conductor's face lies on a plane of its mesh's
/// nodes, and whether the face slack changed the mask it is solved on.
/// </summary>
/// <remarks>
/// <para>
/// <b>Three things are counted, and each is pinned.</b> The population: which elements have
/// stencil arms lying in the plane of a face and ending at its edge, and how many - the arms
/// whose treatment was decided by the last bit of a comparison before
/// <c>GeometryBuilder.FaceSlack</c>. What the slack moved: which of those elements has a mask
/// that differs from the one the exact comparison built, since those are the ones whose
/// numbers changed. And what is left: which elements have a face within the cut links' floor
/// of a plane of nodes without lying on it, where the engine now warns.
/// </para>
/// <para>
/// <b>The fourth is the claim that makes the slack safe</b>: an element with no such arm has
/// the mask it always had, bit for bit - every fixed flag, fixed value, cut fraction and cut
/// potential, with each electrode labeled by its position so that a swapped winner shows.
/// That is asserted for every element here, not for a sample.
/// </para>
/// <para>
/// <b>The control is what makes a count mean anything.</b> The einzel lens with its bore
/// planted on a row of nodes has to be found; the same bore a millionth of a cell into the
/// metal's side of the row has to be clean, and a millionth the other way has to raise the
/// warning.
/// </para>
/// </remarks>
public sealed class FaceOnNodePlaneSurveyTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>
    /// Every shipped solved element with arms in the plane of a free conductor face on an
    /// interior plane of nodes, and how many arms - as measured.
    /// </summary>
    private static readonly Dictionary<string, int> OnAnInteriorNodePlane = new(StringComparer.Ordinal)
    {
        // Sixteen of forty-four, the same sixteen GitHub issue 59 counted face by face.
        ["template ion-funnel, field 0"] = 6,
        ["template pnnl-ion-funnel, field 0"] = 3,
        ["template rectilinear-trap, field 0"] = 4,
        ["template travelling-wave-guide, field 0"] = 3,
        ["example einzel-lens, field 0"] = 6,
        ["example ion-funnel-no-rf, field 0"] = 6,
        ["example ion-funnel-rf, field 0"] = 6,
        ["example parallel-plate-gap-3d, field 0"] = 688,
        ["example paul-trap-ejected, field 0"] = 2,
        ["example paul-trap-held, field 0"] = 2,
        ["example rectilinear-trap-extraction, field 0"] = 4,
        ["example sequenced-extraction, field 0"] = 8,
        ["example slit-transmission, field 0"] = 2,
        ["example travelling-wave-ballistic, field 0"] = 3,
        ["example travelling-wave-capture, field 0"] = 3,
        ["example travelling-wave-guide, field 0"] = 3,
    };

    /// <summary>
    /// The elements whose mask the face slack changed, and in how many places - fixed flags,
    /// which electrode holds a fixed node, cut fractions and cut potentials, counted together.
    /// </summary>
    /// <remarks>
    /// Three kinds, told apart by solving each both ways (the numbers are in
    /// <c>docs/numerics.md</c>, "A face on a plane of nodes"). <b>Two that move a field</b>: the
    /// rectilinear trap, one of whose two side plates had its arms uncut where the other's
    /// were cut, and the PNNL funnel, one of whose ring faces was a rounding clear of its
    /// column of nodes. <b>Nodes on a face of the domain</b>, where a conductor's end and the
    /// last plane of nodes agree to a rounding: both Astral models' foil mesh at its upper z
    /// face, and the Paul trap's ring at the outer wall. <b>Which half of one rod holds a seam
    /// node</b>, in the linear ion traps, where both halves hold the same thing.
    /// </remarks>
    private static readonly Dictionary<string, int> MovedByTheSlack = new(StringComparer.Ordinal)
    {
        ["template astral-3d, field 2"] = 1860,
        ["template compact-astral-3d, field 2"] = 1860,
        ["template linear-ion-trap, field 0"] = 60,
        ["template linear-ion-trap-3d, field 0"] = 4178,
        // The two detector solves: each dynode ring and shield is two halves meeting on z = 0, a
        // seam between conductors at one potential.
        ["template linear-ion-trap-3d, field 1"] = 134,
        ["template linear-ion-trap-3d, field 2"] = 135,
        ["template paul-trap, field 0"] = 12,
        ["template pnnl-ion-funnel, field 0"] = 200,
        ["template rectilinear-trap, field 0"] = 2,
        ["example linear-ion-trap-ejected, field 0"] = 85,
        ["example linear-ion-trap-held, field 0"] = 85,
        ["example rectilinear-trap-extraction, field 0"] = 2,
    };

    /// <summary>
    /// The elements with a face within the cut links' floor of a plane of nodes on its open
    /// side, which carry <c>mesh.face-beside-node-plane</c>, and how many arms pass its edge.
    /// </summary>
    /// <remarks>
    /// Both are ring stacks on a pitch that is not a multiple of the cell, where one plate's
    /// face comes within a thousandth of a cell of a column by arithmetic and not by design.
    /// Not moved here: clearing them moves geometry, and their numbers with it.
    /// </remarks>
    private static readonly Dictionary<string, int> BesideANodePlane = new(StringComparer.Ordinal)
    {
        ["template tims-front-end, field 0"] = 1,
        ["template tims-tandem, field 0"] = 2,
    };

    private readonly string _assets = Path.Combine(
        Path.GetTempPath(), "einzel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_assets))
        {
            Directory.Delete(_assets, recursive: true);
        }
    }

    /// <summary>The survey: the population, what moved, what still warns, and what did not move.</summary>
    [Fact]
    public void TheShippedFacesOnNodePlanesAreTheOnesMeasured()
    {
        var rows = Survey();

        foreach (var row in rows.Where(r => r.Found.Arms + r.Found.SeamArms + r.Found.EdgeArms > 0 || r.Moved > 0 || r.Beside is not null))
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{row.Label}: {row.Found.Arms} arms in {row.Found.Faces.Count} free faces, {row.Found.SeamArms} in seams, "
                + $"{row.Found.EdgeArms} in domain faces; mask differs from the exact one in {row.Moved} places; "
                + $"beside a plane: {row.Beside?.Arms ?? 0}"));

            foreach (var (face, count) in row.Found.Faces)
            {
                output.WriteLine($"    {face}: {count}");
            }

            if (row.Beside is { } beside)
            {
                output.WriteLine($"    {beside.ToWarning().Message}");
            }
        }

        output.WriteLine($"{rows.Count} solved elements inspected");

        // A sweep that inspected nothing would pass; the corpus has dozens of solved elements.
        Assert.True(rows.Count > 30, $"only {rows.Count} solved elements were inspected");

        // What did not move: no arm in a face's plane, no change, to the bit. Asserted for all.
        var clean = rows.Where(r => r.Found.Arms + r.Found.SeamArms + r.Found.EdgeArms == 0).ToList();

        Assert.True(clean.Count >= 4, $"only {clean.Count} elements have no face on a node plane");
        Assert.Empty(clean.Where(r => r.Moved > 0).Select(r => $"{r.Label}: {r.Moved} places differ"));

        Assert.Equal(
            OnAnInteriorNodePlane.OrderBy(f => f.Key, StringComparer.Ordinal),
            rows.Where(r => r.Found.Arms > 0)
                .ToDictionary(r => r.Label, r => r.Found.Arms, StringComparer.Ordinal)
                .OrderBy(f => f.Key, StringComparer.Ordinal));

        Assert.Equal(
            MovedByTheSlack.OrderBy(f => f.Key, StringComparer.Ordinal),
            rows.Where(r => r.Moved > 0)
                .ToDictionary(r => r.Label, r => r.Moved, StringComparer.Ordinal)
                .OrderBy(f => f.Key, StringComparer.Ordinal));

        // And what sits in the band the engine warns about is what was measured there.
        Assert.Equal(
            BesideANodePlane.OrderBy(f => f.Key, StringComparer.Ordinal),
            rows.Where(r => r.Beside is not null)
                .ToDictionary(r => r.Label, r => r.Beside!.Arms, StringComparer.Ordinal)
                .OrderBy(f => f.Key, StringComparer.Ordinal));
    }

    /// <summary>
    /// The rectilinear trap is mirror-symmetric about x = 0, and so is its mesh again: the
    /// exact comparison cut the arms in the plane of one side plate's inner face and let the
    /// other's run past, on a geometry and a mesh that are each other's mirror image.
    /// </summary>
    /// <remarks>
    /// A symmetry is an invariant with no tolerance to choose: whatever the right mesh is, it
    /// is the same on both sides. Shipped, the nominal ion of this template ended a nanometer
    /// off the axis it was launched on; with the slack it ends on it to rounding.
    /// </remarks>
    [Fact]
    public void TheRectilinearTrapsMeshIsItsOwnMirrorImage()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("rectilinear-trap"))).Model!;
        var solve = model.Fields.Single(f => f.Solve is not null).Solve!;
        var grid = GeometryBuilder.BuildGrid(solve);

        // The mesh itself is symmetric: node i and its mirror are at x and -x.
        Assert.Equal(0.0, grid.X(0) + grid.X(grid.CountX - 1), 12);

        int Asymmetries(DirichletMask mask)
        {
            var found = 0;

            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    var m = grid.CountX - 1 - i;

                    if (mask.IsFixed(i, j) != mask.IsFixed(m, j)
                        || Math.Abs(Fraction(mask, i, j, StencilDirection.East) - Fraction(mask, m, j, StencilDirection.West)) > 1e-9
                        || Math.Abs(Fraction(mask, i, j, StencilDirection.North) - Fraction(mask, m, j, StencilDirection.North)) > 1e-9
                        || Math.Abs(Fraction(mask, i, j, StencilDirection.South) - Fraction(mask, m, j, StencilDirection.South)) > 1e-9)
                    {
                        found++;
                    }
                }
            }

            return found;
        }

        var exact = Asymmetries(GeometryBuilder.BuildMask(solve, grid, null, 0.0));
        var slack = Asymmetries(GeometryBuilder.BuildMask(solve, grid));

        output.WriteLine($"nodes whose mirror image is cut differently: {exact} with the exact comparison, {slack} with the slack");

        Assert.Equal(0, slack);

        // The control: the exact comparison is what shipped, and it was not symmetric.
        Assert.True(exact > 0, "the exact comparison builds a symmetric mask here, so this is not a test of the slack");
    }

    private static double Fraction(DirichletMask mask, int i, int j, StencilDirection direction) =>
        mask.IsFixed(i, j) ? 0.0 : mask.Cuts?.Fraction(i, j, direction) ?? 1.0;

    /// <summary>
    /// The control: the lens's center tube with its bore planted on a row of nodes is found, on
    /// that face; a millionth of a cell into the metal's side of the row it is not a face on a
    /// row any more, and a millionth of a cell the other way the engine says so.
    /// </summary>
    [Fact]
    public void ABorePlantedOnARowOfNodesIsFound()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("einzel-lens"))).Model!;
        var solve = model.Fields.Single(f => f.Solve is not null).Solve!;
        var grid = GeometryBuilder.BuildGrid(solve);

        var shipped = NodePlaneArms.Of(solve, grid, GeometryBuilder.BuildMask(solve, grid));

        Assert.Equal(0, shipped.Arms);

        var centre = solve.Electrodes.Single(e => e.Name == "centre");
        var row = (int)Math.Round((centre.MinY - grid.OriginY) / grid.SpacingY);

        CompiledSolvedField Planted(double cells) => solve with
        {
            Electrodes = [.. solve.Electrodes.Select(e => e.Name == "centre" ? e with { MinY = grid.Y(row) + (cells * grid.SpacingY) } : e)],
        };

        NodePlaneArms Found(double cells)
        {
            var planted = Planted(cells);

            return NodePlaneArms.Of(planted, grid, GeometryBuilder.BuildMask(planted, grid));
        }

        var on = Found(0.0);

        output.WriteLine($"on row {row}: {on.Arms} arms; {string.Join(", ", on.Faces.Select(f => $"{f.Key}: {f.Value}"))}");

        // One arm from each side of the tube, along the row the bore lies on.
        Assert.Equal(2, on.Arms);
        Assert.Single(on.Faces);
        Assert.StartsWith("centre y = ", on.Faces.Keys.Single(), StringComparison.Ordinal);

        // A rounding either way is the same face on the same row.
        Assert.Equal(2, Found(+1e-12).Arms);
        Assert.Equal(2, Found(-1e-12).Arms);

        // Into the metal's side: the row is inside the tube, and the face is between rows.
        Assert.Equal(0, Found(-1e-6).Arms);

        // The other way the row is outside the tube by less than the cut links resolve.
        var beyond = Planted(+1e-6);
        var mask = GeometryBuilder.BuildMask(beyond, grid);

        Assert.Equal(0, NodePlaneArms.Of(beyond, grid, mask).Arms);

        var beside = FaceBesideNodePlane.Find(beyond, grid, mask);

        Assert.NotNull(beside);
        Assert.Equal(2, beside.Arms);
        Assert.Equal("centre", beside.Electrode);

        Assert.Null(FaceBesideNodePlane.Find(Planted(0.0), grid, GeometryBuilder.BuildMask(Planted(0.0), grid)));
        Assert.Null(FaceBesideNodePlane.Find(Planted(-1e-6), grid, GeometryBuilder.BuildMask(Planted(-1e-6), grid)));
    }

    private sealed record Row(string Label, NodePlaneArms Found, int Moved, FaceBesideNodePlane? Beside);

    private List<Row> Survey()
    {
        var rows = new List<Row>();

        foreach (var name in DeviceTemplates.Names())
        {
            Inspect($"template {name}", DeviceTemplates.Read(name), null, rows);
        }

        foreach (var name in ExampleModels.Names)
        {
            var directory = Path.Combine(_assets, name);
            Directory.CreateDirectory(directory);
            ExampleModels.WriteAssets(name, directory);
            Inspect($"example {name}", ExampleModels.Read(name), directory, rows);
        }

        return rows;
    }

    private static void Inspect(string label, string json, string? directory, List<Row> rows)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(json), null, directory);

        Assert.True(
            validation.IsValid,
            $"{label}: {(validation.IsValid ? string.Empty : validation.Errors[0].Constraint)}");

        for (var index = 0; index < validation.Model!.Fields.Count; index++)
        {
            var element = validation.Model.Fields[index];
            var name = $"{label}, field {index}";

            if (element.Solve is { } plane)
            {
                var grid = GeometryBuilder.BuildGrid(plane);
                var labels = Labels(plane.Electrodes);

                var exact = GeometryBuilder.BuildMask(plane, grid, labels, 0.0);
                var mask = GeometryBuilder.BuildMask(plane, grid, labels, GeometryBuilder.FaceSlack(grid));

                rows.Add(new Row(
                    name,
                    NodePlaneArms.Of(plane, grid, mask),
                    Differences(exact, mask),
                    FaceBesideNodePlane.Find(plane, grid, mask)));
            }
            else if (element.Solve3D is { } volume)
            {
                var geometry = Volume(volume);
                var grid = GeometryBuilder3D.BuildGrid(geometry);
                var labels = Labels(geometry.Electrodes);

                var exact = GeometryBuilder3D.BuildMask(geometry, grid, labels, MaskCulling.Bounds, 0.0);
                var mask = GeometryBuilder3D.BuildMask(
                    geometry, grid, labels, MaskCulling.Bounds, GeometryBuilder3D.FaceSlack(grid));

                rows.Add(new Row(
                    name,
                    NodePlaneArms.Of(geometry, grid, mask),
                    Differences(exact, mask),
                    FaceBesideNodePlane.Find(geometry, grid, mask)));
            }
        }
    }

    /// <summary>Each electrode labeled by one plus its position, keyed by identity.</summary>
    private static Func<T, double> Labels<T>(IReadOnlyList<T> electrodes)
        where T : class
    {
        var labels = new Dictionary<T, double>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < electrodes.Count; index++)
        {
            labels.Add(electrodes[index], index + 1.0);
        }

        return electrode => labels[electrode];
    }

    private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

    /// <summary>How many fixed flags, fixed values, cut fractions and cut potentials differ.</summary>
    private static int Differences(DirichletMask a, DirichletMask b)
    {
        var grid = a.Grid;
        var differences = 0;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                if (a.IsFixed(i, j) != b.IsFixed(i, j) || Bits(a.ValueAt(i, j)) != Bits(b.ValueAt(i, j)))
                {
                    differences++;
                }

                foreach (var direction in Enum.GetValues<StencilDirection>())
                {
                    var (fa, fb) = (a.Cuts?.Fraction(i, j, direction) ?? 1.0, b.Cuts?.Fraction(i, j, direction) ?? 1.0);

                    if (Bits(fa) != Bits(fb)
                        || (fa < 1.0 && Bits(a.Cuts!.Potential(i, j, direction)) != Bits(b.Cuts!.Potential(i, j, direction))))
                    {
                        differences++;
                    }
                }
            }
        }

        return differences;
    }

    /// <summary>The volume half of the same count.</summary>
    private static int Differences(DirichletMask3D a, DirichletMask3D b)
    {
        var grid = a.Grid;
        var differences = 0;

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    if (a.IsFixed(i, j, k) != b.IsFixed(i, j, k) || Bits(a.Value(i, j, k)) != Bits(b.Value(i, j, k)))
                    {
                        differences++;
                    }

                    foreach (var arm in Enum.GetValues<Arm3D>())
                    {
                        var heldA = 0.0;
                        var heldB = 0.0;
                        var fa = a.Cuts?.Fraction(i, j, k, arm, out heldA) ?? 1.0;
                        var fb = b.Cuts?.Fraction(i, j, k, arm, out heldB) ?? 1.0;

                        if (Bits(fa) != Bits(fb) || (fa < 1.0 && Bits(heldA) != Bits(heldB)))
                        {
                            differences++;
                        }
                    }
                }
            }
        }

        return differences;
    }

    private static Geometry3D Volume(CompiledSolvedField3D solve) => new(
        solve.MinX, solve.MinY, solve.MinZ,
        solve.MaxX, solve.MaxY, solve.MaxZ,
        solve.CellSize, solve.Electrodes, solve.Tolerance)
    {
        Drives = solve.Drives,
        Stages = solve.Stages,
        Faces = Geometry3D.FacesOf(solve.Faces),
        ReflectAboutX = solve.ReflectAboutX,
    };
}
