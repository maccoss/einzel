using System.Text.Json;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Project;
using Einzel.Sweeps;

namespace Einzel.Commands;

/// <summary>
/// How much one channel alone moves the figure of merit, in the figure's own unit.
/// </summary>
/// <param name="Parameter">The channel's parameter.</param>
/// <param name="Low">Figure at the low end of its range, or null when the ion did not arrive.</param>
/// <param name="High">Figure at the high end.</param>
/// <param name="Swing">
/// The larger absolute departure from nominal, which is the ranking quantity:
/// what is wanted is which parameter binds first, not which has the steepest slope
/// in some averaged sense.
/// </param>
/// <remarks>
/// The driver ranks in SI, because ranking needs one scale and not a unit. This is
/// the same numbers at the boundary, converted into the unit the figure is
/// reported in - a swing printed as 2.0361E-08 beside a nominal in microseconds is
/// a bare number of the exact kind GRD-1 exists to prevent.
/// </remarks>
public sealed record SweepSensitivity(string Parameter, double? Low, double? High, double Swing);

/// <summary>What a tolerance sweep found.</summary>
public sealed record SweepOutcome
{
    /// <summary>The study file, as an absolute path.</summary>
    public required string StudyPath { get; init; }

    /// <summary>The model that was perturbed, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Which figure of merit was recorded, and its unit.</summary>
    public required FigureOfMeritInfo FigureOfMerit { get; init; }

    /// <summary>The figure at unperturbed parameters, in the figure's unit.</summary>
    public required double Nominal { get; init; }

    /// <summary>How many draws produced a figure.</summary>
    public required int Succeeded { get; init; }

    /// <summary>How many draws were taken.</summary>
    public required int Draws { get; init; }

    /// <summary>The distribution across the draws, as a GRD-1 envelope.</summary>
    public MeasuredJson? Distribution { get; init; }

    /// <summary>
    /// One-at-a-time attribution, largest swing first.
    /// </summary>
    /// <remarks>
    /// Section 13 calls this "the actual deliverable, since what is wanted is not
    /// only whether 100 to 300 microns suffices but which parameter binds first".
    /// </remarks>
    public required IReadOnlyList<SweepSensitivity> Sensitivity { get; init; }

    /// <summary>
    /// What the draws earned, distinct by code and counted.
    /// </summary>
    /// <remarks>
    /// GRD-2, at the seam a sweep used to lose it: the driver ranks by a bare
    /// double, so a field that missed its tolerance or a mode outside its validity
    /// left no trace on the study. These are the evaluations' warnings, which are
    /// not the same as <see cref="Distribution"/>'s - those are the distribution's
    /// own.
    /// </remarks>
    public IReadOnlyList<Core.Results.ValidityWarning> Warnings { get; init; } = [];

    /// <summary>Files written, relative to the project root.</summary>
    public required IReadOnlyList<string> Artifacts { get; init; }
}

/// <summary>One point of a scan, as it is reported.</summary>
/// <param name="Value">The parameter's value there, in the scan's own unit.</param>
/// <param name="FigureOfMerit">The figure in its own unit, or null where none was produced.</param>
/// <param name="Failure">
/// Why none was produced, or null where one was. Kept per point rather than
/// summarized: on a stability scan the reason the figure stops existing is the
/// result, and "the ion was lost on rodYPlus" and "the geometry does not validate"
/// are different findings that would look identical as a blank.
/// </param>
public sealed record ScanRow(double Value, double? FigureOfMerit, string? Failure);

/// <summary>A scan asked for in a sentence: what to vary, over what, and what to read.</summary>
/// <param name="Parameter">A parameter the model declares and does not derive.</param>
/// <param name="From">Where to start, in the parameter's own declared unit.</param>
/// <param name="To">Where to end, in the same unit. Included.</param>
/// <param name="FigureOfMerit">What to read at each point, by its name in the registry.</param>
/// <param name="Points">How many points, counting both ends.</param>
/// <param name="Logarithmic">Whether the points are spaced by ratio rather than by difference.</param>
/// <param name="Ions">How many ions a figure flies where the model declares no cloud, or null.</param>
public sealed record ScanRequest(
    string Parameter,
    double From,
    double To,
    string FigureOfMerit,
    int Points = 11,
    bool Logarithmic = false,
    int? Ions = null);

/// <summary>A parameter that can be scanned, with a range to start from.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Unit">The unit its range is given in, or <c>1</c>.</param>
/// <param name="Value">What it is now.</param>
/// <param name="From">Where a first look might start.</param>
/// <param name="To">Where it might end.</param>
/// <param name="Description">What the model says it is.</param>
public sealed record ScanParameter(string Name, string Unit, double Value, double From, double To, string? Description);

/// <summary>What a model can be scanned over, and what can be read at each point.</summary>
/// <param name="Parameters">Every parameter that can be varied, as the model lists them.</param>
/// <param name="Figures">Every figure of merit in the registry.</param>
/// <param name="Figure">The figure most likely to be wanted for this model.</param>
public sealed record ScanChoices(
    IReadOnlyList<ScanParameter> Parameters, IReadOnlyList<FigureOfMeritInfo> Figures, string Figure);

/// <summary>How far a scan has got.</summary>
/// <param name="Done">How many points have finished.</param>
/// <param name="Points">How many there are.</param>
/// <param name="SoFar">The scan with the points that have finished, in the order of the scan.</param>
public sealed record ScanProgress(int Done, int Points, ScanOutcome SoFar);

/// <summary>What a scan found.</summary>
public sealed record ScanOutcome
{
    /// <summary>The study file, as an absolute path.</summary>
    public required string StudyPath { get; init; }

    /// <summary>The model that was scanned, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Which figure of merit was recorded, and its unit.</summary>
    public required FigureOfMeritInfo FigureOfMerit { get; init; }

