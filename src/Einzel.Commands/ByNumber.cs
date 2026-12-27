using System.Globalization;

namespace Einzel.Commands;

/// <summary>One of a list said by its number, as <c>#2</c>, or as <c>2</c> where nothing in the list is called that.</summary>
/// <remarks>
/// A name comes before a plain number, so a phase called 1 can be asked for by its name. A window that has to say which of two
/// phases called trap it means has only the number, and a number a third phase might be called says nothing: <c>#2</c> is never a name.
/// </remarks>
internal static class ByNumber
{
    /// <summary>Which of a list is meant by number.</summary>
    /// <param name="said">What was written.</param>
    /// <param name="count">How many there are.</param>
    /// <param name="marked">Whether only the form with the mark counts, which is asked before names are.</param>
    /// <returns>Its place from 0, or null where this is no number of one of them.</returns>
    public static int? Find(string said, int count, bool marked)
    {
        var mark = said.StartsWith('#');

        return (mark || !marked)
            && int.TryParse(mark ? said[1..] : said, NumberStyles.None, CultureInfo.InvariantCulture, out var place)
            && place >= 1 && place <= count
                ? place - 1
                : null;
    }
}
