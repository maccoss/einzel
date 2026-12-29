using System.Globalization;

namespace Einzel.Commands;

/// <summary>One of the ions drawn, and a place on its path.</summary>
/// <param name="Path">Which of the drawn flights it is.</param>
/// <param name="Flight">Its flight.</param>
/// <param name="Of">How many of its kind are drawn.</param>
/// <param name="AtUs">When it was there, in microseconds on the instrument's clock.</param>
/// <param name="Here">Where that is, and its energy there.</param>
/// <param name="When">That instant in words, with what the instrument is doing at it.</param>
public sealed record PickedFlight(int Path, TrajectoryPath Flight, int Of, double AtUs, PlayedIon Here, string When)
{
    /// <summary>What it is called at the head of its card.</summary>
    public string Title => (Flight.Species, Of > 1) switch
    {
        (null, false) => "The ion",
        (null, true) => string.Create(CultureInfo.InvariantCulture, $"Ion {Flight.Member} of {Of}"),
        ({ } kind, false) => kind,
        ({ } kind, true) => string.Create(CultureInfo.InvariantCulture, $"{kind}, {Flight.Member} of {Of}"),
    };

    /// <summary>Which it is, where it is and what became of it, a line each.</summary>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> Lines()
    {
        static string Number(double value) => (Math.Round(value, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture);

        return
        [
            .. Flight.MassToChargeDa is { } ratio ? [string.Create(CultureInfo.InvariantCulture, $"m/z {ratio:G7}")] : Array.Empty<string>(),
            string.Create(CultureInfo.InvariantCulture, $"Here at {When}: x {Number(Here.X)}, y {Number(Here.Y)}, z {Number(Here.Z)} mm, {Here.EnergyEv:G4} eV"),
            Became(),
        ];
    }

    private string Became()
    {
        var at = string.Create(CultureInfo.InvariantCulture, $"{Flight.TimesUs[^1]:G5} \u00b5s");

        return Flight.GaveUp ? $"The calculation stopped at {at}, before its flight was finished, so where its path ends means nothing."
            : Flight.End switch
            {
                // Which of several, since that is what is asked of an instrument that has them.
                PathEnd.Arrived => Flight.Surface is { } on ? $"It was detected on {on} at {at}." : $"It reached the detector at {at}.",
                PathEnd.Lost => $"It was lost at {at}: it {Flight.Ended}.",
                _ => $"It was still in flight when the run ended, at {at}.",
            };
    }
}

/// <summary>Finds which ion a line of the picture is.</summary>
/// <remarks>
/// The place taken is the nearest one on the line as it is drawn, and when the ion was there is worked out as it is for an ion played along
/// it (<see cref="FlightPlayback"/>), so playing from that instant starts at the place clicked. An ion held in a trap comes by the same
/// place many times: it is the pass whose line is nearest.
/// </remarks>
public static class ViewportFlights
{
    /// <summary>How near its line the pointer has to be, in pixels.</summary>
    public const double ReachPx = 5.0;

    /// <summary>The ion whose path is at a place on the picture.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="picture">Its layers, as drawn, for what metal is in front.</param>
    /// <param name="camera">The matrix the picture is drawn with.</param>
    /// <param name="marks">The matrix its flights are drawn with, which a cut moves in front of its plane.</param>
    /// <param name="widthPx">The picture's width.</param>
    /// <param name="heightPx">Its height.</param>
    /// <param name="xPx">The place, from the left.</param>
    /// <param name="yPx">From the top.</param>
    /// <returns>The nearest within reach that can be seen there, or null.</returns>
    public static PickedFlight? At(
        ViewportOutcome scene, IReadOnlyList<PictureLayer> picture, double[] camera, double[] marks,
        double widthPx, double heightPx, double xPx, double yPx)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(marks);

        // Asked as the pointer moves, and a packet of thousands is half a million points.
        var near = Enumerable.Range(0, scene.Trajectories.Count).AsParallel()
            .Where(p => FlightPlayback.Timed(scene.Trajectories[p]))
            .Select(p => (Path: p, Found: Nearest(scene.Trajectories[p], marks, widthPx, heightPx, xPx, yPx)))
            .Where(n => n.Found is { } found && found.Px <= ReachPx)
            .ToList();

        if (near.Count == 0)
        {
            return null;
        }

        // The metal beside the pointer and no other: a packet in a tube is thousands of paths, each of which is asked about.
        var (clipX, clipY) = ((2.0 * xPx / widthPx) - 1.0, 1.0 - (2.0 * yPx / heightPx));
        var beside = ViewportPick.Beside(picture, camera, clipX, clipY, 2.0 * (ReachPx + 1.0) / widthPx, 2.0 * (ReachPx + 1.0) / heightPx);
        var seen = ViewportMarks.Seen(beside, camera, widthPx / heightPx);

