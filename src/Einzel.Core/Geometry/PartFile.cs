namespace Einzel.Core.Geometry;

/// <summary>Reads a part a CAD program wrote, as STL or as STEP, whichever its contents are.</summary>
/// <remarks>
/// What the validator does for a mesh electrode, for a caller that has to know where a part stands and how large it is
/// before there is an electrode to ask.
/// </remarks>
public static class PartFile
{
    /// <summary>Whether a file's contents are a STEP file's, which as a rule says what its lengths are in. An STL file never does.</summary>
    /// <param name="bytes">The file's contents.</param>
    /// <returns>True for STEP.</returns>
    public static bool IsStep(ReadOnlySpan<byte> bytes) => StepReader.Looks(bytes);

    /// <summary>Reads a part.</summary>
    /// <param name="bytes">The file's contents.</param>
    /// <param name="unitMeters">What one unit of its lengths is, in meters, or null to take the file's own word.</param>
    /// <returns>Its surface, or null where the file does not say its unit and none was given.</returns>
    /// <exception cref="FormatException">It is neither, or holds what is not read, or says another unit than the one given.</exception>
    public static TriangleMesh? Read(byte[] bytes, double? unitMeters)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (!IsStep(bytes))
        {
            return unitMeters is { } unit ? TriangleMesh.Read(bytes, unit) : null;
        }

        try
        {
            return TriangleMesh.FromTriangles(StepReader.Read(bytes, unitMeters, null).Corners);
        }
        catch (StepUnitException)
        {
            return null;
        }
    }
}
