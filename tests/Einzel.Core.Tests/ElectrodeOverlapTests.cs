using Einzel.Core.Errors;
using Einzel.Core.Model;
using Xunit.Abstractions;

namespace Einzel.Core.Tests;

/// <summary>
/// Two conductors in one place at two potentials.
/// </summary>
/// <remarks>
/// A Dirichlet mask is built by writing each electrode's nodes in turn, so where
/// two overlap the last one written wins. Where they hold the same thing that is
/// harmless and often deliberate - a shape assembled from overlapping primitives is
/// how a fillet or a shoulder gets built. Where they disagree the region is
/// simultaneously at two potentials, the solve silently picks one, and the field it
/// returns is the field of a geometry nobody described.
/// </remarks>
public sealed class ElectrodeOverlapTests(ITestOutputHelper output)
{
    private static CompiledElectrode Disk(
        string name, double x, double y, double radius, double potential = 0.0, double drive = 0.0) =>
        new()
        {
            Name = name,
            Shape = ElectrodeShape.Disk,
            CenterX = x,
            CenterY = y,
            Radius = radius,
            Potential = potential,
            Taps = drive == 0.0 ? [] : [new CompiledTap(0, drive, 0.0)],
        };

    private static CompiledElectrode Tapped(
        string name, double x, params CompiledTap[] taps) =>
        new()
        {
            Name = name,
            Shape = ElectrodeShape.Disk,
            CenterX = x,
            CenterY = 0.0,
            Radius = 1.0e-3,
            Potential = 0.0,
            Taps = taps,
        };

    private static CompiledElectrode Box(
        string name, double minX, double minY, double maxX, double maxY, double potential = 0.0) =>
        new()
        {
            Name = name,
            Shape = ElectrodeShape.Rectangle,
            MinX = minX,
            MinY = minY,
            MaxX = maxX,
            MaxY = maxY,
            Potential = potential,
        };

    private static List<EinzelError> Check(params CompiledElectrode[] electrodes)
    {
        var errors = new List<EinzelError>();

        ElectrodeOverlap.Check(electrodes, [], "/fields/0/solve", errors);

        return errors;
    }

    [Fact]
    public void TwoDisksAtDifferentPotentialsAreRefused()
    {
        var errors = Check(
            Disk("rodA", 0.0, 0.0, 0.010, potential: 100.0),
            Disk("rodB", 0.015, 0.0, 0.010, potential: -100.0));

        var error = Assert.Single(errors);

        output.WriteLine(error.Constraint);

        Assert.Contains("rodA", error.Constraint, StringComparison.Ordinal);
        Assert.Contains("rodB", error.Constraint, StringComparison.Ordinal);
        Assert.Equal("/fields/0/solve/electrodes", error.Path);
    }

    [Fact]
    public void TwoDisksAtTheSamePotentialAreAllowed()
    {
        // A shape assembled from overlapping primitives is legitimate, and refusing
        // it would be refusing a fillet. What is ill-posed is the disagreement, not
        // the overlap.
        Assert.Empty(Check(
            Disk("shoulderA", 0.0, 0.0, 0.010, potential: 100.0),
            Disk("shoulderB", 0.015, 0.0, 0.010, potential: 100.0)));
    }

    [Fact]
    public void TangentDisksAreAllowed()
    {
        // Exactly touching is a design, not a mistake, and refusing on a
        // floating-point equality would make a legitimate geometry depend on which
        // way the last bit rounded.
        Assert.Empty(Check(
            Disk("left", 0.0, 0.0, 0.010, potential: 100.0),
            Disk("right", 0.020, 0.0, 0.010, potential: -100.0)));
    }

    [Fact]
    public void DisksThatDisagreeOnlyInTheirDriveAreRefused()
    {
        // The case that produced this check: adjacent rods of a multipole hold the
        // same DC and opposite drive, so a potential-only comparison would have
        // called them compatible and let them intersect.
        var errors = Check(
            Disk("rod-0", 0.0, 0.0, 0.010, drive: 300.0),
            Disk("rod-1", 0.015, 0.0, 0.010, drive: -300.0));

        var error = Assert.Single(errors);

        output.WriteLine(error.Constraint);

        Assert.Contains("drive", error.Constraint, StringComparison.Ordinal);
    }