    /// <summary>Which parameter was varied.</summary>
    public required string Parameter { get; init; }

    /// <summary>The unit the scan's values are quoted in.</summary>
    public required string Unit { get; init; }

    /// <summary>Where the scan starts, in <see cref="Unit"/>.</summary>
    public double? From { get; init; }

    /// <summary>Where it ends, in <see cref="Unit"/>.</summary>
    public double? To { get; init; }

    /// <summary>How the points were spaced.</summary>
    public required string Spacing { get; init; }

    /// <summary>The figure at the model's own parameter value, or null.</summary>
    public double? Nominal { get; init; }

    /// <summary>How many points produced a figure.</summary>
    public required int Succeeded { get; init; }

    /// <summary>The curve, one row per point, in scan order (CLI-6).</summary>
    public required IReadOnlyList<ScanRow> Points { get; init; }

    /// <summary>
    /// The adjacent pair the figure changes most between, and how wide that interval
    /// is as a fraction of the whole scan.
    /// </summary>
    /// <remarks>
    /// Deliberately not called a boundary. ACC-6 asks for a boundary resolved to one
    /// part in five hundred of the scan variable, which needs a bisection this does
    /// not do; what this says is where on the grid actually computed the figure moves
    /// fastest, and how coarse that grid is there. A reader can then tell a resolved
    /// transition from a scan too coarse to have found one.
    /// </remarks>
    public ScanTransition? Steepest { get; init; }

    /// <summary>
    /// Warnings the scan carries, per GRD-2 - its own, and every one its points
    /// earned.
    /// </summary>
    public IReadOnlyList<Core.Results.ValidityWarning> Warnings { get; init; } = [];

    /// <summary>Files written, relative to the project root.</summary>
    public required IReadOnlyList<string> Artifacts { get; init; }
}

/// <summary>Where a scan's figure changes fastest, on the grid it was computed on.</summary>
/// <param name="Low">Lower end of the interval, in the scan's unit.</param>
/// <param name="High">Upper end.</param>
/// <param name="Change">
/// How much the figure moved across it, in the figure's unit, or null where the
/// figure stopped existing instead of moving.
/// </param>
/// <param name="FigureVanishes">
/// Whether the figure stopped existing across this interval rather than changing by
/// a finite amount. Said as its own flag because JSON has no infinity and a null
/// change would otherwise be indistinguishable from one that was never computed -
/// and on a stability scan the vanishing <em>is</em> the finding.
/// </param>
/// <param name="WidthFraction">
/// How wide the interval is as a fraction of the whole scan - the resolution ACC-6
/// is written in. One part in five hundred needs 501 points.
/// </param>
public sealed record ScanTransition(
    double Low, double High, double? Change, bool FigureVanishes, double WidthFraction);

/// <summary>What a Class B boundary search found.</summary>
public sealed record BoundaryOutcome
{
    /// <summary>The study file, as an absolute path.</summary>
    public required string StudyPath { get; init; }

    /// <summary>The model that was searched, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Which figure of merit located the boundary, and its unit.</summary>
    public required FigureOfMeritInfo FigureOfMerit { get; init; }

    /// <summary>Which parameter the boundary lies along.</summary>
    public required string Parameter { get; init; }

    /// <summary>The unit the boundary is quoted in.</summary>
    public required string Unit { get; init; }

    /// <summary>The threshold the figure crosses, and which side is inside.</summary>
    public required double Threshold { get; init; }

    /// <summary><c>above</c> or <c>below</c>.</summary>
    public required string Inside { get; init; }

    /// <summary>
    /// The boundary, as a GRD-1 envelope whose interval is the final bracket.
    /// </summary>
    /// <remarks>
    /// Not a value with an error bar: a bisection produces an interval known to
    /// contain the crossing, and the midpoint is a convention laid over it. Quoting
    /// the midpoint without the bracket would be quoting a boundary more precisely
    /// than it was measured.
    /// </remarks>
    public MeasuredJson? Boundary { get; init; }

    /// <summary>Evaluations spent.</summary>
    public required int Evaluations { get; init; }

    /// <summary>
    /// The bracket width as a fraction of the range - ACC-6's own currency.
    /// </summary>
    public required double ResolvedFraction { get; init; }

    /// <summary>Whether the requested resolution was reached.</summary>
    public required bool Converged { get; init; }

    /// <summary>
    /// How many points outside the bracket were tested for a second crossing.
    /// </summary>
    public int Probes { get; init; }

    /// <summary>
    /// Where the figure crossed the threshold again, in SI, or null if it never did.
    /// </summary>
    /// <remarks>
    /// A bisection cannot contradict its own assumption of a single crossing, so
    /// this is the only part of the result that carries evidence about whether the
    /// located edge is the edge of the region or one of several.
    /// </remarks>
    public double? SecondCrossingSi { get; init; }

    /// <summary>Warnings the search carries, and every one its evaluations earned.</summary>
    public IReadOnlyList<Core.Results.ValidityWarning> Warnings { get; init; } = [];

    /// <summary>Files written, relative to the project root.</summary>
    public required IReadOnlyList<string> Artifacts { get; init; }
}

/// <summary>What an optimization found.</summary>
public sealed record OptimizeOutcome
{
    /// <summary>The study file, as an absolute path.</summary>
    public required string StudyPath { get; init; }

    /// <summary>The model that was searched, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Which figure of merit was optimized, and its unit.</summary>
    public required FigureOfMeritInfo FigureOfMerit { get; init; }

    /// <summary>Which search ran.</summary>
    public required string Algorithm { get; init; }

    /// <summary>Which way was better.</summary>
    public required string Sense { get; init; }

