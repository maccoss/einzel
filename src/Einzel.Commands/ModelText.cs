using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>A stretch of a document's text.</summary>
/// <param name="Line">The line it starts on, from 1.</param>
/// <param name="Column">The character of that line, from 1.</param>
/// <param name="Start">The character of the text, from 0.</param>
/// <param name="Length">How many characters it is.</param>
public sealed record TextPlace(int Line, int Column, int Start, int Length);

/// <summary>Something wrong with a model's text, and where.</summary>
/// <param name="Place">Where it is, or null where the document has no such place.</param>
/// <param name="Error">What is wrong.</param>
public sealed record TextProblem(TextPlace? Place, EinzelError Error);

/// <summary>What a model's text comes to.</summary>
/// <param name="Reads">Whether it is a model document at all, and so can be kept.</param>
/// <param name="Problems">What is wrong with it, in the order of the text; none where it validates.</param>
public sealed record TextCheck(bool Reads, IReadOnlyList<TextProblem> Problems)
{
    /// <summary>Whether a run would take it.</summary>
    public bool Valid => Problems.Count == 0;
}

/// <summary>One field a place in a model may have.</summary>
/// <param name="Name">What the document calls it.</param>
/// <param name="Type">What it holds: a number, text, a list, or a block's own name.</param>
/// <param name="Description">What it means.</param>
public sealed record FieldOutline(string Name, string Type, string? Description);

/// <summary>What the format says of one place in a model.</summary>
/// <param name="Path">The place, as errors write it; <c>/</c> for the whole document.</param>
/// <param name="Type">What it holds.</param>
/// <param name="Description">What it means.</param>
/// <param name="Fields">What may be written in it; empty where it holds one value.</param>
public sealed record FieldHelp(string Path, string Type, string? Description, IReadOnlyList<FieldOutline> Fields);

/// <summary>A model as text: where in it an error is, and what the format says of the place under the cursor.</summary>
/// <remarks>
/// <para>
/// An error names its place by JSON Pointer, which a program follows exactly and a person looking at three hundred
/// lines does not. This turns one into the other. It is here and not in the window because both ends of it - what a
/// pointer means and what a field may hold - are knowledge of the format (UI-1).
/// </para>
/// </remarks>
public static partial class ModelText
{
    private static readonly JsonReaderOptions Reading = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static readonly Lazy<JsonObject> Schema = new(() => JsonNode.Parse(ModelSchemaWriter.Write())!.AsObject());

    /// <summary>Judges a model's text without writing it.</summary>
    /// <param name="modelPath">The model it is to become, for the files it names beside it.</param>
    /// <param name="text">The text.</param>
    /// <returns>Whether it reads, and what is wrong with it.</returns>
    public static TextCheck Check(string modelPath, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(text);

        ModelDocument document;

        try
        {
            document = ModelJson.Parse(text);
        }
        catch (EinzelException refused)
        {
            return new TextCheck(Reads: false, [new TextProblem(Stopped(text, refused), Plain(refused.Error))]);
        }

        var errors = ModelValidator.Validate(document, null, Path.GetDirectoryName(Path.GetFullPath(modelPath))).Errors;
        var places = Places(text);

        return new TextCheck(
            Reads: true,
            [.. errors.Select(e => new TextProblem(Nearest(places, text, e.Path), e)).OrderBy(p => p.Place?.Start ?? 0)]);
    }

    /// <summary>Where in the text a path is.</summary>
    /// <param name="text">The document.</param>
    /// <param name="path">A JSON Pointer, as an error gives it.</param>
    /// <returns>The place, or the nearest one above it that is written: a missing field is in the block it is missing from.</returns>
    public static TextPlace? Find(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);

