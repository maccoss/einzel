using Avalonia.Media;
using Einzel.Commands;

namespace Einzel.Shell;

/// <summary>One row of the viewport's legend, ready to bind.</summary>
/// <remarks>
/// <para>
/// <b>A binding adapter and nothing more.</b> What the legend says — which scales exist,
/// what each one's ends are, and which ramp it is on — is
/// <see cref="ViewportPicture.Scales"/>'s decision, taken in the command layer where it can
/// be checked without a window and where <c>einzel render still</c> can reach the same
/// answer. This turns one of those into a label, two numbers and a brush.
/// </para>
/// <para>
/// <b>The swatch is sampled rather than approximated by two stops.</b> Viridis is not a
/// linear interpolation between its ends — that is the whole reason it is used, since its
/// lightness rises monotonically where a two-stop gradient between dark blue and yellow
/// does not — so a legend drawn from the ends alone would show a ramp the picture is not
/// painted with.
/// </para>
/// </remarks>
public sealed class LegendRow
{
    /// <summary>How many stops the swatch gradient is sampled at.</summary>
    /// <remarks>
    /// Enough that the sampling is invisible at the eleven pixels the bar is tall, and few
    /// enough that building one costs nothing. The ramps are smooth, so this is about the
    /// eye rather than about accuracy.
    /// </remarks>
    private const int Stops = 32;

    /// <summary>Builds a row from a scale the picture is drawn on.</summary>
    /// <param name="scale">One of <see cref="ViewportPicture.Scales"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="scale"/> is null.</exception>
    public LegendRow(ColorScale scale)
    {
        ArgumentNullException.ThrowIfNull(scale);

        Quantity = scale.Quantity;

        // A bent scale is a different statement from a straight one with the same ends: the
        // middle of the swatch is no longer the middle of the range. Said on the row, with
        // the knee, rather than left to be inferred from contours bunched near ground.
        Note = scale.Strength
            ? $"logarithmic, {ViewportCut.StrengthDecades:G} decades; a field stronger than {ScaleText.One(scale.High)} {scale.Unit} is drawn at the dark end"
            : scale.Knee is { } knee
            ? $"arcsinh scale: linear within about ±{ScaleText.One(knee)} {scale.Unit}, logarithmic beyond"
            : string.Empty;

        if (scale.IsSingleValue)
        {
            // One value, drawn in the one color every path is painted with: a gradient here
            // would state a range nothing in the picture is drawn over.
            Low = string.Empty;
            High = ScaleText.One(scale.Low) + " " + scale.Unit;
            Swatch = Solid(Ramp(scale));
        }
        else
        {
            // A logarithmic scale's ends are each written at their own size: the low end of a strength
            // scale is a thousandth of the high one and would read as nothing on the high end's terms.
            var (low, high) = scale.Strength
                ? (ScaleText.One(scale.Low), ScaleText.One(scale.High))
                : ScaleText.Ends(scale.Low, scale.High);

            Low = low;
            High = high + " " + scale.Unit;
            Swatch = Gradient(Ramp(scale));
        }
    }

    /// <summary>The rows the legend shows for a picture, and none for no picture.</summary>
    /// <param name="outcome">What is on screen, or null when the viewport is empty.</param>
    /// <param name="cut">The plane it is cut open on, or null.</param>
    /// <param name="coloredBy">What the flights are colored by.</param>
    /// <returns>One row per scale <see cref="ViewportPicture.Scales"/> states.</returns>
    /// <remarks>
    /// The one path every change of picture goes through - a draw, a watched frame, a cleared
    /// viewport - so a legend cannot outlive the picture it described.
    /// </remarks>
    public static IReadOnlyList<LegendRow> RowsFor(
        ViewportOutcome? outcome, ViewportCut? cut = null, FlightColoring coloredBy = FlightColoring.Energy) =>
        ViewportPicture.Scales(outcome, cut, coloredBy).Select(s => new LegendRow(s)).ToList();

    /// <summary>What the colors stand for: energy, field, electrodes or potential.</summary>
    public string Quantity { get; }

    /// <summary>
    /// How the swatch maps to values when that is not linear: the arcsinh scale and its knee.
    /// Empty for a linear scale.
    /// </summary>
    public string Note { get; }

