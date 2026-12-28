using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Fields;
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

    /// <summary>Every instrument drawn, in order: where its parameters were, in the study's units, and what it gave.</summary>
    /// <remarks>Empty in a result an earlier build stored, which kept their number and not them.</remarks>
    public IReadOnlyList<SearchRow> Drawn { get; init; } = [];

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
public sealed record ScanRow(double Value, double? FigureOfMerit, string? Failure)
{
    /// <summary>The second parameter's value there, in its own unit, or null in a scan of one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Against { get; init; }
}

/// <summary>The second parameter of a scan of two, and where its map has values.</summary>
/// <param name="Parameter">Which parameter.</param>
/// <param name="Unit">The unit its values are in.</param>
/// <param name="From">Where its range starts.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Spacing">How its points were spaced.</param>
/// <param name="Values">Every value of it.</param>
/// <param name="Across">Every value of the first parameter, each computed with each of <paramref name="Values"/>.</param>
public sealed record ScanAgainst(
    string Parameter, string Unit, double From, double To, string Spacing, IReadOnlyList<double> Values, IReadOnlyList<double> Across);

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
    int? Ions = null)
{
    /// <summary>A second parameter to vary with the first, at as many points, or null. The figure is read at every pair.</summary>
    public SearchedParameter? Also { get; init; }
}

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

    /// <summary>The second parameter, or null in a scan of one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScanAgainst? Against { get; init; }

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

    /// <summary>One end of the range searched, in <see cref="Unit"/>, or null in a result an earlier build stored.</summary>
    public double? From { get; init; }

    /// <summary>The other end.</summary>
    public double? To { get; init; }

    /// <summary>Every place tried, in the order they were.</summary>
    /// <remarks>Empty in a result an earlier build stored.</remarks>
    public IReadOnlyList<ScanRow> Tried { get; init; } = [];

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

/// <summary>A search for the best value of one parameter, described and not yet in a study file.</summary>
/// <param name="Parameter">What to vary.</param>
/// <param name="From">The least value to try, in the parameter's own unit.</param>
/// <param name="To">The greatest.</param>
/// <param name="FigureOfMerit">What to make best.</param>
/// <param name="Sense"><c>minimize</c> or <c>maximize</c>, or null for the figure's own.</param>
/// <param name="Target">A value of the figure to come near to in place of either, in its own unit, or null.</param>
/// <param name="Look">How many places over the range to look at first.</param>
/// <param name="Tries">The most times to run the model in all.</param>
/// <param name="Ions">How many ions a figure of a cloud flies, or null for the usual number.</param>
public sealed record OptimizeRequest(
    string Parameter,
    double From,
    double To,
    string FigureOfMerit,
    string? Sense = null,
    double? Target = null,
    int Look = OptimizeRequest.UsualLook,
    int Tries = OptimizeRequest.UsualTries,
    int? Ions = null)
{
    /// <summary>What to vary together with <see cref="Parameter"/>, each over a range of its own.</summary>
    public IReadOnlyList<SearchedParameter> Also { get; init; } = [];

    /// <summary>How many places are looked at unless another number is asked for.</summary>
    public const int UsualLook = 15;

    /// <summary>How many times the model is run at most unless another number is asked for.</summary>
    public const int UsualTries = 60;

    /// <summary>How many tries a search over several settings together usually has.</summary>
    /// <param name="settings">How many settings.</param>
    /// <returns>The tries.</returns>
    /// <remarks>Measured on a mirror and a lens: two settings settle in about 80 tries and three in about 115.</remarks>
    public static int UsualTriesFor(int settings) => UsualTries * Math.Max(1, settings);
}

/// <summary>What a search varied one parameter over.</summary>
/// <param name="Unit">The unit the ends, and the values tried, are in.</param>
/// <param name="From">The least.</param>
/// <param name="To">The greatest.</param>
public sealed record SearchRange(string Unit, double From, double To);

/// <summary>One place a search tried.</summary>
/// <param name="At">The value of each parameter searched, in its range's unit.</param>
/// <param name="FigureOfMerit">What was found, in the figure's unit, or null.</param>
/// <param name="Failure">Why there was nothing to find, or null.</param>
public sealed record SearchRow(IReadOnlyDictionary<string, double> At, double? FigureOfMerit, string? Failure);

