using System.Runtime.CompilerServices;

namespace Einzel.Fields.Solved;

/// <summary>
/// Solves the lowest Galerkin level where it is too large for the sweeps it is given to have done so.
/// </summary>
/// <remarks>
/// <para>
/// <b>The descent stops when any one axis runs out</b>, so a box thin on one axis keeps a bottom
/// level as wide as the others: 128 by 128 by 4 cells stop at 65 by 65 by 3 nodes. Between grounded
/// faces that is harmless, since the near faces hold everything and a few sweeps are a solve. Between
/// mirrors nothing near holds it, each sweep carries the answer one node along, and 24 of them left
/// the cycles to do the rest: 200 were not enough.
/// </para>
/// <para>
/// <b>Stabilized biconjugate gradients</b> (van der Vorst 1992), scaled by the diagonal, whose steps
/// grow with the width of the level where sweeps grow with its square. Not plain conjugate gradients,
/// because a cut arm and a mirror face each leave the operator unsymmetric. Over-relaxed sweeps are
/// simpler and were tried: at the factors worth having they diverged where two mirrors meet.
/// </para>
/// <para>
/// <b>It can only help.</b> The method can break down, so its answer is taken only where it left a
/// smaller residual than the sweeps did, and otherwise the level is as they left it. Its sums are
/// added in node order on one thread, so the steps are the same on any number of them.
/// </para>
/// </remarks>
internal static class CoarsestLevel3D
{
    /// <summary>How far the bottom's residual has to fall for a cycle to be worth what one is.</summary>
    /// <remarks>A tenth: a hundredth saved one cycle in eight and cost as much in steps.</remarks>
    private const double Enough = 0.1;

    /// <summary>Steps allowed. The widest level tried, 257 nodes square, takes about seventy.</summary>
    private const int MostSteps = 2000;

    /// <summary>Fields of the level's own size held while it is solved, which a memory statement charges.</summary>
    internal const int FieldsHeld = 7;

    /// <summary>Finishes the level if the sweeps have not.</summary>
    /// <param name="op">The level.</param>
    /// <param name="solution">What the sweeps left, improved in place.</param>
    /// <param name="rhs">The right-hand side.</param>
    /// <returns>How many times the operator was applied, each about the work of a sweep.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Finish(GalerkinOperator3D op, ScalarField3D solution, ScalarField3D rhs)
    {
        var residual = new ScalarField3D(op.Grid);

        GalerkinHierarchy3D.Residual(op, solution, rhs, residual);

        var start = Dot(residual, residual);
        var goal = Enough * Enough * OfEquations(op, rhs);

        return start <= goal ? 0 : Solve(op, solution, residual, start, goal);
    }

    private static int Solve(
        GalerkinOperator3D op, ScalarField3D solution, ScalarField3D residual, double start, double goal)
    {
        var change = new ScalarField3D(op.Grid);
        var shadow = residual.Clone();
        var direction = new ScalarField3D(op.Grid);
        var along = new ScalarField3D(op.Grid);
        var scaled = new ScalarField3D(op.Grid);
        var across = new ScalarField3D(op.Grid);

        var (rho, alpha, omega) = (1.0, 1.0, 1.0);
        var left = start;
        var applied = 0;

        // The residual is rhs + A x, so a change d must have A d = -residual, and the residual
        // after it is residual + A d.
        for (var step = 0; step < MostSteps && left > goal; step++)
        {
            var next = Dot(shadow, residual);
            var beta = next / rho * (alpha / omega);
            rho = next;

            Direct(direction, residual, along, beta, omega);
            Scale(op, direction, scaled);
            GalerkinHierarchy3D.Residual(op, scaled, rhs: null, along);
            applied++;

            alpha = rho / Dot(shadow, along);
            Step(change, residual, scaled, along, alpha);
            left = Dot(residual, residual);

            if (left <= goal || !double.IsFinite(left))
            {
                break;
            }

            Scale(op, residual, scaled);
            GalerkinHierarchy3D.Residual(op, scaled, rhs: null, across);
            applied++;

            omega = Dot(across, residual) / Dot(across, across);
            Step(change, residual, scaled, across, omega);
            left = Dot(residual, residual);

            // A sum that has come to nothing, or a division by one that had.
            if (!double.IsFinite(left) || omega == 0.0 || rho == 0.0)
            {
                break;
            }
        }

        if (left < start)
        {
            var values = solution.Values;
            var by = change.Values;

            for (var node = 0; node < values.Length; node++)
            {
                values[node] += by[node];
            }
        }

        return applied;
    }

    /// <summary>The next direction, from the residual and the last one.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Direct(
        ScalarField3D direction, ScalarField3D residual, ScalarField3D along, double beta, double omega)
    {
        var to = direction.Values;
        var from = residual.Values;
        var last = along.Values;

        for (var node = 0; node < to.Length; node++)
        {
            to[node] = from[node] + (beta * (to[node] - (omega * last[node])));
        }
    }

    /// <summary>A field over the operator's diagonal, and nothing where there is no equation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Scale(GalerkinOperator3D op, ScalarField3D field, ScalarField3D into)
    {
        var from = field.Values;
        var to = into.Values;

        for (var node = 0; node < to.Length; node++)
        {
            var diagonal = op.Diagonal(node);

            to[node] = diagonal == 0.0 ? 0.0 : from[node] / diagonal;
        }
    }

    /// <summary>Takes a step: the change moves against a direction, and the residual with it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Step(
        ScalarField3D change, ScalarField3D residual, ScalarField3D direction, ScalarField3D applied, double by)
    {
        var moved = change.Values;
        var left = residual.Values;
        var along = direction.Values;
        var image = applied.Values;

        for (var node = 0; node < moved.Length; node++)
        {
            moved[node] -= by * along[node];
            left[node] -= by * image[node];
        }
    }

    /// <summary>The right-hand side's own size, over the nodes that have an equation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static double OfEquations(GalerkinOperator3D op, ScalarField3D rhs)
    {
        var values = rhs.Values;
        var total = 0.0;

        for (var node = 0; node < values.Length; node++)
        {
            if (op.Diagonal(node) != 0.0)
            {
                total += values[node] * values[node];
            }
        }

        return total;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static double Dot(ScalarField3D a, ScalarField3D b)
    {
        var left = a.Values;
        var right = b.Values;
        var total = 0.0;

        for (var node = 0; node < left.Length; node++)
        {
            total += left[node] * right[node];
        }

        return total;
    }
}
