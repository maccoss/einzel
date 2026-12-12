using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Fields.Solved;
using Einzel.Transport;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// A planar mirror and a basis field set say what their solves said of themselves.
/// </summary>
/// <remarks>
/// Both kept the solver's report on a property nobody read, so a mirror pair's period measured
/// through a mirror that had stopped short of its tolerance, or a voltage set summed from basis
/// fields that had, read exactly like one that had not. Each case here is paired with the same
/// object solved cleanly, which must say nothing.
/// </remarks>
public sealed class UnreadSolveReportTests(ITestOutputHelper output)
{
    private static IonSpecies Peptide => IonSpecies.FromMassToCharge(500.0, 1);

    private static PlanarMirror Mirror(int maximumCycles = 400) => PlanarMirror.Solve(
        MirrorProfile.SingleStage(0.090, 4800.0), boardGap: 0.030, fieldFreeRun: 0.060, cellsPerGap: 16,
        maximumCycles: maximumCycles);

    private static MirrorPairFlight Fly(MirrorPair pair, double electronvolts) =>
        pair.Fly(Peptide, Quantity.From(electronvolts, "eV"), Quantity.From(0.0, "deg"), oscillations: 1);

    /// <summary>The control: a mirror that converged says nothing, and so does every flight through it.</summary>
    [Fact]
    public void ACleanMirrorSaysNothing()
    {
        var mirror = Mirror();
        var pair = new MirrorPair(mirror, 0.2904);
        var flight = Fly(pair, 4000.0);

        Assert.True(mirror.Report.Converged);
        Assert.True(flight.Arrived, $"the control flight ended as {flight.Outcome}");
        Assert.Empty(mirror.Warnings);
        Assert.Empty(pair.Warnings);
        Assert.Empty(flight.Warnings);
    }

    /// <summary>
    /// A mirror that stopped short of its tolerance says so on itself, on the pair and on
    /// every flight, whether or not the ion came back.
    /// </summary>
    [Fact]
    public void AMirrorThatDidNotConvergeSaysSoOnEveryFlight()
    {
        // Stopped after six cycles of the twenty-odd it needs. Asking for a tolerance no solve
        // can reach does not do it: this geometry's residual goes to exactly zero.
        var mirror = Mirror(maximumCycles: 6);
        var pair = new MirrorPair(mirror, 0.2904);

        output.WriteLine($"relative residual {mirror.Report.FinalResidual / mirror.Report.InitialResidual:E2} after {mirror.Report.Cycles} cycles");
        Assert.False(mirror.Report.Converged);

        var returned = Fly(pair, 4000.0);
        var escaped = Fly(pair, 6000.0);

        output.WriteLine($"returned: arrived {returned.Arrived}; escaped: arrived {escaped.Arrived}, {escaped.Outcome}");
        output.WriteLine(mirror.Warnings[0].Message);

        Assert.True(returned.Arrived, $"the 4 keV flight ended as {returned.Outcome}");
        Assert.False(escaped.Arrived, "a 6 keV ion is not turned by a 4.8 kV mirror");

        foreach (var said in new[] { mirror.Warnings, pair.Warnings, returned.Warnings, escaped.Warnings })
        {
            var warning = Assert.Single(said);

            Assert.Equal("field.not-converged", warning.Code);
            Assert.Equal(WarningSeverity.ValidityViolation, warning.Severity);
            Assert.StartsWith("the mirror's solve stopped at a relative residual of", warning.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>What the solver itself found is carried too, and says which solve it was.</summary>
    [Fact]
    public void WhatTheSolverFoundInAMirrorIsCarried()
    {
        PlanarMirror mirror;
        MaximumPrinciple.DisturbForTest.Value = values => values[values.Length / 2] = 1e6;

        try
        {
            mirror = Mirror();
        }
        finally
        {
            MaximumPrinciple.DisturbForTest.Value = null;
        }

        var flight = Fly(new MirrorPair(mirror, 0.2904), 4000.0);

        foreach (var said in new[] { mirror.Warnings, flight.Warnings })
        {
            var warning = Assert.Single(said);

            Assert.Equal("field.outside-applied-range", warning.Code);
            Assert.StartsWith("the mirror's solve: ", warning.Message, StringComparison.Ordinal);
        }
    }

    private static (Grid2D Grid, ElectrodeNodes[] Electrodes) TwoPlates()
    {
        var grid = Grid2D.OverBox(0.0, 0.0, 0.04, 0.02, intervalsX: 32);

        List<(int I, int J)> Column(int i) => [.. Enumerable.Range(0, grid.CountY).Select(j => (i, j))];

        return (grid, [new("left", Column(0)), new("right", Column(grid.CountX - 1))]);
    }

    /// <summary>The control: basis solves that converged say nothing.</summary>
    [Fact]
    public void ACleanBasisSetSaysNothing()
    {
        var (grid, electrodes) = TwoPlates();
        var basis = BasisFieldSet.Solve(grid, electrodes, _ => { }, tolerance: 1e-10);

        Assert.All(basis.Reports, report => Assert.True(report.Converged));
        Assert.Empty(basis.Warnings);
    }

    /// <summary>
    /// Basis solves that stopped short say so once, from the first electrode whose solve did.
    /// </summary>
    [Fact]
    public void BasisSolvesThatDidNotConvergeSaySoOnce()
    {
        var (grid, electrodes) = TwoPlates();
        var basis = BasisFieldSet.Solve(grid, electrodes, _ => { }, maximumCycles: 2);

        output.WriteLine($"relative residuals {string.Join(", ", basis.Reports.Select(r => $"{r.FinalResidual / r.InitialResidual:E2} after {r.Cycles} cycles"))}");

        Assert.All(basis.Reports, report => Assert.False(report.Converged));

        var warning = Assert.Single(basis.Warnings);
        output.WriteLine(warning.Message);

        Assert.Equal("field.not-converged", warning.Code);
        Assert.Equal(WarningSeverity.ValidityViolation, warning.Severity);
        Assert.StartsWith("the basis solve for electrode 'left' stopped at", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>A finding in the second electrode's solve alone names the second electrode.</summary>
    [Fact]
    public void AFindingInOneBasisSolveNamesItsElectrode()
    {
        var (grid, electrodes) = TwoPlates();
        var solves = 0;
        BasisFieldSet basis;

        MaximumPrinciple.DisturbForTest.Value = values =>
        {
            if (solves++ == 1)
            {
                values[values.Length / 2] = 1e6;
            }
        };

        try
        {
            basis = BasisFieldSet.Solve(grid, electrodes, _ => { }, tolerance: 1e-10);
        }
        finally
        {
            MaximumPrinciple.DisturbForTest.Value = null;
        }

        Assert.Equal(2, solves);

        var warning = Assert.Single(basis.Warnings);

        Assert.Equal("field.outside-applied-range", warning.Code);
        Assert.StartsWith("the basis solve for electrode 'right': ", warning.Message, StringComparison.Ordinal);
    }
}
