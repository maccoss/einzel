using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Io;
using Einzel.Project;

namespace Einzel.Commands;

/// <summary>
/// The hash a run manifest records for its model: of the document, not of how it was typed.
/// </summary>
/// <remarks>
/// <para>
/// PRJ-3 makes the model hash what decides whether a stored result is still about the model on
/// disk, and it was a hash of the file's text. So rewriting a document without changing what it
/// says made every result about it read as drifted: <c>einzel outline --set</c> writes the
/// model back in the model writer's own layout, and setting a parameter and setting it back -
/// or reformatting the file, or writing <c>0.001</c> as <c>1e-3</c> - left a document whose every
/// number was the one the results were computed from and whose hash was not.
/// </para>
/// <para>
/// So the hash is of the document as the model writer writes it once parsed: two texts that
/// parse to the same document hash the same, whatever their spacing, key order, line endings,
/// comments or spelling of a number. The writer keeps a dictionary in the order it was read, so
/// the keys of every object are then sorted - the order of the entries under <c>parameters</c>,
/// or of a phase's <c>set</c>, means nothing - while arrays keep theirs, because the order of the
/// electrodes does. A text that does not parse, or that the writer refuses (a number like
/// <c>1e400</c>, which validation then reports), has no document to hash and is hashed as text,
/// which is what it is.
/// </para>
/// <para>
/// <b>The hash depends on this build's model writer.</b> A release that changes what the writer
/// writes for an unchanged document - a new property with a default - changes the hash, and
/// <c>verify</c> then calls results about that document stale. That is the safe direction: a
/// result reads as needing a re-run, never as current when it is not.
/// </para>
/// <para>
/// <b>Manifests written before this hash its raw text</b>, and <see cref="Matches"/> accepts
/// either, so they do not all read as drifted once: the raw hash still equals what it recorded
/// for exactly as long as the file is unchanged, which is exactly when the result is current.
/// </para>
/// </remarks>
public static class ModelHash
{
    /// <summary>The hash of a model document's text, as a manifest records it.</summary>
    /// <param name="text">The document text.</param>
    /// <returns>The hash, as <c>sha256:</c> followed by 64 lowercase hex characters.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static string Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return ContentHash.OfText(Canonical(text) ?? text);
    }

    /// <summary>Whether a recorded hash is of this text's model.</summary>
    /// <param name="recorded">The hash a manifest recorded.</param>
    /// <param name="text">The document text as it is now.</param>
    /// <returns>
    /// True when <paramref name="recorded"/> is this text's <see cref="Of"/>, or the hash of the
    /// text itself - which is what manifests recorded before the hash was of the document.
    /// </returns>
    public static bool Matches(string? recorded, string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return recorded is not null
            && (string.Equals(recorded, Of(text), StringComparison.Ordinal)
                || string.Equals(recorded, ContentHash.OfText(text), StringComparison.Ordinal));
    }

    private static string? Canonical(string text)
    {
        try
        {
            return Sorted(JsonNode.Parse(ModelJson.Write(ModelJson.Parse(text))))?.ToJsonString();
        }
        catch (Exception failure) when (failure is EinzelException or ArgumentException or JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private static JsonNode? Sorted(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject value:
            {
                var sorted = new JsonObject();

                foreach (var (key, child) in value.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToList())
                {
                    value.Remove(key);
                    sorted[key] = Sorted(child);
                }

                return sorted;
            }

            case JsonArray items:
            {
                var copy = new JsonArray();

                foreach (var child in items.ToList())
                {
                    items.Remove(child);
                    copy.Add(Sorted(child));
                }

                return copy;
            }

            default:
                return node;
        }
    }
}
