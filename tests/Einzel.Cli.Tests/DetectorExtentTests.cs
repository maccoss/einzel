using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a detector may have an edge, and that one without an edge says so when it counted
/// ions that had left the instrument.
/// </summary>
/// <remarks>
/// <para>
/// The detector was a plane and nothing else, so an ion that left the electrodes through a
/// gap, flew on in a straight line and crossed that plane tens of millimeters from anything
/// was counted as transmitted. Every expectation here is geometry in a field that is
/// exactly zero - a Gaussian beam through a disc is a Rayleigh fraction, through a strip an
/// error function - or an exact count taken from the per-ion ledger of the same flight with
/// no radius declared. None is a number this engine produced and had enshrined.
/// </para>
/// <para>
/// The sampled fractions are asserted against their own binomial standard error, four of
/// them wide, and not against a band chosen to fit: a seeded draw is one realization, and a
/// tolerance tighter than its sampling error would be a test of the seed.
/// </para>
/// </remarks>
public sealed class DetectorExtentTests : IDisposable
{
    private const double BoltzmannSi = 1.380649e-23;
    private const double DaltonSi = 1.66053906660e-27;
    private const double ElementaryChargeSi = 1.602176634e-19;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-detector-extent", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// A parallel Gaussian beam through a disc: the fraction inside is the Rayleigh
    /// distribution's, <c>1 - exp(-R^2 / 2 sigma^2)</c>, and the rest is one named loss.
    /// </summary>
    [Fact]
    public void AParallelGaussianBeamThroughADiscIsTheRayleighFraction()
    {
        const int Ions = 4000;
        const double SigmaMm = 1.0;
        const double RadiusMm = 1.5;

        var flight = FiguresOfMerit.FlyCloud(Compile(Beam(
            cloud: $$"""{ "ions": {{Ions}}, "seed": 20240101, "transverseSpread": { "value": {{SigmaMm}}, "unit": "mm" } }""",
            radius: $$"""{ "value": {{RadiusMm}}, "unit": "mm" }""")));

        var expected = 1.0 - Math.Exp(-(RadiusMm * RadiusMm) / (2.0 * SigmaMm * SigmaMm));
        var standardError = Math.Sqrt(expected * (1.0 - expected) / Ions);
        var measured = (double)flight.Arrived.Count / Ions;

        Assert.InRange(measured, expected - (4.0 * standardError), expected + (4.0 * standardError));

        // ACC-5: every launched ion appears exactly once, and the ones that are not
        // arrivals are itemized by name rather than left as a difference.
        var missed = Assert.Single(flight.Losses);
        Assert.Equal(DetectorTally.MissedChannel, missed.Surface);
        Assert.Equal(Ions, flight.Arrived.Count + missed.Ions);

        // A declared extent is the extent: nothing left to warn about.
        Assert.Empty(flight.DetectorWarnings);
    }

    /// <summary>
    /// The count with a radius is exactly the count of the unbounded flight's own
    /// crossings that lie inside it, and the unbounded flight is unchanged.
    /// </summary>
    /// <remarks>
    /// An exact invariant with no tolerance. Without a radius every ion of a field-free
    /// beam arrives, as it always did; the radius then selects among those same crossings
    /// and moves nothing, because the ion still stops on the plane either way.
    /// </remarks>
    [Fact]
    public void TheRadiusSelectsAmongTheSameCrossingsAndMovesNone()
    {
        const int Ions = 1500;
        const double RadiusMm = 0.8;
        const string Cloud = """{ "ions": 1500, "seed": 7, "transverseSpread": { "value": 1.0, "unit": "mm" } }""";

        var open = FiguresOfMerit.FlyCloud(Compile(Beam(Cloud, radius: null)));
        var bounded = FiguresOfMerit.FlyCloud(Compile(Beam(
            Cloud, radius: $$"""{ "value": {{RadiusMm}}, "unit": "mm" }""")));

        Assert.Equal(Ions, open.Arrived.Count);
        Assert.Empty(open.Losses);
        Assert.All(open.Events, e => Assert.Equal("StopConditionMet", e.Outcome));

        // The beam flies along x from the origin, so the offset in the plane is (y, z).
        var inside = open.Events.Count(
            e => Math.Sqrt((e.Position.Y * e.Position.Y) + (e.Position.Z * e.Position.Z)) <= RadiusMm * 1e-3);

        Assert.InRange(inside, 1, Ions - 1);
        Assert.Equal(inside, bounded.Arrived.Count);

        // Same crossings, to the bit, and the ledger names the ones that missed.
        Assert.Equal(open.Events.Count, bounded.Events.Count);

        for (var i = 0; i < Ions; i++)
        {
            Assert.Equal(open.Events[i].Position, bounded.Events[i].Position);
            Assert.Equal(open.Events[i].TimeSeconds, bounded.Events[i].TimeSeconds);
        }

        Assert.Equal(
            Ions - inside, bounded.Events.Count(e => e.Outcome == DetectorTally.MissedOutcome));
    }

