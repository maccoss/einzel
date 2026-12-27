using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>One thing the start page offers.</summary>
/// <param name="Title">What it is called.</param>
/// <param name="What">One sentence on what it is, or where it is.</param>
/// <param name="Key">The template's name, or the model's path.</param>
public sealed record StartEntry(string Title, string What, string Key);

/// <summary>What a window with no model open offers instead of a blank page.</summary>
/// <remarks>
/// The models opened last, and an instrument of each shipped kind to start from. The menu under
/// New... has the same instruments, for once a model is open; nothing said what they were until
/// it was pointed at, and an empty white window said nothing at all.
/// </remarks>
public static class StartPage
{
    /// <summary>The shipped instruments, each with the first sentence of what it is.</summary>
    /// <param name="templates">The catalog's templates.</param>
    /// <returns>One entry each, in the catalog's order.</returns>
    public static IReadOnlyList<StartEntry> Instruments(IEnumerable<CatalogEntry> templates) => Entries(templates, empty: false);

    /// <summary>The boxes an instrument of one's own is built in, each with the first sentence of what it is for.</summary>
    /// <param name="templates">The catalog's templates.</param>
    /// <returns>One entry each, in the catalog's order.</returns>
    public static IReadOnlyList<StartEntry> Boxes(IEnumerable<CatalogEntry> templates) => Entries(templates, empty: true);

    /// <summary>Whether a template is a box to build in and not an instrument, which its name says.</summary>
    /// <param name="template">The template's name.</param>
    /// <returns>True for a box.</returns>
    public static bool IsBox(string template)
    {
        ArgumentNullException.ThrowIfNull(template);

        return template.StartsWith("empty-", StringComparison.Ordinal);
    }

    private static List<StartEntry> Entries(IEnumerable<CatalogEntry> templates, bool empty)
    {
        ArgumentNullException.ThrowIfNull(templates);

        return [.. templates.Where(t => IsBox(t.Name) == empty).Select(t => new StartEntry(
            t.Name.Replace('-', ' '), FirstSentence(t.Description ?? string.Empty), t.Name))];
    }

    /// <summary>Finds which of the models opened last are still there, and offers each as it answers.</summary>
    /// <param name="paths">Their paths, latest first.</param>
    /// <param name="offer">
    /// Given the entries found so far, latest first, each time there is one more; called where this
    /// was called from.
    /// </param>
    /// <param name="exists">Whether a file is there; the file system's own answer when absent.</param>
    /// <returns>When every path has answered, which one on a server out of reach may not do for a long time.</returns>
    /// <remarks>
    /// <b>In the background, each on its own.</b> Whether a file on a server that cannot be reached
    /// is there is a question Windows may take many seconds over. Asked one after another on the
    /// window's thread before it opened, six of them kept the window from appearing at all.
    /// </remarks>
    public static async Task FindRecentAsync(
        IReadOnlyList<string> paths, Action<IReadOnlyList<StartEntry>> offer, Func<string, bool>? exists = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(offer);

        var there = new bool[paths.Count];
        var asked = paths
            .Select((path, i) => Task.Run(() => (Index: i, There: (exists ?? File.Exists)(path))))
            .ToList();

        while (asked.Count > 0)
        {
            var answered = await Task.WhenAny(asked).ConfigureAwait(true);
            asked.Remove(answered);

            var (index, found) = await answered.ConfigureAwait(true);

            if (found)
            {
                there[index] = true;
                offer([.. paths.Where((_, i) => there[i]).Select(p => new StartEntry(
                    Path.GetFileNameWithoutExtension(p), Path.GetDirectoryName(p) ?? string.Empty, p))]);
            }
        }
    }

    /// <summary>A description up to the end of its first sentence, or of its first clause where that is long.</summary>
    /// <param name="text">The description.</param>
    /// <returns>Enough to tell one instrument from another.</returns>
    public static string FirstSentence(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        const int Long = 140;

        // A period ends a sentence where a capital follows it, so "e.g. 0.5 mm" and "et al." do not.
        for (var i = 1; i + 2 < text.Length; i++)
        {
            if (text[i] == '.' && text[i + 1] == ' ' && char.IsUpper(text[i + 2]) && !char.IsUpper(text[i - 1]))
            {
                text = text[..(i + 1)];
                break;
            }
        }

        if (text.Length <= Long)
        {
            return text;
        }

        var clause = text.LastIndexOfAny([':', ';', ','], Long);

        return clause > 40 ? text[..clause] + "." : text[..text.LastIndexOf(' ', Long)] + "...";
    }
}

/// <summary>The models opened last, kept between sessions.</summary>
/// <param name="file">The file they are kept in, a path to a line.</param>
/// <remarks>
/// A convenience and nothing more, so a list that cannot be read is an empty one and a list that
/// cannot be written is not written: neither may stop a model from opening.
/// </remarks>
public sealed class RecentModels(string file)
{
    /// <summary>How many are kept.</summary>
    public const int Kept = 6;

    /// <summary>The list of the person at this machine.</summary>
    public static RecentModels OfThisUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Einzel", "recent-models.txt"));

    /// <summary>Their paths, latest first.</summary>
    public IReadOnlyList<string> Paths
    {
        get
        {
            try
            {
                return File.Exists(file)
                    ? [.. File.ReadAllLines(file).Where(l => !string.IsNullOrWhiteSpace(l)).Take(Kept)]
                    : [];
            }
            catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    /// <summary>Puts a model at the head of the list.</summary>
    /// <param name="path">The model that was opened.</param>
    public void Opened(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var full = Path.GetFullPath(path);
        var same = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            File.WriteAllLines(file, Paths.Where(p => !p.Equals(full, same)).Prepend(full).Take(Kept));
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // Not remembered, and nothing else is different.
        }
    }
}
