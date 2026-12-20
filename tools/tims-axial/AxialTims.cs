namespace TimsAxial;

/// <summary>What one elution gave.</summary>
/// <param name="ReleasedAt">Fraction of the full tunnel voltage at the peak of the arrivals.</param>
/// <param name="ResolvingPower">That voltage over the voltage swept across the peak's half-maximum width.</param>
/// <param name="SpreadPower">The same from the standard deviation, at the mean: less than
/// <paramref name="ResolvingPower"/> for a peak with a tail.</param>
/// <param name="Collected">Fraction of the ions that reached the detector.</param>
internal readonly record struct Elution(double ReleasedAt, double ResolvingPower, double SpreadPower, double Collected);

/// <summary>A tunnel along its axis: nodes, and at each the potential at full voltage, the gas
/// speed, the mobility and the diffusion coefficient. SI throughout.</summary>
internal sealed record Tunnel(double[] X, double[] Potential, double[] Gas, double[] Mobility, double[] Diffusion)
{
    /// <summary>The spacing of the nodes.</summary>
    public double Step => X[1] - X[0];
}

/// <summary>
/// Drift and diffusion along the axis of a trapped ion mobility tunnel while its voltage is
/// ramped to zero. One dimension, because the RF holds the cloud within a third of a millimeter
/// of the axis of an 8 mm bore: what the full two-dimensional engine takes hours over, this
/// takes a second over, and it agrees with it to about a percent on ramps of 32 ms and longer.
/// </summary>
/// <remarks>
/// The flux between nodes is Scharfetter and Gummel's, as in the engine, so the two make the same
/// error on the same mesh. Time is second-order backward differences.
/// </remarks>
internal static class AxialTims
{
    private const double BoltzmannOverCharge = 1.380649e-23 / 1.602176634e-19;

    /// <summary>The Einstein relation.</summary>
    public static double Diffusion(double mobility, double kelvin) => mobility * BoltzmannOverCharge * kelvin;

    private static double Bernoulli(double x) =>
        Math.Abs(x) < 1e-5 ? 1 - (x / 2) + (x * x / 12) : x > 700 ? 0 : x / (Math.Exp(x) - 1);

    /// <summary>
    /// The field on the axis of a bore whose wall holds the field given: each spatial frequency k
    /// reaches the axis as 1 / I0(k a), which is what rounds the edges of a short plateau.
    /// </summary>
    public static double[] OnAxis(double[] wall, double step, double bore)
    {
        // The kernel (1/pi) integral cos(k d) / I0(k a) dk, tabulated once per distance.
        var reach = (int)Math.Ceiling(6 * bore / step);
        var kernel = new double[reach + 1];
        const int K = 800;
        var dk = 30 / bore / K;
        for (var d = 0; d <= reach; d++)
        {
            var sum = 0.5;
            for (var i = 1; i <= K; i++)
            {
                sum += Math.Cos(i * dk * d * step) / BesselI0(i * dk * bore);
            }

            kernel[d] = sum * dk / Math.PI * step;
        }

        var axis = new double[wall.Length];
        for (var i = 0; i < wall.Length; i++)
        {
            for (var j = Math.Max(0, i - reach); j <= Math.Min(wall.Length - 1, i + reach); j++)
            {
                axis[i] += kernel[Math.Abs(i - j)] * wall[j];
            }
        }

        return axis;
    }

    private static double BesselI0(double x)
    {
        double term = 1, sum = 1;
        for (var n = 1; n < 200 && term > 1e-16 * sum; n++)
        {
            term *= x * x / (4.0 * n * n);
            sum += term;
        }

        return sum;
    }

    /// <summary>The potential whose gradient is the field, zero at the first node.</summary>
    public static double[] Potential(double[] field, double step)
    {
        var phi = new double[field.Length];
        for (var i = 1; i < phi.Length; i++)
        {
            phi[i] = phi[i - 1] + ((field[i] + field[i - 1]) / 2 * step);
        }

        return phi;
    }

