using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Einzel.Core.Errors;
using Einzel.Core.Model;

namespace Einzel.Io;

/// <summary>
/// Reads and writes model documents as JSON.
/// </summary>
/// <remarks>
/// <para>
/// AGT-1 requires the model to be declarative, schema-validated, diffable JSON.
/// The serializer settings here serve the "diffable" half: indented output,
/// camel-case names, and property order fixed by declaration order, so that two
/// models differing in one parameter differ in one line.
/// </para>
/// <para>
/// Deserialization failures are translated into AGT-3 error objects. A raw
/// <see cref="JsonException"/> names a .NET type and a byte offset, which is
/// useless to an agent; the translated form names a JSON Pointer and says what
/// was expected.
/// </para>
/// <para>
/// <strong>An unrecognized property is an error, not something to ignore.</strong>
/// This is the same rule as requiring a unit on every quantity, applied to the key
/// instead of the value, and for the same reason: section 5's whole argument is
/// that an agent building from prose is the actor most likely to introduce a
/// mistake, and a misspelled field name that is silently dropped is the purest
/// form of the section 22 headline risk. The model validates, solves, runs, and
/// answers a different question from the one the document appears to ask.
/// </para>
/// <para>
/// It was found by writing the example corpus. A cloud declaring
/// <c>transverseWidth</c> instead of <c>transverseSpread</c> parsed cleanly, gave
/// a packet with no spatial extent, and produced an emittance of 7.1e-8 um where
/// the closed form says 1.798 - a plausible number, from a model that read as
/// though it said something else.
/// </para>
/// </remarks>
public static class ModelJson
{
    /// <summary>The serializer options used for every model document.</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        NewLine = "\n",
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Skip,

        // A property the format does not have is a mistake worth stopping for. See
        // the remarks above: the alternative is a model that validates and answers
        // a question nobody asked.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Parses a model document.</summary>
    /// <param name="json">The document text.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="EinzelException">The text is not a valid model document.</exception>
    public static ModelDocument Parse(string json)
    {
        try
        {
            var document = JsonSerializer.Deserialize<ModelDocument>(LegacySpelling.ModelText(json), Options);

            if (document is null)
            {
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = "/",
                    Constraint = "a model document must be a JSON object",
                    Suggestion = "the file appears to contain only 'null'",
                });
            }

            return document;
        }
        catch (JsonException failure)
        {
            var unmapped = failure.Message.Contains(
                "could not be mapped", StringComparison.OrdinalIgnoreCase);

            // A key spelled the way it was before 0.33, in a document that declares 0.33 or
            // later: say what it is called now instead of sending the reader to the schema.
            var respelled = unmapped ? RespelledKeyIn(failure.Message) : null;

            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = PointerFrom(failure.Path),
                Constraint = (unmapped ? Unknown(failure) : null)?.Constraint ?? failure.Message,
                Suggestion = respelled is not null
                    ? respelled
                    : unmapped
                    ? (Unknown(failure)?.Instead ?? string.Empty)
                        + "this property is not part of the model format. Check the spelling against "
                        + "'einzel schema', which is generated from the document types and so "
                        + "cannot be out of date. An unrecognized property is refused rather than "
                        + "ignored, because a misspelled field that is silently dropped gives a "
                        + "model that validates and answers a different question"
                    : "check that quantities are written as {\"value\": ..., \"unit\": \"...\"}",
            }, failure);
        }
    }

    /// <summary>What is wrong with a name the format does not have, and the name it may have been meant for.</summary>
    /// <remarks>
    /// The reader's own words name a .NET type, which is nothing a model's author has seen. What the block may have is
    /// read from that type, so it cannot fall behind the format.
    /// </remarks>
    private static (string Constraint, string? Instead)? Unknown(JsonException failure)
    {
        // "The JSON property 'x' could not be mapped to any .NET member contained in type 'Einzel.Core.Model.Y'."
        var said = failure.Message.Split('\'');

        if (said.Length < 4 || typeof(ModelDocument).Assembly.GetType(said[3]) is not { } block)
        {
            return null;
        }

        var written = said[1];
        var pointer = PointerFrom(failure.Path);
        var holder = pointer.LastIndexOf('/') > 0 ? pointer[..pointer.LastIndexOf('/')] : "/";
        var names = block.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.CanWrite)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .ToList();

        var nearest = names.OrderBy(n => Edits(written, n)).ThenBy(n => n, StringComparer.Ordinal).FirstOrDefault();

        return (
            $"there is no '{written}' in {(holder == "/" ? "a model" : holder)}",
            nearest is not null && Edits(written, nearest) <= Math.Max(2, written.Length / 3)
                ? $"did you mean '{nearest}'? "
                : $"what may be there is {string.Join(", ", names)}; ");
    }

    /// <summary>How many letters have to be put in, taken out or changed to make one name the other, capitals aside.</summary>
    private static int Edits(string from, string to)
    {
        var row = Enumerable.Range(0, to.Length + 1).ToArray();

        for (var i = 1; i <= from.Length; i++)
        {
            var corner = row[0];
            row[0] = i;

            for (var j = 1; j <= to.Length; j++)
            {
                var same = char.ToUpperInvariant(from[i - 1]) == char.ToUpperInvariant(to[j - 1]);
                (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (same ? 0 : 1)));
            }
        }

        return row[^1];
    }

    /// <summary>
    /// What to say when the property a reader could not place is one the format had under
    /// another spelling before schema 0.33, or null when it is not.
    /// </summary>
    private static string? RespelledKeyIn(string message)
    {
        var open = message.IndexOf('\'', StringComparison.Ordinal);
        var close = open < 0 ? -1 : message.IndexOf('\'', open + 1);

        if (close < 0)
        {
            return null;
        }

        var key = message[(open + 1)..close];

        return LegacySpelling.ModelKeyNow(key) is { } now
            ? $"'{key}' is spelled '{now}' from schema {LegacySpelling.FirstAmericanVersion} on. "
                + "Write it that way, or declare the schema version the document was written for; "
                + "a document that declares an earlier version is still read with the old spelling"
            : null;
    }

    /// <summary>Serializes a model document.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The document text, newline terminated.</returns>
    public static string Write(ModelDocument document) =>
        JsonSerializer.Serialize(document, Options) + "\n";

    /// <summary>
    /// Converts a System.Text.Json path such as <c>$.source.position</c> into the
    /// JSON Pointer form AGT-3 uses.
    /// </summary>
    private static string PointerFrom(string? jsonPath)
    {
        if (string.IsNullOrEmpty(jsonPath) || jsonPath == "$")
        {
            return "/";
        }

        var pointer = jsonPath
            .Replace("$", string.Empty, StringComparison.Ordinal)
            .Replace('.', '/')
            .Replace("[", "/", StringComparison.Ordinal)
            .Replace("]", string.Empty, StringComparison.Ordinal);

        return pointer.StartsWith('/') ? pointer : "/" + pointer;
    }
}
