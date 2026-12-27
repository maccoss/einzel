using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Project;

namespace Einzel.Cli;

public static partial class Program
{
    private const string ExpectUsage =
        "usage: einzel expect <model.json> --figure <name> [--value <v> [--unit <unit>]] [--tolerance <fraction>] [--about <text>]\n"
        + "       einzel expect <model.json> --figure <name> --remove\n"
        + "  --value      what the figure should be; left out, what the model gives now\n"
        + "  --tolerance  how far off it may be, as a fraction of the value: 0.01 where nobody says\n"
        + "  --about      where the value comes from\n"
        + "each takes [--project <dir>], [--dry-run] and [--json]. einzel test runs what it writes.\n";

    private static readonly string[] WhatATestSays = ["value", "unit", "tolerance", "about"];

    private static int Expect(CommandLine options)
    {
        if (options.Positional.Count == 0 || options.Value("figure") is not { } figure)
        {
            return UsageRefusal(
                options, ExpectUsage, $"expect needs {(options.Positional.Count == 0 ? "a model" : "--figure")}",
                options.Positional.Count == 0 ? "/args" : FlagPath.Of("figure"));
        }

        if (string.IsNullOrWhiteSpace(figure))
        {
            Refuse(options, "figure", "--figure names the figure the test is of", "'einzel schema --study' lists them");
            return (int)ExitCode.ValidationFailure;
        }

        if (!TryNumberFlag(options, "value", "a number in the figure's unit", out var value)
            || !TryNumberFlag(options, "tolerance", "a fraction of the value", out var tolerance, "0.01 allows a hundredth either way"))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var remove = options.Has("remove");

        if (remove && WhatATestSays.FirstOrDefault(f => options.Value(f) is not null) is { } also)
        {
            return UsageRefusal(options, ExpectUsage, $"--remove takes the test away, so there is no --{also} to give", FlagPath.Of(also));
        }

        var model = Path.GetFullPath(options.Positional[0]);
        var layout = new ProjectLayout(options.PathValue(PathOption.Project) ?? InferProjectRoot(model));
        var dry = options.Has("dry-run");

        var outcome = remove
            ? ExpectCommand.Remove(model, figure, layout, dry)
            : ExpectCommand.Execute(model, figure, value, tolerance, layout, options.Value("unit"), options.Value("about"), dry);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(ExpectCommand.Says(outcome));

        if (outcome.Found is { } found)
        {
            Warn(found.Warnings);
        }

        Console.Out.WriteLine($"{(outcome.Written ? string.Empty : "would have ")}{(remove ? "removed" : outcome.Replaced ? "changed" : outcome.Written ? "wrote" : "written")} {outcome.TestPath}");

        return (int)ExitCode.Success;
    }
}