    /// <summary>
    /// A thermal point source diverges with a known angle, so the fraction a disc a meter
    /// away collects is the Rayleigh fraction at <c>sigma = sqrt(kT/m) L / v</c>.
    /// </summary>
    /// <remarks>
    /// The divergence is the temperature's and the speed is the acceleration potential's,
    /// both computed here from constants. The longitudinal thermal speed changes each ion's
    /// flight time by a few parts in a thousand, which enters the landing radius at second
    /// order - four parts in a hundred thousand of the variance, far inside the sampling
    /// error asserted against.
    /// </remarks>
    [Fact]
    public void AThermalBeamOfKnownDivergenceThroughADiscIsTheRayleighFraction()
    {
        const int Ions = 4000;
        const double MassToCharge = 500.0;
        const double Volts = 1000.0;
        const double TemperatureK = 300.0;
        const double LengthMm = 1000.0;
        const double RadiusMm = 4.0;

        var mass = MassToCharge * DaltonSi;
        var speed = Math.Sqrt(2.0 * ElementaryChargeSi * Volts / mass);
        var sigmaMm = Math.Sqrt(BoltzmannSi * TemperatureK / mass) * LengthMm / speed;

        var flight = FiguresOfMerit.FlyCloud(Compile(Beam(
            cloud: $$"""{ "ions": {{Ions}}, "seed": 11, "temperature": { "value": {{TemperatureK}}, "unit": "K" } }""",
            radius: $$"""{ "expression": "aperture / 2", "unit": "mm" }""",
            volts: Volts,
            lengthMm: LengthMm,
            parameters: $$""" "parameters": { "aperture": { "value": {{2.0 * RadiusMm}}, "unit": "mm" } }, """)));

        var expected = 1.0 - Math.Exp(-(RadiusMm * RadiusMm) / (2.0 * sigmaMm * sigmaMm));
        var standardError = Math.Sqrt(expected * (1.0 - expected) / Ions);
        var measured = (double)flight.Arrived.Count / Ions;

        // Not near zero or one, or the test would pass whatever the radius did.
        Assert.InRange(expected, 0.3, 0.7);
        Assert.InRange(measured, expected - (4.0 * standardError), expected + (4.0 * standardError));
    }

