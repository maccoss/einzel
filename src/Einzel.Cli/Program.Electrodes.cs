using Einzel.Core.Model;
using System.Globalization;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Cli;

public static partial class Program
{
    private const string ElectrodeUsage =
        "usage: einzel electrode list <model.json>\n"
        + "       einzel electrode move <model.json> --name <name> --by-mm x,y[,z]\n"
        + "       einzel electrode resize <model.json> --name <name> --face low-x|high-x|low-y|high-y|low-z|high-z|radius|bore --grow-mm <d>\n"
        + "       einzel electrode resize <model.json> --name <name> --face begins|ends --grow-deg <a>       (a part of a ring)\n"
        + "       einzel electrode corner <model.json> --name <name> --corner <n> --by-mm a,b [--add] | --remove   [--along x|y|z]\n"
        + "       einzel electrode turn <model.json> --name <name> --about x|y|z --degrees <d>\n"
        + "       einzel electrode set <model.json> --name <name> [--volts <v>] [--rf-volts <v> [--drive <generator>] [--rf-mhz <f>]]\n"
        + "       einzel electrode copy <model.json> --name <name> --by-mm x,y[,z] [--as <name>]\n"
        + "       einzel electrode add <model.json> --shape <shape> --at-mm x,y[,z] --volts <v> [--name <name>]\n"
        + "                            --size-mm x,y[,z] | --radius-mm <r> [--length-mm <l> --axis x|y|z]\n"
        + "                            for a ring: --at-mm x --size-mm x --inner-mm <r> --outer-mm <r>\n"
        + "                            for a ring in a volume: --shape ring --at-mm x,y,z --inner-mm <r> --outer-mm <r> --length-mm <l> --axis x|y|z\n"
        + "                            and for part of one: [--from-deg <a> --to-deg <a>]\n"
        + "       einzel electrode add <model.json> --shape mesh --file <part.stl|part.step> --volts <v> [--name <name>]\n"
        + "                            [--file-unit mm|cm|m|um|in] [--at-mm x,y,z] [--copy]\n"
        + "       einzel electrode cut <model.json> --name <name> --radius-mm <r> | --size-mm <a>,<b>\n"
        + "                            [--through x|y|z] [--at-mm x,y,z]\n"
        + "       einzel electrode fill <model.json> --name <name> [--hole <n>]\n"
        + "       einzel electrode repeat <model.json> --name <name> --count <n> --by-mm x,y[,z] [--step-volts <v>] [--alternate]\n"
        + "       einzel electrode rename <model.json> --name <name> --as <name>\n"
        + "       einzel electrode remove <model.json> --name <name>\n"
        + "each but list also takes [--element <n>] [--dry-run], and all take [--json]\n";

