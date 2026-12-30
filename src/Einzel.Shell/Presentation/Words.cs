using System.Globalization;
using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Shell.Presentation;

/// <summary>What the window says, in the words of somebody looking at an instrument.</summary>
/// <remarks>
/// <para>
/// The window used to say what it did in the words of the command line: its status was
/// <c>einzel render section C:\...\lens.json</c> and its heading a path. Those lines are kept,
/// in the journal, which is where somebody who wants to repeat a session looks. Beside a
/// picture the question is what is in it.
/// </para>
/// <para>
/// Pure functions of what the command layer returned, so every sentence has a test and the
/// window decides none of them.
/// </para>
/// </remarks>
public static partial class Words
{
    /// <summary>What the ions can be colored by, in the order of <see cref="FlightColoring"/>.</summary>
    public static readonly IReadOnlyList<string> Colorings = ["Color ions by energy", "Color ions by m/z", "Color ions by outcome"];

    /// <summary>What the ions over the potential surface can be colored by; the first is black, and the others follow <see cref="FlightColoring"/>.</summary>
    /// <remarks>Not by energy, which there is what the height says.</remarks>
    public static readonly IReadOnlyList<string> SurfaceColorings = ["Black", "Color by m/z", "Color by outcome"];

    /// <summary>A parameter's or a figure's name, spaced into words.</summary>
    /// <param name="name">The name as the document writes it, such as <c>boreRadius</c>.</param>
    /// <returns>The same words apart: <c>bore radius</c>.</returns>
    /// <remarks>
    /// A word that is a symbol keeps its capitals - <c>mirrorU1</c> is "mirror U1" and
    /// <c>launchX</c> "launch X" - because the letter is the name of something. The name
    /// itself stays findable: it is what the search box, a scan and an error message use. The
    /// format takes any letter there is, and so does this: a capital from outside the Latin
    /// alphabet, as in <c>Δt</c>, is a symbol and is kept.
    /// </remarks>
    public static string Of(string name) => NameWords.Of(name);

    /// <summary>A word of the format's, as the window offers it.</summary>
    /// <param name="setting">Which setting it is of, as the outline names it.</param>
    /// <param name="word">The word as the document writes it.</param>
    /// <returns>What it means, or the word itself where nothing better is known.</returns>
    public static string Choice(string setting, string word) => (setting, word) switch
    {
        ("transport/gas/model", "none") => "none (vacuum)",
        ("transport/gas/model", "hardSphere") => "thin, hard spheres",
        ("transport/gas/model", "langevin") => "denser, Langevin",
        ("transport/mode", "trajectory") => "each ion",
        ("transport/mode", "diffusion") => "a density of ions",
        ("transport/densityStep/scheme", "explicit") => "short",
        ("transport/densityStep/scheme", "implicit") => "long",
        ("transport/spaceCharge", "none") => "no",
        ("transport/spaceCharge", "direct") => "yes, every pair",
        ("transport/spaceCharge", "pic") => "yes, on a grid",
        ("transport/spaceCharge", "meanField") => "yes",
        (_, "sinusoid") => "sine wave",
        (_, "rectangular") => "square wave",
        _ => word,
    };

    /// <summary>Advice with the choice it names called what the window's list calls it.</summary>
    /// <param name="advice">What to do, in the words the command line shares, which name a choice as the file has it.</param>
    /// <returns>The same sentence, with such a choice in quotation marks as the list has it.</returns>
    public static string Advice(string advice) => ChoiceNamed().Replace(advice, m =>
    {
        var setting = m.Groups["setting"].Value switch
        {
            "ions push on each other" => "transport/spaceCharge",
            "what is followed" => "transport/mode",
            "gas" => "transport/gas/model",
            "density steps" => "transport/densityStep/scheme",
            _ => string.Empty,
        };

        var word = m.Groups["word"].Value;
        var shown = Choice(setting, word);

        return shown == word ? m.Value : $"{m.Groups["before"].Value}\"{shown}\"";
    });

