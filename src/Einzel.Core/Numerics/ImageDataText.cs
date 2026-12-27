using System.Globalization;
using System.Text.RegularExpressions;
using Einzel.Core.Errors;

namespace Einzel.Core.Numerics;

/// <summary>
/// A scalar or vector array read from a VTK ImageData file.
/// </summary>
/// <param name="Name">The array's name in the file.</param>
/// <param name="Components">1 for a scalar, 3 for a vector.</param>
/// <param name="CountX">Nodes along x.</param>
/// <param name="CountY">Nodes along y.</param>
/// <param name="CountZ">Nodes along z.</param>
/// <param name="OriginSi">Position of node (0,0,0), in meters.</param>
/// <param name="SpacingSi">Node spacing along each axis, in meters.</param>
/// <param name="Values">
/// The samples, x fastest then y then z, with <paramref name="Components"/> numbers
/// per node - the order VTK reads an extent in.
/// </param>
public sealed record ImageDataArray(
    string Name,
    int Components,
    int CountX,
    int CountY,
    int CountZ,
    (double X, double Y, double Z) OriginSi,
    (double X, double Y, double Z) SpacingSi,
    double[] Values);

/// <summary>
/// Reads VTK ImageData, the format this engine already writes, from its text.
/// </summary>
/// <remarks>
/// <para>
/// GAS-1 asks a gas region to carry a bulk velocity <em>field</em>, and §21 lists
/// "gas velocity import" among Phase 3's deliverables. A field of that kind comes
/// out of a CFD code, and the interchange every CFD code can write is VTK - which
/// is also what this engine's own exports already emit, so the format needs no
/// deciding and no new dependency. Reading a format carries no license obligation;
/// linking a library would (RND-13).
/// </para>
/// <para>
/// <strong>ASCII only, and deliberately.</strong> Binary, appended and compressed
/// payloads are the majority of real VTK files and none of them is read here. That
/// is a stated subset in the same sense as EXT-7's JSON Schema subset: the
/// alternative is a base64 and zlib implementation inside a reader whose whole job
/// is to get a few thousand numbers into an array, and a file this cannot read is
/// refused by name rather than misread. ParaView will convert one in a single
/// "Save Data" with "Ascii" ticked.
/// </para>
/// <para>
/// <strong>In the core assembly because the model validator reads one.</strong> An imported
/// magnetic field is read where the model is compiled, as a mesh electrode's STL file is, so
/// that every consumer of a compiled model holds the samples and none can fly the model
/// without them. The gas import in <c>Einzel.Io</c> reads through this same function, so
/// there is one parser and one stated subset.
/// </para>
/// </remarks>
public static class ImageDataText
{
    /// <summary>The arrays an ImageData document holds, without reading their numbers.</summary>
    /// <param name="text">The file's text.</param>
    /// <returns>Each array's name and how many numbers it has at a node, in the order written.</returns>
    /// <remarks>Empty for a document that is not ImageData, which <see cref="Read"/> says.</remarks>
    public static IReadOnlyList<(string Name, int Components)> Arrays(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return !text.Contains("type=\"ImageData\"", StringComparison.Ordinal)
            ? []
            : [.. Opening(text, "DataArray")
                .Select(e => (Name: Find(e.Attributes, "Name") ?? string.Empty, Components: Find(e.Attributes, "NumberOfComponents")))
                .Where(a => a.Name.Length > 0)
                .Select(a => (a.Name, int.TryParse(a.Components, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 1))
                .Distinct()];
    }

    /// <summary>Reads one named array from an ImageData document.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="array">Which array to read, or null for the first one found.</param>
    /// <param name="path">The file's path, for the error object.</param>
    /// <returns>The array and the grid it lives on.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="EinzelException">
    /// The document is not ImageData, the array is missing, the payload is not
    /// ASCII, or what is there does not read as one.
    /// </exception>
    public static ImageDataArray Read(string text, string? array = null, string path = "/")
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!text.Contains("type=\"ImageData\"", StringComparison.Ordinal))
        {
            throw Refuse(
                path,
                "this is not a VTK ImageData document",
                "a sampled field is read as ImageData (.vti), which is what a uniform grid "
                + "is. An unstructured grid (.vtu) carries every node coordinate explicitly and "
                + "is not read here");
        }

