using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string SourceUsage =
        "usage: einzel source list <model.json>\n"
        + "       einzel source from <model.json> --file <recording.csv> [--plane <plane>] [--way through|back] [--in-place]\n"
        + "       einzel source reset <model.json>\n"
        + "       einzel source move <model.json> --by-mm <x,y,z> [--ion <ion>]\n"
        + "       einzel source turn <model.json> --facing <x,y,z> [--ion <ion>]\n"
        + "from starts the model's ions as another model's run recorded them at a plane, in results/<model>.crossings.csv\n"
        + "(einzel plane add). they are put where the model's ions started before and turned to set off the way those did;\n"
        + "--in-place leaves them where they were recorded. list says what the project has recorded.\n"
        + "move keeps the formula that places it. turn has the ions set off another way, such as 0,0,1. --ion is for an ion with a source of its own.\n"
        + "each takes [--json], and all but list take [--dry-run]\n";

    private static int Source(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "list":
                return SourceList(options);
            case "from":
                return SourceFrom(options);
            case "reset":
                return SourceReset(options);
            case "move":
                return SourceMove(options);
            case "turn":
                return SourceTurn(options);
            default:
                return UsageRefusal(options, SourceUsage, "source needs an action and a model");
        }
    }

    private static int SourceList(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, SourceUsage, "source list needs a model");
        }

        var outcome = SourceCommand.List(options.Positional[1]);

        if (options.Has("json"))
        {
            Emit(outcome);
            return (int)ExitCode.Success;
        }

        Console.Out.WriteLine(outcome.From is { } now ? $"starts from {now}" : "starts from a source the model describes");

        foreach (var choice in outcome.Choices)
        {
            Console.Out.WriteLine($"  {choice.Said}");
            Console.Out.WriteLine($"    --file \"{choice.File}\" --plane \"{choice.Plane}\" --way {choice.Way}");
        }

        if (outcome.Choices.Count == 0)
        {
            Console.Error.WriteLine("note: no run of another model in this project has recorded any; einzel plane add has one do so");
        }

        foreach (var unread in outcome.Unread)
        {
            Console.Error.WriteLine($"note: {unread}");
        }

        return (int)ExitCode.Success;
    }

    private static int SourceFrom(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, SourceUsage, "source from needs a model");
        }

        return options.Value("file") is { } file
            ? Finish(options, SourceCommand.From(
                options.Positional[1], file, options.Value("plane"), options.Value("way"), options.Has("in-place")))
            : UsageRefusal(options, SourceUsage, "source from needs --file", FlagPath.Of("file"));
    }

    private static int SourceMove(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, SourceUsage, "source move needs a model");
        }

        return TryBy(options, out var by, SourceUsage)
            ? Finish(options, PlaceCommand.Move(options.Positional[1], PlaceKind.Source, options.Value("ion"), by))
            : (int)ExitCode.ValidationFailure;
    }

    private static int SourceTurn(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, SourceUsage, "source turn needs a model");
        }

        return TryFacing(options, SourceUsage, out var facing)
            ? Finish(options, PlaceCommand.Turn(options.Positional[1], PlaceKind.Source, options.Value("ion"), facing))
            : (int)ExitCode.ValidationFailure;
    }

    private static int SourceReset(CommandLine options) => options.Positional.Count < 2
        ? UsageRefusal(options, SourceUsage, "source reset needs a model")
        : Finish(options, SourceCommand.Reset(options.Positional[1]));
}
