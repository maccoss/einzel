namespace Einzel.Core.Numerics;

/// <summary>Draws from the standard normal distribution.</summary>
public static class NormalDeviate
{
    /// <summary>A standard normal deviate, by the polar Box-Muller method.</summary>
    /// <param name="random">Where the uniform draws come from; two for each pair tried.</param>
    /// <returns>The deviate.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="random"/> is null.</exception>
    public static double Next(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);

        double u, v, s;

        do
        {
            u = (2.0 * random.NextDouble()) - 1.0;
            v = (2.0 * random.NextDouble()) - 1.0;
            s = (u * u) + (v * v);
        }
        while (s is <= 0.0 or >= 1.0);

        return u * Math.Sqrt(-2.0 * Math.Log(s) / s);
    }
}
