namespace Einzel.Core.Results;

/// <summary>
/// What stands behind a reported value: the ensemble size or convergence
/// measure that GRD-1 requires alongside the number and its uncertainty.
/// </summary>
/// <remarks>
/// The distinction matters when reading a result. A transmission of 92 percent
/// from 100 ions and from 100,000 ions carry the same uncertainty apparatus but
/// very different weight, and a flight time is supported by grid convergence
/// rather than by an ensemble at all. Modelling these as separate cases stops a
/// caller from reading one as the other.
/// </remarks>
public abstract record Evidence
{
    private Evidence()
    {
    }

    /// <summary>A statistical result, supported by an ensemble. Accuracy class S.</summary>
    /// <param name="EnsembleSize">Number of ions in the ensemble.</param>
    /// <param name="Converged">
    /// Whether the ensemble met its convergence criterion. A result reported from
    /// an unconverged ensemble carries a warning; it is not silently withheld.
    /// </param>
    public sealed record Ensemble(int EnsembleSize, bool Converged) : Evidence;

    /// <summary>
    /// A deterministic result, supported by a convergence study. Accuracy classes
    /// T and B.
    /// </summary>
    /// <param name="Measure">
    /// What was refined, for example "grid spacing" or "integrator tolerance".
    /// </param>
    /// <param name="ObservedOrder">
    /// The convergence order observed across refinements. Spec section 19
    /// requires asserting this against the nominal order rather than assuming it.
    /// </param>
    /// <param name="NominalOrder">The order the scheme is expected to achieve.</param>
    /// <param name="ResidualSi">
    /// The residual between the two finest refinements, in SI units of the
    /// reported quantity.
    /// </param>
    public sealed record Convergence(
        string Measure,
        double ObservedOrder,
        double NominalOrder,
        double ResidualSi) : Evidence
    {
        /// <summary>
        /// The discretization component of the interval, in SI units of the reported
        /// quantity, or null where the interval carries none: an analytic model, which has
        /// no mesh, or a result whose warnings say the mesh is not in the interval.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A two-level estimate: how far the reported quantity moved between the declared
        /// mesh and a companion solve at twice the cell size. At a nominal second order
        /// that is three times the Richardson estimate of the fine mesh's error, which is
        /// Roache's grid convergence index for a two-grid study, safety factor included.
        /// It is an estimate and not a bound - where a mesh sits against the geometry can
        /// move a result as much as its size does, and two levels cannot see that.
        /// </para>
        /// <para>
        /// Separate from <see cref="ResidualSi"/> because a tolerance ladder flown through
        /// one solved field measures the integrator and nothing else: the interval used to
        /// carry that alone and read as the whole uncertainty.
        /// </para>
        /// </remarks>
        public double? MeshResidualSi { get; init; }

        /// <summary>
        /// How <see cref="MeshResidualSi"/> was measured, in words, or null where the
        /// interval carries no mesh component.
        /// </summary>
        /// <remarks>
        /// Carried beside the number so that a consumer reading the evidence alone - a
        /// result document, a report page - is told it is an estimate and not a bound,
        /// rather than only a reader of the terminal.
        /// </remarks>
        public string? MeshMeasure { get; init; }

        /// <summary>
        /// Which component of the interval is the larger: "mesh" or "integrator", or null
        /// where there is no mesh component to compare.
        /// </summary>
        public string? Dominant => MeshResidualSi is { } mesh
            ? mesh > ResidualSi ? "mesh" : "integrator"
            : null;
    }

    /// <summary>
    /// A result found by search: an optimiser's answer, supported by how many
    /// objective evaluations it spent and how tightly it had converged when it
    /// stopped.
    /// </summary>
    /// <param name="Evaluations">Objective evaluations spent.</param>
    /// <param name="Converged">
    /// Whether the search met its tolerance rather than exhausting its budget. An
    /// optimum reported from an exhausted budget is a best-so-far, not an optimum,
    /// and the difference is the whole question when reading one.
    /// </param>
    /// <param name="SpreadSi">
    /// The spread of the final simplex or population, in SI units of the reported
    /// quantity. It is how far apart the candidates the search was still
    /// considering were - a convergence measure, not a probabilistic interval, and
    /// it says how sharply the optimum is defined rather than how confident anyone
    /// should be in it.
    /// </param>
    public sealed record Search(int Evaluations, bool Converged, double SpreadSi) : Evidence;

    /// <summary>
    /// A closed-form result, supported by derivation rather than by computation.
    /// Used by the analytic test tier of spec section 19.
    /// </summary>
    /// <param name="Reference">
    /// The derivation or published result the value comes from.
    /// </param>
    public sealed record Analytic(string Reference) : Evidence;
}
