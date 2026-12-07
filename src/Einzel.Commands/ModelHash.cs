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
/// comments or spelling of a number. A text that does not parse has no document to hash, and is
/// hashed as text, which is what it is.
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
            return ModelJson.Write(ModelJson.Parse(text));
        }
        catch (EinzelException)
        {
            return null;
        }
    }
}
