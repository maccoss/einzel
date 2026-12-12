using Einzel.Core.Errors;
using Einzel.Core.Numerics;

namespace Einzel.Io;

/// <summary>
/// A scalar or vector array read from a VTK ImageData file.
/// </summary>
/// <param name="Name">The array's name in the file.</param>
/// <param name="Components">1 for a scalar, 3 for a vector.</param>
/// <param name="CountX">Nodes along x.</param>
/// <param name="CountY">Nodes along y.</param>
/// <param name="CountZ">Nodes along z.</param>
/// <param name="OriginSi">Position of node (0,0,0), in metres.</param>
/// <param name="SpacingSi">Node spacing along each axis, in metres.</param>
/// <param name="Values">
/// The samples, x fastest then y then z, with <paramref name="Components"/> numbers
/// per node - the order VTK reads an extent in.
/// </param>
public sealed record VtkImageArray(
    string Name,
    int Components,
    int CountX,
    int CountY,
    int CountZ,
    (double X, double Y, double Z) OriginSi,
    (double X, double Y, double Z) SpacingSi,
    double[] Values);

/// <summary>
/// Reads VTK ImageData, the format this engine already writes.
/// </summary>
/// <remarks>
/// <para>
/// GAS-1 asks a gas region to carry a bulk velocity <em>field</em>, and §21 lists
/// "gas velocity import" among Phase 3's deliverables. A field of that kind comes
/// out of a CFD code, and the interchange every CFD code can write is VTK - which
/// is also what <see cref="VtuWriter"/> already emits, so the format needs no
/// deciding and no new dependency. Reading a format carries no licence obligation;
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
/// </remarks>
public static class VtkImageData
{
    /// <summary>Reads one named array from an ImageData document.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="array">Which array to read, or null for the first one found.</param>
    /// <param name="path">The file's path, for the error object.</param>
    /// <returns>The array and the grid it lives on.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="EinzelException">
    /// The document is not ImageData, the array is missing, or the payload is not
    /// ASCII.
    /// </exception>
    /// <remarks>
    /// The parsing is <see cref="ImageDataText.Read"/>, in the core assembly, which the model
    /// validator also reads an imported magnetic field through: one parser, one stated subset.
    /// </remarks>
    public static VtkImageArray Read(string text, string? array = null, string path = "/")
    {
        var read = ImageDataText.Read(text, array, path);

        return new VtkImageArray(
            read.Name,
            read.Components,
            read.CountX,
            read.CountY,
            read.CountZ,
            read.OriginSi,
            read.SpacingSi,
            read.Values);
    }
}
