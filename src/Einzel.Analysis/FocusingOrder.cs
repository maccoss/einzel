namespace Einzel.Analysis;

/// <summary>
/// The energy-focusing behaviour of an analyzer, as the coefficients of its
/// flight time expanded in fractional energy offset.
/// </summary>
/// <param name="Coefficients">
/// The relative coefficients c1, c2, c3 ... in
/// T(d)/T0 = 1 + c1 d + c2 d^2 + c3 d^3 + ..., where d is the fractional energy
/// offset from nominal.
/// </param>
/// <param name="BindingOrder">
/// The lowest order whose coefficient has not been cancelled by the design. One
/// for an uncompensated analyzer, two for a single-stage mirror at its focus,
/// three for a two-stage mirror at second-order focus.
/// </param>
/// <param name="NominalFlightTime">Flight time at nominal energy, in seconds.</param>
/// <param name="ResidualOfFit">
/// Root-mean-square residual of the fit, relative to the nominal flight time.
/// Large means the expansion did not capture the behaviour and the reported
/// order should not be believed.
/// </param>
/// <param name="StandardErrors">
/// One standard error per coefficient, in the same order. Every flight time is taken
/// to carry independent noise of one size, the nominal's included, so a target
/// T_r/T0 - 1 carries eta_r - eta_0: variance twice the noise's and every pair
/// sharing the nominal's. The covariance is s^2 A D A^T, with A the least-squares
/// map from targets to coefficients and D that correlation (zero on the nominal's
/// own row, whose target is zero by construction); s^2 is the residual sum of
/// squares over its own expectation per unit noise, tr((I - XA) D), so it is
/// unbiased under that model. Treating T0 as exact - the first version of this -
/// read c2's error at under half its scatter when the nominal was as noisy as the
/// rest. Positive infinity for every coefficient where the scan cannot separate
/// them (two columns of powers proportional, as with offsets of only +/- one value
/// and zero); not a number where no degrees of freedom are left.
/// </param>
/// <param name="DegreesOfFreedom">
/// Samples less one (the nominal fixes T0) less the coefficients fitted: what a
/// confidence half-width built from <paramref name="StandardErrors"/> takes its
/// Student t factor at. At the five-sample minimum of a cubic it is one.
/// </param>
public sealed record FocusingOrder(
    IReadOnlyList<double> Coefficients,
    int BindingOrder,
    double NominalFlightTime,
    double ResidualOfFit,
    IReadOnlyList<double> StandardErrors,
    int DegreesOfFreedom)
{
    /// <summary>
    /// The half-width of a two-sided interval at <paramref name="confidence"/> for one
    /// coefficient: its standard error times Student's t at
    /// <see cref="DegreesOfFreedom"/>.
    /// </summary>
    /// <param name="index">Zero for c1.</param>
    /// <param name="confidence">In (0, 1); 0.68 is this surface's convention.</param>
    /// <returns>
    /// The half-width, or not a number where there is none to give: no degrees of
    /// freedom, or a coefficient the scan cannot determine.
    /// </returns>
    public double HalfWidth(int index, double confidence)
    {
        var error = StandardErrors[index];

        return DegreesOfFreedom < 1 || !double.IsFinite(error)
            ? double.NaN
            : error * StudentT.TwoSidedCritical(confidence, DegreesOfFreedom);
    }
}

