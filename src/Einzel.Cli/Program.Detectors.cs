using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string DetectorUsage =
        "usage: einzel detector move <model.json> --by-mm <x,y,z> [--plane <plane>]\n"
        + "       einzel detector turn <model.json> --facing <x,y,z> [--plane <plane>]\n"
        + "       einzel detector size <model.json> --radius-mm <r> | --no-edge [--plane <plane>]\n"
        + "move puts where flights end somewhere else, keeping the formula that places it. turn has it face another\n"
        + "way, such as 0,0,-1. size is how far from its middle it reaches; with no edge it collects wherever its plane is reached. --plane is for a detector with further planes: a name, or a number from 1.\n"
        + "each takes [--dry-run] and [--json]\n";

    private static int Detector(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "move":
                return DetectorMove(options);
            case "turn":
                return DetectorTurn(options);
            case "size":
                return DetectorSize(options);
            default:
                return UsageRefusal(options, DetectorUsage, "detector needs an action and a model");
        }
    }

    private static int DetectorTurn(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, DetectorUsage, "detector turn needs a model");
        }

        return TryFacing(options, DetectorUsage, out var facing)
            ? Finish(options, PlaceCommand.Turn(options.Positional[1], PlaceKind.Detector, options.Value("plane"), facing))
            : (int)ExitCode.ValidationFailure;
    }

    private static int DetectorSize(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, DetectorUsage, "detector size needs a model");
        }

        double? radius = null;

        if (options.Value("radius-mm") is { } text)
        {
            if (options.Has("no-edge"))
            {
                return UsageRefusal(options, DetectorUsage, "--radius-mm and --no-edge say opposite things", FlagPath.Of("no-edge"));
            }

            if (!TryNumbers(text, 1, out var given))
            {
                Refuse(options, "radius-mm", $"--radius-mm takes a number of millimeters, and '{text}' is not one");
                return (int)ExitCode.ValidationFailure;
            }

            radius = given[0];
        }
        else if (!options.Has("no-edge"))
        {
            return UsageRefusal(options, DetectorUsage, "say how large with --radius-mm, or --no-edge", FlagPath.Of("radius-mm"));
        }

        return Finish(options, PlaceCommand.Size(options.Positional[1], options.Value("plane"), radius));
    }

    /// <summary>Which way something is to point, as how much of it is along x, y and z.</summary>
    private static bool TryFacing(CommandLine options, string usage, out double[] facing)
    {
        facing = [];

        if (options.Value("facing") is not { } text)
        {
            UsageRefusal(options, usage, "say which way with --facing", FlagPath.Of("facing"));
            return false;
        }

        if (!TryNumbers(text, 3, out var given) || given.All(part => part == 0.0))
        {
            Refuse(options, "facing", $"--facing takes how much of the way is along x, y and z, such as 1,0,0, and '{text}' is not that");
            return false;
        }

        facing = given;
        return true;
    }

    private static int DetectorMove(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, DetectorUsage, "detector move needs a model");
        }

        return TryBy(options, out var by, DetectorUsage)
            ? Finish(options, PlaceCommand.Move(options.Positional[1], PlaceKind.Detector, options.Value("plane"), by))
            : (int)ExitCode.ValidationFailure;
    }
}