    /// <summary>The optimum, one envelope per variable.</summary>
    public required IReadOnlyDictionary<string, MeasuredJson> Best { get; init; }

    /// <summary>The figure at the optimum, as a GRD-1 envelope.</summary>
    public required MeasuredJson Objective { get; init; }

    /// <summary>Objective evaluations spent.</summary>
    public required int Evaluations { get; init; }

    /// <summary>Evaluations that produced no figure of merit.</summary>
    public required int Failures { get; init; }

    /// <summary>Whether the search met its tolerance rather than its budget.</summary>
    public required bool Converged { get; init; }

    /// <summary>Every improvement on the best-so-far, in order.</summary>
    public required IReadOnlyList<OptimizationStep> History { get; init; }

    /// <summary>
    /// What the objective evaluations earned, distinct by code and counted.
    /// </summary>
    /// <remarks>
    /// GRD-2 at the same seam a sweep loses it, and it matters more here: an
    /// optimizer walks towards whatever scores best, so a corner of the box where
    /// the solve stops converging is somewhere it will actively go.
    /// </remarks>
    public IReadOnlyList<Core.Results.ValidityWarning> Warnings { get; init; } = [];

    /// <summary>Files written, relative to the project root.</summary>
    public required IReadOnlyList<string> Artifacts { get; init; }
}

/// <summary>
/// Runs a study file: a tolerance sweep or an optimization.
/// </summary>
/// <remarks>
/// <para>
/// The drivers in Einzel.Sweeps take a function from a validated model to a
/// number, which is what keeps them device-agnostic. A file cannot carry a
/// function, so a study names one out of <see cref="FiguresOfMerit"/> - and that
/// registry is the seam section 12's Python objectives will register into without
/// the drivers changing.
/// </para>
/// <para>
/// Both write their result beside the study as JSON. A sweep that has to be re-run
/// to be read is a sweep nobody reads twice.
/// </para>
/// </remarks>
public static class StudyCommand
{
    /// <summary>
    /// Describes a figure of merit, whether the engine computes it or an extension
    /// does.
    /// </summary>
    /// <remarks>
    /// An extension objective has no unit the engine can know, so it is reported
    /// dimensionless and under its own name. That is honest rather than lazy: the
    /// extension returns a bare number, and inventing a unit for it here would be
    /// the platform asserting something only the extension author knows.
    /// </remarks>
    private static FigureOfMeritInfo Figure(string name) =>
        ExtensionObjective.Names(name)
            ? new FigureOfMeritInfo(
                name,
                "1",
                $"Computed by extension '{name[ExtensionObjective.Prefix.Length..]}', not by the engine.",
                false)
            : FiguresOfMerit.Describe(name);

    /// <summary>Builds the evaluator a sweep or an optimizer drives.</summary>
    private static Func<CompiledModel, double?> Evaluate(
        string name,
        ProjectLayout project,
        double energySpread,
        int ions,
        WarningLedger ledger,
        out ExtensionObjective.Provenance? provenance)
    {
        // THE SINK IS PER EVALUATION, NOT PER STUDY. Baking `ledger.Add` into one
        // evaluator made every evaluation report into one shared scope, which is right
        // only while they run strictly one after another: concurrently, the dedup that
        // makes the unit "one evaluation" instead of "one emission" would suppress one
        // evaluation's warning because another had just earned the same code.
        //
        // Rebuilding the evaluator per evaluation costs a name lookup and a delegate,
        // which is nothing against the solve every evaluation does anyway.
        Func<EvaluationWarnings, Func<CompiledModel, double?>> build;

        if (!ExtensionObjective.Names(name))
        {
            provenance = null;
            build = evaluation =>
                FiguresOfMerit.Evaluator(name, energySpread, ions, evaluation.Add);
        }
        else
        {
            var extension = ExtensionObjective.Evaluator(
                name, project.Extensions, Path.Combine(project.Scratch, "ext"),
                out var used, energySpread, ions);

            provenance = used;

            // An extension reports nothing to the ledger, so it needs no sink and is
            // built once - it launches a process, which is not free to reconstruct.
            build = _ => extension;
        }

        // One evaluation is one draw however many warnings it emitted, and the
        // count is closed even when the evaluation throws - a study that dies
        // half way still has to say what it saw on the way.
        return model =>
        {
            var evaluation = ledger.BeginEvaluation();

            try
            {
                // Every evaluation through a solved field flies one mesh, and nothing in a
                // study estimates the other: a bracket or a spread printed as an interval
                // would otherwise read as covering it. Counted per evaluation, like any code.
                if (MeshUncertainty.StudyNote(model) is { } unmeshed)
                {
                    evaluation.Add(unmeshed);
                }

                return build(evaluation)(model);
            }
            finally
            {
                evaluation.Close();
            }
        };
    }

