using Einzel.Compute;

namespace Einzel.Fields.Solved;

/// <summary>Solves one small mesh on a card and on the processor, and compares the bits.</summary>
/// <remarks>
/// A device that contracts a product and a sum into one rounding, flushes small numbers to zero, or
/// divides approximately gives a field that looks right and is not the one this engine is validated
/// with. Nothing it reports about itself says which it does; solving something does.
/// </remarks>
internal static class CardCheck
{
    /// <summary>How a card's answer differs from the processor's.</summary>
    /// <param name="card">The card.</param>
    /// <returns>What differed, or null where nothing did.</returns>
    internal static string? Difference(GraphicsCard card)
    {
        var before = CardSolve.ForTest.Value;

        // Its own ledger: these solves are part of no run, and the run that prompted them may yet
        // find the card without room.
        using var apart = ComputeLedger.Open();

        try
        {
            foreach (var galerkin in new[] { false, true })
            {
                var mask = Mesh();
                var source = Source(mask.Grid);

                CardSolve.ForTest.Value = new CardSolve.Forced(null);
                var (reference, expected) = PoissonSolver3D.Solve(mask, 1e-9, 12, source: source, galerkin: galerkin);

                CardSolve.ForTest.Value = new CardSolve.Forced(card);
                var (answer, report) = PoissonSolver3D.Solve(mask, 1e-9, 12, source: source, galerkin: galerkin);

                if (card.Refusal is { } failed)
                {
                    return failed;
                }

                if (report.Device is null)
                {
                    return "it was busy or had no memory free when it was tried";
                }

                if (report.Cycles != expected.Cycles || !Same(reference.Values, answer.Values))
                {
                    return "its arithmetic differs from the processor's";
                }
            }

            return null;
        }
        finally
        {
            CardSolve.ForTest.Value = before;
        }
    }

    /// <summary>Whether two fields are the same to the last bit.</summary>
    /// <param name="a">One.</param>
    /// <param name="b">The other.</param>
    /// <returns>Whether they are.</returns>
    internal static bool Same(ReadOnlySpan<double> a, ReadOnlySpan<double> b) =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(a)
            .SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(b));

    /// <summary>
    /// A mesh with one of everything: three spacings, faces that are held and faces that mirror,
    /// a conductor inside, and surfaces cutting arms of every direction at uneven distances.
    /// </summary>
    /// <returns>The mesh.</returns>
    internal static DirichletMask3D Mesh()
    {
        var grid = new Grid3D(0.0, 0.0, 0.0, 1.1e-3, 0.7e-3, 0.9e-3, 33, 17, 25);
        var cuts = new CutLinks3D(grid);

        var mask = new DirichletMask3D(grid)
        {
            LowerX = EdgeCondition.Neumann,
            UpperY = EdgeCondition.Neumann,
            UpperZ = EdgeCondition.Neumann,
        };

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                mask.Fix(grid.CountX - 1, j, k, 3.7);
            }
        }

        // An ellipsoid of nodes held at a potential, each arm that enters it cut short.
        bool Inside(int i, int j, int k) =>
            Math.Pow((i - 14.3) / 4.2, 2) + Math.Pow((j - 8.1) / 3.1, 2) + Math.Pow((k - 11.6) / 3.7, 2) < 1.0;

        ReadOnlySpan<(int I, int J, int K)> reach = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];

        for (var k = 0; k < grid.CountZ; k++)
        {
            for (var j = 0; j < grid.CountY; j++)
            {
                for (var i = 0; i < grid.CountX - 1; i++)
                {
                    if (Inside(i, j, k))
                    {
                        mask.Fix(i, j, k, 101.3);
                        continue;
                    }

                    for (var arm = 0; arm < reach.Length; arm++)
                    {
                        if (Inside(i + reach[arm].I, j + reach[arm].J, k + reach[arm].K))
                        {
                            cuts.Cut(i, j, k, (Arm3D)arm, 0.07 + (0.9 * Uneven(i, j, k, arm)), 101.3);
                        }
                    }
                }
            }
        }

        mask.Cuts = cuts;

        return mask;
    }

    /// <summary>A source with no pattern the mesh shares.</summary>
    /// <param name="grid">The mesh.</param>
    /// <returns>The source.</returns>
    internal static ScalarField3D Source(Grid3D grid)
    {
        var source = new ScalarField3D(grid);

        for (var node = 0; node < source.Values.Length; node++)
        {
            source.Values[node] = 1e6 * (Uneven(node, 3, 5, 7) - 0.4);
        }

        return source;
    }

    /// <summary>A fraction that looks random and is the same everywhere: no library function in it.</summary>
    private static double Uneven(int i, int j, int k, int arm) =>
        unchecked((uint)((i * 73_856_093) ^ (j * 19_349_663) ^ (k * 83_492_791) ^ (arm * 50_331_653)) % 10_007) / 10_007.0;
}
