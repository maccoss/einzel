using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Project;

namespace Einzel.Cli;

/// <summary>The studies a command line describes with no study file: where an edge is, and what tolerances do.</summary>
public static partial class Program
{
    /// <summary>Says how far a long study has got every half minute and no oftener, on stderr, as a run's progress is.</summary>
    private static Action<Func<string>> Saying()
    {
        var said = System.Diagnostics.Stopwatch.StartNew();

        return line =>
        {
            if (said.Elapsed.TotalSeconds >= 30.0)
            {
                said.Restart();
                Console.Error.WriteLine(line());
            }
        };
    }

    /// <summary>Runs a study, putting what is wrong with a described one at the flag it was given with.</summary>
    private static T Described<T>(bool described, Func<T> run)
    {
        try
        {
            return run();
        }
        catch (EinzelException refused) when (described && FlagOf(refused.Error.Path) is { } flag)
        {
            throw new EinzelException(refused.Error with { Path = FlagPath.Of(flag) });
        }
    }

    /// <summary>Runs the study a command line names, or the one it describes, saying now and then how far it has got.</summary>
    /// <typeparam name="TRequest">What describes one.</typeparam>
    /// <typeparam name="TProgress">What it reports as it goes.</typeparam>
    /// <typeparam name="T">What it comes to.</typeparam>
    /// <param name="options">The command line, whose first argument is the study, or the model of a described one.</param>
    /// <param name="request">The study described, or null where the first argument is a study file.</param>
    /// <param name="far">How far it has got, in words.</param>
    /// <param name="named">Runs a study file.</param>
    /// <param name="asked">Runs a described study.</param>
    /// <returns>The outcome.</returns>
    private static T Studied<TRequest, TProgress, T>(
        CommandLine options,
        TRequest? request,
        Func<TProgress, string> far,
        Func<string, ProjectLayout, bool, Action<TProgress>, T> named,
        Func<string, TRequest, ProjectLayout, bool, Action<TProgress>, T> asked)
        where TRequest : class
    {
        var given = Path.GetFullPath(options.Positional[0]);
        var project = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(given));
        var dry = options.Has("dry-run");
        var saying = Saying();

        void Progress(TProgress reached) => saying(() => far(reached));

