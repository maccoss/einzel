using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Fields.Solved;
using Einzel.Io;
using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// A source-free solve whose nodes leave the range of what was applied says so, as a
/// validity violation on its report, and the builders carry that to whoever asked.
/// </summary>
/// <remarks>
/// <para>
/// Every expectation is the principle itself or arithmetic on the numbers a test wrote:
/// 100 V applied and a node set to 486 is 386 V outside, and so on. Nothing here is a
/// number a solve produced.
/// </para>
/// <para>
/// The solvers are correct, so a test cannot declare a geometry that breaks the principle.
/// Three things stand in for a solver that went wrong: a field corrupted by hand and given to
/// the check; a real solve stopped after one cycle from a starting field far outside the
/// range; and, for the seams between the solver and a result,
/// <see cref="MaximumPrinciple.DisturbForTest"/>, which moves one node after the last cycle.
/// </para>
/// </remarks>
public sealed class MaximumPrincipleTests(ITestOutputHelper output)
{
    private const string Code = "field.outside-applied-range";

    /// <summary>A 16 mm grounded square with a 100 V square plate in the middle, 0.5 mm cells.</summary>
    private static DirichletMask Plate2D(double volts = 100.0)
    {
        var grid = new Grid2D(-0.008, -0.008, 0.0005, 33, 33);
        var mask = new DirichletMask(grid);

        mask.FixDirichletEdges((_, _) => 0.0);
        mask.FixRectangle(12, 12, 20, 20, volts);

        return mask;
    }

    /// <summary>A 16 mm grounded cube with a 100 V cube in the middle, 1 mm cells.</summary>
    private static DirichletMask3D Plate3D(double volts = 100.0)
    {
        var grid = new Grid3D(-0.008, -0.008, -0.008, 0.001, 0.001, 0.001, 17, 17, 17);
        var mask = new DirichletMask3D(grid);

        for (var k = 0; k < 17; k++)
        {
            for (var j = 0; j < 17; j++)
            {
                for (var i = 0; i < 17; i++)
                {
                    var face = i == 0 || j == 0 || k == 0 || i == 16 || j == 16 || k == 16;
                    var plate = i is >= 6 and <= 10 && j is >= 6 and <= 10 && k is >= 6 and <= 10;

                    if (plate)
                    {
                        mask.Fix(i, j, k, volts);
                    }
                    else if (face)
                    {
                        mask.Fix(i, j, k, 0.0);
                    }
                }
            }
        }

        return mask;
    }

    [Fact]
    public void ACorrectSolveIsSilentInThePlane()
    {
        var mask = Plate2D();
        var (potential, report) = PoissonSolver2D.Solve(mask);

        Assert.True(report.Converged);
        Assert.Empty(report.Warnings);
        Assert.Null(MaximumPrinciple.Check(mask, potential));
    }

    [Fact]
    public void ACorrectSolveIsSilentInTheVolume()
    {
        var mask = Plate3D();
        var (potential, report) = PoissonSolver3D.Solve(mask);

        Assert.True(report.Converged);
        Assert.Empty(report.Warnings);
        Assert.Null(MaximumPrinciple.Check(mask, potential));
    }

