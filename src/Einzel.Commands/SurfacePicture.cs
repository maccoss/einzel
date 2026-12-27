using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using Einzel.Io;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Commands;

/// <summary>A surface laid out for one view and one size of picture, ready to be drawn.</summary>
/// <param name="Matrix">The projection.</param>
/// <param name="Width">The picture's width, in pixels.</param>
/// <param name="Height">Its height.</param>
/// <param name="FromAbove">Whether the view looks straight down the height.</param>
/// <param name="Overlay">The scale, or null where none is drawn.</param>
/// <param name="ScaleKind">What the scale is: see <see cref="SurfaceOutcome.ScaleKind"/>.</param>
internal sealed record SurfaceLayout(
    double[] Matrix, int Width, int Height, bool FromAbove, RasterOverlay? Overlay, string? ScaleKind);

/// <summary>A model's potential on a plane, sampled once and drawn from any angle.</summary>
/// <remarks>
/// <para>
/// <b>What is slow does not depend on where it is looked at from.</b> The field is solved, the plane
/// sampled and the mesh composed when the picture is taken; a view is a projection and a raster of
/// what is held. So the window can turn a surface under the mouse with the command's own drawing, and
/// needs no second one that could disagree with it.
/// </para>
/// <para>
/// <b>It is of the model's text as it was</b>, and says of which (<see cref="IsOf"/>). It holds
/// nothing that changes after it is made, so any thread may draw it, and it does not hold the field:
/// a volume's is hundreds of megabytes, and a window keeps this for as long as it is looked at.
/// </para>
/// </remarks>
public sealed class SurfacePicture
{
    private readonly SurfaceRequest _request;
    private readonly IReadOnlyList<PictureLayer> _layers;
    private readonly string _modelPath;
    private readonly IReadOnlyList<(string Path, string? Hash)>? _inputs;

    private SurfacePicture(
        string modelPath,
        IReadOnlyList<(string Path, string? Hash)>? inputs,
        SurfaceRequest request,
        PotentialSurface surface,
        FieldProbe probe,
        IReadOnlyList<ValidityWarning> warnings,
        IReadOnlyList<PictureLayer> layers,
        IReadOnlyList<int> meshLines,
        double mmPerUnit,
        double low,
        double high,
        SurfaceIons? ions)
    {
        Ions = ions;
        _modelPath = modelPath;
        _inputs = inputs;
        _request = request;
        _layers = layers;
        Surface = surface;
        ModelHash = probe.ModelHash;
        TimeVarying = probe.TimeVarying;

        // What the caption has to resolve: the fastest drive's period, where there is one.
        PeriodUs = probe.Field is Einzel.Fields.ITimeVaryingField timed && double.IsFinite(timed.ShortestPeriodSeconds)
            ? timed.ShortestPeriodSeconds * 1e6
            : null;
        CycleMeanWindowUs = request.CycleMean ? probe.CycleMeanWindowSecondsAt((request.AtUs ?? 0.0) * 1e-6) * 1e6 : null;
        Warnings = warnings;
        MeshLines = meshLines;
        MmPerUnit = mmPerUnit;
        Low = low;
        High = high;
    }

    /// <summary>The content hash of the model it is of (PRJ-3).</summary>
    public string ModelHash { get; }

    /// <summary>Whether a validity violation marks every picture of it with a hatched band, whether its ions are drawn or not.</summary>
    public bool Tainted => IsTainted(Warnings);

    /// <summary>The model's ions laid on it; null where they were not asked for.</summary>
    public SurfaceIons? Ions { get; }

    /// <summary>What qualifies a picture of it, with its ions in these colors or without them.</summary>
    internal IReadOnlyList<ValidityWarning> WarningsWith(bool ions, FlightColoring? coloredBy = null)
    {
        if (!ions || Ions is not { } over)
        {
            return Warnings;
        }

        // What the field and the flights both say is said once.
        return [.. Warnings, .. over.WarningsOf(coloredBy).Where(w => !Warnings.Contains(w))];
    }