    [Fact]
    public void RectanglesAndDisksAreCheckedToo()
    {
        // A rod through a plate is as ill-posed as a rod through a rod.
        Assert.Single(Check(
            Box("plate", -0.050, -0.001, 0.050, 0.001, potential: 0.0),
            Disk("rod", 0.0, 0.0, 0.005, potential: 500.0)));

        // And the same pair moved apart is not.
        Assert.Empty(Check(
            Box("plate", -0.050, -0.001, 0.050, 0.001, potential: 0.0),
            Disk("rod", 0.0, 0.020, 0.005, potential: 500.0)));

        // Two plates crossing.
        Assert.Single(Check(
            Box("horizontal", -0.050, -0.001, 0.050, 0.001, potential: 0.0),
            Box("vertical", -0.001, -0.050, 0.001, 0.050, potential: 500.0)));
    }

    [Fact]
    public void OneComplaintPerGeometryRatherThanOnePerPair()
    {
        // A rod ratio that is wrong makes every adjacent pair wrong, and a list of
        // nine identical complaints is harder to act on than one.
        var errors = Check(
            Disk("a", 0.0, 0.0, 0.010, potential: 1.0),
            Disk("b", 0.005, 0.0, 0.010, potential: 2.0),
            Disk("c", 0.010, 0.0, 0.010, potential: 3.0),
            Disk("d", 0.015, 0.0, 0.010, potential: 4.0));

        Assert.Single(errors);
    }

    [Fact]
    public void AnEdgeProfileIsSkippedRatherThanGuessedAt()
    {
        // Stated gap. An edge profile lives on the domain boundary, and a boundary
        // profile touching an interior electrode is a different question from two
        // interior conductors intersecting. A check that guessed would sometimes
        // refuse a legitimate geometry, which is worse than one that sometimes
        // misses.
        var profile = new CompiledElectrode
        {
            Name = "wall",
            Shape = ElectrodeShape.EdgeProfile,
            Edge = GridEdge.Left,
            Potential = 500.0,
        };

        Assert.Empty(Check(profile, Disk("rod", 0.0, 0.0, 0.010, potential: -500.0)));
    }

    [Fact]
    public void ElectrodesThatAgreeOnlyAboutTheirFirstGeneratorAreRefused()
    {
        // The defect a second generator introduced. An electrode may be fed by more
        // than one supply, and DriveAmplitude is the FIRST tap - so a check written
        // against it calls two electrodes identical when they agree about the main RF
        // and differ about a supplementary excitation. The mask keeps whichever was
        // written last, which is a field of a geometry nobody described, arrived at
        // through the one check that exists to prevent exactly that.
        var errors = new List<EinzelError>();

        ElectrodeOverlap.Check(
            [
                Tapped("a", 0.0, new CompiledTap(0, 300.0, 0.0), new CompiledTap(1, 50.0, 0.0)),
                Tapped("b", 0.0, new CompiledTap(0, 300.0, 0.0), new CompiledTap(1, 50.0, 0.5)),
            ],
            [],
            "/fields/0/solve",
            errors);

        var error = Assert.Single(errors);

        Assert.Contains("'a'", error.Constraint, StringComparison.Ordinal);
        Assert.Contains("'b'", error.Constraint, StringComparison.Ordinal);
    }

    [Fact]
    public void ElectrodesThatAgreeAboutEveryGeneratorAreAllowed()
    {
        // The control. Overlapping is not the problem - disagreeing is - and a shape
        // assembled from overlapping primitives is how a fillet gets built.
        var errors = new List<EinzelError>();

        ElectrodeOverlap.Check(
            [
                Tapped("a", 0.0, new CompiledTap(0, 300.0, 0.0), new CompiledTap(1, 50.0, 0.25)),
                Tapped("b", 0.0, new CompiledTap(0, 300.0, 0.0), new CompiledTap(1, 50.0, 0.25)),
            ],
            [],
            "/fields/0/solve",
            errors);

        Assert.Empty(errors);
    }

    [Fact]
    public void AnElectrodeWithAnExtraGeneratorIsNotTheSameElectrode()
    {
        // One tap against two, agreeing on the one they share. Different counts are
        // different excitations, and the shorter one is not a prefix of the longer.
        var errors = new List<EinzelError>();

        ElectrodeOverlap.Check(
            [
                Tapped("a", 0.0, new CompiledTap(0, 300.0, 0.0)),
                Tapped("b", 0.0, new CompiledTap(0, 300.0, 0.0), new CompiledTap(1, 50.0, 0.0)),
            ],
            [],
            "/fields/0/solve",
            errors);

        Assert.Single(errors);
    }