    [Fact]
    public void ANodeAboveEverythingAppliedIsFoundInThePlane()
    {
        var mask = Plate2D();
        var (potential, _) = PoissonSolver2D.Solve(mask);

        // 486 V of 100 applied, at a free node whose position is known.
        potential[5, 7] = 486.0;

        var found = MaximumPrinciple.Check(mask, potential);

        Assert.NotNull(found);
        Assert.Equal(0.0, found.AppliedMinimum);
        Assert.Equal(100.0, found.AppliedMaximum);
        Assert.Equal(1, found.Nodes);
        Assert.Equal(33 * 33, found.TotalNodes);
        Assert.Equal(486.0, found.Extreme);
        Assert.Equal(386.0, found.Excess);
        Assert.Equal(mask.Grid.X(5), found.X);
        Assert.Equal(mask.Grid.Y(7), found.Y);
        Assert.Null(found.Z);

        var warning = found.ToWarning();
        output.WriteLine(warning.ToString());

        Assert.Equal(Code, warning.Code);
        Assert.Equal(WarningSeverity.ValidityViolation, warning.Severity);
        Assert.False(warning.IsSuppressible);
        Assert.Contains("486 V", warning.Message, StringComparison.Ordinal);
        Assert.Contains("0 V to 100 V", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANodeBelowEverythingAppliedIsFoundInTheVolume()
    {
        var mask = Plate3D();
        var (potential, _) = PoissonSolver3D.Solve(mask);

        potential[3, 4, 12] = -50.0;
        potential[2, 2, 2] = -20.0;

        var found = MaximumPrinciple.Check(mask, potential);

        Assert.NotNull(found);
        Assert.Equal(2, found.Nodes);
        Assert.Equal(17 * 17 * 17, found.TotalNodes);
        Assert.Equal(-50.0, found.Extreme);
        Assert.Equal(50.0, found.Excess);
        Assert.Equal(mask.Grid.X(3), found.X);
        Assert.Equal(mask.Grid.Y(4), found.Y);
        Assert.Equal(mask.Grid.Z(12), found.Z);
        Assert.Equal(WarningSeverity.ValidityViolation, found.ToWarning().Severity);
    }

    [Fact]
    public void ANodeThatIsNotANumberIsFound()
    {
        // Every comparison with NaN is false, so a check written as "above the ceiling or
        // below the floor" passes a field that diverged all the way.
        var plane = Plate2D();
        var (potential2, _) = PoissonSolver2D.Solve(plane);
        potential2[5, 7] = double.NaN;

        var volume = Plate3D();
        var (potential3, _) = PoissonSolver3D.Solve(volume);
        potential3[3, 4, 12] = double.PositiveInfinity;

        var found2 = MaximumPrinciple.Check(plane, potential2);
        var found3 = MaximumPrinciple.Check(volume, potential3);

        Assert.NotNull(found2);
        Assert.NotNull(found3);
        Assert.Equal(1, found2.Nodes);
        Assert.Equal(1, found3.Nodes);
        Assert.Contains("not a finite number", found2.ToWarning().Message, StringComparison.Ordinal);
        Assert.Contains("not a finite number", found3.ToWarning().Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheToleranceIsAFractionOfWhatWasApplied()
    {
        // 100 V applied, so the allowance is this many volts.
        var allowed = 100.0 * MaximumPrinciple.ToleranceFraction;

        var mask = Plate2D();
        var (potential, _) = PoissonSolver2D.Solve(mask);

        // A tenth of the tolerance outside, on each side: an iterate short of converged.
        potential[5, 7] = 100.0 + (0.1 * allowed);
        potential[6, 7] = -0.1 * allowed;
        Assert.Null(MaximumPrinciple.Check(mask, potential));

        // Ten times the tolerance outside.
        potential[5, 7] = 100.0 + (10.0 * allowed);
        var found = MaximumPrinciple.Check(mask, potential);

        Assert.NotNull(found);
        Assert.Equal(1, found.Nodes);

        // The scale is what was applied, so in the same box a thousand times larger the
        // excess that was a finding is inside the allowance.
        var large = Plate2D(1e5);
        var (scaled, _) = PoissonSolver2D.Solve(large);
        scaled[5, 7] = 1e5 + (10.0 * allowed);
        Assert.Null(MaximumPrinciple.Check(large, scaled));
    }

    [Fact]
    public void AMicrovoltPerVoltOutsideIsAlwaysAFinding()
    {
        // The probes above are multiples of the tolerance itself, so they scale with whatever
        // value it holds and would pass it loosened a million times. This one is fixed: a part
        // per million of what was applied - ACC-1's whole budget, on a potential - is outside,
        // whatever the constant says.
        var mask = Plate2D();
        var (potential, _) = PoissonSolver2D.Solve(mask);

        potential[5, 7] = 100.0 + (1e-6 * 100.0);

        var found = MaximumPrinciple.Check(mask, potential);

        Assert.NotNull(found);
        Assert.Equal(1, found.Nodes);
    }

    [Theory]
    [InlineData(0.0, 1e-9)]
    [InlineData(-1.0, 1e-9)]
    [InlineData(double.NaN, 1e-9)]
    [InlineData(1e-12, 1e-9)]
    [InlineData(1e-5, 1e-3)]
    [InlineData(1e-3, 0.1)]
    [InlineData(1.0, 0.1)]
    [InlineData(double.PositiveInfinity, 0.1)]
    public void TheAllowanceWidensWithTheResidualAndNoFurtherThanATenth(double residualRatio, double expected)
    {
        // A hundred times the residual the solve stopped at, never below a part per billion and
        // never above a tenth of the applied scale. A ratio that is not a positive number - an
        // already-solved field, or one nobody measured - widens nothing.
        Assert.Equal(expected, MaximumPrinciple.AllowanceFraction(residualRatio), 15);
    }

    [Fact]
    public void ANodeTheResidualAccountsForIsNotAFinding()
    {
        // 100.001 V where 100 is the most applied: a millionth of a hundred volts is 1e-5 of the
        // scale, outside a part per billion and inside a hundred times a residual of 1e-6.
        var mask = Plate2D();
        var (potential, _) = PoissonSolver2D.Solve(mask);
        potential[5, 7] = 100.001;

        Assert.NotNull(MaximumPrinciple.Check(mask, potential));
        Assert.NotNull(MaximumPrinciple.Check(mask, potential, 1e-8));
        Assert.Null(MaximumPrinciple.Check(mask, potential, 1e-6));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void AnAppliedValueThatIsNotFiniteIsAFinding(double applied)
    {
        // A range that ignored a NaN applied value would be a range of what happened to be
        // finite, and the solve beside it would read as inside. An infinity is worse than
        // ignored if taken in: as an end of the range it makes the tolerance infinite, which
        // accepts every node. Moved after a correct solve, so every node is finite and only
        // the applied value can say anything is wrong.
        var plane = Plate2D();
        var (potential2, _) = PoissonSolver2D.Solve(plane);
        plane.Fix(16, 16, applied);

        var volume = Plate3D();
        var (potential3, _) = PoissonSolver3D.Solve(volume);
        volume.Fix(8, 8, 8, applied);

        Assert.NotNull(MaximumPrinciple.Check(plane, potential2));
        Assert.NotNull(MaximumPrinciple.Check(volume, potential3));
    }

    [Fact]
    public void ASolveWithNothingFreeIsCheckedToo()
    {
        // Every node fixed, so the residual is zero before a cycle and the solvers return early.
        // That return is a solve too, and its field reaches whoever asked like any other.
        var plane = new DirichletMask(new Grid2D(0.0, 0.0, 0.001, 5, 5));
        plane.FixRectangle(0, 0, 4, 4, 5.0);

        var volume = new DirichletMask3D(new Grid3D(0.0, 0.0, 0.0, 0.001, 0.001, 0.001, 3, 3, 3));

        for (var k = 0; k < 3; k++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var i = 0; i < 3; i++)
                {
                    volume.Fix(i, j, k, 5.0);
                }
            }
        }

        var (_, quiet2) = PoissonSolver2D.Solve(plane);
        var (_, quiet3) = PoissonSolver3D.Solve(volume);

        Assert.Equal(0, quiet2.Cycles);
        Assert.Equal(0, quiet3.Cycles);
        Assert.Empty(quiet2.Warnings);
        Assert.Empty(quiet3.Warnings);

        using var disturbed = new Disturbed();

        var (_, found2) = PoissonSolver2D.Solve(plane);
        var (_, found3) = PoissonSolver3D.Solve(volume);

        Assert.Equal(Code, Assert.Single(found2.Warnings).Code);
        Assert.Equal(Code, Assert.Single(found3.Warnings).Code);
    }

    [Fact]
    public void ASurfaceBetweenNodesIsPartOfWhatWasAppliedInThePlane()
    {
        // A conductor too thin to hold a node exists only where it cuts arms. Leave the cut
        // potentials out of the range and this correct solve - whose nodes beside the surface
        // sit near 100 V in a box whose every fixed node is at zero - reads as a violation.
        var grid = new Grid2D(-0.008, -0.008, 0.0005, 33, 33);
        var mask = new DirichletMask(grid) { Cuts = new CutLinks(grid) };

        mask.FixDirichletEdges((_, _) => 0.0);
        mask.Cuts.Cut(16, 16, StencilDirection.East, 0.1, 100.0);
        mask.Cuts.Cut(17, 16, StencilDirection.West, 0.9, 100.0);

        var (potential, report) = PoissonSolver2D.Solve(mask);

        output.WriteLine($"beside the surface: {potential[16, 16]:G6} V");

        // The control: the solve really does rise above every fixed node.
        Assert.True(potential[16, 16] > 50.0);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void ASurfaceBetweenNodesIsPartOfWhatWasAppliedInTheVolume()
    {
        var mask = Plate3D(0.0);
        mask.Cuts = new CutLinks3D(mask.Grid);
        mask.Cuts.Cut(3, 3, 3, Arm3D.Up, 0.1, -100.0);
        mask.Cuts.Cut(3, 3, 4, Arm3D.Down, 0.9, -100.0);

        var (potential, report) = PoissonSolver3D.Solve(mask);

        output.WriteLine($"beside the surface: {potential[3, 3, 3]:G6} V");

        Assert.True(potential[3, 3, 3] < -50.0);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void AnEdgeNoNodeHoldsCountsAsZero()
    {
        // A Dirichlet edge nobody pinned falls back to zero a cell outside the grid, so zero
        // is applied even though no node holds it. A plate at 100 V in such a box solves to
        // values between 0 and 100, and the range has to reach down to the zero.
        var grid = new Grid2D(-0.008, -0.008, 0.0005, 33, 33);
        var mask = new DirichletMask(grid);
        mask.FixRectangle(12, 12, 20, 20, 100.0);

        var (potential, report) = PoissonSolver2D.Solve(mask);

        Assert.True(potential[0, 0] < 50.0);
        Assert.Empty(report.Warnings);

        var volume = new DirichletMask3D(new Grid3D(-0.008, -0.008, -0.008, 0.001, 0.001, 0.001, 17, 17, 17));
        volume.Fix(8, 8, 8, -100.0);

        var (potential3, report3) = PoissonSolver3D.Solve(volume);

        Assert.True(potential3[0, 0, 0] > -50.0);
        Assert.Empty(report3.Warnings);
    }

    [Fact]
    public void NothingAppliedIsNothingToCompareWith()
    {
        // Every edge a mirror and no conductor: the potential is defined up to a constant.
        var grid = new Grid2D(0.0, 0.0, 0.001, 9, 9);
        var mask = new DirichletMask(grid)
        {
            LeftEdge = EdgeCondition.Neumann,
            RightEdge = EdgeCondition.Neumann,
            BottomEdge = EdgeCondition.Neumann,
            TopEdge = EdgeCondition.Neumann,
        };

        var field = new ScalarField2D(grid);
        field.Values.Fill(5.0);

        Assert.Null(MaximumPrinciple.Check(mask, field));

        // The control: the same field in a box with one grounded edge is 5 V outside.
        mask.LeftEdge = EdgeCondition.Dirichlet;
        Assert.NotNull(MaximumPrinciple.Check(mask, field));
    }

    [Fact]
    public void TheInterpolantOvershootsAndThatIsNotAViolation()
    {
        // A cubic through the step at a conductor overshoots by construction. The check is
        // about nodes, so a field whose interpolant exceeds what was applied is still clean.
        var mask = Plate2D();
        var (potential, report) = PoissonSolver2D.Solve(mask);
        var interpolant = new BicubicInterpolant(potential);
        var highest = double.NegativeInfinity;

        for (var y = -0.003; y <= 0.003; y += 0.00005)
        {
            for (var x = -0.003; x <= 0.003; x += 0.00005)
            {
                highest = Math.Max(highest, interpolant.Value(x, y));
            }
        }

        output.WriteLine($"interpolated peak {highest:G8} V of 100 applied");

        Assert.True(highest > 100.0 * (1.0 + (10.0 * MaximumPrinciple.ToleranceFraction)));
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void ASolveWithASourceIsExemptInThePlane()
    {
        // grad^2 phi = -1 in a grounded box is positive everywhere inside: above everything
        // applied, and correct.
        var mask = Plate2D(0.0);
        var source = new ScalarField2D(mask.Grid);
        source.Values.Fill(-1e6);

        var (potential, report) = PoissonSolver2D.Solve(mask, source: source);

        Assert.Empty(report.Warnings);

        // The control: the check itself would have called it out, so the silence is the
        // exemption and not a field that happened to stay inside.
        Assert.NotNull(MaximumPrinciple.Check(mask, potential));
    }

    [Fact]
    public void ASolveWithASourceIsExemptInTheVolume()
    {
        var mask = Plate3D(0.0);
        var source = new ScalarField3D(mask.Grid);
        source.Values.Fill(-1e6);

        var (potential, report) = PoissonSolver3D.Solve(mask, source: source);

        Assert.Empty(report.Warnings);
        Assert.NotNull(MaximumPrinciple.Check(mask, potential));
    }

    [Fact]
    public void ASolveStoppedFarShortSaysSoWithoutBeingAsked()
    {
        // Through the solver's own return, with nothing corrupted afterwards: one cycle from
        // a starting field at 1e6 V, in a box whose electrodes hold 0 and 100.
        var plane = Plate2D();
        var guess2 = new ScalarField2D(plane.Grid);
        guess2.Values.Fill(1e6);

        var (_, report2) = PoissonSolver2D.Solve(plane, tolerance: 1e-30, maximumCycles: 1, initialGuess: guess2);

        var volume = Plate3D();
        var guess3 = new ScalarField3D(volume.Grid);
        guess3.Values.Fill(1e6);

        var (_, report3) = PoissonSolver3D.Solve(volume, tolerance: 1e-30, maximumCycles: 1, initialGuess: guess3);

        Assert.False(report2.Converged);
        Assert.False(report3.Converged);
        Assert.Equal(Code, Assert.Single(report2.Warnings).Code);
        Assert.Equal(Code, Assert.Single(report3.Warnings).Code);
    }

    [Fact]
    public void AVolumeSolveThatDivergesSaysSo()
    {
        // A construction that really diverges, found while asking whether a box of mirror
        // faces - where nothing pins the potential but two small conductors - could trip the
        // check on a solve that was fine. Built by hand and handed to the solver with no
        // coarsening function and no declared smallest feature, so nothing stops the
        // rediscretized hierarchy descending and each coarse level is the fine mask PROJECTED,
        // keeping the even-indexed nodes: the cubes at nodes 4-5 and 12-13 sit at 2 and 6, then
        // at 1 and 3, and the three-node level samples 0, 8 and 16 and holds neither. That
        // level has every face a mirror and nothing fixed, a problem with no unique solution,
        // and its correction runs away. What this test holds is that the run-time check names
        // it, from the solver's own return, with nothing touched afterwards.
        //
        // It is a property of that hand-built route, not of anything a document reaches: the
        // Galerkin hierarchy on the same mask converges inside the range (the control below),
        // and the same cubes declared as geometry and built by GeometryBuilder3D are stopped
        // from coarsening by the representability guard (the next test).
        var (_, report) = PoissonSolver3D.Solve(MirroredCubes(), tolerance: 1e-10, maximumCycles: 200, galerkin: false);
        var warning = Assert.Single(report.Warnings);

        output.WriteLine($"projected: converged {report.Converged}, {report.Cycles} cycles, {report.Levels} levels: {warning.Message}");

        Assert.Equal(Code, warning.Code);
        Assert.Equal(WarningSeverity.ValidityViolation, warning.Severity);
        Assert.Contains("1000 V to 1010 V", warning.Message, StringComparison.Ordinal);

        var (_, galerkin) = PoissonSolver3D.Solve(MirroredCubes(), tolerance: 1e-10, maximumCycles: 200, galerkin: true);

        output.WriteLine($"Galerkin: converged {galerkin.Converged}, {galerkin.Cycles} cycles, {galerkin.Levels} levels");

        Assert.True(galerkin.Converged);
        Assert.Empty(galerkin.Warnings);
    }

    [Fact]
    public void TheSameMirroredCubesDeclaredAsGeometryStayInside()
    {
        // The arrangement above, as a document would declare it: two 1.2 mm cubes at 1000 and
        // 1010 V in a 16 mm box whose every face is a mirror, at a 1 mm cell. The builder's
        // coarse levels are guarded, so this is the route the claim "nothing shipped reaches
        // it" rests on.
        static CompiledElectrode3D Cube(string name, double low, double volts) => new()
        {
            Name = name,
            Shape = Electrode3DShape.Box,
            MinX = low, MaxX = low + 0.0012,
            MinY = low, MaxY = low + 0.0012,
            MinZ = low, MaxZ = low + 0.0012,
            Potential = volts,
        };

        var mirror = EdgeCondition.Neumann;
        var geometry = new Geometry3D(
            0.0, 0.0, 0.0, 0.016, 0.016, 0.016, 0.001,
            [Cube("low", 0.0039, 1000.0), Cube("high", 0.0119, 1010.0)])
        {
            Faces = [mirror, mirror, mirror, mirror, mirror, mirror],
        };

        var (_, report) = GeometryBuilder3D.Build(geometry);

        output.WriteLine($"converged {report.Converged}, {report.Cycles} cycles, {report.Levels} levels");

        Assert.True(report.Converged);
        Assert.DoesNotContain(report.Warnings, w => w.Code == Code);
    }

    /// <summary>Two 2x2x2-node cubes at 1000 and 1010 V in a 17-node box whose every face is a mirror.</summary>
    private static DirichletMask3D MirroredCubes()
    {
        var grid = new Grid3D(0.0, 0.0, 0.0, 0.001, 0.001, 0.001, 17, 17, 17);
        var mask = new DirichletMask3D(grid)
        {
            LowerX = EdgeCondition.Neumann,
            UpperX = EdgeCondition.Neumann,
            LowerY = EdgeCondition.Neumann,
            UpperY = EdgeCondition.Neumann,
            LowerZ = EdgeCondition.Neumann,
            UpperZ = EdgeCondition.Neumann,
        };

        for (var d = 0; d < 2; d++)
        {
            for (var e = 0; e < 2; e++)
            {
                for (var f = 0; f < 2; f++)
                {
                    mask.Fix(4 + d, 4 + e, 4 + f, 1000.0);
                    mask.Fix(12 + d, 12 + e, 12 + f, 1010.0);
                }
            }
        }

        return mask;
    }

    /// <summary>Moves one node of chosen solves far outside anything applied, until disposed.</summary>
    private sealed class Disturbed : IDisposable
    {
        private int _solves;

        /// <param name="only">The one solve to disturb, counted from zero, or null for every solve.</param>
        public Disturbed(int? only = null) =>
            MaximumPrinciple.DisturbForTest.Value = values =>
            {
                if (only is null || only == _solves)
                {
                    values[values.Length / 2] = 1e6;
                }

                _solves++;
            };

        public int Solves => _solves;

        public void Dispose() => MaximumPrinciple.DisturbForTest.Value = null;
    }

    private static CompiledModel Compile(string json)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(json));

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => e.Constraint)));

        return validation.Model!;
    }

    /// <summary>Two plates at +-2 V and a small disc, the disc driven when asked.</summary>
    private static string Plane(bool driven) => $$"""
        {
          "schemaVersion": "0.14",
          "name": "deflector",
          "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0, 0, 0], "unit": "mm" },
            "direction": { "value": [0, 0, 1] },
            "accelerationPotential": { "value": 1000, "unit": "V" }
          },
          "fields": [{
            "type": "solved2d",
            "solve": {
              {{(driven ? "\"drive\": { \"frequency\": { \"value\": 1, \"unit\": \"MHz\" }, \"waveform\": \"sinusoid\" }," : string.Empty)}}
              "minX": { "value": -12, "unit": "mm" }, "maxX": { "value": 12, "unit": "mm" },
              "minY": { "value": -5, "unit": "mm" }, "maxY": { "value": 5, "unit": "mm" },
              "cellSize": { "value": 0.25, "unit": "mm" },
              "electrodes": [
                { "name": "upper", "shape": "rectangle",
                  "minX": { "value": -8, "unit": "mm" }, "maxX": { "value": 8, "unit": "mm" },
                  "minY": { "value": 2.1, "unit": "mm" }, "maxY": { "value": 3.1, "unit": "mm" },
                  "potential": { "value": 2, "unit": "V" } },
                { "name": "lower", "shape": "rectangle",
                  "minX": { "value": -8, "unit": "mm" }, "maxX": { "value": 8, "unit": "mm" },
                  "minY": { "value": -3.1, "unit": "mm" }, "maxY": { "value": -2.1, "unit": "mm" },
                  "potential": { "value": -2, "unit": "V" } },
                { "name": "rf", "shape": "disc",
                  "centreX": { "value": 10.6, "unit": "mm" }, "centreY": { "value": 0.1, "unit": "mm" },
                  "radius": { "value": 0.5, "unit": "mm" },
                  {{(driven ? "\"driveAmplitude\": { \"value\": 1, \"unit\": \"V\" }," : string.Empty)}}
                  "potential": { "value": 0, "unit": "V" } }
              ]
            }
          }],
          "detector": { "planePoint": { "value": [0, 0, 50], "unit": "mm" }, "normal": { "value": [0, 0, -1] } },
          "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 20, "unit": "us" } }
        }
        """;

    /// <summary>The same deflector as boxes in a volume.</summary>
    private static string Volume(bool driven)
    {
        static string Box(string name, string x0, string x1, string y0, string y1, string potential, string extra = "") =>
            $$"""
            { "name": "{{name}}", "shape": "box",
              "minX": { "value": {{x0}}, "unit": "mm" }, "maxX": { "value": {{x1}}, "unit": "mm" },
              "minY": { "value": {{y0}}, "unit": "mm" }, "maxY": { "value": {{y1}}, "unit": "mm" },
              "minZ": { "value": 2.03, "unit": "mm" }, "maxZ": { "value": 12.03, "unit": "mm" },
              {{extra}}
              "potential": { "value": {{potential}}, "unit": "V" } }
            """;

        return $$"""
        {
          "schemaVersion": "0.14",
          "name": "deflector-3d",
          "ion": { "massToCharge": { "value": 100, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0, 0, 1.3], "unit": "mm" },
            "direction": { "value": [0, 0, 1] },
            "accelerationPotential": { "value": 1000, "unit": "V" }
          },
          "fields": [{
            "type": "solved3d",
            "solve3d": {
              {{(driven ? "\"drive\": { \"frequency\": { \"value\": 1, \"unit\": \"MHz\" }, \"waveform\": \"sinusoid\" }," : string.Empty)}}
              "minX": { "value": -6.1, "unit": "mm" }, "maxX": { "value": 6.1, "unit": "mm" },
              "minY": { "value": -5.1, "unit": "mm" }, "maxY": { "value": 5.1, "unit": "mm" },
              "minZ": { "value": -0.1, "unit": "mm" }, "maxZ": { "value": 14.1, "unit": "mm" },
              "cellSize": { "value": 0.5, "unit": "mm" },
              "electrodes": [
                {{Box("upper", "-4.05", "4.05", "2.07", "3.07", "2")}},
                {{Box("lower", "-4.05", "4.05", "-3.07", "-2.07", "-2")}},
                {{Box("rf", "4.83", "5.33", "-0.27", "0.23", "0", driven ? "\"driveAmplitude\": { \"value\": 1, \"unit\": \"V\" }," : string.Empty)}}
              ]
            }
          }],
          "detector": { "planePoint": { "value": [0, 0, 13], "unit": "mm" }, "normal": { "value": [0, 0, -1] } },
          "transport": { "mode": "trajectory", "maximumFlightTime": { "value": 20, "unit": "us" } }
        }
        """;
    }

    private static Geometry3D GeometryOf(CompiledSolvedField3D solve) => new(
        solve.MinX, solve.MinY, solve.MinZ,
        solve.MaxX, solve.MaxY, solve.MaxZ,
        solve.CellSize,
        solve.Electrodes,
        solve.Tolerance)
    {
        Drives = solve.Drives,
        Stages = solve.Stages,
        Faces = Geometry3D.FacesOf(solve.Faces),
        ReflectAboutX = solve.ReflectAboutX,
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePlaneBuildersCarryWhatTheSolverSaid(bool driven)
    {
        var solve = Compile(Plane(driven)).Fields[0].Solve!;

        // The control first: undisturbed, every route is silent.
        Assert.DoesNotContain(GeometryBuilder.BuildLeaved(solve).Report.Warnings, w => w.Code == Code);
        Assert.DoesNotContain(GeometryBuilder.SolveChannels(solve)[0].Report.Warnings, w => w.Code == Code);

        using var disturbed = new Disturbed();

        var built = GeometryBuilder.BuildLeaved(solve).Report.Warnings.Where(w => w.Code == Code).ToList();
        var channels = GeometryBuilder.SolveChannels(solve);
        var reported = channels[0].Report.Warnings.Where(w => w.Code == Code).ToList();

        // One finding per solve, and a driven geometry is one solve per pattern.
        Assert.Equal(driven ? 2 : 1, channels.Count);
        Assert.Equal(channels.Count, built.Count);
        Assert.Equal(channels.Count, reported.Count);
        Assert.All(built, w => Assert.Equal(WarningSeverity.ValidityViolation, w.Severity));

        if (driven)
        {
            Assert.StartsWith("basis channel 0,", built[0].Message, StringComparison.Ordinal);
            Assert.StartsWith("basis channel 1,", built[1].Message, StringComparison.Ordinal);
            Assert.StartsWith("basis channel 1,", reported[1].Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain("basis channel", built[0].Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheVolumeBuildersCarryWhatTheSolverSaid(bool driven)
    {
        var geometry = GeometryOf(Compile(Volume(driven)).Fields[0].Solve3D!);

        Assert.DoesNotContain(GeometryBuilder3D.BuildLeaved(geometry).Report.Warnings, w => w.Code == Code);
        Assert.DoesNotContain(GeometryBuilder3D.SolveChannels(geometry)[0].Report.Warnings, w => w.Code == Code);

        using var disturbed = new Disturbed();

        var built = GeometryBuilder3D.BuildLeaved(geometry).Report.Warnings.Where(w => w.Code == Code).ToList();
        var channels = GeometryBuilder3D.SolveChannels(geometry);
        var reported = channels[0].Report.Warnings.Where(w => w.Code == Code).ToList();

        Assert.Equal(driven ? 2 : 1, channels.Count);
        Assert.Equal(channels.Count, built.Count);
        Assert.Equal(channels.Count, reported.Count);

        if (driven)
        {
            Assert.StartsWith("basis channel 0,", built[0].Message, StringComparison.Ordinal);
            Assert.StartsWith("basis channel 1,", built[1].Message, StringComparison.Ordinal);
            Assert.StartsWith("basis channel 1,", reported[1].Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain("basis channel", built[0].Message, StringComparison.Ordinal);
            Assert.Equal(Code, GeometryBuilder3D.Build(geometry).Report.Warnings.Single(w => w.Code == Code).Code);
        }
    }

    [Fact]
    public void AChannelThatIsNotTheFirstNorTheSlowestIsStillReported()
    {
        // A driven build hands back the report of its slowest channel and reads the mesh's
        // findings off its first. A finding kept that way would be lost from any other
        // channel, so only the last solve is disturbed here.
        var plane = Compile(Plane(driven: true)).Fields[0].Solve!;
        var volume = GeometryOf(Compile(Volume(driven: true)).Fields[0].Solve3D!);

        foreach (var only in new[] { 0, 1 })
        {
            using (new Disturbed(only))
            {
                var found = Assert.Single(GeometryBuilder.BuildLeaved(plane).Report.Warnings, w => w.Code == Code);
                Assert.StartsWith($"basis channel {only},", found.Message, StringComparison.Ordinal);
            }

            using (new Disturbed(only))
            {
                var found = Assert.Single(GeometryBuilder.SolveChannels(plane)[0].Report.Warnings, w => w.Code == Code);
                Assert.StartsWith($"basis channel {only},", found.Message, StringComparison.Ordinal);
            }

            using (new Disturbed(only))
            {
                var found = Assert.Single(GeometryBuilder3D.BuildLeaved(volume).Report.Warnings, w => w.Code == Code);
                Assert.StartsWith($"basis channel {only},", found.Message, StringComparison.Ordinal);
            }

            using (new Disturbed(only))
            {
                var found = Assert.Single(GeometryBuilder3D.SolveChannels(volume)[0].Report.Warnings, w => w.Code == Code);
                Assert.StartsWith($"basis channel {only},", found.Message, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TheAssemblyCarriesItAndTheBareBuildRefuses(bool volume, bool driven)
    {
        var model = Compile(volume ? Volume(driven) : Plane(driven));
        var kind = volume ? "solved3d" : "solved2d";

        // Undisturbed, the assembly is silent about it and the bare build hands back a field.
        Assert.DoesNotContain(FieldAssembly.BuildReported(model).Warnings, w => w.Code == Code);
        Assert.NotNull(FieldAssembly.Build(model));

        using var disturbed = new Disturbed();

        var warnings = FieldAssembly.BuildReported(model).Warnings.Where(w => w.Code == Code).ToList();

        Assert.Equal(driven ? 2 : 1, warnings.Count);
        Assert.All(warnings, w => Assert.False(w.IsSuppressible));
        Assert.All(warnings, w => Assert.StartsWith($"field element 0 ({kind}): ", w.Message, StringComparison.Ordinal));

        // A bare field has no envelope to carry a violation on, so it is refused, not hidden.
        var refused = Assert.Throws<EinzelException>(() => FieldAssembly.Build(model));
        Assert.Contains("outside the range of everything applied", refused.Errors[0].Constraint, StringComparison.Ordinal);

        // The machine-readable name of what was found leads, so `einzel test --json` carries
        // it; and the advice is not to go and read the residual, which met its tolerance.
        Assert.StartsWith($"{Code}: ", refused.Errors[0].Constraint, StringComparison.Ordinal);
        Assert.DoesNotContain("residual and the convergence factor", refused.Errors[0].Suggestion, StringComparison.Ordinal);
        Assert.Contains("whatever its residual says", refused.Errors[0].Suggestion, StringComparison.Ordinal);
    }
}
