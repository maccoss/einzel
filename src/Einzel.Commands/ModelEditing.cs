using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

using static Einzel.Commands.Refusal;

namespace Einzel.Commands;

/// <summary>What every change to a model says of itself, whatever part of the model it was to.</summary>
public interface IEditOutcome
{
    /// <summary>The model document.</summary>
    string ModelPath { get; }

    /// <summary>Whether the change can stand. False where it would leave a valid model invalid.</summary>
    bool Applied { get; }

    /// <summary>What changed, a line each.</summary>
    IReadOnlyList<string> Changed { get; }

    /// <summary>Why it was not applied, or what was wrong with the model before it.</summary>
    IReadOnlyList<EinzelError> Errors { get; }
}

/// <summary>What a change to a named part of a model would do, or did: an ion, a recording plane, a parameter.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="Action">What was asked, such as add, rename or remove.</param>
/// <param name="Name">What it is called, after the change.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed, a line each.</param>
/// <param name="Errors">Why it was not applied, or what was wrong with the model before it.</param>
public sealed record NamedEditOutcome(
    string ModelPath, string Action, string Name, bool Applied, IReadOnlyList<string> Changed, IReadOnlyList<EinzelError> Errors) : IEditOutcome;

/// <summary>A refusal of what a flag asked for, in the one shape (AGT-3) the editing commands give it.</summary>
internal static class Refusal
{
    /// <summary>What to throw where a value given does not fit the model.</summary>
    /// <param name="flag">The flag, or a path in the document where it starts with a slash.</param>
    /// <param name="constraint">What is wrong.</param>
    /// <param name="suggestion">What to do about it.</param>
    /// <returns>The exception.</returns>
    internal static EinzelException Refused(string flag, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = flag.StartsWith('/') ? flag : FlagPath.Of(flag),
        Constraint = constraint,
        Suggestion = suggestion,
    });
}

/// <summary>A model document being changed: what it holds, what it was, and what has been done to it so far.</summary>
/// <remarks>
/// A change that would leave a valid model invalid is not applied, and one to a model that was invalid already is, since it
/// may be a step toward mending it. That rule is here once, for every command that edits a part of a model.
/// </remarks>
internal abstract class ModelEditing
{
    private readonly List<string> _changed = [];

    /// <summary>Reads a model to change it.</summary>
    /// <param name="modelPath">The model document.</param>
    protected ModelEditing(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        ModelPath = Path.GetFullPath(modelPath);
        Document = ModelJson.Parse(File.ReadAllText(ModelPath));
        Before = ModelValidator.Validate(Document, null, Path.GetDirectoryName(ModelPath));
        Root = JsonNode.Parse(ModelJson.Write(Document))!.AsObject();
    }

    /// <summary>The file.</summary>
    public string ModelPath { get; }

    /// <summary>The document as it was read.</summary>
    protected ModelDocument Document { get; }

    /// <summary>What the model came to before the change.</summary>
    protected ModelValidation Before { get; }

    /// <summary>The document as it is being changed.</summary>
    protected JsonObject Root { get; }

    /// <summary>Notes something that changed.</summary>
    /// <param name="line">What, in a line.</param>
    public void Say(string line) => _changed.Add(line);

    /// <summary>The document as it would be, and whether the change can stand.</summary>
    /// <returns>Its text, what changed where it can stand, and what is wrong with it.</returns>
    protected (string Text, bool Applied, IReadOnlyList<string> Changed, IReadOnlyList<EinzelError> Errors) Finished()
    {
        var document = ModelJson.Parse(Root.ToJsonString());
        var after = ModelValidator.Validate(document, null, Path.GetDirectoryName(ModelPath));
        var applied = after.IsValid || !Before.IsValid;

        return (ModelJson.Write(document), applied, applied ? _changed : [], after.Errors);
    }
}

/// <summary>A model's list of things that each have a name, being changed: its kinds of ion, or its recording planes.</summary>
/// <param name="modelPath">The model document.</param>
/// <param name="noun">What one is called, which is also the flag that says which.</param>
/// <param name="article">The word before <paramref name="noun"/>.</param>
/// <param name="named">Why each needs a name.</param>
internal abstract class NamedListEditing(string modelPath, string noun, string article, string named) : ModelEditing(modelPath)
{
    /// <summary>The list, in the document.</summary>
    public abstract JsonArray Items { get; }