        foreach (var (p, found) in near.OrderBy(n => n.Found!.Value.Px).ThenBy(n => n.Path))
        {
            var (_, us, at) = found!.Value;

            if (seen(ViewportMarks.Clip(marks, at.X, at.Y, at.Z)))
            {
                return On(scene, p, us);
            }
        }

        return null;
    }

    /// <summary>One of the ions drawn, at an instant.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="path">Which of its flights.</param>
    /// <param name="us">The instant, in microseconds. Before it set out is where it starts, and after it stopped is where it ended.</param>
    /// <returns>The ion there.</returns>
    public static PickedFlight On(ViewportOutcome scene, int path, double us)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var flight = scene.Trajectories[path];
        var at = Math.Clamp(us, flight.TimesUs[0], flight.TimesUs[^1]);
        var alike = scene.Trajectories.Where(t => t.Species == flight.Species).ToList();

        return new PickedFlight(
            path, flight, Math.Max(alike.Count, alike.Max(t => t.Member)), at, FlightPlayback.On(flight, path, at).Ion,
            FlightPlayback.Of(scene)?.Clock(at) ?? string.Empty);
    }

    /// <summary>The flights of a scene that an ion can be found on, which are those that lasted.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <returns>Which of its flights they are, in the order they are drawn.</returns>
    public static IReadOnlyList<int> Findable(ViewportOutcome scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        return [.. Enumerable.Range(0, scene.Trajectories.Count).Where(p => FlightPlayback.Timed(scene.Trajectories[p]))];
    }

    /// <summary>The ion of a number.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="member">Its number, from 1, among those of its kind.</param>
    /// <param name="species">Its kind, or null where the model has one.</param>
    /// <returns>Which of the scene's flights it is, or null where none drawn has that number.</returns>
    public static int? Numbered(ViewportOutcome scene, int member, string? species)
    {
        ArgumentNullException.ThrowIfNull(scene);

        for (var p = 0; p < scene.Trajectories.Count; p++)
        {
            if (scene.Trajectories[p] is var path && path.Member == member && path.Species == species && FlightPlayback.Timed(path))
            {
                return p;
            }
        }

        return null;
    }

    /// <summary>The numbers the ions of a kind have, in words.</summary>
    /// <param name="scene">The scene drawn.</param>
    /// <param name="species">The kind, or null where the model has one.</param>
    /// <returns>As <c>1 to 200</c>, or null where none is drawn.</returns>
    public static string? Numbers(ViewportOutcome scene, string? species)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var there = scene.Trajectories.Where(t => t.Species == species && FlightPlayback.Timed(t)).Select(t => t.Member).ToList();

        return there.Count == 0 ? null
            : there.Min() == there.Max() ? string.Create(CultureInfo.InvariantCulture, $"{there[0]}")
            : string.Create(CultureInfo.InvariantCulture, $"{there.Min()} to {there.Max()}");
    }

    /// <summary>The same ion at the same instant in another scene of the instrument.</summary>
    /// <param name="scene">The scene now drawn.</param>
    /// <param name="was">The ion as it was picked.</param>
    /// <returns>The ion there, or null where that scene has none that is the same.</returns>
    public static PickedFlight? Same(ViewportOutcome scene, PickedFlight was)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(was);

        return Numbered(scene, was.Flight.Member, was.Flight.Species) is { } path ? On(scene, path, was.AtUs) : null;
    }

    private static (double Px, double Us, (double X, double Y, double Z) At)? Nearest(
        TrajectoryPath path, double[] matrix, double widthPx, double heightPx, double xPx, double yPx)
    {
        var (best, which, part) = (double.PositiveInfinity, 0, 0.0);
        var (x0, y0) = ViewportPicture.OnScreen(matrix, path.PointsMm[0][0], path.PointsMm[0][1], path.PointsMm[0][2], widthPx, heightPx);

        for (var i = 1; i < path.PointsMm.Count; i++)
        {
            var point = path.PointsMm[i];
            var (x1, y1) = ViewportPicture.OnScreen(matrix, point[0], point[1], point[2], widthPx, heightPx);
            var (px, along) = ViewportMarks.Along(x0, y0, x1, y1, xPx, yPx);

            if (px < best)
            {
                (best, which, part) = (px, i, along);
            }

            (x0, y0) = (x1, y1);
        }

        if (!double.IsFinite(best))
        {
            return null;
        }

        var (a, b) = (path.PointsMm[which - 1], path.PointsMm[which]);

        return (best, path.TimesUs[which - 1] + (part * (path.TimesUs[which] - path.TimesUs[which - 1])),
            (a[0] + (part * (b[0] - a[0])), a[1] + (part * (b[1] - a[1])), a[2] + (part * (b[2] - a[2]))));
    }
}
