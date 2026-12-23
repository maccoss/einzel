using System.Globalization;
using System.Text.Json;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Io;
using Einzel.Project;
using Einzel.Render;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>How the values of a plotted series are marked.</summary>
public enum PlotMark
{
    /// <summary>A line through the values, with a mark at each where there are few enough to tell apart.</summary>
    Line,

    /// <summary>A histogram: <see cref="PlotSeries.X"/> holds the edges, one more of them than there are values.</summary>
    Bars,

    /// <summary>A mark at each value and nothing between them.</summary>
    Points,
}

/// <summary>One axis of a plot.</summary>
/// <param name="Label">What it measures, in words.</param>
/// <param name="Unit">The unit the values are in, or <c>1</c> for a number without one.</param>
/// <param name="Logarithmic">Whether it is spaced by ratio rather than by difference.</param>
public sealed record PlotAxis(string Label, string Unit, bool Logarithmic = false)
{
    /// <summary>Values the axis reaches whether or not anything is plotted there yet, or empty.</summary>
    public IReadOnlyList<double> Reaches { get; init; } = [];

    /// <summary>The label and unit as they are written beside the axis.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Text => Unit is "1" or "" ? Label : $"{Label} ({Unit})";
}

/// <summary>One set of values on a plot.</summary>
/// <param name="Name">What they are of; shown in a legend where there is more than one set.</param>
/// <param name="Mark">How they are marked.</param>
/// <param name="X">Where each value is, or for <see cref="PlotMark.Bars"/> the edges of the bins.</param>
/// <param name="Y">The values; null where there is none, which is a gap and not a zero.</param>
public sealed record PlotSeries(
    string Name, PlotMark Mark, IReadOnlyList<double> X, IReadOnlyList<double?> Y);

/// <summary>A value drawn right across a plot, for the rest to be read against.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Value">Where it is on the vertical axis.</param>
public sealed record PlotReference(string Name, double Value);

/// <summary>A place along a scan that gave no value, and why.</summary>
/// <param name="X">Where.</param>
/// <param name="Why">What the model or the run said.</param>
public sealed record PlotGap(double X, string Why);

/// <summary>A plot of something a project has stored.</summary>
public sealed record PlotOutcome
{
    /// <summary>Which plot this is: one of <see cref="Available"/>.</summary>
    public required string Of { get; init; }

    /// <summary>Every plot the same stored document can give, this one included.</summary>
    public required IReadOnlyList<string> Available { get; init; }

    /// <summary>What is plotted, in a phrase.</summary>
    public required string Title { get; init; }

    /// <summary>The horizontal axis.</summary>
    public required PlotAxis X { get; init; }

    /// <summary>The vertical axis.</summary>
    public required PlotAxis Y { get; init; }

    /// <summary>What is drawn.</summary>
    public required IReadOnlyList<PlotSeries> Series { get; init; }

    /// <summary>A value drawn across the plot, or null.</summary>
    public PlotReference? Reference { get; init; }

    /// <summary>Places a scan tried and got no value from.</summary>
    public IReadOnlyList<PlotGap> Gaps { get; init; } = [];

    /// <summary>What a reader needs to know to read it: how many ions, how wide a bin.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>The caveats the plotted numbers were stored with, and any of the plot's own (GRD-2).</summary>
    public IReadOnlyList<WarningJson> Warnings { get; init; } = [];

    /// <summary>Whether the model has been edited since what is plotted was stored.</summary>
    /// <remarks>
    /// The same thing the <see cref="PlotCommand.ModelChangedCode"/> warning says, for a caller
    /// that may not use the type a warning is written in: the window reaches the platform through
    /// this assembly alone (UI-1).
    /// </remarks>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ModelChanged => Warnings.Any(w => w.Code == PlotCommand.ModelChangedCode);

    /// <summary>What qualifies the plot, each once and in words, but for the model having changed.</summary>
    /// <returns>A sentence or two for each.</returns>
    /// <remarks>Here for the window, which may not reach the record a stored warning is read into.</remarks>
    public IReadOnlyList<string> QualifiedBy() =>
    [
        .. Warnings
            .Where(w => w.Severity is nameof(WarningSeverity.ValidityViolation) or nameof(WarningSeverity.Qualified) && w.Code != PlotCommand.ModelChangedCode)
            .Select(w => WarningWords.Of(w.Code, w.Severity == nameof(WarningSeverity.ValidityViolation))?.Text ?? w.Message)
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>The stored document it was read from.</summary>
    public required string SourcePath { get; init; }

    /// <summary>The model the stored document is about, or null where no manifest names one.</summary>
    public string? ModelPath { get; init; }

    /// <summary>The hash of the model as it was run, or null.</summary>
    public string? ModelHash { get; init; }

    /// <summary>What was written, or would be.</summary>
    public IReadOnlyList<string> Artifacts { get; init; } = [];

    /// <summary>Whether anything was written.</summary>
    public bool Written { get; init; }
}

/// <summary>
/// Plots what a project has stored: a run's arrival times, where its ions landed, a scan's curve.
/// </summary>
/// <remarks>
/// <para>
/// <b>A plot is of a stored result and runs nothing.</b> What it shows is what
/// <c>einzel run</c> or <c>einzel scan</c> wrote, so it cannot disagree with them, and drawing
/// one costs nothing however long the run took. Where the model has been edited since, the plot
/// says so rather than refusing: it is still a true account of the run.
/// </para>
/// <para>
/// <b>One account for both surfaces.</b> The window's plots and <c>einzel render plot</c> are
/// this outcome laid out by <see cref="PlotDrawing"/>, so a figure saved from the window is the
/// figure the command line writes.
/// </para>
/// </remarks>
public static class PlotCommand
{
    /// <summary>Arrival times, as a histogram of ions or as a spectrum of a density.</summary>
    public const string Arrivals = "arrivals";

