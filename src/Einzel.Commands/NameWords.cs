using System.Text.RegularExpressions;

namespace Einzel.Commands;

/// <summary>A name as a document writes it, said in words.</summary>
/// <remarks>In the window and on a figure alike, so that a figure's axis is called what the box beside it is.</remarks>
public static partial class NameWords
{
    /// <summary>A parameter's, a setting's or a figure's name in words.</summary>
    /// <param name="name">The name as the document writes it, such as <c>boreRadius</c>.</param>
    /// <returns>The same words apart, <c>bore radius</c>; or a setting's label.</returns>
    /// <remarks>
    /// A word that is a symbol keeps its capitals: <c>mirrorU1</c> is "mirror U1", because the letter is the name of something. So does a
    /// capital from outside the Latin alphabet, as in <c>Δt</c>. Capitals that end a name are one word: <c>rodRF</c> is "rod RF".
    /// </remarks>
    public static string Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (ModelSettings.Is(name))
        {
            return ModelSettings.LabelOf(name);
        }

        // These are magnitudes, and are never less than zero: "focusing C1" on an axis had somebody look for where it crosses it.
        if (Coefficient().Match(name) is { Success: true } coefficient)
        {
            return $"focusing |{coefficient.Groups[1].Value}|";
        }

        var words = string.Join(' ', Word().Matches(name).Select(m =>
            m.Value.Length > 1 && char.IsAscii(m.Value[0]) && m.Value.Skip(1).Any(char.IsLower)
                ? m.Value.ToLowerInvariant()
                : m.Value));

        // A name with no letter or digit in it is still the name.
        return words.Length > 0 ? words : name;
    }

    [GeneratedRegex("^focusing(C[1-3])$")]
    private static partial Regex Coefficient();

    // A run of capitals before a capitalized word (DCVolts is DC, Volts) or before none (rodRF is rod, RF), a capital with
    // the digits or lower-case letters after it, or a run of anything that is not a capital or a gap.
    [GeneratedRegex(@"\p{Lu}+(?=\p{Lu}\p{Ll})|\p{Lu}{2,}\p{Nd}*(?!\p{Ll})|\p{Lu}[\p{Ll}\p{Nd}]*|[^\p{Lu}_\s]+")]
    private static partial Regex Word();
}