    /// <summary>What an outcome of this surface says once its ions are shown or hidden: how many there are, and what qualifies the picture.</summary>
    /// <param name="drawn">An outcome of this surface.</param>
    /// <param name="ions">Whether the ions are on the picture.</param>
    /// <param name="coloredBy">What they are colored by; null for black.</param>
    /// <returns>The same surface, described as it is then drawn.</returns>
    public SurfaceOutcome Shown(SurfaceOutcome drawn, bool ions, FlightColoring? coloredBy = null)
    {
        ArgumentNullException.ThrowIfNull(drawn);

        var over = ions ? Ions : null;
        var warnings = WarningsWith(ions, coloredBy);

        return drawn with
        {
            Tainted = IsTainted(warnings),
            IonsFlown = over?.Flown,
            IonsDrawn = over?.Drawn,
            IonsOffPlaneMm = over?.OffPlaneMm,
            IonsHeightGap = over?.HeightGap,
            IonsColoredBy = over is { Drawn: > 0 } && coloredBy is { } by ? FlightColors.Spelling(by) : null,
            IonColors = [.. (over?.Key(coloredBy) ?? []).Select(IonColorJson.Of)],
            Warnings =
            [
                .. warnings.Select(w => new WarningJson
                {
                    Code = w.Code,
                    Message = w.Message,
                    Severity = w.Severity.ToString(),
                    Suppressible = w.IsSuppressible,
                }),
            ],
        };
    }

    internal static bool IsTainted(IReadOnlyList<ValidityWarning> warnings) =>
        warnings.Any(w => w.Severity == WarningSeverity.ValidityViolation);

    internal PotentialSurface Surface { get; }

    /// <summary>Whether the field varies with time.</summary>
    internal bool TimeVarying { get; }

    /// <summary>The fastest drive's period, in microseconds; null where nothing is driven.</summary>
    internal double? PeriodUs { get; }

    /// <summary>The window a cycle mean was taken over, in microseconds; null where none was.</summary>
    internal double? CycleMeanWindowUs { get; }

    internal IReadOnlyList<ValidityWarning> Warnings { get; }

    internal IReadOnlyList<int> MeshLines { get; }

    internal double MmPerUnit { get; }

    internal double Low { get; }

    internal double High { get; }

    /// <summary>The instant drawn, in microseconds; null for a static field.</summary>
    internal double? InstantUs => TimeVarying ? _request.AtUs ?? 0.0 : null;

    /// <summary>Solves a model's field, samples the plane, and composes the surface.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="request">Where, when and how.</param>
    /// <param name="modelText">The model document, for a caller that has read it; null to read <paramref name="modelPath"/>.</param>
    /// <param name="maxParallelism">Rows sampled at once; null for one per processor.</param>
    /// <param name="ions">Whether to fly the model's ions, so that they can be drawn on it.</param>
    /// <returns>The surface, to be drawn.</returns>
    /// <exception cref="EinzelException">The model does not validate, or the request is malformed.</exception>
    public static SurfacePicture Of(string modelPath, SurfaceRequest request, string? modelText = null, int? maxParallelism = null, bool ions = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(request);

        var absolute = Path.GetFullPath(modelPath);
        var text = modelText ?? File.ReadAllText(absolute);

        // Before the field is solved, so a part rewritten while it was is not taken for the one drawn.
        var inputs = Inputs(absolute, text);
        var (surface, probe, warnings) = SurfaceCommand.Sample(absolute, text, request, maxParallelism);
        var mmPerUnit = SurfaceCommand.Scale(surface, request);
        var (low, high) = SurfaceCommand.Range(surface);

        // Before anything is composed: a scale that makes the heights infinite, or a surface a
        // thousand times taller than it is wide, is refused by the flag that asked for it. It
        // used to be drawn - from heights that were not numbers - and reported as written.
        var longest = Math.Max(surface.Across[^1] - surface.Across[0], surface.Deep[^1] - surface.Deep[0]);
        var tallest = mmPerUnit * Math.Max(
            Math.Max(Math.Abs(surface.SampledLowest), Math.Abs(surface.SampledHighest)), Math.Max(Math.Abs(low), Math.Abs(high)));

        if (!double.IsFinite(mmPerUnit) || !(mmPerUnit > 0.0) || !double.IsFinite(tallest) || tallest > SurfaceCommand.MaximumDrawnHeight * longest)
        {
            var flag = request.HeightMmPerUnit is null
                ? "relief"
                : surface.Height == SurfaceHeight.Energy ? "height-mm-per-ev" : "height-mm-per-v";

            throw SurfaceCommand.Refusal(
                FlagPath.Of(flag),
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"at {mmPerUnit:G6} mm per {surface.Unit} the surface would stand {tallest:G6} mm tall over a plane {longest:G6} mm long, more than {SurfaceCommand.MaximumDrawnHeight:G} times its length"),
                $"give a smaller --{flag}");
        }

        var layers = SurfaceCommand.Compose(surface, mmPerUnit, request.MeshLines, out var meshDrawn);

