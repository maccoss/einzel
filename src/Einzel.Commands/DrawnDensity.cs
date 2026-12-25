using Einzel.Core.Results;
using Einzel.Transport.Diffusion;

namespace Einzel.Commands;

/// <summary>A density run as a picture needs it: one density an instant, however many ions the model declares.</summary>
/// <param name="Snapshots">The density at each instant asked for.</param>
/// <param name="Last">The density the run ended with.</param>
/// <param name="ElapsedSeconds">How long the run went on for, in seconds.</param>
/// <param name="Warnings">What the run had to say.</param>
internal sealed record DrawnDensity(
    IReadOnlyList<DensitySnapshot> Snapshots,
    DensityField Last,
    double ElapsedSeconds,
    IReadOnlyList<ValidityWarning> Warnings);
