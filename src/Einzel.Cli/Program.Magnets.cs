using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string MagnetUsage =
        "usage: einzel magnet add <model.json> [--tesla <x,y,z>] [--from-mm <x,y,z> --to-mm <x,y,z>]\n"
        + "       einzel magnet move <model.json> --magnet <magnet> --by-mm <x,y,z>\n"
        + "       einzel magnet resize <model.json> --magnet <magnet> --face <side> --grow-mm <d>\n"
        + "       einzel magnet remove <model.json> --magnet <magnet>\n"
        + "a magnet is a box with the same magnetic field all through it and none outside. without the corners it is\n"
        + "half way from the source to the detector, and without --tesla it turns the model's ion by about 30 degrees.\n"
        + "<side> is one of low-x, high-x, low-y, high-y, low-z, high-z, and the one across from it stays.\n"
        + "<magnet> is a number from 1. einzel outline lists how strong each is and where its sides are.\n"
        + "each takes [--dry-run] and [--json]\n";

    private static int Magnet(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "add":
                return MagnetAdd(options);
            case "move":
                return MagnetMove(options);
            case "resize":
                return MagnetResize(options);
            case "remove":
                return MagnetRemove(options);
            default:
                return UsageRefusal(options, MagnetUsage, "magnet needs an action and a model");
        }
    }

    private static int MagnetAdd(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, MagnetUsage, "magnet add needs a model");
        }

        double[]? tesla = null;
        double[]? from = null;
        double[]? to = null;

        if (options.Value("tesla") is { } strength && !TryNumbers(strength, 3, out tesla))
        {
            Refuse(options, "tesla", $"--tesla takes how strong it is along x, y and z, in tesla, and '{strength}' is not that");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Value("from-mm") is { } low && !TryNumbers(low, 3, out from))
        {
            Refuse(options, "from-mm", $"--from-mm takes x,y,z in millimeters, and '{low}' is not that");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Value("to-mm") is { } high && !TryNumbers(high, 3, out to))
        {
            Refuse(options, "to-mm", $"--to-mm takes x,y,z in millimeters, and '{high}' is not that");
            return (int)ExitCode.ValidationFailure;
        }

        return Finish(options, MagnetCommand.Add(options.Positional[1], tesla, from, to));
    }

    private static int MagnetMove(CommandLine options) =>
        TryPartFlag(options, "magnet", MagnetUsage, "magnet move", out var model, out var magnet) && TryBy(options, out var by, MagnetUsage)
            ? Finish(options, PlaceCommand.Move(model, PlaceKind.Magnet, magnet, by))
            : (int)ExitCode.ValidationFailure;

    private static int MagnetResize(CommandLine options)
    {
        if (!TryPartFlag(options, "magnet", MagnetUsage, "magnet resize", out var model, out var magnet)
            || !TryChoiceFlag(options, "face", PlaceCommand.Sides, out var face)
            || !TryNumberFlag(options, "grow-mm", "how much larger in millimeters, less than zero for smaller", out var grow))
        {
            return (int)ExitCode.ValidationFailure;
        }

        foreach (var (flag, given) in new (string, bool)[] { ("face", face is not null), ("grow-mm", grow is not null) })
        {
            if (!given)
            {
                return UsageRefusal(options, MagnetUsage, $"magnet resize needs --{flag}", FlagPath.Of(flag));
            }
        }

        return Finish(options, PlaceCommand.Resize(model, magnet, face!, grow!.Value));
    }

    private static int MagnetRemove(CommandLine options) =>
        TryPartFlag(options, "magnet", MagnetUsage, "magnet remove", out var model, out var magnet)
            ? Finish(options, MagnetCommand.Remove(model, magnet))
            : (int)ExitCode.ValidationFailure;
}
