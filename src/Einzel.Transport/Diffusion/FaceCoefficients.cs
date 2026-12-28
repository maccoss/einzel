using Einzel.Core.Numerics;
using Einzel.Fields.Solved;

namespace Einzel.Transport.Diffusion;

/// <summary>
/// The Scharfetter-Gummel flux written as a matrix, assembled once for a whole run.
/// </summary>
/// <remarks>
/// <para>
/// The flux out of a cell across one face is linear in the two densities it joins:
/// <c>J = a n_here - b n_there</c>, with <c>a</c> and <c>b</c> both non-negative
/// because the Bernoulli function is positive everywhere. Everything that decides
/// those two numbers - the mesh, the mobility, the field, the gas, the face weight -
/// is fixed for the whole run, so they are computed once here rather than twice per
/// face per step.
/// </para>
/// <para>
/// <b>That the coefficients are non-negative is the load-bearing property, not the
/// speed.</b> It makes the backward-Euler matrix
/// <c>(1 + dt sum a) n' = n + dt sum b n'</c> an M-matrix, so a Gauss-Seidel sweep is
/// a non-negative combination of non-negative numbers and <b>a partially converged
/// implicit solve is still a non-negative density</b>. A scheme that could go negative
/// halfway to convergence would be unusable however stable it was, because a negative
/// density is a quantity that has stopped meaning anything.
/// </para>
/// <para>
/// Assembling them also removes two <c>exp</c> calls per face from the time loop,
/// which the explicit path was paying once per step - and the driven funnel this was
/// built for takes on the order of a million of them.
/// </para>
/// </remarks>
public sealed class FaceCoefficients
{
    /// <summary>How many faces a cell has: +x, -x, +y, -y.</summary>
    public const int Faces = 4;

    private readonly double[] _scale;
    private readonly double[] _weight;
    private readonly double[] _here;
    private readonly double[] _there;
    private readonly double[] _outward;
    private readonly bool[] _leaving;
    private readonly bool[] _collects;
    private readonly string?[] _names;
    private readonly int _countX;

    // The leaving faces, each (cell * Faces) + face, in the order they were assembled: cell by
    // cell and face by face, which is the order the ledger sums them in.
    private readonly List<int> _leavingFaces = [];

    // What an implicit step of one length multiplies by, made by Prepare and reused until the
    // operator or the step changes. Made at the first implicit step: an explicit run has none.
    private double[]? _pull;
    private double[]? _diagonal;
    private double _preparedStep = double.NaN;

    private FaceCoefficients(int cells, int countX)
    {
        _scale = GridArrays.New<double>(cells * Faces);
        _weight = GridArrays.New<double>(cells * Faces);
        _here = GridArrays.New<double>(cells * Faces);
        _there = GridArrays.New<double>(cells * Faces);
        _outward = GridArrays.New<double>(cells);
        _leaving = GridArrays.New<bool>(cells * Faces);
        _collects = GridArrays.New<bool>(cells * Faces);
        _names = GridArrays.New<string?>(cells * Faces);
        _countX = countX;
    }

    /// <summary>Cell index offsets for each face, as (di, dj).</summary>
    /// <remarks>
    /// Ordered +x, -x, +y, -y, which is the order the explicit path already summed
    /// them in. Keeping it is what lets the rewrite be checked by asserting the answer
    /// is bit-identical: floating-point addition is not associative, so a different
    /// order is a different number and the check would be against a moving target.
    /// </remarks>
    /// <value>A copy, so that a caller cannot reorder the faces for everyone else.</value>
    public static (int Di, int Dj)[] Offsets => [.. FaceOffsets];

    /// <summary>
    /// The offsets, once. <see cref="Neighbor"/> is asked four times a node a step, and read
    /// through <see cref="Offsets"/> it made a new array each time: 224 bytes of garbage a node
    /// a step, 3.7 MB a step on a 129 by 129 grid, in a loop that is meant to allocate nothing
    /// (CMP-1). Found by a memory test bounding what a run holds between two of its arrays.
    /// </summary>
    private static readonly (int Di, int Dj)[] FaceOffsets = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>The domain edge each face meets, by name, in the order of <see cref="FaceOffsets"/>.</summary>
    /// <remarks>
    /// Static for the reason the offsets are: a ramped phase assembles the operator at every
    /// step, and two arrays made new for each assembly were garbage in a loop meant to make none.
    /// </remarks>
    private static readonly string[] FaceNames = ["maxX", "minX", "maxY", "minY"];