        return new SurfacePicture(absolute, inputs, request, surface, probe, warnings, layers, meshDrawn, mmPerUnit, low, high,
            ions ? SurfaceIons.Over(probe, surface, request, mmPerUnit) : null);
    }

    /// <summary>Whether this is the surface a model and a request ask for.</summary>
    /// <param name="modelText">The model document.</param>
    /// <param name="request">The request.</param>
    /// <returns>True where the document, every file it reads, and the request are those it was taken from.</returns>
    public bool IsOf(string modelText, SurfaceRequest request) =>
        _request == request
        && string.Equals(Commands.ModelHash.Of(modelText), ModelHash, StringComparison.Ordinal)
        && _inputs is not null
        && Inputs(_modelPath, modelText) is { } now
        && now.SequenceEqual(_inputs);

    /// <summary>The files a model reads - parts, field maps, gas - each with a hash of what is in it now.</summary>
    /// <returns>The files, or null where they cannot be told; a surface with none is never drawn again as another's.</returns>
    /// <remarks>
    /// <b>It refuses nothing.</b> It is asked before the model is validated, and what is wrong with a
    /// model or a file it names is the validator's to say, with the place in the document. A part
    /// another program held open used to be refused here by the system's bare message.
    /// </remarks>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The model is not validated yet, so anything may be wrong with it, and the validator is about to say what.")]
    private static List<(string Path, string? Hash)>? Inputs(string modelPath, string modelText)
    {
        var folder = Path.GetDirectoryName(modelPath)!;

        try
        {
            return [.. RunInputs.ImportedPaths(ModelJson.Parse(modelText)).Select(named =>
            {
                var path = Path.GetFullPath(named, folder);

                return (path, File.Exists(path) ? ContentHash.OfInputFile(path) : null);
            })];
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Draws the surface as seen from an angle.</summary>
    /// <param name="camera">Where it is looked at from.</param>
    /// <param name="width">Width in pixels, 16 to 8192.</param>
    /// <param name="height">Height in pixels, 16 to 8192.</param>
    /// <param name="scale">Whether to draw the scale.</param>
    /// <param name="ions">Whether to draw its ions, where it was taken with them.</param>
    /// <param name="coloredBy">What they are colored by, mass-to-charge or how they ended; null for black.</param>
    /// <returns>Rows top to bottom, three bytes a pixel: what <c>einzel render surface</c> writes from there.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A size is outside 16 to 8192 pixels.</exception>
    public byte[] Draw(SurfaceCamera camera, int width, int height, bool scale = true, bool ions = false, FlightColoring? coloredBy = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 16);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, 8192);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, 8192);

        return Draw(Arrange((camera.Azimuth, camera.Elevation), width, height, scale), ions, coloredBy);
    }

    /// <summary>Fits the frame and the scale to a view.</summary>
    internal SurfaceLayout Arrange((double Azimuth, double Elevation) angles, int width, int height, bool scale)
    {
        var (surface, mmPerUnit, low, high) = (Surface, MmPerUnit, Low, High);
        var (cycleMean, instantUs, periodUs) = (_request.CycleMean, InstantUs, PeriodUs);
        var bar = SurfaceCommand.Bar(surface, mmPerUnit, angles, low, high);

        // Measured once: the frame is refitted below for the scale's labels, and every refit
        // adds a handful of points to this, not another walk over every vertex drawn.
        var drawn = Framing.Extent.Of(_layers.SelectMany(SurfaceCommand.Points), angles.Azimuth, angles.Elevation);
        var aspect = (double)width / height;
        var matrix = drawn.Frame().Matrix(aspect);

        RasterOverlay? overlay = null;
        string? scaleKind = null;

        // Looking straight down the height the bar is a point, and what tells one height from
        // another is the color: the scale is then a strip of the colors themselves, and the surface
        // is lit evenly. Shaded by its slope, a hillside came out a gray that no height has.
        var fromAbove = !SurfaceCommand.BarShows(matrix, width, height);
        var byColor = scale && fromAbove;

        if (scale)
        {
            // Room for the scale's labels, which sit left of the bar, and for the caption above
            // it. Their sizes are in pixels and the frame is fitted in millimeters, and making
            // room shrinks the picture, which makes the same pixels more millimeters: so the room
            // is fitted again until the scale stops moving, not once.
            var textHeight = ScaleIndicator.TextHeightFor(width, height);
            var widest = new[] { low, high, 0.0 }.Concat(surface.Plateaus.Select(p => p.Height))
                .Where(double.IsFinite)
                .Max(v => StrokeFont.Width($"{SurfaceCommand.Format(v, SurfaceCommand.LabelScale.OfBar(low, high))} {surface.Unit}", textHeight));
            var reachPx = Math.Max(StrokeFont.Width("cycle mean", textHeight), widest) + (1.6 * textHeight) + 8.0
                + (byColor ? SurfaceCommand.KeyWidthInText * textHeight : 0.0);

            // The strip is placed in the picture and not on the surface, with its own room above.
            var liftPx = byColor ? 0.0 : 3.0 * textHeight;
            var fitted = matrix;

            for (var pass = 0; pass < SurfaceCommand.LabelFitPasses; pass++)
            {
                var across = Math.Sqrt((fitted[0] * fitted[0]) + (fitted[4] * fitted[4]) + (fitted[8] * fitted[8]));
                var up = Math.Sqrt((fitted[1] * fitted[1]) + (fitted[5] * fitted[5]) + (fitted[9] * fitted[9]));
                var reach = reachPx / (across * width / 2.0);
                var lift = liftPx / (up * height / 2.0);

                var points = new List<(double X, double Y, double Z)>(bar.Points);

                foreach (var (x, y, z) in bar.Points)
                {
                    points.Add((x - (fitted[0] / across * reach), y - (fitted[4] / across * reach), z - (fitted[8] / across * reach)));
                }

                var (tx, ty, tz) = bar.Points[1];
                points.Add((tx + (fitted[1] / up * lift), ty + (fitted[5] / up * lift), tz + (fitted[9] / up * lift)));

                var next = drawn.Including(points).Frame().Matrix(aspect);
                var nextAcross = Math.Sqrt((next[0] * next[0]) + (next[4] * next[4]) + (next[8] * next[8]));
                fitted = next;

                if (Math.Abs((nextAcross / across) - 1.0) < 1e-3)
                {
                    break;
                }
            }

            // Left out where it cannot be read, as the still's ruler is: in a picture too small for
            // its labels they would run off the edge or squeeze the surface to a smudge. The picture
            // is then framed without it.
            var candidate = byColor
                ? SurfaceCommand.ColorKey(surface, bar, fitted, width, height, low, high, cycleMean, instantUs, periodUs)
                : SurfaceCommand.Overlay(surface, bar, fitted, width, height, low, high, mmPerUnit, cycleMean, instantUs, periodUs);

            var kept = Math.Sqrt((fitted[0] * fitted[0]) + (fitted[4] * fitted[4]) + (fitted[8] * fitted[8]))
                / Math.Sqrt((matrix[0] * matrix[0]) + (matrix[4] * matrix[4]) + (matrix[8] * matrix[8]));

            if (candidate is not null
                && (byColor || SurfaceCommand.BarShows(fitted, width, height))
                && kept >= SurfaceCommand.SmallestLabeledFraction
                && SurfaceCommand.Fits(candidate, width, height))
            {
                overlay = candidate;
                matrix = fitted;
                scaleKind = byColor ? "color" : "height";
            }
        }

        return new SurfaceLayout(matrix, width, height, fromAbove, overlay, scaleKind);
    }

    /// <summary>Rasterizes a layout, marked where the surface is tainted.</summary>
    internal byte[] Draw(SurfaceLayout laid, bool ions, FlightColoring? coloredBy)
    {
        // Now that the frame is settled: the mesh's bias is a number of pixels, and what a pixel
        // is worth in depth is the projection's to say.
        var bias = SurfaceCommand.MeshDepthBias(laid.Matrix, laid.Width);

        IEnumerable<PictureLayer> layers = _layers.Select(layer => layer.Name == "mesh" ? layer with { DepthBias = bias } : layer);

        if (ions && Ions is { } over)
        {
            // Nearer than the mesh lines, which it crosses, and lies along where the ion flies down one.
            layers = layers.Concat(over.Layers(coloredBy).Select(layer => layer with { DepthBias = 2.0 * bias }));
        }

        var rgb = Rasterizer.Draw(
            [.. layers.Select(StillCommand.Raster)],
            laid.Matrix,
            new RasterLighting(laid.FromAbove ? static (_, _, _) => 1.0 : SurfaceCommand.Brightness, 1.0),
            ColorRamp.Ground,
            laid.Width,
            laid.Height,
            lineWidth: 1.2,
            overlay: laid.Overlay);

        if (IsTainted(WarningsWith(ions)))
        {
            Rasterizer.Hatch(rgb, laid.Width, laid.Height);
        }

        return rgb;
    }
}
