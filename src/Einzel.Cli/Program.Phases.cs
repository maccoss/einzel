using System.Globalization;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli;

public static partial class Program
{
    private const string PhaseUsage =
        "usage: einzel phase list <model.json>\n"
        + "       einzel phase add <model.json> --duration-us <t> [--name <name>] [--after <phase> | --before <phase>]\n"
        + "       einzel phase set <model.json> --phase <phase> [--duration-us <t>] [--rename <name>]\n"
        + "       einzel phase remove <model.json> --phase <phase>\n"
        + "add and set also take [--hold <parameter>=<value>] and [--ramp <parameter>=<value>], each as often as needed and\n"
        + "with 'none' to take one out, and [--mode model|trajectory|diffusion]. <phase> is a name, or a number from 1.\n"
        + "each but list takes [--dry-run], and all take [--json]\n";

    private static int Phase(string[] args, CommandLine options)
    {
        switch (VerbFlags.SubVerb(args))
        {
            case "list":
                return PhaseList(options);
            case "add":
                return PhaseAdd(options);
            case "set":
                return PhaseSet(options);
            case "remove":
                return PhaseRemove(options);
            default:
                return UsageRefusal(options, PhaseUsage, "phase needs an action and a model");
        }
    }

    private static int PhaseList(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, PhaseUsage, "phase list needs a model");
        }

        var outcome = PhaseCommand.List(options.Positional[1]);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        static string Shown(double value) => value.ToString("G6", CultureInfo.InvariantCulture);
        static string Unit(string unit) => unit is "" or "1" ? string.Empty : " " + unit;

        foreach (var phase in outcome.Phases)
        {
            var lasts = phase.DurationUs is { } us ? Shown(us) + " us" : "no duration";
            var follows = phase.Mode is { } mode ? $"  by {mode}" : string.Empty;

            Console.Out.WriteLine($"  {phase.Place,2}  {phase.Name,-20} {lasts}{follows}");

            foreach (var s in phase.Settings)
            {
                var from = s.Starts is { } start ? $" {Shown(start)}{Unit(s.Unit)}" : string.Empty;

                Console.Out.WriteLine($"        {s.Name}{from}{(s.RampsTo is { } to ? $" to {Shown(to)}{Unit(s.Unit)}" : string.Empty)}");
            }
        }

        if (outcome.Phases.Count == 0)
        {
            Console.Out.WriteLine("no phases: the instrument holds one state throughout");
        }

        if (outcome.Settable.Count > 0)
        {
            Console.Error.WriteLine($"a phase can change {string.Join(", ", outcome.Settable.Select(s => s.Name))}");
        }

        return (int)ExitCode.Success;
    }

    private static int PhaseAdd(CommandLine options)
    {
        if (options.Positional.Count < 2)
        {
            return UsageRefusal(options, PhaseUsage, "phase add needs a model");
        }

        if (!TryPhaseChange(options, out var change))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (change.DurationUs is null)
        {
            return UsageRefusal(options, PhaseUsage, "phase add needs --duration-us", FlagPath.Of("duration-us"));
        }

        return FinishPhase(options, PhaseCommand.Add(
            options.Positional[1], change with { Name = options.Value("name") }, options.Value("after"), options.Value("before")));
    }

    private static int PhaseSet(CommandLine options)
    {
        if (!Phased(options, "set", out var model, out var phase) || !TryPhaseChange(options, out var change))
        {
            return (int)ExitCode.ValidationFailure;
        }

        change = change with { Name = options.Value("rename") };

        return change is { Name: null, DurationUs: null, Mode: null, Holds.Count: 0, Ramps.Count: 0 }
            ? UsageRefusal(options, PhaseUsage, "phase set needs something to change, such as --duration-us", FlagPath.Of("duration-us"))
            : FinishPhase(options, PhaseCommand.Set(model, phase, change));
    }

    private static int PhaseRemove(CommandLine options) =>
        Phased(options, "remove", out var model, out var phase)
            ? FinishPhase(options, PhaseCommand.Remove(model, phase))
            : (int)ExitCode.ValidationFailure;

    private static bool Phased(CommandLine options, string action, out string model, out string phase)
    {
        model = options.Positional.Count > 1 ? options.Positional[1] : string.Empty;
        phase = options.Value("phase") ?? string.Empty;

        if (model.Length > 0 && phase.Length > 0)
        {
            return true;
        }

        UsageRefusal(
            options, PhaseUsage, $"phase {action} needs {(model.Length == 0 ? "a model" : "--phase")}", model.Length == 0 ? "/args" : FlagPath.Of("phase"));
        return false;
    }

    private static bool TryPhaseChange(CommandLine options, out PhaseChange change)
    {
        change = new PhaseChange();

        if (!TryNumberFlag(options, "duration-us", "a time in microseconds", out var duration)
            || !TryChoiceFlag(options, "mode", PhaseCommand.Modes, out var mode)
            || !TrySettings(options, "hold", options.Values("hold"), out var holds)
            || !TrySettings(options, "ramp", options.Values("ramp"), out var ramps))
        {
            return false;
        }

        change = new PhaseChange { DurationUs = duration, Mode = mode, Holds = holds, Ramps = ramps };
        return true;
    }

    private static bool TrySettings(
        CommandLine options, string flag, IReadOnlyList<string?> given, out List<(string Setting, double? Value)> settings)
    {
        settings = [];

        foreach (var one in given)
        {
            var split = one?.IndexOf('=', StringComparison.Ordinal) ?? -1;
            var value = split > 0 ? one![(split + 1)..].Trim() : string.Empty;

            if (split > 0 && value == ModelSettings.None)
            {
                settings.Add((one![..split], null));
            }
            else if (split > 0 && TryNumber(value, out var number))
            {
                settings.Add((one![..split], number));
            }
            else
            {
                return Refuse(
                    options, flag, $"--{flag} takes <parameter>=<value>, a number in the parameter's own unit or 'none', and '{one}' is not that");
            }
        }

        return true;
    }

    /// <summary>Writes the model an edit made, unless it was refused or only asked about, and reports it.</summary>
    private static int FinishPhase(CommandLine options, (string Text, PhaseEditOutcome Outcome) edit)
    {
        var outcome = edit.Outcome;

        return Written(options, edit.Text, outcome, outcome.ModelPath, outcome.Applied, outcome.Changed, [], outcome.Errors);
    }
}
