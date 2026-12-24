namespace Einzel.Render;

/// <summary>
/// A small line font, for the few words a raster picture carries: lengths and their units, axis
/// letters, and what the instrument is doing at the instant its ions are drawn.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lines rather than a typeface, and LIC-1 and invariant 1 are both why.</b> A still is drawn
/// on a CI runner with no display and no font server, and a font file shipped with the engine
/// is a license question this project does not want for the sake of a label. Glyphs drawn as
/// strokes through the rasterizer's own line routine need neither, scale to any size, and are
/// antialiased by the same supersampling as everything else in the picture.
/// </para>
/// <para>
/// <b>Deliberately small.</b> Digits, the letters without accents, and a few marks: a phase of a
/// sequence is named whatever its author named it. A character outside that set is drawn as an
/// empty box rather than skipped, so a label the font cannot spell shows a gap a reader can see
/// instead of a shorter word that reads as a different length.
/// </para>
/// </remarks>
public static class StrokeFont
{
    /// <summary>The height of a digit, in glyph units; a pixel height is divided by this.</summary>
    private const double CapHeight = 6.0;

    /// <summary>Each glyph: how far it advances, and its strokes as x, y pairs with y up from the baseline.</summary>
    private static readonly Dictionary<char, (double Advance, double[][] Strokes)> Glyphs = new()
    {
        ['0'] = (5, [[0, 1, 0, 5, 1, 6, 3, 6, 4, 5, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['1'] = (5, [[1, 5, 2, 6, 2, 0], [1, 0, 3, 0]]),
        ['2'] = (5, [[0, 5, 1, 6, 3, 6, 4, 5, 4, 4, 0, 0, 4, 0]]),
        ['3'] = (5, [[0, 5, 1, 6, 3, 6, 4, 5, 4, 4, 3, 3, 4, 2, 4, 1, 3, 0, 1, 0, 0, 1], [1.5, 3, 3, 3]]),
        ['4'] = (5, [[3, 0, 3, 6, 0, 2, 4, 2]]),
        ['5'] = (5, [[4, 6, 0, 6, 0, 3, 3, 3, 4, 2, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['6'] = (5, [[4, 5, 3, 6, 1, 6, 0, 5, 0, 1, 1, 0, 3, 0, 4, 1, 4, 2, 3, 3, 0, 3]]),
        ['7'] = (5, [[0, 6, 4, 6, 1, 0]]),
        ['8'] = (5, [[1, 3, 0, 4, 0, 5, 1, 6, 3, 6, 4, 5, 4, 4, 3, 3, 1, 3, 0, 2, 0, 1, 1, 0, 3, 0, 4, 1, 4, 2, 3, 3]]),
        ['9'] = (5, [[0, 1, 1, 0, 3, 0, 4, 1, 4, 5, 3, 6, 1, 6, 0, 5, 0, 4, 1, 3, 4, 3]]),
        ['.'] = (2, [[0.5, 0, 0.5, 0.3]]),
        [' '] = (3, []),
        ['m'] = (5, [[0, 0, 0, 4], [0, 3, 1, 4, 1.5, 4, 2, 3, 2, 0], [2, 3, 2.5, 4, 3, 4, 4, 3, 4, 0]]),
        ['n'] = (5, [[0, 0, 0, 4], [0, 3, 1, 4, 3, 4, 4, 3, 4, 0]]),
        ['µ'] = (5, [[0, -2, 0, 4], [0, 1, 1, 0, 3, 0, 4, 1], [4, 4, 4, 0]]),
        ['x'] = (5, [[0, 0, 4, 4], [0, 4, 4, 0]]),
        ['y'] = (5, [[0, 4, 2, 1], [4, 4, 1, -2]]),
        ['z'] = (5, [[0, 4, 4, 4, 0, 0, 4, 0]]),
        ['V'] = (5, [[0, 6, 2, 0, 4, 6]]),
        ['e'] = (5, [[0, 2, 4, 2, 4, 3, 3, 4, 1, 4, 0, 3, 0, 1, 1, 0, 3, 0, 4, 1]]),
        ['-'] = (4, [[0.5, 3, 3.5, 3]]),
        ['+'] = (5, [[0, 3, 4, 3], [2, 1, 2, 5]]),
        ['='] = (5, [[0, 2, 4, 2], [0, 4, 4, 4]]),
        ['t'] = (4, [[1, 6, 1, 1, 2, 0, 3, 0], [0, 4, 3, 4]]),
        ['s'] = (5, [[4, 3.5, 3, 4, 1, 4, 0, 3, 1, 2, 3, 2, 4, 1, 3, 0, 1, 0, 0, 0.5]]),
        ['c'] = (5, [[4, 3.5, 3, 4, 1, 4, 0, 3, 0, 1, 1, 0, 3, 0, 4, 0.5]]),
        ['l'] = (3, [[1, 6, 1, 0]]),
        ['a'] = (5, [[0, 3.5, 1, 4, 3, 4, 4, 3, 4, 0], [4, 2, 1, 2, 0, 1, 1, 0, 3, 0, 4, 1]]),
        ['b'] = (5, [[0, 6, 0, 0], [0, 3, 1, 4, 3, 4, 4, 3, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['d'] = (5, [[4, 6, 4, 0], [4, 3, 3, 4, 1, 4, 0, 3, 0, 1, 1, 0, 3, 0, 4, 1]]),
        ['f'] = (4, [[3, 6, 2, 6, 1, 5, 1, 0], [0, 4, 3, 4]]),
        ['g'] = (5, [[4, 3, 3, 4, 1, 4, 0, 3, 0, 1, 1, 0, 3, 0, 4, 1], [4, 4, 4, -1, 3, -2, 1, -2, 0, -1.5]]),
        ['h'] = (5, [[0, 6, 0, 0], [0, 3, 1, 4, 3, 4, 4, 3, 4, 0]]),
        ['i'] = (3, [[1, 4, 1, 0], [1, 5.5, 1, 5.8]]),
        ['j'] = (4, [[2, 4, 2, -1, 1, -2, 0, -2], [2, 5.5, 2, 5.8]]),
        ['k'] = (5, [[0, 6, 0, 0], [3.5, 4, 0, 1.5], [1.2, 2.4, 4, 0]]),
        ['o'] = (5, [[0, 1, 0, 3, 1, 4, 3, 4, 4, 3, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['p'] = (5, [[0, 4, 0, -2], [0, 3, 1, 4, 3, 4, 4, 3, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['q'] = (5, [[4, 4, 4, -2], [4, 3, 3, 4, 1, 4, 0, 3, 0, 1, 1, 0, 3, 0, 4, 1]]),
        ['r'] = (4, [[0, 4, 0, 0], [0, 3, 1, 4, 3, 4]]),
        ['u'] = (5, [[0, 4, 0, 1, 1, 0, 3, 0, 4, 1], [4, 4, 4, 0]]),
        ['v'] = (5, [[0, 4, 2, 0, 4, 4]]),
        ['w'] = (6, [[0, 4, 1.2, 0, 2.5, 3, 3.8, 0, 5, 4]]),
        ['A'] = (5, [[0, 0, 2, 6, 4, 0], [0.7, 2, 3.3, 2]]),
        ['B'] = (5, [[0, 0, 0, 6, 3, 6, 4, 5, 4, 4, 3, 3, 0, 3], [3, 3, 4, 2, 4, 1, 3, 0, 0, 0]]),
        ['C'] = (5, [[4, 5, 3, 6, 1, 6, 0, 5, 0, 1, 1, 0, 3, 0, 4, 1]]),
        ['D'] = (5, [[0, 0, 0, 6, 2.5, 6, 4, 4.5, 4, 1.5, 2.5, 0, 0, 0]]),
        ['E'] = (5, [[4, 6, 0, 6, 0, 0, 4, 0], [0, 3, 3, 3]]),
        ['F'] = (5, [[4, 6, 0, 6, 0, 0], [0, 3, 3, 3]]),
        ['G'] = (5, [[4, 5, 3, 6, 1, 6, 0, 5, 0, 1, 1, 0, 3, 0, 4, 1, 4, 3, 2.5, 3]]),
        ['H'] = (5, [[0, 0, 0, 6], [4, 0, 4, 6], [0, 3, 4, 3]]),
        ['I'] = (4, [[1.5, 0, 1.5, 6], [0.5, 0, 2.5, 0], [0.5, 6, 2.5, 6]]),
        ['J'] = (5, [[4, 6, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['K'] = (5, [[0, 0, 0, 6], [4, 6, 0, 2.5], [1.4, 3.7, 4, 0]]),
        ['L'] = (5, [[0, 6, 0, 0, 4, 0]]),
        ['M'] = (6, [[0, 0, 0, 6, 2.5, 2.5, 5, 6, 5, 0]]),
        ['N'] = (5, [[0, 0, 0, 6, 4, 0, 4, 6]]),
        ['O'] = (5, [[0, 1, 0, 5, 1, 6, 3, 6, 4, 5, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['P'] = (5, [[0, 0, 0, 6, 3, 6, 4, 5, 4, 4, 3, 3, 0, 3]]),
        ['Q'] = (5, [[0, 1, 0, 5, 1, 6, 3, 6, 4, 5, 4, 1, 3, 0, 1, 0, 0, 1], [2.5, 1.5, 4.2, -0.3]]),
        ['R'] = (5, [[0, 0, 0, 6, 3, 6, 4, 5, 4, 4, 3, 3, 0, 3], [2, 3, 4, 0]]),
        ['S'] = (5, [[4, 5, 3, 6, 1, 6, 0, 5, 0, 4, 1, 3, 3, 3, 4, 2, 4, 1, 3, 0, 1, 0, 0, 1]]),
        ['T'] = (5, [[0, 6, 4, 6], [2, 6, 2, 0]]),
        ['U'] = (5, [[0, 6, 0, 1, 1, 0, 3, 0, 4, 1, 4, 6]]),
        ['W'] = (6, [[0, 6, 1.2, 0, 2.5, 4.5, 3.8, 0, 5, 6]]),
        ['X'] = (5, [[0, 0, 4, 6], [0, 6, 4, 0]]),
        ['Y'] = (5, [[0, 6, 2, 3, 4, 6], [2, 3, 2, 0]]),
        ['Z'] = (5, [[0, 6, 4, 6, 0, 0, 4, 0]]),
        [','] = (2, [[0.5, 0.3, 0, -1]]),
        [':'] = (2, [[0.5, 0, 0.5, 0.3], [0.5, 3.2, 0.5, 3.5]]),
        ['/'] = (4, [[0, 0, 3, 6]]),
        ['('] = (3, [[2, 6.5, 1, 5, 1, 1, 2, -0.5]]),
        [')'] = (3, [[0, 6.5, 1, 5, 1, 1, 0, -0.5]]),
        ['_'] = (5, [[0, -0.8, 4, -0.8]]),
        ['%'] = (6, [[0.5, 0, 4.5, 6], [0.3, 5.3, 1.3, 5.3], [3.7, 0.7, 4.7, 0.7]]),
        ['\u2014'] = (7, [[0.5, 3, 5.5, 3]]),
    };

    /// <summary>What an unknown character is drawn as: a box the size of a digit.</summary>
    private static readonly (double Advance, double[][] Strokes) Missing = (5, [[0, 0, 4, 0, 4, 6, 0, 6, 0, 0]]);

    /// <summary>Whether a character has a glyph of its own.</summary>
    /// <param name="c">The character.</param>
    /// <returns>True when it is drawn as itself rather than as an empty box.</returns>
    public static bool Supports(char c) => Glyphs.ContainsKey(c);

    /// <summary>How wide a line of text is.</summary>
    /// <param name="text">The text.</param>
    /// <param name="heightPx">The height of a digit, in pixels.</param>
    /// <returns>The width, in pixels.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static double Width(string text, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0)
        {
            return 0.0;
        }

        // The last glyph's trailing space is not part of the word.
        var units = text.Sum(c => Glyph(c).Advance) - 1.0;

        return Math.Max(0.0, units) * heightPx / CapHeight;
    }

    /// <summary>The width a line of text is stroked at.</summary>
    /// <param name="heightPx">The height of a digit, in pixels.</param>
    /// <param name="lineWidthPx">The width of the picture's own lines, in pixels.</param>
    /// <returns>
    /// A ninth of the text's height, and never thinner than 0.8 of the picture's own lines, so a
    /// small label stays legible.
    /// </returns>
    public static double StrokeWidth(double heightPx, double lineWidthPx) =>
        Math.Max(lineWidthPx * 0.8, heightPx / 9.0);

    /// <summary>The strokes that draw a line of text centered on a point.</summary>
    /// <param name="text">The text.</param>
    /// <param name="centerXPx">The horizontal center, in pixels from the left.</param>
    /// <param name="centerYPx">The vertical center of a digit, in pixels from the top.</param>
    /// <param name="heightPx">The height of a digit, in pixels.</param>
    /// <returns>Polylines as x, y pairs in pixels, rows running down.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static IReadOnlyList<double[]> Layout(string text, double centerXPx, double centerYPx, double heightPx)
    {
        ArgumentNullException.ThrowIfNull(text);

        var unit = heightPx / CapHeight;
        var x = centerXPx - (0.5 * Width(text, heightPx));
        var baseline = centerYPx + (0.5 * heightPx);

        var strokes = new List<double[]>();

        foreach (var c in text)
        {
            var (advance, glyph) = Glyph(c);

            foreach (var stroke in glyph)
            {
                var placed = new double[stroke.Length];

                for (var i = 0; i + 1 < stroke.Length; i += 2)
                {
                    placed[i] = x + (stroke[i] * unit);
                    placed[i + 1] = baseline - (stroke[i + 1] * unit);
                }

                strokes.Add(placed);
            }

            x += advance * unit;
        }

        return strokes;
    }

    private static (double Advance, double[][] Strokes) Glyph(char c) =>
        Glyphs.TryGetValue(c, out var glyph) ? glyph : Missing;
}
