using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string IonUsage =
        "usage: einzel ion add <model.json> --mz <Da> [--charge <n>] [--name <name>]\n"
        + "       einzel ion rename <model.json> --ion <ion> --name <name>\n"
        + "       einzel ion remove <model.json> --ion <ion>\n"
        + "<ion> is a name, or a number from 1. einzel outline lists each ion's settings.\n"
        + "each takes [--dry-run] and [--json]\n";

    private static int Ion(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "add":
                return IonAdd(options);
            case "rename":
                return IonRename(options);
            case "remove":
                return IonRemove(options);
            default:
                return UsageRefusal(options, IonUsage, "ion needs an action and a model");
        }
    }

    private static int IonAdd(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, IonUsage, "ion add needs a model");
        }

        if (!TryNumberFlag(options, "mz", "a mass in daltons per charge", out var mz)
            || !TryNumberFlag(options, "charge", "a number of charges, less than zero for a negative ion", out var charge))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (mz is not { } mass)
        {
            return UsageRefusal(options, IonUsage, "ion add needs --mz", FlagPath.Of("mz"));
        }

        if (charge is { } given && (given != Math.Round(given) || Math.Abs(given) > 100_000.0))
        {
            Refuse(options, "charge", $"--charge takes a whole number of charges, and '{options.Value("charge")}' is not one");
            return (int)ExitCode.ValidationFailure;
        }

        return FinishIon(options, IonCommand.Add(options.Positional[1], mass, (int?)charge, options.Value("name")));
    }

    private static int IonRename(CommandLine options)
    {
        if (!WhichIon(options, "rename", out var model, out var ion))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return options.Value("name") is { } name
            ? FinishIon(options, IonCommand.Rename(model, ion, name))
            : UsageRefusal(options, IonUsage, "ion rename needs --name", FlagPath.Of("name"));
    }

    private static int IonRemove(CommandLine options) =>
        WhichIon(options, "remove", out var model, out var ion)
            ? FinishIon(options, IonCommand.Remove(model, ion))
            : (int)ExitCode.ValidationFailure;

    private static bool WhichIon(CommandLine options, string action, out string model, out string ion)
    {
        model = options.Positional.Count > 1 ? options.Positional[1] : string.Empty;
        ion = options.Value("ion") ?? string.Empty;

        if (model.Length > 0 && ion.Length > 0)
        {
            return true;
        }

        UsageRefusal(
            options, IonUsage, $"ion {action} needs {(model.Length == 0 ? "a model" : "--ion")}", model.Length == 0 ? "/args" : FlagPath.Of("ion"));
        return false;
    }

    private static int FinishIon(CommandLine options, (string Text, IonEditOutcome Outcome) edit)
    {
        var outcome = edit.Outcome;

        return Written(options, edit.Text, outcome, outcome.ModelPath, outcome.Applied, outcome.Changed, [], outcome.Errors);
    }
}