    /// <summary>
    /// With no radius, a beam that spreads past the solved domain is still counted whole -
    /// and the flight says how many landed outside the domain's shadow and how far.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A cross-section whose only conductor is grounded, so the field is exactly zero and
    /// the ions fly straight. The domain is ten millimeters tall and unbounded along z, so
    /// its shadow on the detector plane is a strip, and a Gaussian of width sigma puts
    /// <c>erfc(h / (sigma root 2))</c> of itself outside a strip of half-height h.
    /// </para>
    /// <para>
    /// The count is also checked exactly against the ledger: the number reported is the
    /// number of crossings whose y lies outside the domain, and z takes no part however far
    /// an ion went along it.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnUnboundedPlaneSaysHowManyArrivalsLandedOutsideTheInstrumentsShadow()
    {
        const int Ions = 3000;
        const double Volts = 100.0;
        const double HalfHeightMm = 5.0;
        const double LengthMm = 515.0; // source at -15 mm, detector at 500 mm

        var mass = 500.0 * DaltonSi;
        var speed = Math.Sqrt(2.0 * ElementaryChargeSi * Volts / mass);
        var sigmaMm = Math.Sqrt(BoltzmannSi * 300.0 / mass) * LengthMm / speed;

        var reported = new List<ValidityWarning>();
        var flight = FiguresOfMerit.FlyCloud(Compile(GroundedSection(Ions, radius: null)), reported.Add);

        // Every existing number is what it was: nothing struck anything, all arrive.
        Assert.Equal(Ions, flight.Arrived.Count);
        Assert.Empty(flight.Losses);

        var outside = flight.Events.Count(e => Math.Abs(e.Position.Y) > HalfHeightMm * 1e-3);
        var farthestMm = flight.Events
            .Where(e => Math.Abs(e.Position.Y) > HalfHeightMm * 1e-3)
            .Max(e => Math.Sqrt((e.Position.Y * e.Position.Y) + (e.Position.Z * e.Position.Z))) * 1e3;

        var expected = Erfc(HalfHeightMm / (sigmaMm * Math.Sqrt(2.0)));
        var standardError = Math.Sqrt(expected * (1.0 - expected) / Ions);

        Assert.InRange(expected, 0.2, 0.6);
        Assert.InRange(
            (double)outside / Ions, expected - (4.0 * standardError), expected + (4.0 * standardError));

        var warning = Assert.Single(flight.DetectorWarnings);
        Assert.Equal(DetectorTally.BeyondCode, warning.Code);
        Assert.False(warning.IsSuppressible);
        Assert.Contains($"{outside} of {Ions} counted arrival(s)", warning.Message, StringComparison.Ordinal);
        Assert.Contains(
            farthestMm.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " mm",
            warning.Message, StringComparison.Ordinal);

        // And it reached the caller's sink too, which is how a study's ledger hears it.
        Assert.Contains(reported, w => w.Code == DetectorTally.BeyondCode);
    }

    /// <summary>
    /// The controls: a beam that stays inside the shadow earns no warning, and neither does
    /// a model that solves nothing, however far its ions spread.
    /// </summary>
    [Fact]
    public void ABeamInsideTheShadowAndAModelWithNoSolvedDomainAreNotWarnedAbout()
    {
        // The same section with the detector at the domain's own exit: no ion has had the
        // length to spread past a ten millimeter strip.
        var near = FiguresOfMerit.FlyCloud(Compile(GroundedSection(500, radius: null, detectorMm: 20.0)));

        Assert.Equal(500, near.Arrived.Count);
        Assert.Empty(near.DetectorWarnings);

        // No solved domain declares no walls, so there is no shadow to be outside of.
        var analytic = FiguresOfMerit.FlyCloud(Compile(Beam(
            """{ "ions": 500, "seed": 3, "transverseSpread": { "value": 50.0, "unit": "mm" } }""",
            radius: null)));

        Assert.Equal(500, analytic.Arrived.Count);
        Assert.Empty(analytic.DetectorWarnings);
    }

    /// <summary>
    /// Declaring the radius turns the same escapees into a named loss and removes the
    /// warning, and the two counts agree exactly.
    /// </summary>
    [Fact]
    public void DeclaringARadiusItemizesWhatTheWarningCounted()
    {
        const int Ions = 1200;

        var open = FiguresOfMerit.FlyCloud(Compile(GroundedSection(Ions, radius: null)));
        var bounded = FiguresOfMerit.FlyCloud(Compile(GroundedSection(
            Ions, radius: """{ "value": 5.0, "unit": "mm" }""")));

        var inside = open.Events.Count(
            e => Math.Sqrt((e.Position.Y * e.Position.Y) + (e.Position.Z * e.Position.Z)) <= 5.0e-3);

        Assert.Equal(inside, bounded.Arrived.Count);
        Assert.Equal(Ions - inside, Assert.Single(bounded.Losses).Ions);
        Assert.Empty(bounded.DetectorWarnings);
    }