        if (Opening(text, "ImageData").Select(e => e.Attributes).FirstOrDefault() is not { } image)
        {
            throw Refuse(path, "the document has no <ImageData> element", "check that the file is complete");
        }

        var extent = Doubles(Attribute(image, "WholeExtent", path), path, "WholeExtent", 6);
        var origin = Doubles(Attribute(image, "Origin", path), path, "Origin", 3);
        var spacing = Doubles(Attribute(image, "Spacing", path), path, "Spacing", 3);

        var countX = Nodes(extent, 0, path);
        var countY = Nodes(extent, 1, path);
        var countZ = Nodes(extent, 2, path);

        var arrays = Opening(text, "DataArray").ToList();
        var found = arrays.FindIndex(e => array is null || Find(e.Attributes, "Name") == array);

        if (found < 0)
        {
            var names = string.Join(", ", arrays.Select(e => Find(e.Attributes, "Name")).OfType<string>().Distinct(StringComparer.Ordinal));

            throw Refuse(
                path,
                array is null ? "this document has no <DataArray>" : $"no array named '{array}'",
                names.Length > 0
                    ? $"arrays in this file: {names}"
                    : "the file appears to contain no data arrays at all");
        }

        var (attributes, begins) = arrays[found];

        // Asked before the numbers are looked for: an appended payload is not in the element at all.
        var format = Attribute(attributes, "format", path);

        if (!string.Equals(format, "ascii", StringComparison.OrdinalIgnoreCase))
        {
            throw Refuse(
                path,
                $"the array's payload is '{format}', and only 'ascii' is read",
                "re-export with ASCII data. In ParaView that is Save Data with the Ascii box "
                + "ticked; binary, appended and compressed payloads are a stated gap rather than "
                + "an oversight, because decoding them here would mean base64 and zlib inside a "
                + "reader whose whole job is to get numbers into an array");
        }

        var name = Find(attributes, "Name") ?? "unnamed";
        var components = 1;

        if (Find(attributes, "NumberOfComponents") is { } declared
            && (!int.TryParse(declared, NumberStyles.Integer, CultureInfo.InvariantCulture, out components) || components < 1))
        {
            throw Refuse(
                path,
                $"array '{name}' has '{declared}' components",
                "NumberOfComponents is how many numbers there are at a place: 1 for a pressure, 3 for a velocity");
        }

        var ends = attributes.EndsWith('/') ? begins : text.IndexOf("</DataArray>", begins, StringComparison.Ordinal);

        if (ends < 0)
        {
            throw Refuse(path, $"array '{name}' does not end", "check that the file is complete: a truncated one is the usual cause");
        }

        var numbers = OwnText(text[begins..ends]);
        var held = 0;

        for (var at = 0; Next(numbers, ref at, out _);)
        {
            held++;
        }

        // Three axes of an int each can need more numbers than a long counts.
        var expected = (Int128)countX * countY * countZ * components;

        if (held != expected)
        {
            throw Refuse(
                path,
                $"array '{name}' holds {held} numbers, and the extent "
                + $"{countX}x{countY}x{countZ} with {components} component(s) needs {expected}",
                "the extent and the payload disagree, so one of them is wrong. A truncated file "
                + "is the usual cause");
        }

        var values = GridArrays.New<double>(held);

        for (int i = 0, at = 0; Next(numbers, ref at, out var number); i++)
        {
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
            {
                throw Refuse(
                    path,
                    $"'{number}' in array '{name}' is not a number",
                    "the payload must be whitespace-separated decimal numbers");
            }
        }

