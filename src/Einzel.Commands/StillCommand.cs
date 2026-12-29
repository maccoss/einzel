using System.Globalization;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Commands;

/// <summary>What <c>einzel render still</c> drew and where it put it.</summary>
public sealed record StillOutcome
{
    /// <summary>The model, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>The model document's content hash, so the picture can be tied to it (PRJ-3).</summary>
    public required string ModelHash { get; init; }

    /// <summary>The PNG written, or that would be written under <c>--dry-run</c>.</summary>
    public required string Artifact { get; init; }

    /// <summary>Whether it was actually written.</summary>
    public required bool Written { get; init; }

    /// <summary>Width in pixels.</summary>
    public required int Width { get; init; }

    /// <summary>Height in pixels.</summary>
    public required int Height { get; init; }

    /// <summary>The named view it was drawn from, or <c>camera</c> where a camera was given.</summary>
    public required string View { get; init; }

    /// <summary>The camera it was drawn from, as <c>--camera</c> spells it; absent for a named view.</summary>
    public string? Camera { get; init; }

    /// <summary>Which side of the cut the metal kept is on, <c>positive</c> or <c>negative</c>; absent with no cut.</summary>
    public string? CutKeeps { get; init; }

    /// <summary>What the cutting plane is colored by, <c>potential</c> or <c>field</c>; absent with no cut.</summary>
    public string? CutColor { get; init; }
    /// <summary>Which face of the cut the equipotentials are drawn on, <c>positive</c> or <c>negative</c>; absent with no cut.</summary>
    public string? CutLines { get; init; }

    /// <summary>Whether the conductors were drawn translucent.</summary>
    public required bool SeeThrough { get; init; }

    /// <summary>Whether a flight hidden by metal is drawn through it, as a pale line.</summary>
    public bool FlightsThroughMetal { get; init; }

    /// <summary>What the flights are colored by, <c>energy</c>, <c>mz</c> or <c>fate</c>; absent where none is drawn.</summary>
    public string? IonsColoredBy { get; init; }

    /// <summary>What each color means where the flights are colored by mass-to-charge; empty otherwise.</summary>
    public IReadOnlyList<IonColorJson> IonColors { get; init; } = [];

    /// <summary>Declared electrodes drawn, those hidden left out - not surfaces, of which a board is many.</summary>
    public required int Electrodes { get; init; }

    /// <summary>Every electrode of the model that has metal to draw, and what it holds.</summary>
    /// <remarks>What a click on one in the window reports, so an agent looking at the picture can ask too.</remarks>
    public IReadOnlyList<ElectrodeHolding> Holdings { get; init; } = [];

    /// <summary>The electrodes left out of the picture by <c>--hide</c>; empty when none was.</summary>
    public IReadOnlyList<string> Hidden { get; init; } = [];

    /// <summary>The plane the instrument was cut open on, or absent.</summary>
    public string? Cut { get; init; }

    /// <summary>Where along its normal, in millimeters; absent with no cut.</summary>
    public double? CutOffsetMm { get; init; }

    /// <summary>
    /// How far the plane is turned out of <see cref="Cut"/>, in degrees about its first axis and then
    /// about its second; absent where it is not.
    /// </summary>
    public IReadOnlyList<double>? CutTilt { get; init; }

    /// <summary>The instant the ions are drawn at, in microseconds; absent where only their paths are.</summary>
    public double? IonsAtUs { get; init; }

    /// <summary>How many ions are in flight at <see cref="IonsAtUs"/>; absent with it.</summary>
    public int? IonsInFlight { get; init; }

    /// <summary>The distance drawn on it; absent where none was asked for.</summary>
    public MeasuredSpanJson? Measured { get; init; }

    /// <summary>The ion whose path is drawn over the others; absent where none was asked for.</summary>
    public SelectedIonJson? SelectedIon { get; init; }

