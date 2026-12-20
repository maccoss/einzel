using Einzel.Core.Geometry;

namespace Einzel.Transport.Interaction;

/// <summary>
/// The force a packet exerts on itself, however it is computed.
/// </summary>
/// <remarks>
/// <para>
/// SC-1 names two methods and a relationship between them: a direct pairwise sum as
/// the reference, and an approximate method validated against it. They are peers
/// behind this interface for the same reason <c>ITransportMode</c> exists — a caller
/// that had to know which one it held would end up knowing why, and the choice would
/// stop being the model's.
/// </para>
/// <para>
/// The contract is deliberately the same shape as the direct sum's inner loop:
/// positions in, accelerations accumulated out. That is what makes an approximate
/// method substitutable at all, and it is what lets the two be run on identical
/// configurations and differenced — which is the only way "validated against" means
/// anything.
/// </para>
/// <para>
/// <strong>Accumulated, not assigned.</strong> The applied field has already written
/// its acceleration into the span by the time this is called, and a method that
/// overwrote it would silently delete the instrument.
/// </para>
/// </remarks>
public interface ISelfField
{
    /// <summary>Real ions represented by one computed trajectory.</summary>
    /// <remarks>
    /// A macroparticle carries the charge <em>and</em> the mass of everything it
    /// stands for, so its charge-to-mass ratio is unchanged and its motion in the
    /// applied field is identical. The weight touches only the mutual force.
    /// </remarks>
    double Weight { get; }

    /// <summary>
    /// A short description of how this method computes the force, for a result to
    /// carry.
    /// </summary>
    /// <remarks>
    /// GRD-1's spirit: an approximate self-field is a modeling choice that changes
    /// the answer, so a number computed with one should be able to say which it was
    /// without the reader inspecting the model.
    /// </remarks>
    string Method { get; }

    /// <summary>What the method found about its own accuracy over the flight.</summary>
    /// <returns>The warnings; none by default.</returns>
    /// <remarks>
    /// Read by every caller once the packet has flown, so a self-field that knows it was short of
    /// charge or of convergence says so on the run rather than in a property nobody reads.
    /// </remarks>
    IReadOnlyList<Core.Results.ValidityWarning> Warnings() => [];

    /// <summary>
    /// Told, before a flight, that the applied field can turn the packet: a magnetic field
    /// turns a bunch with the beam, so its shape in space changes with no change in its size.
    /// </summary>
    /// <remarks>
    /// Nothing to do for a method that computes the force from the positions it is handed each
    /// time, which is the default. A method that holds an answer between refreshes must refresh
    /// on the packet's orientation as well as its size once this has been called. Called by the
    /// packet integrator itself wherever the field it is handed is magnetic, so no caller has
    /// to remember.
    /// </remarks>
    void FollowOrientation()
    {
    }

    /// <summary>
    /// The farthest a member may travel in one step for what the method holds between
    /// evaluations to stay good, in meters; infinite where it holds nothing a step can outrun.
    /// </summary>
    /// <remarks>
    /// The integrator caps its shared step by it as it caps it by the applied field's own
    /// resolution, from each member's speed and acceleration. Infinite by default, so a method
    /// that does not declare one is stepped exactly as before.
    /// </remarks>
    double TravelLimit => double.PositiveInfinity;

    /// <summary>Tells the method that the packet has taken a step and stands where it is given.</summary>
    /// <param name="positions">Where every macroparticle is, in meters, at the end of the step.</param>
    /// <param name="active">Which are still in flight.</param>
    /// <remarks>
    /// Nothing by default. For a method that holds something between evaluations and renews it
    /// as the packet moves - the image potential of <see cref="ImageChargeField"/> - this is
    /// where to renew it: between steps, so that every stage of one step reads one field. A
    /// field renewed in the middle of a step changes under the embedded error estimate, which
    /// reads the change as error and refuses the step.
    /// </remarks>
    void StepTaken(ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active)
    {
    }

    /// <summary>
    /// What a member's acceleration is multiplied by to compare forces across the packet:
    /// proportional to the mass of the macroparticle, and one where every member has the same.
    /// </summary>
    /// <param name="member">Which macroparticle.</param>
    /// <returns>The factor; one by default.</returns>
    /// <remarks>
    /// For Newton's third law, which the integrator checks at every stage: it is a statement
    /// about forces, and in a packet of several masses the accelerations do not sum to zero.
    /// </remarks>
    double ForcePerAcceleration(int member) => 1.0;

    /// <summary>Adds each macroparticle's share of the packet's self-force.</summary>
    /// <param name="positions">Where every macroparticle is, in meters.</param>
    /// <param name="active">
    /// Which are still in flight. An absorbed macroparticle stops contributing:
    /// that is physics rather than bookkeeping, since an ion that has struck an
    /// electrode has been neutralized and is no longer part of the packet's charge.
    /// </param>
    /// <param name="accelerations">
    /// Accelerations in meters per second squared, already holding the applied
    /// field's contribution and added to here.
    /// </param>
    /// <exception cref="System.ArgumentException">The spans are of different lengths.</exception>
    void Accumulate(
        ReadOnlySpan<Vec3> positions, ReadOnlySpan<bool> active, Span<Vec3> accelerations);
}
