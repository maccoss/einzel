namespace Einzel.Transport.Diffusion;

/// <summary>
/// A beam that keeps arriving: ions added to a density at a steady rate while it is stepped.
/// </summary>
/// <remarks>
/// <para>
/// A density run used to hold only the ions it started with, which is a packet. An instrument
/// that accumulates - a trap filling from a source, the storage half of a tandem mobility
/// tunnel taking ions while the other half is scanned - is fed the whole time, and what it
/// holds at any instant is the rate times the time less what it has lost.
/// </para>
/// <para>
/// <b>The shape is where one ion of the beam appears</b>: a density whose population is one,
/// or less where part of it falls in metal. Each step adds the rate times the step times the
/// shape, so the amount added is exact whatever the step is and conservation holds to
/// rounding: the run's ledger closes on the initial population plus
/// <see cref="DiffusionResult.Injected"/>.
/// </para>
/// </remarks>
/// <param name="Shape">Where one ion appears: a density of population one, on the run's grid.</param>
/// <param name="IonsPerSecond">How many ions arrive each second.</param>
public sealed record DensitySource(DensityField Shape, double IonsPerSecond)
{
    /// <summary>The shape's own population: the part of each arriving ion that lands in the gas.</summary>
    public double Fraction { get; } = Shape.Population();

    /// <summary>Adds what arrives in one step and says how many ions that was.</summary>
    /// <param name="density">The density being stepped, on the shape's grid.</param>
    /// <param name="stepSeconds">The step.</param>
    /// <returns>The ions added.</returns>
    public double AddTo(DensityField density, double stepSeconds)
    {
        ArgumentNullException.ThrowIfNull(density);

        var amount = IonsPerSecond * stepSeconds;

        if (!(amount > 0.0))
        {
            return 0.0;
        }

        var grid = density.Grid;

        for (var j = 0; j < grid.CountY; j++)
        {
            for (var i = 0; i < grid.CountX; i++)
            {
                var value = Shape[i, j];

                if (value != 0.0)
                {
                    density[i, j] += amount * value;
                }
            }
        }

        return amount * Fraction;
    }
}
