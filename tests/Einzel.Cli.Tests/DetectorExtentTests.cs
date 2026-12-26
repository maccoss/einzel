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
/// exactly zero - a Gaussian beam through a disk is a Rayleigh fraction, through a strip an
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
    /// A parallel Gaussian beam through a disk: the fraction inside is the Rayleigh
    /// distribution's, <c>1 - exp(-R^2 / 2 sigma^2)</c>, and the rest is one named loss.
    /// </summary>
    [Fact]
    public void AParallelGaussianBeamThroughADiskIsTheRayleighFraction()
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
    /// A thermal point source diverges with a known angle, so the fraction a disk a meter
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
    public void AThermalBeamOfKnownDivergenceThroughADiskIsTheRayleighFraction()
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
    /// An unbounded analytic field is instrument everywhere along the directions it pushes,
    /// so an ion it deflected beyond the solved domains is not called an escapee - and one
    /// that pushes only along the detector normal leaves the transverse shadow as it was.
    /// </summary>
    /// <remarks>
    /// The same grounded section and thermal packet as the shadow test above, which warns.
    /// A uniform 1 V/m transverse field filling all space - a deflector - carries the beam
    /// sideways, and the run is silent; the same field along x, the detector normal, keeps
    /// the warning. The box's own axes are checked exactly against the kinds' geometry.
    /// </remarks>
    [Fact]
    public void AnUnboundedDeflectorOpensTheShadowAlongTheAxesItPushes()
    {
        static string WithField(string field) => GroundedSection(600, radius: null)
            .Replace("\"fields\": [{", "\"fields\": [" + field + ", {", StringComparison.Ordinal);

        const string Transverse = """{ "type": "uniform", "field": { "value": [0, 1, 0], "unit": "V/m" } }""";
        const string Axial = """{ "type": "uniform", "field": { "value": [1, 0, 0], "unit": "V/m" } }""";
        const string Magnet = """{ "type": "uniformMagnetic", "fluxDensity": { "value": [0, 0, 1], "unit": "mT" } }""";

        Assert.Contains("\"uniform\"", WithField(Transverse), StringComparison.Ordinal);

        var deflected = FiguresOfMerit.FlyCloud(Compile(WithField(Transverse)));
        var axial = FiguresOfMerit.FlyCloud(Compile(WithField(Axial)));

        Assert.Empty(deflected.DetectorWarnings);
        Assert.Contains(axial.DetectorWarnings, w => w.Code == DetectorTally.BeyondCode);

        static (Core.Geometry.Vec3 Min, Core.Geometry.Vec3 Max) Box(string field) =>
            DetectorTally.InstrumentBox(Compile(WithField(field)))!.Value;

        // Transverse: y opens, x keeps the solved range grown to the detector.
        Assert.True(double.IsInfinity(Box(Transverse).Max.Y));
        Assert.Equal(0.5, Box(Transverse).Max.X, 1e-15);

        // Axial: x opens, y keeps the section's 5 mm.
        Assert.True(double.IsInfinity(Box(Axial).Max.X));
        Assert.Equal(5.0e-3, Box(Axial).Max.Y, 1e-15);

        // A magnetic field along z pushes in x and y.
        Assert.True(double.IsInfinity(Box(Magnet).Max.X));
        Assert.True(double.IsInfinity(Box(Magnet).Max.Y));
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
    /// open run in its counts, though not in what it says: it is still a strip. The fraction a window collects is checked against the first-passage closed
    /// form in <c>CollectingWindowTests</c>; this is the wiring from the document to the
    /// solver, which is the part that has broken before.
    /// </para>
    /// <para>
    /// The extent is honored in both transport modes or it is declared in one and dropped
    /// in the other. On a cross-section the window is a strip and not a disk, and the run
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

        // A radius that covers the face is no window at all - and is still a strip, not a
        // disk: a trajectory run of this model rejects a crossing at y = 0, z = 5 mm that the
        // density, uniform along z, collects. So the note is owed here too.
        Assert.Equal(Collected(open), Collected(covering));
        Assert.Equal(0.0, Lost(covering, DetectorTally.MissedChannel));
        Assert.True(SaysStrip(covering));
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
    /// A phase may not resize the detector: the radius is compiled once and every counting
    /// path reads that one value, so a stage setting the parameter it is written over is
    /// refused at the stage, as a stage that moves an electrode is.
    /// </summary>
    /// <remarks>
    /// Both ends of a ramp are asked, and the controls validate: a stage that sets an
    /// unrelated parameter, and one that sets the radius's parameter to the value it
    /// already has.
    /// </remarks>
    [Theory]
    [InlineData("\"set\": { \"aperture\": { \"value\": 0.5, \"unit\": \"mm\" } }", true)]
    [InlineData("\"ramp\": { \"aperture\": { \"value\": 0.5, \"unit\": \"mm\" } }", true)]
    [InlineData("\"set\": { \"aperture\": { \"value\": 2.0, \"unit\": \"mm\" } }", false)]
    [InlineData("\"set\": { \"other\": { \"value\": 3.0, \"unit\": \"mm\" } }", false)]
    public void APhaseThatResizesTheDetectorIsRefusedAtThePhase(string change, bool refused)
    {
        var text = Beam(
            cloud: null,
            radius: """{ "expression": "aperture", "unit": "mm" }""",
            parameters: $$"""
                "parameters": {
                  "aperture": { "value": 2.0, "unit": "mm", "minimum": 0.1, "maximum": 10.0 },
                  "other": { "value": 1.0, "unit": "mm", "minimum": 0.1, "maximum": 10.0 }
                },
                "sequence": [
                  { "name": "hold", "duration": { "value": 1.0, "unit": "us" } },
                  { "name": "shrink", "duration": { "value": 1.0, "unit": "us" }, {{change}} }
                ],
                """);

        var document = JsonSerializer.Deserialize<ModelDocument>(text, Io.ModelJson.Options)!;
        var (model, errors) = ModelValidator.Validate(document);

        if (!refused)
        {
            Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => $"{e.Path}: {e.Constraint}")));
            Assert.Equal(2.0e-3, model!.DetectorRadiusSi!.Value, 1e-15);
            return;
        }

        var error = Assert.Single(errors);
        Assert.Equal(ErrorCodes.SchemaInvalid, error.Code);
        Assert.Equal("/sequence/1", error.Path);
        Assert.Contains("detector's radius", error.Constraint, StringComparison.Ordinal);
        Assert.Equal(0.5e-3, error.Observed!.Value, 1e-15);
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
    /// On a cylindrical density grid the window is a disk only about the axis, so a radius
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
    /// On a cross-section's density grid that is a mirrored half - its lower edge at y = 0,
    /// so reflecting - every collected cell stands for its image too, and a radius about a
    /// point off that edge is refused rather than collected twice.
    /// </summary>
    [Fact]
    public void AMirroredHalfDensityRefusesARadiusAboutAnOffMirrorPoint()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        static string Half(string planePoint) => DriftTubes.Cartesian(
                ion: DriftTubes.Ion, mobility: DriftTubes.Mobility, flightMicroseconds: 20.0)
            .Replace("\"schemaVersion\": \"0.13\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
            .Replace("\"minY\": { \"value\": -4, \"unit\": \"mm\" }", "\"minY\": { \"value\": 0, \"unit\": \"mm\" }", StringComparison.Ordinal)
            .Replace("[32, 0, 0]", planePoint, StringComparison.Ordinal)
            .Replace(
                "\"normal\": { \"value\": [-1, 0, 0] }",
                "\"normal\": { \"value\": [-1, 0, 0] }, \"radius\": { \"value\": 1.0, \"unit\": \"mm\" }",
                StringComparison.Ordinal);

        Assert.Contains("\"minY\": { \"value\": 0,", Half("[32, 0, 0]"), StringComparison.Ordinal);
        Assert.Contains("[32, 2, 0]", Half("[32, 2, 0]"), StringComparison.Ordinal);

        var path = Path.Combine(_root, "models", "off-mirror.json");
        File.WriteAllText(path, Half("[32, 2, 0]"));

        var refused = Cli("run", path, "--json");

        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("/detector/radius", refused.Stdout + refused.Stderr, StringComparison.Ordinal);
        Assert.Contains("mirrored half", refused.Stdout + refused.Stderr, StringComparison.Ordinal);

        // The control: the same radius centered on the mirror runs.
        Run("on-mirror", Half("[32, 0, 0]"));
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

    /// <summary>
    /// With no radius, the trajectory side of <c>einzel compare</c> counts what it always
    /// counted and says, as a run does, how many of its arrivals had left the instrument.
    /// </summary>
    /// <remarks>
    /// The tube above with a grounded cross-section added whose domain lies wholly above the
    /// axis, from y = 3 to 4 mm. Grown to hold the source and the detector point, both on the
    /// axis, its shadow covers y from 0 to 4 mm and every z, so an arrival below the axis is
    /// outside it. The packet is symmetric about the axis and nothing deflects it there, so
    /// that is about half of them; twenty ions all landing above the axis is a chance of one
    /// in a million.
    /// </remarks>
    [Fact]
    public void TheTrajectorySideOfAnUnboundedCompareSaysWhatItCountedBeyondTheInstrument()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        const string Uniform = """{ "type": "uniform", "field": { "value": [500, 0, 0], "unit": "V/m" } }""";
        const string Section = """
            {
              "type": "solved2d",
              "solve": {
                "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 32, "unit": "mm" },
                "minY": { "value": 3, "unit": "mm" }, "maxY": { "value": 4, "unit": "mm" },
                "cellSize": { "value": 0.25, "unit": "mm" },
                "boundaryIsDiscontinuous": false,
                "electrodes": [
                  { "name": "stub", "shape": "rectangle",
                    "minX": { "value": 31, "unit": "mm" }, "maxX": { "value": 31.5, "unit": "mm" },
                    "minY": { "value": 3.25, "unit": "mm" }, "maxY": { "value": 3.75, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } }
                ]
              }
            }
            """;

        var text = DriftTubes.Cartesian(
                ion: DriftTubes.Ion, mobility: DriftTubes.Mobility, flightMicroseconds: 2500.0)
            .Replace("\"schemaVersion\": \"0.13\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
            .Replace("\"value\": 2, \"unit\": \"mbar\"", "\"value\": 0.05, \"unit\": \"mbar\"", StringComparison.Ordinal)
            .Replace(Uniform, Uniform + ", " + Section, StringComparison.Ordinal);

        Assert.Contains("\"solved2d\"", text, StringComparison.Ordinal);

        var path = Path.Combine(_root, "models", "beyond.json");
        File.WriteAllText(path, text);

        var compared = ModeComparison.Execute(path, ions: 20);

        // Counted as before - the plane has no edge - and the count is the one the warning
        // is a share of. A scattered ion may still strike the stub on its way.
        var arrived = (int)Math.Round(compared.TrajectoryTransmission * 20);
        Assert.InRange(arrived, 10, 20);

        var warning = Assert.Single(compared.Warnings, w => w.Code == DetectorTally.BeyondCode);
        Assert.Contains($"of {arrived} counted arrival(s)", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The shadow of an axisymmetric solve is the solid of revolution's, so it reaches the
    /// domain's radius on both sides of the axis and in every transverse direction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The grounded section of the tests above, declared cylindrical: a half-plane from the
    /// axis to y = 5 mm, which stands for a body 10 mm across in y and in z. Its shadow along
    /// the x normal is the square |y|, |z| at most 5 mm. The count is asserted exactly against
    /// the ledger, and the fraction against the closed form: each transverse coordinate is
    /// an independent Gaussian, so the fraction outside the square is
    /// <c>1 - (1 - erfc(h / (sigma root 2)))^2</c>.
    /// </para>
    /// <para>
    /// The control is the detector at the domain's own exit, where the packet has had no
    /// length to spread and lands on both sides of the axis well inside the radius: no
    /// warning. Read as a cross-section, the half-plane would bound y to [0, 5 mm] and leave
    /// z open, and half of that packet - everything below the axis - would be warned about.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnAxisymmetricShadowReachesTheRadiusOnBothSidesOfTheAxis()
    {
        const int Ions = 3000;
        const double HalfWidthMm = 5.0;
        const double LengthMm = 515.0;

        var mass = 500.0 * DaltonSi;
        var speed = Math.Sqrt(2.0 * ElementaryChargeSi * 100.0 / mass);
        var sigmaMm = Math.Sqrt(BoltzmannSi * 300.0 / mass) * LengthMm / speed;

        var flight = FiguresOfMerit.FlyCloud(Compile(GroundedSection(Ions, radius: null, cylindrical: true)));

        Assert.Equal(Ions, flight.Arrived.Count);

        static bool Outside(Core.Geometry.Vec3 p) =>
            Math.Abs(p.Y) > HalfWidthMm * 1e-3 || Math.Abs(p.Z) > HalfWidthMm * 1e-3;

        var outside = flight.Events.Count(e => Outside(e.Position));

        var single = Erfc(HalfWidthMm / (sigmaMm * Math.Sqrt(2.0)));
        var expected = 1.0 - ((1.0 - single) * (1.0 - single));
        var standardError = Math.Sqrt(expected * (1.0 - expected) / Ions);

        Assert.InRange(expected, 0.2, 0.8);
        Assert.InRange(
            (double)outside / Ions, expected - (4.0 * standardError), expected + (4.0 * standardError));

        var warning = Assert.Single(flight.DetectorWarnings);
        Assert.Contains($"{outside} of {Ions} counted arrival(s)", warning.Message, StringComparison.Ordinal);

        // The control: arrivals on both sides of the axis, inside the radius, earn nothing.
        var near = FiguresOfMerit.FlyCloud(Compile(GroundedSection(500, radius: null, detectorMm: 20.0, cylindrical: true)));

        Assert.Equal(500, near.Arrived.Count);
        Assert.Contains(near.Events, e => e.Position.Y < 0.0);
        Assert.Contains(near.Events, e => e.Position.Z < 0.0);
        Assert.Empty(near.DetectorWarnings);
    }

    /// <summary>
    /// The box the shadow is taken from holds the mirrored half of a reflected solve, and a
    /// tilted cross-section is unbounded along x as well as along its own invariant axis.
    /// </summary>
    /// <remarks>
    /// Exact. A domain from -20 to 20 mm mirrored about x = 20 mm has an image from 20 to
    /// 60 mm (the detector point is put at 20 mm, so it does not grow the box past that). A cross-section whose extrusion axis is turned about y moves in x as z changes,
    /// so no finite x range bounds it, and too small a box would warn about ions inside the
    /// real geometry's shadow.
    /// </remarks>
    [Fact]
    public void TheShadowBoxHoldsAMirroredHalfAndATiltedExtrusion()
    {
        var mirrored = DetectorTally.InstrumentBox(Compile(GroundedSection(
            10, radius: null, detectorMm: 20.0, solveExtra: """ "reflectAboutX": { "value": 20, "unit": "mm" }, """)))!.Value;

        Assert.Equal(-20e-3, mirrored.Min.X, 1e-15);
        Assert.Equal(60e-3, mirrored.Max.X, 1e-15);

        var tilted = DetectorTally.InstrumentBox(Compile(GroundedSection(
            10, radius: null, solveExtra: """ "tiltHalfTurns": { "value": 0.01, "unit": "1" }, """)))!.Value;

        Assert.True(double.IsNegativeInfinity(tilted.Min.X));
        Assert.True(double.IsPositiveInfinity(tilted.Max.X));
        Assert.Equal(-5e-3, tilted.Min.Y, 1e-15);
        Assert.Equal(5e-3, tilted.Max.Y, 1e-15);

        var straight = DetectorTally.InstrumentBox(Compile(GroundedSection(10, radius: null)))!.Value;

        Assert.Equal(-20e-3, straight.Min.X, 1e-15);
        Assert.Equal(500e-3, straight.Max.X, 1e-15); // grown to hold the detector point
    }

    /// <summary>
    /// <c>einzel preview</c> describes a missed ion as <c>einzel run</c> does.
    /// </summary>
    [Fact]
    public void APreviewOfAMissSaysItMissed()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        string Write(string name, double sourceYMm)
        {
            var path = Path.Combine(_root, "models", $"{name}.json");
            File.WriteAllText(path, Beam(cloud: null, radius: """{ "value": 2.0, "unit": "mm" }""", sourceYMm: sourceYMm));
            return path;
        }

        var miss = PreviewCommand.Execute(Write("miss", 3.0));
        var hit = PreviewCommand.Execute(Write("hit", 1.0));

        Assert.Equal(DetectorTally.MissedOutcome, miss.Outcome);
        Assert.Contains(miss.FlightTime.Warnings, w => w.Code == DetectorTally.MissedCode);

        Assert.Equal("StopConditionMet", hit.Outcome);
        Assert.DoesNotContain(hit.FlightTime.Warnings, w => w.Code == DetectorTally.MissedCode);
    }

    /// <summary>
    /// The deterministic energy sweep a model without a cloud is measured by counts against
    /// the same edge, in both of the loops that fly it.
    /// </summary>
    /// <remarks>
    /// A field-free beam launched 3 mm off axis lands 3 mm off axis at every energy, by
    /// construction. Unbounded every member arrives and the arrival peak and the energy
    /// plateau exist; behind a 2 mm radius none arrives, and neither does.
    /// </remarks>
    [Fact]
    public void TheEnergySweepWithoutACloudIsCountedAgainstTheSameEdge()
    {
        var open = Compile(Beam(cloud: null, radius: null, sourceYMm: 3.0));
        var bounded = Compile(Beam(cloud: null, radius: """{ "value": 2.0, "unit": "mm" }""", sourceYMm: 3.0));

        Assert.NotNull(FiguresOfMerit.Evaluator("arrivalSpread")(open));
        Assert.Null(FiguresOfMerit.Evaluator("arrivalSpread")(bounded));

        Assert.NotNull(FiguresOfMerit.Evaluator("energyPlateau")(open));
        Assert.Null(FiguresOfMerit.Evaluator("energyPlateau")(bounded));
    }

    /// <summary>
    /// A sequence whose packet is flown and then drifts as a density collects that density
    /// through the same window a wholly diffusive run does.
    /// </summary>
    /// <remarks>
    /// Exact accounting. The window changes which name density leaves under and no solver
    /// coefficient, so what the open run collects is what the windowed run collects plus its
    /// <c>missed the detector</c>, to within the ledger's rounding to whole ions, and the
    /// density still in flight at the end of the diffusive phase is the same. What is left is
    /// flown in the last phase from that same density, so it is the same flight both ways and
    /// is counted against the same edge. A cross-section's window is a strip,
    /// and the run says so.
    /// </remarks>
    [Fact]
    public void ASequencedDiffusiveLegCollectsThroughTheSameWindow()
    {
        static SequencedOutcome Fly(string? radius)
        {
            var text = SequencedRunTests.Model
                .Replace("\"schemaVersion\": \"0.6\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
                .Replace(
                    "{ \"name\": \"thermalize\", \"duration\": { \"value\": 20, \"unit\": \"us\" }",
                    "{ \"name\": \"drift\", \"duration\": { \"value\": 2000, \"unit\": \"us\" }",
                    StringComparison.Ordinal)
                .Replace("""{ "type": "fieldFree" }""", """{ "type": "uniform", "field": { "value": [200.0, 0, 0], "unit": "V/m" } }""", StringComparison.Ordinal)
                .Replace("\"value\": 1, \"unit\": \"ms\"", "\"value\": 3, \"unit\": \"ms\"", StringComparison.Ordinal)
                .Replace(
                    "\"normal\": { \"value\": [-1, 0, 0] }",
                    "\"normal\": { \"value\": [-1, 0, 0] }" + (radius is null ? string.Empty : ", \"radius\": " + radius),
                    StringComparison.Ordinal);

            Assert.Contains("\"drift\"", text, StringComparison.Ordinal);
            Assert.Contains("200.0", text, StringComparison.Ordinal);

            var model = Compile(text);

            return SequencedRun.Execute(
                model, Fields.FieldAssembly.BuildReported(model).Field,
                Transport.Collisions.BackgroundGas.FromModel(model.Gas));
        }

        static double Missed(SequencedOutcome run) =>
            run.Losses.Where(l => l.Surface == DetectorTally.MissedChannel).Sum(l => l.Ions);

        static bool SaysStrip(SequencedOutcome run) =>
            run.Warnings.Any(w => w.Code == "detector.radius-as-strip");

        var open = Fly(null);
        var bounded = Fly("""{ "value": 1.0, "unit": "mm" }""");

        // Most of the packet arrived, and the window took a real share and left one.
        Assert.InRange(open.Arrived, 100.0, 200.0);
        Assert.Equal(0.0, Missed(open));
        Assert.False(SaysStrip(open));
        Assert.InRange(bounded.Arrived, 0.1 * open.Arrived, 0.9 * open.Arrived);

        Assert.InRange(bounded.Arrived + Missed(bounded), open.Arrived - 1.0, open.Arrived + 1.0);
        Assert.Equal(open.Phases[1].Population, bounded.Phases[1].Population);
        Assert.True(SaysStrip(bounded));
    }

    /// <summary>
    /// The viewport names a path that crossed the plane outside the detector, and only those.
    /// </summary>
    [Fact]
    public void TheViewportNamesAPathThatMissedTheDetector()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        const double RadiusM = 1.0e-3;
        var path = Path.Combine(_root, "models", "viewport.json");
        File.WriteAllText(path, Beam(
            """{ "ions": 40, "seed": 9, "transverseSpread": { "value": 1.0, "unit": "mm" } }""",
            radius: """{ "value": 1.0, "unit": "mm" }"""));

        var outcome = ViewportCommand.Execute(path, samplesPerPath: 16);

        static double Offset(IReadOnlyList<double> mm) =>
            Math.Sqrt((mm[1] * mm[1]) + (mm[2] * mm[2])) * 1e-3;

        Assert.Contains(outcome.Trajectories, t => t.Fate == DetectorTally.MissedChannel);
        Assert.Contains(outcome.Trajectories, t => t.Fate == "arrived");
        Assert.All(
            outcome.Trajectories,
            t => Assert.Equal(Offset(t.PointsMm[^1]) > RadiusM, t.Fate == DetectorTally.MissedChannel));
    }

    /// <summary>
    /// <c>einzel test</c> carries what qualified a number onto the assertion it passed, so a
    /// transmission an unbounded plane counted beyond the instrument says so there too.
    /// </summary>
    /// <remarks>
    /// The expectation is exact: nothing in the section is in the beam's way, so every ion
    /// crosses the plane and the transmission is one. The control is the same model with a
    /// radius wide enough to hold every crossing, which passes the same assertion with no
    /// such warning - and both pass, because a warning never changes a verdict.
    /// </remarks>
    [Fact]
    public void ATestAssertionCarriesTheWarningItsFigureEarned()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        void Write(string name, string? radius)
        {
            File.WriteAllText(
                Path.Combine(_root, "models", $"{name}.json"), GroundedSection(200, radius));
            File.WriteAllText(
                Path.Combine(_root, "tests", $"{name}.json"),
                $$"""
                {
                  "model": "../models/{{name}}.json",
                  "expect": [ { "figureOfMerit": "transmission", "value": 1.0, "tolerance": 1e-12, "ions": 200 } ]
                }
                """);
        }

        Write("open", radius: null);
        Write("wide", radius: """{ "value": 1000.0, "unit": "mm" }""");

        var run = Cli("test", _root, "--json");
        var tests = JsonNode.Parse(run.Stdout)!["tests"]!.AsArray();

        JsonNode Assertion(string name) => Assert.Single(
            tests, t => t!["name"]!.GetValue<string>() == name)!["assertions"]![0]!;

        static bool SaysBeyond(JsonNode assertion) => assertion["warnings"]!.AsArray()
            .Any(w => w!["code"]!.GetValue<string>() == DetectorTally.BeyondCode);

        Assert.True(Assertion("open")["passed"]!.GetValue<bool>());
        Assert.True(SaysBeyond(Assertion("open")));

        Assert.True(Assertion("wide")["passed"]!.GetValue<bool>());
        Assert.False(SaysBeyond(Assertion("wide")));

        // And the terminal prints it under the number.
        Assert.Contains(DetectorTally.BeyondCode, Cli("test", _root).Stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// The viewport's bundle earns the same warning a run does when an unbounded plane
    /// counted a crossing beyond the instrument, and none when a radius was declared.
    /// </summary>
    [Fact]
    public void TheViewportSaysWhatAnUnboundedPlaneCountedBeyondTheInstrument()
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        ViewportOutcome Draw(string name, string? radius)
        {
            var path = Path.Combine(_root, "models", $"{name}.json");
            File.WriteAllText(path, GroundedSection(60, radius));
            return ViewportCommand.Execute(path, samplesPerPath: 16);
        }

        var open = Draw("open", radius: null);
        var bounded = Draw("bounded", radius: """{ "value": 5.0, "unit": "mm" }""");

        // The shadow is |y| <= 5 mm, so a path labeled arrived beyond it is what the
        // warning counts; at 500 mm a thermal packet puts a real share there.
        var beyond = open.Trajectories.Count(
            t => t.Fate == "arrived" && Math.Abs(t.PointsMm[^1][1]) > 5.0);

        Assert.InRange(beyond, 1, 59);
        var warning = Assert.Single(open.Warnings, w => w.Code == DetectorTally.BeyondCode);
        Assert.StartsWith($"{beyond} of 60 counted arrival(s)", warning.Message, StringComparison.Ordinal);

        Assert.DoesNotContain(bounded.Warnings, w => w.Code == DetectorTally.BeyondCode);
    }

    /// <summary>
    /// Of several species the picture says of the crossings what the run says, word for word: each
    /// species is held to a shadow that holds its own source, and the one that earned it is named.
    /// </summary>
    /// <remarks>
    /// The second species starts 12 mm off the axis of a section that reaches 5 mm and flies
    /// straight, so it lands outside the first one's shadow and inside its own. Where the first is
    /// a single ion nothing is beyond anything; where it is a thermal cloud, part of it is.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachSpeciesIsHeldToTheShadowOfItsOwnSource(bool cloud)
    {
        Assert.Equal(0, Cli("init", _root).ExitCode);

        var model = JsonNode.Parse(GroundedSection(60, radius: null))!.AsObject();
        var ion = model["ion"]!.DeepClone();
        var source = model["source"]!.DeepClone();
        var off = source.DeepClone();
        off["position"]!["value"] = new JsonArray(-15.0, 12.0, 0.0);
        off.AsObject().Remove("cloud");

        if (!cloud)
        {
            source.AsObject().Remove("cloud");
        }

        JsonNode Species(string name, JsonNode from)
        {
            var member = ion.DeepClone();
            member["name"] = name;
            member["source"] = from;

            return member;
        }

        model.Remove("ion");
        model.Remove("source");
        model["schemaVersion"] = "0.36";
        model["species"] = new JsonArray(Species("near", source), Species("off", off));

        // On a cloud the run says it of the transmission, and on one ion of its flight time.
        var ran = Run("species", model.ToJsonString())["flown"]!.AsArray()
            .SelectMany(
                member => (member!["ensemble"]?["transmission"] ?? member["flightTime"])!["warnings"]!.AsArray(),
                (member, warning) => (Name: member!["name"]!.GetValue<string>(), Warning: warning!))
            .Where(w => w.Warning["code"]!.GetValue<string>() == DetectorTally.BeyondCode)
            .Select(w => $"species '{w.Name}': {w.Warning["message"]!.GetValue<string>()}");

        var drawn = ViewportCommand.Execute(Path.Combine(_root, "models", "species.json"), samplesPerPath: 16);
        var said = drawn.Warnings.Where(w => w.Code == DetectorTally.BeyondCode).Select(w => w.Message).ToList();

        Assert.Equal(12.0, drawn.Trajectories[^1].PointsMm[^1][1], 6);
        Assert.Equal(ran, said);
        Assert.Equal(cloud ? 1 : 0, said.Count);
        Assert.All(said, message => Assert.StartsWith("species 'near': ", message, StringComparison.Ordinal));
    }

    /// <summary>
    /// A sequence with a trajectory leg names that leg on the warning an unbounded plane
    /// earns there, so each leg's count can be told apart.
    /// </summary>
    [Fact]
    public void ASequencedLegNamesItselfOnTheBeyondWarning()
    {
        const string Section = """
            { "type": "fieldFree" },
            {
              "type": "solved2d",
              "solve": {
                "minX": { "value": 0, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
                "minY": { "value": 3, "unit": "mm" }, "maxY": { "value": 4, "unit": "mm" },
                "cellSize": { "value": 0.25, "unit": "mm" },
                "boundaryIsDiscontinuous": false,
                "electrodes": [
                  { "name": "stub", "shape": "rectangle",
                    "minX": { "value": 19, "unit": "mm" }, "maxX": { "value": 19.5, "unit": "mm" },
                    "minY": { "value": 3.25, "unit": "mm" }, "maxY": { "value": 3.75, "unit": "mm" },
                    "potential": { "value": 0, "unit": "V" } }
                ]
              }
            }
            """;

        var text = SequencedRunTests.Model
            .Replace("\"schemaVersion\": \"0.6\"", "\"schemaVersion\": \"0.16\"", StringComparison.Ordinal)
            .Replace("[40, 0, 0]", "[20, 0, 0]", StringComparison.Ordinal)
            .Replace("\"value\": 1, \"unit\": \"us\"", "\"value\": 10, \"unit\": \"us\"", StringComparison.Ordinal)
            .Replace("\"value\": 1e-6, \"unit\": \"mbar\"", "\"value\": 1e-12, \"unit\": \"mbar\"", StringComparison.Ordinal)
            .Replace("""{ "type": "fieldFree" }""", Section, StringComparison.Ordinal);

        var model = Compile(text);
        var run = SequencedRun.Execute(
            model, Fields.FieldAssembly.BuildReported(model).Field,
            Transport.Collisions.BackgroundGas.FromModel(model.Gas));

        Assert.Equal(200.0, run.Arrived);

        // The shadow covers y from 0 (the axis, where source and detector sit) to 4 mm, so
        // the packet's lower half - symmetric about the axis - landed outside it.
        var warning = Assert.Single(run.Warnings, w => w.Code == DetectorTally.BeyondCode);
        Assert.StartsWith("trajectory phase 1: ", warning.Message, StringComparison.Ordinal);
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
    private static string GroundedSection(
        int ions, string? radius, double detectorMm = 500.0, bool cylindrical = false, string solveExtra = "") => $$"""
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
              {{(cylindrical ? "\"symmetry\": \"cylindrical\"," : string.Empty)}}
              {{solveExtra}}
              "minX": { "value": -20, "unit": "mm" }, "maxX": { "value": 20, "unit": "mm" },
              "minY": { "value": {{(cylindrical ? 0 : -5)}}, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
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
