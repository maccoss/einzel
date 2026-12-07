using System.Globalization;
using Einzel.Core.Geometry;
using Einzel.Core.Results;
using Einzel.Fields.Solved;

namespace Einzel.Transport.Interaction;

/// <summary>
/// The packet's self-force from a grid: deposit the charge, solve Poisson, gather
/// the field back.
/// </summary>
/// <remarks>
/// <para>
/// SC-1's <em>approximate</em> method, and the reference it is validated against is
/// <see cref="CoulombInteraction"/>, which was built first for exactly that reason.
/// The direct sum costs <c>O(N^2)</c> per evaluation; this costs one solve plus
/// <c>O(N)</c>, and the solve is not done every evaluation.
/// </para>
/// <para>
/// <strong>The grid is the packet's, not the instrument's.</strong> A packet drifting
/// down a metre-long analyzer cannot have a grid over the whole instrument at any
/// resolution that resolves the packet, so the box is built around the packet itself
/// and rebuilt as it changes. That makes the boundary condition a modelling choice
/// rather than a physical one: a real packet in flight is in free space, and this
/// puts it in an earthed box. Centring the box on the packet is what keeps that
/// cheap - a centred charge distribution in a symmetric earthed box induces almost no
/// field at its own centre, so the error is second order in how far the packet sits
/// off centre and in how much the box departs from a sphere. <see cref="Padding"/>
/// buys it down and is reported.
/// </para>
/// <para>
/// <strong>The grid lives in the packet's frame, centred on the centroid.</strong>
/// Every deposit and every gather is done at the position relative to the current
/// centroid, so a packet in uniform translation is <em>exact</em> - its self-field
/// really does travel with it - and translation never costs anything. What ages is
/// the packet's <em>shape</em>, which is why the refresh criterion is written on
/// shape rather than on position or on a step count: re-solve when the RMS radius
/// has moved by more than <see cref="RefreshTolerance"/>. That is a statement about
/// the approximation rather than a number chosen to make something finish.
/// </para>
/// <para>
/// <strong>A refresh usually reuses the grid and the previous answer.</strong>
/// Solving at every Runge-Kutta stage would be seven solves a step and defeat the
/// point, but even one solve per refresh is expensive when a packet expanding
/// fivefold refreshes thirty times. The box is rebuilt only when the packet has
/// outgrown it or rattles around inside it; otherwise the same grid is solved again
/// with the previous potential as the initial guess, and the multigrid starts from
/// something nearly right rather than from zero.
/// </para>
/// <para>
/// <strong>Trilinear, and ACC-3 is not violated.</strong> That requirement forbids
/// trilinear interpolation on a trajectory path. This is not one: it is the gather of
/// a self-consistent field whose accuracy the deposit already bounds, and the gather
/// must use the deposit's own weights or a particle feels its own charge and the
/// packet heats out of nothing. The applied field the ion flies through is still
/// tricubic.
/// </para>
/// </remarks>
public sealed class ParticleInCell : ISelfField
{
    private readonly double _chargeSi;
    private readonly double _chargeToMassSi;
    private readonly int _nodes;
    private readonly int _macroparticles;

    private Grid3D? _grid;
    private DirichletMask3D? _mask;
    private ScalarField3D? _potential;
    private double _boxHalfWidth;
    private double _solvedRadius;
    private double _mostChargeOutside;
    private int _unconvergedSolves;
    private double _worstThinness;
    private double _thinnestSpread;