    /// <summary>
    /// A single ion that crosses the plane outside the detector has no flight time as a
    /// figure of merit, and transmits nothing.
    /// </summary>
    [Fact]
    public void ASingleIonThatMissesHasNoFlightTimeAndTransmitsNothing()
    {
        var hit = Compile(Beam(cloud: null, radius: """{ "value": 2.0, "unit": "mm" }""", sourceYMm: 1.0));
        var miss = Compile(Beam(cloud: null, radius: """{ "value": 2.0, "unit": "mm" }""", sourceYMm: 3.0));

        // 1 V gives m/z 500 a speed of 621.24 m/s, so 40 mm takes 64.387 us.
        Assert.Equal(64.387e-6, FiguresOfMerit.Evaluator("flightTime")(hit)!.Value, 1e-8);
        Assert.Null(FiguresOfMerit.Evaluator("flightTime")(miss));

        Assert.Equal(1.0, FiguresOfMerit.Evaluator("transmission")(hit));
        Assert.Equal(0.0, FiguresOfMerit.Evaluator("transmission")(miss));
    }

    /// <summary>
    /// A packet whose ions push on each other is flown by another integrator and counted
    /// by another loop, and the detector's edge applies there as well.
    /// </summary>
    /// <remarks>
    /// Exact accounting, no tolerance: every member appears once, every arrival lies inside
    /// the radius and every member the ledger says missed lies outside it.
    /// </remarks>
    [Fact]
    public void APushedPacketIsCountedAgainstTheSameEdge()
    {
        const int Ions = 60;
        const double RadiusM = 1.0e-3;

        var json = Beam(
            """{ "ions": 60, "seed": 9, "transverseSpread": { "value": 1.0, "unit": "mm" } }""",
            radius: """{ "value": 1.0, "unit": "mm" }""")
            .Replace(
                "\"mode\": \"trajectory\",", "\"mode\": \"trajectory\", \"spaceCharge\": \"direct\",",
                StringComparison.Ordinal);

        var model = Compile(json);
        Assert.True(model.ModelsSpaceCharge);

        var flight = FiguresOfMerit.FlyCloud(model);

        static double Offset(Core.Geometry.Vec3 p) => Math.Sqrt((p.Y * p.Y) + (p.Z * p.Z));

        var missed = flight.Events.Where(e => e.Outcome == DetectorTally.MissedOutcome).ToList();

        Assert.InRange(flight.Arrived.Count, 1, Ions - 1);
        Assert.Equal(Ions, flight.Arrived.Count + missed.Count);
        Assert.Equal(missed.Count, Assert.Single(flight.Losses).Ions);
        Assert.Equal(DetectorTally.MissedChannel, flight.Losses[0].Surface);
        Assert.All(flight.Arrived, state => Assert.True(Offset(state.Position) <= RadiusM));
        Assert.All(missed, e => Assert.True(Offset(e.Position) > RadiusM));
    }