    [GeneratedRegex("(?<before>\"(?<setting>[^\"]+)\"(?: back)? to )(?<word>[A-Za-z]+)")]
    private static partial Regex ChoiceNamed();

    /// <summary>Why something was refused, and what to do about it.</summary>
    /// <param name="error">What was thrown.</param>
    /// <returns>A line with no full stop.</returns>
    public static string Refusal(Exception error) => error switch
    {
        AggregateException { InnerException: { } first } => Refusal(first),
        EinzelException refusal => Refusal(refusal.Error),
        _ => ElectrodeEditor.Why(error),
    };

    /// <summary>What is refused, and what to do about it.</summary>
    /// <param name="error">The refusal.</param>
    /// <returns>A line with no full stop.</returns>
    public static string Refusal(EinzelError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return InWindow(error.Constraint).TrimEnd('.') + (error.Suggestion is { Length: > 0 } how ? " - " + AsTyped(InWindow(how)).TrimEnd('.') : string.Empty);
    }

    /// <summary>What each command a message names is called where somebody looking at the window would find it.</summary>
    /// <remarks>The longest that a line starts with is the one meant. Each is a noun, so that the sentence round it still reads.</remarks>
    public static readonly IReadOnlyList<(string Command, string Place)> Places =
    [
        ("compare", "Compare (on the Gas check tab)"),
        ("doctor", "Check this computer (on the Project tab)"),
        ("electrode list", "the electrode's card"),
        ("export", "Save..."),
        ("ext", "the Extensions tab"),
        ("init", "Project in an empty folder (under New...)"),
        ("ion add", "Add another kind of ion (under Ions)"),
        ("ion remove", "Remove (under Ions)"),
        ("magnet add", "Add a magnet (under Field)"),
        ("new --from-model", "A copy of the model (under Save...)"),
        ("outline", "the list of settings"),
        ("outline --set", "the setting's box"),
        ("outline <model.json> --set transport/gas/model", "the setting \"gas\""),
        ("parameter add", "+ add a setting"),
        ("parameter free", "the setting's box"),
        ("phase add", "Add a phase (on the Sequence tab)"),
        ("phase set", "the Sequence tab"),
        ("plane add", "Record ions at a plane (under Flight)"),
        ("probe", "the Line tab"),
        ("project", "the Project tab"),
        ("render", "Save..."),
        ("render surface", "the Surface tab"),
        ("run", "Run"),
        ("scan", "Scan a range (on the Scan tab)"),
        ("solve", "Check field"),
        ("test", "Run tests (on the Project tab)"),
        ("validate", "the Text tab"),
    ];

    /// <summary>A message with the commands and the figures it names called what the window calls them.</summary>
    /// <param name="message">What the engine said, which the command line says too: <c>run 'einzel scan' first</c>.</param>
    /// <returns>The same with somewhere to go in the window: <c>use Scan a range (on the Scan tab) first</c>. A command the window has nothing for is left as it is.</returns>
    public static string InWindow(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var placed = NamedCommand().Replace(message, m =>
        {
            var line = m.Groups["line"].Value;
            var place = Places
                .Where(p => line == p.Command || (line.StartsWith(p.Command, StringComparison.Ordinal) && !char.IsAsciiLetter(line[p.Command.Length])))
                .OrderBy(p => p.Command.Length).Select(p => p.Place).LastOrDefault();

            return place is null ? m.Value : m.Groups["run"].Value switch { "" => place, ['R', ..] => "Use " + place, _ => "use " + place };
        });

        return Name().Replace(placed, m => Figures.Contains(m.Value) ? Of(m.Value) : m.Value);
    }

    private static readonly HashSet<string> Figures = [.. FiguresOfMerit.All.Select(f => f.Name)];

    [GeneratedRegex("(?<run>[Rr]un )?'einzel (?<line>[^']+)'")]
    private static partial Regex NamedCommand();