    /// <summary>Creates a grid-based self-field.</summary>
    /// <param name="population">Ions in the physical packet.</param>
    /// <param name="macroparticles">Trajectories actually computed.</param>
    /// <param name="chargeSi">Charge of one real ion, in coulombs.</param>
    /// <param name="massSi">Mass of one real ion, in kilograms.</param>
    /// <param name="nodes">
    /// Nodes across the box. Rounded up to a power of two by the grid, so 32 and 48
    /// are the same mesh.
    /// </param>
    /// <param name="padding">
    /// Box half-width as a multiple of the packet's RMS radius.
    /// </param>
    /// <param name="refreshTolerance">
    /// Fractional change in RMS radius that forces a new solve.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">An argument is not positive.</exception>
    public ParticleInCell(
        double population,
        int macroparticles,
        double chargeSi,
        double massSi,
        int nodes = 32,
        double padding = 4.0,
        double refreshTolerance = 0.05)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(population);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(macroparticles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(massSi);
        ArgumentOutOfRangeException.ThrowIfLessThan(nodes, 8);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(padding, 1.0);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(refreshTolerance);

        Weight = population / macroparticles;

        _chargeSi = chargeSi * Weight;
        _chargeToMassSi = chargeSi / massSi;
        _nodes = nodes;
        _macroparticles = macroparticles;

        Padding = padding;
        RefreshTolerance = refreshTolerance;

        // Both the cell and the spacing go as the packet's radius, so the ratio is a
        // property of the configuration alone and is knowable before anything flies.
        var matched = 2.0 * padding * Math.Cbrt(macroparticles);

        CellsPerSpacing = matched / nodes;

        MatchedNodes = (int)Math.Pow(
            2.0, Math.Max(3.0, Math.Ceiling(Math.Log2(matched))));
    }

    /// <inheritdoc/>
    public double Weight { get; }

    /// <inheritdoc/>
    public string Method => "particle-in-cell";

    /// <summary>Box half-width as a multiple of the packet's RMS radius.</summary>
    /// <remarks>
    /// The one knob that trades the boundary condition against resolution, and the
    /// reason it is reported rather than hidden: a bigger box is closer to free space
    /// and coarser on the packet, at a fixed node count. It is the parameter a
    /// convergence study turns.
    /// </remarks>
    public double Padding { get; }

    /// <summary>Fractional change in RMS radius that forces a new solve.</summary>
    public double RefreshTolerance { get; }

    /// <summary>
    /// The cell size this configuration gives, as a multiple of the mean spacing
    /// between macroparticles.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The accuracy of this method has an optimum rather than a floor, and this is
    /// the number that locates it.</b> Measured against the direct sum taken to its
    /// own point limit, on a 400-macroparticle ball: <b>3.68 cells gives -15.1%,
    /// 1.84 gives -4.2%, 0.92 gives +0.08%, 0.46 gives +4.4%</b>. Too coarse
    /// over-smooths and under-pushes; too fine stops representing a density and starts
    /// representing the macroparticles as lumps, which pushes too hard.
    /// </para>
    /// <para>
    /// It needs no run and no packet size to compute, because both the cell and the
    /// spacing scale with the packet's radius and it cancels: the ratio is
    /// 2 * padding * cbrt(N) / nodes. That is what lets a caller be told before the
    /// work rather than after.
    /// </para>
    /// <para>
    /// The far side is the one worth a warning, because <em>raising</em> the node count
    /// is what someone does when they want a better answer. The fix is
    /// <see cref="MatchedNodes"/>, and it is a reduction as often as an increase.
    /// </para>
    /// </remarks>
    public double CellsPerSpacing { get; }

    /// <summary>
    /// The node count whose cell is the mean macroparticle spacing.
    /// </summary>
    /// <remarks>
    /// Rounded up to a power of two, because <c>Grid3D.OverBox</c> does that anyway -
    /// reporting 59 when the mesh will be 64 would be advice nobody could act on.
    /// </remarks>
    public int MatchedNodes { get; }

    /// <summary>
    /// How much bigger than the requested padding a freshly built box is made.
    /// </summary>
    /// <remarks>
    /// Headroom for an expanding packet. Without it a box sized exactly to the
    /// padding is outgrown at the next refresh and every refresh becomes a rebuild,
    /// which throws away the previous answer and the mask with it - so the reuse path
    /// exists and never runs.
    /// </remarks>
    private const double Headroom = 1.15;

