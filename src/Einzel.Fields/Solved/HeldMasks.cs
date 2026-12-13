using Einzel.Core.Numerics;

namespace Einzel.Fields.Solved;

/// <summary>
/// A mask made from one a session already holds for the same metal on the same mesh, without
/// asking the geometry anything again.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a voltage edit changes in a mask is its boundary data and nothing else.</b> Which
/// nodes an electrode fixes, which arms its surface cuts and where, which of two electrodes
/// wins a node or an arm: all of that is decided from where the metal is and never from what
/// it holds. The builders write an electrode's potential into each fixed node and cut arm
/// exactly as handed to them. So a mask is its operator, plus, for each number it applies,
/// <em>which electrode</em> that number is.
/// </para>
/// <para>
/// <b>The operator and those names are what is held.</b> Where a session keeps solves
/// (<see cref="SolveReuse"/>), a geometry is meshed once with electrode <c>k</c> holding
/// <c>k + 1</c> volts; the boundary data of that mask is then the list of owners, zero being
/// an earthed wall no electrode claimed. The mask for any set of potentials - the declared
/// ones, or one channel's pattern - is that operator with each owner replaced by what it
/// holds (<see cref="Mapped"/>). The first draw of a geometry costs the one mesh it always
/// cost; every channel after the first, and every redraw until the metal moves, costs a copy.
/// </para>
/// <para>
/// <b>Anything that does not decode exactly is not held.</b> An owner is read back as a whole
/// number between zero and the electrode count; a mask in which any applied number is
/// anything else - which would mean a builder had done arithmetic on a potential - is built
/// directly, every time, as it is with no session. A printed board is excluded before this
/// is reached: it applies its profile scaled by what it holds, which is not a name.
/// </para>
/// </remarks>
internal static class HeldMasks
{
    /// <summary>The electrode behind each number a mask applies, from a mask built with electrode k at k + 1.</summary>
    /// <param name="template">The mask so built.</param>
    /// <param name="electrodes">How many electrodes there are.</param>
    /// <returns>One owner a boundary value, zero for an earthed wall; null where any value is not a name.</returns>
    public static int[]? Owners(IReusableMask template, int electrodes)
    {
        var coded = GridArrays.New<double>(template.BoundaryLength);

        template.ReadBoundary(coded);

        var owners = GridArrays.New<int>(coded.Length);

        for (var m = 0; m < coded.Length; m++)
        {
            var owner = (int)coded[m];

            // Exactly a whole number in range, or the geometry is not one this can hold.
            if (owner != coded[m] || owner < 0 || owner > electrodes)
            {
                return null;
            }

            owners[m] = owner;
        }

        return owners;
    }

    /// <summary>The boundary data of the held operator with each electrode holding a given potential.</summary>
    /// <param name="owners">The electrode behind each boundary value, from <see cref="Owners"/>.</param>
    /// <param name="held">What each electrode holds, by its place in the geometry's list.</param>
    /// <returns>The boundary data, each value the potential handed in for its owner, unchanged.</returns>
    public static double[] Mapped(int[] owners, ReadOnlySpan<double> held)
    {
        var boundary = GridArrays.New<double>(owners.Length);

        for (var m = 0; m < owners.Length; m++)
        {
            var owner = owners[m];

            boundary[m] = owner == 0 ? 0.0 : held[owner - 1];
        }

        return boundary;
    }
}