    private static int Electrode(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "list":
                return ElectrodeList(options);
            case "move":
                return ElectrodeMove(options);
            case "resize":
                return ElectrodeResize(options);
            case "corner":
                return ElectrodeCorner(options);
            case "turn":
                return ElectrodeTurn(options);
            case "set":
                return ElectrodeSet(options);
            case "copy":
                return ElectrodeCopy(options);
            case "add":
                return ElectrodeAdd(options);
            case "cut":
                return ElectrodeCut(options);
            case "fill":
                return ElectrodeFill(options);
            case "repeat":
                return ElectrodeRepeat(options);
            case "rename":
                return ElectrodeRename(options);
            case "remove":
                return ElectrodeRemove(options);
            default:
                return UsageRefusal(options, ElectrodeUsage, "electrode needs an action and a model");
        }
    }

    private static int ElectrodeList(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, ElectrodeUsage, "electrode list needs a model");
        }

        var outcome = ElectrodeCommand.List(options.Positional[1]);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        static string Corner(IReadOnlyList<double> mm) =>
            "(" + string.Join(", ", mm.Select(v => v.ToString("G5", CultureInfo.InvariantCulture))) + ")";

        foreach (var e in outcome.Electrodes)
        {
            var copies = e.Copies > 1 ? $" x{e.Copies}" : string.Empty;
            var place = e.LowMm is { } low && e.HighMm is { } high ? $"{Corner(low)} to {Corner(high)} mm" : "place not known: the model does not validate";
            var moves = e.Axes.Length == 0 ? "cannot be moved" : "moves along " + string.Join(", ", e.Axes.AsEnumerable());

            var faces = e.Faces.Count == 0 ? string.Empty : $"  resizes at {string.Join(", ", e.Faces)}";

            var corners = e.Corners.Count > 0 ? $"  {e.Corners.Count} corners" : e.Outlines.Length > 0 ? $"  corners along {string.Join(", ", e.Outlines.AsEnumerable())}" : string.Empty;

            var holds = (e.Volts is { } dc ? $"  holds {dc.ToString("G6", CultureInfo.InvariantCulture)} V" : string.Empty)
                + string.Concat(e.Supplies.Where(s => s.Volts is not null and not 0.0).Select(s =>
                    $", {s.Volts!.Value.ToString("G6", CultureInfo.InvariantCulture)} V {(s.Drive.Length == 0 ? "RF" : s.Drive)}"));

            var turns = e.Turns.Length == 0 ? string.Empty : $"  turns about {string.Join(", ", e.Turns.AsEnumerable())}";

            Console.Out.WriteLine($"  {e.Name + copies,-28} {e.Shape,-11} element {e.Element}  {place}{holds}  {moves}{faces}{corners}{turns}{(e.Holes == 0 ? string.Empty : e.Holes == 1 ? "  1 hole" : $"  {e.Holes} holes")}");
        }

        if (outcome.Electrodes.Count == 0)
        {
            Console.Out.WriteLine("no electrodes: the model's fields are formulas");
        }

        return (int)ExitCode.Success;
    }

    private static int ElectrodeMove(CommandLine options) =>
        Named(options, "move", out var model, out var name, out var element) && TryBy(options, out var by)
            ? Finish(options, ElectrodeCommand.Move(model, name, by, element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeResize(CommandLine options)
    {
        if (!Named(options, "resize", out var model, out var name, out var element)
            || !TryChoiceFlag(options, "face", ElectrodeCommand.Faces, out var face)
            || !TryNumberFlag(options, "grow-mm", "how much larger in millimeters, less than zero for smaller", out var grow)
            || !TryNumberFlag(options, "grow-deg", "how much longer in degrees, less than zero for shorter", out var longer))
        {
            return (int)ExitCode.ValidationFailure;
        }

        // A plate is made larger by millimeters, and a part of a ring longer by degrees.
        var round = ElectrodeCommand.GoesRound(face);

        if (face is not null && (round ? grow : longer) is not null)
        {
            return UsageRefusal(
                options, ElectrodeUsage, $"--face {face} goes by {(round ? "degrees" : "millimeters")}: give --{(round ? "grow-deg" : "grow-mm")}", FlagPath.Of(round ? "grow-mm" : "grow-deg"));
        }

        grow = round ? longer : grow;

        foreach (var (flag, given) in new (string, bool)[] { ("face", face is not null), (round ? "grow-deg" : "grow-mm", grow is not null) })
        {
            if (!given)
            {
                return UsageRefusal(options, ElectrodeUsage, $"electrode resize needs --{flag}", FlagPath.Of(flag));
            }
        }

        return Finish(options, ElectrodeCommand.Resize(model, name, face!, grow!.Value, element));
    }

    private static int ElectrodeCorner(CommandLine options)
    {
        if (!Named(options, "corner", out var model, out var name, out var element)
            || !TryWholeFlag(options, "corner", 0, 1, int.MaxValue, out var corner, "a corner's number, counted from 1,")
            || !TryPlaceFlag(options, "by-mm", out var by)
            || !TryChoiceFlag(options, "along", ["x", "y", "z"], out var along))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (corner == 0)
        {
            return UsageRefusal(options, ElectrodeUsage, "electrode corner needs --corner", FlagPath.Of("corner"));
        }

        if (by is null && !options.Has("add") && !options.Has("remove"))
        {
            return UsageRefusal(options, ElectrodeUsage, "say how far with --by-mm, or --add or --remove", FlagPath.Of("by-mm"));
        }

        var change = new CornerChange(corner, by ?? [0.0, 0.0]) { Adds = options.Has("add"), Removes = options.Has("remove"), Along = along };

        return Finish(options, ElectrodeCommand.Corner(model, name, change, element));
    }

    private static int ElectrodeTurn(CommandLine options)
    {
        if (!Named(options, "turn", out var model, out var name, out var element)
            || !TryChoiceFlag(options, "about", ["x", "y", "z"], out var about)
            || !TryNumberFlag(options, "degrees", "how far in degrees, less than zero for clockwise", out var degrees))
        {
            return (int)ExitCode.ValidationFailure;
        }

        foreach (var (flag, given) in new (string, bool)[] { ("about", about is not null), ("degrees", degrees is not null) })
        {
            if (!given)
            {
                return UsageRefusal(options, ElectrodeUsage, $"electrode turn needs --{flag}", FlagPath.Of(flag));
            }
        }

        return Finish(options, ElectrodeCommand.Turn(model, name, about!, degrees!.Value, element));
    }

    private static int ElectrodeCut(CommandLine options) =>
        Named(options, "cut", out var model, out var name, out var element)
        && TryNumberFlag(options, "radius-mm", "a length in millimeters", out var radius)
        && TryPlaceFlag(options, "size-mm", out var size)
        && TryPlaceFlag(options, "at-mm", out var at)
        && TryChoiceFlag(options, "through", ["x", "y", "z"], out var through)
            ? Finish(options, ElectrodeCommand.Cut(model, name, new NewHole { RadiusMm = radius, SizeMm = size, Through = through, AtMm = at }, element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeFill(CommandLine options) =>
        Named(options, "fill", out var model, out var name, out var element)
        && TryWholeFlag(options, "hole", 0, 1, int.MaxValue, out var hole, "a hole's number,")
            ? Finish(options, ElectrodeCommand.Fill(model, name, hole == 0 ? null : hole, element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeRepeat(CommandLine options)
    {
        if (!Named(options, "repeat", out var model, out var name, out var element)
            || !TryWholeFlag(options, "count", 0, 2, ElectrodeCommand.MostCopies, out var count, "how many electrodes there are to be,")
            || !TryNumberFlag(options, "step-volts", "a potential in volts", out var step))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (count == 0)
        {
            return UsageRefusal(options, ElectrodeUsage, "electrode repeat needs --count", FlagPath.Of("count"));
        }

        return TryBy(options, out var by)
            ? Finish(options, ElectrodeCommand.Repeat(model, name, new ElectrodeRow(count, by) { StepVolts = step ?? 0.0, Alternate = options.Has("alternate") }, element))
            : (int)ExitCode.ValidationFailure;
    }

    private static int ElectrodeSet(CommandLine options)
    {
        if (!Named(options, "set", out var model, out var name, out var element)
            || !TryVoltsFlag(options, "volts", "a potential in volts", out var volts)
            || !TryVoltsFlag(options, "rf-volts", "an amplitude in volts, less than zero for the opposite phase", out var amplitude)
            || !TryNumberFlag(options, "rf-mhz", "a frequency in megahertz", out var frequency))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (volts is null && amplitude is null)
        {
            return UsageRefusal(options, ElectrodeUsage, "electrode set needs --volts or --rf-volts", FlagPath.Of("volts"));
        }

        return Finish(options, ElectrodeCommand.SetVolts(model, name, volts, amplitude, options.Value("drive"), element, frequency));
    }

    // A number of volts, or an equals sign and a formula over the model's settings.
    private static bool TryVoltsFlag(CommandLine options, string flag, string what, out ElectrodeVolts? volts)
    {
        if (options.Value(flag) is { } text && text.TrimStart().StartsWith('='))
        {
            volts = ElectrodeVolts.From(text);
            return true;
        }

        var read = TryNumberFlag(options, flag, what, out var number, "or = and a formula, such as \"= rodVoltage\"");
        volts = number;
        return read;
    }

    private static int ElectrodeCopy(CommandLine options) =>
        Named(options, "copy", out var model, out var name, out var element) && TryBy(options, out var by)
            ? Finish(options, ElectrodeCommand.Copy(model, name, by, options.Value("as"), element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeRemove(CommandLine options) =>
        Named(options, "remove", out var model, out var name, out var element)
            ? Finish(options, ElectrodeCommand.Remove(model, name, element))
            : (int)ExitCode.ValidationFailure;

    private static int ElectrodeAdd(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, ElectrodeUsage, "electrode add needs a model");
        }

        if (!TryChoiceFlag(options, "shape", ElectrodeCommand.Shapes(true).Concat(ElectrodeCommand.Shapes(false)), out var shape)
            || !TryPlaceFlag(options, "at-mm", out var at, orOne: true)
            || !TryPlaceFlag(options, "size-mm", out var size, orOne: true)
            || !TryNumberFlag(options, "inner-mm", "a radius in millimeters", out var inner)
            || !TryNumberFlag(options, "outer-mm", "a radius in millimeters", out var outer)
            || !TryNumberFlag(options, "radius-mm", "a length in millimeters", out var radius)
            || !TryNumberFlag(options, "length-mm", "a length in millimeters", out var length)
            || !TryVoltsFlag(options, "volts", "a potential in volts", out var volts)
            || !TryChoiceFlag(options, "axis", ["x", "y", "z"], out var axis)
            || !TryNumberFlag(options, "from-deg", "an angle in degrees", out var from)
            || !TryNumberFlag(options, "to-deg", "an angle in degrees", out var to)
            || !TryChoiceFlag(options, "file-unit", ElectrodeCommand.PartUnits, out var fileUnit)
            || !TryElement(options, out var element))
        {
            return (int)ExitCode.ValidationFailure;
        }

        // A part has a place already, which is where its file puts it.
        var part = shape == "mesh";
        var file = options.Value("file");

        foreach (var (flag, given) in new (string, bool)[]
        {
            ("shape", shape is not null), ("file", file is not null || !part), ("at-mm", at is not null || part), ("volts", volts is not null),
        })
        {
            if (!given)
            {
                return UsageRefusal(options, ElectrodeUsage, $"electrode add needs --{flag}", FlagPath.Of(flag));
            }
        }

        return Finish(options, ElectrodeCommand.Add(options.Positional[1], new NewElectrode(shape!, at ?? [])
        {
            Name = options.Value("name"),
            Element = element,
            SizeMm = size,
            InnerMm = inner,
            OuterMm = outer,
            RadiusMm = radius,
            LengthMm = length,
            Axis = axis,
            FromDegrees = from,
            ToDegrees = to,
            Volts = volts!.Value,
            File = file,
            FileUnit = fileUnit,
            CopyFile = options.Has("copy"),
        }));
    }

    /// <summary>The model, the electrode's name and its field element, for an action on an electrode there is.</summary>
    private static int ElectrodeRename(CommandLine options)
    {
        if (!Named(options, "rename", out var model, out var name, out var element))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return options.Value("as") is { } called
            ? Finish(options, ElectrodeCommand.Rename(model, name, called, element))
            : UsageRefusal(options, ElectrodeUsage, "electrode rename needs --as", FlagPath.Of("as"));
    }

    private static bool Named(CommandLine options, string action, out string model, out string name, out int? element)
    {
        model = options.Positional.Count > 1 ? options.Positional[1] : string.Empty;
        name = options.Value("name") ?? string.Empty;
        element = null;

        if (model.Length == 0 || name.Length == 0)
        {
            UsageRefusal(
                options, ElectrodeUsage, $"electrode {action} needs {(model.Length == 0 ? "a model" : "--name")}",
                model.Length == 0 ? "/args" : FlagPath.Of("name"));
            return false;
        }

        return TryElement(options, out element);
    }

    private static bool TryElement(CommandLine options, out int? element)
    {
        element = null;

        if (!TryWholeFlag(options, "element", -1, 0, int.MaxValue, out var given, "a field element's place in the model, counted from zero:"))
        {
            return false;
        }

        element = given < 0 ? null : given;
        return true;
    }

    private static bool TryBy(CommandLine options, out double[] by, string usage = ElectrodeUsage)
    {
        by = [];

        if (!TryPlaceFlag(options, "by-mm", out var given))
        {
            return false;
        }

        if (given is null)
        {
            UsageRefusal(options, usage, "say how far with --by-mm", FlagPath.Of("by-mm"));
            return false;
        }

        by = given;
        return true;
    }

    /// <summary>Two or three numbers in millimeters: x and y, and z in a volume.</summary>
    private static bool TryPlaceFlag(CommandLine options, string flag, out double[]? place, bool orOne = false)
    {
        place = null;

        if (options.Value(flag) is not { } text)
        {
            return true;
        }

        if (orOne && TryNumbers(text, 1, out var one))
        {
            place = one;
            return true;
        }

        if (TryNumbers(text, 2, out var two))
        {
            place = two;
            return true;
        }

        if (TryNumbers(text, 3, out var three))
        {
            place = three;
            return true;
        }

        return Refuse(options, flag, $"--{flag} takes x,y or x,y,z in millimeters, and '{text}' is not that");
    }

    private static int Finish(CommandLine options, (string Text, ElectrodeEditOutcome Outcome) edit)
    {
        var outcome = edit.Outcome;

        return Written(
            options, edit.Text, outcome, outcome.ModelPath, outcome.Applied, outcome.Changed, outcome.Notes, outcome.Errors, o => FileCopy.Beside(o.Copy));
    }

    /// <summary>Writes the model an edit made, unless it was refused or only asked about, and reports it.</summary>
    private static int Finish<T>(CommandLine options, (string Text, T Outcome) edit)
        where T : IEditOutcome
    {
        var outcome = edit.Outcome;

        return Written(options, edit.Text, outcome, outcome.ModelPath, outcome.Applied, outcome.Changed, [], outcome.Errors);
    }

    /// <summary>The model and the one of its parts that a verb is about, or a refusal saying which was not given.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="flag">The flag that says which part.</param>
    /// <param name="usage">What to print beside the refusal.</param>
    /// <param name="action">The verb and what it was asked to do.</param>
    /// <param name="model">The model.</param>
    /// <param name="which">The part.</param>
    /// <returns>Whether both were given.</returns>
    private static bool TryPartFlag(CommandLine options, string flag, string usage, string action, out string model, out string which)
    {
        model = options.Positional.Count > 1 ? options.Positional[1] : string.Empty;
        which = options.Value(flag) ?? string.Empty;

        if (model.Length > 0 && which.Length > 0)
        {
            return true;
        }

        UsageRefusal(
            options, usage, $"{action} needs {(model.Length == 0 ? "a model" : "--" + flag)}", model.Length == 0 ? "/args" : FlagPath.Of(flag));
        return false;
    }

    /// <summary>Writes the model an edit made, unless it was refused or only asked about, and reports it.</summary>
    private static int Written<T>(
        CommandLine options, string text, T outcome, string path, bool applied,
        IReadOnlyList<string> changed, IReadOnlyList<string> notes, IReadOnlyList<EinzelError> errors,
        Func<T, IReadOnlyList<(string? Flag, string Path, byte[] Content)>>? beside = null)
    {
        var dry = options.Has("dry-run");

        if (applied && !dry)
        {
            ArtifactFiles.WriteAll([.. beside?.Invoke(outcome) ?? [], (null, path, new System.Text.UTF8Encoding(false).GetBytes(text))]);
        }

        if (options.Has("json"))
        {
            Emit(outcome);
        }
        else
        {
            foreach (var line in changed)
            {
                Console.Out.WriteLine($"  {line}");
            }
        }

        foreach (var note in notes)
        {
            Console.Error.WriteLine($"note: {note}");
        }

        foreach (var error in errors)
        {
            Console.Error.WriteLine(error.ToString());
        }

        Console.Error.WriteLine(
            !applied ? $"not done, and {path} is as it was: the model would not validate"
            : dry ? $"would write {path} - nothing was written"
            : errors.Count > 0 ? $"wrote {path}, and the model does not validate as it is now"
            : $"wrote {path}");

        return (int)(errors.Count == 0 ? ExitCode.Success : ExitCode.ValidationFailure);
    }
}