    /// <summary>How many Poisson solves have been done.</summary>
    /// <remarks>
    /// The cost of the method, and the thing that distinguishes it from the direct
    /// sum. Reported so a run can say what it actually spent rather than what the
    /// method is supposed to cost.
    /// </remarks>
    public int Solves { get; private set; }

    /// <summary>How many times the field was gathered from a held solve.</summary>
    public int Gathers { get; private set; }

    /// <summary>How many times the box itself had to be rebuilt.</summary>
    /// <remarks>
    /// A rebuild throws away the previous answer, so a solve that follows one starts
    /// from zero; a solve on a kept grid starts from something nearly right. The two
    /// costs are different enough to be worth telling apart when a run is slower than
    /// expected.
    /// </remarks>
    public int Rebuilds { get; private set; }

    /// <summary>Total multigrid cycles across every solve.</summary>
    /// <remarks>
    /// What the method actually spent, rather than what a solve is supposed to cost.
    /// A reused grid with a warm start converges in a fraction of the cycles a cold
    /// one needs, and this is where that shows.
    /// </remarks>
    public int Cycles { get; private set; }

    /// <summary>
    /// The fraction of the packet's charge that fell outside the grid on the last
    /// solve.
    /// </summary>
    /// <remarks>
    /// Should be zero: the box is built from the packet's own extent. Anything else
    /// means the packet grew between the bounding-box calculation and the deposit,
    /// and a field short of charge is quietly too weak - which looks exactly like a
    /// packet more dilute than it is.
    /// </remarks>
    public double ChargeOutside { get; private set; }

    /// <summary>The cycle limit of each Poisson solve.</summary>
    /// <remarks>Settable for a test that needs a solve to stop short of its tolerance.</remarks>
    internal int MaximumCycles { get; init; } = 60;

    /// <summary>
    /// What this self-field found about its own accuracy over the flight: charge it could not
    /// hold, a solve that stopped short, and a packet thinner than a cell.
    /// </summary>
    /// <returns>The warnings, empty when there is nothing to say.</returns>
    /// <remarks>
    /// Each was computed and dropped before: <see cref="ChargeOutside"/> was set and read by
    /// nothing, the solve's convergence was discarded, and the resolution warning a run carries
    /// compares the cell with the mean spacing of a <em>ball</em>, which says nothing about a
    /// packet long in one direction and thin in another.
    /// </remarks>
    public IReadOnlyList<ValidityWarning> Warnings()
    {
        var warnings = new List<ValidityWarning>();
        var invariant = CultureInfo.InvariantCulture;

        if (_mostChargeOutside > 0.0)
        {
            warnings.Add(new ValidityWarning(
                "spacecharge.charge-outside-grid",
                string.Create(
                    invariant,
                    $"up to {_mostChargeOutside:P3} of the packet's charge fell outside the particle-in-cell grid at a solve, so the self-field was computed short of that charge and is too weak"),
                WarningSeverity.ValidityViolation));
        }

        if (_unconvergedSolves > 0)
        {
            warnings.Add(new ValidityWarning(
                "spacecharge.solve-unconverged",
                string.Create(
                    invariant,
                    $"{_unconvergedSolves} of {Solves} particle-in-cell Poisson solve(s) stopped at {MaximumCycles} cycles short of their tolerance, so the self-field is not the converged field of the deposited charge"),
                WarningSeverity.ValidityViolation));
        }

        if (_worstThinness > 1.0)
        {
            warnings.Add(new ValidityWarning(
                "spacecharge.grid-thin",
                string.Create(
                    invariant,
                    $"the particle-in-cell cell was up to {_worstThinness:G3} times the packet's standard deviation along its thinnest axis ({_thinnestSpread * 1e3:G3} mm): the grid is a cube sized from the packet's longest extent, so across the thin direction the deposit has no resolution and the force there is smoothed away. The direct sum (\"spaceCharge\": \"direct\") has no grid to be too coarse"),
                WarningSeverity.ValidityViolation));
        }

        return warnings;
    }

