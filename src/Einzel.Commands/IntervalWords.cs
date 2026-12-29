namespace Einzel.Commands;

/// <summary>An interval round a value, as a reader sees it.</summary>
/// <remarks>In the window and on a report's page alike.</remarks>
public static class IntervalWords
{
    /// <summary>The interval, from one end to the other or as how far it goes from the value.</summary>
    /// <param name="value">The value it is round.</param>
    /// <param name="lower">Its lower end.</param>
    /// <param name="upper">Its upper end.</param>
    /// <param name="number">How the value beside it is written.</param>
    /// <returns>The words, or null where the interval has no width or is not finite.</returns>
    /// <remarks>
    /// Ends that are written alike say nothing: a flight time good to a part in a billion was "72.4524 to 72.4524", which reads as no
    /// uncertainty at all. How far it goes is given there, to the farther end.
    /// </remarks>
    public static string? Of(double value, double lower, double upper, Func<double, string> number)
    {
        ArgumentNullException.ThrowIfNull(number);

        if (!double.IsFinite(lower) || !double.IsFinite(upper) || upper - lower <= 0.0)
        {
            return null;
        }

        var (from, to) = (number(lower), number(upper));

        return from != to
            ? $"{from} to {to}"
            : "give or take " + Math.Max(Math.Abs(upper - value), Math.Abs(value - lower)).ToString("G2", System.Globalization.CultureInfo.InvariantCulture);
    }
}