    /// <summary>The domain edge a face meets, in the order of <see cref="FaceOffsets"/>, with no array made.</summary>
    private static Escape EdgeOf(DriftDiffusion.DomainEdges edges, int face) => face switch
    {
        0 => edges.MaxX,
        1 => edges.MinX,
        2 => edges.MaxY,
        _ => edges.MinY,
    };

    /// <summary>
    /// The flux across one face, as the exact expression the explicit path used
    /// before this operator existed.
    /// </summary>
    /// <param name="cell">The cell index.</param>
    /// <param name="face">Which face, indexing <see cref="Offsets"/>.</param>
    /// <param name="here">This cell's density.</param>
    /// <param name="there">The neighbor's density, or zero across a leaving face.</param>
    /// <returns>The outward flux per unit volume, in reciprocal seconds times density.</returns>
    /// <remarks>
    /// <b>The factored form is kept deliberately.</b> Storing the two products
    /// <c>scale*B(-P)</c> and <c>scale*B(P)</c> and subtracting them is a different
    /// number from scaling the difference, because floating-point multiplication does
    /// not distribute exactly - and this is a refactor of the code that carries every
    /// validated diffusion figure here. Keeping the association means the rewrite can
    /// be checked by asserting the answer is <em>bit-identical</em> rather than close,
    /// which is the only check with real teeth on a change that is supposed to alter
    /// nothing.
    /// </remarks>
    public double Flux(int cell, int face, double here, double there)
    {
        var f = (cell * Faces) + face;

        return _weight[f] * (_scale[f] * ((_here[f] * here) - (_there[f] * there)));
    }

    /// <summary>The coefficient on this cell's own density, across one face.</summary>
    /// <param name="cell">The cell index.</param>
    /// <param name="face">Which face, indexing <see cref="Offsets"/>.</param>
    /// <returns>A non-negative rate, in reciprocal seconds.</returns>
    public double Out(int cell, int face) => Flux(cell, face, 1.0, 0.0);

    /// <summary>The coefficient on the neighbor's density, across one face.</summary>
    /// <param name="cell">The cell index.</param>
    /// <param name="face">Which face, indexing <see cref="Offsets"/>.</param>
    /// <returns>A non-negative rate, in reciprocal seconds.</returns>
    public double In(int cell, int face) => -Flux(cell, face, 0.0, 1.0);

    /// <summary>The sum of <see cref="Out"/> over a cell's faces.</summary>
    /// <param name="cell">The cell index.</param>
    /// <returns>A non-negative rate, in reciprocal seconds.</returns>
    /// <remarks>
    /// The diagonal of the operator, and the quantity both time steppers need: the
    /// explicit one is stable while <c>dt</c> times this is below one, and the
    /// implicit one divides by <c>1 + dt</c> times it.
    /// </remarks>
    public double Outward(int cell) => _outward[cell];

    /// <summary>Whether a face leads out of the domain or into a conductor.</summary>
    /// <param name="cell">The cell index.</param>
    /// <param name="face">Which face, indexing <see cref="Offsets"/>.</param>
    /// <returns>True where what crosses is lost rather than delivered to a neighbor.</returns>
    /// <remarks>
    /// A leaving face has <see cref="In"/> of zero by construction - there is no
    /// density beyond an open edge and none inside metal - so it needs no separate
    /// treatment in the stepper. It is flagged only so the ledger knows which flux to
    /// attribute to a surface.
    /// </remarks>
    public bool Leaves(int cell, int face) => _leaving[(cell * Faces) + face];

    /// <summary>Where a leaving face's ions are counted.</summary>
    /// <param name="cell">The cell index.</param>
    /// <param name="face">Which face, indexing <see cref="Offsets"/>.</param>
    /// <returns>The surface or edge name, or null where the face keeps its ions.</returns>
    public string? NameOf(int cell, int face) => _names[(cell * Faces) + face];

