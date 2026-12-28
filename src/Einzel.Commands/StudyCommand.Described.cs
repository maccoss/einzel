using System.Globalization;

using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Io;
using Einzel.Project;
using Einzel.Sweeps;

namespace Einzel.Commands;

/// <summary>A search for the edge a figure crosses a value at, described and not yet in a study file.</summary>
/// <param name="Parameter">What to vary.</param>
/// <param name="From">One end of the range, in the parameter's own unit.</param>
/// <param name="To">The other. The figure has to be on one side of the value at one end and on the other at the other.</param>
/// <param name="FigureOfMerit">What crosses the value.</param>
/// <param name="Threshold">The value it crosses, in the figure's own unit.</param>
/// <param name="Inside">
/// <c>above</c> or <c>below</c>: which side is inside. Where the figure does not exist, as a flight time does not for an
/// ion that is lost, is outside always, so this says which side a lost ion is on.
/// </param>
/// <param name="Ions">How many ions a figure of a cloud flies, or null for the usual number.</param>
public sealed record BoundaryRequest(
    string Parameter, double From, double To, string FigureOfMerit, double Threshold, string Inside = "above", int? Ions = null);

/// <summary>How far one parameter may be from the value the model gives it.</summary>
/// <param name="Parameter">The parameter.</param>
/// <param name="HalfWidth">The most it is off by, either way, in its own unit.</param>
public sealed record ParameterTolerance(string Parameter, double HalfWidth);

/// <summary>What tolerances do to a figure, described and not yet in a study file.</summary>
/// <param name="Tolerances">Each parameter that is not held exactly, with how far off it may be.</param>
/// <param name="FigureOfMerit">What to read.</param>
/// <param name="Draws">How many instruments to build, each with every parameter somewhere in its tolerance.</param>
/// <param name="Seed">What the draws are made from: the same seed is the same instruments.</param>
/// <param name="Normal">Whether a tolerance is one standard deviation and not a limit.</param>
/// <param name="Ions">How many ions a figure of a cloud flies, or null for the usual number.</param>
/// <param name="StartFromSolved">Whether each field's solve starts from the fields already solved and not from nothing.</param>
public sealed record SweepRequest(
    IReadOnlyList<ParameterTolerance> Tolerances,
    string FigureOfMerit,
    int Draws = SweepRequest.UsualDraws,
    int Seed = 1,
    bool Normal = false,
    int? Ions = null,
    bool StartFromSolved = false)
{
    /// <summary>How many instruments are built unless another number is asked for.</summary>
    public const int UsualDraws = 200;
}

/// <summary>One parameter a search varies along with the first.</summary>
/// <param name="Parameter">What to vary.</param>
/// <param name="From">The least value to try, in the parameter's own unit.</param>
/// <param name="To">The greatest.</param>
public sealed record SearchedParameter(string Parameter, double From, double To);

/// <summary>How far a search for an edge has got.</summary>
/// <param name="Done">How many places have been tried.</param>
/// <param name="AtMost">How many may be.</param>
/// <param name="SoFar">Every place tried so far.</param>
public sealed record BoundaryProgress(int Done, int AtMost, BoundaryOutcome SoFar);

/// <summary>How far a tolerance sweep has got.</summary>
/// <param name="Done">How many instruments have been flown, those of the attribution among them.</param>
/// <param name="Of">How many there are.</param>
/// <param name="SoFar">What there is so far.</param>
public sealed record SweepProgress(int Done, int Of, SweepOutcome SoFar);

public static partial class StudyCommand
{
    private const string BoundaryDescribedHere = "Written by einzel boundary from a range given on the command line or in the window.";

    private const string SweepDescribedHere = "Written by einzel sweep from tolerances given on the command line or in the window.";

    /// <summary>Describes a search for the edge of a region, and runs it.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="request">What to vary, over what, and what crosses which value.</param>
    /// <param name="project">Where the study and its results belong.</param>
    /// <param name="dryRun">Report what would be done, write nothing and compute nothing (CLI-4).</param>
    /// <param name="progress">Told each time a place has been tried, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between places.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">
    /// The model does not validate, the request does not fit it, both ends of the range are on the same side, or a
    /// study that is not this search already has the name.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    /// <remarks>Written down as a study and run as one, by the rules of a described scan.</remarks>
    public static BoundaryOutcome Boundary(
        string modelPath,
        BoundaryRequest request,
        ProjectLayout project,
        bool dryRun = false,
        Action<BoundaryProgress>? progress = null,
        CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(project);

        var (model, figure, parameter) = Described(modelPath, request.Parameter, request.FigureOfMerit, "/boundary/parameter");

        var study = new StudyDocument
        {
            Name = $"where {figure.Name} crosses a value along {parameter.Name}",
            Description = BoundaryDescribedHere,
            FigureOfMerit = figure.Name,
            Ions = request.Ions ?? FiguresOfMerit.DefaultIons,
            Boundary = new BoundaryDocument
            {
                Parameter = parameter.Name,
                From = request.From,
                To = request.To,
                Unit = UnitOf(parameter),
                Threshold = request.Threshold,
                Inside = request.Inside,
            },
        };

        StudyBinding.Boundary(study).Axis.Bind(Bounds(model, parameter.Name), "/boundary");

        var path = Path.Combine(project.Studies, FileName(model, parameter.Name, figure.Name, "edge-"));

        return Stored(
            study with { Model = Path.GetRelativePath(project.Studies, model).Replace('\\', '/') },
            path,
            model,
            (one, store) => Boundary(one, model, path, project, dryRun, progress, store, stopping));
    }