    /// <summary>
    /// Two conductors that agree while the instrument holds and differ while it pushes
    /// are still two conductors in one place at two potentials.
    /// </summary>
    /// <remarks>
    /// <b>The proxy this project keeps meeting.</b> This check asked about the declared
    /// state alone from the day it was written, which was equivalent to the right
    /// question until a solve could carry a sequence. A stage may not move metal -
    /// <c>SameGeometry</c> enforces that - so the overlap is settled once and only the
    /// excitations vary; what would otherwise happen is a field of a geometry nobody
    /// described for exactly the duration of the push, on a document that validated
    /// cleanly. None of the shipped templates is affected, which is what makes this a
    /// guard written before the case rather than a fix.
    /// </remarks>
    [Fact]
    public void ConductorsThatAgreeAtRestAndDifferDuringAStageAreRefused()
    {
        CompiledElectrode[] At(double volts) =>
        [
            Box("plate", 0.0, 0.0, 0.010, 0.010),
            Box("shoulder", 0.004, 0.0, 0.014, 0.010, volts),
        ];

        var errors = new List<EinzelError>();

        // At rest they agree, so the overlap is a fillet and nothing is reported.
        ElectrodeOverlap.Check(
            At(0.0), [new CompiledStage("hold", 1e-6, At(0.0))], "/fields/0/solve", errors);

        Assert.Empty(errors);

        // Push, and the same metal is at 0 V and 400 V at once.
        ElectrodeOverlap.Check(
            At(0.0),
            [
                new CompiledStage("hold", 1e-6, At(0.0)),
                new CompiledStage("push", 2e-6, At(400.0)),
            ],
            "/fields/0/solve",
            errors);

        var error = Assert.Single(errors);

        Assert.Contains("during 'push'", error.Constraint, StringComparison.Ordinal);
        Assert.Contains("400 V", error.Constraint, StringComparison.Ordinal);

        output.WriteLine(error.Constraint);
    }

    /// <summary>A ramp's far end is a state too.</summary>
    /// <remarks>
    /// A phase that ramps carries the electrodes as they stand at both ends, and the
    /// disagreement may live only at the end it is walking toward - the state a check
    /// reading the phase's opening excitations would never see. This is the arm that
    /// matters for a TIMS elution or a mass scan, where the whole point of the phase is
    /// that a potential ends somewhere else.
    /// </remarks>
    [Fact]
    public void ADisagreementOnlyAtTheEndOfARampIsRefused()
    {
        CompiledElectrode[] At(double volts) =>
        [
            Box("plate", 0.0, 0.0, 0.010, 0.010),
            Box("shoulder", 0.004, 0.0, 0.014, 0.010, volts),
        ];

        var errors = new List<EinzelError>();

        ElectrodeOverlap.Check(
            At(0.0),
            [new CompiledStage("elute", 8e-3, At(0.0)) { EndElectrodes = At(60.0) }],
            "/fields/0/solve",
            errors);

        var error = Assert.Single(errors);

        Assert.Contains("during 'elute'", error.Constraint, StringComparison.Ordinal);
        Assert.Contains("60 V", error.Constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two faces written two ways are one face: 0.1 + 0.2 is not 0.3 to the last bit, and a
    /// pair flush there shares no metal. A pair that shares a nanometer does.
    /// </summary>
    [Fact]
    public void FlushToRoundingIsTouchingAndANanometerIsNot()
    {
        const double sum = (0.1 + 0.2) * 1e-3;
        const double written = 0.3e-3;

        // The premise: the first reaches past where the second starts, by rounding alone.
        Assert.True(sum > written);

        CompiledElectrode Outline(string name, double minX, double maxX, double potential) => new()
        {
            Name = name,
            Shape = ElectrodeShape.Polygon,
            Vertices = [(minX, 0.0), (maxX, 0.0), (maxX, 1e-3), (minX, 1e-3)],
            Potential = potential,
        };

        // Taller than the first, so an edge of each could cross one of the other.
        var right = Box("right", written, -1e-3, 1e-3, 2e-3, potential: 5.0);

        Assert.Empty(Check(Box("left", 0.0, 0.0, sum, 1e-3), right));
        Assert.Empty(Check(Outline("left", 0.0, sum, 0.0), right));
        Assert.Empty(Check(Outline("left", 0.0, sum, 0.0), Outline("right", written, 1e-3, 5.0)));

        Assert.Single(Check(Box("left", 0.0, 0.0, written + 1e-9, 1e-3), right));
        Assert.Single(Check(Outline("left", 0.0, written + 1e-9, 0.0), right));
        Assert.Single(Check(Outline("left", 0.0, written + 1e-9, 0.0), Outline("right", written, 1e-3, 5.0)));
    }
}