    /// <summary>Whether a leaving face's ions count as collected rather than lost.</summary>
    /// <param name="cell">The cell index.</param>
    /// <param name="face">Which face, indexing <see cref="Offsets"/>.</param>
    /// <returns>True at a collecting edge.</returns>
    public bool Collects(int cell, int face) => _collects[(cell * Faces) + face];

    /// <summary>Assembles the operator for one run.</summary>
    /// <param name="density">The density field, for the mesh and its cell volumes.</param>
    /// <param name="grid">The grid.</param>
    /// <param name="driftX">Drift along x at each node, in meters per second.</param>
    /// <param name="driftY">Drift along y at each node, in meters per second.</param>
    /// <param name="gasX">Gas velocity along x at each node, in meters per second.</param>
    /// <param name="gasY">Gas velocity along y at each node, in meters per second.</param>
    /// <param name="diffusion">The diffusion coefficient at each node, in m^2/s.</param>
    /// <param name="potential">The potential at each node, in volts.</param>
    /// <param name="thermal">The thermal voltage, signed by the charge.</param>
    /// <param name="edges">What happens at each edge of the domain.</param>
    /// <param name="absorbers">Cells inside a conductor.</param>
    /// <param name="reuse">Optional scratch operator on the same grid dimensions; overwritten in place.</param>
    /// <returns>The assembled operator (the supplied scratch object, when present).</returns>
    /// <exception cref="ArgumentNullException">Any reference argument is null.</exception>
    public static FaceCoefficients Assemble(
        DensityField density,
        Grid2D grid,
        double[] driftX,
        double[] driftY,
        double[] gasX,
        double[] gasY,
        double[] diffusion,
        double[] potential,
        double thermal,
        DriftDiffusion.DomainEdges edges,
        AbsorbingCells absorbers,
        FaceCoefficients? reuse = null)
    {
        ArgumentNullException.ThrowIfNull(density);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(driftX);
        ArgumentNullException.ThrowIfNull(driftY);
        ArgumentNullException.ThrowIfNull(gasX);
        ArgumentNullException.ThrowIfNull(gasY);
        ArgumentNullException.ThrowIfNull(diffusion);
        ArgumentNullException.ThrowIfNull(potential);
        ArgumentNullException.ThrowIfNull(absorbers);

        var cells = grid.CountX * grid.CountY;

        var built = reuse ?? new FaceCoefficients(cells, grid.CountX);
        if (built._countX != grid.CountX || built._outward.Length != cells)
        {
            throw new ArgumentException("the scratch operator must have the same grid dimensions", nameof(reuse));
        }
        if (reuse is not null)
        {
            // Some faces are skipped (reflecting edges and blocked cells). Clear them
            // too, so a changed boundary or absorber cannot retain the previous operator.
            Array.Clear(built._scale);
            Array.Clear(built._weight);
            Array.Clear(built._here);
            Array.Clear(built._there);
            Array.Clear(built._outward);
            Array.Clear(built._leaving);
            Array.Clear(built._collects);
            Array.Clear(built._names);
        }

        built._leavingFaces.Clear();
        built._preparedStep = double.NaN;

        var offsets = FaceOffsets;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                var cell = (j * grid.CountX) + i;

                if (absorbers.Blocks(cell))
                {
                    // A cell inside metal holds nothing and is never stepped, so it
                    // gets no coefficients rather than zero ones - the stepper skips
                    // it and the distinction never has to be re-derived.
                    continue;
                }

                var outward = 0.0;

                for (var face = 0; face < Faces; face++)
                {
                    var (di, dj) = offsets[face];

                    var spacing = di != 0 ? grid.SpacingX : grid.SpacingY;

                    var weight = dj == 0 ? 1.0 : density.RadialFaceWeight(j, dj);

                    var (scale, bHere, bThere, leaves, name, collects) = Face(
                        grid, driftX, driftY, gasX, gasY, diffusion, potential, thermal,
                        i, j, i + di, j + dj, di != 0 ? di : dj, spacing,
                        EdgeOf(edges, face), FaceNames[face], absorbers, weight, di != 0);

                    // A collecting edge with a window collects only inside it. Outside, the
                    // same flux leaves under the window's own name: the ledger changes and
                    // no coefficient does, so the density is what it was to the bit.
                    if (collects && edges.Window is { } window)
                    {
                        var along = di != 0 ? grid.Y(j) : grid.X(i);

                        if (Math.Abs(along - window.Center) > window.HalfWidth)
                        {
                            collects = false;
                            name = window.OutsideName;
                        }
                    }

                    built._scale[(cell * Faces) + face] = scale;
                    built._weight[(cell * Faces) + face] = weight;
                    built._here[(cell * Faces) + face] = bHere;
                    built._there[(cell * Faces) + face] = bThere;
                    built._leaving[(cell * Faces) + face] = leaves;
                    built._names[(cell * Faces) + face] = name;
                    built._collects[(cell * Faces) + face] = collects;

                    if (leaves)
                    {
                        built._leavingFaces.Add((cell * Faces) + face);
                    }

                    outward += built.Out(cell, face);
                }

                built._outward[cell] = outward;
            }
        }

        return built;
    }

    /// <summary>Every leaving face, as <c>(cell * Faces) + face</c>, in the order they were assembled.</summary>
    /// <remarks>
    /// The ledger is read from these alone. They are the rim of the grid and of its conductors,
    /// a few hundred faces of a grid that has tens of thousands, and asking every face of every
    /// cell at every step whether it was one took as long as an explicit step did.
    /// </remarks>
    internal List<int> LeavingFaces => _leavingFaces;

    /// <summary>
    /// What an implicit step of one length multiplies each neighbor by and divides each cell by,
    /// worked out once and kept while neither the operator nor the step changes.
    /// </summary>
    /// <param name="dt">The step, in seconds.</param>
    /// <param name="absorbers">Cells inside a conductor, as the operator was assembled with.</param>
    /// <param name="countY">Rows in the grid.</param>
    /// <returns>
    /// <c>Pull</c>, <c>dt</c> times <see cref="In"/> for each face, and zero for one that leads
    /// nowhere; and <c>Diagonal</c>, one plus <c>dt</c> times <see cref="Outward"/> for each
    /// cell, and zero for one inside metal, which no other cell can have.
    /// </returns>
    /// <remarks>
    /// Each is the product the sweep formed for itself, formed in the same order, so a sweep that
    /// reads it is the same sweep to the bit. A step takes three sweeps or more and a run takes
    /// steps of one length, so they were being formed again each time to the same answer.
    /// </remarks>
    internal (double[] Pull, double[] Diagonal) Prepare(double dt, AbsorbingCells absorbers, int countY)
    {
        _pull ??= GridArrays.New<double>(_outward.Length * Faces);
        _diagonal ??= GridArrays.New<double>(_outward.Length);

        if (_preparedStep == dt)
        {
            return (_pull, _diagonal);
        }

        for (var cell = 0; cell < _outward.Length; cell++)
        {
            _diagonal[cell] = absorbers.Blocks(cell) ? 0.0 : 1.0 + (dt * _outward[cell]);

            for (var face = 0; face < Faces; face++)
            {
                _pull[(cell * Faces) + face] = Leaves(cell, face) || Neighbor(cell, face, countY) < 0
                    ? 0.0
                    : dt * In(cell, face);
            }
        }

        _preparedStep = dt;

        return (_pull, _diagonal);
    }

    /// <summary>One explicit step over the whole grid.</summary>
    /// <param name="was">The density now, row by row.</param>
    /// <param name="next">Where the new density is written.</param>
    /// <param name="absorbers">Cells inside a conductor.</param>
    /// <param name="dt">The step, in seconds.</param>
    /// <param name="countY">Rows in the grid.</param>
    /// <remarks>
    /// <see cref="Flux"/> written out four times, in the order of <see cref="Offsets"/> and with
    /// its association kept, so the sum is the sum over <see cref="Flux"/> to the bit.
    /// </remarks>
    internal void StepForward(double[] was, double[] next, AbsorbingCells absorbers, double dt, int countY)
    {
        var (weight, scale, own, far, leaving) = (_weight, _scale, _here, _there, _leaving);

        for (var j = 0; j < countY; j++)
        {
            for (var i = 0; i < _countX; i++)
            {
                var cell = (j * _countX) + i;

                // A cell inside metal holds nothing. Skipped rather than stepped,
                // because a conductor that computed an outward flux would be a
                // conductor that emits - and it is emptied at every step rather than
                // only at the start, which is what makes an electrode a boundary for
                // the whole run instead of only for the seed.
                if (absorbers.Blocks(cell))
                {
                    next[cell] = 0.0;
                    continue;
                }

                var here = was[cell];
                var outward = 0.0;
                var f = cell * Faces;

                // A leaving face reads the far density as zero: an open edge, or a neighbor
                // inside metal.
                var there = leaving[f] || i + 1 >= _countX ? 0.0 : was[cell + 1];
                outward += weight[f] * (scale[f] * ((own[f] * here) - (far[f] * there)));
                f++;

                there = leaving[f] || i == 0 ? 0.0 : was[cell - 1];
                outward += weight[f] * (scale[f] * ((own[f] * here) - (far[f] * there)));
                f++;

                there = leaving[f] || j + 1 >= countY ? 0.0 : was[cell + _countX];
                outward += weight[f] * (scale[f] * ((own[f] * here) - (far[f] * there)));
                f++;

                there = leaving[f] || j == 0 ? 0.0 : was[cell - _countX];
                outward += weight[f] * (scale[f] * ((own[f] * here) - (far[f] * there)));

                next[cell] = Math.Max(0.0, here - (dt * outward));
            }
        }
    }

    /// <summary>The neighbor a face leads to, or -1 where it leaves the domain.</summary>
    /// <param name="cell">The cell index.</param>
    /// <param name="face">Which face, indexing <see cref="Offsets"/>.</param>
    /// <param name="countY">Rows in the grid.</param>
    /// <returns>The neighbor's cell index, or -1.</returns>
    public int Neighbor(int cell, int face, int countY)
    {
        var (di, dj) = FaceOffsets[face];

        var i = cell % _countX;
        var j = cell / _countX;

        var ni = i + di;
        var nj = j + dj;

        return ni < 0 || nj < 0 || ni >= _countX || nj >= countY
            ? -1
            : (nj * _countX) + ni;
    }

    private static (double Scale, double Here, double There, bool Leaves, string? Name, bool Collects) Face(
        Grid2D grid,
        double[] driftX,
        double[] driftY,
        double[] gasX,
        double[] gasY,
        double[] diffusion,
        double[] potential,
        double thermal,
        int i,
        int j,
        int ni,
        int nj,
        int direction,
        double spacing,
        Escape edge,
        string name,
        AbsorbingCells absorbers,
        double faceWeight,
        bool alongX)
    {
        if (faceWeight == 0.0)
        {
            // A face with no area. On the axis of a cylindrical solve this is the
            // whole statement: there is no radial direction there and nothing crosses.
            return (0.0, 0.0, 0.0, false, null, false);
        }

        var outside = ni < 0 || nj < 0 || ni >= grid.CountX || nj >= grid.CountY;

        if (outside && edge == Escape.Reflecting)
        {
            return (0.0, 0.0, 0.0, false, null, false);
        }

        var drift = alongX ? driftX : driftY;
        var gasDrift = alongX ? gasX : gasY;

        var k = (j * grid.CountX) + i;

        // A neighbor inside metal is an open edge with a name. The two cases are the
        // same physics - the density beyond is zero and nothing comes back - so they
        // share the accounting rather than getting a second path through it, and the
        // ions land under the surface's own name rather than under a domain edge they
        // never reached.
        var swallowed = !outside && absorbers.Blocks((nj * grid.CountX) + ni);

        if (swallowed)
        {
            name = absorbers.NameAt((nj * grid.CountX) + ni)!;
            edge = Escape.Absorbing;
        }

        double faceDiffusion;
        double drop;

        if (outside)
        {
            // Beyond an open edge the density is zero: ions that reach it are gone,
            // and nothing comes back. There is no neighbor to take a potential
            // difference against, so the cell's own field stands in for one - which is
            // exact for the linear potential the scheme assumes anyway.
            faceDiffusion = diffusion[k];

            // The exponent directly from the local drift, since P = v h / D, and the
            // gas carries the ions across the edge alongside the field.
            var total = drift[k] + gasDrift[k];

            drop = diffusion[k] > 0.0
                ? direction * total * spacing / diffusion[k]
                : (direction * total > 0.0 ? 40.0 : -40.0);
        }
        else
        {
            var neighbor = (nj * grid.CountX) + ni;

            faceDiffusion = 0.5 * (diffusion[k] + diffusion[neighbor]);

            // P = q (phi_here - phi_there) / kT, with the thermal voltage carrying the
            // sign of the charge. Antisymmetric between the two cells by construction,
            // which is what makes the flux conservative.
            drop = (potential[k] - potential[neighbor]) / thermal;

            // The gas adds a velocity the potential cannot express: advection by a
            // moving neutral is not the gradient of anything, so it enters the
            // exponent directly as P_gas = v.n h / D rather than as a potential
            // difference. That is the same exponent the field term already is - by the
            // Einstein relation q(phi_here - phi_there)/kT *is* v h / D - so the two
            // simply add, and Scharfetter-Gummel stays exact for a linearly varying
            // total drift.
            //
            // Averaged over the two nodes of the face, and signed by which way the
            // face points. Both are what keep it conservative: the neighbor computes
            // the same average with the opposite sign, so the two cells sharing a face
            // agree about how much crossed it. Sampling the gas at the cell center
            // instead would repeat, exactly, the bug that made a seeded Boltzmann
            // equilibrium drain from the middle.
            var faceGas = 0.5 * (gasDrift[k] + gasDrift[neighbor]);

            if (faceGas != 0.0)
            {
                drop += faceDiffusion > 0.0
                    ? direction * faceGas * spacing / faceDiffusion
                    : (direction * faceGas > 0.0 ? 40.0 : -40.0);
            }
        }

        // Not clamped. Bernoulli already handles a large argument exactly - it is zero
        // above +40 and -x below -40, which are the true limits, not approximations to
        // them - so clamping the argument before calling it does not protect anything
        // and does throw the drift away. What it threw away: for large P the flux tends
        // to (D/h^2) P n_here, which is (v/h) n_here, the correct upwind answer.
        var peclet = double.IsFinite(drop) ? drop : Math.Sign(drop) * 40.0;

        double scale;
        double bHere;
        double bThere;

        if (faceDiffusion > 0.0)
        {
            scale = faceDiffusion / (spacing * spacing);

            bHere = Bernoulli(-peclet);
            bThere = Bernoulli(peclet);
        }
        else
        {
            // No diffusion at all: pure upwinding, which is the limit the Bernoulli
            // form tends to and cannot be evaluated through because the scale is zero.
            // Written in the same factored shape so the stepper needs no second case.
            scale = 1.0 / spacing;

            bHere = peclet > 0.0 ? peclet : 0.0;
            bThere = peclet > 0.0 ? 0.0 : -peclet;
        }

        // The face weight is returned separately rather than folded in, and applied
        // outside the difference, because that is where the old code applied it and
        // (w*s)*x is not w*(s*x). It is area over volume: both cells sharing a face
        // take the same face radius and so the same area, while each divides by its
        // own volume - which is what makes the ion counts balance rather than only the
        // densities. Exactly 1.0 in the plane.
        //
        // Nothing comes back across an open edge or out of metal, and the scheme says
        // so on its own: with the far density held at zero the flux reduces to
        // B(-P) n_here, non-negative for any P. The stepper reads a leaving face's
        // far density as zero rather than looking it up, which is the same statement
        // the old code made by assigning there = 0.
        return outside || swallowed
            ? (scale, bHere, bThere, true, name, edge == Escape.Collecting)
            : (scale, bHere, bThere, false, null, false);
    }

    /// <summary>The Bernoulli function x / (exp(x) - 1), continuous at zero.</summary>
    private static double Bernoulli(double x)
    {
        if (x > 40.0)
        {
            return 0.0;
        }

        if (x < -40.0)
        {
            return -x;
        }

        return Math.Abs(x) < 1e-10 ? 1.0 - (0.5 * x) : x / (Math.Exp(x) - 1.0);
    }
}
