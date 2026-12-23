using System.Globalization;

using Einzel.Core.Errors;
using Einzel.Render;

namespace Einzel.Commands;

/// <summary>How the ions are played in a film.</summary>
/// <param name="Speed">How many times the ordinary speed (<see cref="FlightPlayback.Seconds"/>).</param>
/// <param name="FramesPerSecond">
/// Frames a second, or null for <see cref="UsualRate"/>, and for fewer where a slow film would have more than <see cref="MostFrames"/> at it.
/// </param>
public sealed record FilmRequest(double Speed = 1.0, double? FramesPerSecond = null)
{
    /// <summary>Frames a second unless another number is asked for: smooth, and small.</summary>
    public const double UsualRate = 20.0;

    /// <summary>The most frames a film has: a minute at the ordinary rate.</summary>
    public const int MostFrames = 1200;

    /// <summary>The most pixels a film has in all its frames: as many frames as there may be, a thousand pixels a side.</summary>
    /// <remarks>
    /// Every frame is held until the last is drawn, at a byte a pixel, so this is what a film takes of the computer's memory. A side a
    /// still may have is 8192 pixels, and an ordinary film at that is ten billion.
    /// </remarks>
    public const long MostPixels = MostFrames * 1_000_000L;
}

/// <summary>What was filmed, beside what every still of the same picture says.</summary>
/// <param name="Frames">How many frames.</param>
/// <param name="Seconds">How long it runs, the last frame's hold included.</param>
/// <param name="FromUs">The first instant, in microseconds of flight.</param>
/// <param name="ToUs">The last.</param>
/// <param name="Stretches">The rates it is played at, in order: each to its instant, with what the instrument does in it.</param>
public sealed record FilmOutcome(int Frames, double Seconds, double FromUs, double ToUs, IReadOnlyList<FilmStretch> Stretches);

/// <summary>A stretch of a film played at one rate.</summary>
/// <param name="ToUs">The instant it runs to, in microseconds of flight.</param>
/// <param name="UsPerSecond">Microseconds of flight in a second of film.</param>
/// <param name="Label">What the instrument is doing, or null.</param>
public sealed record FilmStretch(double ToUs, double UsPerSecond, string? Label);

/// <summary>The ions of a still, moving: the same picture at one instant after another, in one file.</summary>
internal static class Film
{
    // How long the last frame is held before it starts again, in seconds: long enough to see where they ended.
    private const double HeldAtEnd = 1.5;

    /// <summary>The instants a film shows, first to last.</summary>
    /// <param name="playback">What is played.</param>
    /// <param name="request">The speed and the frame rate.</param>
    /// <param name="width">The width, in pixels.</param>
    /// <param name="height">The height, in pixels.</param>
    /// <exception cref="EinzelException">The speed or the frame rate is not one, or there would be too many frames, or too much of them.</exception>
    internal static IReadOnlyList<double> Instants(FlightPlayback playback, FilmRequest request, int width, int height)
    {
        var rate = Rate(playback, request);

        static EinzelException Refused(string flag, string constraint, string suggestion) => new(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = FlagPath.Of(flag),
            Constraint = constraint,
            Suggestion = suggestion,
        });

        if (!(request.Speed > 0.0) || !double.IsFinite(request.Speed))
        {
            throw Refused("speed", "the speed is a number above zero, one being the ordinary speed", "for example --speed 0.5 for half as fast");
        }

        if (request.FramesPerSecond is < 1 or > 50 || !double.IsFinite(rate))
        {
            throw Refused("fps", string.Create(CultureInfo.InvariantCulture, $"a film has 1 to 50 frames a second; got {rate:G4}"), "20 is smooth and small");
        }

        var seconds = playback.Seconds / request.Speed;
        var frames = Math.Ceiling((seconds * rate) - 1e-9) + 1.0;

        if (frames > FilmRequest.MostFrames || rate < 1.0)
        {
            throw Refused(
                "speed",
                string.Create(CultureInfo.InvariantCulture, $"at that speed the film runs {seconds:G4} s, which is {seconds * Math.Max(rate, 1.0):N0} frames and more than {FilmRequest.MostFrames}"),
                "play it faster, or with fewer frames a second");
        }

        var pixels = frames * width * height;

        if (pixels > FilmRequest.MostPixels)
        {
            var fits = Math.Sqrt(FilmRequest.MostPixels / pixels);

            throw Refused(
                "width-px",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{frames:N0} frames of {width} by {height} pixels are {pixels / 1e9:G3} billion pixels, and a film has at most {FilmRequest.MostPixels / 1e9:G3} billion"),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"make it {Math.Floor(width * fits):F0} by {Math.Floor(height * fits):F0} or smaller, play it faster, or with fewer frames a second"));
        }

        // Each from its own place in the film and not from the one before, and the last at the end.
        return [.. Enumerable.Range(0, (int)frames).Select(k => playback.AtUs(Math.Min(k / rate, seconds) * request.Speed))];
    }

    /// <summary>Frames a second: what was asked for, or the usual number where a film of them is not too long.</summary>
    private static double Rate(FlightPlayback playback, FilmRequest request) =>
        request.FramesPerSecond ?? Math.Min(FilmRequest.UsualRate, (FilmRequest.MostFrames - 1) * request.Speed / playback.Seconds);

    /// <summary>Draws the frames and packs them.</summary>
    /// <param name="playback">What is played.</param>
    /// <param name="instants">The instants, from <see cref="Instants"/>.</param>
    /// <param name="request">The speed and the frame rate.</param>
    /// <param name="draw">Draws the picture at an instant, with the rate it is played at written on it.</param>
    /// <param name="width">The width, in pixels.</param>
    /// <param name="height">The height, in pixels.</param>
    /// <param name="comment">What the file says of itself.</param>
    /// <returns>The GIF.</returns>
    internal static byte[] Shoot(
        FlightPlayback playback, IReadOnlyList<double> instants, FilmRequest request, Func<double, string, byte[]> draw, int width, int height, string comment)
    {
        var rate = Rate(playback, request);

        byte[] Frame(int k) => draw(instants[k], playback.Rate(instants[k], request.Speed));

        // From a few frames through the length of it: the ions take every color of the ramp on the way.
        var palette = GifWriter.Palette.Of(Enumerable.Range(0, 7).Select(i => Frame(i * (instants.Count - 1) / 6)));
        var frames = new (byte[] Places, int Hundredths)[instants.Count];

        Parallel.For(
            0, frames.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) },
            k =>
            {
                // To the hundredth the frame is due, so a rate that does not divide a second does not drift.
                int Due(int frame) => (int)Math.Round(100.0 * frame / rate);

                frames[k] = (palette.Index(Frame(k)), k == frames.Length - 1 ? (int)(100 * HeldAtEnd) : Due(k + 1) - Due(k));
            });

        return GifWriter.Write(frames, palette, width, height, comment);
    }

    /// <summary>What a film was.</summary>
    internal static FilmOutcome Said(FlightPlayback playback, IReadOnlyList<double> instants, FilmRequest request) => new(
        instants.Count,
        ((instants.Count - 1.0) / Rate(playback, request)) + HeldAtEnd,
        instants[0],
        instants[^1],
        [.. playback.Stretches.Select(s => new FilmStretch(s.ToUs, s.UsPerSecond * request.Speed, s.Label))]);
}
