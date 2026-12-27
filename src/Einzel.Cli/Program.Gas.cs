using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string GasUsage =
        "usage: einzel gas flow <model.json> --file <flow.vti> [--array <name>] [--copy]\n"
        + "       einzel gas pressure <model.json> --file <pressure.vti> --unit <Pa|mbar|Torr> [--array <name>] [--copy]\n"
        + "       einzel gas flow|pressure <model.json> --remove\n"
        + "each takes [--dry-run] and [--json]\n";

    private static int GasField(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "flow":
                return GasFlow(options);
            case "pressure":
                return GasPressure(options);
            default:
                return UsageRefusal(options, GasUsage, "gas needs what is read from a file, flow or pressure, and a model");
        }
    }

    private static int GasFlow(CommandLine options) => GasFile(options, Commands.GasField.Flow, null);

    private static int GasPressure(CommandLine options) => GasFile(options, Commands.GasField.Pressure, options.Value("unit"));

    private static int GasFile(CommandLine options, GasField field, string? unit)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, GasUsage, "gas needs a model");
        }

        var model = options.Positional[1];
        var file = options.Value("file");

        if (options.Has("remove") == file is not null)
        {
            return UsageRefusal(options, GasUsage, file is null ? "gas needs --file, or --remove" : "--remove takes the file out, and --file puts one in", FlagPath.Of("file"));
        }

        var (text, outcome) = file is null
            ? GasFieldCommand.Remove(model, field)
            : GasFieldCommand.Import(model, field, file, options.Value("array"), unit, options.Has("copy"));

        if (!options.Has("dry-run"))
        {
            GasFieldCommand.Place(outcome);
        }

        return Written(options, text, outcome, outcome.ModelPath, outcome.Applied, outcome.Changed, outcome.Notes, outcome.Errors);
    }
}
