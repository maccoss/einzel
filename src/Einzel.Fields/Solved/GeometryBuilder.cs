using System.Numerics;
using Einzel.Core.Errors;
using Einzel.Core.Numerics;
using Einzel.Fields.Analytic;
using Einzel.Core.Model;

namespace Einzel.Fields.Solved;

/// <summary>
/// Turns the electrode geometry declared in a model document into a grid, a
/// Dirichlet mask, and a solve.
/// </summary>
/// <remarks>
/// <para>
/// The seam that makes LIB-1 true. Before this existed, a mirror was a C# class
/// and a quadrupole would have been another one; now both are documents naming
/// the same three primitives in different places, and adding a device requires no
/// change below Einzel.Library — which is exactly the test LIB-1 sets.
/// </para>
/// <para>
/// Nothing here knows what any arrangement is for. It rasterizes shapes onto a
/// grid and hands the result to the solver.
/// </para>
/// </remarks>
public static class GeometryBuilder
{
    /// <summary>Builds the grid a declared domain calls for.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <returns>The grid, spanning the declared box with power-of-two interval counts.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="solve"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// Each axis gets its own interval count, from the same requested cell size,
    /// rounded up to a power of two so coarsening is exact. Two consequences,
    /// both wanted. The spacing is at least as fine as asked for in <em>both</em>
    /// directions and never coarser. And the grid spans exactly the declared box,
    /// rather than whatever box a single spacing happened to reach.
    /// </para>
    /// <para>
    /// The cost is that cells need not be square. Since both spacings lie in the
    /// half-open interval from half the requested cell size to the cell size, the
    /// worst anisotropy is two to one - fine for a point smoother, and much
    /// cheaper than the alternative, which was silently solving a different
    /// domain.
    /// </para>
    /// </remarks>
    public static Grid2D BuildGrid(CompiledSolvedField solve)
    {
        ArgumentNullException.ThrowIfNull(solve);
        RefuseIfTooLarge(solve);

        return Grid2D.OverBox(
            solve.MinX,
            solve.MinY,
            solve.MaxX,
            solve.MaxY,
            Intervals(solve.MaxX - solve.MinX, solve.CellSize),
            Intervals(solve.MaxY - solve.MinY, solve.CellSize));
    }

    // The plane's rounding rule, shared with the validator. A mesh past the limit is refused
    // here too, as the same error, for a caller that compiled a solve without validating it:
    // the cast this replaced wrapped to int.MinValue for a small enough cell.
    private static int Intervals(double extent, double cellSize) =>
        (int)Math.Min(PlaneMesh.Intervals(extent, cellSize), 1L << 30);

    private static void RefuseIfTooLarge(CompiledSolvedField solve)
    {
        var (countX, countY) = PlaneMesh.Counts(solve.MaxX - solve.MinX, solve.MaxY - solve.MinY, solve.CellSize);

        if (PlaneMesh.Product(countX, countY) > VolumeMesh.MaximumNodes)
        {
            throw new EinzelException(PlaneMesh.Refusal(
                "/", solve.MaxX - solve.MinX, solve.MaxY - solve.MinY, solve.CellSize, "mm"));
        }
    }

    /// <summary>The coarse levels' masks, built once per grid and kept for the solve.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="potentialOf">As for <see cref="BuildMask(CompiledSolvedField, Grid2D, Func{CompiledElectrode, double}?)"/>.</param>
    /// <returns>A function from a coarse grid to its mask, the same mask every time it is asked.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// The V-cycle asks for every coarse level's mask on every cycle, and a coarse mask depends
    /// only on the geometry and the grid, so rebuilding it is the same work repeated: about a
    /// quarter of a plane solve's time on the ion funnel. The volume solver has kept them since
    /// its coarse masks were made node-aligned. The price is that every coarse mask stays alive
    /// for the whole solve - a third of the fine mask at most, since each level is a quarter of
    /// the one above - which the plane memory statement now bills.
    /// </remarks>
    public static Func<Grid2D, DirichletMask> Coarsener(
        CompiledSolvedField solve, Func<CompiledElectrode, double>? potentialOf = null)
    {
        ArgumentNullException.ThrowIfNull(solve);

        var cache = new Dictionary<(int X, int Y), DirichletMask>();

        return grid =>
        {
            var key = (grid.CountX, grid.CountY);

            if (!cache.TryGetValue(key, out var mask))
            {
                mask = BuildMask(solve, grid, potentialOf);
                cache[key] = mask;
            }

            return mask;
        };
    }