    /// <summary>
    /// Writes the manifest a study result references.
    /// </summary>
    /// <remarks>
    /// GRD-7: every result references a manifest. Studies wrote results and no
    /// manifest at all until this, which is the requirement missing rather than
    /// merely thin - a sweep is exactly the operation whose thousand draws are
    /// worth being able to regenerate, and nothing recorded what produced them.
    /// <para>
    /// Written after the outcome, as the study's commit marker, and vouching for it by hash
    /// (<see cref="RunManifest.ArtifactHashes"/>): an outcome left by a study that was killed
    /// before its manifest, or edited since, is reported by <c>einzel verify</c>.
    /// </para>
    /// </remarks>
    private static string WriteManifest<T>(
        ProjectLayout project,
        string studyPath,
        string kind,
        string modelPath,
        string modelText,
        string schemaVersion,
        string transportMode,
        long seed,
        ExtensionObjective.Provenance? extension,
        DateTimeOffset timestampUtc,
        IReadOnlyDictionary<string, string> inputHashes,
        T outcome)
    {
        var manifest = new RunManifest
        {
            ModelHash = ModelHash.Of(modelText),
            InputHashes = RunInputs.Checked(inputHashes, project.Root),

            // A study's result is about the model the study names. Recorded, so verify
            // identifies it by name and uses the hash only to decide whether it moved -
            // rather than the other way round, which loses a drift signal when two models
            // hold the same content.
            ModelPath = RunManifest.Portable(
                Path.GetRelativePath(project.Root, modelPath)),
            SchemaVersion = schemaVersion,
            EngineVersion = EngineBuild.Version,
            SolverBehaviorVersion = EngineBuild.SolverBehaviorVersion,
            TransportMode = transportMode,
            ComputePath = EngineBuild.ComputePath,
            Seeds = [seed],
            Extensions = extension is null ? [] : [extension.Identity],
            Interpreter = extension?.Interpreter,
            Machine = Environment.MachineName,
            CreatedUtc = timestampUtc.ToUniversalTime().ToString("O"),
        };

        Directory.CreateDirectory(project.Results);

        var stem = Path.GetFileNameWithoutExtension(studyPath);
        var path = Path.Combine(project.Results, $"{stem}.{kind}.manifest.json");
        var outcomePath = Path.Combine(project.Results, $"{stem}.{kind}.json");

        // Hashed from the bytes this study wrote, not read back from the file, which another
        // study of the same name may have replaced in between.
        manifest = manifest with
        {
            ArtifactHashes = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                [RunManifest.Portable(Path.GetRelativePath(project.Root, outcomePath))] = ContentHash.OfArtifact(OutcomeBytes(outcome)),
            },
        };

        ArtifactFiles.Write(null, path, ArtifactFiles.Utf8(manifest.ToJson()));

