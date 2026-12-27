using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string ParameterUsage =
        "usage: einzel parameter add <model.json> --name <name> --unit <unit> --value <v> | --formula <formula> [--about <text>]\n"
        + "       einzel parameter tie <model.json> --name <name> --formula <formula>\n"
        + "       einzel parameter free <model.json> --name <name> [--value <v>]\n"
        + "       einzel parameter remove <model.json> --name <name>\n"
        + "a formula is over the model's other parameters, for example \"boreRadius * 2\". Its number is einzel outline --set.\n"
        + "each takes [--dry-run] and [--json]\n";

    private static int Parameter(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "add":
                return ParameterAdd(options);
            case "tie":
                return ParameterTie(options);
            case "free":
                return ParameterFree(options);
            case "remove":
                return ParameterRemove(options);
            default:
                return UsageRefusal(options, ParameterUsage, "parameter needs an action and a model");
        }
    }

    private static int ParameterAdd(CommandLine options)
    {
        if (!WhichParameter(options, "add", out var model, out var name) || !TryParameterValue(options, out var value))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return options.Value("unit") is { } unit
            ? FinishParameter(options, ParameterCommand.Add(model, name, unit, value, options.Value("formula"), options.Value("about")))
            : UsageRefusal(options, ParameterUsage, "parameter add needs --unit, which is 1 for a plain number", FlagPath.Of("unit"));
    }

    private static int ParameterTie(CommandLine options)
    {
        if (!WhichParameter(options, "tie", out var model, out var name))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return options.Value("formula") is { } formula
            ? FinishParameter(options, ParameterCommand.Tie(model, name, formula))
            : UsageRefusal(options, ParameterUsage, "parameter tie needs --formula", FlagPath.Of("formula"));
    }

    private static int ParameterFree(CommandLine options) =>
        WhichParameter(options, "free", out var model, out var name) && TryParameterValue(options, out var value)
            ? FinishParameter(options, ParameterCommand.Free(model, name, value))
            : (int)ExitCode.ValidationFailure;

    private static int ParameterRemove(CommandLine options) =>
        WhichParameter(options, "remove", out var model, out var name)
            ? FinishParameter(options, ParameterCommand.Remove(model, name))
            : (int)ExitCode.ValidationFailure;

    private static bool TryParameterValue(CommandLine options, out double? value) =>
        TryNumberFlag(options, "value", "a number in the parameter's own unit", out value);

    private static bool WhichParameter(CommandLine options, string action, out string model, out string name)
    {
        model = options.Positional.Count > 1 ? options.Positional[1] : string.Empty;
        name = options.Value("name") ?? string.Empty;

        if (model.Length > 0 && name.Length > 0)
        {
            return true;
        }

        UsageRefusal(
            options, ParameterUsage, $"parameter {action} needs {(model.Length == 0 ? "a model" : "--name")}", model.Length == 0 ? "/args" : FlagPath.Of("name"));
        return false;
    }

    private static int FinishParameter(CommandLine options, (string Text, ParameterEditOutcome Outcome) edit)
    {
        var outcome = edit.Outcome;

        return Written(options, edit.Text, outcome, outcome.ModelPath, outcome.Applied, outcome.Changed, [], outcome.Errors);
    }
}