    /// <summary>Rasterizes the declared electrodes onto a mask.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="grid">The grid to rasterize onto.</param>
    /// <param name="potentialOf">
    /// Optional override of each electrode's potential, by name. Used to build
    /// basis fields, where one electrode sits at one volt and the rest at zero.
    /// </param>
    /// <returns>The mask.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public static DirichletMask BuildMask(
        CompiledSolvedField solve, Grid2D grid, Func<CompiledElectrode, double>? potentialOf = null)
    {
        ArgumentNullException.ThrowIfNull(grid);

        return BuildMask(solve, grid, potentialOf, FaceSlack(grid));
    }

    /// <summary>Rasterizes the declared electrodes onto a mask, with a stated face slack.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="grid">The grid to rasterize onto.</param>
    /// <param name="potentialOf">Optional override of each electrode's potential.</param>
    /// <param name="slack">
    /// How near a face a node or a parallel arm counts as on it, in meters. Zero is the
    /// exact comparison every mask was built with before <see cref="FaceSlack"/>.
    /// </param>
    /// <returns>The mask.</returns>
    /// <remarks>
    /// The reference (CMP-1), reachable so that the slack can be checked against it: a
    /// geometry with no face on a line of nodes must give the same mask at zero slack and at
    /// the slack a solve uses, bit for bit, and one with such a face must differ only by the
    /// rounding the slack exists to remove.
    /// </remarks>
    internal static DirichletMask BuildMask(
        CompiledSolvedField solve, Grid2D grid, Func<CompiledElectrode, double>? potentialOf, double slack)
    {
        ArgumentNullException.ThrowIfNull(solve);
        ArgumentNullException.ThrowIfNull(grid);

        var (left, right, bottom, top) = Edges(solve, grid);

        var mask = new DirichletMask(grid)
        {
            LeftEdge = left,
            RightEdge = right,
            BottomEdge = bottom,
            TopEdge = top,
            Symmetry = solve.Symmetry,
        };

        foreach (var electrode in solve.Electrodes)
        {
            var potential = Held(electrode, potentialOf);

            switch (electrode.Shape)
            {
                case ElectrodeShape.Rectangle:
                    RasterizeRectangle(mask, grid, electrode, potential, slack);
                    break;

                case ElectrodeShape.Disk:
                    RasterizeDisk(mask, grid, electrode, potential, slack);
                    break;

                case ElectrodeShape.Polygon:
                    RasterizePolygon(mask, grid, electrode, potential, slack);
                    break;

                case ElectrodeShape.EdgeProfile:
                    RasterizeEdgeProfile(mask, grid, electrode, potential);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(solve), electrode.Shape, "unhandled electrode shape");
            }
        }

        PinDirichletEdges(mask, grid);
        AddCuts(solve, grid, mask, potentialOf, slack);

        return mask;
    }

    /// <summary>
    /// How near a face a node, or a stencil arm lying parallel to it, must be to count as on
    /// it, in meters: <see cref="SharedFaceNodes.ToleranceFraction"/> of the grid's finest
    /// spacing.
    /// </summary>
    /// <param name="grid">The grid a mask is being built on.</param>
    /// <returns>The slack handed to every containment and entry test of that mask.</returns>
    /// <remarks>
    /// <para>
    /// <b>One number for the raster and the cut links, so the two cannot disagree about a
    /// face on a line of nodes.</b> Whether a node is in a conductor and whether an arm
    /// running along the conductor's face meets it are both comparisons of a face's
    /// coordinate with a node's. Exact, each is decided by the last bit of an expression
    /// against <c>origin + index * spacing</c>, and the two can land on opposite sides: a row
    /// of nodes left free a rounding outside the face whose arms are nonetheless cut at the
    /// side face, or a row fixed whose arms run past the corner to a node a cell beyond it.
    /// Within the slack a node is on the face and an arm along it is in it, both ways round.
    /// </para>
    /// <para>
    /// <b>Which of the two sides is taken is not arbitrary.</b> A face on a row of nodes is
    /// the limit of two families of meshes. With the conductor containing the row, the arms
    /// in the row end at the conductor's corner, where it is. With the row a hair outside,
    /// its nodes under the face sit at the conductor's potential all the same - a cut arm of
    /// the minimum length holds them there - but the arm from the last node beyond the corner
    /// runs a whole cell to reach one of them, so the mesh sees the corner up to a cell
    /// further out than it is. Measured against a mesh sixteen times finer on a plate in a
    /// grounded box, the first is 2.8 V of 100 from the fine answer at the node beside the
    /// corner and the second 7.9 V. The slack takes the first.
    /// </para>
    /// <para>
    /// <b>It removes the rounding, not the step.</b> Those two families differ by a
    /// first-order amount at any offset the slack does not cover, so the solved field still
    /// steps as a face clears a row of nodes by more than this. See <c>docs/numerics.md</c>,
    /// "A face on a node plane".
    /// </para>
    /// </remarks>
    internal static double FaceSlack(Grid2D grid) => SharedFaceNodes.ToleranceFraction * grid.MinimumSpacing;

    /// <summary>Every warning one solve's mesh earns, asked of a finest-level mask.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="grid">The finest grid.</param>
    /// <param name="mask">Any finest-level mask of this geometry on this grid.</param>
    /// <returns>The warnings to put on the solve's report.</returns>
    /// <remarks>
    /// One function for the three places a plane solve assembles its report, so a finding
    /// added here cannot reach two of them and miss the third.
    /// </remarks>
    internal static IReadOnlyList<Core.Results.ValidityWarning> MeshWarnings(
        CompiledSolvedField solve, Grid2D grid, DirichletMask mask) =>
        FaceBesideNodePlane.Warnings(
            NodesOnSharedFaces(solve, grid, mask), FaceBesideNodePlane.Find(solve, grid, mask));

    /// <summary>What each edge of a solve's mask is, the axis of an axisymmetric solve included.</summary>
    /// <remarks>
    /// <para>
    /// The axis of an axisymmetric solve is a mirror plane whatever the document says,
    /// because it is one. Forced rather than validated: requiring the author to declare it
    /// is an opportunity to get it wrong, and there is no second thing it could be.
    /// </para>
    /// <para>
    /// One function, so the mask, the check for nodes on a grounded edge
    /// (<see cref="NodesOnSharedFaces"/>) and the drawing of a conductor against the edge
    /// (<see cref="IsMirror"/>) cannot come to disagree about which edges are grounded.
    /// </para>
    /// </remarks>
    private static (EdgeCondition Left, EdgeCondition Right, EdgeCondition Bottom, EdgeCondition Top) Edges(
        CompiledSolvedField solve, Grid2D grid)
    {
        var bottom = solve.Symmetry == SolveSymmetry.Cylindrical && grid.OriginY <= 0.5 * grid.SpacingY
            ? EdgeCondition.Neumann
            : Translate(solve.BottomEdge);

        return (Translate(solve.LeftEdge), Translate(solve.RightEdge), bottom, Translate(solve.TopEdge));
    }

    /// <summary>
    /// Whether one edge of a solve's domain is a mirror plane, the axis of an axisymmetric
    /// solve included.
    /// </summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="edge">Which edge.</param>
    /// <returns>True for a Neumann edge, false for one the solve holds at a potential.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="solve"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// Asked by whatever draws a conductor against the edge, because the two kinds of edge
    /// end a conductor differently. By symmetry a conductor continues across a mirror, so
    /// the edge is where the half-domain stops describing it and not where it stops; at any
    /// other edge the solve holds nothing beyond, so a conductor reaching the edge ends there
    /// with a face.
    /// </para>
    /// <para>
    /// Answered by the same function the mask is built from, so a drawing and the solve it
    /// is a drawing of cannot disagree about which edges are which - including the axis,
    /// which is a mirror whatever the document says.
    /// </para>
    /// </remarks>
    public static bool IsMirror(CompiledSolvedField solve, GridEdge edge)
    {
        ArgumentNullException.ThrowIfNull(solve);

        var (left, right, bottom, top) = Edges(solve, BuildGrid(solve));

        var condition = edge switch
        {
            GridEdge.Left => left,
            GridEdge.Right => right,
            GridEdge.Bottom => bottom,
            GridEdge.Top => top,
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, "unhandled edge"),
        };

        return condition == EdgeCondition.Neumann;
    }

    /// <summary>
    /// Grounds every node on a Dirichlet domain edge that no electrode has already
    /// claimed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A Dirichlet edge has to mean the potential is zero <em>on the edge</em>. The
    /// alternative reading — a ghost node one cell outside the grid held at zero,
    /// with the edge node itself solved — is self-consistent on any single grid,
    /// and it was what the solver did. It is wrong the moment there is more than
    /// one grid: the ghost sits one cell out, so the boundary is one cell out at
    /// the fine level, two at the next, four at the next. Every level of a V-cycle
    /// then solves a slightly larger domain than the one above it, and a coarse
    /// correction computed on the wrong domain does not correct anything.
    /// </para>
    /// <para>
    /// It diverged rather than merely converging slowly: 1e50 V on a cap plate in
    /// a grounded box. The reason it went unnoticed is that the coarsening limit
    /// happened to stop these geometries before they reached a second level, so
    /// the solver fell back on plain Gauss-Seidel and reported a convergence
    /// factor of 0.84 — poor, but not obviously a bug.
    /// </para>
    /// <para>
    /// Electrodes are rasterized first and are not overwritten, so a plate that
    /// reaches the edge of the domain still holds the edge. Which edge nodes it reaches
    /// is decided by rasterization, so a plate whose face is <em>flush</em> with the edge
    /// holds the nodes on that face - within the face slack, by a rule rather than by the
    /// rounding - and leaves them grounded a little further out: a step that
    /// <see cref="NodesOnSharedFaces"/> reports.
    /// </para>
    /// </remarks>
    private static void PinDirichletEdges(DirichletMask mask, Grid2D grid)
    {
        for (var i = 0; i < grid.CountX; i++)
        {
            if (mask.BottomEdge == EdgeCondition.Dirichlet && !mask.IsFixed(i, 0))
            {
                mask.Fix(i, 0, 0.0);
            }

            if (mask.TopEdge == EdgeCondition.Dirichlet && !mask.IsFixed(i, grid.CountY - 1))
            {
                mask.Fix(i, grid.CountY - 1, 0.0);
            }
        }

        for (var j = 0; j < grid.CountY; j++)
        {
            if (mask.LeftEdge == EdgeCondition.Dirichlet && !mask.IsFixed(0, j))
            {
                mask.Fix(0, j, 0.0);
            }

            if (mask.RightEdge == EdgeCondition.Dirichlet && !mask.IsFixed(grid.CountX - 1, j))
            {
                mask.Fix(grid.CountX - 1, j, 0.0);
            }
        }
    }

    /// <summary>
    /// Records where each electrode surface crosses between nodes, so the solver
    /// can place the boundary where it is rather than at the nearest node.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately independent of which nodes were rasterized. Asking "is my
    /// neighbor a fixed node?" would tie the sub-cell boundary back to the
    /// staircase it exists to remove, and would miss an electrode thinner than a
    /// cell entirely — which is every coarse multigrid level of a thin plate.
    /// Asking the geometry directly finds the surface whether or not any node
    /// happens to lie behind it.
    /// </para>
    /// <para>
    /// A node may be cut by more than one electrode in the same direction, at a
    /// gap between two plates narrower than a cell. The nearest one wins, because
    /// it is the one the stencil can see; the far one is in shadow behind a
    /// conductor.
    /// </para>
    /// </remarks>
    private static void AddCuts(
        CompiledSolvedField solve,
        Grid2D grid,
        DirichletMask mask,
        Func<CompiledElectrode, double>? potentialOf,
        double slack)
    {
        var cuts = new CutLinks(grid);
        var electrodes = solve.Electrodes;
        var reach = new (int LowI, int HighI, int LowJ, int HighJ)[electrodes.Count];

        // What each electrode holds, asked once and here: the function is the caller's, and need
        // not be one that several threads may call.
        var holds = new double[electrodes.Count];

        for (var at = 0; at < electrodes.Count; at++)
        {
            reach[at] = Reach(electrodes[at], grid);
            holds[at] = Held(electrodes[at], potentialOf);
        }

        // A row's cuts are its own nodes' and nothing reads them before the mask is whole, so
        // which thread makes a row, and when, changes nothing in it.
        SweepThreads.Over(grid.CountY, SweepThreads.DegreeFor(grid.NodeCount), j =>
        {
            var tally = new CutLinks.Tally();

            for (var i = 0; i < grid.CountX; i++)
            {
                if (mask.IsFixed(i, j))
                {
                    continue;
                }

                CutTowards(electrodes, reach, holds, grid, cuts, slack, i, j, 1, 0, StencilDirection.East, ref tally);
                CutTowards(electrodes, reach, holds, grid, cuts, slack, i, j, -1, 0, StencilDirection.West, ref tally);
                CutTowards(electrodes, reach, holds, grid, cuts, slack, i, j, 0, 1, StencilDirection.North, ref tally);
                CutTowards(electrodes, reach, holds, grid, cuts, slack, i, j, 0, -1, StencilDirection.South, ref tally);
            }

            if (tally.Cuts > 0)
            {
                lock (cuts)
                {
                    cuts.Count(in tally);
                }
            }
        });

        mask.Cuts = cuts.HasCuts ? cuts : null;
    }

    /// <summary>
    /// The nodes an arm must have an end among to meet an electrode: its bounding box, with a
    /// node of slack on every side, as an inclusive range and an empty one where it has no
    /// surface to meet.
    /// </summary>
    /// <remarks>
    /// A node is far more than the face slack, so no arm that could meet the electrode is left
    /// out by a rounding. The volume solver's masks have asked this way since they were culled.
    /// </remarks>
    private static (int LowI, int HighI, int LowJ, int HighJ) Reach(CompiledElectrode electrode, Grid2D grid)
    {
        if (BoundsOf(electrode) is not { } box)
        {
            return (0, -1, 0, -1);
        }

        var (lowI, highI) = Along(box.MinX, box.MaxX, grid.OriginX, grid.SpacingX, grid.CountX);
        var (lowJ, highJ) = Along(box.MinY, box.MaxY, grid.OriginY, grid.SpacingY, grid.CountY);

        return (lowI, highI, lowJ, highJ);

        // Clamped in floating point before the cast, so a box far outside the grid cannot
        // overflow an int on its way to being clamped.
        static (int Low, int High) Along(double lower, double upper, double origin, double spacing, int count) =>
            ((int)Math.Clamp(Math.Floor((lower - origin) / spacing) - 1.0, -1.0, count),
             (int)Math.Clamp(Math.Ceiling((upper - origin) / spacing) + 1.0, -1.0, count));
    }

    private static void CutTowards(
        IReadOnlyList<CompiledElectrode> electrodes,
        (int LowI, int HighI, int LowJ, int HighJ)[] reach,
        double[] holds,
        Grid2D grid,
        CutLinks cuts,
        double slack,
        int i,
        int j,
        int di,
        int dj,
        StencilDirection direction,
        ref CutLinks.Tally tally)
    {
        var ni = i + di;
        var nj = j + dj;

        if (ni < 0 || nj < 0 || ni >= grid.CountX || nj >= grid.CountY)
        {
            return;
        }

        var fromX = grid.X(i);
        var fromY = grid.Y(j);
        var toX = grid.X(ni);
        var toY = grid.Y(nj);

        var nearest = 1.0;
        var potential = 0.0;
        var found = false;

        // By index: the list is behind an interface, and enumerating it allocates an enumerator
        // for every arm of every free node - 100 bytes a node of garbage across a mask.
        for (var at = 0; at < electrodes.Count; at++)
        {
            var (lowI, highI, lowJ, highJ) = reach[at];

            if (Math.Max(i, ni) < lowI || Math.Min(i, ni) > highI || Math.Max(j, nj) < lowJ || Math.Min(j, nj) > highJ)
            {
                continue;
            }

            if (electrodes[at].FirstEntry(fromX, fromY, toX, toY, slack) is not { } entry || entry >= nearest)
            {
                continue;
            }

            // A surface at zero would put the node itself on the conductor, where
            // rasterization should already have fixed it. Ignoring it keeps a
            // rounding disagreement between the two from producing a stencil with
            // no extent at all.
            if (entry <= 0.0)
            {
                continue;
            }

            nearest = entry;
            potential = holds[at];
            found = true;
        }

        if (found)
        {
            cuts.CutUncounted(i, j, direction, nearest, potential, ref tally);
        }
    }

    /// <summary>
    /// Finds where a mesh samples a face two conductors share while holding different
    /// excitations - a node on it, or a stencil arm that first meets metal on it - so that
    /// which conductor the sample is credited to is decided by a rule rather than by the
    /// geometry, and a face moved off the node by more than the slack is solved the other way.
    /// </summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="grid">The finest grid it is solved on.</param>
    /// <param name="mask">
    /// Any finest-level mask of this geometry on this grid, for which nodes are fixed; built
    /// when omitted, and only if an arm needs confirming. Every channel's mask fixes the same
    /// nodes, so whichever the caller has will do.
    /// </param>
    /// <returns>What was found, or null when the mesh samples no such face.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <remarks>
    /// <para>
    /// The plane half of <see cref="GeometryBuilder3D.NodesOnSharedFaces"/>, with the same
    /// rules: a node is on a surface within <see cref="SharedFaceNodes.ToleranceFraction"/>
    /// of the finest spacing; an arm from a free node samples a face when the point where it
    /// first meets one conductor is that near the other's surface and nothing is nearer; a pair
    /// counts when it disagrees in any state the instrument has, asked through
    /// <see cref="ElectrodeOverlap.StatesOf"/> and <see cref="ElectrodeOverlap.Agrees"/>; and
    /// only nodes within a cell of both bounding boxes are visited.
    /// </para>
    /// <para>
    /// <b>The plane's node is settled by the raster's range.</b> A rectangle is rasterized by
    /// index, inclusive at both ends so abutting electrodes share their contact nodes, and the
    /// range is settled by comparing node coordinates with each face widened by the face slack
    /// (<see cref="GeometryBuilder.FaceSlack"/>). A node on a shared face is therefore in both
    /// ranges whichever way the face rounds, and holds the potential of the electrode declared
    /// last. That is a rule rather than the geometry, so it is still reported.
    /// </para>
    /// <para>
    /// <b>A grounded edge of the domain counts as a conductor at zero volts</b>, and nodes on
    /// it lying on an electrode's surface are counted apart, as
    /// <see cref="SharedFaceNodes.BoundaryNodes"/>: the edge pins a node to zero unless an
    /// electrode claimed it, so such a node holds the electrode's potential or zero on the last
    /// bit. Nodes only, since an edge node is fixed either way.
    /// </para>
    /// <para>
    /// An edge profile has no surface to be near: it lies along a domain edge and its signed
    /// distance is infinite, so it takes no part. A profiled board meeting an interior
    /// electrode at the edge is decided by declaration order rather than by rounding, which is
    /// a different question and one <see cref="ElectrodeOverlap"/> also leaves aside.
    /// </para>
    /// </remarks>
    public static SharedFaceNodes? NodesOnSharedFaces(
        CompiledSolvedField solve, Grid2D grid, DirichletMask? mask = null)
    {
        ArgumentNullException.ThrowIfNull(solve);
        ArgumentNullException.ThrowIfNull(grid);

        var electrodes = solve.Electrodes;
        var states = ElectrodeOverlap.StatesOf(electrodes, solve.Stages);
        // The mask's own face slack, used for the node test and the arm entries alike: the
        // detector must ask the question the mask was built with, or the two part company on
        // exactly the faces it exists to find.
        var tolerance = FaceSlack(grid);
        var reach = Math.Max(grid.SpacingX, grid.SpacingY);

        var nodes = new HashSet<long>();
        var arms = new HashSet<long>();
        (string First, string Second, double X, double Y)? nodeExample = null;
        (string First, string Second, double X, double Y)? armExample = null;

        for (var i = 0; i < electrodes.Count; i++)
        {
            for (var j = i + 1; j < electrodes.Count; j++)
            {
                var (i1, i2) = (i, j);

                if (states.All(state => ElectrodeOverlap.Agrees(state[i1], state[i2])))
                {
                    continue;
                }

                var a = electrodes[i];
                var b = electrodes[j];

                if (BoundsOf(a) is not { } boxA || BoundsOf(b) is not { } boxB)
                {
                    continue;
                }

                var x0 = Math.Max(boxA.MinX, boxB.MinX) - tolerance;
                var x1 = Math.Min(boxA.MaxX, boxB.MaxX) + tolerance;
                var y0 = Math.Max(boxA.MinY, boxB.MinY) - tolerance;
                var y1 = Math.Min(boxA.MaxY, boxB.MaxY) + tolerance;

                if (x1 < x0 || y1 < y0)
                {
                    continue;
                }

                var (iLo, iHi) = SharedFaceNodes.Range(grid.OriginX, grid.SpacingX, grid.CountX, x0 - reach, x1 + reach);
                var (jLo, jHi) = SharedFaceNodes.Range(grid.OriginY, grid.SpacingY, grid.CountY, y0 - reach, y1 + reach);

                for (var jj = jLo; jj <= jHi; jj++)
                {
                    var y = grid.Y(jj);

                    for (var ii = iLo; ii <= iHi; ii++)
                    {
                        var x = grid.X(ii);

                        var da = Math.Abs(a.SignedDistance(x, y));

                        if (da > reach + tolerance)
                        {
                            continue;
                        }

                        var db = Math.Abs(b.SignedDistance(x, y));

                        if (db > reach + tolerance)
                        {
                            continue;
                        }

                        var node = ((long)jj * grid.CountX) + ii;

                        if (da <= tolerance && db <= tolerance)
                        {
                            if (nodes.Add(node))
                            {
                                nodeExample ??= (a.Name, b.Name, x, y);
                            }

                            continue;
                        }

                        for (var arm = 0; arm < 4; arm++)
                        {
                            var (di, dj) = PlaneArms[arm];
                            var (ni, nj) = (ii + di, jj + dj);

                            if (ni < 0 || nj < 0 || ni >= grid.CountX || nj >= grid.CountY)
                            {
                                continue;
                            }

                            var (tx, ty) = (grid.X(ni), grid.Y(nj));

                            // Where the arm meets one of them, if that point is on the other's
                            // surface too - the nearer such point, when both qualify.
                            var entry = double.PositiveInfinity;

                            if (SharedFaceNodes.Interior(a.FirstEntry(x, y, tx, ty, tolerance), out var ea)
                                && Math.Abs(b.SignedDistance(x + (ea * (tx - x)), y + (ea * (ty - y)))) <= tolerance)
                            {
                                entry = ea;
                            }

                            if (SharedFaceNodes.Interior(b.FirstEntry(x, y, tx, ty, tolerance), out var eb)
                                && Math.Abs(a.SignedDistance(x + (eb * (tx - x)), y + (eb * (ty - y)))) <= tolerance)
                            {
                                entry = Math.Min(entry, eb);
                            }

                            if (double.IsPositiveInfinity(entry))
                            {
                                continue;
                            }

                            // Only now, as in the volume: a fixed node has no stencil to cut, and
                            // a mask is worth building only once there is something to confirm.
                            mask ??= BuildMask(solve, grid);

                            if (mask.IsFixed(ii, jj))
                            {
                                break;
                            }

                            if (Shadowed(electrodes, x, y, tx, ty, entry, tolerance))
                            {
                                continue;
                            }

                            if (arms.Add((node * 4) + arm))
                            {
                                armExample ??= (a.Name, b.Name, x + (entry * (tx - x)), y + (entry * (ty - y)));
                            }
                        }
                    }
                }
            }
        }

        var (boundary, boundaryExample) = NodesOnGroundedEdges(solve, grid, states, tolerance);

        if ((nodeExample ?? armExample) is { } first)
        {
            return new SharedFaceNodes(
                nodes.Count, arms.Count, first.First, first.Second, first.X, first.Y, null,
                ExampleIsArm: nodeExample is null)
            {
                BoundaryNodes = boundary,
            };
        }

        return boundaryExample is { } edge
            ? new SharedFaceNodes(0, 0, edge.First, edge.Face, edge.X, edge.Y, null, ExampleIsArm: false)
            {
                BoundaryNodes = boundary,
                ExampleIsBoundary = true,
            }
            : null;
    }

    /// <summary>
    /// Nodes on a grounded edge of the domain that lie on the surface of an electrode holding
    /// something other than zero volts in some state, so that whether the electrode or the
    /// edge claims them is decided by a rule rather than by the geometry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The grounded boundary is a third conductor at zero volts (<c>docs/numerics.md</c>,
    /// "Domain edges"): <see cref="PinDirichletEdges"/> fixes an edge node to zero unless an
    /// electrode has claimed it first, and an electrode claims it by containing it. So a node
    /// on the edge that is on the electrode's surface - on a face flush with the edge, or where
    /// a face crossing the edge meets it - holds the electrode's potential when it is within the
    /// face slack of the electrode's surface and zero a little further out: a step, where it was
    /// the last bit before the slack.
    /// </para>
    /// <para>
    /// Nodes only. An edge node is fixed either way and the edge is never a cut target, so no
    /// arm samples the boundary; an arm that reaches a flipped node uncut - from a conductor
    /// lying outside the domain against it - reads the node's value, and so takes the node's
    /// step with it.
    /// </para>
    /// <para>
    /// "Holds something other than zero" is the overlap check's own reading, asked of the
    /// electrode against itself stripped of its excitation, so a zero-volt electrode is
    /// harmless against the edge exactly when it would be harmless against another zero-volt
    /// electrode. A Neumann edge - the axis of an axisymmetric solve included - is a mirror and
    /// takes no part: a node there flips between fixed and free beside the conductor, which is
    /// an ordinary cut cell rather than a choice between two values. An edge carrying an edge
    /// profile is not grounded anywhere, since the profile claims every node on it.
    /// </para>
    /// <para>
    /// <b>A face lying in a mirror plane is not a surface.</b> By symmetry the conductor
    /// continues across a Neumann edge, so a face declared in it is where the half-domain stops
    /// describing the conductor, not where the conductor stops. The case that forced it is the
    /// axis of an axisymmetric solve: a solid rod is written as a rectangle from the axis
    /// outward, and in space the axis is inside it. So where a grounded edge meets a mirror
    /// edge, the corner node is asked about a point just inside the mirror instead. A face
    /// crossing the mirror still counts there - a rod whose end is flush with the grounded edge
    /// is flagged at that corner - and a face lying in it does not, so a rod carried past the
    /// edge is clean, as the warning's advice says it will be.
    /// </para>
    /// </remarks>
    private static (int Count, (string First, string Face, double X, double Y)? Example) NodesOnGroundedEdges(
        CompiledSolvedField solve,
        Grid2D grid,
        IReadOnlyList<IReadOnlyList<CompiledElectrode>> states,
        double tolerance)
    {
        var electrodes = solve.Electrodes;
        var (left, right, bottom, top) = Edges(solve, grid);

        // Ten tolerances into the domain from a mirror edge: clear of a face lying in it, and
        // still on any face crossing it.
        var lift = 10.0 * tolerance;

        var profiled = electrodes
            .Where(e => e.Shape == ElectrodeShape.EdgeProfile)
            .Select(e => e.Edge)
            .ToHashSet();

        // Each grounded edge as the line of nodes it is: which index is held, along which axis.
        var edges = new List<(string Face, bool Vertical, int Line)>(4);

        void Add(string face, EdgeCondition condition, GridEdge edge, bool vertical, int line)
        {
            if (condition == EdgeCondition.Dirichlet && !profiled.Contains(edge))
            {
                edges.Add((face, vertical, line));
            }
        }

        Add("left edge", left, GridEdge.Left, vertical: true, 0);
        Add("right edge", right, GridEdge.Right, vertical: true, grid.CountX - 1);
        Add("bottom edge", bottom, GridEdge.Bottom, vertical: false, 0);
        Add("top edge", top, GridEdge.Top, vertical: false, grid.CountY - 1);

        var found = new HashSet<long>();
        (string First, string Face, double X, double Y)? example = null;

        for (var e = 0; e < electrodes.Count; e++)
        {
            var index = e;
            var electrode = electrodes[e];

            if (BoundsOf(electrode) is not { } box
                || states.All(state => ElectrodeOverlap.Agrees(
                    state[index], state[index] with { Potential = 0.0, Taps = [] })))
            {
                continue;
            }

            foreach (var (face, vertical, line) in edges)
            {
                // The line of nodes' own coordinate, not the declared bound: a last node written
                // as origin plus count times spacing need not land on the declared maximum
                // exactly, and the line of nodes is what gets pinned.
                var (across, lo, hi) = vertical
                    ? (grid.X(line), box.MinX, box.MaxX)
                    : (grid.Y(line), box.MinY, box.MaxY);

                if (across < lo - tolerance || across > hi + tolerance)
                {
                    continue;
                }

                var (first, last) = vertical
                    ? SharedFaceNodes.Range(
                        grid.OriginY, grid.SpacingY, grid.CountY, box.MinY - tolerance, box.MaxY + tolerance)
                    : SharedFaceNodes.Range(
                        grid.OriginX, grid.SpacingX, grid.CountX, box.MinX - tolerance, box.MaxX + tolerance);

                for (var along = first; along <= last; along++)
                {
                    var (i, j) = vertical ? (line, along) : (along, line);
                    var (x, y) = (grid.X(i), grid.Y(j));

                    var askedX = x
                        + (i == 0 && left == EdgeCondition.Neumann ? lift : 0.0)
                        - (i == grid.CountX - 1 && right == EdgeCondition.Neumann ? lift : 0.0);
                    var askedY = y
                        + (j == 0 && bottom == EdgeCondition.Neumann ? lift : 0.0)
                        - (j == grid.CountY - 1 && top == EdgeCondition.Neumann ? lift : 0.0);

                    if (Math.Abs(electrode.SignedDistance(askedX, askedY)) > tolerance)
                    {
                        continue;
                    }

                    if (found.Add(((long)j * grid.CountX) + i))
                    {
                        example ??= (electrode.Name, face, x, y);
                    }
                }
            }
        }

        return (found.Count, example);
    }

    /// <summary>The four stencil arms, in the order <see cref="AddCuts"/> visits them.</summary>
    private static readonly (int Di, int Dj)[] PlaneArms = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>
    /// Whether some conductor meets the arm clearly before <paramref name="entry"/>, so the
    /// cut records that one and a tie at <paramref name="entry"/> is in its shadow.
    /// </summary>
    private static bool Shadowed(
        IReadOnlyList<CompiledElectrode> electrodes,
        double fromX, double fromY, double toX, double toY, double entry, double slack)
    {
        // By index, as CutTowards: enumerating the interface allocates an enumerator a call.
        for (var at = 0; at < electrodes.Count; at++)
        {
            var electrode = electrodes[at];

            if (electrode.FirstEntry(fromX, fromY, toX, toY, slack) is { } nearer
                && nearer > 0.0
                && nearer < entry - SharedFaceNodes.ToleranceFraction)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The box a plane electrode's surface lies within, or null for one with no surface to
    /// locate.
    /// </summary>
    internal static (double MinX, double MinY, double MaxX, double MaxY)? BoundsOf(
        CompiledElectrode electrode) =>
        electrode.Shape switch
        {
            ElectrodeShape.Rectangle or ElectrodeShape.Polygon =>
                (electrode.MinX, electrode.MinY, electrode.MaxX, electrode.MaxY),

            ElectrodeShape.Disk => (
                electrode.CenterX - electrode.Radius, electrode.CenterY - electrode.Radius,
                electrode.CenterX + electrode.Radius, electrode.CenterY + electrode.Radius),

            ElectrodeShape.EdgeProfile => null,

            _ => throw new ArgumentOutOfRangeException(
                nameof(electrode), electrode.Shape, "unhandled electrode shape"),
        };

    private static EdgeCondition Translate(BoundaryKind kind) =>
        kind == BoundaryKind.Neumann ? EdgeCondition.Neumann : EdgeCondition.Dirichlet;

    private static void RasterizeRectangle(
        DirichletMask mask, Grid2D grid, CompiledElectrode electrode, double potential, double slack)
    {
        // Inclusive in coordinate space: a node lying on the boundary of the
        // rectangle belongs to it, so two abutting electrodes share their contact
        // nodes rather than leaving a gap. On the boundary to within the slack, so
        // that a face a rounding short of a line of nodes holds it as one exactly on
        // it does; see FaceSlack.
        var (i0, i1) = NodesWithin(electrode.MinX, electrode.MaxX, slack, grid.OriginX, grid.SpacingX, grid.CountX);
        var (j0, j1) = NodesWithin(electrode.MinY, electrode.MaxY, slack, grid.OriginY, grid.SpacingY, grid.CountY);

        if (electrode.Holes.Count == 0)
        {
            mask.FixRectangle(i0, j0, i1, j1, potential);
            return;
        }

        // With holes, the same rows and columns, less the nodes a hole has taken: the
        // rectangle's own range is still decided by the arithmetic above, and only whether a
        // node of it is in a hole is asked of the electrode.
        for (var j = Math.Max(j0, 0); j <= Math.Min(j1, grid.CountY - 1); j++)
        {
            var y = grid.Y(j);

            for (var i = Math.Max(i0, 0); i <= Math.Min(i1, grid.CountX - 1); i++)
            {
                if (!electrode.InHole(grid.X(i), y, slack))
                {
                    mask.Fix(i, j, potential);
                }
            }
        }
    }

    /// <summary>
    /// The nodes along one axis whose coordinate lies within an interval widened by a slack,
    /// as an inclusive index range (empty when the low end is above the high one).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Decided by the comparison the entry test makes, on the coordinate the entry test
    /// is handed.</b> A quotient rounded up or down says which node a face is next to, and
    /// near enough to a node it says so by its own rounding - which need not be the rounding
    /// of <c>origin + index * spacing</c> against the face, the comparison
    /// <see cref="CompiledElectrode.FirstEntry(double, double, double, double, double)"/>
    /// makes for an arm along that line of nodes. So the quotient only proposes the range,
    /// and each end is then moved until the node coordinates themselves say it is right: a
    /// line of nodes is in the rectangle exactly when an arm along it is in the rectangle's
    /// face, with no rounding between the two.
    /// </para>
    /// <para>
    /// With no slack the quotient is taken as it comes, which is how every mask was
    /// rasterized before the slack: the reference has to be the thing it is a reference for.
    /// </para>
    /// </remarks>
    private static (int Low, int High) NodesWithin(
        double minimum, double maximum, double slack, double origin, double spacing, int count)
    {
        if (slack <= 0.0)
        {
            return ((int)Math.Ceiling((minimum - origin) / spacing), (int)Math.Floor((maximum - origin) / spacing));
        }

        var lower = minimum - slack;
        var upper = maximum + slack;

        // Clamped in floating point before the cast, a node past each end of the grid, so a
        // rectangle far outside the domain cannot overflow an int on its way to being clipped.
        var low = (int)Math.Clamp(Math.Ceiling((lower - origin) / spacing), -1.0, count);
        var high = (int)Math.Clamp(Math.Floor((upper - origin) / spacing), -1.0, count);

        while (low > 0 && origin + ((low - 1) * spacing) >= lower)
        {
            low--;
        }

        while (low < count && origin + (low * spacing) < lower)
        {
            low++;
        }

        while (high < count - 1 && origin + ((high + 1) * spacing) <= upper)
        {
            high++;
        }

        while (high >= 0 && origin + (high * spacing) > upper)
        {
            high--;
        }

        return (low, high);
    }

    private static void RasterizeDisk(
        DirichletMask mask, Grid2D grid, CompiledElectrode electrode, double potential, double slack)
    {
        var radiusSquared = electrode.Radius * electrode.Radius;

        var i0 = Math.Max(0, (int)Math.Floor((electrode.CenterX - electrode.Radius - grid.OriginX) / grid.SpacingX));
        var i1 = Math.Min(grid.CountX - 1,
            (int)Math.Ceiling((electrode.CenterX + electrode.Radius - grid.OriginX) / grid.SpacingX));
        var j0 = Math.Max(0, (int)Math.Floor((electrode.CenterY - electrode.Radius - grid.OriginY) / grid.SpacingY));
        var j1 = Math.Min(grid.CountY - 1,
            (int)Math.Ceiling((electrode.CenterY + electrode.Radius - grid.OriginY) / grid.SpacingY));

        for (var j = j0; j <= j1; j++)
        {
            var dy = grid.Y(j) - electrode.CenterY;

            for (var i = i0; i <= i1; i++)
            {
                var dx = grid.X(i) - electrode.CenterX;

                if ((dx * dx) + (dy * dy) <= radiusSquared && !electrode.InHole(grid.X(i), grid.Y(j), slack))
                {
                    mask.Fix(i, j, potential);
                }
            }
        }
    }


    /// <summary>
    /// Fixes every node inside a polygon electrode. Nodes are classified by the
    /// polygon's own signed distance, so the raster and the cut links that follow it
    /// agree about where the surface is.
    /// </summary>
    private static void RasterizePolygon(
        DirichletMask mask, Grid2D grid, CompiledElectrode electrode, double potential, double slack)
    {
        var i0 = Math.Max(0, (int)Math.Floor((electrode.MinX - grid.OriginX) / grid.SpacingX));
        var i1 = Math.Min(grid.CountX - 1, (int)Math.Ceiling((electrode.MaxX - grid.OriginX) / grid.SpacingX));
        var j0 = Math.Max(0, (int)Math.Floor((electrode.MinY - grid.OriginY) / grid.SpacingY));
        var j1 = Math.Min(grid.CountY - 1, (int)Math.Ceiling((electrode.MaxY - grid.OriginY) / grid.SpacingY));

        if (i1 < i0 || j1 < j0)
        {
            return;
        }

        var nodes = 0;
        var interior = 0;

        // Every node is asked for its distance to every edge of the outline, so the rows are shared
        // out; one electrode at a time, so where two overlap the last one written still wins.
        SweepThreads.Over(j1 - j0 + 1, SweepThreads.DegreeFor((long)(j1 - j0 + 1) * (i1 - i0 + 1)), row =>
        {
            var j = j0 + row;
            var y = grid.Y(j);
            var (free, within) = (0, 0);

            for (var i = i0; i <= i1; i++)
            {
                if (electrode.Contains(grid.X(i), y, slack) && mask.FixUncounted(grid.Index(i, j), potential))
                {
                    free++;
                    within += i > 0 && j > 0 && i < grid.CountX - 1 && j < grid.CountY - 1 ? 1 : 0;
                }
            }

            Interlocked.Add(ref nodes, free);
            Interlocked.Add(ref interior, within);
        });

        mask.CountFixed(nodes, interior);
    }

    /// <summary>
    /// Fixes an entire domain edge to a potential that varies along it.
    /// </summary>
    /// <remarks>
    /// The <paramref name="scale"/> multiplies the profile, so a basis solve can
    /// raise a whole printed board to unit potential without restating its shape.
    /// A profile is one electrode even though it spans many nodes, because that is
    /// how it is driven: one supply feeding a resistive divider.
    /// </remarks>
    private static void RasterizeEdgeProfile(
        DirichletMask mask, Grid2D grid, CompiledElectrode electrode, double scale)
    {
        switch (electrode.Edge)
        {
            case GridEdge.Bottom:
            case GridEdge.Top:
            {
                var j = electrode.Edge == GridEdge.Bottom ? 0 : grid.CountY - 1;

                for (var i = 0; i < grid.CountX; i++)
                {
                    mask.Fix(i, j, scale * electrode.ProfileAt(grid.X(i)));
                }

                break;
            }

            case GridEdge.Left:
            case GridEdge.Right:
            {
                var i = electrode.Edge == GridEdge.Left ? 0 : grid.CountX - 1;

                for (var j = 0; j < grid.CountY; j++)
                {
                    mask.Fix(i, j, scale * electrode.ProfileAt(grid.Y(j)));
                }

                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(electrode), electrode.Edge, "unhandled edge");
        }
    }

    /// <summary>One basis channel of a solve, with the evidence that solve produced.</summary>
    /// <param name="Index">Which channel, in the order the decomposition found them.</param>
    /// <param name="FixedNodes">How many finest-level nodes the channel's mask held fixed.</param>
    /// <param name="CutLinks">How many stencil arms a conductor surface cut.</param>
    /// <param name="Potential">The solved potential.</param>
    /// <param name="Report">How the solve went.</param>
    /// <remarks>
    /// The mask's two counts rather than the mask, for the reason the three-dimensional
    /// record gives: a list of these built channel by channel kept every earlier channel's
    /// mask and cut links alive through every later solve, to report two integers.
    /// </remarks>
    public sealed record ChannelSolve(
        int Index, int FixedNodes, int CutLinks, ScalarField2D Potential, SolveReport Report)
    {
        /// <summary>
        /// What each declared electrode held in this solve, in declaration order: volts, or for
        /// an edge profile a scale on the profile that holds its volts.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The declared potentials for a static geometry, and for a driven or sequenced one
        /// the channel's spatial pattern with its leading electrode at one volt - which is
        /// what a reader of an exported channel needs to know it is looking at, since two
        /// files called <c>channel0</c> and <c>channel1</c> say nothing about which is the DC
        /// chain and which the RF.
        /// </para>
        /// <para>
        /// <b>By position, not by name.</b> Each entry is the value the mask was built with,
        /// through the same function and in the same order, so it cannot describe a solve other
        /// than the one that ran. It was a dictionary keyed by name once, when a name defaulted
        /// to <c>electrode</c> and need not have been unique, and two unnamed plates reported
        /// one potential between them; the validator now makes names unique within a solve, and
        /// the list keeps the report from depending on that.
        /// </para>
        /// </remarks>
        public IReadOnlyList<double> Holding { get; init; } = [];
    }

    /// <summary>Solves a geometry channel by channel, and hands back the diagnostics.</summary>
    /// <param name="solve">The compiled solve.</param>
    /// <returns>One entry per basis channel; exactly one for a static geometry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="solve"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// What <c>einzel solve</c> reports against, and it had to exist for the same
    /// reason the three-dimensional version does: a driven structure is not one
    /// solve but one per spatial pattern, and a residual quoted for "the field"
    /// would be quoting whichever of them happened to be last.
    /// </para>
    /// <para>
    /// Without it the verb reported the <em>DC</em> pattern alone. For the shipped
    /// RF quadrupole, whose every electrode holds zero volts of DC and all of its
    /// potential as drive, that was a solve of a grounded box: peak potential 0 V,
    /// zero cycles, converged true, exit 0. The verb whose entire job is to report
    /// a residual gave a clean bill of health to a field it had never touched, for
    /// a mass filter. The same defect was found and fixed in three dimensions by a
    /// code review; this is the half that was left.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<ChannelSolve> SolveChannels(CompiledSolvedField solve)
    {
        ArgumentNullException.ThrowIfNull(solve);

        var grid = BuildGrid(solve);
        var patterns = Patterns(solve);
        var solves = new List<ChannelSolve>(patterns.Count);
        IReadOnlyList<Core.Results.ValidityWarning>? mesh = null;
        var channels = solve.Drives.Count > 0 || solve.Stages.Count > 0;
        var ofSolves = new List<Core.Results.ValidityWarning>();

        for (var index = 0; index < patterns.Count; index++)
        {
            var potentialOf = patterns[index];
            var channel = SolvePattern(solve, grid, potentialOf, askMesh: index == 0);

            mesh ??= channel.MeshWarnings;

            // What the solver said of its own result, which is each channel's own: a
            // pattern that left its applied range is one pattern, and is named.
            ofSolves.AddRange(channels ? MaximumPrinciple.InChannel(channel.Report.Warnings, index) : channel.Report.Warnings);

            solves.Add(new ChannelSolve(
                index, channel.FixedNodes, channel.CutLinks, channel.Potential, channel.Report)
            {
                Holding = [.. solve.Electrodes.Select(e => Held(e, potentialOf))],
            });
        }

        // Every channel carries the element's findings - the mesh's, which are the same for
        // every channel because every channel solves on the same mesh round the same
        // conductors, and every channel's own - so einzel solve reports them once per element
        // by reading any one.
        IReadOnlyList<Core.Results.ValidityWarning> warnings = [.. mesh ?? [], .. ofSolves];

        return [.. solves.Select(channel => channel with { Report = channel.Report with { Warnings = warnings } })];
    }

    /// <summary>
    /// Solves a mask, or where the calling flow holds a <see cref="SolveReuse"/> and the mask
    /// is a geometry it has solved with boundary data in the span of what it holds, adds
    /// those solutions up.
    /// </summary>
    /// <param name="mask">The problem.</param>
    /// <param name="tolerance">The tolerance.</param>
    /// <param name="coarsener">Makes the coarse-level builder, asked only when a solve is done.</param>
    /// <remarks>
    /// With no cache in the flow - every command-line run - this is the solve it replaced,
    /// to the bit. A reused field says so on its report, as provenance.
    /// </remarks>
    private static (ScalarField2D Potential, SolveReport Report, object? Held) SolveOrReuse(
        DirichletMask mask, double tolerance, Func<Func<Grid2D, DirichletMask>> coarsener)
    {
        using var timed = PhaseClock.Time("solve");
        var reuse = SolveReuse.Current;

        if (reuse is not null && reuse.TryCombine(mask, tolerance, out var held, out var said, out var exact))
        {
            return (held!, said!, exact);
        }

        SolveReuse.AboutToSolve();

        var place = SolveStarts.Next(mask.Grid);
        var start = place?.Start();
        var (potential, report) = PoissonSolver2D.Solve(mask, tolerance, maximumCycles: 400, coarsen: coarsener(), nearby: start);

        report = place?.Done(potential.Values, report, started: start is not null) ?? report;

        return (potential, report, reuse?.Remember(mask, tolerance, potential, report));
    }

    /// <summary>
    /// The finest-level mask of a solve: built from the geometry, or where the calling flow
    /// holds a <see cref="SolveReuse"/>, made from the mesh it holds for the same metal.
    /// </summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="grid">The finest grid.</param>
    /// <param name="potentialOf">What each electrode holds, or null for every electrode as declared.</param>
    /// <remarks>
    /// With no cache in the flow - every command-line run - this is
    /// <see cref="BuildMask(CompiledSolvedField, Grid2D, Func{CompiledElectrode, double}?)"/>
    /// and nothing else. With one, see <see cref="HeldMasks"/>: the geometry is asked once,
    /// and a redraw or a further channel whose metal has not moved is a copy.
    /// </remarks>
    internal static DirichletMask FineMask(
        CompiledSolvedField solve, Grid2D grid, Func<CompiledElectrode, double>? potentialOf)
    {
        using var timed = PhaseClock.Time("mask");

        var reuse = SolveReuse.Current;
        var electrodes = solve.Electrodes;

        // A printed board applies its profile scaled by what it holds, which is not the name
        // of an electrode; a solve with one is built from its geometry every time.
        if (reuse is null || electrodes.Any(e => e.Shape == ElectrodeShape.EdgeProfile))
        {
            return Rasterized(solve, grid, potentialOf);
        }

        var placement = new Placement(grid, Edges(solve, grid), solve.Symmetry, electrodes);
        var held = reuse.Recognize(placement);

        if (held is null)
        {
            // Only being tried: the template is made to be kept.
            if (!SolveReuse.Keeps)
            {
                return Rasterized(solve, grid, potentialOf);
            }

            var places = new Dictionary<CompiledElectrode, int>(ReferenceEqualityComparer.Instance);

            for (var k = 0; k < electrodes.Count; k++)
            {
                places[electrodes[k]] = k;
            }

            // The one mesh of this geometry: electrode k at k + 1 volts, so what the mask
            // applies is the name of the electrode behind each fixed node and cut.
            var template = Rasterized(solve, grid, electrode => places[electrode] + 1);
            var owners = HeldMasks.Owners(template, electrodes.Count);

            if (owners is null)
            {
                return Rasterized(solve, grid, potentialOf);
            }

            reuse.Hold(placement, template, owners, grid.NodeCount, volume: false);
            held = (template, owners);
        }

        var holds = new double[electrodes.Count];

        for (var k = 0; k < electrodes.Count; k++)
        {
            holds[k] = Held(electrodes[k], potentialOf);
        }

        return ((DirichletMask)held.Value.Template).WithBoundary(HeldMasks.Mapped(held.Value.Owners, holds));
    }

    /// <summary>A mask rasterized from the geometry, timed as a phase of its own so a count of meshes can be read.</summary>
    private static DirichletMask Rasterized(
        CompiledSolvedField solve, Grid2D grid, Func<CompiledElectrode, double>? potentialOf)
    {
        using var timed = PhaseClock.Time("mask-build");

        return BuildMask(solve, grid, potentialOf);
    }

    /// <summary>Where a cross-section's metal is and on what mesh: everything its mask's operator is made from.</summary>
    /// <remarks>
    /// The grid, the edge conditions as the mask builder itself works them out, the symmetry,
    /// and every electrode in declaration order by <see cref="ElectrodePlacement.Same(CompiledElectrode, CompiledElectrode)"/>.
    /// Order is part of it: where two electrodes overlap the one declared last holds the node.
    /// </remarks>
    private sealed class Placement(
        Grid2D grid,
        (EdgeCondition Left, EdgeCondition Right, EdgeCondition Bottom, EdgeCondition Top) edges,
        SolveSymmetry symmetry,
        IReadOnlyList<CompiledElectrode> electrodes) : IHeldPlacement
    {
        private readonly Grid2D _grid = grid;
        private readonly (EdgeCondition, EdgeCondition, EdgeCondition, EdgeCondition) _edges = edges;
        private readonly SolveSymmetry _symmetry = symmetry;
        private readonly IReadOnlyList<CompiledElectrode> _electrodes = electrodes;

        /// <inheritdoc/>
        public bool SamePlaceAs(IHeldPlacement other)
        {
            if (other is not Placement that
                || _grid.CountX != that._grid.CountX || _grid.CountY != that._grid.CountY
                || _grid.X(0) != that._grid.X(0) || _grid.Y(0) != that._grid.Y(0)
                || _grid.SpacingX != that._grid.SpacingX || _grid.SpacingY != that._grid.SpacingY
                || _symmetry != that._symmetry
                || _edges != that._edges
                || _electrodes.Count != that._electrodes.Count)
            {
                return false;
            }

            for (var k = 0; k < _electrodes.Count; k++)
            {
                if (!ElectrodePlacement.Same(_electrodes[k], that._electrodes[k]))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary><see cref="MeshWarnings"/>, timed as a phase.</summary>
    private static IReadOnlyList<Core.Results.ValidityWarning> TimedMeshWarnings(
        CompiledSolvedField solve, Grid2D grid, DirichletMask mask)
    {
        using var timed = PhaseClock.Time("mesh-warnings");

        var reuse = SolveReuse.Current;

        if (reuse is null)
        {
            return MeshWarnings(solve, grid, mask);
        }

        // WHICH ARMS PASS BESIDE A FACE is asked of where the metal is, the mesh, and which
        // nodes and arms the mask fixes and cuts - none of which a voltage changes - and names
        // one electrode. So for a geometry this session holds it is the answer found the first
        // time, while the electrodes are still called what they were. What two conductors
        // sharing a face hold is asked afresh every time: that is the half a voltage decides.
        var placement = new Placement(grid, Edges(solve, grid), solve.Symmetry, solve.Electrodes);
        var names = solve.Electrodes.Select(e => e.Name).ToArray();

        if (!(reuse.AsideFor(placement, out var kept)
            && kept is BesideFound found
            && found.Names.AsSpan().SequenceEqual(names)))
        {
            using var finding = PhaseClock.Time("beside-node-plane");

            found = new BesideFound(names, FaceBesideNodePlane.Find(solve, grid, mask));
            reuse.KeepAside(placement, found);
        }

        return FaceBesideNodePlane.Warnings(NodesOnSharedFaces(solve, grid, mask), found.Beside);
    }

    /// <summary>What <see cref="FaceBesideNodePlane.Find(CompiledSolvedField, Grid2D, DirichletMask)"/> found, and the electrode names it was found with.</summary>
    private sealed record BesideFound(string[] Names, FaceBesideNodePlane? Beside);

    /// <summary>The continuation of a potential into its conductors, timed as a phase.</summary>
    /// <param name="potential">The solved potential.</param>
    /// <param name="mask">The mask it was solved with.</param>
    /// <param name="held">
    /// The held solution this potential is, as <c>SolveOrReuse</c> handed it out, or null. For a
    /// problem that is exactly a held one the continuation is the one made the first time:
    /// it is a function of the potential and the mask and of nothing else.
    /// </param>
    private static ConductorExtension? Continued(ScalarField2D potential, DirichletMask mask, object? held)
    {
        using var timed = PhaseClock.Time("continuation");

        var reuse = SolveReuse.Current;

        if (reuse is not null && reuse.KeptFor(held, out var kept))
        {
            return (ConductorExtension?)kept;
        }

        using var building = PhaseClock.Time("continuation-built");

        var built = ConductorExtension.Build(potential, mask);

        reuse?.Keep(held, built, built?.Bytes ?? 0);

        return built;
    }

    /// <summary>Solves one channel's pattern, and lets go of everything but its potential.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <param name="grid">The finest grid.</param>
    /// <param name="potentialOf">
    /// What each electrode holds in this channel, or null for every electrode as declared.
    /// </param>
    /// <param name="askMesh">Whether to ask, while the mask is in hand, where the mesh samples a shared face.</param>
    /// <remarks>
    /// <para>
    /// <b>A method of its own so that the mask dies with its frame</b>, which is the volume
    /// builder's lesson met in the plane. A channel loop written inline kept the first
    /// channel's mask for the shared-face check after the loop - 73 bytes a node, through
    /// every later channel's solve - and a method run once executes as first-tier JIT code,
    /// which keeps every temporary reachable until its slot is reused, so even a mask the loop
    /// no longer named could outlive its channel. Asked here, the shared-face question needs
    /// no mask afterwards: every channel solves on the same mesh round the same conductors,
    /// so the first channel's answer is every channel's.
    /// </para>
    /// </remarks>
    private static (ScalarField2D Potential, SolveReport Report, int FixedNodes, int CutLinks,
        IReadOnlyList<Core.Results.ValidityWarning>? MeshWarnings, ConductorExtension? Extension) SolvePattern(
        CompiledSolvedField solve, Grid2D grid, Func<CompiledElectrode, double>? potentialOf, bool askMesh)
    {
        var mask = FineMask(solve, grid, potentialOf);

        var (potential, report, held) = SolveOrReuse(mask, solve.Tolerance, () => Coarsener(solve, potentialOf));

        var warnings = askMesh ? TimedMeshWarnings(solve, grid, mask) : null;

        // Made here, while the mask that knows where the surfaces are is still alive.
        var extension = Continued(potential, mask, held);

        return (potential, report, mask.FixedCount, mask.Cuts?.CutCount ?? 0, warnings, extension);
    }

    /// <summary>A solve's reflection, its plane edge's continuity decided from the boundary condition.</summary>
    /// <param name="solve">The solve.</param>
    /// <returns>The reflection, or null where the solve is not reflected.</returns>
    /// <remarks>
    /// The edge on the plane is continuous by construction where it is Neumann - a mirror holds the
    /// normal field at zero - and where the box stops short of the plane, leaving a gap with no
    /// field on either side. Otherwise the plane is a surface, whatever
    /// <c>boundaryIsDiscontinuous</c> says: that speaks for the box's far edges, not for
    /// the edge on the mirror, which is interior to the union. Every channel of a driven or staged solve shares
    /// this one answer, since it is the geometry's, not a field's.
    /// </remarks>
    public static Reflection? ReflectionOf(CompiledSolvedField solve)
    {
        if (solve.ReflectAboutX is not { } plane)
        {
            return null;
        }

        var side = Reflection.SideOf(solve.MinX, solve.MaxX, plane);
        var edge = side == true ? solve.RightEdge : solve.LeftEdge;

        // A box that stops short of the plane leaves a gap with nothing in it on either side, so
        // the plane is continuous there whatever the edge; its own edge is the solve's surface.
        // Short by more than a rounding: an edge meant to lie on the plane, an ulp off it, is on it
        // - the tolerance the shared-face check takes, a billionth of the cell.
        var tolerance = 1e-9 * solve.CellSize;
        var stopsShort = side == true ? plane - solve.MaxX > tolerance : side == false && solve.MinX - plane > tolerance;

        // Decided by the plane edge's own condition, and by nothing else: boundaryIsDiscontinuous
        // speaks for the box's far edges as a group, and cannot vouch for the edge on the mirror,
        // which is interior to the union - a grounded edge there gives E to -E across it whatever
        // the far edges do (a half einzel lens cut at its center electrode). Not read here at all,
        // so a compiled solve built without it - false by default - cannot lose the plane.
        var continuous = edge == BoundaryKind.Neumann || stopsShort;

        return Reflection.Of(plane, solve.MinX, solve.MaxX, continuous);
    }

    /// <summary>What building a declared geometry will hold in memory, worked out without building it.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <returns>The node and channel counts and the bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="solve"/> is null.</exception>
    /// <remarks>
    /// The channels come from the same decomposition <see cref="Build"/> makes, so the count
    /// this uses and the solves that run cannot disagree. A plane build solves them one at a
    /// time and keeps each potential, and no channel's mask outlives its solve.
    /// </remarks>
    public static SolveMemory Memory(CompiledSolvedField solve)
    {
        ArgumentNullException.ThrowIfNull(solve);

        var grid = BuildGrid(solve);

        return SolveMemoryModel.For(
            grid.NodeCount, Math.Max(1, Patterns(solve).Count), SolveMemoryModel.PlanePeak, galerkin: false);
    }

    /// <summary>What each electrode holds in each independent channel.</summary>
    /// <remarks>
    /// <para>
    /// One entry for a static geometry, and one per spatial pattern for a driven or sequenced
    /// one. Written once so the field builder and the diagnostics cannot disagree about how
    /// many solves a geometry needs, which is exactly the disagreement that let the
    /// diagnostics report a field nothing else used.
    /// </para>
    /// <para>
    /// <b>A static geometry's entry is null, meaning every electrode as declared</b> - the mask
    /// <see cref="Build"/> makes, electrode by electrode. It used to be a dictionary keyed by
    /// name, and that was wrong twice. Read from each electrode's scalar it zeroed every edge
    /// profile, whose volts are in its profile, so <c>einzel solve</c> solved the planar
    /// mirror pair with no boards. And a name defaulted to <c>electrode</c> and need not have
    /// been unique, so two unnamed plates at +100 V and -100 V both solved at -100.
    /// </para>
    /// </remarks>
    private static List<Func<CompiledElectrode, double>?> Patterns(CompiledSolvedField solve)
    {
        if (solve.Drives.Count == 0 && solve.Stages.Count == 0)
        {
            return [null];
        }

        var states = StageStates(solve);

        var (_, _, quadrature) = Clocks(solve.Drives);

        return
        [
            .. DriveChannels
                .DecomposeStates(States(states), quadrature)
                .Select(group => (Func<CompiledElectrode, double>?)Weighted(group.Pattern)),
        ];
    }

    /// <summary>
    /// Solves a declared geometry as it stands, for its potential alone, with the report a
    /// field built from it would carry.
    /// </summary>
    /// <param name="solve">The declared geometry, taken at its declared potentials: no drive, no stage.</param>
    /// <param name="maximumCycles">The most V-cycles to take.</param>
    /// <returns>The potential on the solve's own mesh, and how the solve went.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="solve"/> is null.</exception>
    /// <remarks>
    /// For a caller that differences potentials node by node and has no use for a field - a
    /// sensitivity campaign. The report carries what the mesh says of the geometry as well as
    /// what the solver says of its result, as <see cref="Build"/>'s does, so that caller has
    /// no shorter spelling that leaves them behind.
    /// </remarks>
    public static (ScalarField2D Potential, SolveReport Report) SolvePotential(
        CompiledSolvedField solve, int maximumCycles = 400)
    {
        ArgumentNullException.ThrowIfNull(solve);

        var grid = BuildGrid(solve);
        var mask = BuildMask(solve, grid);
        var (potential, report) = PoissonSolver2D.Solve(
            mask, solve.Tolerance, maximumCycles: maximumCycles, coarsen: Coarsener(solve));

        return (potential, report with { Warnings = [.. MeshWarnings(solve, grid, mask), .. report.Warnings] });
    }

    /// <summary>Builds, solves, and wraps a declared geometry as a field.</summary>
    /// <param name="solve">The declared geometry.</param>
    /// <returns>The field, and how the solve went.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="solve"/> is null.</exception>
    public static (IElectrostaticField Field, SolveReport Report) Build(CompiledSolvedField solve)
    {
        var (field, report, _) = BuildLeaved(solve);

        return (field, report);
    }

    /// <summary>
    /// Builds as <see cref="Build"/> does, and hands out the field's conductor-bearing leaves:
    /// the declared half, and its image where the solve is reflected.
    /// </summary>
    /// <param name="solve">The declared geometry.</param>
    /// <returns>The field, how the solve went, and its leaves.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="solve"/> is null.</exception>
    public static (IElectrostaticField Field, SolveReport Report, IReadOnlyList<ConductorLeaf> Leaves) BuildLeaved(
        CompiledSolvedField solve)
    {
        ArgumentNullException.ThrowIfNull(solve);

        if (solve.Drives.Count > 0 || solve.Stages.Count > 0)
        {
            return BuildDriven(solve);
        }

        var grid = BuildGrid(solve);
        var mask = FineMask(solve, grid, null);
        var (potential, report, held) = SolveOrReuse(mask, solve.Tolerance, () => Coarsener(solve));

        // Added to what the solver said of its own result, never in place of it.
        report = report with
        {
            Warnings = [.. TimedMeshWarnings(solve, grid, mask), .. report.Warnings],
        };

        var continuation = Continued(potential, mask, held);

        var solved = new SolvedField2D(
            potential,
            new BicubicInterpolant(potential, continuation),
            boundaryIsDiscontinuous: solve.BoundaryIsDiscontinuous,
            conductors: solve.Electrodes,
            continuation: continuation);

        IElectrostaticField field = solved;

        // Wrapped before any reflection, so a reflection composes in space rather
        // than in the half-plane - it mirrors the axial coordinate of a field that
        // already knows how to be three-dimensional.
        if (solve.Symmetry == SolveSymmetry.Cylindrical)
        {
            field = new AxisymmetricField(field);
        }

        var reflection = ReflectionOf(solve);
        var leaves = ConductorLeaf.Of(field, reflection, StaticHeldConductors.Of(solve.Electrodes));

        if (reflection is { } mirror)
        {
            // The reflected half is the same solve seen backwards, so the two are
            // identical by construction and no difference between them can come
            // from their having been meshed differently.
            field = mirror.Sum(field);
        }

        return (field, report, leaves);
    }

    /// <summary>
    /// Builds a driven geometry: one solve per independent channel, superposed with
    /// weights that are functions of time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nothing about the Poisson equation is time-dependent. The field is linear in
    /// the applied potentials, so solving once per channel at unit potential and
    /// then varying the weights <em>is</em> the RF - which is why driving a real
    /// geometry costs the same per step as a static one times the channel count,
    /// and no re-solves at all.
    /// </para>
    /// <para>
    /// Electrodes are grouped by their potential as a function of time, up to sign.
    /// A quadrupole's two pairs are exact negatives, so the whole device is one
    /// channel; add a grounded housing and it is two.
    /// </para>
    /// </remarks>
    private static (IElectrostaticField Field, SolveReport Report, IReadOnlyList<ConductorLeaf> Leaves) BuildDriven(
        CompiledSolvedField solve)
    {
        var grid = BuildGrid(solve);
        var (frequencies, waveforms, quadrature) = Clocks(solve.Drives);
        var reflection = ReflectionOf(solve);

        // Every stage is decomposed on its own and the patterns are then shared, so a
        // pattern appearing in two stages is solved once and simply weighted differently
        // in each. A trap that fills and then extracts usually shares most of its patterns
        // between the two, and paying for them twice would be paying for the sequencer
        // rather than for the physics. Decomposing the states *together* is what this used
        // to do and is the one thing that must not happen - see DecomposeStates.
        var states = StageStates(solve);

        // A sinusoid resolves every phase into two fixed quadrature components, so
        // a structure with a phase ramp along it costs two solves rather than one
        // per electrode. Any other waveform cannot be decomposed that way and each
        // distinct phase stays its own supply. Decided per generator, since an
        // instrument may run a sinusoidal confinement and a switched excitation at
        // once and each collapses or does not on its own terms.
        var groups = DriveChannels.DecomposeStates(States(states), quadrature);

        var channels = new List<IElectrostaticField>(groups.Count);
        var direct = new List<double>(groups.Count);
        var harmonics = new List<IReadOnlyList<WeightTerm>>(groups.Count);

        SolveReport worst = new(true, 0, 0.0, 0.0, 0.0);
        IReadOnlyList<Core.Results.ValidityWarning>? meshWarnings = null;
        var ofSolves = new List<Core.Results.ValidityWarning>();
        IElectrostaticField? metal = null;

        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];

            // The channel's relative potentials, and zero on every electrode it
            // does not reach. The scale was taken out during normalization and put
            // back on the weight, so this solve is in units of that weight. Solved in a
            // frame of its own, which lets go of the mask - see SolvePattern.
            var (potential, report, _, _, warnings, extension) =
                SolvePattern(solve, grid, Weighted(group.Pattern), askMesh: index == 0);

            meshWarnings ??= warnings;
            ofSolves.AddRange(MaximumPrinciple.InChannel(report.Warnings, index));

            IElectrostaticField basis = new SolvedField2D(
                potential,
                new BicubicInterpolant(potential, extension),
                boundaryIsDiscontinuous: solve.BoundaryIsDiscontinuous,
                conductors: solve.Electrodes,
                continuation: extension);

            if (solve.Symmetry == SolveSymmetry.Cylindrical)
            {
                basis = new AxisymmetricField(basis);
            }

            // Every channel is the same metal, so the first one's declared half says where it is.
            metal ??= basis;

            if (reflection is { } mirror)
            {
                basis = mirror.Sum(basis);
            }

            channels.Add(basis);
            direct.Add(group.Direct);
            harmonics.Add(group.Harmonics);

            if (report.Cycles > worst.Cycles)
            {
                worst = report;
            }
        }

        // Once per geometry rather than per channel: which nodes sit on a shared face is a
        // property of the mesh and the conductors, and every channel solves on both. Asked of
        // the first channel while its mask was in hand; a geometry with no channel is asked
        // node by node, as it always was.
        //
        // And every channel's own findings beside it, not the worst channel's alone: "worst"
        // is by cycle count, and a pattern that left its applied range need not be the one
        // that took longest.
        worst = worst with
        {
            Warnings = [.. meshWarnings ?? MeshWarnings(solve, grid, BuildMask(solve, grid)), .. ofSolves],
        };

        // There is always a channel: a geometry with nothing on any electrode is given one of
        // zero weight (DriveChannels.DecomposeStates), so there is a field object to return.
        if (metal is null)
        {
            throw new InvalidOperationException("a driven geometry decomposed into no channel at all");
        }

        // What each conductor holds in each channel's pattern: the same for the field with stages
        // and the one without, so said once. An edge-profiled board has no single coefficient.
        var coefficients = DriveChannels.Coefficients(
            groups, solve.Electrodes.Where(e => e.Shape != ElectrodeShape.EdgeProfile).Select(e => e.Name));

        if (solve.Stages.Count == 0)
        {
            var driven = new DrivenSolvedField(channels, direct, harmonics, frequencies, waveforms)
            {
                ConductorCoefficients = coefficients,
            };

            return (driven, worst, ConductorLeaf.Of(metal, reflection, driven));
        }

        var boundaries = new List<double>(solve.Stages.Count);
        var stageDirect = new List<IReadOnlyList<double>>(solve.Stages.Count);
        var stageHarmonics =
            new List<IReadOnlyList<IReadOnlyList<WeightTerm>>>(solve.Stages.Count);
        var stageEndDirect = new List<IReadOnlyList<double>?>(solve.Stages.Count);
        var stageEndHarmonics = new List<IReadOnlyList<IReadOnlyList<WeightTerm>>?>(solve.Stages.Count);
        var anyRamp = false;

        var elapsed = 0.0;

        foreach (var stage in solve.Stages)
        {
            elapsed += stage.DurationSeconds;
            boundaries.Add(elapsed);

            // The same channels, re-weighted for this stage. Every pattern already
            // has a solve; what a stage changes is only how much of each is on.
            var weights = DriveChannels.Weigh(
                groups, [.. stage.Electrodes.Select(Excited)], quadrature);

            if (stage.EndElectrodes is null)
            {
                stageDirect.Add(weights.Direct);
                stageHarmonics.Add(weights.Harmonics);
                stageEndDirect.Add(null);
                stageEndHarmonics.Add(null);
                continue;
            }

            // A ramp: the same channels weighed at the end of the stage as well, with
            // the oscillating terms aligned so each start term has its end partner - a
            // supply that is off at one end and on at the other appears in only one
            // list, and is given a zero-amplitude partner in the other.
            anyRamp = true;
            var endWeights = DriveChannels.Weigh(
                groups, [.. stage.EndElectrodes.Select(Excited)], quadrature);
            var alignedStart = new List<IReadOnlyList<WeightTerm>>(groups.Count);
            var alignedEnd = new List<IReadOnlyList<WeightTerm>>(groups.Count);
            for (var k = 0; k < groups.Count; k++)
            {
                var (a, b) = Align(weights.Harmonics[k], endWeights.Harmonics[k]);
                alignedStart.Add(a);
                alignedEnd.Add(b);
            }

            stageDirect.Add(weights.Direct);
            stageHarmonics.Add(alignedStart);
            stageEndDirect.Add(endWeights.Direct);
            stageEndHarmonics.Add(alignedEnd);
        }

        var sequenced = new DrivenSolvedField(
            channels, direct, harmonics, frequencies, waveforms,
            boundaries, stageDirect, stageHarmonics,
            anyRamp ? stageEndDirect : null, anyRamp ? stageEndHarmonics : null)
        {
            ConductorCoefficients = coefficients,
        };

        return (sequenced, worst, ConductorLeaf.Of(metal, reflection, sequenced));
    }

    /// <summary>
    /// Two lists of oscillating weight terms, one per end of a ramp, made term-for-term
    /// comparable: the same (drive, phase) in the same order, a zero amplitude standing
    /// in for a term one end does not have.
    /// </summary>
    internal static (IReadOnlyList<WeightTerm> Start, IReadOnlyList<WeightTerm> End) Align(
        IReadOnlyList<WeightTerm> start, IReadOnlyList<WeightTerm> end)
    {
        var keys = new List<(int Drive, double Phase)>();
        foreach (var term in start.Concat(end))
        {
            if (!keys.Contains((term.Drive, term.Phase)))
            {
                keys.Add((term.Drive, term.Phase));
            }
        }

        WeightTerm Pick(IReadOnlyList<WeightTerm> terms, (int Drive, double Phase) key)
        {
            var amplitude = 0.0;
            foreach (var term in terms)
            {
                if (term.Drive == key.Drive && term.Phase == key.Phase)
                {
                    amplitude += term.Amplitude;
                }
            }

            return new WeightTerm(key.Drive, amplitude, key.Phase);
        }

        return ([.. keys.Select(k => Pick(start, k))], [.. keys.Select(k => Pick(end, k))]);
    }


    /// <summary>
    /// Every state the electrodes pass through: each stage's start, and its end where it
    /// ramps. A ramp that starts from zero has its whole pattern at its end, so gathering
    /// starts alone would leave that pattern unsolved and the ramp would weigh nothing.
    /// </summary>
    private static List<IReadOnlyList<CompiledElectrode>> StageStates(CompiledSolvedField solve)
    {
        if (solve.Stages.Count == 0)
        {
            return [solve.Electrodes];
        }

        var states = new List<IReadOnlyList<CompiledElectrode>>(2 * solve.Stages.Count);
        foreach (var stage in solve.Stages)
        {
            states.Add(stage.Electrodes);
            if (stage.EndElectrodes is not null)
            {
                states.Add(stage.EndElectrodes);
            }
        }

        return states;
    }

    /// <summary>Each stage state as its own list of excitations, for the decomposition.</summary>
    private static List<IReadOnlyList<Excitation>> States(
        IReadOnlyList<IReadOnlyList<CompiledElectrode>> states) =>
        [.. states.Select(state => (IReadOnlyList<Excitation>)[.. state.Select(Excited)])];

    /// <summary>How a two-dimensional electrode is excited, for the shared decomposition.</summary>
    /// <remarks>
    /// <para>
    /// An <b>edge profile carries its volts in its profile</b> rather than in a scalar
    /// potential, and every shipped one leaves that scalar null. So asking the electrode
    /// what it holds returns zero, the decomposition gives it no supply, and the channel
    /// weights it at zero - which <see cref="RasterizeEdgeProfile"/> then multiplies
    /// through, so the board is not there at all. Silently: the solve converges, reports
    /// its other channels, and a mirror simply has no field.
    /// </para>
    /// <para>
    /// It never showed because the two templates with edge profiles declare no drive, and
    /// an undriven solve takes the <c>potentialOf is null</c> arm, where the scale is 1.0
    /// and the profile is used as written. The moment such a geometry declares a drive it
    /// goes through the channels and the board vanishes. A unit coefficient is the fix
    /// that fits the scheme: the pattern is normalized by its leading coefficient and the
    /// channel's weight is that leading value, so weight times normalized coefficient is
    /// exactly one however many other electrodes share the supply - which is precisely
    /// "apply my profile once, as written".
    /// </para>
    /// <para>
    /// A profile that is everywhere zero gets zero rather than one, so a grounded edge
    /// profile does not conjure a DC channel whose field is nothing.
    /// </para>
    /// </remarks>
    private static Excitation Excited(CompiledElectrode electrode) =>
        new(electrode.Name, DirectOf(electrode), [.. electrode.Taps.Select(
            t => new DriveTap(t.Drive, t.Amplitude, t.Phase))]);

    /// <summary>What an electrode holds in a mask built with <paramref name="potentialOf"/>.</summary>
    /// <remarks>
    /// The one definition <see cref="BuildMask(CompiledSolvedField, Grid2D, Func{CompiledElectrode, double}?)"/> rasterizes with and
    /// <see cref="ChannelSolve.Holding"/> reports, so the two cannot disagree. With no
    /// override an edge profile is applied as written, a scale of one on the profile that
    /// holds its volts; with one, the override is that scale.
    /// </remarks>
    private static double Held(CompiledElectrode electrode, Func<CompiledElectrode, double>? potentialOf) =>
        potentialOf is not null ? potentialOf(electrode)
        : electrode.Shape == ElectrodeShape.EdgeProfile ? 1.0
        : electrode.Potential;

    /// <summary>A channel's pattern as the function a mask is built with.</summary>
    /// <remarks>
    /// The decomposition keys its patterns by name, which the validator makes unique within a
    /// solve and the decomposition itself refuses to see repeated.
    /// </remarks>
    private static Func<CompiledElectrode, double> Weighted(Dictionary<string, double> pattern) =>
        electrode => pattern.GetValueOrDefault(electrode.Name, 0.0);

    /// <summary>
    /// What an electrode contributes to the constant supply: its DC potential, or for an
    /// edge profile a unit scale on the profile that holds its volts.
    /// </summary>
    private static double DirectOf(CompiledElectrode electrode) =>
        electrode.Shape != ElectrodeShape.EdgeProfile
            ? electrode.Potential
            : electrode.Profile.Any(point => point.Potential != 0.0) ? 1.0 : 0.0;

    /// <summary>
    /// The waveform, frequency and quadrature flag of every generator a geometry
    /// declares, in declaration order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A geometry with stages and no drive still switches; it just switches between
    /// states that do not oscillate, and it gets <b>no clock at all</b>. It used to get a
    /// nominal one at one hertz, with the comment that nothing used its frequency. Two
    /// things did. The shortest period came out as one second rather than infinite, so
    /// the diffusive path's pseudopotential wrapper - gated on a finite period, because a
    /// ramp is not an oscillation - cycle-averaged a DC elution ramp over a one-second
    /// cycle, most of which is zero field, and a TIMS tunnel that measurably held its
    /// density for a millisecond let it all drift out at gas speed during a 300 us hold.
    /// And the regime report called the geometry a 1 Hz drive.
    /// </para>
    /// <para>
    /// The step cap the comment worried about needs no placeholder: an infinite period
    /// divided by the steps per period is an infinite cap, which is the cap a static
    /// field already has, and a stage boundary is landed on through NextSwitchAfter.
    /// </para>
    /// </remarks>
    internal static (List<double> Frequencies, List<RfWaveform> Waveforms, List<bool> Quadrature)
        Clocks(IReadOnlyList<Core.Model.CompiledDrive> drives)
    {
        var frequencies = new List<double>(drives.Count);
        var waveforms = new List<RfWaveform>(drives.Count);
        var quadrature = new List<bool>(drives.Count);

        foreach (var drive in drives)
        {
            frequencies.Add(drive.FrequencyHz);

            waveforms.Add(drive.Waveform == DriveWaveform.Rectangular
                ? new RfWaveform.Rectangular(drive.DutyCycle)
                : new RfWaveform.Sinusoid());

            quadrature.Add(drive.Waveform != DriveWaveform.Rectangular);
        }

        return (frequencies, waveforms, quadrature);
    }

}