    /// <summary>How the ions were played, where the file is a film of them; absent for a still.</summary>
    public FilmOutcome? Film { get; init; }

    /// <summary>Equipotential levels drawn.</summary>
    public required int FieldLevels { get; init; }

    /// <summary>Trajectories drawn; none for a diffusive model, by RND-8.</summary>
    public required int Trajectories { get; init; }

    /// <summary>Density contours drawn.</summary>
    public required int DensityShells { get; init; }

    /// <summary>Whether a validity violation marked the picture with a hatched band.</summary>
    public required bool Tainted { get; init; }

    /// <summary>
    /// The true length of each arm of the scale indicator, in millimeters; absent when none
    /// was drawn - because <c>--no-scale</c> asked for none, or because the picture is too small
    /// to hold one.
    /// </summary>
    public double? ScaleMm { get; init; }

    /// <summary>The model axes the scale indicator has an arm along; empty when none was drawn.</summary>
    public IReadOnlyList<string> ScaleAxes { get; init; } = [];

    /// <summary>
    /// Which corner the scale indicator sits in - the one the instrument covers least; absent
    /// when none was drawn.
    /// </summary>
    public string? ScaleCorner { get; init; }

    /// <summary>Everything the viewport reported, which the PNG also carries (GRD-2).</summary>
    public required IReadOnlyList<WarningJson> Warnings { get; init; }
}

/// <summary>One color the flights of a picture are drawn in, and what it means.</summary>
/// <param name="Label">
/// The mass-to-charge, in daltons per elementary charge, and the names of the ions that have it; or how the flights ended.
/// </param>
/// <param name="Color">The color, as <c>#rrggbb</c>; a still draws a line a little darker, as everything lit is.</param>
/// <param name="Flights">How many flights have it, of all that were flown.</param>
public sealed record IonColorJson(string Label, string Color, int Flights)
{
    /// <summary>An entry of a key, as a file carries it.</summary>
    internal static IonColorJson Of(ViewportPicture.StopKeyEntry entry)
    {
        static int Channel(double value) => (int)Math.Clamp(Math.Round(255.0 * value), 0.0, 255.0);

        return new IonColorJson(
            entry.Label,
            string.Create(CultureInfo.InvariantCulture, $"#{Channel(entry.R):x2}{Channel(entry.G):x2}{Channel(entry.B):x2}"),
            entry.Count);
    }
}