/// <summary>How far a search has got.</summary>
/// <param name="Done">How many places have been tried.</param>
/// <param name="AtMost">How many may be.</param>
/// <param name="SoFar">Every place tried so far.</param>
public sealed record SearchProgress(int Done, int AtMost, OptimizeOutcome SoFar);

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

    /// <summary>The value the figure was to come near to, in its unit, or null where it was to go as far as it goes.</summary>
    public double? Target { get; init; }

    /// <summary>What each parameter was varied over; empty in a result stored before searches kept it.</summary>
    public IReadOnlyDictionary<string, SearchRange> Ranges { get; init; } = new Dictionary<string, SearchRange>(StringComparer.Ordinal);

    /// <summary>Every place tried, in the order the search came to them, the model's own values first.</summary>
    public IReadOnlyList<SearchRow> Tried { get; init; } = [];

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
public static partial class StudyCommand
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
    internal static FigureOfMeritInfo Figure(string name) =>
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
            var extension = ExtensionObjective.Reporting(
                name, project.Extensions, Path.Combine(project.Scratch, "ext"),
                out var used, energySpread, ions);

            provenance = used;

            // Built once, since it looks for an interpreter. What it is handed are the engine's own
            // figures, and what those earn is this evaluation's (GRD-2).
            build = evaluation => model => extension(model, evaluation.Add);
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
            ComputePath = ComputeLedger.Path,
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

        return (Named(study), modelPath, absolute);
    }

    /// <summary>A study with each setting it varies under the one name the setting has, which may be written with a slash before it or without.</summary>
    /// <remarks>Two names of one setting are two parameters to a driver, and the second's value would go over the first's.</remarks>
    private static StudyDocument Named(StudyDocument study)
    {
        static string? Of(string? name) => name is not null && ModelSettings.Is(name) ? ModelSettings.Named(name) : name;

        return study with
        {
            Scan = study.Scan is not { } scan ? null : scan with { Parameter = Of(scan.Parameter), Against = scan.Against is { } against ? against with { Parameter = Of(against.Parameter) } : null },
            Boundary = study.Boundary is { } boundary ? boundary with { Parameter = Of(boundary.Parameter) } : null,
            Channels = study.Channels?.Select(c => c with { Parameter = Of(c.Parameter) }).ToList(),
            Variables = study.Variables?.Select(v => v with { Parameter = Of(v.Parameter) }).ToList(),
        };
    }

    /// <summary>Runs a tolerance sweep.</summary>
    /// <param name="studyPath">Path to the study file.</param>
    /// <param name="project">Where artifacts belong.</param>
    /// <param name="dryRun">Report what would be done and compute nothing (CLI-4).</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The study or the model does not validate.</exception>
    /// <param name="progress">Told each time an instrument has been flown, on whichever thread did it, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between instruments. A stopped sweep stores nothing.</param>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    public static SweepOutcome Sweep(
        string studyPath, ProjectLayout project, bool dryRun = false, Action<SweepProgress>? progress = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        var (study, modelPath, absolute) = Load(studyPath);

        return Sweep(study, modelPath, absolute, project, dryRun, progress, writeStudy: null, stopping);
    }

    /// <summary>Runs a sweep whose study is in hand: read from its file, or not yet written to one.</summary>
    private static SweepOutcome Sweep(
        StudyDocument study,
        string modelPath,
        string absolute,
        ProjectLayout project,
        bool dryRun,
        Action<SweepProgress>? progress,
        Action? writeStudy,
        CancellationToken stopping)
    {
        using var computed = ComputeLedger.Open();

        var figure = Figure(Required(study.FigureOfMerit));
        var channels = StudyBinding.Channels(study);
        var modelText = File.ReadAllText(modelPath);
        var document = StudyBinding.Of(study, ModelJson.Parse(modelText));
        var surface = Surface(document, modelPath);

        // Before a dry run answers, so that it refuses what the sweep would.
        for (var k = 0; k < channels.Count; k++)
        {
            channels[k].Bind(surface, $"/channels/{k}");
        }

        var planned = new SweepOutcome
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

        if (dryRun)
        {
            return planned;
        }

        // One conversion from SI into the figure's unit, applied to everything the
        // sweep reports, so nothing leaves here as a bare number under a label it
        // does not match.
        var scale = 1.0 / Core.Units.Quantity.From(1.0, figure.Unit).SiValue;
        var units = study.Channels!.ToDictionary(
            c => c.Parameter!, c => 1.0 / Core.Units.Quantity.From(1.0, c.Unit!).SiValue, StringComparer.Ordinal);

        SearchRow Row(SweepDraw d) => new(
            d.Parameters.ToDictionary(p => p.Key, p => p.Value.SiValue * units[p.Key], StringComparer.Ordinal), d.FigureOfMerit * scale, d.Failure);

        var sofar = new List<SearchRow>();
        var flown = 0;
        var said = new System.Diagnostics.Stopwatch();
        var all = study.Draws + (study.OneAtATime ? 2 * channels.Count : 0);

        var inputHashes = RunInputs.Capture(document, modelPath, project.Root, writeStudy is null ? absolute : null);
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
            study.MaxParallelism,
            progress is null
                ? null
                : draw =>
                {
                    flown++;

                    // An attribution's are not draws, and count toward how much is left alone.
                    if (draw.Index >= 0)
                    {
                        sofar.Add(Row(draw));
                    }

                    // No oftener than anybody can see: each report carries every draw so far.
                    if (flown > 1 && flown < all && said.ElapsedMilliseconds < 50)
                    {
                        return;
                    }

                    said.Restart();
                    progress(new SweepProgress(flown, all, planned with
                    {
                        Drawn = [.. sofar],
                        Succeeded = sofar.Count(r => r.FigureOfMerit is not null),
                        Draws = sofar.Count,
                    }));
                },
            stopping);

        var outcome = planned with
        {
            Nominal = result.Nominal * scale,
            Succeeded = result.Succeeded,
            Draws = result.Draws.Count,
            Distribution = result.Distribution is { } distribution
                ? MeasuredJson.From(distribution, figure.Unit)
                : null,
            Sensitivity = [.. result.Sensitivity.Select(c => new SweepSensitivity(
                c.Parameter, c.Low * scale, c.High * scale, c.Swing * scale))],
            Drawn = [.. result.Draws.Select(Row)],
            Warnings = ledger.Collected,
        };

        if (writeStudy is not null)
        {
            writeStudy();
            inputHashes = WithStudy(inputHashes, project, absolute);
        }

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

        var (model, figure, parameter) = Described(modelPath, request.Parameter, request.FigureOfMerit, "/scan/parameter");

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

        var points = request.Points;
        var called = parameter.Name;

        if (request.Also is { } also)
        {
            var second = Described(modelPath, also.Parameter, request.FigureOfMerit, "/scan/against/parameter").Parameter;

            study = study with
            {
                Name = $"{figure.Name} against {parameter.Name} and {second.Name}",
                Scan = study.Scan with
                {
                    Against = new ScanAgainstDocument
                    {
                        Parameter = second.Name, From = also.From, To = also.To, Unit = UnitOf(second), Points = request.Points,
                    },
                },
            };

            called += "-by-" + second.Name;

            if ((long)points * points > MostScanPoints)
            {
                throw Unfit(
                    "/scan/points",
                    string.Create(CultureInfo.InvariantCulture, $"{points} points of each is {(long)points * points} runs, and a scan described here has {MostScanPoints} at most"),
                    "ask for fewer, or write a study file, where each has its own");
            }

            points *= points;
        }

        // Refused here, before a file is written, by the checks the scan itself makes.
        ParameterScan.Bind(
            Bounds(model, study.Scan.Against?.Parameter is { } other ? [parameter.Name, other] : [parameter.Name]),
            StudyBinding.Axis(study), StudyBinding.Against(study));

        var path = Path.Combine(project.Studies, FileName(model, called, figure.Name));

        study = study with
        {
            Model = Path.GetRelativePath(project.Studies, model).Replace('\\', '/'),
            MaxParallelism = AtOnce(model, points),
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

    /// <summary>The model, the figure and the parameter a described study is of, or what is wrong with them.</summary>
    /// <remarks>
    /// The range is in the parameter's own unit, as a value set from the command line is; the
    /// study that is written says which.
    /// </remarks>
    private static (string Model, FigureOfMeritInfo Figure, ParameterOutline Parameter) Described(
        string modelPath, string name, string figureOfMerit, string at)
    {
        var model = Path.GetFullPath(modelPath);
        var outline = OutlineCommand.Execute(model);

        if (!outline.Valid)
        {
            throw new EinzelException(outline.Errors);
        }

        var figure = Figure(Required(figureOfMerit));

        var varied = Varied(outline).ToList();

        // Read with the slash an error's path starts with or without it, and written without, as it is listed.
        var parameter = varied.FirstOrDefault(p => p.Name == (ModelSettings.Is(name) ? ModelSettings.Named(name) : name))
            ?? outline.Parameters.FirstOrDefault(p => p.Name == name)
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = at,
                Constraint = outline.Settings.FirstOrDefault(s => s.Path == ModelSettings.Named(name)) is not { } setting
                    ? $"the model has no parameter or setting '{name}'"
                    : setting.Expression is { } formula
                        ? $"'{name}' is worked out as '{formula}', so its value is the formula's"
                        : $"'{name}' is not a value along a range, or the model does not give it",
                Suggestion = "it can be varied over " + string.Join(", ", varied.Select(p => p.Name)),
            });

        return (model, figure, parameter);
    }

    /// <summary>The bounds a study's ranges are held to: the model's parameters, and with them the settings the study varies.</summary>
    /// <remarks>
    /// Those settings and no others. A setting has the bounds it is listed with once it is varied, and a model may hold
    /// one past them that nothing it does reads: that is no reason to refuse a study of something else.
    /// </remarks>
    private static ParameterSurface Bounds(string model, params IEnumerable<string> names)
    {
        var validation = ModelValidator.Validate(
            ModelSettings.Varying(ModelJson.Parse(File.ReadAllText(model)), names), null, Path.GetDirectoryName(model));

        return validation.Model?.Parameters ?? throw new EinzelException(validation.Errors);
    }

    /// <summary>What a study of a model can vary: its free parameters, and then the settings outside them.</summary>
    private static IEnumerable<ParameterOutline> Varied(OutlineOutcome outline) =>
        outline.Parameters.Where(p => p is { Editable: true, Value: not null }).Concat(outline.Settings.Where(s => s.Variable).Select(
            s => new ParameterOutline(s.Path, s.Value, null, s.Unit, s.ResolvedSi, s.Minimum, null, s.Description, true)));

    /// <summary>Describes a search for the best value of one parameter, and runs it.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="request">What to vary, over what, and what to make best.</param>
    /// <param name="project">Where the study and its results belong.</param>
    /// <param name="dryRun">Report what would be done, write nothing and compute nothing (CLI-4).</param>
    /// <param name="progress">Told each time a place has been tried, on whichever thread did it, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between places.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">
    /// The model does not validate, the request does not fit it, or a study that is not this
    /// search already has the name.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    /// <remarks>
    /// Written down as a study and run as one, by the rules of a described scan: under
    /// <c>studies/</c>, one file for each model, parameter and figure, replaced only where this
    /// wrote it, and only when the search has finished.
    /// </remarks>
    public static OptimizeOutcome Optimize(
        string modelPath,
        OptimizeRequest request,
        ProjectLayout project,
        bool dryRun = false,
        Action<SearchProgress>? progress = null,
        CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(project);

        var (model, figure, parameter) = Described(modelPath, request.Parameter, request.FigureOfMerit, "/variables/0/parameter");

        // The model's own place is tried as well, and a search of a look and nothing after it is a scan.
        if (request.Look < 3 || request.Tries < request.Look + 4)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.ValueOutOfBounds,
                Path = request.Look < 3 ? "/look" : "/maximumEvaluations",
                Constraint = string.Create(
                    CultureInfo.InvariantCulture,
                    $"a search looks at 3 places or more and tries at least 4 more than that, not {request.Look} and {request.Tries}"),
                Suggestion = string.Create(CultureInfo.InvariantCulture, $"{OptimizeRequest.UsualLook} and {OptimizeRequest.UsualTries} are usual"),
            });
        }

        List<VariableDocument> variables = [Between(parameter, request.From, request.To)];

        foreach (var also in request.Also)
        {
            var at = $"/variables/{variables.Count}/parameter";
            var (_, _, another) = Described(modelPath, also.Parameter, request.FigureOfMerit, at);

            if (variables.Any(v => v.Parameter == another.Name))
            {
                throw Unfit(at, $"'{another.Name}' is given two ranges", "give it one");
            }

            variables.Add(Between(another, also.From, also.To));
        }

        static VariableDocument Between(ParameterOutline parameter, double from, double to) => new()
        {
            Parameter = parameter.Name,
            Minimum = Math.Min(from, to),
            Maximum = Math.Max(from, to),
            Unit = UnitOf(parameter),
        };

        var study = new StudyDocument
        {
            Name = $"best {string.Join(", ", variables.Select(v => v.Parameter))} for {figure.Name}",
            Description = SearchDescribedHere,
            FigureOfMerit = figure.Name,
            Ions = request.Ions ?? FiguresOfMerit.DefaultIons,
            Sense = request.Sense,
            Target = request.Target,
            Look = request.Look,
            MaximumEvaluations = request.Tries,

            // A range somebody typed, to a five-thousandth: finer than they set a voltage.
            ParameterTolerance = 2e-4,

            // Between two places a value lies between, each try is far nearer than the last.
            ObjectiveTolerance = request.Target is null ? 1e-4 : 1e-5,
            Variables = variables,
        };

        StudyBinding.Sense(study, figure);

        var bound = StudyBinding.Variables(study);
        var bounds = Bounds(model, bound.Select(b => b.Parameter));

        for (var k = 0; k < bound.Count; k++)
        {
            bound[k].Bind(bounds, $"/variables/{k}/parameter");
        }

        var path = Path.Combine(project.Studies, FileName(model, string.Join("-", variables.Select(v => v.Parameter)), figure.Name, "best-"));

        study = study with
        {
            Model = Path.GetRelativePath(project.Studies, model).Replace('\\', '/'),
            MaxParallelism = AtOnce(model, request.Look),
        };

        RefuseAnothersStudy(path, study);
        ArtifactFiles.CheckAll([(null, path)], model);

        void Store()
        {
            RefuseAnothersStudy(path, study);
            ArtifactFiles.Write(null, path, ArtifactFiles.Utf8(Written(study)), model);
        }

        return Optimize(study, model, path, project, dryRun, progress, Store, stopping);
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
            [.. Varied(outline).Select(Offered)],
            [.. FiguresOfMerit.All, .. ExtensionObjective.Offered(full)],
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

    private const string SearchDescribedHere = "Written by einzel optimize from a range given on the command line or in the window.";

    private const int LongestName = 160;

    private static string FileName(string model, string parameter, string figure, string kind = "")
    {
        var name = $"{Path.GetFileNameWithoutExtension(model)}-{kind}{parameter}-{figure}";

        // A figure may be an extension's, 'ext:name', and a parameter's name is the author's.
        var called = string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-'));

        // The results take the study's name with more after it, and a file's name has an end. What is cut off still tells two apart.
        if (called.Length > LongestName)
        {
            called = called[..(LongestName - 9)] + "-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..8];
        }

        return called + ".json";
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
        var kind = KindOf(study);

        try
        {
            there = JsonSerializer.Deserialize<StudyDocument>(File.ReadAllText(path), Reading);
        }
        catch (JsonException)
        {
            // Not a study at all, so not one this wrote.
        }

        // What asking again changes: the range, how it is gone through, and what is aimed at.
        static StudyDocument ButTheRange(StudyDocument s) => s with
        {
            Scan = null, Channels = null, Draws = 0,

            // How finely an edge is looked for is not asked for, so another number there is somebody's.
            Boundary = s.Boundary is { } edge ? new BoundaryDocument { Resolution = edge.Resolution, MaximumEvaluations = edge.MaximumEvaluations } : null, Seed = s.Channels is null ? s.Seed : 0,
            Ions = 0, MaxParallelism = null, Variables = null, Sense = null, Target = null, Look = 0, MaximumEvaluations = 0,

            // Either of the two this writes, by whether there is a value to come near to.
            ObjectiveTolerance = s.ObjectiveTolerance is 1e-4 or 1e-5 ? 0.0 : s.ObjectiveTolerance,
        };

        if (there is null || there.Scan?.Against?.Parameter != study.Scan?.Against?.Parameter || ButTheRange(there) != ButTheRange(study) || KindOf(there) != KindOf(study) || there.Variables?.Count != study.Variables?.Count
            || there.Channels?.Select(c => c.Distribution).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = kind switch { "scan" => "/scan", "boundary" => "/boundary", "optimize" => "/variables", _ => "/channels" },
                Constraint = $"{path} is already there and is not a {(kind is "scan" or "sweep" ? kind : "search")} this wrote, so it is not replaced",
                Suggestion = $"run it as it is with 'einzel {(there is null ? kind : KindOf(there))}', or rename it",
            });
        }
    }

    // Only what a scan reads: a study file written out whole would carry an optimizer's algorithm
    // and a sweep's draws, and a person opening it would wonder what they do here.
    private static string Written(StudyDocument study)
    {
        if (study.Boundary is { } boundary)
        {
            return JsonSerializer.Serialize(
                new
                {
                    schemaVersion = study.SchemaVersion,
                    name = study.Name,
                    description = study.Description,
                    model = study.Model,
                    figureOfMerit = study.FigureOfMerit,
                    ions = study.Ions,
                    boundary = new
                    {
                        parameter = boundary.Parameter,
                        from = boundary.From,
                        to = boundary.To,
                        unit = boundary.Unit,
                        threshold = boundary.Threshold,
                        inside = boundary.Inside,
                        resolution = boundary.Resolution,
                        maximumEvaluations = boundary.MaximumEvaluations,
                    },
                },
                CommandJson.Options) + "\n";
        }

        if (study.Channels is { } channels)
        {
            return JsonSerializer.Serialize(
                new
                {
                    schemaVersion = study.SchemaVersion,
                    name = study.Name,
                    description = study.Description,
                    model = study.Model,
                    figureOfMerit = study.FigureOfMerit,
                    ions = study.Ions,
                    maxParallelism = study.MaxParallelism,
                    channels = channels.Select(c => new { parameter = c.Parameter, halfWidth = c.HalfWidth, unit = c.Unit, distribution = c.Distribution }),
                    draws = study.Draws,
                    oneAtATime = study.OneAtATime,
                    seed = study.Seed,
                },
                CommandJson.Options) + "\n";
        }

        if (study.Scan is null)
        {
            return JsonSerializer.Serialize(
                new
                {
                    schemaVersion = study.SchemaVersion,
                    name = study.Name,
                    description = study.Description,
                    model = study.Model,
                    figureOfMerit = study.FigureOfMerit,
                    ions = study.Ions,
                    maxParallelism = study.MaxParallelism,
                    variables = study.Variables!.Select(v => new { parameter = v.Parameter, minimum = v.Minimum, maximum = v.Maximum, unit = v.Unit }),
                    sense = study.Sense,
                    target = study.Target,
                    look = study.Look,
                    maximumEvaluations = study.MaximumEvaluations,
                    parameterTolerance = study.ParameterTolerance,
                    objectiveTolerance = study.ObjectiveTolerance,
                },
                CommandJson.Options) + "\n";
        }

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
                    against = study.Scan.Against is { } against
                        ? new
                        {
                            parameter = against.Parameter,
                            from = against.From,
                            to = against.To,
                            unit = against.Unit,
                            points = against.Points,
                            spacing = against.Spacing,
                        }
                        : null,
                },
            },
            CommandJson.Options);

        return text + "\n";
    }

    private static IReadOnlyList<double> Values(ScanAxis axis, string unit)
    {
        var scale = 1.0 / Core.Units.Quantity.From(1.0, unit).SiValue;

        return [.. Enumerable.Range(0, Math.Max(axis.Points, 0)).Select(i => axis.At(i).SiValue * scale)];
    }

    private static ScanOutcome Planned(
        string studyPath, string modelPath, FigureOfMeritInfo figure, ScanAxis axis, ScanDocument scan, ScanAxis? against) => new()
        {
            StudyPath = studyPath,
            ModelPath = modelPath,
            FigureOfMerit = figure,
            Parameter = axis.Parameter,
            Unit = scan.Unit!,
            From = scan.From,
            To = scan.To,
            Spacing = axis.Spacing.ToString().ToLowerInvariant(),
            Against = against is null ? null : new ScanAgainst(
                against.Parameter, scan.Against!.Unit!, scan.Against.From, scan.Against.To, against.Spacing.ToString().ToLowerInvariant(),
                Values(against, scan.Against.Unit!), Values(axis, scan.Unit!)),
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
        using var computed = ComputeLedger.Open();

        var figure = Figure(Required(study.FigureOfMerit));
        var axis = StudyBinding.Axis(study);
        var against = StudyBinding.Against(study);
        var modelText = File.ReadAllText(modelPath);
        var document = StudyBinding.Of(study, ModelJson.Parse(modelText));

        // Before a dry run lists every value of both, so that it refuses what the scan would.
        _ = ParameterScan.Bind(Surface(document, modelPath), axis, against);

        var unit = study.Scan!.Unit!;
        var all = axis.Points * (against?.Points ?? 1);
        var planned = Planned(absolute, modelPath, figure, axis, study.Scan, against);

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

        var againstScale = against is null ? 0.0 : 1.0 / Core.Units.Quantity.From(1.0, study.Scan.Against!.Unit!).SiValue;

        ScanRow Row(ScanPoint p) => new(p.ValueSi * axisScale, p.FigureOfMerit * figureScale, p.Failure) { Against = p.AgainstSi * againstScale };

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
                    if (finished.Count > 1 && finished.Count < all && said.ElapsedMilliseconds < 50)
                    {
                        return;
                    }

                    said.Restart();
                    progress(new ScanProgress(
                        finished.Count,
                        all,
                        planned with
                        {
                            Points = [.. finished.Values],
                            Succeeded = finished.Values.Count(r => r.FigureOfMerit is not null),
                        }));
                },
            against,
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

            inputHashes = WithStudy(inputHashes, project, absolute);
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
    /// <param name="progress">Told each time a place has been tried, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between places. A stopped search stores nothing.</param>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    public static BoundaryOutcome Boundary(
        string studyPath, ProjectLayout project, bool dryRun = false, Action<BoundaryProgress>? progress = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        var (study, modelPath, absolute) = Load(studyPath);

        return Boundary(study, modelPath, absolute, project, dryRun, progress, writeStudy: null, stopping);
    }

    /// <summary>Runs a search for an edge whose study is in hand: read from its file, or not yet written to one.</summary>
    private static BoundaryOutcome Boundary(
        StudyDocument study,
        string modelPath,
        string absolute,
        ProjectLayout project,
        bool dryRun,
        Action<BoundaryProgress>? progress,
        Action? writeStudy,
        CancellationToken stopping)
    {
        using var computed = ComputeLedger.Open();

        var figure = Figure(Required(study.FigureOfMerit));
        var (axis, threshold, sense, resolution, budget) = StudyBinding.Boundary(study);
        var modelText = File.ReadAllText(modelPath);
        var document = StudyBinding.Of(study, ModelJson.Parse(modelText));

        // Before a dry run answers, so that it refuses what the search would.
        axis.Bind(Surface(document, modelPath), "/boundary");

        var unit = study.Boundary!.Unit!;
        var inside = sense.ToString().ToLowerInvariant();

        var planned = new BoundaryOutcome
        {
            StudyPath = absolute,
            ModelPath = modelPath,
            FigureOfMerit = figure,
            Parameter = axis.Parameter,
            Unit = unit,
            Threshold = threshold,
            Inside = inside,
            From = study.Boundary.From,
            To = study.Boundary.To,
            Evaluations = 0,
            ResolvedFraction = double.NaN,
            Converged = false,
            Artifacts = [],
        };

        if (dryRun)
        {
            return planned;
        }

        var figureUnit = Core.Units.Quantity.From(1.0, figure.Unit).SiValue;
        var axisUnit = Core.Units.Quantity.From(1.0, unit).SiValue;

        ScanRow Row(BoundaryTry t) => new(t.ValueSi / axisUnit, t.FigureOfMerit / figureUnit, t.Failure);

        // The ends, a halving for each factor of two, and a walk of as many steps to either side.
        var halvings = (int)Math.Ceiling(Math.Log2(1.0 / resolution));
        var atMost = 2 + (3 * Math.Max(halvings, 1));
        var sofar = new List<ScanRow>();

        var inputHashes = RunInputs.Capture(document, modelPath, project.Root, writeStudy is null ? absolute : null);
        var ledger = new WarningLedger();

        var evaluate = Evaluate(
            figure.Name, project, study.EnergySpread, study.Ions, ledger, out var extension);

        BoundaryResult result;

        try
        {
            result = BoundarySearch.Run(
                document,
                axis,
                evaluate,
                threshold * figureUnit,
                sense,
                resolution,
                budget,
                Path.GetDirectoryName(modelPath),
                t =>
                {
                    sofar.Add(Row(t));
                    progress?.Invoke(new BoundaryProgress(
                        sofar.Count, Math.Max(atMost, sofar.Count), planned with { Tried = [.. sofar], Evaluations = sofar.Count }));
                },
                stopping);
        }
        catch (EinzelException refused) when (refused.Error.Path == "/boundary" && sofar.Count == 2)
        {
            // The search works in SI and says so; here is where the units are known.
            throw new EinzelException(refused.Error with { Constraint = NoEdge(planned, sofar) });
        }

        var outcome = planned with
        {
            Tried = sofar,
            Boundary = MeasuredJson.From(result.Boundary, unit),
            Evaluations = result.Evaluations,
            ResolvedFraction = result.ResolvedFraction,
            Converged = result.MetAccuracyTarget,
            Probes = result.Probes,
            SecondCrossingSi = result.SecondCrossingSi,
            Warnings = [.. result.Warnings, .. ledger.Collected],
        };

        if (writeStudy is not null)
        {
            writeStudy();
            inputHashes = WithStudy(inputHashes, project, absolute);
        }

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

    /// <summary>Why there is no edge to find in a range: what the figure is at each end, in the units a person gave.</summary>
    private static string NoEdge(BoundaryOutcome planned, List<ScanRow> ends)
    {
        static string Unit(string unit) => unit is "1" or "" ? string.Empty : " " + unit;

        string At(ScanRow end) => string.Create(
            CultureInfo.InvariantCulture,
            $"{(end.FigureOfMerit is { } figure ? figure.ToString("G6", CultureInfo.InvariantCulture) + Unit(planned.FigureOfMerit.Unit) : "nothing to read")} at {end.Value:G6}{Unit(planned.Unit)}");

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{planned.FigureOfMerit.Name} does not cross {planned.Threshold:G6}{Unit(planned.FigureOfMerit.Unit)} between the ends of the range: it is {At(ends[0])} and {At(ends[1])}");
    }

    /// <summary>Runs an optimization.</summary>
    /// <param name="studyPath">Path to the study file.</param>
    /// <param name="project">Where artifacts belong.</param>
    /// <param name="dryRun">Report what would be done and compute nothing (CLI-4).</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="studyPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The study or the model does not validate.</exception>
    /// <param name="progress">Told each time a place has been tried, on whichever thread did it, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between places. A stopped search stores nothing.</param>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    public static OptimizeOutcome Optimize(
        string studyPath,
        ProjectLayout project,
        bool dryRun = false,
        Action<SearchProgress>? progress = null,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        var (study, modelPath, absolute) = Load(studyPath);

        return Optimize(study, modelPath, absolute, project, dryRun, progress, writeStudy: null, stopping);
    }

    /// <summary>Runs a search whose study is in hand: read from its file, or not yet written to one.</summary>
    private static OptimizeOutcome Optimize(
        StudyDocument study,
        string modelPath,
        string absolute,
        ProjectLayout project,
        bool dryRun,
        Action<SearchProgress>? progress,
        Action? writeStudy,
        CancellationToken stopping)
    {
        using var computed = ComputeLedger.Open();

        var figure = Figure(Required(study.FigureOfMerit));
        var variables = StudyBinding.Variables(study);
        var algorithm = StudyBinding.Algorithm(study);
        var sense = StudyBinding.Sense(study, figure);
        var look = StudyBinding.Look(study);
        var modelText = File.ReadAllText(modelPath);
        var document = StudyBinding.Of(study, ModelJson.Parse(modelText));

        // Before a dry run answers, so that it refuses what the search would.
        var ranges = Ranges(study, variables, document, modelPath);

        var planned = new OptimizeOutcome
        {
            Ranges = ranges,
            StudyPath = absolute,
            ModelPath = modelPath,
            FigureOfMerit = figure,
            Algorithm = algorithm.ToString(),
            Sense = study.Target is null ? sense.ToString() : "Target",
            Target = study.Target,
            Best = new Dictionary<string, MeasuredJson>(StringComparer.Ordinal),
            Objective = MeasuredJson.From(Empty(figure), figure.Unit),
            Evaluations = 0,
            Failures = 0,
            Converged = false,
            History = [],
            Artifacts = [],
        };

        if (dryRun)
        {
            return planned;
        }

        var scales = ranges.ToDictionary(r => r.Key, r => 1.0 / Core.Units.Quantity.From(1.0, r.Value.Unit).SiValue, StringComparer.Ordinal);
        var figureUnit = Core.Units.Quantity.From(1.0, figure.Unit).SiValue;

        SearchRow Row(OptimizationTry t) => new(
            t.Parameters.ToDictionary(p => p.Key, p => p.Value * scales[p.Key], StringComparer.Ordinal), t.FigureOfMerit / figureUnit, t.Failure);

        var inputHashes = RunInputs.Capture(document, modelPath, project.Root, writeStudy is null ? absolute : null);
        var ledger = new WarningLedger();
        var sofar = new List<SearchRow>();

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
                Look = look,
                MaxParallelism = study.MaxParallelism,
                Target = study.Target * figureUnit,

                // Looked over already, a fresh start from the same place would only spend the tries again.
                Restarts = look > 0 ? 0 : new OptimizationSettings().Restarts,
            },
            Path.GetDirectoryName(modelPath),
            progress is null
                ? null
                : t =>
                {
                    sofar.Add(Row(t));
                    progress(new SearchProgress(sofar.Count, study.MaximumEvaluations, planned with { Tried = [.. sofar], Evaluations = sofar.Count }));
                },
            stopping);

        var best = new Dictionary<string, MeasuredJson>(StringComparer.Ordinal);

        foreach (var (name, measured) in result.Best.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            // Reported in the parameter's own unit. A length that came back
            // in meters when the model was written in millimeters is technically
            // correct and practically useless.
            best[name] = MeasuredJson.From(measured, ranges[name].Unit);
        }

        var outcome = planned with
        {
            Best = best,
            Objective = MeasuredJson.From(result.Objective, figure.Unit),
            Evaluations = result.Evaluations,
            Failures = result.Failures,
            Converged = result.Converged,
            History = result.History,
            Tried = [.. result.Tried.Select(Row)],
            Warnings = ledger.Collected,
        };

        if (writeStudy is not null)
        {
            writeStudy();
            inputHashes = WithStudy(inputHashes, project, absolute);
        }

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

    /// <summary>What each parameter is searched over, in the unit the study gives it or the one the model declares it in.</summary>
    private static Dictionary<string, SearchRange> Ranges(
        StudyDocument study, IReadOnlyList<DesignVariable> variables, ModelDocument document, string modelPath)
    {
        var surface = Surface(document, modelPath);
        var ranges = new Dictionary<string, SearchRange>(StringComparer.Ordinal);

        for (var k = 0; k < variables.Count; k++)
        {
            var (parameter, low, high) = variables[k].Bind(surface, $"/variables/{k}");
            var declared = study.Variables![k].Unit ?? document.Parameters?.GetValueOrDefault(parameter.Name)?.Unit;
            var unit = string.IsNullOrWhiteSpace(declared) ? "1" : declared;
            var scale = Core.Units.Quantity.From(1.0, unit).SiValue;

            ranges[parameter.Name] = new SearchRange(unit, low / scale, high / scale);
        }

        return ranges;
    }

    /// <summary>The settings a study may vary, from its model compiled as the study will compile it.</summary>
    /// <exception cref="EinzelException">The model does not validate.</exception>
    private static ParameterSurface Surface(ModelDocument document, string modelPath)
    {
        var validation = ModelValidator.Validate(document, null, Path.GetDirectoryName(modelPath));

        return validation is { IsValid: true, Model: { } model } ? model.Parameters : throw new EinzelException(validation.Errors);
    }

    /// <summary>The inputs with the study just written among them, which the manifest vouches for as it does for one read from its file.</summary>
    private static SortedDictionary<string, string> WithStudy(IReadOnlyDictionary<string, string> inputs, ProjectLayout project, string study) =>
        new(inputs.ToDictionary(), StringComparer.Ordinal)
        {
            [RunManifest.Portable(Path.GetRelativePath(project.Root, study))] = ContentHash.OfInputFile(study),
        };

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
