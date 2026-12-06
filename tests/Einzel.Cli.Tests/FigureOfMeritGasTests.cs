using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Model;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a declared gas takes part in a figure of merit, as it does in a run.
/// </summary>
/// <remarks>
/// <para>
/// It did not. Every figure reached through the single-ion path flew in vacuum however
/// much gas the document declared, because the setup that built the launch, the field
/// and the detector never built a collision sampler. So <c>einzel run</c> and
/// <c>einzel test</c> gave different answers for the same model: 4904.4862 us against
/// 5000, on the corpus example whose entire subject is a gas carrying an ion.
/// </para>
/// <para>
/// <b>That example could not have caught it</b>, which is why this test exists
/// separately. It launches its ion at exactly the gas velocity so that the transit is
/// <c>L/u</c> by arithmetic — and in vacuum an ion launched at 200 m/s covers a metre in
/// exactly 5000 us too. The vacuum answer is not merely close to the expected one, it
/// <em>is</em> the expected one, and closer to it than the physical answer. A test whose
/// two branches agree cannot distinguish them however tight its tolerance.
/// </para>
/// <para>
/// This is the same shape as a defect already recorded here: <c>run</c> and <c>test</c>
/// computing the same flight time two ways and disagreeing, which was fixed by
/// collapsing them to one implementation. It came back for the gas.
/// </para>
/// </remarks>
public sealed class FigureOfMeritGasTests
{
    /// <summary>A dense gas changes the flight time a figure of merit reports.</summary>
    /// <remarks>
    /// Deliberately not the corpus geometry. The ion is launched fast into a still,
    /// dense gas, so collisions damp it and the transit lengthens by far more than any
    /// tolerance — the two branches have to be unable to agree by accident.
    /// </remarks>
    [Fact]
    public void ADeclaredGasChangesTheFlightTime()
    {
        var vacuum = Evaluate(Tube(withGas: false));
        var gassy = Evaluate(Tube(withGas: true));

        Assert.NotNull(vacuum);

        // The vacuum ion coasts: 1 V gives m/z 500 a speed of 621.24 m/s, so 40 mm
        // takes 64.387 us and nothing in the model can change it. In seconds, because
        // an evaluator returns SI and the catalogue unit is applied above it.
        Assert.Equal(64.387e-6, vacuum.Value, 1e-8);

        // With gas it is damped hard enough that it does not arrive at all inside the
        // flight-time ceiling, which is the least ambiguous form the difference can
        // take: a figure that ignored the gas would return the vacuum number.
        Assert.True(
            gassy is null || gassy.Value > 1.5 * vacuum.Value,
            $"the gas should change the answer: vacuum {vacuum.Value * 1e6:F3} us against "
            + $"{(gassy is null ? "no arrival" : (gassy.Value * 1e6).ToString("F3"))}");
    }

    /// <summary>Two evaluations of one model give the same flight, not two draws.</summary>
    /// <remarks>
    /// The sampler is seeded from the document, so a gas does not make a figure
    /// stochastic between calls. Without this a project test in a gas would be flaky
    /// and the flakiness would read as a regression in whatever it measured.
    /// </para>
    /// <para>
    /// A thin gas on purpose - about two collisions over the flight - so the ion still
    /// arrives and there is a number to compare. The point is reproducibility, not
    /// magnitude.
    /// </remarks>
    [Fact]
    public void TwoEvaluationsOfOneModelAgree()
    {
        var model = Compile(Tube(withGas: true, pressureMbar: 0.001));

        var figure = FiguresOfMerit.Evaluator("flightTime")(model);

        Assert.NotNull(figure);

        // Re-evaluating must give the same number: the sampler is seeded from the
        // document, so two evaluations of one model are the same flight and not two
        // draws from a distribution. A figure that reseeded per call would make every
        // project test flaky in a gas.
        var again = FiguresOfMerit.Evaluator("flightTime")(model);

        Assert.Equal(figure.Value, again!.Value, 1e-12);
    }

