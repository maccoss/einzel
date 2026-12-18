// legacy-spelling: file
// This file holds the British spellings this platform used before schema 0.33, so that
// documents written then still read. It is the one source file allowed to contain them.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Einzel.Core.Model;

/// <summary>
/// The spellings documents used before schema 0.33, and how they read now.
/// </summary>
/// <remarks>
/// <para>
/// Until schema 0.33 the format, the command line and the stored documents were spelled the
/// British way: <c>centreX</c>, <c>optimise</c>, <c>licence</c>. They are American now. A
/// name changed under a reader is the same event as a field removed, so nothing that could
/// be read before stops being readable: a model that declares a schema version before 0.33
/// may use the old keys, a stored manifest or result is read whichever way it was written,
/// and the old verb and study words still work. Nothing writes the old spellings, and no
/// help or schema lists them.
/// </para>
/// <para>
/// A model that declares 0.33 or later and uses an old key is refused, as any property the
/// format does not have is, and the refusal names the new spelling. Otherwise the old
/// spellings would go on being written into new documents.
/// </para>
/// </remarks>
public static class LegacySpelling
{
    /// <summary>The first schema version whose keys are spelled the American way.</summary>
    public const string FirstAmericanVersion = "0.33";

    /// <summary>The old spelling of the <c>optimize</c> verb, still accepted.</summary>
    public const string OptimizeVerb = "optimise";

    /// <summary>The old spelling of a study's <c>maximize</c>, still accepted.</summary>
    public const string Maximize = "maximise";

    /// <summary>The old spelling of a study's <c>minimize</c>, still accepted.</summary>
    public const string Minimize = "minimise";