    /// <inheritdoc/>
    public void Accumulate(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations)
    {
        if (positions.Length != active.Length || positions.Length != accelerations.Length)
        {
            throw new ArgumentException(
                $"positions ({positions.Length}), active ({active.Length}) and accelerations "
                + $"({accelerations.Length}) must be the same length");
        }

        var live = 0;
        var centroid = Vec3.Zero;

        for (var k = 0; k < positions.Length; k++)
        {
            if (active[k])
            {
                centroid += positions[k];
                live++;
            }
        }

        // One macroparticle is a packet with nobody to push on, and none is not a
        // packet. Either way there is no self-force, and the direct sum returns the
        // same nothing.
        if (live < 2)
        {
            return;
        }

        centroid *= 1.0 / live;

        double sx = 0.0, sy = 0.0, sz = 0.0, extent = 0.0;

        for (var k = 0; k < positions.Length; k++)
        {
            if (active[k])
            {
                var d = positions[k] - centroid;
                sx += d.X * d.X;
                sy += d.Y * d.Y;
                sz += d.Z * d.Z;
                extent = Math.Max(extent, Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z))));
            }
        }

        var radius = Math.Sqrt((sx + sy + sz) / live);
        var thinnest = Math.Sqrt(Math.Min(sx, Math.Min(sy, sz)) / live);

        if (!(radius > 0.0))
        {
            // Every macroparticle at one point. The self-field is unbounded rather
            // than large, which is the case the validator refuses at the document
            // level; reached here it is nothing this method can describe.
            return;
        }

        if (NeedsSolve(radius, extent))
        {
            Solve(positions, active, centroid, radius, extent, thinnest, inFlight: live);
        }

        // Sampled in the packet's own frame, so translation costs nothing and is
        // exact rather than approximated.
        for (var k = 0; k < positions.Length; k++)
        {
            if (!active[k])
            {
                continue;
            }

            var at = positions[k] - centroid;

            accelerations[k] +=
                CloudInCell.Field(_potential!, in at, CloudShape.Quadratic) * _chargeToMassSi;
        }

        Gathers++;
    }

    // THE BOX MUST HOLD EVERY MEMBER, AND IS CHECKED EVERY GATHER. A refresh is decided by the
    // RMS radius, which one member leaving barely moves - one of 2,000 carried well past the box
    // moved it under one per cent against a five per cent tolerance - and CloudInCell gathers a
    // field of exactly zero outside its grid. So a member outside the usable box forces a solve.
    private bool NeedsSolve(double radius, double extent) =>
        _potential is null
        || Math.Abs(radius - _solvedRadius) > RefreshTolerance * _solvedRadius
        || extent > Usable(_boxHalfWidth);

    // The quadratic stencil reaches a cell and a half from a node and the outermost nodes are
    // earthed, so two cells in from the face is the most of the box a member may occupy.
    private double Usable(double halfWidth) => halfWidth * (1.0 - (4.0 / _nodes));

    private void Solve(
        ReadOnlySpan<Vec3> positions,
        ReadOnlySpan<bool> active,
        Vec3 centroid,
        double radius,
        double extent,
        double thinnest,
        int inFlight)
    {
        // At least Padding RMS radii, and at least enough to hold the farthest member two cells
        // in from the face. The RMS radius alone was the rule, whatever the packet's shape: a
        // line's is its half-length over root three, so at a padding of 1.5 the box stopped short
        // of its ends and their charge was left out of the solve.
        var wanted = Math.Max(Padding * radius, extent / (1.0 - (4.0 / _nodes)));

        // Rebuilt only when the box is the wrong size for the packet: too small to
        // hold it, or so large that the packet occupies a few cells and the deposit
        // is mostly empty. Between those the same grid is solved again from the
        // previous answer, which is what makes a refresh cheap.
        //
        // Built with headroom above the padding asked for, because a packet that is
        // expanding - which is the only reason a refresh happens at all - outgrows a
        // box sized exactly to it on the very next refresh, and then every refresh is
        // a rebuild and the reuse never fires. The headroom is spent as extra
        // padding, so the box is never tighter than Padding and is sometimes looser.
        var reuse = _grid is not null
            && wanted <= _boxHalfWidth
            && wanted >= 0.5 * _boxHalfWidth;

        if (!reuse)
        {
            _boxHalfWidth = Headroom * wanted;

            _grid = Grid3D.OverBox(
                -_boxHalfWidth, -_boxHalfWidth, -_boxHalfWidth,
                _boxHalfWidth, _boxHalfWidth, _boxHalfWidth,
                2.0 * _boxHalfWidth / _nodes);

            // The mask goes with the grid. Rebuilding it every solve was allocating
            // several arrays the size of the whole box - six cut-link arms among them
            // - for a boundary that has not moved.
            _mask = new DirichletMask3D(_grid);

            Ground(_mask, _grid);

            _potential = null;

            Rebuilds++;
        }

        var grid = _grid!;

        var live = new List<Vec3>();
        var charge = new List<double>();

        for (var k = 0; k < positions.Length; k++)
        {
            if (active[k])
            {
                live.Add(positions[k] - centroid);
                charge.Add(_chargeSi);
            }
        }

        var deposit = CloudInCell.Charge(grid, live, charge, CloudShape.Quadratic);

        ChargeOutside = deposit.FractionOutside;
        _mostChargeOutside = Math.Max(_mostChargeOutside, ChargeOutside);

        // About the shape, not the node count: a cell is compared with the thinnest axis only
        // where that axis is at least twice as thin as a ball of the same RMS radius would be
        // (radius over root three). A round packet on a coarse grid is the resolution warning's
        // business, which a run already carries; this is what that warning cannot see.
        //
        // And only while at least half the packet is still in flight. The last few members of a
        // packet whose front has reached the detector are a handful of points - two make a line -
        // and their field is not what the run's numbers rest on: an isotropically exploding ball
        // read 11.5 cells per standard deviation on its last three members and nowhere else.
        var thinness = 2 * inFlight >= _macroparticles && thinnest < 0.5 * radius / Math.Sqrt(3.0)
            ? grid.MaximumSpacing / thinnest
            : 0.0;

        if (thinness > _worstThinness)
        {
            _worstThinness = thinness;
            _thinnestSpread = thinnest;
        }

        var (potential, report) = PoissonSolver3D.Solve(
            _mask!,
            tolerance: 1e-8,
            maximumCycles: MaximumCycles,
            initialGuess: _potential,
            source: deposit.Source);

        _potential = potential;
        _solvedRadius = radius;

        Solves++;
        Cycles += report.Cycles;

        if (!report.Converged)
        {
            _unconvergedSolves++;
        }
    }

    /// <summary>Holds every face of the box at zero.</summary>
    /// <remarks>
    /// The approximation to free space, and the reason <see cref="Padding"/> exists.
    /// A packet centred in a symmetric earthed box induces almost no field at its own
    /// centre, so this is cheaper than it looks - but it is still a box, and the
    /// residual is what a padding study measures.
    /// </remarks>
    private static void Ground(DirichletMask3D mask, Grid3D grid)
    {
        for (var l = 0; l < grid.CountZ; l++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX; i++)
                {
                    if (i == 0 || j == 0 || l == 0
                        || i == grid.CountX - 1 || j == grid.CountY - 1 || l == grid.CountZ - 1)
                    {
                        mask.Fix(i, j, l, 0.0);
                    }
                }
            }
        }
    }
}
