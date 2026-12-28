using Einzel.Core.Model;
using System.Globalization;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Cli;

public static partial class Program
{
    private static int Sweep(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel sweep <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("       einzel sweep <model.json> --tolerance <name>=<most it is off by>... --figure <name>");
            Console.Error.WriteLine("              [--draws N] [--seed N] [--normal] [--ions N] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("  --tolerance  in the parameter's own declared unit; once for each that is not held exactly");
            Console.Error.WriteLine("  --normal     a tolerance is one standard deviation, not a limit");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TrySweepRequest(options, out var request))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(options.Positional[0]);
        var layout = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(given));
        var saying = Saying();

        void Progress(SweepProgress reached) =>
            saying(() => string.Create(CultureInfo.InvariantCulture, $"{reached.Done} of {reached.Of} instruments"));

        var outcome = Described(request is not null, () => request is null
            ? StudyCommand.Sweep(given, layout, options.Has("dry-run"), Progress)
            : StudyCommand.Sweep(given, request, layout, options.Has("dry-run"), Progress));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"would sweep {outcome.Draws} draws of {outcome.FigureOfMerit.Name} over {outcome.ModelPath}"));

            if (request is not null)
            {
                Console.Out.WriteLine($"would write {outcome.StudyPath}");
            }

            return (int)ExitCode.Success;
        }

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.FigureOfMerit.Name}  nominal {outcome.Nominal:G8} {outcome.FigureOfMerit.Unit}, "
            + $"{outcome.Succeeded} of {outcome.Draws} draws arrived"));

        if (outcome.Distribution is { } distribution)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"          {distribution.Value:G6} +/- "
                + $"{(distribution.Uncertainty.Upper - distribution.Uncertainty.Lower) / 2.0:G3} "
                + $"{distribution.Unit} ({distribution.Uncertainty.ConfidenceLevel:P0} CI)"));

            // GRD-2: warnings travel to every surface, including this one.
            foreach (var warning in distribution.Warnings)
            {
                var stream = warning.Suppressible ? Console.Out : Console.Error;
                stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
            }
        }

        // What the draws themselves earned, which is a different set: the
        // distribution's warnings are about the distribution, and these are about
        // the flights it was computed from.
        Warn(outcome.Warnings);

        if (outcome.Sensitivity.Count > 0)
        {
            // Section 13 calls this the actual deliverable: not whether the
            // tolerance suffices, but which parameter binds first.
            Console.Out.WriteLine();
            Console.Out.WriteLine(
                $"which parameter binds first (figure in {outcome.FigureOfMerit.Unit}, "
                + "swing is the larger departure from nominal):");

            foreach (var channel in outcome.Sensitivity)
            {
                // The two ends as well as the swing, because a swing alone does not
                // say which direction hurts, and a channel whose low end is missing
                // is one where the ion stopped arriving - which is the finding, not
                // a gap in the table.
                var band = channel is { Low: { } low, High: { } high }
                    ? string.Create(invariant, $"{low:G8} .. {high:G8}")
                    : "one end did not arrive";

                Console.Out.WriteLine(string.Create(
                    invariant,
                    $"  {channel.Parameter,-24} swing {channel.Swing:G4}   [{band}]"));
            }
        }

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return (int)ExitCode.Success;
    }

    private static int Scan(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel scan <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("       einzel scan <model.json> --parameter <name> --from <x> --to <y> --figure <name>");
            Console.Error.WriteLine("              [--also <name>=<from>:<to>] [--points N] [--log] [--ions N] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("  --from, --to  in the parameter's own declared unit, as 'einzel outline' lists it");
            Console.Error.WriteLine("  --also        a second parameter: the figure at every pair of the two, --points of each, as a map");
            Console.Error.WriteLine("  --log         points spaced by ratio, those of --parameter; a second is spaced evenly");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryScanRequest(options, out var request))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(options.Positional[0]);
        var layout = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(given));
        var saying = Saying();

        void Progress(ScanProgress reached) =>
            saying(() => string.Create(CultureInfo.InvariantCulture, $"{reached.Done} of {reached.Points} points"));

        var outcome = Described(request is not null, () => request is null
            ? StudyCommand.Scan(given, layout, options.Has("dry-run"), Progress)
            : StudyCommand.Scan(given, request, layout, options.Has("dry-run"), Progress));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"would scan {outcome.Parameter}{(outcome.Against is { } and ? " and " + and.Parameter : string.Empty)} over {outcome.FigureOfMerit.Name} in "
                + $"{outcome.ModelPath}"));

            if (request is not null)
            {
                Console.Out.WriteLine($"would write {outcome.StudyPath}");
            }

            return (int)ExitCode.Success;
        }

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.Parameter} / {outcome.Unit}      {(outcome.Against is { } second ? $"{second.Parameter} / {second.Unit}      " : string.Empty)}{outcome.FigureOfMerit.Name} / "
            + $"{outcome.FigureOfMerit.Unit}"));

        foreach (var point in outcome.Points)
        {
            // A point with no figure prints its reason rather than a blank. On a
            // stability scan that reason is the result - the ion was lost, and where.
            var figure = point.FigureOfMerit is { } value
                ? string.Create(invariant, $"{value,18:G8}")
                : $"{"-",18}  {Short(point.Failure)}";

            var other = point.Against is { } at ? string.Create(invariant, $"{at,14:G8}  ") : string.Empty;

            Console.Out.WriteLine(string.Create(invariant, $"{point.Value,14:G8}  {other}{figure}"));
        }

        Console.Out.WriteLine();

        if (outcome.Nominal is { } nominal)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"nominal {nominal:G8} {outcome.FigureOfMerit.Unit} at the model's own value{(outcome.Against is null ? string.Empty : "s")}"));
        }

        if (outcome.Steepest is { } steepest)
        {
            // Not a boundary: where the figure moves fastest on the grid actually
            // computed, and how coarse that grid is there. ACC-6 wants one part in
            // five hundred of the scan, so the fraction is what says whether this
            // scan resolved anything.
            var change = steepest.FigureVanishes
                ? "the figure stops existing"
                : string.Create(invariant, $"the figure moves {steepest.Change:G4}");

            Console.Out.WriteLine(string.Create(
                invariant,
                $"steepest between {steepest.Low:G8} and {steepest.High:G8} {outcome.Unit}: {change}"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"  that interval is 1 part in {1.0 / Math.Max(steepest.WidthFraction, 1e-12):F0} of the "
                + $"scan; ACC-6 asks for 1 in 500"));
        }

        Warn(outcome.Warnings);

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>
    /// The search a command line describes, or null where it names a study file instead.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="request">The search, or null.</param>
    /// <returns>False where what was given does not describe one, which has been said.</returns>
    private static bool TryOptimizeRequest(CommandLine options, out OptimizeRequest? request)
    {
        request = null;

        if (!TryNumberFlag(options, "from", "a number in the parameter's own unit", out var from)
            || !TryNumberFlag(options, "to", "a number in the parameter's own unit", out var to)
            || !TryNumberFlag(options, "target", "a number in the figure's own unit", out var target)
            || !TryAlso(options, out var also)
            || !TryWholeFlag(options, "look", OptimizeRequest.UsualLook, 3, StudyCommand.MostScanPoints, out var look, "a whole number of places")
            || !TryWholeFlag(options, "tries", Math.Max(OptimizeRequest.UsualTriesFor(1 + also.Count), look + 45), 7, 10 * StudyCommand.MostScanPoints, out var tries, "a whole number of tries")
            || !TryWholeFlag(options, "ions", 0, 1, 10_000_000, out var ions, "a whole number of ions"))
        {
            return false;
        }

        var parameter = options.Value("parameter");
        var figure = options.Value("figure");
        var sense = options.Value("sense");

        if (sense is not null and not ("minimize" or "maximize"))
        {
            return Refuse(options, "sense", $"--sense is minimize or maximize, not '{sense}'.");
        }

        (string Flag, bool Given, string Why)[] needed =
        [
            ("parameter", parameter is not null, "names what to vary"),
            ("from", from is not null, "says where the range starts"),
            ("to", to is not null, "says where it ends"),
            ("figure", figure is not null, "names the figure of merit to make best: one of "
                + string.Join(", ", FiguresOfMerit.All.Select(f => f.Name))),
        ];

        // None of it: the file is a study, which says all this for itself.
        if (!needed.Any(n => n.Given) && !options.Has("sense") && !options.Has("target")
            && !options.Has("look") && !options.Has("tries") && !options.Has("ions") && also.Count == 0)
        {
            return true;
        }

        foreach (var (flag, given, why) in needed)
        {
            if (!given)
            {
                return Refuse(options, flag, $"a search described on the command line needs --{flag}, which {why}.");
            }
        }

        request = new OptimizeRequest(
            parameter!, from!.Value, to!.Value, figure!, sense, target, look, tries, ions > 0 ? ions : null) { Also = also };

        return true;
    }

    /// <summary>
    /// The scan a command line describes, or null where it names a study file instead.
    /// </summary>
    /// <param name="options">The command line.</param>
    /// <param name="request">The scan, or null.</param>
    /// <returns>False where what was given does not describe one, which has been said.</returns>
    private static bool TryScanRequest(CommandLine options, out ScanRequest? request)
    {
        request = null;

        if (!TryNumberFlag(options, "from", "a number in the parameter's own unit", out var from)
            || !TryNumberFlag(options, "to", "a number in the parameter's own unit", out var to)
            || !TryAlso(options, out var also)
            || !TryWholeFlag(options, "points", 11, 2, StudyCommand.MostScanPoints, out var points, "a whole number of points")
            || !TryWholeFlag(options, "ions", 0, 1, 10_000_000, out var ions, "a whole number of ions"))
        {
            return false;
        }

        var parameter = options.Value("parameter");
        var figure = options.Value("figure");

        (string Flag, bool Given, string Why)[] needed =
        [
            ("parameter", parameter is not null, "names what to vary"),
            ("from", from is not null, "says where to start"),
            ("to", to is not null, "says where to end"),
            ("figure", figure is not null, "names the figure of merit to read: one of "
                + string.Join(", ", FiguresOfMerit.All.Select(f => f.Name))),
        ];

        // None of it: the file is a study, which says all this for itself.
        if (!needed.Any(n => n.Given) && !options.Has("points") && !options.Has("ions") && !options.Has("log") && also.Count == 0)
        {
            return true;
        }

        foreach (var (flag, given, why) in needed)
        {
            if (!given)
            {
                return Refuse(options, flag, $"a scan described on the command line needs --{flag}, which {why}.");
            }
        }

        if (also.Count > 1)
        {
            return Refuse(options, "also", $"a scan varies two parameters at most, and --also was given {also.Count} times; 'einzel optimize' searches over more.");
        }

        request = new ScanRequest(
            parameter!, from!.Value, to!.Value, figure!, points, options.Has("log"), ions > 0 ? ions : null) { Also = also.Count > 0 ? also[0] : null };

        return true;
    }

    private static int Boundary(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel boundary <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("       einzel boundary <model.json> --parameter <name> --from <x> --to <y> --figure <name> --threshold <value>");
            Console.Error.WriteLine("              [--inside above|below] [--ions N] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("  --from, --to  in the parameter's own declared unit; the figure crosses the value between them");
            Console.Error.WriteLine("  --threshold   the value it crosses, in the figure's own unit");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryBoundaryRequest(options, out var request))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(options.Positional[0]);
        var layout = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(given));
        var saying = Saying();

        void Progress(BoundaryProgress reached) =>
            saying(() => string.Create(CultureInfo.InvariantCulture, $"{reached.Done} tried, of {reached.AtMost} at most"));

        var outcome = Described(request is not null, () => request is null
            ? StudyCommand.Boundary(given, layout, options.Has("dry-run"), Progress)
            : StudyCommand.Boundary(given, request, layout, options.Has("dry-run"), Progress));

        if (options.Has("json"))
        {
            // A dry run looked for nothing, so it has not failed to find it.
            return Emit(outcome, outcome.Converged || options.Has("dry-run") ? ExitCode.Success : ExitCode.ConvergenceFailure);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"would bisect for {outcome.Parameter} where {outcome.FigureOfMerit.Name} crosses "
                + $"{outcome.Threshold:G6} in {outcome.ModelPath}"));

            if (request is not null)
            {
                Console.Out.WriteLine($"would write {outcome.StudyPath}");
            }

            return (int)ExitCode.Success;
        }

        if (outcome.Boundary is { } boundary)
        {
            // The bracket, not a value with an error bar. A bisection proves
            // containment; the midpoint is a convention laid over it, and printing
            // the midpoint alone would quote the boundary more precisely than it was
            // measured.
            Console.Out.WriteLine(string.Create(
                invariant,
                $"{outcome.Parameter,-14} {boundary.Value:G8} {outcome.Unit}, "
                + $"bracketed [{boundary.Uncertainty.Lower:G8}, {boundary.Uncertainty.Upper:G8}]"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{"where",-14} {outcome.FigureOfMerit.Name} crosses {outcome.Threshold:G6} "
                + $"{outcome.FigureOfMerit.Unit} (inside is {outcome.Inside})"));

            Console.Out.WriteLine(string.Create(
                invariant,
                $"{"resolved",-14} 1 part in {1.0 / Math.Max(outcome.ResolvedFraction, 1e-12):F0} of "
                + $"the range in {outcome.Evaluations} evaluations; ACC-6 asks for 1 in 500, and a "
                + $"grid would cost 501"));

            // Whether or not the check found anything. A reader who sees the line
            // knows the single-crossing assumption was tested; one who sees nothing
            // cannot tell that from its never having been tested (REG-2).
            Console.Out.WriteLine(outcome.SecondCrossingSi is { } flip
                ? string.Create(
                    invariant,
                    $"{"but",-14} the figure crosses back at {flip:G8} SI, so this is one edge of "
                    + $"several rather than the edge of the region ({outcome.Probes} probe(s))")
                : string.Create(
                    invariant,
                    $"{"confirmed",-14} {outcome.Probes} probe(s) outside the bracket found no second "
                    + $"crossing"));
        }

        Warn(outcome.Warnings);

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return outcome.Converged ? (int)ExitCode.Success : (int)ExitCode.ConvergenceFailure;
    }

    /// <summary>The first line of a failure, for a table cell.</summary>
    private static string Short(string? failure)
    {
        if (string.IsNullOrWhiteSpace(failure))
        {
            return "no figure";
        }

        var line = failure.ReplaceLineEndings(" ").Trim();

        return line.Length <= 72 ? line : line[..69] + "...";
    }

    private static int Optimize(CommandLine options)
    {
        if (options.Positional.Count == 0)
        {
            Console.Error.WriteLine("usage: einzel optimize <study.json> [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("       einzel optimize <model.json> --parameter <name> --from <x> --to <y> --figure <name>");
            Console.Error.WriteLine("              [--also <name>=<from>:<to>]... [--sense minimize|maximize | --target <value>] [--look N] [--tries N] [--ions N]");
            Console.Error.WriteLine("              [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("  --from, --to  in the parameter's own declared unit, as 'einzel outline' lists it");
            Console.Error.WriteLine("  --also        another parameter to vary together with the first, over its own range");
            Console.Error.WriteLine("  --target      a value to come near to, in the figure's own unit");
            Console.Error.WriteLine("run 'einzel schema --study' for the shape of a study file");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryOptimizeRequest(options, out var request))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(options.Positional[0]);
        var layout = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(given));
        var saying = Saying();

        void Progress(SearchProgress reached) =>
            saying(() => string.Create(CultureInfo.InvariantCulture, $"{reached.Done} tried, of {reached.AtMost} at most"));

        var outcome = Described(request is not null, () => request is null
            ? StudyCommand.Optimize(given, layout, options.Has("dry-run"), Progress)
            : StudyCommand.Optimize(given, request, layout, options.Has("dry-run"), Progress));

        if (options.Has("json"))
        {
            // A dry run looked for nothing, so it has not failed to find it.
            return Emit(outcome, outcome.Converged || options.Has("dry-run") ? ExitCode.Success : ExitCode.ConvergenceFailure);
        }

        var invariant = CultureInfo.InvariantCulture;

        if (outcome.Artifacts.Count == 0)
        {
            Console.Out.WriteLine(
                $"would {(outcome.Target is { } aim ? string.Create(CultureInfo.InvariantCulture, $"come near {aim:G8} {outcome.FigureOfMerit.Unit} of") : outcome.Sense.ToLowerInvariant())} {outcome.FigureOfMerit.Name} "
                + $"by {outcome.Algorithm} over {outcome.ModelPath}");

            if (request is not null)
            {
                Console.Out.WriteLine($"would write {outcome.StudyPath}");
            }

            return (int)ExitCode.Success;
        }

        foreach (var (name, measured) in outcome.Best)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"{name,-24} {measured.Value:G8} +/- "
                + $"{(measured.Uncertainty.Upper - measured.Uncertainty.Lower) / 2.0:G3} {measured.Unit}"));
        }

        var aimed = outcome.Target is { } asked
            ? string.Create(invariant, $"asked for {asked:G6}")
            : outcome.Sense.ToLowerInvariant() + "d";

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.FigureOfMerit.Name,-24} {outcome.Objective.Value:G6} {outcome.Objective.Unit} "
            + $"({aimed})"));

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.Algorithm}: {outcome.Evaluations} evaluations, {outcome.Failures} failed, "
            + $"converged {outcome.Converged}"));

        foreach (var warning in outcome.Objective.Warnings)
        {
            var stream = warning.Suppressible ? Console.Out : Console.Error;
            stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        // What the evaluations earned on the way. An optimizer walks towards
        // whatever scores best, so a corner of the box where the solve stops
        // converging is somewhere it will actively go - and it used to arrive there
        // silently.
        Warn(outcome.Warnings);

        Console.Out.WriteLine();

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine($"wrote {artifact}");
        }

        return (int)(outcome.Converged ? ExitCode.Success : ExitCode.ConvergenceFailure);
    }

    /// <summary>A population limit, rendered so a limit below ten ions keeps a figure.</summary>
    /// <remarks>
    /// The same rendering the warning uses, so the summary line and the warning
    /// beneath it do not quote the same quantity as 5 and as 4.7.
    /// </remarks>
    private static string Capacity(double limit) => limit switch
    {
        < 1.0 => limit.ToString("F2", CultureInfo.InvariantCulture),
        < 10.0 => limit.ToString("F1", CultureInfo.InvariantCulture),
        _ => limit.ToString("N0", CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// Prints warnings, advisories on stdout and everything else on stderr.
    /// </summary>
    /// <remarks>
    /// CLI-2 puts results on stdout and diagnostics on stderr, and GRD-3 makes only
    /// an advisory suppressible - so the split by severity is the same split by
    /// stream, and a caller redirecting stdout still sees what qualified the number.
    /// </remarks>
    private static void Warn(IReadOnlyList<ValidityWarning> warnings)
    {
        foreach (var warning in warnings)
        {
            var stream = warning.IsSuppressible ? Console.Out : Console.Error;
            stream.WriteLine($"  [{warning.Severity}] {warning.Code}: {warning.Message}");
        }
    }
}