    /// <summary>Whether there is a <see cref="Note"/> to show.</summary>
    public bool HasNote => Note.Length > 0;

    /// <summary>The value at the left end of the swatch, with no unit; empty for a single value.</summary>
    public string Low { get; }

    /// <summary>The value at the right end, carrying the unit for the row; the only value of a single-value row.</summary>
    public string High { get; }

    /// <summary>The ramp itself, left to right.</summary>
    public IBrush Swatch { get; }

    /// <summary>The ramp a scale is painted on, as a function of the fraction along it.</summary>
    private static Func<double, (double R, double G, double B)> Ramp(ColorScale scale) =>
        scale.Strength ? ColorRamp.Strength : scale.Diverging ? ColorRamp.Diverging : ColorRamp.At;

    private static SolidColorBrush Solid(Func<double, (double R, double G, double B)> ramp)
    {
        var (r, g, b) = ramp(0.5);

        return new SolidColorBrush(Color.FromRgb(Byte(r), Byte(g), Byte(b)));
    }

    private static LinearGradientBrush Gradient(Func<double, (double R, double G, double B)> ramp)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0.5, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 0.5, Avalonia.RelativeUnit.Relative),
        };

        for (var s = 0; s < Stops; s++)
        {
            var at = s / (double)(Stops - 1);

            var (r, g, b) = ramp(at);

            brush.GradientStops.Add(new GradientStop(
                Color.FromRgb(Byte(r), Byte(g), Byte(b)), at));
        }

        return brush;
    }

    internal static byte Byte(double channel) =>
        (byte)Math.Clamp(Math.Round(channel * 255.0), 0.0, 255.0);
}

/// <summary>One entry of the key to the marks where flights stopped, ready to bind.</summary>
/// <remarks>
/// A binding adapter, as <see cref="LegendRow"/> is: what the entries are, their colors and their
/// counts are <see cref="ViewportPicture.StopKey"/>'s, which colors the marks too.
/// </remarks>
public sealed class StopKeyRow
{
    /// <summary>Builds an entry.</summary>
    /// <param name="entry">One of <see cref="ViewportPicture.StopKey"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
    public StopKeyRow(ViewportPicture.StopKeyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        Text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{entry.Label} {entry.Count}");
        Swatch = new SolidColorBrush(Color.FromRgb(LegendRow.Byte(entry.R), LegendRow.Byte(entry.G), LegendRow.Byte(entry.B)));
    }

    /// <summary>The entries for a picture, and none for no picture.</summary>
    /// <param name="outcome">What is on screen, or null.</param>
    /// <returns>One entry per way a drawn flight ended.</returns>
    public static IReadOnlyList<StopKeyRow> RowsFor(ViewportOutcome? outcome) =>
        ViewportPicture.StopKey(outcome).Select(e => new StopKeyRow(e)).ToList();

    /// <summary>The entries of the key to flights colored by mass-to-charge, and none for another coloring.</summary>
    /// <param name="outcome">What is on screen, or null.</param>
    /// <param name="coloredBy">What the flights are colored by.</param>
    /// <returns>One entry per mass-to-charge in the picture, lightest first.</returns>
    public static IReadOnlyList<StopKeyRow> IonRowsFor(ViewportOutcome? outcome, FlightColoring coloredBy) =>
        FlightColors.Key(outcome, coloredBy).Select(e => new StopKeyRow(e)).ToList();

    /// <summary>The entries of the key to the ions over a potential surface.</summary>
    /// <param name="ions">The ions, or null where none were flown.</param>
    /// <param name="coloredBy">What they are colored by; null for black, which has no key.</param>
    /// <returns>One entry for each color on the picture.</returns>
    public static IReadOnlyList<StopKeyRow> RowsFor(SurfaceIons? ions, FlightColoring? coloredBy) =>
        (ions?.Key(coloredBy) ?? []).Select(e => new StopKeyRow(e)).ToList();

    /// <summary>What the color means and how many flights have it.</summary>
    public string Text { get; }

    /// <summary>The mark's color.</summary>
    public IBrush Swatch { get; }
}