        return Nearest(Places(text), text, path);
    }

    /// <summary>The line each error is on.</summary>
    /// <param name="text">The document.</param>
    /// <param name="errors">What is wrong with it.</param>
    /// <param name="refused">The refusal the one error is from, where the text could not be read.</param>
    internal static IReadOnlyList<int?> Lines(string text, IReadOnlyList<EinzelError> errors, EinzelException? refused = null)
    {
        if (errors.Count == 0)
        {
            return [];
        }

        if (refused is not null)
        {
            return [Stopped(text, refused)?.Line];
        }

        var places = Places(text);

        return [.. errors.Select(e => Nearest(places, text, e.Path)?.Line)];
    }

    /// <summary>The path of what is at a place in the text.</summary>
    /// <param name="text">The document, which need not be finished: what comes after the place is not read.</param>
    /// <param name="at">The character, from 0.</param>
    /// <returns>The path, <c>/</c> for the document itself.</returns>
    public static string At(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);

        at = Math.Clamp(at, 0, text.Length);

        // The innermost value whose text holds the place. One not finished where the text goes wrong is still open.
        return Places(text)
            .Where(p => p.From <= at && at <= p.To)
            .OrderBy(p => p.To - p.From)
            .ThenByDescending(p => p.Path.Length)
            .Select(p => p.Path)
            .FirstOrDefault() is { Length: > 0 } path ? path : "/";
    }

    /// <summary>What the format says of a place in a model.</summary>
    /// <param name="path">The place, with or without the slash in front; empty or <c>/</c> for the whole document.</param>
    /// <returns>What it is and what may be written in it, or null where the format has no such place.</returns>
    public static FieldHelp? Help(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var steps = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Unescaped).ToList();
        JsonObject? at = Schema.Value;
        var description = (string?)at["description"] ?? "The whole model.";

        foreach (var step in steps)
        {
            at = Named(at!);
            at = (at["properties"] as JsonObject)?[step] as JsonObject
                ?? at["additionalProperties"] as JsonObject
                ?? (step.All(char.IsAsciiDigit) ? at["items"] as JsonObject : null);

            if (at is null)
            {
                return null;
            }

            description = (string?)at["description"] ?? (string?)Named(at)["description"];
        }

        var block = Named(at!);
        var holds = block["properties"] as JsonObject
            // A list is described by what goes in it, since that is what somebody adds to it.
            ?? (block["items"] is JsonObject item ? Named(item)["properties"] as JsonObject : null);

        return new FieldHelp(
            "/" + string.Join('/', steps),
            TypeOf(at!),
            Untagged(description),
            holds is null ? [] : [.. holds.Select(f => new FieldOutline(f.Key, TypeOf(f.Value!.AsObject()), Untagged((string?)f.Value["description"])))]);
    }

    /// <summary>A description without the numbers of the requirements it names, which are for whoever writes the format.</summary>
    private static string? Untagged(string? description) =>
        description is null ? null : Tag().Replace(description, string.Empty);

    [GeneratedRegex(@"\s*\([^()]*\b[A-Z]{3,4}-[0-9]+[^()]*\)")]
    private static partial Regex Tag();

    /// <summary>What the format says of the place under a cursor, or of the nearest place above it that it knows.</summary>
    /// <param name="text">The document as it is being typed.</param>
    /// <param name="at">The character the cursor is before, from 0.</param>
    public static FieldHelp HelpAt(string text, int at)
    {
        var path = At(text, at);

        while (path.Length > 1)
        {
            if (Help(path) is { } help)
            {
                return help;
            }

            path = path[..Math.Max(1, path.LastIndexOf('/'))];
        }

        return Help("/")!;
    }

    private static JsonObject Named(JsonObject schema) =>
        (string?)schema["$ref"] is { } to ? Schema.Value["$defs"]![to[(to.LastIndexOf('/') + 1)..]]!.AsObject() : schema;

    private static string TypeOf(JsonObject schema)
    {
        if ((string?)schema["$ref"] is { } to)
        {
            return to[(to.LastIndexOf('/') + 1)..] switch
            {
                "QuantityValue" => "a value and its unit",
                "VectorValue" => "three values and their unit",
                "DirectionValue" => "three numbers",
                _ => "a block",
            };
        }

        if (schema["anyOf"] is not null)
        {
            return "a number or a formula";
        }

        return (string?)schema["type"] switch
        {
            "string" => "text",
            "boolean" => "true or false",
            "integer" => "a whole number",
            "number" => "a number",
            "array" => "a list",
            _ => "a block",
        };
    }

    private readonly record struct Placed(string Path, int From, int To, int Value);

    /// <summary>Every value in the text, with its path, from its name to its end.</summary>
    private static List<Placed> Places(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, Reading);
        var places = new List<Placed>();

        // The blocks being read: each one's path, where it starts, and for a list how many it has had.
        var open = new Stack<(string Path, int From, int Value, bool List, int Count)>();
        string? name = null;
        var named = 0;

        // Characters and not bytes: a place in the window's box is one, and a name may hold any letter.
        var (counted, characters) = (0, 0);

        int Character(long at)
        {
            characters += Encoding.UTF8.GetCharCount(bytes.AsSpan(counted, (int)at - counted));
            counted = (int)at;
            return characters;
        }

        try
        {
            while (reader.Read())
            {
                var start = Character(reader.TokenStartIndex);

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    (name, named) = (reader.GetString(), start);
                    continue;
                }

                if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                {
                    var ended = open.Pop();
                    places.Add(new Placed(ended.Path, ended.From, Character(reader.BytesConsumed), ended.Value));
                    continue;
                }

                var path = string.Empty;

                if (open.Count > 0)
                {
                    var holder = open.Pop();
                    path = holder.Path + "/" + (holder.List ? holder.Count.ToString(CultureInfo.InvariantCulture) : Escaped(name ?? string.Empty));
                    open.Push(holder with { Count = holder.Count + 1 });
                }

                var from = name is null ? start : named;
                name = null;

                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    open.Push((path, from, start, reader.TokenType == JsonTokenType.StartArray, 0));
                }
                else
                {
                    places.Add(new Placed(path, from, Character(reader.BytesConsumed), start));
                }
            }
        }
        catch (JsonException)
        {
            // Being typed. A name with no value yet is a place too: it is the one being asked about. The reader does not
            // give one up until its colon is there, so it is read here.
            if (name is null && open.Count > 0 && !open.Peek().List)
            {
                var from = Character(Math.Max(counted, reader.TokenStartIndex));

                while (from < text.Length && (char.IsWhiteSpace(text[from]) || text[from] is ',' or '{'))
                {
                    from++;
                }

                var ends = from < text.Length && text[from] == '"' ? text.AsSpan(from + 1).IndexOfAny('"', '\n') : -1;

                if (ends > 0 && text[from + 1 + ends] == '"')
                {
                    (name, named) = (text.Substring(from + 1, ends), from);
                }
            }

            if (name is not null && open.Count > 0)
            {
                places.Add(new Placed(open.Peek().Path + "/" + Escaped(name), named, Math.Min(text.Length, named + name.Length + 2), named));
            }
        }

        foreach (var unfinished in open)
        {
            places.Add(new Placed(unfinished.Path, unfinished.From, text.Length, unfinished.Value));
        }

        return places;
    }

    private static TextPlace? Nearest(List<Placed> places, string text, string path)
    {
        for (var at = path.TrimEnd('/'); ; at = at[..at.LastIndexOf('/')])
        {
            var found = places.FindIndex(p => p.Path == at);

            if (found >= 0)
            {
                var place = places[found];

                // The line a value starts on, and as much as is on it: a whole block marked says nothing of where.
                var ends = text.IndexOf('\n', place.From);
                var to = Math.Min(place.To, ends < 0 ? text.Length : ends);

                return Place(text, place.From, Math.Max(1, to - place.From));
            }

            if (at.LastIndexOf('/') < 0)
            {
                return null;
            }
        }
    }

    private static TextPlace Place(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);

        var line = 1 + text.AsSpan(0, start).Count('\n');
        var column = start - (start == 0 ? -1 : text.LastIndexOf('\n', start - 1));

        return new TextPlace(line, column, start, Math.Min(length, text.Length - start));
    }

    /// <summary>Where reading stopped, as the reader counted it.</summary>
    private static TextPlace? Stopped(string text, EinzelException refused)
    {
        // The reader counts to where it stopped, which for a name or a value it could not take is some way into it: there
        // the path is the better answer. In text that is not JSON the count is all there is.
        if (refused.InnerException is not JsonException { LineNumber: { } line, BytePositionInLine: { } into } failure || !ModelJson.IsNotJson(failure))
        {
            return Find(text, refused.Error.Path);
        }

        var start = 0;

        for (var n = 0L; n < line && start < text.Length; n++)
        {
            var next = text.IndexOf('\n', start);
            start = next < 0 ? text.Length : next + 1;
        }

        var end = text.IndexOf('\n', start);
        var written = text[start..(end < 0 ? text.Length : end)];
        var bytes = Encoding.UTF8.GetBytes(written);

        return Place(text, start + Encoding.UTF8.GetCharCount(bytes, 0, (int)Math.Min(into, bytes.Length)), 1);
    }

    /// <summary>The reader's own words without the path and count it ends them with, which the place says better.</summary>
    private static EinzelError Plain(EinzelError error)
    {
        var cut = error.Constraint.IndexOf(" Path: ", StringComparison.Ordinal);

        return cut > 0 ? error with { Constraint = error.Constraint[..cut] } : error;
    }

    private static string Escaped(string name) =>
        name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    private static string Unescaped(string step) =>
        step.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
}
