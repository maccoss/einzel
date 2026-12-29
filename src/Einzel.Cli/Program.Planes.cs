using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string PlaneUsage =
        "usage: einzel plane add <model.json> [--at-mm <x,y,z>] [--facing <x,y,z>] [--name <name>]\n"
        + "       einzel plane rename <model.json> --plane <plane> --name <name>\n"
        + "       einzel plane move <model.json> --plane <plane> --by-mm <x,y,z>\n"
        + "       einzel plane turn <model.json> --plane <plane> --facing <x,y,z>\n"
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
            case "move":
                return PlaneMove(options);
            case "turn":
                return PlaneTurn(options);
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

        return Finish(options, PlaneCommand.Add(options.Positional[1], at, facing, options.Value("name")));
    }

    private static int PlaneRename(CommandLine options)
    {
        if (!WhichPlane(options, "rename", out var model, out var plane))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return options.Value("name") is { } name
            ? Finish(options, PlaneCommand.Rename(model, plane, name))
            : UsageRefusal(options, PlaneUsage, "plane rename needs --name", FlagPath.Of("name"));
    }

    private static int PlaneMove(CommandLine options) =>
        WhichPlane(options, "move", out var model, out var plane) && TryBy(options, out var by, PlaneUsage)
            ? Finish(options, PlaceCommand.Move(model, PlaceKind.Plane, plane, by))
            : (int)ExitCode.ValidationFailure;

    private static int PlaneTurn(CommandLine options) =>
        WhichPlane(options, "turn", out var model, out var plane) && TryFacing(options, PlaneUsage, out var facing)
            ? Finish(options, PlaceCommand.Turn(model, PlaceKind.Plane, plane, facing))
            : (int)ExitCode.ValidationFailure;

    private static int PlaneRemove(CommandLine options) =>
        WhichPlane(options, "remove", out var model, out var plane)
            ? Finish(options, PlaneCommand.Remove(model, plane))
            : (int)ExitCode.ValidationFailure;

    private static bool WhichPlane(CommandLine options, string action, out string model, out string plane) =>
        TryPartFlag(options, "plane", PlaneUsage, $"plane {action}", out model, out plane);
}