    /// <summary>
    /// A density meets the declared radius as a window on its collecting face: what crosses
    /// the face outside it is the same named loss, and nothing else about the run moves.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An exact invariant and no fitted number. The window changes which name density leaves
    /// under and no coefficient, so the open run's collected count is the windowed run's
    /// collected count plus its <c>missed the detector</c>, the step count and the packet's
    /// final spread are equal to the bit, and a radius that covers the whole face is the
    /// open run. The fraction a window collects is checked against the first-passage closed
    /// form in <c>CollectingWindowTests</c>; this is the wiring from the document to the
    /// solver, which is the part that has broken before.
    /// </para>
    /// <para>
    /// The extent is honored in both transport modes or it is declared in one and dropped
    /// in the other. On a cross-section the window is a strip and not a disc, and the run
    /// says so.
    /// </para>
    /// </remarks>
    [Fact]
    public void ADensityIsCollectedOnlyInsideTheDeclaredRadius()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        // Long enough for the whole packet to cross: 28 mm at 0.05 m^2/Vs x 500 V/m is
        // 1120 us. A hundred thousand ions so the ledger's counts are not all rounded away.
        static string Tube(string? radius) =>
            DriftTubes.Cartesian(
                    ion: DriftTubes.Ion, mobility: DriftTubes.Mobility, flightMicroseconds: 2500.0)
                .Replace("\"schemaVersion\": \"0.13\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
                .Replace("\"ions\": 1,", "\"ions\": 1, \"population\": 100000,", StringComparison.Ordinal)
                .Replace(
                    "\"normal\": { \"value\": [-1, 0, 0] }",
                    "\"normal\": { \"value\": [-1, 0, 0] }"
                    + (radius is null ? string.Empty : ", \"radius\": " + radius),
                    StringComparison.Ordinal);

        Assert.Contains("\"population\"", Tube(null), StringComparison.Ordinal);
        Assert.Contains("\"radius\"", Tube("1"), StringComparison.Ordinal);

        // The grid face runs to 4 mm either side of the detector point.
        var open = Run("open", Tube(null));
        var narrow = Run("narrow", Tube("""{ "value": 1.0, "unit": "mm" }"""));
        var covering = Run("covering", Tube("""{ "value": 4.0, "unit": "mm" }"""));

        static double Collected(JsonNode run) => run["diffusion"]!["collected"]!.GetValue<double>();

        static double Lost(JsonNode run, string surface) => run["diffusion"]!["losses"]!.AsArray()
            .Where(l => l!["surface"]!.GetValue<string>() == surface)
            .Sum(l => l!["ions"]!.GetValue<double>());

        static bool SaysStrip(JsonNode run) => run["flightTime"]!["warnings"]!.AsArray()
            .Any(w => w!["code"]!.GetValue<string>() == "detector.radius-as-strip");

        // Most of the packet arrived, or the comparison is between two empty boxes.
        Assert.InRange(Collected(open), 50000.0, 100000.0);
        Assert.Equal(0.0, Lost(open, DetectorTally.MissedChannel));
        Assert.False(SaysStrip(open));

        // The window took a real share and left a real share.
        Assert.InRange(Collected(narrow), 0.1 * Collected(open), 0.9 * Collected(open));

        // One ion of slack: the ledger reports whole ions, the collected count does not.
        Assert.InRange(
            Collected(narrow) + Lost(narrow, DetectorTally.MissedChannel),
            Collected(open) - 1.0, Collected(open) + 1.0);

        // Nothing about how the density moved changed.
        Assert.Equal(
            open["diffusion"]!["steps"]!.GetValue<int>(), narrow["diffusion"]!["steps"]!.GetValue<int>());
        Assert.Equal(
            open["diffusion"]!["spreadMm"]!.ToJsonString(), narrow["diffusion"]!["spreadMm"]!.ToJsonString());
        Assert.Equal(Lost(open, "minY"), Lost(narrow, "minY"));
        Assert.Equal(Lost(open, "maxY"), Lost(narrow, "maxY"));
        Assert.True(SaysStrip(narrow));

        // A radius that covers the face is no window at all.
        Assert.Equal(Collected(open), Collected(covering));
        Assert.Equal(0.0, Lost(covering, DetectorTally.MissedChannel));
        Assert.False(SaysStrip(covering));
    }

    /// <summary>The radius is validated like any other length.</summary>
    [Theory]
    [InlineData("""{ "value": 0.0, "unit": "mm" }""", ErrorCodes.ValueOutOfBounds)]
    [InlineData("""{ "value": -1.0, "unit": "mm" }""", ErrorCodes.ValueOutOfBounds)]
    [InlineData("""{ "value": 1.0, "unit": "V" }""", ErrorCodes.UnitsIncompatible)]
    public void ARadiusThatIsNotAPositiveLengthIsRefusedAtItsOwnPath(string radius, string code)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(
            Beam(cloud: null, radius: radius), Io.ModelJson.Options)!;
        var (_, errors) = ModelValidator.Validate(document);