        return Path.GetRelativePath(project.Root, path);
    }

    private static readonly JsonSerializerOptions Reading = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Reads a study file.</summary>
    /// <param name="studyPath">Path to the study.</param>
    /// <returns>The study, and the model it names, as absolute paths.</returns>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The file is not a study, or names no model.</exception>
    public static (StudyDocument Study, string ModelPath, string StudyPath) Load(string studyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studyPath);

        var absolute = Path.GetFullPath(studyPath);
        StudyDocument? study;

        try
        {
            study = JsonSerializer.Deserialize<StudyDocument>(File.ReadAllText(absolute), Reading);
        }
        catch (JsonException failure)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/",
                Constraint = $"{absolute} is not valid JSON: {failure.Message}",
                Suggestion = "a study is a JSON document; run 'einzel schema --study' for its shape",
            });
        }

        if (study is null)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/",
                Constraint = $"{absolute} is empty",
                Suggestion = "run 'einzel schema --study' for the shape of a study file",
            });
        }

        if (string.IsNullOrWhiteSpace(study.Model))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/model",
                Constraint = "a study names the model it studies",
                Suggestion = "add \"model\": \"../models/yours.json\", relative to this study file",
            });
        }

        // Relative to the study, not to the working directory: a study travels
        // with the project and should mean the same thing from anywhere in it.
        var modelPath = Path.GetFullPath(
            Path.Combine(Path.GetDirectoryName(absolute) ?? ".", study.Model));

        return (study, modelPath, absolute);
    }

    /// <summary>Runs a tolerance sweep.</summary>
    /// <param name="studyPath">Path to the study file.</param>
    /// <param name="project">Where artifacts belong.</param>
    /// <param name="dryRun">Report what would be done and compute nothing (CLI-4).</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The study or the model does not validate.</exception>
    public static SweepOutcome Sweep(string studyPath, ProjectLayout project, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(project);

        var (study, modelPath, absolute) = Load(studyPath);
        var figure = Figure(Required(study.FigureOfMerit));
        var channels = StudyBinding.Channels(study);
        var modelText = File.ReadAllText(modelPath);
        var document = ModelJson.Parse(modelText);

        if (dryRun)
        {
            return new SweepOutcome
            {
                StudyPath = absolute,
                ModelPath = modelPath,
                FigureOfMerit = figure,
                Nominal = double.NaN,
                Succeeded = 0,
                Draws = study.Draws,
                Sensitivity = [],
                Artifacts = [],
            };
        }

        var inputHashes = RunInputs.Capture(document, modelPath, project.Root, absolute);
        var ledger = new WarningLedger();

        var evaluate = Evaluate(
            figure.Name, project, study.EnergySpread, study.Ions, ledger, out var extension);

        var result = ToleranceStudy.Run(
            document,
            channels,
            evaluate,
            study.Draws,
            study.Seed,
            study.OneAtATime,
            figure.Dimension,
            Path.GetDirectoryName(modelPath),
            study.MaxParallelism);

        // One conversion from SI into the figure's unit, applied to everything the
        // sweep reports, so nothing leaves here as a bare number under a label it
        // does not match.
        var scale = 1.0 / Core.Units.Quantity.From(1.0, figure.Unit).SiValue;

        var outcome = new SweepOutcome
        {
            StudyPath = absolute,
            ModelPath = modelPath,
            FigureOfMerit = figure,
            Nominal = result.Nominal * scale,
            Succeeded = result.Succeeded,
            Draws = result.Draws.Count,
            Distribution = result.Distribution is { } distribution
                ? MeasuredJson.From(distribution, figure.Unit)
                : null,
            Sensitivity = [.. result.Sensitivity.Select(c => new SweepSensitivity(
                c.Parameter, c.Low * scale, c.High * scale, c.Swing * scale))],
            Warnings = ledger.Collected,
            Artifacts = [],
        };

        return outcome with
        {
            Artifacts =
            [
                Write(project, absolute, "sweep", outcome),
                WriteManifest(
                    project, absolute, "sweep", modelPath, modelText,
                    document.SchemaVersion,
                    document.Transport?.Mode ?? "trajectory", study.Seed, extension,
                    DateTimeOffset.UtcNow, inputHashes, outcome),
            ],
        };
    }

    /// <summary>Describes a scan of one parameter, and runs it.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="request">What to vary, over what, and what to read.</param>
    /// <param name="project">Where the study and its results belong.</param>
    /// <param name="dryRun">Report what would be done, write nothing and compute nothing (CLI-4).</param>
    /// <param name="progress">Told how far the scan has got each time a point finishes, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between points.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">
    /// The model does not validate, the request does not fit it, or a study that is not this
    /// scan already has the name.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    /// <remarks>
    /// <para>
    /// <b>Written down as a study, then run as one.</b> A scan asked for in a sentence - in the
    /// window, or as flags - is the same scan as one in a file, so it is put in one under
    /// <c>studies/</c> and everything that follows is the ordinary path: the manifest names the
    /// study, <c>einzel verify</c> and <c>einzel report</c> see it, and it can be run again,
    /// edited or handed on.
    /// </para>
    /// <para>
    /// <b>One file for each model, parameter and figure</b>, so trying a wider range replaces
    /// the last try rather than leaving a folder of them. Only a file this wrote is replaced,
    /// and only where nothing but the range, the ion count or the number at once has changed in
    /// it; a study somebody has written or added to is refused, by name.
    /// </para>
    /// <para>
    /// <b>It is written when the scan has finished, with its result.</b> Written first, a scan
    /// that was stopped left the last one's result beside a study that was no longer its own,
    /// so a good result read as out of date because somebody pressed Stop.
    /// </para>
    /// </remarks>
    public static ScanOutcome Scan(
        string modelPath,
        ScanRequest request,
        ProjectLayout project,
        bool dryRun = false,
        Action<ScanProgress>? progress = null,
        CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(project);

        var model = Path.GetFullPath(modelPath);
        var outline = OutlineCommand.Execute(model);

        if (!outline.Valid)
        {
            throw new EinzelException(outline.Errors);
        }

        var figure = Figure(Required(request.FigureOfMerit));

        // The range is in the parameter's own unit, as a value set from the command line is.
        // The study that is written says which.
        var parameter = outline.Parameters.FirstOrDefault(p => p.Name == request.Parameter)
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/scan/parameter",
                Constraint = $"the model declares no parameter '{request.Parameter}'",
                Suggestion = "it can be scanned over " + string.Join(", ", outline.Parameters.Where(p => p.Editable).Select(p => p.Name)),
            });

        var study = new StudyDocument
        {
            Name = $"{figure.Name} against {parameter.Name}",
            Description = DescribedHere,
            FigureOfMerit = figure.Name,
            Ions = request.Ions ?? FiguresOfMerit.DefaultIons,
            Scan = new ScanDocument
            {
                Parameter = parameter.Name,
                From = request.From,
                To = request.To,
                Unit = string.IsNullOrWhiteSpace(parameter.Unit) ? "1" : parameter.Unit,
                Points = request.Points,
                Spacing = request.Logarithmic ? "logarithmic" : "linear",
            },
        };

        // Refused here, before a file is written, by the checks the scan itself makes.
        var validation = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(model)), null, Path.GetDirectoryName(model));
        StudyBinding.Axis(study).Bind(validation.Model!.Parameters, "/scan");

        var path = Path.Combine(project.Studies, FileName(model, parameter.Name, figure.Name));

        study = study with
        {
            Model = Path.GetRelativePath(project.Studies, model).Replace('\\', '/'),
            MaxParallelism = AtOnce(model, request.Points),
        };

        // Before a dry run answers, so that it gives the verdict the run would.
        RefuseAnothersStudy(path, study);
        ArtifactFiles.CheckAll([(null, path)], model);

        void Store()
        {
            // Asked again: a long scan is time enough for somebody to have made the file theirs.
            RefuseAnothersStudy(path, study);
            ArtifactFiles.Write(null, path, ArtifactFiles.Utf8(Written(study)), model);
        }

        return Scan(study, model, path, project, dryRun, progress, Store, stopping);
    }

    /// <summary>What a model can be scanned over, with something to start from.</summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>The choices.</returns>
    /// <exception cref="EinzelException">The model does not validate.</exception>
    /// <remarks>
    /// The range offered is half as much again either side of the value the model has, inside
    /// the bounds it declares: a declared bound is often as far as a part can be made, and a
    /// scan across all of it is mostly of designs nobody means. The figure offered is the one a
    /// model of its kind is usually asked for - how much gets through where it launches a cloud,
    /// when the density arrives where it steps one, when the ion arrives otherwise.
    /// </remarks>
    public static ScanChoices Choices(string modelPath)
    {
        var outline = OutlineCommand.Execute(modelPath);

        if (!outline.Valid)
        {
            throw new EinzelException(outline.Errors);
        }

        var full = Path.GetFullPath(modelPath);
        var model = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(full)), null, Path.GetDirectoryName(full)).Model!;

        return new ScanChoices(
            [.. outline.Parameters.Where(p => p is { Editable: true, Value: not null }).Select(Offered)],
            FiguresOfMerit.All,
            model.Modes.Contains("diffusion") ? "transitTime" : model.Cloud.IsCloud ? "transmission" : "flightTime");
    }

    private static ScanParameter Offered(ParameterOutline parameter)
    {
        var value = parameter.Value!.Value;
        var half = value == 0.0 ? 1.0 : 0.5 * Math.Abs(value);

        // At zero there is no scale to take from the value, so the bounds give it.
        var (low, high) = value == 0.0 && parameter is { Minimum: { } least, Maximum: { } most }
            ? (least, most)
            : (Math.Max(value - half, parameter.Minimum ?? double.NegativeInfinity), Math.Min(value + half, parameter.Maximum ?? double.PositiveInfinity));

        return new ScanParameter(
            parameter.Name, string.IsNullOrWhiteSpace(parameter.Unit) ? "1" : parameter.Unit, value, low, high, parameter.Description);
    }

    /// <summary>The most points a described scan may have, on the command line and in the window.</summary>
    public const int MostScanPoints = 100_000;

    private const string DescribedHere = "Written by einzel scan from a range given on the command line or in the window.";

    private static string FileName(string model, string parameter, string figure)
    {
        var name = $"{Path.GetFileNameWithoutExtension(model)}-{parameter}-{figure}";

        // A figure may be an extension's, 'ext:name', and a parameter's name is the author's.
        return string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-')) + ".json";
    }

    /// <summary>How many points to run at once, where one a processor would not fit in memory.</summary>
    /// <remarks>
    /// Each point in flight holds its own solved field, so a volume model on a machine of many
    /// cores can ask for more memory than there is. Null leaves it at one a processor, which is
    /// what a study that does not say means.
    /// </remarks>
    private static int? AtOnce(string model, int points)
    {
        var estimate = EstimateCommand.Execute(model, calibrate: false);
        var each = (estimate.DeclaredMemoryMiB ?? estimate.MemoryMiB) * 1024.0 * 1024.0;
        var room = 0.6 * GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var wanted = ParameterScan.InFlight(points, null);

        return each * wanted > room ? Math.Max(1, (int)(room / each)) : null;
    }

    private static void RefuseAnothersStudy(string path, StudyDocument study)
    {
        if (!File.Exists(path))
        {
            return;
        }

        StudyDocument? there = null;

        try
        {
            there = JsonSerializer.Deserialize<StudyDocument>(File.ReadAllText(path), Reading);
        }
        catch (JsonException)
        {
            // Not a study at all, so not one this wrote.
        }

        static StudyDocument ButTheRange(StudyDocument s) => s with { Scan = null, Ions = 0, MaxParallelism = null };

        if (there is null || ButTheRange(there) != ButTheRange(study))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = "/scan",
                Constraint = $"{path} is already there and is not a scan this wrote, so it is not replaced",
                Suggestion = "run it as it is with 'einzel scan', or rename it",
            });
        }
    }

    // Only what a scan reads: a study file written out whole would carry an optimizer's algorithm
    // and a sweep's draws, and a person opening it would wonder what they do here.
    private static string Written(StudyDocument study)
    {
        var text = JsonSerializer.Serialize(
            new
            {
                schemaVersion = study.SchemaVersion,
                name = study.Name,
                description = study.Description,
                model = study.Model,
                figureOfMerit = study.FigureOfMerit,
                ions = study.Ions,
                maxParallelism = study.MaxParallelism,
                scan = new
                {
                    parameter = study.Scan!.Parameter,
                    from = study.Scan.From,
                    to = study.Scan.To,
                    unit = study.Scan.Unit,
                    points = study.Scan.Points,
                    spacing = study.Scan.Spacing,
                },
            },
            CommandJson.Options);

        return text + "\n";
    }

    private static ScanOutcome Planned(
        string studyPath, string modelPath, FigureOfMeritInfo figure, ScanAxis axis, ScanDocument scan) => new()
        {
            StudyPath = studyPath,
            ModelPath = modelPath,
            FigureOfMerit = figure,
            Parameter = axis.Parameter,
            Unit = scan.Unit!,
            From = scan.From,
            To = scan.To,
            Spacing = axis.Spacing.ToString().ToLowerInvariant(),
            Succeeded = 0,
            Points = [],
            Artifacts = [],
        };

    /// <summary>Runs a scan.</summary>
    /// <param name="studyPath">Path to the study file.</param>
    /// <param name="project">Where artifacts belong.</param>
    /// <param name="dryRun">Report what would be done and compute nothing (CLI-4).</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The study or the model does not validate.</exception>
    /// <remarks>
    /// The operation every curve in this engine has so far been produced by a loop in
    /// a test file: the low-mass cut-off scans, the extraction-slot scan, the drift
    /// scan. Written as a study it gets what those did not - a manifest, a result
    /// file beside the model, and a form an agent can author.
    /// </remarks>
    /// <param name="progress">Told how far the scan has got each time a point finishes, or null.</param>
    /// <param name="stopping">
    /// Watched for a request to give up, between points. A stopped scan stores nothing.
    /// </param>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    public static ScanOutcome Scan(
        string studyPath,
        ProjectLayout project,
        bool dryRun = false,
        Action<ScanProgress>? progress = null,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        var (study, modelPath, absolute) = Load(studyPath);

        return Scan(study, modelPath, absolute, project, dryRun, progress, writeStudy: null, stopping);
    }

    /// <summary>Runs a scan whose study is in hand: read from its file, or not yet written to one.</summary>
    private static ScanOutcome Scan(
        StudyDocument study,
        string modelPath,
        string absolute,
        ProjectLayout project,
        bool dryRun,
        Action<ScanProgress>? progress,
        Action? writeStudy,
        CancellationToken stopping)
    {
        var figure = Figure(Required(study.FigureOfMerit));
        var axis = StudyBinding.Axis(study);
        var modelText = File.ReadAllText(modelPath);
        var document = ModelJson.Parse(modelText);

        var unit = study.Scan!.Unit!;
        var planned = Planned(absolute, modelPath, figure, axis, study.Scan);

        if (dryRun)
        {
            return planned;
        }

        var inputHashes = RunInputs.Capture(document, modelPath, project.Root, writeStudy is null ? absolute : null);
        var ledger = new WarningLedger();

        var evaluate = Evaluate(
            figure.Name, project, study.EnergySpread, study.Ions, ledger, out var extension);

        // One conversion out of SI for the figure and one for the scan variable, so
        // nothing leaves here as a bare number under a label it does not match.
        var figureScale = 1.0 / Core.Units.Quantity.From(1.0, figure.Unit).SiValue;
        var axisScale = 1.0 / Core.Units.Quantity.From(1.0, unit).SiValue;

        ScanRow Row(ScanPoint p) => new(p.ValueSi * axisScale, p.FigureOfMerit * figureScale, p.Failure);

        // The points so far, kept in the order of the scan whatever order they finish in.
        var finished = new SortedDictionary<int, ScanRow>();
        var said = new System.Diagnostics.Stopwatch();

        var result = ParameterScan.Run(
            document, axis, evaluate, Path.GetDirectoryName(modelPath),
            study.MaxParallelism,
            progress is null
                ? null
                : point =>
                {
                    finished[point.Index] = Row(point);

                    // The first and the last always, and between them no oftener than anybody can
                    // see: each report carries every point so far, so one a point is the square
                    // of them, and a scan of thousands spent its time reporting.
                    if (finished.Count > 1 && finished.Count < axis.Points && said.ElapsedMilliseconds < 50)
                    {
                        return;
                    }

                    said.Restart();
                    progress(new ScanProgress(
                        finished.Count,
                        axis.Points,
                        planned with
                        {
                            Points = [.. finished.Values],
                            Succeeded = finished.Values.Count(r => r.FigureOfMerit is not null),
                        }));
                },
            stopping);

        var span = Math.Abs(axis.To.SiValue - axis.From.SiValue);

        var outcome = planned with
        {
            Nominal = result.Nominal * figureScale,
            Succeeded = result.Succeeded,
            Points = [.. result.Points.Select(Row)],
            Steepest = result.SteepestInterval is { } steepest && span > 0.0
                ? new ScanTransition(
                    steepest.LowSi * axisScale,
                    steepest.HighSi * axisScale,
                    double.IsPositiveInfinity(steepest.Change) ? null : steepest.Change * figureScale,
                    double.IsPositiveInfinity(steepest.Change),
                    Math.Abs(steepest.HighSi - steepest.LowSi) / span)
                : null,
            Warnings = [.. result.Warnings, .. ledger.Collected],
            Artifacts = [],
        };

        if (writeStudy is not null)
        {
            writeStudy();

            // The manifest vouches for the study as it does for one read from its file.
            inputHashes = new SortedDictionary<string, string>(inputHashes.ToDictionary(), StringComparer.Ordinal)
            {
                [RunManifest.Portable(Path.GetRelativePath(project.Root, absolute))] = ContentHash.OfInputFile(absolute),
            };
        }

        return outcome with
        {
            Artifacts =
            [
                Write(project, absolute, "scan", outcome),
                WriteManifest(
                    project, absolute, "scan", modelPath, modelText,
                    document.SchemaVersion,
                    document.Transport?.Mode ?? "trajectory", study.Seed, extension,
                    DateTimeOffset.UtcNow, inputHashes, outcome),
            ],
        };
    }

    /// <summary>Locates a Class B boundary by bisection.</summary>
    /// <param name="studyPath">Path to the study file.</param>
    /// <param name="project">Where artifacts belong.</param>
    /// <param name="dryRun">Report what would be done and compute nothing (CLI-4).</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The study or the model does not validate.</exception>
    /// <remarks>
    /// The half of §12's Class B that a scan cannot do. A scan says which of its
    /// intervals the figure moves fastest across; this says where the crossing is,
    /// to ACC-6's one part in five hundred, for about eleven evaluations instead of
    /// five hundred and one.
    /// </remarks>
    public static BoundaryOutcome Boundary(string studyPath, ProjectLayout project, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(project);

        var (study, modelPath, absolute) = Load(studyPath);
        var figure = Figure(Required(study.FigureOfMerit));
        var (axis, threshold, sense, resolution, budget) = StudyBinding.Boundary(study);
        var modelText = File.ReadAllText(modelPath);
        var document = ModelJson.Parse(modelText);

        var unit = study.Boundary!.Unit!;
        var inside = sense.ToString().ToLowerInvariant();

        if (dryRun)
        {
            return new BoundaryOutcome
            {
                StudyPath = absolute,
                ModelPath = modelPath,
                FigureOfMerit = figure,
                Parameter = axis.Parameter,
                Unit = unit,
                Threshold = threshold,
                Inside = inside,
                Evaluations = 0,
                ResolvedFraction = double.NaN,
                Converged = false,
                Artifacts = [],
            };
        }

        var inputHashes = RunInputs.Capture(document, modelPath, project.Root, absolute);
        var ledger = new WarningLedger();

        var evaluate = Evaluate(
            figure.Name, project, study.EnergySpread, study.Ions, ledger, out var extension);

        var result = BoundarySearch.Run(
            document,
            axis,
            evaluate,
            threshold,
            sense,
            resolution,
            budget,
            Path.GetDirectoryName(modelPath));

        var outcome = new BoundaryOutcome
        {
            StudyPath = absolute,
            ModelPath = modelPath,
            FigureOfMerit = figure,
            Parameter = axis.Parameter,
            Unit = unit,
            Threshold = threshold,
            Inside = inside,
            Boundary = MeasuredJson.From(result.Boundary, unit),
            Evaluations = result.Evaluations,
            ResolvedFraction = result.ResolvedFraction,
            Converged = result.MetAccuracyTarget,
            Probes = result.Probes,
            SecondCrossingSi = result.SecondCrossingSi,
            Warnings = [.. result.Warnings, .. ledger.Collected],
            Artifacts = [],
        };

        return outcome with
        {
            Artifacts =
            [
                Write(project, absolute, "boundary", outcome),
                WriteManifest(
                    project, absolute, "boundary", modelPath, modelText,
                    document.SchemaVersion,
                    document.Transport?.Mode ?? "trajectory", study.Seed, extension,
                    DateTimeOffset.UtcNow, inputHashes, outcome),
            ],
        };
    }

    /// <summary>Runs an optimization.</summary>
    /// <param name="studyPath">Path to the study file.</param>
    /// <param name="project">Where artifacts belong.</param>
    /// <param name="dryRun">Report what would be done and compute nothing (CLI-4).</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The study or the model does not validate.</exception>
    public static OptimizeOutcome Optimize(string studyPath, ProjectLayout project, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(project);

        var (study, modelPath, absolute) = Load(studyPath);
        var figure = Figure(Required(study.FigureOfMerit));
        var variables = StudyBinding.Variables(study);
        var algorithm = StudyBinding.Algorithm(study);
        var sense = StudyBinding.Sense(study, figure);
        var modelText = File.ReadAllText(modelPath);
        var document = ModelJson.Parse(modelText);

        if (dryRun)
        {
            return new OptimizeOutcome
            {
                StudyPath = absolute,
                ModelPath = modelPath,
                FigureOfMerit = figure,
                Algorithm = algorithm.ToString(),
                Sense = sense.ToString(),
                Best = new Dictionary<string, MeasuredJson>(StringComparer.Ordinal),
                Objective = MeasuredJson.From(Empty(figure), figure.Unit),
                Evaluations = 0,
                Failures = 0,
                Converged = false,
                History = [],
                Artifacts = [],
            };
        }

        var inputHashes = RunInputs.Capture(document, modelPath, project.Root, absolute);
        var ledger = new WarningLedger();

        var result = Optimizer.Run(
            document,
            variables,
            Evaluate(figure.Name, project, study.EnergySpread, study.Ions, ledger, out var extension),
            sense,
            algorithm,
            new OptimizationSettings
            {
                MaximumEvaluations = study.MaximumEvaluations,
                ParameterTolerance = study.ParameterTolerance,
                ObjectiveTolerance = study.ObjectiveTolerance,
                ObjectiveDimension = figure.Dimension,
                Seed = study.Seed,
            },
            Path.GetDirectoryName(modelPath));

        var best = new Dictionary<string, MeasuredJson>(StringComparer.Ordinal);

        foreach (var (name, measured) in result.Best.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            // Reported in the parameter's own dimension. A length that came back
            // in meters when the model was written in millimeters is technically
            // correct and practically useless.
            best[name] = MeasuredJson.From(measured, UnitFor(measured));
        }

        var outcome = new OptimizeOutcome
        {
            StudyPath = absolute,
            ModelPath = modelPath,
            FigureOfMerit = figure,
            Algorithm = algorithm.ToString(),
            Sense = sense.ToString(),
            Best = best,
            Objective = MeasuredJson.From(result.Objective, figure.Unit),
            Evaluations = result.Evaluations,
            Failures = result.Failures,
            Converged = result.Converged,
            History = result.History,
            Warnings = ledger.Collected,
            Artifacts = [],
        };

        return outcome with
        {
            Artifacts =
            [
                Write(project, absolute, "optimize", outcome),
                WriteManifest(
                    project, absolute, "optimize", modelPath, modelText,
                    document.SchemaVersion,
                    document.Transport?.Mode ?? "trajectory", study.Seed, extension,
                    DateTimeOffset.UtcNow, inputHashes, outcome),
            ],
        };
    }

    /// <summary>An empty envelope, for a dry run that computed nothing.</summary>
    private static Core.Results.Measured Empty(FigureOfMeritInfo figure)
    {
        var zero = Core.Units.Quantity.From(0.0, figure.Unit);

        return new Core.Results.Measured(
            zero,
            Core.Results.UncertaintyInterval.Symmetric(zero, zero, 1.0),
            new Core.Results.Evidence.Search(0, Converged: false, SpreadSi: 0.0),
            [
                new Core.Results.ValidityWarning(
                    "study.dry-run",
                    "nothing was computed: this is what the study would do, not what it found",
                    Core.Results.WarningSeverity.Qualified),
            ]);
    }

    /// <summary>A display unit for a parameter's dimension.</summary>
    /// <remarks>
    /// Millimeters for a length and volts for a potential, because that is what
    /// the models are written in; anything else falls back to coherent SI, which
    /// the envelope can always render.
    /// </remarks>
    private static string UnitFor(Core.Results.Measured measured)
    {
        if (measured.Dimension == Core.Units.Quantity.From(1.0, "mm").Dimension)
        {
            return "mm";
        }

        if (measured.Dimension == Core.Units.Quantity.From(1.0, "V").Dimension)
        {
            return "V";
        }

        return "1";
    }

    private static string Required(string? figureOfMerit)
    {
        if (!string.IsNullOrWhiteSpace(figureOfMerit))
        {
            return figureOfMerit;
        }

        throw new EinzelException(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = "/figureOfMerit",
            Constraint = "a study says which figure of merit it records",
            Suggestion = $"one of: {string.Join(", ", FiguresOfMerit.All.Select(f => f.Name))}",
        });
    }

    private static byte[] OutcomeBytes<T>(T outcome) => ArtifactFiles.Utf8(CommandJson.Write(outcome));

    private static string Write<T>(ProjectLayout project, string studyPath, string kind, T outcome)
    {
        Directory.CreateDirectory(project.Results);

        var stem = Path.GetFileNameWithoutExtension(studyPath);
        var path = Path.Combine(project.Results, $"{stem}.{kind}.json");
        ArtifactFiles.Write(null, path, OutcomeBytes(outcome));

        return Path.GetRelativePath(project.Root, path);
    }
}