    // A figure in quotation marks is a name somebody may have to type, and is left.
    [GeneratedRegex(@"(?<![\w'""/.])[a-z]+[A-Z]\w*(?![\w'""/])")]
    private static partial Regex Name();

    /// <summary>Advice with a value written as the box beside it takes one, where the engine writes it as the file does.</summary>
    /// <param name="suggestion">The advice, such as <c>add {"value": 28.0134, "unit": "Da"} for nitrogen</c>.</param>
    /// <returns>The same in words: <c>add 28.0134 Da for nitrogen</c>.</returns>
    /// <remarks>The Text tab shows the engine's own, since there it is what is typed.</remarks>
    public static string AsTyped(string suggestion) =>
        Wrapped().Replace(
            WrittenValue().Replace(suggestion, m => m.Groups["value"].Value.Contains("...", StringComparison.Ordinal)
                ? "a value and its unit"
                : (m.Groups["value"].Value.Trim('[', ']') + " " + m.Groups["unit"].Value.Replace("...", "and their unit", StringComparison.Ordinal)).TrimEnd()),
            m => m.Groups["place"] is { Success: true, Value: var place } ? Row(place) is { } row ? $"\"{row}\"" : place : m.Groups["held"].Value);

    [GeneratedRegex("""\{"value": (?<value>\[[^\]]*\]|[^,{}]+)(?:, "unit": "(?<unit>[^"]*)")?\}""")]
    private static partial Regex WrittenValue();

    [GeneratedRegex("""\{"[A-Za-z]+": (?<held>[^{}"]+)\}|(?<![\w/.:\\])(?<place>(?:/[A-Za-z0-9]+)+)""")]
    private static partial Regex Wrapped();

    /// <summary>What is wrong with a model, and where to put it right.</summary>
    /// <param name="error">The refusal.</param>
    /// <returns>A sentence, with the setting after it where there is one, and otherwise the place as the Text tab names one.</returns>
    /// <remarks>
    /// The place used to come first, as <c>/source/position:</c>, before anything somebody who has never opened the text could read. It
    /// is kept, since of two problems that read alike it is what tells which is which.
    /// </remarks>
    public static string Problem(EinzelError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var said = InWindow(error.Constraint).TrimEnd('.');
        var place = error.Path.Trim('/').Replace("/", " / ", StringComparison.Ordinal);

        // A name keeps the letters it is written with, or it is not the name.
        if (said.Split(' ')[0].All(char.IsAsciiLetterLower) && said.Length > 0)
        {
            said = char.ToUpperInvariant(said[0]) + said[1..];
        }

        // A setting is one of the rows beside the picture, which is nearer than the text.
        return said
            + (Row(error.Path) is { } row ? $" (the setting{(row.Contains(',', StringComparison.Ordinal) ? "s" : string.Empty)} \"{row}\")."
                : place.Length > 0 ? $" (in the text: {place})." : ".");
    }