    /// <summary>Describes what tolerances do to a figure, and works it out.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="request">What is not held exactly, how far off it may be, and what to read.</param>
    /// <param name="project">Where the study and its results belong.</param>
    /// <param name="dryRun">Report what would be done, write nothing and compute nothing (CLI-4).</param>
    /// <param name="progress">Told each time an instrument has been flown, on whichever thread did it, or null.</param>
    /// <param name="stopping">Watched for a request to give up, between instruments.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">
    /// The model does not validate, the request does not fit it, or a study that is not this sweep already has the name.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was canceled.</exception>
    /// <remarks>
    /// Written down as a study and run as one, by the rules of a described scan, with one file for each model and
    /// figure: which parameters have tolerances is what somebody changes and asks again.
    /// </remarks>
    public static SweepOutcome Sweep(
        string modelPath,
        SweepRequest request,
        ProjectLayout project,
        bool dryRun = false,
        Action<SweepProgress>? progress = null,
        CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(project);

        if (request.Tolerances is not { Count: > 0 })
        {
            throw Unfit("/channels", "a sweep needs at least one parameter that is not held exactly", "give one of them a tolerance");
        }

        if (request.Draws is < 2 or > MostScanPoints)
        {
            throw Unfit(
                "/draws",
                string.Create(CultureInfo.InvariantCulture, $"a spread needs 2 instruments or more and {MostScanPoints} at most, not {request.Draws}"),
                string.Create(CultureInfo.InvariantCulture, $"{SweepRequest.UsualDraws} are usual"));
        }

        var channels = new List<ChannelDocument>();
        (string Model, FigureOfMeritInfo Figure)? found = null;

        for (var k = 0; k < request.Tolerances.Count; k++)
        {
            var (name, half) = request.Tolerances[k];
            var (model, figure, parameter) = Described(modelPath, name, request.FigureOfMerit, $"/channels/{k}/parameter");

            if (!(half > 0.0) || !double.IsFinite(half))
            {
                throw Unfit(
                    $"/channels/{k}/halfWidth",
                    string.Create(CultureInfo.InvariantCulture, $"a tolerance is more than nothing, and that of '{name}' is {half:R}"),
                    "leave out a parameter that is held exactly");
            }

            if (channels.Any(c => c.Parameter == parameter.Name))
            {
                throw Unfit($"/channels/{k}/parameter", $"'{parameter.Name}' is given two tolerances", "give it one");
            }

            channels.Add(new ChannelDocument
            {
                Parameter = parameter.Name, HalfWidth = half, Unit = UnitOf(parameter), Distribution = request.Normal ? "normal" : "uniform",
            });

            found = (model, figure);
        }

        var known = found!.Value;

        var study = new StudyDocument
        {
            Name = $"what tolerances do to {known.Figure.Name}",
            Description = SweepDescribedHere,
            FigureOfMerit = known.Figure.Name,
            Ions = request.Ions ?? FiguresOfMerit.DefaultIons,
            Channels = channels,
            Draws = request.Draws,
            Seed = request.Seed,
            StartFromSolved = request.StartFromSolved,
            Model = Path.GetRelativePath(project.Studies, known.Model).Replace('\\', '/'),
            MaxParallelism = AtOnce(known.Model, request.Draws, request.StartFromSolved ? channels.Count : null),
        };

        var bound = StudyBinding.Channels(study);
        var surface = Bounds(known.Model, bound.Select(b => b.Parameter));

        for (var k = 0; k < bound.Count; k++)
        {
            bound[k].Bind(surface, $"/channels/{k}");
        }

        var path = Path.Combine(project.Studies, FileName(known.Model, "tolerances", known.Figure.Name));

        return Stored(study, path, known.Model, (one, store) => Sweep(one, known.Model, path, project, dryRun, progress, store, stopping));
    }

    private static string UnitOf(ParameterOutline parameter) => string.IsNullOrWhiteSpace(parameter.Unit) ? "1" : parameter.Unit;

    private static EinzelException Unfit(string path, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = path,
        Constraint = constraint,
        Suggestion = suggestion,
    });

    /// <summary>Runs a described study, handing it what writes the study down once it has finished.</summary>
    /// <remarks>
    /// Asked whether somebody's own study has the name before, so that a dry run gives the verdict the run would, and
    /// again at the end: a long study is time enough for somebody to have made the file theirs.
    /// </remarks>
    private static T Stored<T>(StudyDocument study, string path, string model, Func<StudyDocument, Action, T> run)
    {
        RefuseAnothersStudy(path, study);
        ArtifactFiles.CheckAll([(null, path)], model);

        return run(study, () =>
        {
            RefuseAnothersStudy(path, study);
            ArtifactFiles.Write(null, path, ArtifactFiles.Utf8(Written(study)), model);
        });
    }

    // What a study asks: one of the four a file may.
    private static string KindOf(StudyDocument study) =>
        study.Scan is not null ? "scan" : study.Boundary is not null ? "boundary" : study.Variables is not null ? "optimize" : "sweep";
}