    /// <summary>Holds the packet at full voltage, then walks the voltage to zero.</summary>
    public static Elution Elute(Tunnel t, double rampSeconds, double timeStep, double start, double spread, double holdSeconds = 3e-4)
    {
        var n = t.X.Length;
        var h = t.Step;
        var forward = new double[n + 1];
        var back = new double[n + 1];
        var now = new double[n];
        for (var i = 0; i < n; i++)
        {
            now[i] = Math.Exp(-0.5 * Math.Pow((t.X[i] - start) / spread, 2));
        }

        var total = now.Sum();
        for (var i = 0; i < n; i++)
        {
            now[i] /= total;
        }

        var old = (double[])now.Clone();
        var carry = new double[n];
        var right = new double[n];
        var steps = (int)Math.Ceiling((holdSeconds + rampSeconds) / timeStep);
        var arrivals = new double[steps + 1];
        double Voltage(double time) => Math.Clamp(1 - ((time - holdSeconds) / rampSeconds), 0, 1);

        for (var k = 1; k <= steps; k++)
        {
            var volts = Voltage(k * timeStep);
            for (var f = 1; f < n; f++)
            {
                var d = (t.Diffusion[f - 1] + t.Diffusion[f]) / 2;
                var v = ((t.Gas[f - 1] + t.Gas[f]) / 2)
                    + ((t.Mobility[f - 1] + t.Mobility[f]) / 2 * volts * (t.Potential[f - 1] - t.Potential[f]) / h);
                forward[f] = d / (h * h) * Bernoulli(-v * h / d);
                back[f] = d / (h * h) * Bernoulli(v * h / d);
            }

            // Both ends are open and nothing comes back through them.
            var last = t.Gas[n - 1] + (t.Mobility[n - 1] * volts * (t.Potential[n - 2] - t.Potential[n - 1]) / h);
            forward[n] = t.Diffusion[n - 1] / (h * h) * Bernoulli(-last * h / t.Diffusion[n - 1]);
            back[0] = t.Diffusion[0] / (h * h) * Bernoulli(t.Gas[0] * h / t.Diffusion[0]);

            var weight = k == 1 ? 1.0 : 1.5;
            double cp = 0, dp = 0;
            for (var i = 0; i < n; i++)
            {
                var source = k == 1 ? now[i] : (2 * now[i]) - (0.5 * old[i]);
                var below = i > 0 ? -timeStep * forward[i] : 0;
                var above = i < n - 1 ? -timeStep * back[i + 1] : 0;
                var pivot = weight + (timeStep * (forward[i + 1] + back[i])) - (below * cp);
                cp = carry[i] = above / pivot;
                dp = right[i] = (source - (below * dp)) / pivot;
            }

            var next = old;
            next[n - 1] = right[n - 1];
            for (var i = n - 2; i >= 0; i--)
            {
                next[i] = right[i] - (carry[i] * next[i + 1]);
            }

            old = now;
            now = next;
            arrivals[k] = forward[n] * now[n - 1] * timeStep;
        }

        var peak = Array.IndexOf(arrivals, arrivals.Max());
        var half = arrivals[peak] / 2;
        int lo = peak, hi = peak;
        while (lo > 0 && arrivals[lo] > half)
        {
            lo--;
        }

        while (hi < steps && arrivals[hi] > half)
        {
            hi++;
        }

        var from = lo + ((half - arrivals[lo]) / (arrivals[lo + 1] - arrivals[lo]));
        var to = hi - ((half - arrivals[hi]) / (arrivals[hi - 1] - arrivals[hi]));
        var at = Voltage(peak * timeStep);
        var all = arrivals.Sum();
        var mean = arrivals.Select((a, k) => a * k).Sum() / all * timeStep;
        var deviation = Math.Sqrt(arrivals.Select((a, k) => a * Math.Pow((k * timeStep) - mean, 2)).Sum() / all);
        return new Elution(
            at, at / ((to - from) * timeStep / rampSeconds), Voltage(mean) / (2.354820045 * deviation / rampSeconds), all);
    }

    /// <summary>
    /// The resolving power of a ramp so slow that the ions leak over the top of the field's
    /// barrier at its steady rate: no time stepping, only the escape time from a well, integrated
    /// as the voltage falls. Uses a Gaussian of the same standard deviation for the width.
    /// </summary>
    public static double EscapeLimit(Tunnel t, double rampSeconds)
    {
        const int Voltages = 4201;
        var h = t.Step;
        var n = t.X.Length;
        var bottom = 1;
        var kT = t.Diffusion[0] / t.Mobility[0];
        var drag = Potential([.. t.Gas.Zip(t.Mobility, (v, k) => v / k)], h);
        double survived = 1, rate = 0, w = 0, m = 0, q = 0;
        for (var i = 0; i < Voltages; i++)
        {
            var volts = 1 - (0.7 * i / (Voltages - 1));
            var u = new double[n];
            for (var j = 0; j < n; j++)
            {
                u[j] = ((volts * t.Potential[j]) - drag[j]) / kT;
            }

            // The bottom of the well is the first place the energy turns uphill. Once nothing does,
            // the ions cross from where it last was, and the same integral is their transit time.
            for (var j = 1; j < n - 1; j++)
            {
                if (u[j + 1] > u[j] && t.X[j] > 0.002)
                {
                    bottom = j;
                    break;
                }
            }

            // log of the sum of exp(-u) up to each node, then the escape time's outer sum
            double logged = double.NegativeInfinity, time = 0;
            for (var j = 0; j < n; j++)
            {
                var (a, b) = logged > -u[j] ? (logged, -u[j]) : (-u[j], logged);
                logged = a + Math.Log(1 + Math.Exp(b - a));
                if (j >= bottom)
                {
                    time += Math.Exp(Math.Min(u[j] + logged, 600)) / t.Diffusion[j] * h * h;
                }
            }

            var next = 1 / time;
            if (i > 0)
            {
                var slice = 0.7 / (Voltages - 1);
                var after = survived * Math.Exp(-(rate + next) / 2 * slice * rampSeconds);
                var middle = volts + (slice / 2);
                w += survived - after;
                m += (survived - after) * middle;
                q += (survived - after) * middle * middle;
                survived = after;
            }

            if (survived < 1e-12)
            {
                break;
            }

            rate = next;
        }

        var mean = m / w;
        return mean / (2.354820045 * Math.Sqrt((q / w) - (mean * mean)));
    }
}