    /// <summary>Where each counted ion ended, across the detector.</summary>
    public const string Landing = "landing";

    /// <summary>A figure of merit against the parameter a scan varied.</summary>
    public const string Scan = "scan";

    /// <summary>The plots there are, in the order they are offered.</summary>
    public static readonly IReadOnlyList<string> Kinds = [Arrivals, Landing, Scan];

    /// <summary>The fewest bins a histogram may be asked for.</summary>
    public const int FewestBins = 2;

    /// <summary>The most bins a histogram may be asked for.</summary>
    public const int MostBins = 2000;

    /// <summary>A plot's width on paper when none is asked for, in millimeters.</summary>
    public const double DefaultWidthMm = 120.0;

    /// <summary>What the warning on a plot of a since-edited model is called.</summary>
    public const string ModelChangedCode = "plot.model-changed";

    private const int SpectrumPoints = 240;

    private const string ResultEnding = ".result.json";
    private const string ScanEnding = ".scan.json";

    private const string SearchEnding = ".optimize.json";

    private static bool IsStudy(string path) =>
        path.EndsWith(ScanEnding, StringComparison.OrdinalIgnoreCase) || path.EndsWith(SearchEnding, StringComparison.OrdinalIgnoreCase);
    private const string ArrivalsEnding = ".arrivals.csv";

    /// <summary>Finds the stored document a path stands for.</summary>
    /// <param name="path">A stored result, a stored scan, or a model whose result is wanted.</param>
    /// <param name="project">Where the model's results are kept.</param>
    /// <returns>The stored document.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="EinzelException">There is nothing stored there to plot.</exception>
    /// <remarks>
    /// A model is taken as well as a result because a person has a model open and not a result:
    /// <c>einzel render plot models/lens.json</c> plots the last run of it.
    /// </remarks>
    public static string Stored(string path, ProjectLayout project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);

        var full = Path.GetFullPath(path);

        if (full.EndsWith(ResultEnding, StringComparison.OrdinalIgnoreCase) || IsStudy(full))
        {
            return File.Exists(full)
                ? full
                : throw Nothing(full, "there is no such file", "run the model or the scan first; 'einzel project' lists what is stored");
        }

        var result = ResultOf(full, project);

        return File.Exists(result)
            ? result
            : throw Nothing(
                full,
                File.Exists(full) ? $"it has no stored result: {result} is not there" : "there is no such file",
                $"run it first: einzel run {path}");
    }

    /// <summary>The project a model's results are kept in: the one it is in, or its own folder.</summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>The project.</returns>
    public static ProjectLayout ProjectOf(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var full = Path.GetFullPath(modelPath);

        return ProjectLayout.Find(full) ?? new ProjectLayout(Path.GetDirectoryName(full)!);
    }

    /// <summary>Where a model's stored result is, whether or not there is one.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="project">The project it is in.</param>
    /// <returns>The path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public static string ResultOf(string modelPath, ProjectLayout project)
    {
        ArgumentNullException.ThrowIfNull(project);

        return Path.Combine(project.Results, Path.GetFileNameWithoutExtension(modelPath) + ResultEnding);
    }

    /// <summary>The scans and searches a project has stored of one model, newest first.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="project">The project it is in.</param>
    /// <returns>Their paths.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public static IReadOnlyList<string> ScansOf(string modelPath, ProjectLayout project)
    {
        ArgumentNullException.ThrowIfNull(project);

        if (!Directory.Exists(project.Results))
        {
            return [];
        }

        return
        [
            .. Directory.EnumerateFiles(project.Results, "*.json")
                .Where(IsStudy)
                .Where(path => ModelOf(path).Path is { } model && ArtifactFiles.Same(model, modelPath))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ThenBy(path => path, StringComparer.Ordinal),
        ];
    }

    /// <summary>Reads a stored result or scan as a plot.</summary>
    /// <param name="storedPath">What <see cref="Stored"/> found.</param>
    /// <param name="of">Which plot, or null for the first it can give.</param>
    /// <param name="bins">How many bins a histogram has, or null to choose from the spread.</param>
    /// <returns>The plot.</returns>
    /// <exception cref="EinzelException">
    /// The document does not read, or holds nothing of the kind asked for.
    /// </exception>
    public static PlotOutcome Read(string storedPath, string? of = null, int? bins = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storedPath);

