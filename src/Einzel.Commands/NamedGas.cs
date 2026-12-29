namespace Einzel.Commands;

/// <summary>A gas an instrument is filled with, by its name.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Formula">Its formula, which is taken as well.</param>
/// <param name="MassDa">The mass of one molecule, in daltons.</param>
/// <param name="PolarizabilityA3">Its polarizability, in cubic angstroms.</param>
/// <remarks>
/// A model has the molecule's mass, and a person has a bottle of helium. The window started every gas as
/// nitrogen and showed 28.0134, which says so to somebody who knows it already.
/// <para>
/// The polarizabilities are within 4 percent of the experimental ones NIST lists (CCCBDB), and a Langevin rate goes as
/// the square root. Carbon dioxide is not here: that list has 2.507 and 2.91 is in use too, and nothing settled which a
/// slow ion sees.
/// </para>
/// </remarks>
public sealed record NamedGas(string Name, string Formula, double MassDa, double PolarizabilityA3)
{
    /// <summary>The gases there are names for.</summary>
    public static IReadOnlyList<NamedGas> All { get; } =
    [
        new("helium", "He", 4.0026, 0.205),
        new("nitrogen", "N2", 28.0134, 1.74),
        new("argon", "Ar", 39.948, 1.64),
        new("hydrogen", "H2", 2.0159, 0.804),
        new("neon", "Ne", 20.1797, 0.396),
        new("krypton", "Kr", 83.798, 2.48),
        new("xenon", "Xe", 131.293, 4.04),
    ];

    /// <summary>The gas of a name or a formula, or null for one not here.</summary>
    /// <param name="text">What was typed.</param>
    public static NamedGas? Called(string? text) => All.FirstOrDefault(g =>
        string.Equals(g.Name, text?.Trim(), StringComparison.OrdinalIgnoreCase)
        || string.Equals(g.Formula, text?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The gas whose molecule weighs this, or null.</summary>
    /// <param name="massDa">A mass in daltons.</param>
    /// <remarks>Closely: carbon monoxide is 0.003 Da from nitrogen.</remarks>
    public static NamedGas? Of(double? massDa) => All.FirstOrDefault(g => Math.Abs(g.MassDa - (massDa ?? 0.0)) < 0.002);
}