/// <summary>
/// Recovers the focusing order of an analyzer from an energy scan.
/// </summary>
/// <remarks>
/// <para>
/// Spec section 12 asks for "time-of-flight focusing order: coefficients reported
/// so the binding aberration order is visible". Visible is the operative word. A
/// resolving power on its own says an analyzer is good or bad; the coefficients
/// say which term is responsible, and therefore whether the fix is a longer
/// flight path, a different mirror, or a narrower energy acceptance.
/// </para>
/// <para>
/// The distinction has direct consequences for the companion memo's analyzer. A
/// single-stage mirror at its first-order focus has c1 = 0 and c2 of order one
/// half, so its resolving power falls as the square of the energy spread; a
/// two-stage mirror cancels c2 as well, and its resolving power falls only as the
/// cube. Across the plus or minus 3 to 5 percent acceptance the memo asks for,
/// that is the difference between reaching 20,000 and falling well short of it.
/// </para>
/// </remarks>
public static class FocusingAnalysis
{
    /// <summary>Fits the flight time against fractional energy offset.</summary>
    /// <param name="samples">
    /// Energy offset and flight time pairs. Must include a point at or near zero
    /// offset and span both signs.
    /// </param>
    /// <param name="maximumOrder">Highest power to fit. Three is usually enough.</param>
    /// <param name="cancellationThreshold">
    /// A coefficient smaller than this is treated as cancelled by design rather
    /// than merely small.
    /// </param>
    /// <returns>The focusing coefficients and the binding order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is null.</exception>
    /// <exception cref="ArgumentException">Too few samples to fit the requested order.</exception>
    public static FocusingOrder Fit(
        IReadOnlyList<(double EnergyFraction, double FlightTime)> samples,
        int maximumOrder = 3,
        double cancellationThreshold = 1e-3)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumOrder, 1);

        if (samples.Count < maximumOrder + 1)
        {
            throw new ArgumentException(
                $"fitting to order {maximumOrder} needs at least {maximumOrder + 1} samples, "
                + $"but {samples.Count} were supplied",
                nameof(samples));
        }

        // The nominal is the sample closest to zero offset.
        var nominal = samples.MinBy(s => Math.Abs(s.EnergyFraction));
        var t0 = nominal.FlightTime;

        if (t0 <= 0.0)
        {
            throw new ArgumentException("the nominal flight time must be positive", nameof(samples));
        }

        // Least squares on the relative departure, with no constant term: the
        // curve passes through (0, 0) by construction.
        var rows = samples.Count;
        var columns = maximumOrder;

        var design = new double[rows, columns];
        var target = new double[rows];

        for (var r = 0; r < rows; r++)
        {
            var delta = samples[r].EnergyFraction;
            target[r] = (samples[r].FlightTime / t0) - 1.0;

            var power = delta;

            for (var c = 0; c < columns; c++)
            {
                design[r, c] = power;
                power *= delta;
            }
        }

        var coefficients = SolveLeastSquares(design, target, rows, columns);

        var residual = 0.0;

        for (var r = 0; r < rows; r++)
        {
            var predicted = 0.0;
            var power = samples[r].EnergyFraction;

            for (var c = 0; c < columns; c++)
            {
                predicted += coefficients[c] * power;
                power *= samples[r].EnergyFraction;
            }

            var difference = predicted - target[r];
            residual += difference * difference;
        }

        var nominalRow = -1;

        for (var r = 0; r < rows && nominalRow < 0; r++)
        {
            if (samples[r] == nominal)
            {
                nominalRow = r;
            }
        }

        var degreesOfFreedom = rows - 1 - columns;
        var errors = StandardErrorsOf(design, target, coefficients, rows, columns, nominalRow);

        residual = Math.Sqrt(residual / rows);

        var binding = columns + 1;

        for (var c = 0; c < columns; c++)
        {
            if (Math.Abs(coefficients[c]) > cancellationThreshold)
            {
                binding = c + 1;
                break;
            }
        }

        return new FocusingOrder(coefficients, binding, t0, residual, errors, degreesOfFreedom);
    }

    /// <summary>
    /// The standard errors described on <see cref="FocusingOrder.StandardErrors"/>.
    /// </summary>
    private static double[] StandardErrorsOf(
        double[,] design, double[] target, double[] coefficients, int rows, int columns, int nominalRow)
    {
        var errors = new double[columns];
        var inverse = InverseOfNormal(design, rows, columns);

        if (inverse is null)
        {
            Array.Fill(errors, double.PositiveInfinity);
            return errors;
        }

        // D: the targets' noise correlation per unit noise variance.
        double Correlation(int i, int j) =>
            i == nominalRow || j == nominalRow ? 0.0 : (i == j ? 2.0 : 1.0);

        // A = (X^T X)^-1 X^T, columns by rows.
        var map = new double[columns, rows];

        for (var k = 0; k < columns; k++)
        {
            for (var r = 0; r < rows; r++)
            {
                var sum = 0.0;

                for (var j = 0; j < columns; j++)
                {
                    sum += inverse[k, j] * design[r, j];
                }

                map[k, r] = sum;
            }
        }

        // tr((I - X A) D) and the residual sum of squares.
        var expected = 0.0;
        var squares = 0.0;

        for (var i = 0; i < rows; i++)
        {
            var predicted = 0.0;

            for (var k = 0; k < columns; k++)
            {
                predicted += design[i, k] * coefficients[k];
            }

            squares += (target[i] - predicted) * (target[i] - predicted);
            expected += Correlation(i, i);

            for (var j = 0; j < rows; j++)
            {
                var hat = 0.0;

                for (var k = 0; k < columns; k++)
                {
                    hat += design[i, k] * map[k, j];
                }

                expected -= hat * Correlation(j, i);
            }
        }

        var variance = expected > 1e-12 ? squares / expected : double.NaN;

        for (var k = 0; k < columns; k++)
        {
            var sum = 0.0;

            for (var i = 0; i < rows; i++)
            {
                for (var j = 0; j < rows; j++)
                {
                    sum += map[k, i] * Correlation(i, j) * map[k, j];
                }
            }

            errors[k] = Math.Sqrt(variance * Math.Max(sum, 0.0));
        }

        return errors;
    }

    /// <summary>
    /// (X^T X)^-1, or null where the columns are linearly dependent.
    /// </summary>
    /// <remarks>
    /// The columns are scaled to unit norm first, so the test for dependence is
    /// relative: a pivot below 1e-10 of a unit diagonal is a correlation within 1e-10
    /// of one. An absolute threshold - the first version's 1e-300 - let a dependent
    /// pair through as a tiny pivot made of rounding, and the coefficients on that
    /// pair came back with finite errors on numbers the scan never determined. Which
    /// coefficients a dependence touches is not worked out: all of them are refused,
    /// the side that cannot understate.
    /// </remarks>
    private static double[,]? InverseOfNormal(double[,] design, int rows, int columns)
    {
        var scale = new double[columns];

        for (var j = 0; j < columns; j++)
        {
            var sum = 0.0;

            for (var r = 0; r < rows; r++)
            {
                sum += design[r, j] * design[r, j];
            }

            if (!(sum > 0.0))
            {
                return null;
            }

            scale[j] = Math.Sqrt(sum);
        }

        var work = new double[columns, 2 * columns];

        for (var i = 0; i < columns; i++)
        {
            for (var j = 0; j < columns; j++)
            {
                var sum = 0.0;

                for (var r = 0; r < rows; r++)
                {
                    sum += design[r, i] * design[r, j];
                }

                work[i, j] = sum / (scale[i] * scale[j]);
            }

            work[i, columns + i] = 1.0;
        }

        for (var pivot = 0; pivot < columns; pivot++)
        {
            var best = pivot;

            for (var r = pivot + 1; r < columns; r++)
            {
                if (Math.Abs(work[r, pivot]) > Math.Abs(work[best, pivot]))
                {
                    best = r;
                }
            }

            if (best != pivot)
            {
                for (var c = 0; c < 2 * columns; c++)
                {
                    (work[pivot, c], work[best, c]) = (work[best, c], work[pivot, c]);
                }
            }

            var diagonal = work[pivot, pivot];

            if (Math.Abs(diagonal) < 1e-10)
            {
                return null;
            }

            for (var c = 0; c < 2 * columns; c++)
            {
                work[pivot, c] /= diagonal;
            }

            for (var r = 0; r < columns; r++)
            {
                if (r == pivot)
                {
                    continue;
                }

                var factor = work[r, pivot];

                for (var c = 0; c < 2 * columns; c++)
                {
                    work[r, c] -= factor * work[pivot, c];
                }
            }
        }

        var inverse = new double[columns, columns];

        for (var i = 0; i < columns; i++)
        {
            for (var j = 0; j < columns; j++)
            {
                inverse[i, j] = work[i, columns + j] / (scale[i] * scale[j]);
            }
        }

        return inverse;
    }

    /// <summary>
    /// Normal equations with Gaussian elimination and partial pivoting.
    /// </summary>
    /// <remarks>
    /// The normal equations square the condition number, which for a Vandermonde
    /// design is already poor. It is adequate here because the fit is to third
    /// order over offsets of a few percent, where the columns are well separated;
    /// a fit to higher order, or over a narrower span, would want a QR
    /// factorisation instead.
    /// </remarks>
    private static double[] SolveLeastSquares(double[,] design, double[] target, int rows, int columns)
    {
        var normal = new double[columns, columns + 1];

        for (var i = 0; i < columns; i++)
        {
            for (var j = 0; j < columns; j++)
            {
                var sum = 0.0;

                for (var r = 0; r < rows; r++)
                {
                    sum += design[r, i] * design[r, j];
                }

                normal[i, j] = sum;
            }

            var rhs = 0.0;

            for (var r = 0; r < rows; r++)
            {
                rhs += design[r, i] * target[r];
            }

            normal[i, columns] = rhs;
        }

        for (var pivot = 0; pivot < columns; pivot++)
        {
            var best = pivot;

            for (var r = pivot + 1; r < columns; r++)
            {
                if (Math.Abs(normal[r, pivot]) > Math.Abs(normal[best, pivot]))
                {
                    best = r;
                }
            }

            if (best != pivot)
            {
                for (var c = 0; c <= columns; c++)
                {
                    (normal[pivot, c], normal[best, c]) = (normal[best, c], normal[pivot, c]);
                }
            }

            var diagonal = normal[pivot, pivot];

            if (Math.Abs(diagonal) < 1e-300)
            {
                continue;
            }

            for (var r = pivot + 1; r < columns; r++)
            {
                var factor = normal[r, pivot] / diagonal;

                for (var c = pivot; c <= columns; c++)
                {
                    normal[r, c] -= factor * normal[pivot, c];
                }
            }
        }

        var solution = new double[columns];

        for (var r = columns - 1; r >= 0; r--)
        {
            var sum = normal[r, columns];

            for (var c = r + 1; c < columns; c++)
            {
                sum -= normal[r, c] * solution[c];
            }

            solution[r] = Math.Abs(normal[r, r]) < 1e-300 ? 0.0 : sum / normal[r, r];
        }

        return solution;
    }
}