        var error = Assert.Single(errors);
        Assert.Equal(code, error.Code);
        Assert.Equal("/detector/radius", error.Path);
    }

    /// <summary>
    /// End to end through <c>einzel run --json</c>: the loss is itemized on the ensemble, the
    /// single ion's outcome says it missed, and the unbounded plane's warning rides on the
    /// transmission.
    /// </summary>
    /// <remarks>
    /// Driven through the CLI because the wiring is what has broken before: a quantity
    /// computed by the flight and dropped at the seam into the result.
    /// </remarks>
    [Fact]
    public void ARunCarriesTheLossTheOutcomeAndTheWarning()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        // Bounded, and launched off axis so the nominal ion misses too.
        var bounded = Run("bounded", Beam(
            """{ "ions": 400, "seed": 5, "transverseSpread": { "value": 1.0, "unit": "mm" } }""",
            radius: """{ "value": 1.5, "unit": "mm" }""",
            sourceYMm: 4.0));

        Assert.Equal(DetectorTally.MissedOutcome, bounded["outcome"]!.GetValue<string>());
        Assert.True(bounded["completed"]!.GetValue<bool>());
        Assert.Contains(
            bounded["flightTime"]!["warnings"]!.AsArray(),
            w => w!["code"]!.GetValue<string>() == DetectorTally.MissedCode);

        var ensemble = bounded["ensemble"]!;
        var losses = ensemble["losses"]!.AsArray();
        var missed = Assert.Single(losses, l => l!["surface"]!.GetValue<string>() == DetectorTally.MissedChannel);

        Assert.Equal(
            ensemble["launched"]!.GetValue<int>(),
            ensemble["arrived"]!.GetValue<int>() + missed!["ions"]!.GetValue<int>());
        Assert.Contains(
            ensemble["events"]!.AsArray(),
            e => e!["outcome"]!.GetValue<string>() == DetectorTally.MissedOutcome);

        // Unbounded behind a solved domain: counted whole, and said.
        var open = Run("open", GroundedSection(400, radius: null));
        var openEnsemble = open["ensemble"]!;

        Assert.Equal("StopConditionMet", open["outcome"]!.GetValue<string>());
        Assert.Equal(openEnsemble["launched"]!.GetValue<int>(), openEnsemble["arrived"]!.GetValue<int>());

        var warning = Assert.Single(
            openEnsemble["transmission"]!["warnings"]!.AsArray(),
            w => w!["code"]!.GetValue<string>() == DetectorTally.BeyondCode);

        Assert.Equal(nameof(WarningSeverity.Qualified), warning!["severity"]!.GetValue<string>());
    }

    /// <summary>
    /// The radius is a placement like any other, so it may be an expression over the
    /// parameters, and changing the parameter moves the edge.
    /// </summary>
    /// <remarks>
    /// Two exact checks. The compiled radius is the parameter's value in SI, and a single
    /// ion launched 1 mm off axis in a field-free beam - which lands 1 mm from the detector
    /// point by construction - arrives at an aperture of 1.5 mm and misses at 0.5 mm, with
    /// no edit to anything but the parameter.
    /// </remarks>
    [Fact]
    public void ARadiusMayBeAnExpressionOverTheParameters()
    {
        static string Model(double apertureMm) => Beam(
            cloud: null,
            radius: """{ "expression": "aperture", "unit": "mm" }""",
            sourceYMm: 1.0,
            parameters: $$"""
                "parameters": {
                  "aperture": { "value": {{apertureMm}}, "unit": "mm", "minimum": 0.1, "maximum": 10.0 }
                },
                """);

        var wide = Compile(Model(1.5));
        var narrow = Compile(Model(0.5));

        Assert.Equal(1.5e-3, wide.DetectorRadiusSi!.Value, 1e-15);
        Assert.Equal(0.5e-3, narrow.DetectorRadiusSi!.Value, 1e-15);

        Assert.Equal(1.0, FiguresOfMerit.Evaluator("transmission")(wide));
        Assert.Equal(0.0, FiguresOfMerit.Evaluator("transmission")(narrow));
    }

    /// <summary>
    /// A trajectory leg of a sequence that changes transport mode counts its arrivals in
    /// its own loop, and the edge applies there too.
    /// </summary>
    /// <remarks>
    /// Exact accounting, no tolerance. The packet reaches the detector during the first
    /// trajectory phase, so the run's arrivals and its <c>missed the detector</c> loss are
    /// both that leg's, and together they are every ion launched. Without a radius every
    /// ion arrives, as it did before; with one a real share misses.
    /// </remarks>
    [Fact]
    public void ASequencedTrajectoryLegIsCountedAgainstTheSameEdge()
    {
        static SequencedOutcome Fly(string? radius)
        {
            var text = SequencedRunTests.Model
                .Replace("\"schemaVersion\": \"0.6\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
                .Replace("[40, 0, 0]", "[20, 0, 0]", StringComparison.Ordinal)
                .Replace("\"value\": 1, \"unit\": \"us\"", "\"value\": 10, \"unit\": \"us\"", StringComparison.Ordinal)
                .Replace("\"value\": 1e-6, \"unit\": \"mbar\"", "\"value\": 1e-12, \"unit\": \"mbar\"", StringComparison.Ordinal)
                .Replace(
                    "\"normal\": { \"value\": [-1, 0, 0] }",
                    "\"normal\": { \"value\": [-1, 0, 0] }" + (radius is null ? string.Empty : ", \"radius\": " + radius),
                    StringComparison.Ordinal);

            var model = Compile(text);
            Assert.True(model.ChangesTransportMode);

            return SequencedRun.Execute(
                model, Fields.FieldAssembly.BuildReported(model).Field,
                Transport.Collisions.BackgroundGas.FromModel(model.Gas));
        }

        static double Missed(SequencedOutcome run) =>
            run.Losses.Where(l => l.Surface == DetectorTally.MissedChannel).Sum(l => l.Ions);

        var open = Fly(null);
        var bounded = Fly("""{ "value": 0.5, "unit": "mm" }""");

        Assert.Equal(200.0, open.Arrived);
        Assert.Equal(0.0, Missed(open));

        Assert.InRange(bounded.Arrived, 1.0, 199.0);
        Assert.Equal(200.0, bounded.Arrived + Missed(bounded));
    }

    /// <summary>
    /// On a cylindrical density grid the window is a disc only about the axis, so a radius
    /// about an off-axis detector point is refused rather than collected as something else.
    /// </summary>
    [Fact]
    public void ACylindricalDensityRefusesARadiusAboutAnOffAxisPoint()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        static string Bore(string planePoint) => DriftTubes.Bore(flightMicroseconds: 20.0)
            .Replace("\"schemaVersion\": \"0.13\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
            .Replace("[32, 0, 0]", planePoint, StringComparison.Ordinal)
            .Replace(
                "\"normal\": { \"value\": [-1, 0, 0] }",
                "\"normal\": { \"value\": [-1, 0, 0] }, \"radius\": { \"value\": 1.0, \"unit\": \"mm\" }",
                StringComparison.Ordinal);

        Assert.Contains("\"radius\"", Bore("[32, 0, 0]"), StringComparison.Ordinal);
        Assert.Contains("[32, 1, 0]", Bore("[32, 1, 0]"), StringComparison.Ordinal);

        var path = Path.Combine(_root, "models", "off-axis.json");
        File.WriteAllText(path, Bore("[32, 1, 0]"));

        var refused = Cli("run", path, "--json");

        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("/detector/radius", refused.Stdout + refused.Stderr, StringComparison.Ordinal);

        // The control: the same radius about the axis runs.
        Run("on-axis", Bore("[32, 0, 0]"));
    }

    /// <summary>
    /// The trajectory side of <c>einzel compare</c> counts its own arrivals, and a radius
    /// far smaller than the packet's transverse spread takes most of them away.
    /// </summary>
    /// <remarks>
    /// The packet starts 0.4 mm wide and diffuses across the tube as it drifts. For a
    /// thermal packet the transverse variance it gains, 2Dt with D = K kT/q and t = L/(KE),
    /// is 2 L kT/(qE) whatever the pressure: 1.7 mm over these 28 mm at 500 V/m, and more
    /// where the field heats the ions. The Rayleigh fraction inside 0.1 mm is then about
    /// 2e-3: of 20 ions, almost surely none, where the unbounded plane takes all of them.
    /// The gas is thinned from the tube's 2 mbar to 0.05 so the trajectory side costs
    /// seconds rather than minutes; it does not change the spread, which is the point above.
    /// </remarks>
    [Fact]
    public void TheTrajectorySideOfACompareIsCountedAgainstTheSameEdge()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        string Tube(string name, string? radius)
        {
            var text = DriftTubes.Cartesian(
                    ion: DriftTubes.Ion, mobility: DriftTubes.Mobility, flightMicroseconds: 2500.0)
                .Replace("\"schemaVersion\": \"0.13\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
                .Replace("\"value\": 2, \"unit\": \"mbar\"", "\"value\": 0.05, \"unit\": \"mbar\"", StringComparison.Ordinal)
                .Replace(
                    "\"normal\": { \"value\": [-1, 0, 0] }",
                    "\"normal\": { \"value\": [-1, 0, 0] }" + (radius is null ? string.Empty : ", \"radius\": " + radius),
                    StringComparison.Ordinal);

            Assert.Contains("0.05, \"unit\": \"mbar\"", text, StringComparison.Ordinal);

            var path = Path.Combine(_root, "models", $"{name}.json");
            File.WriteAllText(path, text);
            return path;
        }

        var open = ModeComparison.Execute(Tube("open", null), ions: 20);
        var bounded = ModeComparison.Execute(Tube("bounded", """{ "value": 0.1, "unit": "mm" }"""), ions: 20);

        Assert.Equal(1.0, open.TrajectoryTransmission);
        Assert.InRange(bounded.TrajectoryTransmission, 0.0, 0.1);
    }

    private JsonNode Run(string name, string json)
    {
        var path = Path.Combine(_root, "models", $"{name}.json");
        File.WriteAllText(path, json);

        var run = Cli("run", path, "--json");

        Assert.True(run.ExitCode == 0, run.Stderr);

        return JsonNode.Parse(run.Stdout)!;
    }

    private static (int ExitCode, string Stdout, string Stderr) Cli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }

    private static CompiledModel Compile(string json)
    {
        var document = JsonSerializer.Deserialize<ModelDocument>(json, Io.ModelJson.Options)!;
        var (model, errors) = ModelValidator.Validate(document);

        Assert.True(
            errors.Count == 0,
            string.Join("; ", errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return model!;
    }

    /// <summary>The complementary error function, by quadrature.</summary>
    /// <remarks>
    /// Numerical integration of the Gaussian itself, so that the expectation leans on no
    /// approximation formula: Simpson's rule over [0, x] at ten thousand panels is exact
    /// to far below the sampling error it is compared within.
    /// </remarks>
    private static double Erfc(double x)
    {
        const int Panels = 10000;
        var h = x / Panels;
        var sum = 1.0 + Math.Exp(-x * x);

        for (var i = 1; i < Panels; i++)
        {
            var t = i * h;
            sum += (i % 2 == 1 ? 4.0 : 2.0) * Math.Exp(-t * t);
        }

        return 1.0 - (2.0 / Math.Sqrt(Math.PI) * sum * h / 3.0);
    }

    /// <summary>A field-free beam along x from the origin to a detector plane.</summary>
    private static string Beam(
        string? cloud,
        string? radius,
        double volts = 1.0,
        double lengthMm = 40.0,
        double sourceYMm = 0.0,
        string parameters = "") => $$"""
        {
          "schemaVersion": "0.16",
          "name": "detector-extent",
          {{parameters}}
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.0, {{sourceYMm}}, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": {{volts}}, "unit": "V" }{{(cloud is null ? string.Empty : $", \"cloud\": {cloud}")}}
          },
          "fields": [ { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [{{lengthMm}}, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }{{(radius is null ? string.Empty : $", \"radius\": {radius}")}}
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }
          }
        }
        """;

    /// <summary>
    /// A thermal point source inside a cross-section whose one conductor is grounded and
    /// out of the beam's way, with the detector well downstream of the domain.
    /// </summary>
    private static string GroundedSection(int ions, string? radius, double detectorMm = 500.0) => $$"""
        {
          "schemaVersion": "0.16",
          "name": "detector-shadow",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [-15.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 100.0, "unit": "V" },
            "cloud": { "ions": {{ions}}, "seed": 20240101, "temperature": { "value": 300.0, "unit": "K" } }
          },
          "fields": [{
            "type": "solved2d",
            "solve": {
              "minX": { "value": -20, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
              "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
              "cellSize": { "value": 0.5, "unit": "mm" },
              "boundaryIsDiscontinuous": false,
              "electrodes": [
                { "name": "stub", "shape": "rectangle",
                  "minX": { "value": -19.5, "unit": "mm" }, "maxX": { "value": -18.5, "unit": "mm" },
                  "minY": { "value": 3.25, "unit": "mm" }, "maxY": { "value": 4.25, "unit": "mm" },
                  "potential": { "value": 0, "unit": "V" } }
              ]
            }
          }],
          "detector": {
            "planePoint": { "value": [{{detectorMm}}, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }{{(radius is null ? string.Empty : $", \"radius\": {radius}")}}
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 500.0, "unit": "us" }
          }
        }
        """;
}
