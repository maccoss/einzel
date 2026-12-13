using Einzel.Core.Geometry;

namespace Einzel.Core.Model;

/// <summary>
/// A magnetic flux density sampled on a regular grid, as an imported magnetic element holds
/// it once its file has been read: plain arrays, in tesla, in the file's own frame.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read where the model is compiled, and held by the compiled model.</b> A mesh electrode's
/// surface is read by the validator for the same reason: every consumer of a compiled model
/// then holds the samples, and there is no path that can build the field assembly and forget
/// to load the file. A gas field is resolved later, by the consumer, and each consumer that
/// forgot was a defect of its own.
/// </para>
/// <para>
/// One array a component, node (i, j, k) at index <c>i + CountX (j + CountY k)</c>, which is
/// the order a tricubic interpolant over a grid reads. The element's <c>offset</c> is not in
/// here: it is carried beside this on the compiled element, so one file placed twice is read
/// and held once.
/// </para>
/// </remarks>
public sealed class ImportedFluxDensity
{
    /// <summary>Holds a sampled flux density.</summary>
    /// <param name="file">The full path the samples were read from.</param>
    /// <param name="contentHash">The SHA-256 of the file's bytes, in hexadecimal.</param>
    /// <param name="arrayName">The array's name in the file.</param>
    /// <param name="countX">Nodes along x.</param>
    /// <param name="countY">Nodes along y.</param>
    /// <param name="countZ">Nodes along z.</param>
    /// <param name="origin">Position of node (0, 0, 0) in the file's frame, in meters.</param>
    /// <param name="spacing">Node spacing along each axis, in meters.</param>
    /// <param name="bx">The x component at every node, in tesla.</param>
    /// <param name="by">The y component at every node, in tesla.</param>
    /// <param name="bz">The z component at every node, in tesla.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An array is not one number a node.</exception>
    public ImportedFluxDensity(
        string file,
        string contentHash,
        string arrayName,
        int countX,
        int countY,
        int countZ,
        Vec3 origin,
        Vec3 spacing,
        double[] bx,
        double[] by,
        double[] bz)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(contentHash);
        ArgumentNullException.ThrowIfNull(arrayName);
        ArgumentNullException.ThrowIfNull(bx);
        ArgumentNullException.ThrowIfNull(by);
        ArgumentNullException.ThrowIfNull(bz);

        var nodes = (long)countX * countY * countZ;

        if (bx.Length != nodes || by.Length != nodes || bz.Length != nodes)
        {
            throw new ArgumentException("each component must hold one number a node");
        }

        File = file;
        ContentHash = contentHash;
        ArrayName = arrayName;
        CountX = countX;
        CountY = countY;
        CountZ = countZ;
        Origin = origin;
        Spacing = spacing;
        Bx = bx;
        By = by;
        Bz = bz;

        var peak = 0.0;
        var onFaces = 0.0;

        for (var k = 0; k < countZ; k++)
        {
            for (var j = 0; j < countY; j++)
            {
                for (var i = 0; i < countX; i++)
                {
                    var n = i + (countX * (j + (countY * k)));
                    var magnitude = Math.Sqrt((bx[n] * bx[n]) + (by[n] * by[n]) + (bz[n] * bz[n]));

                    peak = Math.Max(peak, magnitude);

                    if (i == 0 || j == 0 || k == 0 || i == countX - 1 || j == countY - 1 || k == countZ - 1)
                    {
                        onFaces = Math.Max(onFaces, magnitude);
                    }
                }
            }
        }

        PeakTesla = peak;
        FacePeakTesla = onFaces;
    }

    /// <summary>The full path the samples were read from.</summary>
    public string File { get; }

    /// <summary>The SHA-256 of the file's bytes, in hexadecimal.</summary>
    public string ContentHash { get; }

    /// <summary>The array's name in the file.</summary>
    public string ArrayName { get; }

    /// <summary>Nodes along x.</summary>
    public int CountX { get; }

    /// <summary>Nodes along y.</summary>
    public int CountY { get; }

    /// <summary>Nodes along z.</summary>
    public int CountZ { get; }

    /// <summary>Position of node (0, 0, 0) in the file's frame, in meters.</summary>
    public Vec3 Origin { get; }

    /// <summary>Node spacing along each axis, in meters.</summary>
    public Vec3 Spacing { get; }

    /// <summary>The x component at every node, in tesla.</summary>
    public double[] Bx { get; }

    /// <summary>The y component at every node, in tesla.</summary>
    public double[] By { get; }

    /// <summary>The z component at every node, in tesla.</summary>
    public double[] Bz { get; }

    /// <summary>The largest |B| at any node, in tesla.</summary>
    public double PeakTesla { get; }

    /// <summary>
    /// The largest |B| at any node on a face of the grid, in tesla: the jump the hard edge of
    /// the file's box puts in the field, since B is zero outside it.
    /// </summary>
    public double FacePeakTesla { get; }

    /// <summary>The box the samples cover, moved by an offset, as a hard-edged region.</summary>
    /// <param name="offset">Where the file's origin is put, in meters.</param>
    /// <returns>The region.</returns>
    public FieldRegion Box(Vec3 offset) => new(
        Origin.X + offset.X,
        Origin.X + offset.X + ((CountX - 1) * Spacing.X),
        Origin.Y + offset.Y,
        Origin.Y + offset.Y + ((CountY - 1) * Spacing.Y),
        Origin.Z + offset.Z,
        Origin.Z + offset.Z + ((CountZ - 1) * Spacing.Z));
}
