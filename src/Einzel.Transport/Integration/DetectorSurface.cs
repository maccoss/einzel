using Einzel.Core.Geometry;
using Einzel.Core.Model;

namespace Einzel.Transport.Integration;

/// <summary>
/// The surface that ends a model's flights, as the function an integrator stops on.
/// </summary>
/// <remarks>
/// <para>
/// One function for every flight. A run, a preview, a figure of merit, a sequenced leg, a
/// mode comparison, the regime profile, the cost estimate's pilot, the viewport and both
/// renderers each used to write the signed distance to the detector plane out for
/// themselves, which was harmless while a model had exactly one plane and stops being so
/// the day it may have more: a site that kept its own copy would fly straight through a
/// further plane and say nothing. A test reads the sources and holds every flight to this.
/// </para>
/// <para>
/// With no further plane it is exactly the expression those sites wrote, so no flight of
/// an earlier document moves by a bit.
/// </para>
/// </remarks>
public static class DetectorSurface
{
    /// <summary>The stop function for a model's detector planes.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>
    /// Positive while an ion is on the flight side of every detector plane, zero or below
    /// once it has crossed one: <see cref="CompiledModel.DetectorSignedDistance"/>.
    /// </returns>
    public static TrajectoryStopFunction Of(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (model.FurtherDetectorPlanes.Count == 0)
        {
            var point = model.DetectorPoint;
            var normal = model.DetectorNormal;

            return (in PhaseState state) => Vec3.Dot(state.Position - point, normal);
        }

        return (in PhaseState state) => model.DetectorSignedDistance(state.Position);
    }
}
