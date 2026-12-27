using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string PlaneUsage =
        "usage: einzel plane add <model.json> [--at-mm <x,y,z>] [--facing <x,y,z>] [--name <name>]\n"
        + "       einzel plane rename <model.json> --plane <plane> --name <name>\n"
        + "       einzel plane remove <model.json> --plane <plane>\n"
        + "a plane records each ion that crosses it, and the ion flies on. without --at-mm and --facing it is\n"
        + "half way from the source to the detector and parallel to it, or past the planes already on that way.\n"
        + "<plane> is a name, or a number from 1. einzel outline lists where each is.\n"
        + "each takes [--dry-run] and [--json]\n";

    private static int Plane(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "add":
                return PlaneAdd(options);
            case "rename":
                return PlaneRename(options);
            case "remove":
                return PlaneRemove(options);
            default:
                return UsageRefusal(options, PlaneUsage, "plane needs an action and a model");
        }
    }

    private static int PlaneAdd(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, PlaneUsage, "plane add needs a model");
        }

        double[]? at = null;
        double[]? facing = null;

        if (options.Value("at-mm") is { } place && !TryNumbers(place, 3, out at))
        {
            Refuse(options, "at-mm", $"--at-mm takes x,y,z in millimeters, and '{place}' is not that");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Value("facing") is { } text && !(TryNumbers(text, 3, out facing) && facing.Any(part => part != 0.0)))
        {
            Refuse(options, "facing", $"--facing takes how much of the way is along x, y and z, such as 1,0,0, and '{text}' is not that");
            return (int)ExitCode.ValidationFailure;
        }

        return FinishPlane(options, PlaneCommand.Add(options.Positional[1], at, facing, options.Value("name")));
    }

    private static int PlaneRename(CommandLine options)
    {
        if (!WhichPlane(options, "rename", out var model, out var plane))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return options.Value("name") is { } name
            ? FinishPlane(options, PlaneCommand.Rename(model, plane, name))
            : UsageRefusal(options, PlaneUsage, "plane rename needs --name", FlagPath.Of("name"));
    }

    private static int PlaneRemove(CommandLine options) =>
        WhichPlane(options, "remove", out var model, out var plane)
            ? FinishPlane(options, PlaneCommand.Remove(model, plane))
            : (int)ExitCode.ValidationFailure;

    private static bool WhichPlane(CommandLine options, string action, out string model, out string plane)
    {
        model = options.Positional.Count > 1 ? options.Positional[1] : string.Empty;
        plane = options.Value("plane") ?? string.Empty;

        if (model.Length > 0 && plane.Length > 0)
        {
            return true;
        }

        UsageRefusal(
            options, PlaneUsage, $"plane {action} needs {(model.Length == 0 ? "a model" : "--plane")}", model.Length == 0 ? "/args" : FlagPath.Of("plane"));
        return false;
    }

    private static int FinishPlane(CommandLine options, (string Text, PlaneEditOutcome Outcome) edit)
    {
        var outcome = edit.Outcome;

        return Written(options, edit.Text, outcome, outcome.ModelPath, outcome.Applied, outcome.Changed, [], outcome.Errors);
    }
}