    /// <summary>What the settings list calls a place in the document, or null where it has no row.</summary>
    /// <param name="place">The place, as a refusal gives it: <c>/source/position</c>.</param>
    /// <returns>The row's name, or the three of a vector as <c>start x, y, z</c>.</returns>
    public static string? Row(string place)
    {
        ArgumentNullException.ThrowIfNull(place);

        const string parameters = "/parameters/";

        if (place.StartsWith(parameters, StringComparison.Ordinal))
        {
            return place.IndexOf('/', parameters.Length) < 0 && place.Length > parameters.Length ? Of(place[parameters.Length..]) : null;
        }

        var name = place.Trim('/');

        if (!name.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        return ModelSettings.LabelOf(name) is var one && one != name ? one
            : ModelSettings.LabelOf(name + "/x") is var first && first != name + "/x" && first.EndsWith(" x", StringComparison.Ordinal) ? first + ", y, z"
            : null;
    }

    /// <summary>Why a point of a study has no value, without the code and the place in the file its stored line starts with.</summary>
    /// <param name="stored">The line, as the result holds it.</param>
    /// <returns>What was wrong, and what to do about it.</returns>
    public static string Failure(string stored) =>
        RefusalStart().Replace(stored, string.Empty).Replace(" -- ", " - ", StringComparison.Ordinal);

    // CODE at /place/in/the/file: as EinzelError writes one for a terminal.
    [GeneratedRegex(@"^[A-Z][A-Z0-9_]+ at /\S*: ")]
    private static partial Regex RefusalStart();

    /// <summary>What a setting left out of the model means.</summary>
    /// <param name="setting">Which setting, as the outline names it.</param>
    /// <returns>A word or two, to stand in its empty box.</returns>
    public static string Blank(string setting) => setting switch
    {
        "source/cloud/population" => "as flown",
        "detector/radius" => "no edge",
        _ => "not given",
    };

    /// <summary>The window's heading: which model, and what it has in it.</summary>
    /// <param name="outcome">The scene drawn.</param>
    /// <returns>One line.</returns>
    public static string Heading(ViewportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var electrodes = outcome.ElectrodeCount();

        return Path.GetFileName(outcome.ModelPath) + "   ·   "
            + (electrodes == 0 ? "no electrodes" : Count(electrodes, "electrode"));
    }

    /// <summary>What the picture shows the ions doing.</summary>
    /// <param name="outcome">The scene drawn.</param>
    /// <returns>One sentence.</returns>
    /// <remarks>
    /// A model stepped as a density has no flights, and that is said rather than counted as
    /// none: an instrument that loses every ion and one that computes a cloud would otherwise
    /// read the same. A flight the calculation gave up on is said to be that, and not to be
    /// still in flight, which is what a trap that holds its ions says.
    /// </remarks>
    public static string Picture(ViewportOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (!outcome.ProducesTrajectories)
        {
            return "This model follows a cloud of ions as a density, so there are no single flights to draw.";
        }

        var flown = outcome.Trajectories.Count;

        if (flown == 0)
        {
            return "No ions were drawn.";
        }

        var arrived = outcome.Trajectories.Count(t => t.End == PathEnd.Arrived);
        var lost = outcome.Trajectories.Count(t => t.End == PathEnd.Lost);
        var gaveUp = outcome.Trajectories.Count(t => t.GaveUp);
        var unfinished = flown - arrived - lost - gaveUp;

        if (flown == 1)
        {
            return arrived == 1 ? "The ion reached the detector."
                : lost == 1 ? "The ion was lost: it " + outcome.Trajectories[0].Ended + "."
                : gaveUp == 1 ? "The calculation stopped before the ion's flight was finished, so where its path ends means nothing."
                : "The ion was still in flight when the run ended.";
        }

        if (arrived == flown)
        {
            return $"All {flown} ions drawn reached the detector.";
        }

        return $"Of {flown} ions drawn, {arrived} reached the detector"
            + (lost > 0 ? $", {lost} " + (lost == 1 ? "was" : "were") + " lost" : string.Empty)
            + (unfinished > 0 ? $", {unfinished} " + (unfinished == 1 ? "was" : "were") + " still in flight at the end" : string.Empty)
            + (gaveUp > 0 ? $", and the calculation stopped before {gaveUp} " + (gaveUp == 1 ? "was" : "were") + " finished" : string.Empty)
            + ".";
    }

    /// <summary>A number with its unit, a plain number with none.</summary>
    /// <param name="number">The number, already formatted.</param>
    /// <param name="unit">Its unit; <c>1</c> is how the format writes a plain number.</param>
    /// <returns>The two together.</returns>
    public static string WithUnit(string number, string? unit) =>
        string.IsNullOrWhiteSpace(unit) || unit == "1" ? number : number + " " + unit;

    private static string Count(int n, string what) =>
        string.Create(CultureInfo.InvariantCulture, $"{n} {what}{(n == 1 ? string.Empty : "s")}");

}