    /// <summary>What to say where there is nothing in the list to find.</summary>
    protected abstract EinzelException NoneOf(string which);

    /// <summary>What one is called: its name, or its number where it has none.</summary>
    /// <param name="at">Its place, from 0.</param>
    /// <returns>The name.</returns>
    public string NameAt(int at) => NameOf((string?)Items[at]?["name"], noun, at);

    /// <summary>What one of a list is called.</summary>
    /// <param name="name">The name it was given, or null.</param>
    /// <param name="noun">What one is called.</param>
    /// <param name="at">Its place, from 0.</param>
    /// <returns>The name.</returns>
    public static string NameOf(string? name, string noun, int at) =>
        string.IsNullOrWhiteSpace(name) ? string.Create(CultureInfo.InvariantCulture, $"{noun} {at + 1}") : name;

    /// <summary>A name for another, which none has.</summary>
    /// <returns>The name.</returns>
    public string Unused() => Enumerable.Range(Items.Count + 1, Items.Count + 1)
        .Select(n => string.Create(CultureInfo.InvariantCulture, $"{noun} {n}")).First(n => !Taken(n));

    /// <summary>Refuses a name that is blank or that another has.</summary>
    /// <param name="name">The name.</param>
    /// <param name="but">The place of the one it is for, from 0, or null for one that is not in the list yet.</param>
    public void Free(string name, int? but = null)
    {
        if (string.IsNullOrWhiteSpace(name) || Taken(name, but))
        {
            throw Refused(
                "name",
                string.IsNullOrWhiteSpace(name) ? named : $"the model has {article} {noun} called '{name}' already",
                "give this one another name");
        }
    }

    /// <summary>Gives one another name.</summary>
    /// <param name="which">Which, by name or by number from 1.</param>
    /// <param name="name">The new name.</param>
    /// <returns>The document as it would be, and what changed.</returns>
    public (string Text, NamedEditOutcome Outcome) Rename(string which, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var at = Find(which);
        var was = NameAt(at);

        // By what is written, not by what it goes by: one with a blank name may be given the name it goes by.
        if (name != (string?)Items[at]!["name"])
        {
            Free(name, at);
            Items[at]!["name"] = name;
            Say($"called {was} {name}");
        }

        return Finish("rename", name);
    }

    /// <summary>Takes one out of the list.</summary>
    /// <param name="which">Which, by name or by number from 1.</param>
    /// <returns>What it was called.</returns>
    public string TakeOut(string which)
    {
        var at = Find(which);
        var name = NameAt(at);

        Items.RemoveAt(at);
        Say($"removed {name}");

        return name;
    }

    /// <summary>The document as it would be, and what changed.</summary>
    /// <param name="action">What was asked.</param>
    /// <param name="name">What it is called.</param>
    /// <returns>The document, and the outcome.</returns>
    public virtual (string Text, NamedEditOutcome Outcome) Finish(string action, string name)
    {
        var (text, applied, changed, errors) = Finished();

        return (text, new NamedEditOutcome(ModelPath, action, name, applied, changed, errors));
    }

    private bool Taken(string name, int? but = null) => Enumerable.Range(0, Items.Count).Any(i => i != but && NameAt(i) == name);

    private int Find(string which)
    {
        ArgumentNullException.ThrowIfNull(which);

        if (ByNumber.Find(which, Items.Count, marked: true) is { } said)
        {
            return said;
        }

        var called = Enumerable.Range(0, Items.Count).Where(i => NameAt(i) == which).ToList();

        if (called.Count == 1)
        {
            return called[0];
        }

        if (ByNumber.Find(which, Items.Count, marked: false) is { } place)
        {
            return place;
        }

        throw Items.Count == 0
            ? NoneOf(which)
            : Refused(
                noun,
                called.Count == 0 ? $"the model has no {noun} called '{which}'" : $"{called.Count} {noun}s are called '{which}'",
                "it has " + string.Join(", ", Enumerable.Range(0, Items.Count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i + 1} {NameAt(i)}"))));
    }
}