        return Described(request is not null, () => request is null
            ? named(given, project, dry, Progress)
            : asked(given, request, project, dry, Progress));
    }

    /// <summary>Ends a dry run, saying which study a described one would write.</summary>
    private static int WouldWrite(bool described, string studyPath)
    {
        if (described)
        {
            Console.Out.WriteLine($"would write {studyPath}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Says which files a study wrote.</summary>
    private static void Wrote(IReadOnlyList<string> artifacts)
    {
        Console.Out.WriteLine();

        foreach (var artifact in artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }
    }

    /// <summary>Whether everything a described study cannot do without was given, having said the first that was not.</summary>
    private static bool HasAll(CommandLine options, string study, (string Flag, bool Given, string Why)[] needed) =>
        needed.FirstOrDefault(n => !n.Given) is not { Flag: { } missing, Why: var why }
        || Refuse(options, missing, $"{study} described on the command line needs --{missing}, which {why}.");

    /// <summary>The flag a place in a described study was given with, or null where it was not given with one.</summary>
    /// <param name="path">Where in the study, which nobody wrote: what was typed is the flag.</param>
    private static string? FlagOf(string? path) => path switch
    {
        "/variables/0/parameter" or "/scan/parameter" or "/boundary/parameter" => "parameter",
        "/boundary/from" or "/scan/from" => "from",
        "/boundary/to" or "/scan/to" => "to",
        "/scan/points" => "points",
        "/boundary/inside" => "inside",
        "/figureOfMerit" => "figure",
        "/maximumEvaluations" => "tries",
        "/sense" or "/target" or "/look" or "/draws" => path[1..],
        _ when path?.StartsWith("/variables/", StringComparison.Ordinal) == true || path?.StartsWith("/scan/against/", StringComparison.Ordinal) == true => "also",
        _ when path?.StartsWith("/channels", StringComparison.Ordinal) == true => "tolerance",
        _ => null,
    };

    /// <summary>
    /// The search for an edge a command line describes, or null where it names a study file instead.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="request">The search, or null.</param>
    /// <returns>False where what was given does not describe one, which has been said.</returns>
    private static bool TryBoundaryRequest(CommandLine options, out BoundaryRequest? request)
    {
        request = null;

        if (!TryNumberFlag(options, "from", "a number in the parameter's own unit", out var from)
            || !TryNumberFlag(options, "to", "a number in the parameter's own unit", out var to)
            || !TryNumberFlag(options, "threshold", "a number in the figure's own unit", out var threshold)
            || !TryWholeFlag(options, "ions", 0, 1, 10_000_000, out var ions, "a whole number of ions"))
        {
            return false;
        }

        var parameter = options.Value("parameter");
        var figure = options.Value("figure");
        var inside = options.Value("inside");

        if (inside is not null and not ("above" or "below"))
        {
            return Refuse(options, "inside", $"--inside is above or below, not '{inside}'.");
        }

        (string Flag, bool Given, string Why)[] needed =
        [
            ("parameter", parameter is not null, "names what to vary"),
            ("from", from is not null, "says where the range starts"),
            ("to", to is not null, "says where it ends"),
            ("figure", figure is not null, "names the figure of merit that crosses a value: one of "
                + string.Join(", ", FiguresOfMerit.All.Select(f => f.Name))),
            ("threshold", threshold is not null, "is the value it crosses"),
        ];

        // None of it: the file is a study, which says all this for itself.
        if (!needed.Any(n => n.Given) && inside is null && !options.Has("ions"))
        {
            return true;
        }

        if (!HasAll(options, "a search for an edge", needed))
        {
            return false;
        }

        request = new BoundaryRequest(
            parameter!, from!.Value, to!.Value, figure!, threshold!.Value, inside ?? "above", ions > 0 ? ions : null);

        return true;
    }

    /// <summary>The tolerance sweep a command line describes, or null where it names a study file instead.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="request">The sweep, or null.</param>
    /// <returns>False where what was given does not describe one, which has been said.</returns>
    private static bool TrySweepRequest(CommandLine options, out SweepRequest? request)
    {
        request = null;

        if (!TryWholeFlag(options, "draws", SweepRequest.UsualDraws, 2, StudyCommand.MostScanPoints, out var draws, "a whole number of instruments")
            || !TryWholeFlag(options, "seed", 1, 0, int.MaxValue, out var seed, "a whole number")
            || !TryWholeFlag(options, "ions", 0, 1, 10_000_000, out var ions, "a whole number of ions"))
        {
            return false;
        }

        var figure = options.Value("figure");
        var given = options.Values("tolerance");

        if (given.Count == 0 && figure is null && !options.Has("draws") && !options.Has("seed") && !options.Has("ions") && !options.Has("normal")
            && !options.Has("start-from-solved"))
        {
            return true;
        }

        var tolerances = new List<ParameterTolerance>();

        foreach (var one in given)
        {
            if (Assigned(one) is not ({ } name, { } text) || !CommandNumber.Parses(text, out var half))
            {
                return Refuse(
                    options, "tolerance", $"--tolerance takes <parameter>=<most it is off by>, in the parameter's own unit, for example --tolerance turningDepth=0.1, and '{one}' is not that");
            }

            tolerances.Add(new ParameterTolerance(name, half));
        }

        if (tolerances.Count == 0)
        {
            return Refuse(options, "tolerance", "a sweep described on the command line needs --tolerance, once for each parameter that is not held exactly.");
        }

        if (figure is null)
        {
            return Refuse(
                options, "figure", "a sweep described on the command line needs --figure, which names the figure of merit to read: one of "
                    + string.Join(", ", FiguresOfMerit.All.Select(f => f.Name)) + ".");
        }

        request = new SweepRequest(tolerances, figure, draws, seed, options.Has("normal"), ions > 0 ? ions : null, options.Has("start-from-solved"));

        return true;
    }

    /// <summary>What a search varies besides its first parameter: each <c>--also name=from:to</c>.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="also">The parameters, with their ranges.</param>
    /// <returns>False where one is not that, which has been said.</returns>
    private static bool TryAlso(CommandLine options, out IReadOnlyList<SearchedParameter> also)
    {
        var found = new List<SearchedParameter>();
        also = found;

        foreach (var one in options.Values("also"))
        {
            if (Assigned(one) is not ({ } name, { } range)
                || range.Split(':') is not [var low, var high]
                || !CommandNumber.Parses(low, out var from)
                || !CommandNumber.Parses(high, out var to)
                || !double.IsFinite(from) || !double.IsFinite(to))
            {
                return Refuse(
                    options, "also", $"--also takes <parameter>=<from>:<to>, in the parameter's own unit, for example --also bore=2:4, and '{one}' is not that");
            }

            found.Add(new SearchedParameter(name, from, to));
        }

        return true;
    }

    private static (string? Name, string? Value) Assigned(string? assignment) =>
        assignment?.IndexOf('=', StringComparison.Ordinal) is { } at and > 0 && at < assignment.Length - 1
            ? (assignment[..at], assignment[(at + 1)..])
            : (null, null);
}
