namespace Einzel.Shell.Presentation;

/// <summary>Finds the entry of a list that starts with what is being typed.</summary>
/// <remarks>
/// A scan can vary some forty settings, and the ion's come after every one of the instrument's: without this the only ways to m/z are
/// a scroll bar and nineteen presses of an arrow.
/// </remarks>
public sealed class TypeAhead
{
    /// <summary>How long after a letter another still goes with it.</summary>
    public static readonly TimeSpan Together = TimeSpan.FromSeconds(1.0);

    private object? _list;
    private string _typed = string.Empty;
    private DateTime _last;

    /// <summary>The entry to go to once something more is typed.</summary>
    /// <param name="list">The list it is typed in; what was typed in another does not go with it.</param>
    /// <param name="entries">What its entries say, in order.</param>
    /// <param name="selected">The one selected, or less than zero for none.</param>
    /// <param name="typed">What was typed just now.</param>
    /// <param name="now">When.</param>
    /// <returns>Its place, or null where none fits.</returns>
    /// <remarks>
    /// The one that starts with all of it comes first, and then one with a later word that does, so "radius" finds "bore radius". One
    /// letter goes to the next entry with it after the selected one, as lists do everywhere.
    /// </remarks>
    public int? Next(object list, IReadOnlyList<string> entries, int selected, string typed, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(typed);

        var goesOn = ReferenceEquals(list, _list) && now - _last <= Together;

        (_list, _last) = (list, now);
        _typed = goesOn ? _typed + typed : typed.TrimStart();

        if (_typed.Length == 0)
        {
            return null;
        }

        var letter = _typed.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(_typed[0]));

        return (_typed.Length > 1 ? Find(entries, _typed, 0) : null) ?? (letter ? Find(entries, _typed[..1], selected + 1) : null);
    }

    private static int? Find(IReadOnlyList<string> entries, string wanted, int from)
    {
        // Round from the one after the selected, so that the last goes on to the first.
        var order = Enumerable.Range(0, entries.Count).Select(i => (i + Math.Max(0, from)) % entries.Count).ToList();

        return order.Where(i => entries[i].StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
            .Concat(order.Where(i => entries[i].Contains(" " + wanted, StringComparison.OrdinalIgnoreCase)))
            .Select(i => (int?)i).FirstOrDefault();
    }
}
