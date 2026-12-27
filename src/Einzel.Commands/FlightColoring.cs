using System.Globalization;

namespace Einzel.Commands;

/// <summary>What the colors of the flights, and of the ions played along them, stand for.</summary>
public enum FlightColoring
{
    /// <summary>Kinetic energy, on one scale over the whole bundle.</summary>
    Energy,

    /// <summary>Mass-to-charge ratio, a color for each value in the picture.</summary>
    MassToCharge,

    /// <summary>How the flight ended, in the colors of the marks where flights stop.</summary>
    Fate,
}

/// <summary>The colors of the flights by something other than their energy, and what each color means.</summary>
/// <remarks>
/// <para>
/// One place for the window, a still and a film, and for the lines, the played ions and the key: a
/// key that worked its colors out for itself could name one the picture does not use.
/// </para>
/// <para>
/// <b>Mass-to-charge is spaced by order and not by value.</b> Isotopes a dalton apart beside an ion a
/// thousand daltons away would all but share a color on a scale of values, and telling them apart is
/// what the coloring is for. The ramp still runs from the lightest ion to the heaviest, and the key
/// gives each value.
/// </para>
/// </remarks>
public static class FlightColors
{
    /// <summary>The choices as <c>--color-ions</c> spells them, in the order of <see cref="FlightColoring"/>.</summary>
    public static readonly IReadOnlyList<string> Spellings = ["energy", "mz", "fate"];

    /// <summary>A choice as <c>--color-ions</c> spells it.</summary>
    /// <param name="by">The choice.</param>
    /// <returns>One of <see cref="Spellings"/>.</returns>
    public static string Spelling(FlightColoring by) => Spellings[(int)by];

    /// <summary>The color of each flight, in the order of the bundle.</summary>
    /// <param name="outcome">The bundle.</param>
    /// <param name="by">What the colors stand for.</param>
    /// <returns>One color for each trajectory; null for energy, which changes along a flight.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="outcome"/> is null.</exception>
    public static IReadOnlyList<(double R, double G, double B)>? Of(ViewportOutcome outcome, FlightColoring by)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        return Painter(outcome.Trajectories, by) is { } paint ? [.. outcome.Trajectories.Select(paint)] : null;
    }

    /// <summary>What gives a flight of a bundle its color; null for energy, which changes along a flight.</summary>
    /// <param name="bundle">Every flight, those not drawn as well: a color is an ion's place among all of them.</param>
    /// <param name="by">What the colors stand for.</param>
    internal static Func<TrajectoryPath, (double R, double G, double B)>? Painter(IReadOnlyList<TrajectoryPath> bundle, FlightColoring by)
    {
        switch (by)
        {
            case FlightColoring.Fate:
                return path => OfEnd(path.End);

            case FlightColoring.MassToCharge:
                var ratios = Ratios(bundle);

                return path => Step(ratios, path.MassToChargeDa);

            default:
                return null;
        }
    }

    /// <summary>The color of a flight's end, which is that of the mark where it stopped.</summary>
    /// <param name="end">How it ended.</param>
    /// <returns>Red, green and blue, zero to one.</returns>
    public static (double R, double G, double B) OfEnd(PathEnd end) => end switch
    {
        PathEnd.Arrived => ViewportPicture.Arrived,
        PathEnd.Lost => ViewportPicture.Lost,
        _ => ViewportPicture.Unfinished,
    };

    /// <summary>The color of a flight where metal hides it.</summary>
    /// <remarks>
    /// As bright as its hue goes and three tenths of the way to white: pale enough to show on dark metal and
    /// not to be taken for the flight itself, and with enough of the hue left to say which color it is.
    /// </remarks>
    /// <param name="color">The flight's own color.</param>
    /// <param name="by">What the flights are colored by.</param>
    /// <returns>Red, green and blue, zero to one: <see cref="ViewportPicture.ThroughMetal"/> for energy.</returns>
    public static (double R, double G, double B) BehindMetal((double R, double G, double B) color, FlightColoring by)
    {
        var most = Math.Max(color.R, Math.Max(color.G, color.B));

        if (by == FlightColoring.Energy || most <= 0.0)
        {
            return ViewportPicture.ThroughMetal;
        }

        double Pale(double channel) => 0.3 + (0.7 * channel / most);

        return (Pale(color.R), Pale(color.G), Pale(color.B));
    }

    /// <summary>What each color of a bundle colored by mass-to-charge means, lightest ion first.</summary>
    /// <param name="outcome">What is on screen, or null when nothing is.</param>
    /// <param name="by">What the flights are colored by.</param>
    /// <returns>
    /// An entry for each mass-to-charge in the picture, with the names the model gives the ions that have
    /// it; empty for the other choices, whose key is a scale or the key to the stop marks.
    /// </returns>
    public static IReadOnlyList<ViewportPicture.StopKeyEntry> Key(ViewportOutcome? outcome, FlightColoring by) =>
        outcome is null || by != FlightColoring.MassToCharge ? [] : RatioKey(outcome.Trajectories);

    /// <summary>What each color of a bundle colored by mass-to-charge means, lightest ion first.</summary>
    internal static IReadOnlyList<ViewportPicture.StopKeyEntry> RatioKey(IReadOnlyList<TrajectoryPath> bundle)
    {
        var ratios = Ratios(bundle);

        return
        [
            .. ratios.Select(ratio =>
            {
                var of = bundle.Where(path => path.MassToChargeDa == ratio).ToList();
                var names = of.Select(path => path.Species).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
                var (r, g, b) = Step(ratios, ratio);

                return new ViewportPicture.StopKeyEntry(
                    ratio.ToString("G7", CultureInfo.InvariantCulture) + (names.Count > 0 ? $" ({string.Join(", ", names)})" : string.Empty),
                    r, g, b, of.Count);
            }),
        ];
    }

    private static List<double> Ratios(IReadOnlyList<TrajectoryPath> bundle) =>
        [.. bundle.Select(path => path.MassToChargeDa).OfType<double>().Distinct().Order()];

    private static (double R, double G, double B) Step(List<double> ratios, double? ratio) =>
        ratio is { } known && ratios.Count > 1
            ? ColorRamp.At(ratios.IndexOf(known) / (ratios.Count - 1.0))
            : ColorRamp.At(0.5);
}
