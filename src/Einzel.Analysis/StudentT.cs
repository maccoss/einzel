namespace Einzel.Analysis;

/// <summary>
/// Student's t distribution, for turning a standard error estimated from few residual
/// degrees of freedom into a confidence half-width.
/// </summary>
/// <remarks>
/// One estimated standard error is a 68% half-width only when the residual variance is
/// known; estimated from one degree of freedom, plus or minus one standard error covers
/// half the time. The critical value is the factor that restores the stated level.
/// </remarks>
public static class StudentT
{
    /// <summary>The cumulative probability P(T &lt;= t) at <paramref name="degreesOfFreedom"/>.</summary>
    /// <param name="t">The point.</param>
    /// <param name="degreesOfFreedom">Positive; need not be whole.</param>
    /// <returns>A probability in [0, 1].</returns>
    public static double Cdf(double t, double degreesOfFreedom)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(degreesOfFreedom);

        if (double.IsPositiveInfinity(t))
        {
            return 1.0;
        }

        if (double.IsNegativeInfinity(t))
        {
            return 0.0;
        }

        var x = degreesOfFreedom / (degreesOfFreedom + (t * t));
        var tail = 0.5 * RegularizedIncompleteBeta(x, degreesOfFreedom / 2.0, 0.5);

        return t >= 0.0 ? 1.0 - tail : tail;
    }

    /// <summary>
    /// The half-width factor for a two-sided interval at <paramref name="confidence"/>:
    /// the t with P(|T| &lt;= t) equal to it.
    /// </summary>
    /// <param name="confidence">In (0, 1).</param>
    /// <param name="degreesOfFreedom">Positive.</param>
    /// <returns>The critical value, found by bisection on <see cref="Cdf"/>.</returns>
    public static double TwoSidedCritical(double confidence, double degreesOfFreedom)
    {
        if (!(confidence > 0.0 && confidence < 1.0))
        {
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "a confidence is in (0, 1)");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(degreesOfFreedom);

        var target = 0.5 + (confidence / 2.0);
        var low = 0.0;
        var high = 1.0;

        while (Cdf(high, degreesOfFreedom) < target)
        {
            high *= 2.0;
        }

        for (var i = 0; i < 200 && high - low > 1e-14 * high; i++)
        {
            var middle = 0.5 * (low + high);

            if (Cdf(middle, degreesOfFreedom) < target)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return 0.5 * (low + high);
    }

    /// <summary>I_x(a, b), by the continued fraction (Lentz), using the symmetry for convergence.</summary>
    private static double RegularizedIncompleteBeta(double x, double a, double b)
    {
        if (x <= 0.0)
        {
            return 0.0;
        }

        if (x >= 1.0)
        {
            return 1.0;
        }

        var front = Math.Exp(
            LogGamma(a + b) - LogGamma(a) - LogGamma(b) + (a * Math.Log(x)) + (b * Math.Log(1.0 - x)));

        return x < (a + 1.0) / (a + b + 2.0)
            ? front * ContinuedFraction(x, a, b) / a
            : 1.0 - (front * ContinuedFraction(1.0 - x, b, a) / b);
    }

    private static double ContinuedFraction(double x, double a, double b)
    {
        const double Tiny = 1e-300;
        var c = 1.0;
        var d = 1.0 - ((a + b) * x / (a + 1.0));
        d = Math.Abs(d) < Tiny ? Tiny : d;
        d = 1.0 / d;
        var h = d;

        for (var m = 1; m <= 500; m++)
        {
            var m2 = 2 * m;
            var aa = m * (b - m) * x / ((a + m2 - 1.0) * (a + m2));
            d = 1.0 + (aa * d);
            d = Math.Abs(d) < Tiny ? Tiny : d;
            c = 1.0 + (aa / c);
            c = Math.Abs(c) < Tiny ? Tiny : c;
            d = 1.0 / d;
            h *= d * c;

            aa = -(a + m) * (a + b + m) * x / ((a + m2) * (a + m2 + 1.0));
            d = 1.0 + (aa * d);
            d = Math.Abs(d) < Tiny ? Tiny : d;
            c = 1.0 + (aa / c);
            c = Math.Abs(c) < Tiny ? Tiny : c;
            d = 1.0 / d;
            var step = d * c;
            h *= step;

            if (Math.Abs(step - 1.0) < 1e-15)
            {
                break;
            }
        }

        return h;
    }

    private static readonly double[] Lanczos =
    [
        0.99999999999980993, 676.5203681218851, -1259.1392167224028,
        771.32342877765313, -176.61502916214059, 12.507343278686905,
        -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
    ];

    /// <summary>ln Gamma(z) for z &gt; 0, Lanczos (g = 7, nine terms), good to about 1e-15.</summary>
    private static double LogGamma(double z)
    {
        var coefficients = Lanczos;

        if (z < 0.5)
        {
            return Math.Log(Math.PI / Math.Abs(Math.Sin(Math.PI * z))) - LogGamma(1.0 - z);
        }

        z -= 1.0;
        var sum = coefficients[0];

        for (var i = 1; i < coefficients.Length; i++)
        {
            sum += coefficients[i] / (z + i);
        }

        var t = z + 7.5;
        return (0.5 * Math.Log(2.0 * Math.PI)) + ((z + 0.5) * Math.Log(t)) - t + Math.Log(sum);
    }
}