    /// <summary>
    /// Model keys as they were spelled before 0.33, with what each is now. Two words were
    /// also changed that are vocabulary and not spelling, and one of them was a value: see
    /// <see cref="ModelValues"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ModelKeys { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["centreX"] = "centerX",
            ["centreY"] = "centerY",
            ["centreZ"] = "centerZ",
            ["tiltCentreX"] = "tiltCenterX",
            ["tiltCentreZ"] = "tiltCenterZ",
            ["centre"] = "center",
        };

    /// <summary>
    /// Model values as they were spelled before 0.33, by the key they are values of, with
    /// what each is now. A round electrode's shape was the one.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ModelValues { get; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["shape"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["disc"] = "disk" },
        };

    /// <summary>
    /// Keys of documents this platform stores or reads besides a model (a run manifest, a
    /// result, an extension's manifest) as they were spelled, with what each is now.
    /// </summary>
    public static IReadOnlyDictionary<string, string> StoredKeys { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["solverBehaviourVersion"] = "solverBehaviorVersion",
            ["normalisedEmittanceMmMrad"] = "normalizedEmittanceMmMrad",
            ["densityPerCubicMetre"] = "densityPerCubicMeter",
            ["peakDensityPerCubicMetre"] = "peakDensityPerCubicMeter",
            ["driftDistanceMetres"] = "driftDistanceMeters",
            ["licence"] = "license",
        };

    /// <summary>
    /// Objects whose keys are names the author chose (a parameter called <c>centre</c> is a
    /// parameter, not a misspelled key), so their keys are never renamed.
    /// </summary>
    private static readonly HashSet<string> NamedByTheAuthor =
        new(StringComparer.Ordinal) { "parameters", "set", "ramp" };

    /// <summary>The present spelling of a model key that was spelled otherwise before 0.33.</summary>
    /// <param name="key">A property name.</param>
    /// <returns>The present spelling, or null if the key was never one of the old ones.</returns>
    public static string? ModelKeyNow(string key) =>
        ModelKeys.TryGetValue(key, out var now) ? now : null;

    /// <summary>The present spelling of a model value that was spelled otherwise before 0.33.</summary>
    /// <param name="key">The property the value is a value of.</param>
    /// <param name="value">The value as written.</param>
    /// <returns>The present spelling, or null if the value was never one of the old ones.</returns>
    public static string? ModelValueNow(string key, string? value) =>
        value is not null && ModelValues.TryGetValue(key, out var values) && values.TryGetValue(value, out var now)
            ? now
            : null;

    /// <summary>What a refusal says of a value spelled the way it was before 0.33.</summary>
    /// <param name="was">The value as written.</param>
    /// <param name="now">Its present spelling.</param>
    /// <returns>A sentence for an error's suggestion.</returns>
    public static string RespelledValueAdvice(string was, string now) =>
        $"'{was}' is spelled '{now}' from schema {FirstAmericanVersion} on. Write it that way, or declare "
        + "the schema version the document was written for; a document that declares an earlier "
        + "version is still read with the old spelling";

    /// <summary>
    /// A model document's text with its old keys respelled, if it declares a schema version
    /// from before 0.33. Any other text is returned as it came.
    /// </summary>
    /// <param name="json">The document text.</param>
    /// <returns>Text the present reader takes, or <paramref name="json"/> itself.</returns>
    /// <remarks>
    /// The text is returned untouched unless one of the old keys appears in it, so a document
    /// in the present spelling is parsed exactly once, by the reader, and its errors are the
    /// reader's own. Text that does not parse is returned as it came for the same reason.
    /// </remarks>
    public static string ModelText(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (!Mentions(json, ModelKeys) && !MentionsValue(json))
        {
            return json;
        }

        if (Parse(json) is not JsonObject root
            || root["schemaVersion"] is not JsonValue declared
            || !declared.TryGetValue<string>(out var version)
            || !IsBeforeAmerican(version))
        {
            return json;
        }

        return Respell(root, ModelKeys, isNamedByTheAuthor: false, ModelValues).ToJsonString();
    }

    /// <summary>
    /// A stored document's text (a manifest, a result, an extension's manifest) with its old
    /// keys respelled. Text with none is returned as it came.
    /// </summary>
    /// <param name="json">The document text.</param>
    /// <returns>Text the present reader takes, or <paramref name="json"/> itself.</returns>
    public static string StoredText(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (!Mentions(json, StoredKeys) || Parse(json) is not { } root)
        {
            return json;
        }

        return Respell(root, StoredKeys, isNamedByTheAuthor: false).ToJsonString();
    }

    /// <summary>Whether a declared schema version is one whose keys were spelled the old way.</summary>
    /// <param name="version">The declared version.</param>
    /// <returns>True for a version this build reads that comes before 0.33.</returns>
    public static bool IsBeforeAmerican(string? version)
    {
        var versions = ModelSchema.SupportedVersions;
        var first = IndexOf(versions, FirstAmericanVersion);
        var declared = version is null ? -1 : IndexOf(versions, version);

        return declared >= 0 && declared < first;
    }

    private static int IndexOf(IReadOnlyList<string> versions, string version)
    {
        for (var i = 0; i < versions.Count; i++)
        {
            if (string.Equals(versions[i], version, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Mentions(string json, IReadOnlyDictionary<string, string> keys)
    {
        foreach (var key in keys.Keys)
        {
            if (json.Contains("\"" + key + "\"", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MentionsValue(string json)
    {
        foreach (var values in ModelValues.Values)
        {
            foreach (var value in values.Keys)
            {
                if (json.Contains("\"" + value + "\"", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(
                json,
                documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A copy of a node with every old key respelled, except the keys of objects whose keys
    /// are the author's own names. A key present in both spellings is left as it is, so the
    /// reader refuses the old one by name.
    /// </summary>
    private static JsonNode Respell(
        JsonNode node,
        IReadOnlyDictionary<string, string> keys,
        bool isNamedByTheAuthor,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? values = null)
    {
        switch (node)
        {
            case JsonObject source:
                var copy = new JsonObject();

                foreach (var (name, value) in source)
                {
                    var now = !isNamedByTheAuthor
                        && keys.TryGetValue(name, out var respelled)
                        && !source.ContainsKey(respelled)
                            ? respelled
                            : name;

                    // A value of one of the keys whose values were respelled, where the key
                    // is the format's and not a name the author chose.
                    if (!isNamedByTheAuthor
                        && values is not null
                        && value is JsonValue written
                        && written.TryGetValue<string>(out var text)
                        && values.TryGetValue(name, out var respellings)
                        && respellings.TryGetValue(text, out var valueNow))
                    {
                        copy[now] = valueNow;
                        continue;
                    }

                    copy[now] = value is null
                        ? null
                        : Respell(value, keys, !isNamedByTheAuthor && NamedByTheAuthor.Contains(name), values);
                }

                return copy;

            case JsonArray items:
                var array = new JsonArray();

                foreach (var item in items)
                {
                    array.Add(item is null ? null : Respell(item, keys, isNamedByTheAuthor: false, values));
                }

                return array;

            default:
                return node.DeepClone();
        }
    }
}