        if (bins is < FewestBins or > MostBins)
        {
            throw OutOfRange(
                "bins",
                string.Create(CultureInfo.InvariantCulture, $"a histogram has between {FewestBins} and {MostBins} bins, not {bins}"),
                "leave the bin count out to have it chosen from the spread");
        }

        var full = Path.GetFullPath(storedPath);
        var text = File.ReadAllText(full);

        return Dated(full.EndsWith(ScanEnding, StringComparison.OrdinalIgnoreCase)
            ? OfScan(full, Parsed<ScanOutcome>(full, text), of)
            : IsStudy(full) ? OfSearch(full, Parsed<OptimizeOutcome>(full, text), of)
            : OfRun(full, Parsed<RunOutcome>(full, text), of, bins));
    }

    /// <summary>The plot of a scan, finished or still being made.</summary>
    /// <param name="sourcePath">The study or the stored scan.</param>
    /// <param name="scan">What it has found so far.</param>
    /// <returns>The plot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scan"/> is null.</exception>
    public static PlotOutcome OfScan(string sourcePath, ScanOutcome scan)
    {
        ArgumentNullException.ThrowIfNull(scan);

        return OfScan(sourcePath, scan, null);
    }

    /// <summary>The plot of a search over one parameter, finished or still going.</summary>
    /// <param name="sourcePath">The study or the stored search.</param>
    /// <param name="search">What it has found so far.</param>
    /// <returns>The plot: every place tried as a curve, the best marked on it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="search"/> is null.</exception>
    /// <exception cref="EinzelException">The search is over several parameters, or kept nothing it tried.</exception>
    public static PlotOutcome OfSearch(string sourcePath, OptimizeOutcome search)
    {
        ArgumentNullException.ThrowIfNull(search);

        return OfSearch(sourcePath, search, null);
    }

    /// <summary>Draws a plot to a file, and its values to another where asked.</summary>
    /// <param name="plot">The plot.</param>
    /// <param name="project">Where figures go when no file is named.</param>
    /// <param name="output">The figure's path, or null for one under <c>figures/</c>.</param>
    /// <param name="format">Which format, or null to take it from the path.</param>
    /// <param name="csv">Where to write the values, or null.</param>
    /// <param name="widthMm">The figure's width on paper, in millimeters.</param>
    /// <param name="dryRun">Say what would be written and write nothing (CLI-4).</param>
    /// <returns>The plot, with what was written.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">A destination cannot be written.</exception>
    public static PlotOutcome Write(
        PlotOutcome plot,
        ProjectLayout project,
        string? output = null,
        FigureFormat? format = null,
        string? csv = null,
        double widthMm = DefaultWidthMm,
        bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(project);

        if (!(widthMm >= 30.0 && widthMm <= 1000.0))
        {
            throw OutOfRange(
                "width-mm",
                string.Create(CultureInfo.InvariantCulture, $"a plot is between 30 and 1000 mm wide, not {widthMm:G6}"),
                "160 is a page and 80 a column");
        }

        var chosen = format ?? (output?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) == true ? FigureFormat.Pdf : FigureFormat.Svg);

        var figure = Path.GetFullPath(output ?? Path.Combine(
            project.Figures, $"{StemOf(plot.SourcePath)}.{plot.Of}.{(chosen == FigureFormat.Pdf ? "pdf" : "svg")}"));

        List<(string? Flag, string Path)> destinations = [(output is null ? null : "out", figure)];

        if (csv is not null)
        {
            destinations.Add(("csv", Path.GetFullPath(csv)));
        }

        ArtifactFiles.CheckAll(destinations, plot.SourcePath, plot.ModelPath);

        if (!dryRun)
        {
            var scene = Scene(plot, widthMm);

            List<(string? Flag, string Path, byte[] Content)> files =
                [(destinations[0].Flag, figure, chosen == FigureFormat.Pdf ? PdfWriter.Write(scene) : ArtifactFiles.Utf8(SvgWriter.Write(scene)))];

            if (csv is not null)
            {
                files.Add(("csv", destinations[1].Path, ArtifactFiles.Utf8(Table(plot))));
            }

            ArtifactFiles.WriteAll(files, plot.SourcePath, plot.ModelPath);
        }

        return plot with { Artifacts = [.. destinations.Select(d => d.Path)], Written = !dryRun };
    }

    /// <summary>Draws a plot to a named file, in the format its name ends in.</summary>
    /// <param name="plot">The plot.</param>
    /// <param name="project">The project it is of.</param>
    /// <param name="destination">The file, ending in <c>.svg</c> or <c>.pdf</c>.</param>
    /// <returns>The plot, with what was written.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="EinzelException">The destination cannot be written.</exception>
    /// <remarks>
    /// For the window. A call to <see cref="Write"/> names the renderer's format type even where
    /// it is left out, and the window must not depend on the renderer (UI-1).
    /// </remarks>
    public static PlotOutcome Save(PlotOutcome plot, ProjectLayout project, string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        return Write(plot, project, destination);
    }

    /// <summary>A plot's values as a table, one row per value.</summary>
    /// <param name="plot">The plot.</param>
    /// <returns>CSV, with what the columns are and the caveats in comment lines above.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plot"/> is null.</exception>
    public static string Table(PlotOutcome plot)
    {
        ArgumentNullException.ThrowIfNull(plot);

        var bars = plot.Series.Any(s => s.Mark == PlotMark.Bars);

        // Comment lines end themselves; the rows are ended here.
        var text = new System.Text.StringBuilder();

        foreach (var said in new[] { plot.Title, "x: " + plot.X.Text, "y: " + plot.Y.Text, "from " + plot.SourcePath }
            .Concat(plot.Notes)
            .Concat(plot.Warnings.Select(w => $"{w.Severity}: {w.Code}: {w.Message}")))
        {
            text.Append(Csv.Comment(said));
        }

        text.Append(bars ? "series,from,to,y\n" : "series,x,y\n");

        foreach (var series in plot.Series)
        {
            for (var i = 0; i < series.Y.Count; i++)
            {
                text.Append(Csv.Field(series.Name)).Append(',').Append(Round(series.X[i]));

                if (bars)
                {
                    text.Append(',').Append(Round(series.X[i + 1]));
                }

                text.Append(',').Append(series.Y[i] is { } y ? Round(y) : string.Empty).Append('\n');
            }
        }

        return text.ToString();
    }

    private static string Round(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static Scene Scene(PlotOutcome plot, double widthMm)
    {
        // Laid out in points of paper, the unit its type is sized in, then scaled to the page.
        const double mmPerPoint = 25.4 / 72.0;

        var width = widthMm / mmPerPoint;
        var height = width * 0.62;
        var drawing = PlotDrawing.For(plot, width, height, textSize: 8.0);

        static PagePoint At(double x, double y) => new(x * mmPerPoint, y * mmPerPoint);

        return new Scene(
            widthMm,
            height * mmPerPoint,
            [
                .. drawing.Shapes.Select(shape => new ScenePath(
                    [.. shape.Points.Select(p => At(p.X, p.Y))],
                    shape.Closed,
                    new PathStyle(
                        shape.Stroke,
                        shape.Width * mmPerPoint,
                        shape.Fill,
                        shape.Dashed ? DashStyle.Dashed : DashStyle.Solid,
                        shape.Opacity),
                    shape.Layer)),
            ],
            [
                .. drawing.Labels.Select(label => new SceneText(
                    label.Text,
                    At(label.X, label.Y),
                    label.Size,
                    label.Anchor switch
                    {
                        PlotAnchor.Middle => TextAnchor.Middle,
                        PlotAnchor.End => TextAnchor.End,
                        _ => TextAnchor.Start,
                    },
                    label.Color)),
            ],
            [
                plot.Title,
                $"engine: {EngineBuild.Version}",
                $"from: {Path.GetFileName(plot.SourcePath)}",
                $"model hash: {plot.ModelHash ?? "not recorded"}",
                .. plot.Notes,
                .. plot.Warnings.Select(w => $"{w.Severity}: {w.Code}: {w.Message}"),
            ]);
    }

    private static string StemOf(string storedPath)
    {
        var name = Path.GetFileName(storedPath);

        foreach (var ending in new[] { ResultEnding, ScanEnding, SearchEnding })
        {
            if (name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            {
                return name[..^ending.Length];
            }
        }

        return Path.GetFileNameWithoutExtension(name);
    }

    private static T Parsed<T>(string path, string text)
    {
        try
        {
            return CommandJson.Read<T>(text) ?? throw Nothing(path, "it is empty", "run it again");
        }
        catch (Exception failure) when (failure is JsonException or NotSupportedException)
        {
            throw Nothing(path, "it does not read as a stored result: " + failure.Message, "run it again with this version");
        }
    }

    private static EinzelException Nothing(string path, string why, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.IoRefused,
        Path = "/plot",
        Constraint = $"there is nothing to plot at {path}: {why}",
        Suggestion = suggestion,
    });

    private static EinzelException OutOfRange(string what, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = "/plot/" + what,
        Constraint = constraint,
        Suggestion = suggestion,
    });

    /// <summary>The model a stored document is about, from the manifest beside it.</summary>
    private static (string? Path, string? Hash) ModelOf(string storedPath)
    {
        var folder = Path.GetDirectoryName(storedPath)!;
        var name = Path.GetFileName(storedPath);

        // A run's manifest is named for the model, and a study's for the study and its kind.
        var stem = name.EndsWith(ResultEnding, StringComparison.OrdinalIgnoreCase)
            ? name[..^ResultEnding.Length]
            : Path.GetFileNameWithoutExtension(name);

        try
        {
            var manifest = RunManifest.FromJson(File.ReadAllText(Path.Combine(folder, stem + ".manifest.json")));
            var root = Path.GetDirectoryName(folder) ?? folder;

            return (
                manifest?.ModelPath is { Length: > 0 } model
                    ? Path.GetFullPath(Path.Combine(root, RunManifest.Local(model)))
                    : null,
                manifest?.ModelHash);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return (null, null);
        }
    }

    /// <summary>Says which model the plot is of, and whether it has been edited since.</summary>
    private static PlotOutcome Dated(PlotOutcome plot)
    {
        var (path, hash) = ModelOf(plot.SourcePath);
        var dated = plot with { ModelPath = path, ModelHash = hash };

        string text;

        try
        {
            if (path is null || hash is null || !File.Exists(path))
            {
                return dated;
            }

            text = File.ReadAllText(path);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return dated;
        }

        return Commands.ModelHash.Matches(hash, text)
            ? dated
            : dated with
            {
                Warnings =
                [
                    .. dated.Warnings,
                    new WarningJson
                    {
                        Code = ModelChangedCode,
                        Message = "the model has been edited since this was run, so the plot is of the model as it was then",
                        Severity = WarningSeverity.Qualified.ToString(),
                        Suppressible = false,
                    },
                ],
            };
    }

    private static string Chosen(string? of, List<string> available, string path)
    {
        if (available.Count == 0)
        {
            throw Nothing(
                path,
                "fewer than two ions reached the detector, so there is no distribution",
                "give the source a cloud of ions, or plot a scan");
        }

        if (of is null)
        {
            return available[0];
        }

        return available.Contains(of)
            ? of
            : throw OutOfRange(
                "of",
                $"{Path.GetFileName(path)} holds nothing to plot as '{of}'",
                "it can be plotted as " + string.Join(" or ", available));
    }

    private static PlotOutcome OfScan(string path, ScanOutcome scan, string? of)
    {
        Chosen(of, [Scan], path);

        var found = scan.Points.Count(p => p.FigureOfMerit is not null);

        return new PlotOutcome
        {
            Of = Scan,
            Available = [Scan],
            Title = $"{scan.FigureOfMerit.Name} against {scan.Parameter}",
            X = new PlotAxis(scan.Parameter, scan.Unit, scan.Spacing.StartsWith("log", StringComparison.OrdinalIgnoreCase))
            {
                Reaches = [.. new[] { scan.From, scan.To }.OfType<double>()],
            },
            Y = new PlotAxis(scan.FigureOfMerit.Name, scan.FigureOfMerit.Unit),
            Series =
            [
                new PlotSeries(
                    scan.FigureOfMerit.Name,
                    PlotMark.Line,
                    [.. scan.Points.Select(p => p.Value)],
                    [.. scan.Points.Select(p => p.FigureOfMerit)]),
            ],
            Reference = scan.Nominal is { } nominal && double.IsFinite(nominal)
                ? new PlotReference("at the model's own value", nominal)
                : null,
            Gaps = [.. scan.Points.Where(p => p.FigureOfMerit is null).Select(p => new PlotGap(p.Value, p.Failure ?? "it ran, and this figure does not exist for it"))],
            Notes =
            [
                string.Create(CultureInfo.InvariantCulture, $"{found} of {scan.Points.Count} points gave a value"),
                "a scan computes no uncertainty for its points",
            ],
            Warnings = [.. scan.Warnings.Select(w => new WarningJson
            {
                Code = w.Code,
                Message = w.Message,
                Severity = w.Severity.ToString(),
                Suppressible = w.IsSuppressible,
            })],
            SourcePath = path,
        };
    }

    // A search tried its places in the order it came to them, and along the parameter they are the
    // figure's curve, close together where it closed in: the same picture as a scan's.
    private static PlotOutcome OfSearch(string path, OptimizeOutcome search, string? of)
    {
        if (search.Tried.Count == 0)
        {
            throw Nothing(path, "it does not say what it tried", "run the search again with this version");
        }

        if (search.Ranges.Count != 1)
        {
            throw Nothing(path, $"it varied {search.Ranges.Count} settings together, which make no one curve", "scan one of them, with the others at the best values found");
        }

        var (name, range) = search.Ranges.Single();
        var places = search.Tried.DistinctBy(t => t.At[name]).OrderBy(t => t.At[name]).Select(t => new ScanRow(t.At[name], t.FigureOfMerit, t.Failure)).ToList();

        var curve = OfScan(
            path,
            new ScanOutcome
            {
                StudyPath = search.StudyPath,
                ModelPath = search.ModelPath,
                FigureOfMerit = search.FigureOfMerit,
                Parameter = name,
                Unit = range.Unit,
                From = range.From,
                To = range.To,
                Spacing = "linear",
                Succeeded = places.Count(p => p.FigureOfMerit is not null),
                Points = places,
                Warnings = [.. search.Warnings],
                Artifacts = [],
            },
            of);

        var best = search.Best.GetValueOrDefault(name);

        return curve with
        {
            Series = best is null || !FoundOne(search)
                ? curve.Series
                : [.. curve.Series, new PlotSeries("best", PlotMark.Points, [best.Value], [search.Objective.Value])],
            Reference = search.Target is { } target ? new PlotReference("asked for", target) : null,
            Notes = [.. best is null ? [] : new[] { SaidBest(search) }, curve.Notes[0], "a search computes no uncertainty for what it read; the interval on the best is how closely it closed in"],
            Warnings = [.. curve.Warnings, .. best is null ? [] : search.Objective.Warnings],
        };
    }

    // Every value alike has a middle and no best.
    private static bool FoundOne(OptimizeOutcome search) => search.Objective.Warnings.All(w => w.Code != "optimizer.no-difference");

    /// <summary>What a search over one parameter found, as a sentence.</summary>
    /// <param name="search">The search, finished.</param>
    /// <returns>The sentence, with no full stop.</returns>
    public static string SaidBest(OptimizeOutcome search)
    {
        ArgumentNullException.ThrowIfNull(search);

        static string Unit(string unit) => unit == "1" ? string.Empty : " " + unit;

        var (name, best) = search.Best.Single();

        if (!FoundOne(search))
        {
            return string.Create(
                CultureInfo.InvariantCulture, $"no best {name}: {search.FigureOfMerit.Name} is {search.Objective.Value:G6}{Unit(search.Objective.Unit)} at every value tried");
        }

        var half = 0.5 * (best.Uncertainty.Upper - best.Uncertainty.Lower);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"best: {name} {best.Value:G6} +/- {half:G2}{Unit(best.Unit)}, where {search.FigureOfMerit.Name} is {search.Objective.Value:G6}{Unit(search.Objective.Unit)}");
    }

    /// <summary>The counted ions of one group: a detector surface, or a species.</summary>
    private sealed record Group(string Name, IReadOnlyList<IonEventJson> Ions);

    private static PlotOutcome OfRun(string path, RunOutcome run, string? of, int? bins)
    {
        var groups = Groups(run);
        var spectra = Spectra(path, run);
        var counted = groups.Sum(g => g.Ions.Count);
        var available = new List<string>();

        if (spectra.Count > 0 || counted >= 2)
        {
            available.Add(Arrivals);
        }

        if (counted >= 2)
        {
            available.Add(Landing);
        }

        var stem = StemOf(path);

        var plot = Chosen(of, available, path) == Landing ? Landed(stem, groups)
            : spectra.Count > 0 ? Spectrum(stem, spectra, bins)
            : Histogram(stem, groups, bins);

        var launched = run.Ensemble?.Launched ?? run.Flown?.Sum(f => f.Ensemble?.Launched ?? 0) ?? 0;

        return plot with
        {
            Available = available,
            SourcePath = path,
            Notes = counted == 0
                ? plot.Notes
                : [string.Create(CultureInfo.InvariantCulture, $"{counted} of {launched} ions reached the detector"), .. plot.Notes],
            Warnings = [.. Caveats(run)],
        };
    }

    /// <summary>The caveats on the run's own counts, each code once.</summary>
    private static IEnumerable<WarningJson> Caveats(RunOutcome run) =>
        new[] { run.Ensemble?.Transmission, run.Sequence is null && run.Diffusion is null && run.Mixture is null ? null : run.FlightTime }
            .Concat(run.Flown?.Select(f => f.Ensemble?.Transmission) ?? [])
            .Where(m => m is not null)
            .SelectMany(m => m!.Warnings)
            .DistinctBy(w => w.Code);

    /// <summary>The ions that counted as arriving, by the surface they ended on or by species.</summary>
    private static List<Group> Groups(RunOutcome run)
    {
        if (run.Flown is { Count: > 0 } species)
        {
            return [.. species
                .Where(s => s.Ensemble is not null)
                .Select(s => new Group(s.Name, [.. s.Ensemble!.Events.Where(e => Arrived(e, s.Ensemble))]))
                .Where(g => g.Ions.Count > 0)];
        }

        if (run.Ensemble is not { } cloud)
        {
            return [];
        }

        // A collector written as several electrodes is one detector and has one peak.
        string Where(IonEventJson ion) =>
            ion.Surface is not { } surface ? DetectorTally.PlaneChannel
            : cloud.CollectorOf?.GetValueOrDefault(surface) ?? surface;

        List<IonEventJson> arrived = [.. cloud.Events.Where(e => Arrived(e, cloud))];

        return [.. arrived
            .Select(Where)
            .Distinct()
            .Select(surface => new Group(surface, [.. arrived.Where(e => Where(e) == surface)]))
            .OrderByDescending(g => g.Ions.Count)
            .ThenBy(g => g.Name, StringComparer.Ordinal)];
    }

    // An arrival is a crossing of a detector plane that was on the detector, or a strike on an
    // electrode the run counted as collecting. A crossing that missed has an outcome of its own.
    private static bool Arrived(IonEventJson ion, EnsembleOutcome cloud) =>
        ion.Outcome == nameof(TrajectoryOutcome.StopConditionMet)
        || (ion.Surface is { } struck
            && ion.Outcome == nameof(TrajectoryOutcome.StruckElectrode)
            && cloud.ArrivedAt?.Any(c => c.Surface == struck) == true);

    private static PlotOutcome Landed(string stem, List<Group> groups)
    {
        // A landing pattern is seen across the surface landed on, which the stored places show:
        // the direction they vary least in, detector by detector, is the one looked along. Which
        // it is is written on the plot, since on a curved surface it is a choice and not a fact.
        Func<IonEventJson, double>[] along = [e => e.XMm, e => e.YMm, e => e.ZMm];
        string[] names = ["x", "y", "z"];

        var spreads = along.Select(a => groups.Sum(g => g.Ions.Max(a) - g.Ions.Min(a))).ToArray();
        var (h, v) = Array.IndexOf(spreads, spreads.Min()) switch { 0 => (1, 2), 1 => (0, 2), _ => (0, 1) };

        return new PlotOutcome
        {
            Of = Landing,
            Available = [],
            Title = $"{stem}: where the ions landed",
            X = new PlotAxis(names[h], "mm"),
            Y = new PlotAxis(names[v], "mm"),
            Series =
            [
                .. groups.Select(g => new PlotSeries(
                    g.Name, PlotMark.Points, [.. g.Ions.Select(along[h])], [.. g.Ions.Select(e => (double?)along[v](e))])),
            ],
            Notes = [$"seen along {names[3 - h - v]}"],
            SourcePath = string.Empty,
        };
    }

    /// <summary>A unit and an origin that let a range of times be read off an axis.</summary>
    /// <param name="Unit">The unit.</param>
    /// <param name="PerMicrosecond">How many of them there are in a microsecond.</param>
    /// <param name="FromUs">The time the axis counts from, in microseconds.</param>
    private readonly record struct Clock(string Unit, double PerMicrosecond, double FromUs)
    {
        public double Of(double us) => (us - FromUs) * PerMicrosecond;

        public string Label => FromUs == 0.0
            ? "arrival time"
            : string.Create(CultureInfo.InvariantCulture, $"arrival time after {FromUs:G12} us");
    }

    // A packet a nanosecond wide at eight microseconds cannot be read off an axis of
    // microseconds: every tick would start with the same four figures. Where the range is under
    // a fiftieth of the time itself, the axis counts from a round time just before it.
    private static Clock ClockFor(double low, double high)
    {
        var span = high - low;
        var from = 0.0;
        var scale = high;

        if (span < 0.02 * high)
        {
            var power = (int)Math.Ceiling(Math.Log10(span));
            var step = Math.Pow(10.0, power);

            from = Math.Round(Math.Floor(low / step) * step, Math.Clamp(-power, 0, 12));
            scale = high - from;
        }

        return scale switch
        {
            >= 2e4 => new Clock("ms", 1e-3, from),
            >= 2.0 => new Clock("us", 1.0, from),
            >= 2e-3 => new Clock("ns", 1e3, from),
            _ => new Clock("ps", 1e6, from),
        };
    }

    private static PlotOutcome Histogram(string stem, List<Group> groups, int? asked)
    {
        double[] times = [.. groups.SelectMany(g => g.Ions).Select(e => e.TimeUs).Order()];
        var low = times[0];
        var high = times[^1];

        if (!(high - low > 1e-12 * Math.Abs(high)))
        {
            // Every ion at one instant: a bin has to have a width to be drawn at all.
            var half = Math.Max(Math.Abs(low) * 1e-9, 1e-9);
            low -= half;
            high += half;
        }

        var bins = asked ?? BinsFor(times);
        var clock = ClockFor(low, high);
        var width = (high - low) / bins;

        double?[] Count(IReadOnlyList<IonEventJson> ions)
        {
            var counts = new double[bins];

            foreach (var ion in ions)
            {
                counts[Math.Clamp((int)((ion.TimeUs - low) / width), 0, bins - 1)]++;
            }

            return [.. counts.Select(c => (double?)c)];
        }

        double[] edges = [.. Enumerable.Range(0, bins + 1).Select(i => clock.Of(low + (i * width)))];

        return new PlotOutcome
        {
            Of = Arrivals,
            Available = [],
            Title = $"{stem}: arrival times",
            X = new PlotAxis(clock.Label, clock.Unit),
            Y = new PlotAxis("ions in each bin", "1"),
            Series = [.. groups.Select(g => new PlotSeries(g.Name, PlotMark.Bars, edges, Count(g.Ions)))],
            Notes = [string.Create(CultureInfo.InvariantCulture, $"{bins} bins of {width * clock.PerMicrosecond:G3} {clock.Unit}")],
            SourcePath = string.Empty,
        };
    }

    /// <summary>How many bins a sample calls for, by Freedman and Diaconis's rule.</summary>
    /// <param name="sorted">The sample, in order.</param>
    /// <returns>Between 5 and 100.</returns>
    /// <remarks>
    /// Twice the interquartile range over the cube root of the count. Bounded below so a handful
    /// of ions still shows a shape, and above because a few ions far from the rest would
    /// otherwise ask for thousands of bins to keep the core's width.
    /// </remarks>
    private static int BinsFor(double[] sorted)
    {
        var span = sorted[^1] - sorted[0];
        var quartiles = sorted[(int)(0.75 * (sorted.Length - 1))] - sorted[(int)(0.25 * (sorted.Length - 1))];
        var width = 2.0 * quartiles / Math.Cbrt(sorted.Length);

        return span > 0.0 && width > 0.0 ? (int)Math.Clamp(Math.Ceiling(span / width), 5.0, 100.0) : 5;
    }

    /// <summary>A density's arrivals: ions handed over at the end of each step.</summary>
    private sealed record Arriving(string Name, double[] TimesUs, double[] Ions);

    /// <summary>The arrival spectra a density run wrote beside its result.</summary>
    private static List<Arriving> Spectra(string path, RunOutcome run)
    {
        var root = Path.GetDirectoryName(Path.GetDirectoryName(path)!) ?? ".";
        var stem = StemOf(path);
        var found = new List<Arriving>();

        foreach (var artifact in run.Artifacts.Where(a => a.EndsWith(ArrivalsEnding, StringComparison.Ordinal)))
        {
            // Stored with the separator of the machine that ran it, and a project is moved.
            var file = Path.Combine(root, RunManifest.Local(artifact.Replace('\\', '/')));

            if (!File.Exists(file))
            {
                continue;
            }

            var times = new List<double>();
            var ions = new List<double>();

            foreach (var line in File.ReadLines(file).Skip(1))
            {
                var comma = line.IndexOf(',', StringComparison.Ordinal);

                if (comma > 0
                    && double.TryParse(line.AsSpan(0, comma), NumberStyles.Float, CultureInfo.InvariantCulture, out var t)
                    && double.TryParse(line.AsSpan(comma + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                {
                    times.Add(t);
                    ions.Add(n);
                }
            }

            if (times.Count > 1 && ions.Sum() > 0.0)
            {
                var name = Path.GetFileName(file)[..^ArrivalsEnding.Length];

                found.Add(new Arriving(
                    name.Length > stem.Length + 1 ? name[(stem.Length + 1)..] : string.Empty, [.. times], [.. ions]));
            }
        }

        // Several populations are written apart and summed; the sum is not a population.
        return found.Any(f => f.Name.Length > 0) ? [.. found.Where(f => f.Name.Length > 0)] : found;
    }

    private static PlotOutcome Spectrum(string stem, List<Arriving> spectra, int? asked)
    {
        // A density hands something over from its first step, however little, so the range is
        // where all but a ten-thousandth of it arrived at each end, with a margin.
        var low = spectra.Min(s => Quantile(s, 1e-4));
        var high = spectra.Max(s => Quantile(s, 1.0 - 1e-4));
        var margin = 0.08 * (high - low);

        low = Math.Max(0.0, low - margin);
        high = high > low ? high + margin : low + 1.0;

        var points = asked ?? SpectrumPoints;
        var clock = ClockFor(low, high);
        var width = (high - low) / points;

        double?[] Rate(Arriving s)
        {
            var got = new double[points];

            for (var i = 0; i < s.Ions.Length; i++)
            {
                // Spread over the step it arrived in, so the curve does not beat against it.
                var from = i == 0 ? s.TimesUs[0] - (s.TimesUs[1] - s.TimesUs[0]) : s.TimesUs[i - 1];
                var to = s.TimesUs[i];

                if (!(to > from) || to <= low || from >= high)
                {
                    continue;
                }

                var first = Math.Clamp((int)((from - low) / width), 0, points - 1);
                var last = Math.Clamp((int)((to - low) / width), 0, points - 1);

                for (var b = first; b <= last; b++)
                {
                    var overlap = Math.Min(to, low + ((b + 1) * width)) - Math.Max(from, low + (b * width));
                    got[b] += s.Ions[i] * Math.Max(0.0, overlap) / (to - from);
                }
            }

            return [.. got.Select(n => (double?)(n / (width * clock.PerMicrosecond)))];
        }

        double[] middles = [.. Enumerable.Range(0, points).Select(i => clock.Of(low + ((i + 0.5) * width)))];

        return new PlotOutcome
        {
            Of = Arrivals,
            Available = [],
            Title = $"{stem}: arrival times",
            X = new PlotAxis(clock.Label, clock.Unit),
            Y = new PlotAxis("ions arriving", "per " + clock.Unit),
            Series = [.. spectra.Select(s => new PlotSeries(s.Name.Length > 0 ? s.Name : "arrivals", PlotMark.Line, middles, Rate(s)))],
            Notes =
            [
                string.Create(CultureInfo.InvariantCulture, $"{spectra.Sum(s => s.Ions.Sum()):G4} ions collected"),
                string.Create(CultureInfo.InvariantCulture, $"{points} points {width * clock.PerMicrosecond:G3} {clock.Unit} apart"),
            ],
            SourcePath = string.Empty,
        };
    }

    private static double Quantile(Arriving s, double fraction)
    {
        var wanted = fraction * s.Ions.Sum();
        var got = 0.0;

        for (var i = 0; i < s.Ions.Length; i++)
        {
            got += s.Ions[i];

            if (got >= wanted)
            {
                return s.TimesUs[i];
            }
        }

        return s.TimesUs[^1];
    }
}
