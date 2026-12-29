using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string DetectorUsage =
        "usage: einzel detector move <model.json> --by-mm <x,y,z> [--plane <plane>]\n"
        + "moves where flights end, keeping the formula that places it, as einzel electrode move does. --plane is for a\n"
        + "detector with further planes: a name, or a number from 1. takes [--dry-run] and [--json]\n";

    private static int Detector(string[] args, CommandLine options)
    {
        if (VerbFlags.SubVerb(args) != "move")
        {
            return UsageRefusal(options, DetectorUsage, "detector needs an action and a model");
        }

        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, DetectorUsage, "detector move needs a model");
        }

        return TryBy(options, out var by, DetectorUsage)
            ? Finish(options, PlaceCommand.Move(options.Positional[1], PlaceKind.Detector, options.Value("plane"), by))
            : (int)ExitCode.ValidationFailure;
    }
}