/// <summary>
/// Draws a model to a PNG exactly as the interactive viewport draws it, with no window.
/// </summary>
/// <remarks>
/// <para>
/// <b>The same picture, not a similar one.</b> The scene comes from
/// <see cref="ViewportCommand.Execute(string, int, double?)"/>, its colors, layers and
/// translucency from <see cref="ViewportPicture.Compose"/>, and its camera from
/// <see cref="Framing"/> - each of them the thing the window draws from. What differs is only
/// who turns triangles into pixels: a GPU in the window, <see cref="Rasterizer"/> here.
/// </para>
/// <para>
/// <b>Why it exists at all</b> is the other half of AGT-2. An agent could already run every
/// analysis the window runs; it could not see what the window shows, so a person looking at a
/// viewport and an agent reasoning about the same model were looking at different things.
/// A still is what the window would have shown, as a file either of them can open.
/// </para>
/// <para>
/// <b>Headless</b>: RND-1 puts rendering in the engine, and this runs on a CI runner with no
/// display attached - the same claim the vector section makes, now for a shaded view.
/// </para>
/// </remarks>
public static class StillCommand
{
    /// <summary>Draws a model to a PNG.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="project">Where figures go by default.</param>
    /// <param name="view">A name from <see cref="ViewportPicture.Views"/>.</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="seeThrough">Whether to draw the conductors translucent.</param>
    /// <param name="outputPath">Where to write, or null to name it after the model.</param>
    /// <param name="dryRun">Whether to draw without writing.</param>
    /// <param name="scale">Whether to draw the scale indicator.</param>
    /// <param name="cut">The plane to cut the instrument open on, <c>xy</c>, <c>xz</c> or <c>yz</c>; null for none.</param>
    /// <param name="cutOffsetMm">Where along that plane's normal, in millimeters; null to let it be chosen (<see cref="CuttingPlane.Make"/>).</param>
    /// <param name="hide">
    /// Electrodes to leave out, each by its name or by the stem several share
    /// (<see cref="ViewportElectrodes.Covers"/>).
    /// </param>
    /// <param name="camera">
    /// A camera to draw from in place of the named view - one turned and zoomed by hand in the
    /// window, as <see cref="ViewportCamera.Still"/> spells it; null for the named view.
    /// </param>
    /// <param name="cutKeepsPositive">
    /// Which side of the cut keeps its metal: true the side the plane's normal points to, false the
    /// other; null for the side away from the viewer, which opens the plane toward them.
    /// </param>
    /// <param name="cutByStrength">Whether to color the cutting plane by the field's strength rather than by the potential.</param>
    /// <param name="cutTilt">How far the cut is turned out of <paramref name="cut"/>; none by default.</param>
    /// <param name="ionsAtUs">An instant of the flight, in microseconds, to draw the ions themselves at, as dots on their paths; null for the paths alone.</param>
    /// <param name="film">
    /// How to play the ions, to write the picture as a film of them - a GIF - in place of a PNG; null for a still.
    /// </param>
    /// <param name="cutLinesPositive">
    /// Which face of the cut the equipotentials are drawn on: true the face the plane's normal
    /// points out of, false the other; null for the face toward the viewer. The window keeps the
    /// face it first opened toward however the camera turns afterwards, so a picture saved from it
    /// names the face rather than leaving it to this camera.
    /// </param>
    /// <param name="throughMetal">Whether to draw the part of a flight that metal hides, as a pale line over the metal.</param>
    /// <param name="coloredBy">What to color the flights by, and the ions on them.</param>
    /// <param name="measured">A distance to draw with its length, or null.</param>
    /// <param name="selected">An ion to draw the path of over the others, or null. In a film the mark on it goes along with the ion.</param>
    /// <returns>What was drawn and where it went.</returns>
    /// <exception cref="ArgumentException">The model path is blank, or the view has no such name.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is outside 16 to 8192 pixels.</exception>
    /// <exception cref="Core.Errors.EinzelException">The model does not validate.</exception>
    public static StillOutcome Execute(
        string modelPath,
        ProjectLayout project,
        string view = "iso",
        int width = 1600,
        int height = 1000,
        bool seeThrough = false,
        string? outputPath = null,
        bool dryRun = false,
        bool scale = true,
        IReadOnlyList<string>? hide = null,
        string? cut = null,
        double? cutOffsetMm = null,
        StillCamera? camera = null,
        bool? cutKeepsPositive = null,
        bool cutByStrength = false,
        bool? cutLinesPositive = null,
        CutTilt cutTilt = default,
        bool throughMetal = false,
        double? ionsAtUs = null,
        FilmRequest? film = null,
        FlightColoring coloredBy = FlightColoring.Energy,
        MeasuredSpan? measured = null,
        SelectedIon? selected = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 16);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, 8192);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, 8192);

        if (!ViewportPicture.Views.TryGetValue(view, out var angles))
        {
            throw new ArgumentException(
                $"no view named '{view}'; the named views are "
                + string.Join(", ", ViewportPicture.Views.Keys),
                nameof(view));
        }

        if (camera is not null)
        {
            view = "camera";
            angles = (camera.Azimuth, camera.Elevation);
        }

        var absolute = Path.GetFullPath(modelPath);
        var path = outputPath is { } named
            ? Path.GetFullPath(named)
            : Path.Combine(project.Figures, Path.GetFileNameWithoutExtension(absolute) + (film is null ? ".still.png" : ".film.gif"));
        var outFlag = outputPath is null ? null : "out";

        // Before the model is drawn: a destination that is a directory, or the model itself, is
        // known without rasterizing anything.
        ArtifactFiles.CheckAll([(outFlag, path)], absolute);

        var text = File.ReadAllText(absolute);
        var hash = ModelHash.Of(text);
        var hidden = Hidden(text, absolute, hide ?? []);

        // From the text the hash is of, so that a picture is never stamped with another model's.
        var outcome = ViewportCommand.ExecuteText(absolute, text);
        var opened = cut is null ? null : CuttingPlane.Make(outcome, cut, cutOffsetMm, cutByStrength, cutTilt);
        var framing = camera is not null
            ? Framing.Showing(camera, outcome)
            : Framing.Measure(outcome, angles.Azimuth, angles.Elevation);

        // A camera says what it shows. A named view shows everything, and a tilted plane may reach
        // past the instrument it cuts.
        if (camera is null && opened is { Corners.Count: > 0 })
        {
            framing = framing.Union(Framing.Around(opened.Corners, angles.Azimuth, angles.Elevation));
        }

        // The instant and the rate have a strip of their own above the picture: over it, they run
        // through the top of any instrument that fills the frame.
        var strip = ionsAtUs is not null || film is not null ? StripFor(width, height) : 0;
        var scene = height - strip;
        var matrix = framing.Matrix((double)width / scene);

        // Opened toward the viewer, whichever view it is drawn from, unless a side is named: the
        // window keeps the side it first opened toward, and may have been turned round since.
        opened = opened?.Facing(matrix);

        if (opened is not null && cutKeepsPositive is { } keeps)
        {
            opened = opened with { KeepsPositive = keeps };
        }

        if (opened is not null && cutLinesPositive is { } lines)
        {
            opened = opened with { LinesOnPositive = lines };
        }
        var layers = ViewportPicture.Compose(
            outcome, seeThrough ? ViewportPicture.SeeThroughOpacity : 1.0, hidden, opened, throughMetal: throughMetal, coloredBy: coloredBy);
        var played = ionsAtUs is { } instant ? Played(outcome, instant) : film is not null ? Played(outcome, null) : null;
        var ion = selected is null ? null : PictureNotes.Find(outcome, selected, ionsAtUs);
        var instants = film is null ? [] : Film.Instants(played!, film, width, height);

        if (played is not null)
        {
            layers = ViewportPicture.WhilePlayed(layers);
        }

        if (opened is not null)
        {
            outcome = outcome with { Warnings = [.. outcome.Warnings, .. opened.Warnings] };
        }

        // Drawn, and so said on the file, only where metal is solid enough to hide a flight.
        var through = throughMetal && !seeThrough;
        var tainted = outcome.Warnings.Any(w => w.Severity == WarningSeverity.ValidityViolation);

        // Sized from the same matrix the picture is drawn with, and kept above the hatched
        // band a tainted picture carries, so the band cannot strike the ruler through.
        var ruler = scale
            ? ScaleIndicator.For(
                matrix,
                width,
                scene,
                ScaleIndicator.TextHeightFor(width, scene),
                tainted ? Rasterizer.HatchHeight(scene) : 0.0,
                layers)
            : null;

        IReadOnlyList<RasterLayer> raster = [.. layers.Select(Raster)];
        var onFlights = ViewportPicture.OnFlights(matrix, ViewportPicture.FlightShift(outcome, opened));

        byte[] Draw(double? at, string? rate)
        {
            var rgb = Rasterizer.Draw(
                raster,
                matrix,
                new RasterLighting(ViewportPicture.Brightness, ViewportPicture.LineBrightness),
                ColorRamp.Ground,
                width,
                scene,
                overlay: Overlay(
                    ruler,
                    ViewportPicture.StopCrosses(outcome, onFlights, width, scene, at),
                    at is { } us ? Dots(played!, us, onFlights, width, scene, coloredBy) : null,
                    ion is null ? null : PictureNotes.Flight(
                        film is null ? ion : ViewportFlights.On(outcome, ion.Path, at ?? ion.AtUs), onFlights, width, scene),
                    measured is null ? null : PictureNotes.Measured(measured, matrix, width, scene)));

            if (tainted)
            {
                Rasterizer.Hatch(rgb, width, scene);
            }

            return strip == 0 ? rgb : [.. Strip(played!, at!.Value, rate, width, strip), .. rgb];
        }

        IReadOnlyList<IonColorJson> key =
        [
            .. FlightColors.Key(outcome, coloredBy).Select(IonColorJson.Of),
        ];

        if (!dryRun)
        {
            var said = Provenance(
                absolute, hash, view, angles, width, height, seeThrough, through, outcome, ruler, hidden, opened, camera, ionsAtUs is { } at ? played!.Clock(at) : null, coloredBy);

            // A color with no number beside it says nothing to somebody handed the file.
            if (outcome.Trajectories.Count > 0)
            {
                said.Add(("Ion colors", Coloring(coloredBy, key)));
            }

            if (ion is not null)
            {
                said.Add(("Ion", $"the dark violet path is one ion's, drawn over what is in front of it. {ion.Title}: {string.Join("; ", film is null ? ion.Lines() : ion.Lines().Where(l => !l.StartsWith("Here", StringComparison.Ordinal)))}"));
            }

            if (measured is not null)
            {
                said.Add(("Measured", $"the blue line is {measured.Length}, --measure-mm {measured.Spelling}"));
            }

            ArtifactFiles.Write(
                outFlag,
                path,
                film is null
                    ? PngWriter.Write(Draw(ionsAtUs, null), width, height, said)
                    : Film.Shoot(played!, instants, film, (us, rate) => Draw(us, rate), width, height, string.Join("\n", said.Select(t => $"{t.Keyword}: {t.Text}"))),
                absolute);
        }

        return new StillOutcome
        {
            ModelPath = absolute,
            ModelHash = hash,
            Artifact = path,
            Written = !dryRun,
            Width = width,
            Height = height,
            View = view,
            Camera = camera?.Spelling,
            CutKeeps = opened is null ? null : opened.KeepsPositive ? "positive" : "negative",
            CutColor = opened is null ? null : opened.ByStrength ? "field" : "potential",
            CutLines = opened is null ? null : opened.LinesOnPositive ? "positive" : "negative",
            SeeThrough = seeThrough,
            FlightsThroughMetal = through,
            IonsColoredBy = outcome.Trajectories.Count > 0 ? FlightColors.Spelling(coloredBy) : null,
            IonColors = key,
            Electrodes = ViewportPicture.Shown(outcome, hidden).Select(c => c.Name).Distinct(StringComparer.Ordinal).Count(),
            Holdings = ViewportElectrodes.Of(outcome),
            Hidden = [.. hidden.Order(StringComparer.Ordinal)],
            Cut = opened?.Plane,
            CutOffsetMm = opened?.OffsetMm,
            CutTilt = opened is null || opened.Tilt.None ? null : [opened.Tilt.First, opened.Tilt.Second],
            IonsAtUs = ionsAtUs,
            IonsInFlight = ionsAtUs is { } shown ? played!.Ions(shown).Count : null,
            Measured = measured is null ? null : new MeasuredSpanJson(
                [measured.From.X, measured.From.Y, measured.From.Z], [measured.To.X, measured.To.Y, measured.To.Z], measured.LengthMm, measured.Length),
            SelectedIon = ion is null ? null : new SelectedIonJson(ion.Title, ion.AtUs, ion.Lines()),
            Film = film is null ? null : Film.Said(played!, instants, film),
            FieldLevels = outcome.Equipotentials.Count,
            Trajectories = outcome.Trajectories.Count,
            DensityShells = outcome.Density.Count,
            Tainted = tainted,
            ScaleMm = ruler?.LengthMm,
            ScaleAxes = ruler is null ? [] : [.. ruler.Arms.Select(a => a.Axis)],
            ScaleCorner = ruler?.Corner,
            Warnings = [.. outcome.Warnings.Select(w => new WarningJson
            {
                Code = w.Code,
                Message = w.Message,
                Severity = w.Severity.ToString(),
                Suppressible = w.IsSuppressible,
            })],
        };
    }

    /// <summary>What the colors of the flights mean, in words.</summary>
    internal static string Coloring(FlightColoring by, IReadOnlyList<IonColorJson> key) => by switch
    {
        FlightColoring.MassToCharge => "by m/z: " + string.Join(", ", key.Select(entry => $"{entry.Label} {entry.Color}")),
        FlightColoring.Fate => "by how each flight ended: green arrived, red lost, amber still flying or given up on",
        _ => "by kinetic energy",
    };

    /// <summary>The electrodes asked to be left out, checked against the model before it is solved.</summary>
    private static IReadOnlySet<string> Hidden(string text, string absolute, IReadOnlyList<string> hide)
    {
        if (hide.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        return ViewportElectrodes.Hidden(ModelFile.Compiled(absolute, text), hide);
    }

    /// <summary>A composed layer, as the rasterizer takes it.</summary>
    /// <remarks>
    /// A copy of shape and nothing else: every decision was made in the composition, and the
    /// two record types exist separately only because <c>Einzel.Render</c> may not reference
    /// the command layer.
    /// </remarks>
    internal static RasterLayer Raster(PictureLayer layer) =>
        new(
            [.. layer.Meshes.Select(m => new RasterMesh(m.VerticesMm, m.Normals, m.Triangles, m.R, m.G, m.B, m.Colors))],
            [.. layer.Lines.Select(l => new RasterLine(l.PointsMm, l.R, l.G, l.B, l.SegmentColors))],
            layer.Alpha,
            layer.WritesDepth,
            layer.DepthBias,
            layer.Name,
            layer.Behind) { LineWidthPx = layer.LineWidthPx, Rank = layer.Rank };

    /// <summary>The marks where flights stopped and the scale indicator, as the rasterizer draws them: strokes in pixels.</summary>
    /// <remarks>
    /// Every stroke comes from <see cref="ViewportPicture.StopCrosses"/> and
    /// <see cref="ScaleIndicator.Strokes"/>, which the window draws too; this only changes the
    /// records' shape, for the reason <see cref="Raster"/> gives. The stop marks go first, so the
    /// ruler is drawn over one that lands under it.
    /// </remarks>
    internal static RasterOverlay? Overlay(
        ScaleIndicator? ruler, IReadOnlyList<StopCross> stops, RasterOverlay? ions = null, RasterOverlay? flight = null, RasterOverlay? measured = null)
    {
        if (ruler is null && stops.Count == 0 && ions is null && flight is null && measured is null)
        {
            return null;
        }

        var (r, g, b) = ScaleIndicator.Ink;
        var strokes = new List<OverlayStroke>(stops.Count);

        strokes.AddRange(stops.Select(s => new OverlayStroke(s.PointsPx, s.R, s.G, s.B, ViewportPicture.StopLineWidthPx)));

        if (ruler is not null)
        {
            strokes.AddRange(ruler.Strokes().Select(s => new OverlayStroke(s.PointsPx, r, g, b, s.WidthPx)));
        }

        // The ions over the marks and the ruler: they are what the picture is of. What was asked about is over the marks too.
        strokes.AddRange(measured?.Strokes ?? []);
        strokes.AddRange(flight?.Strokes ?? []);
        strokes.AddRange(ions?.Strokes ?? []);

        return new RasterOverlay(strokes, [.. ions?.Texts ?? [], .. measured?.Texts ?? []], ScaleIndicator.LineWidthPx);
    }

    /// <summary>A bundle's playback, for an instant that is in it.</summary>
    /// <exception cref="EinzelException">There are no flights to play, or the instant is outside them.</exception>
    internal static FlightPlayback Played(ViewportOutcome outcome, double? atUs)
    {
        EinzelException Refused(string constraint, string suggestion) => new(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = atUs is null ? "/" : FlagPath.Of("ions-at-us"),
            Constraint = constraint,
            Suggestion = suggestion,
        });

        if (FlightPlayback.Of(outcome) is not { } playback)
        {
            throw Refused(
                "this model draws no ions with places: it is stepped as a density, or no flight in it lasted",
                "draw it without its ions");
        }

        // A window's field may be added up from ones it holds and a still's is solved afresh, so the last
        // ion stops a part in a billion sooner or later; and the end is read off a printed number.
        var slack = 1e-5 * (playback.EndUs - playback.StartUs);

        if (atUs is not null && !(atUs >= playback.StartUs - slack && atUs <= playback.EndUs + slack))
        {
            throw Refused(
                string.Create(CultureInfo.InvariantCulture, $"the ions fly from {playback.StartUs:G6} to {playback.EndUs:G6} us; got {atUs:G6}"),
                "choose an instant between them");
        }

        return playback;
    }

    /// <summary>The ions at an instant, as disks with a dark rim, over everything, with their trails under them all.</summary>
    private static RasterOverlay Dots(FlightPlayback playback, double atUs, double[] matrix, int width, int height, FlightColoring coloredBy)
    {
        var (ir, ig, ib) = ScaleIndicator.Ink;
        var radius = FlightPlayback.DotRadiusPxFor(width, height, playback.Flown);
        var strokes = new List<OverlayStroke>();

        foreach (var trail in playback.Trails(atUs, matrix, width, height, coloredBy))
        {
            strokes.Add(new OverlayStroke([trail.FromX, trail.FromY, trail.ToX, trail.ToY], trail.R, trail.G, trail.B, trail.WidthPx));
        }

        foreach (var dot in playback.Dots(atUs, matrix, width, height, coloredBy))
        {
            // A line with no length and round ends is a disk.
            double[] at = [dot.X, dot.Y, dot.X, dot.Y];
            strokes.Add(new OverlayStroke(at, ir, ig, ib, 2.0 * radius));
            strokes.Add(new OverlayStroke(at, dot.R, dot.G, dot.B, 2.0 * radius * FlightPlayback.DotColored));
        }

        return new RasterOverlay(strokes, [], ScaleIndicator.LineWidthPx);
    }

    /// <summary>How many rows above a picture of its ions say when it is and how fast it goes.</summary>
    /// <remarks>The same for a still, which has no rate, so that a film's frame is the still at its instant.</remarks>
    internal static int StripFor(int width, int height) =>
        Math.Min((int)Math.Ceiling(4.0 * ScaleIndicator.TextHeightFor(width, height)), Math.Max(height - 16, 0));

    /// <summary>The strip: the instant and its phase, and under it what a second of the film shows.</summary>
    private static byte[] Strip(FlightPlayback playback, double atUs, string? rate, int width, int height)
    {
        var (ir, ig, ib) = ScaleIndicator.Ink;
        var textHeight = height / 4.0;

        // No wider than the picture: a phase is called what its author called it.
        OverlayText Written(string words, double size, double down)
        {
            var fits = Math.Min(size, size * (width - (2.0 * textHeight)) / StrokeFont.Width(words, size));

            return new(words, textHeight + (0.5 * StrokeFont.Width(words, fits)), down, fits, ir, ig, ib);
        }

        List<OverlayText> texts = [Written(playback.Clock(atUs), textHeight, 1.3 * textHeight)];

        if (rate is not null)
        {
            texts.Add(Written(rate, 0.7 * textHeight, 2.9 * textHeight));
        }

        return Rasterizer.Draw(
            [],
            [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1],
            new RasterLighting(ViewportPicture.Brightness, ViewportPicture.LineBrightness),
            ColorRamp.Ground,
            width,
            height,
            overlay: new RasterOverlay([], texts, ScaleIndicator.LineWidthPx));
    }

    private static List<(string Keyword, string Text)> Provenance(
        string model,
        string hash,
        string view,
        (double Azimuth, double Elevation) angles,
        int width,
        int height,
        bool seeThrough,
        bool through,
        ViewportOutcome outcome,
        ScaleIndicator? ruler,
        IReadOnlySet<string> hidden,
        ViewportCut? cut,
        StillCamera? camera,
        string? ionsAt,
        FlightColoring coloredBy)
    {
        var text = new List<(string, string)>
        {
            ("Title", camera is null ? $"{Path.GetFileName(model)}, {view} view" : $"{Path.GetFileName(model)}, from a camera"),
            ("Software", $"einzel {EngineBuild.Version}, solver behavior {EngineBuild.SolverBehaviorVersion}"),
            ("Source", $"{Path.GetFileName(model)} {hash}"),
            ("Description", string.Create(
                CultureInfo.InvariantCulture,
                $"einzel render still, view {view} (azimuth {angles.Azimuth:G}, elevation {angles.Elevation:G}), {width} by {height} px, orthographic; {outcome.ElectrodeCount()} electrodes{(seeThrough ? " drawn translucent" : string.Empty)}, {outcome.Equipotentials.Count} equipotential levels, {outcome.Trajectories.Count} trajectories, {outcome.Density.Count} density contours")),
        };

        // A pale line over an electrode is not on it: somebody handed the file is told.
        if (through)
        {
            text.Add(("Flights", "the pale lines are flights behind the metal they are drawn over"));
        }

        if (ionsAt is not null)
        {
            text.Add(("Ions", $"the dots are the ions at {ionsAt}, {(coloredBy == FlightColoring.Energy ? "colored by their energy there" : "each the color of its flight")}; each is put on its drawn path in proportion to the time between two of its points"));
        }

        // The camera in the words that draw it again.
        if (camera is not null)
        {
            text.Add(("Camera", $"--camera {camera.Spelling}: azimuth and elevation in degrees, the center's x, y and z and the half-width and half-height of the region shown, in millimeters"));
        }

        // A picture with metal missing says so: somebody handed the file cannot see what is not there.
        if (hidden.Count > 0)
        {
            text.Add(("Hidden", "electrodes of the model left out of this picture: "
                + string.Join(", ", hidden.Order(StringComparer.Ordinal))));
        }

        if (cut is not null)
        {
            text.Add(("Cut", string.Create(
                CultureInfo.InvariantCulture,
                $"opened on the {cut.Plane} plane {cut.Place}, the metal {cut.Removed} left out; the plane is colored by {(cut.StrengthScale is { } strength ? $"the strength of the electric field there, logarithmically from {strength.Low:G3} to {strength.High:G3} V/m (the 99th percentile on the plane, stronger drawn at that end)" : "the potential there, on the electrodes' scale")}, and metal it passes through is drawn dark")));
        }

        // The scale in words as well as in lines, because the lines are only as good as the
        // pixels they survive being resized into.
        if (ruler is not null)
        {
            text.Add(("Scale", $"each arm of the ruler in the {ruler.Corner} is {ruler.Label} along the model's {string.Join(", ", ruler.Arms.Select(a => a.Axis))} axis, drawn with the picture's own projection"));
        }

        // Every warning, not only the violations the band marks: a PNG travels without the
        // JSON that described it, so what qualified the picture has to travel inside it.
        for (var i = 0; i < outcome.Warnings.Count; i++)
        {
            var w = outcome.Warnings[i];
            text.Add(($"Warning {i + 1}", $"[{w.Severity}] {w.Code}: {w.Message}"));
        }

        return text;
    }
}