        return new ImageDataArray(
            name,
            components,
            countX,
            countY,
            countZ,
            (origin[0], origin[1], origin[2]),
            (spacing[0], spacing[1], spacing[2]),
            values);
    }

    // Found by looking for the brackets and not by one pattern over the whole text, which for a file of a few hundred
    // megabytes takes longer than a pattern is given.
    private static IEnumerable<(string Attributes, int Begins)> Opening(string text, string element)
    {
        var tag = "<" + element;

        for (var at = text.IndexOf(tag, StringComparison.Ordinal); at >= 0; at = text.IndexOf(tag, at + tag.Length, StringComparison.Ordinal))
        {
            var after = at + tag.Length;
            var close = text.IndexOf('>', after);

            if (close < 0)
            {
                yield break;
            }

            if (close == after || char.IsWhiteSpace(text[after]) || text[after] == '/')
            {
                yield return (text[after..close].TrimEnd(), close + 1);
            }
        }
    }

    // What an element holds itself. VTK writes what it knows of an array, such as its range, as elements inside it, with
    // numbers of their own.
    private static string OwnText(string inside)
    {
        if (!inside.Contains('<', StringComparison.Ordinal))
        {
            return inside;
        }

        var own = new System.Text.StringBuilder(inside.Length);
        var depth = 0;
        var at = 0;

        while (at < inside.Length)
        {
            var open = inside.IndexOf('<', at);

            if (depth == 0)
            {
                own.Append(inside, at, (open < 0 ? inside.Length : open) - at).Append(' ');
            }

            if (open < 0)
            {
                break;
            }

            var comment = string.CompareOrdinal(inside, open, "<!--", 0, 4) == 0;
            var close = comment ? inside.IndexOf("-->", open, StringComparison.Ordinal) : inside.IndexOf('>', open);

            if (close < 0)
            {
                break;
            }

            depth += comment || inside[close - 1] == '/' ? 0 : inside[open + 1] == '/' ? -1 : 1;
            at = close + (comment ? 3 : 1);
        }

        return own.ToString();
    }

    private static bool Next(string text, ref int at, out ReadOnlySpan<char> word)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
        {
            at++;
        }

        var from = at;

        while (at < text.Length && !char.IsWhiteSpace(text[at]))
        {
            at++;
        }

        word = text.AsSpan(from, at - from);

        return at > from;
    }

    private static string? Find(string attributes, string name) =>
        Regex.Match(attributes, $"\\b{name}=\"([^\"]*)\"", RegexOptions.None, TimeSpan.FromSeconds(10)) is { Success: true } found
            ? found.Groups[1].Value
            : null;

    private static string Attribute(string attributes, string name, string path) =>
        Find(attributes, name) ?? throw Refuse(
            path,
            $"a required attribute '{name}' is missing",
            "the element must carry it; a hand-edited file is the usual cause");

    private static double[] Doubles(string text, string path, string what, int count)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length != count)
        {
            throw Refuse(
                path, $"{what} has {parts.Length} values and needs {count}", $"supply {count}");
        }

        return [.. parts.Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : throw Refuse(path, $"{what} has '{p}', which is not a number", $"{what} is {count} decimal numbers"))];
    }

    private static int Nodes(double[] extent, int axis, string path)
    {
        var (first, last) = (Math.Round(extent[2 * axis]), Math.Round(extent[(2 * axis) + 1]));
        var nodes = last - first + 1.0;

        return nodes is >= 1.0 and <= int.MaxValue
            ? (int)nodes
            : throw Refuse(
                path,
                string.Create(CultureInfo.InvariantCulture, $"WholeExtent goes from {first:G} to {last:G} along {"xyz"[axis]}, which is no nodes that can be read"),
                "an axis goes from its first node to its last, which is the same one where the file is flat");
    }

    private static EinzelException Refuse(string path, string constraint, string suggestion) =>
        new(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = path,
            Constraint = constraint,
            Suggestion = suggestion,
        });
}
