using System.Globalization;

using Einzel.Core.Errors;
using Einzel.Render;

namespace Einzel.Commands;

/// <summary>A distance to draw on a picture, as <c>--measure-mm</c> spells it.</summary>
/// <param name="From">Where it starts, in millimeters.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Digits">How many digits after the point its length is written to.</param>
public sealed record MeasuredSpan((double X, double Y, double Z) From, (double X, double Y, double Z) To, int Digits)
{
    /// <summary>The most digits a length is written to: a millionth of a millimeter.</summary>
    public const int MostDigits = 6;

    /// <summary>How long it is, in millimeters.</summary>
    public double LengthMm => Math.Sqrt(Math.Pow(To.X - From.X, 2.0) + Math.Pow(To.Y - From.Y, 2.0) + Math.Pow(To.Z - From.Z, 2.0));

    /// <summary>Its length, in words.</summary>
    public string Length => MeasuredLine.Text(LengthMm, Digits);

    /// <summary>It as <c>--measure-mm</c> takes it.</summary>
    public string Spelling
    {
        get
        {
            static string Place((double X, double Y, double Z) at) =>
                string.Join(',', new[] { at.X, at.Y, at.Z }.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));

            return string.Create(CultureInfo.InvariantCulture, $"{Place(From)}:{Place(To)}:{Digits}");
        }
    }

    /// <summary>Reads one.</summary>
    /// <param name="text">Two places with a colon between them, and after another how many digits the length is written to.</param>
    /// <param name="number">Reads a number as the command line reads every other.</param>
    /// <returns>It, or null where the text is none.</returns>
    /// <remarks>With no digits given it is written to as many as its ends are: somebody who writes 5.7 has not said 5.700.</remarks>
    public static MeasuredSpan? Parse(string text, Func<string, double?> number)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(number);

        var parts = text.Split(':');

        if (parts.Length is < 2 or > 3 || Place(parts[0]) is not { } from || Place(parts[1]) is not { } to || from == to)
        {
            return null;
        }

        if (parts.Length == 3)
        {
            return int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var digits) && digits <= MostDigits
                ? new MeasuredSpan(from, to, digits)
                : null;
        }

        var written = parts.SelectMany(p => p.Split(',')).Max(Digits);

        // A slope of whole numbers is seldom a whole number long.
        var square = new[] { from.X == to.X, from.Y == to.Y, from.Z == to.Z }.Count(same => same) == 2;
        return new MeasuredSpan(from, to, Math.Min(MostDigits, square ? written : Math.Max(written, 2)));

        // After the point once it is written out: 12e-1 is 1.2.
        static int Digits(string w) => decimal.TryParse(w.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n.Scale : 0;

        (double X, double Y, double Z)? Place(string of)
        {
            var read = of.Split(',').Select(w => number(w.Trim()) ?? double.NaN).ToList();
            return read.Count == 3 && read.TrueForAll(double.IsFinite) ? (read[0], read[1], read[2]) : null;
        }
    }
}

/// <summary>One of the ions drawn, to be drawn over the others.</summary>
/// <param name="Member">Its number, from 1, among those of its kind. A run's files count from 0.</param>
/// <param name="Species">Its kind, or null where the model has one.</param>
/// <param name="AtUs">The instant to mark on its path, in microseconds; null for when the ions are drawn, or where it ended.</param>
public sealed record SelectedIon(int Member, string? Species = null, double? AtUs = null);

/// <summary>What <c>--measure-mm</c> drew.</summary>
/// <param name="FromMm">Where it starts.</param>
/// <param name="ToMm">Where it ends.</param>
/// <param name="LengthMm">How long it is, in millimeters.</param>
/// <param name="Length">Its length as it is written on the picture.</param>
public sealed record MeasuredSpanJson(IReadOnlyList<double> FromMm, IReadOnlyList<double> ToMm, double LengthMm, string Length);

/// <summary>What <c>--select-ion</c> drew.</summary>
/// <param name="Name">What the ion is called.</param>
/// <param name="AtUs">The instant marked on its path, in microseconds.</param>
/// <param name="Says">Which it is, where it is then and what became of it, as the window's card has it.</param>
public sealed record SelectedIonJson(string Name, double AtUs, IReadOnlyList<string> Says);

/// <summary>What is drawn over a picture because somebody asked about it: a distance, and the path of one ion.</summary>
/// <remarks>The window draws both with its own lines and letters; the colors, the widths and where a length is written are these.</remarks>
public static class PictureNotes
{
    /// <summary>The color of a distance, from zero to one.</summary>
    public static (double R, double G, double B) MeasuredInk { get; } = (0x10 / 255.0, 0x50 / 255.0, 0xB0 / 255.0);

    /// <summary>The color of the path of the ion selected.</summary>
    public static (double R, double G, double B) FlightInk { get; } = (0x7A / 255.0, 0x1F / 255.0, 0xA2 / 255.0);