    /// <summary>In a gas, the members of an energy-sweep ensemble are different ions.</summary>
    /// <remarks>
    /// <para>
    /// A model with no cloud is flown as a sweep of launch energies, one ion per offset.
    /// Every member used to be handed the same collision stream, so in a gas they
    /// collided at the same instants with the same draws and the ensemble saw none of
    /// the collisional spread: on the corpus's gas-flow-carry example a resolving power
    /// of 1293.6, where one ion's 9% transit spread implies about 2.4.
    /// </para>
    /// <para>
    /// The sharpest form is a sweep with <b>no</b> energy spread, where the launch gives
    /// every member the same start and only the gas can tell them apart. Two things kept
    /// that case at a single ion: the shared stream, and the ensemble collapsing a
    /// zero-spread sweep to one member as degenerate. Both are wrong once the members
    /// draw their own streams, and either restored fails this test - the shared stream
    /// with a spread of exactly zero, the collapse with no peak at all.
    /// </para>
    /// </remarks>
    [Fact]
    public void ASweepInAGasFliesDistinctIons()
    {
        var model = Compile(Tube(withGas: true, pressureMbar: 0.001));

        var spread = FiguresOfMerit.Evaluator("arrivalSpread", energySpread: 0.0, ions: 21)(model);
        var flight = FiguresOfMerit.Evaluator("flightTime")(model);

        Assert.NotNull(spread);
        Assert.NotNull(flight);

        // Relative to the flight and far above rounding: a standard deviation of 21
        // identical doubles is not exactly zero, it is a few ulps of the mean. One part
        // in a million is ten orders above that and orders below what a collision does
        // to a 1 eV ion.
        Assert.True(
            spread.Value / flight.Value > 1e-6,
            $"21 ions launched alike through a gas arrived with a spread of "
            + $"{spread.Value / flight.Value:E3} of the flight; independent collision streams "
            + "cannot all give one arrival time");
    }

    /// <summary>
    /// The energy scan behind the focusing fit and the plateau takes common random numbers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A focusing coefficient is a derivative of flight time with respect to energy, and
    /// the plateau excursion a difference across energy. In a gas each offset of the scan
    /// draws member zero's collision stream, so what differs between offsets is the energy
    /// and nothing else. Giving each offset its own stream - which the transmission and
    /// arrival-spread sweeps rightly do - puts one ion's whole collisional transit spread
    /// into every difference, and the plateau then measures the gas rather than the optics.
    /// </para>
    /// <para>
    /// Langevin rather than hard spheres, because a Langevin collision's instant does not
    /// depend on the ion's speed: with the draws shared, every offset collides at the same
    /// instants, and the post-collision velocity is continuous in the pre-collision one, so
    /// the flight time is a smooth function of the launch energy. Over a fractional energy
    /// spread s the excursion is then of order s, as in vacuum, where it is exactly
    /// <c>(1 - s)^-1/2 - (1 + s)^-1/2</c>. The bound is a hundred times that; per-offset
    /// streams give the collisional spread instead, orders above it.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheEnergyScanSharesOneCollisionStreamAcrossOffsets()
    {
        var model = Compile(Tube(withGas: true, pressureMbar: 0.003, langevin: true));
        const double spread = 1e-4;

        var plateau = FiguresOfMerit.Evaluator("energyPlateau", energySpread: spread, ions: 21)(model);

        Assert.NotNull(plateau);

        var vacuum = (1.0 / Math.Sqrt(1.0 - spread)) - (1.0 / Math.Sqrt(1.0 + spread));
        Assert.True(
            plateau.Value < 100.0 * vacuum,
            $"the plateau excursion over a {spread:E0} energy spread in a gas was "
            + $"{plateau.Value:E3}, against {vacuum:E3} in vacuum; offsets drawing their own "
            + "collision streams measure the gas rather than the energy dependence");
    }

    private static double? Evaluate(string json) =>
        FiguresOfMerit.Evaluator("flightTime")(Compile(json));

    private static CompiledModel Compile(string json)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(json, Io.ModelJson.Options)!;
        var (model, errors) = ModelValidator.Validate(document);

        Assert.True(
            errors.Count == 0,
            string.Join("; ", errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return model!;
    }

    private static string Tube(bool withGas, double pressureMbar = 1.0, bool langevin = false)
    {
        var gas = !withGas
            ? string.Empty
            : langevin
            ? $$"""
            ,
            "gas": {
              "model": "langevin",
              "pressure": { "value": {{pressureMbar}}, "unit": "mbar" },
              "temperature": { "value": 300.0, "unit": "K" },
              "mass": { "value": 28.0134, "unit": "Da" },
              "polarizability": { "value": 1.7403e-30, "unit": "m^3" }
            }
            """
            : $$"""
            ,
            "gas": {
              "model": "hardSphere",
              "pressure": { "value": {{pressureMbar}}, "unit": "mbar" },
              "temperature": { "value": 300.0, "unit": "K" },
              "mass": { "value": 28.0134, "unit": "Da" },
              "crossSection": { "value": 2.5e-18, "unit": "m^2" }
            }
            """;

        return $$"""
        {
          "schemaVersion": "0.5",
          "name": "gas-visibility",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 1.0, "unit": "V" }
          },
          "fields": [ { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [40.0, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }{{gas}}
          }
        }
        """;
    }
}