    /// <summary>Where the middle of a length is written: beside the middle of its line, clear of it at any slope, and on the picture.</summary>
    /// <param name="from">One end of the line, in pixels.</param>
    /// <param name="to">The other.</param>
    /// <param name="wide">How wide the words are.</param>
    /// <param name="tall">How tall.</param>
    /// <param name="gap">How far off the line they keep.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">Its height.</param>
    /// <returns>The middle of the words, in pixels.</returns>
    public static (double X, double Y) Beside(
        (double X, double Y) from, (double X, double Y) to, double wide, double tall, double gap, double width, double height)
    {
        var (alongX, alongY) = (to.X - from.X, to.Y - from.Y);
        var length = Math.Max(1e-9, Math.Sqrt((alongX * alongX) + (alongY * alongY)));

        // Square to the line and above it, by as much as the words reach that way, so that no line of any slope runs through them.
        var (acrossX, acrossY) = (alongY / length, -alongX / length);
        (acrossX, acrossY) = acrossY > 0.0 ? (-acrossX, -acrossY) : (acrossX, acrossY);
        var off = (0.5 * Math.Abs(acrossX) * wide) + (0.5 * Math.Abs(acrossY) * tall) + gap;

        return (Kept((0.5 * (from.X + to.X)) + (acrossX * off), wide + gap, width), Kept((0.5 * (from.Y + to.Y)) + (acrossY * off), tall + (0.6 * gap), height));

        static double Kept(double at, double size, double within) => size >= within ? 0.5 * within : Math.Clamp(at, 0.5 * size, within - (0.5 * size));
    }

    /// <summary>The ion asked for, in the scene.</summary>
    /// <exception cref="EinzelException">The picture has no such ion, or which kind is meant is not said.</exception>
    internal static PickedFlight Find(ViewportOutcome scene, SelectedIon asked, double? ionsAtUs)
    {
        var kinds = scene.Trajectories.Select(t => t.Species).Distinct(StringComparer.Ordinal).ToList();

        if (asked.Species is not null && !kinds.Contains(asked.Species))
        {
            throw Refusal.Refused(
                "ion", $"no ion called '{asked.Species}' is drawn",
                kinds is [null] or [] ? "the ions of this model are all of one kind, so leave it out" : "the kinds are " + string.Join(", ", kinds));
        }

        if (asked.Species is null && kinds.Count > 1)
        {
            throw Refusal.Refused("select-ion", "the model has several kinds of ion, each numbered from 1", "say which with --ion, one of " + string.Join(", ", kinds));
        }

        // Where a model names its one kind, there is no other it could mean.
        var species = asked.Species ?? kinds.FirstOrDefault();

        if (ViewportFlights.Numbered(scene, asked.Member, species) is not { } found)
        {
            throw Refusal.Refused(
                "select-ion", string.Create(CultureInfo.InvariantCulture, $"there is no ion {asked.Member} in the picture"),
                ViewportFlights.Numbers(scene, species) is { } numbers ? numbers.Contains(' ', StringComparison.Ordinal) ? "they are numbered " + numbers : "the only one is number " + numbers : "this model draws no flights");
        }

        return ViewportFlights.On(scene, found, asked.AtUs ?? ionsAtUs ?? double.PositiveInfinity);
    }

    // As large against the picture as they are in a window.
    private static double Scale(double width, double height) => Math.Max(1.0, Math.Min(width, height) / 900.0);

    /// <summary>The path of an ion, dark on pale, with a ring on it where it is.</summary>
    internal static RasterOverlay Flight(PickedFlight ion, double[] matrix, double width, double height)
    {
        var k = Scale(width, height);
        var (r, g, b) = FlightInk;

        double[] points = [.. ion.Flight.PointsMm.SelectMany(p =>
        {
            var (x, y) = ViewportMeasure.Pixel(matrix, width, height, (p[0], p[1], p[2]));
            return new[] { x, y };
        })];

        return new RasterOverlay(
            [
                new OverlayStroke(points, 1.0, 1.0, 1.0, 4.0 * k),
                new OverlayStroke(points, r, g, b, 1.6 * k),
                .. Ring(ViewportMeasure.Pixel(matrix, width, height, (ion.Here.X, ion.Here.Y, ion.Here.Z)), FlightInk, k),
            ],
            [],
            ScaleIndicator.LineWidthPx);
    }

    /// <summary>A distance, with its length beside it.</summary>
    internal static RasterOverlay Measured(MeasuredSpan span, double[] matrix, double width, double height)
    {
        var k = Scale(width, height);
        var (r, g, b) = MeasuredInk;
        var (from, to) = (ViewportMeasure.Pixel(matrix, width, height, span.From), ViewportMeasure.Pixel(matrix, width, height, span.To));
        double[] line = [from.X, from.Y, to.X, to.Y];
        var tall = 11.0 * k;
        var wide = StrokeFont.Width(span.Length, tall);
        var (x, y) = Beside(from, to, wide + (1.8 * tall), 1.8 * tall, 6.0 * k, width, height);

        return new RasterOverlay(
            [
                new OverlayStroke(line, 1.0, 1.0, 1.0, 5.0 * k),
                new OverlayStroke(line, r, g, b, 2.0 * k),
                .. Ring(from, MeasuredInk, k),
                .. Ring(to, MeasuredInk, k),

                // What the length is written on, so that it is read over metal.
                new OverlayStroke([x - (0.5 * wide), y, x + (0.5 * wide), y], 1.0, 1.0, 1.0, 1.8 * tall),
            ],
            [new OverlayText(span.Length, x, y, tall, r, g, b)],
            ScaleIndicator.LineWidthPx);
    }

    // A line with no length and round ends is a disk.
    private static IEnumerable<OverlayStroke> Ring((double X, double Y) at, (double R, double G, double B) ink, double k) =>
    [
        new OverlayStroke([at.X, at.Y, at.X, at.Y], ink.R, ink.G, ink.B, 11.0 * k),
        new OverlayStroke([at.X, at.Y, at.X, at.Y], 1.0, 1.0, 1.0, 7.0 * k),
    ];
}
