using System.Globalization;

using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Fields.Solved;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// A session's held solutions answer a solve whose geometry they share and whose applied
/// potentials they span (<see cref="SolveReuse"/>).
/// </summary>
/// <remarks>
/// The instrument is two plates in a grounded box, each at its own potential, so the
/// boundary data has two independent directions and no more. Every reused field is compared
/// with the same model solved with no cache in the flow.
/// </remarks>
public sealed class SolveReuseTests(ITestOutputHelper output)
{
    [Fact]
    public void TwoSolvesSpanEveryPairOfVoltagesOnTwoPlates()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Build(100, 0);
            Assert.Equal((1, 0), (cache.Solved, cache.Reused));

            // A multiple of what is held: one solution, scaled.
            var doubled = Build(200, 0);
            Assert.Equal((1, 1), (cache.Solved, cache.Reused));
            Assert.Contains(doubled.Warnings, w => w.Code == "field.reused");

            // A new direction has to be solved, once.
            var second = Build(100, 50);
            Assert.Equal((2, 1), (cache.Solved, cache.Reused));
            Assert.DoesNotContain(second.Warnings, w => w.Code == "field.reused");

            // And from then on any pair is a sum.
            foreach (var (a, b) in new[] { (37.0, -12.0), (-250.0, 80.0), (0.0, 5.0), (0.0, 0.0) })
            {
                var reused = Build(a, b);

                Assert.Contains(reused.Warnings, w => w.Code == "field.reused");

                var worst = WorstDifference(reused.Field, Fresh(a, b).Field);
                var scale = Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));

                output.WriteLine($"({a}, {b}) V: reused against fresh, worst {worst:E2} V");
                Assert.True(worst <= 1e-7 * scale, $"reused field is {worst} V from a fresh solve at ({a}, {b})");
            }

            Assert.Equal((2, 5), (cache.Solved, cache.Reused));
        }
    }

    [Fact]
    public void WithNoCacheInTheFlowNothingIsHeldAndTheFirstSolveInOneIsTheSameBits()
    {
        Assert.Null(SolveReuse.Current);

        var plain = Fresh(100, 50).Field;
        var cache = new SolveReuse();
        IElectrostaticField first;

        using (cache.Use())
        {
            Assert.Same(cache, SolveReuse.Current);
            first = Build(100, 50).Field;
        }

        Assert.Null(SolveReuse.Current);
        Assert.Equal(0.0, WorstDifference(plain, first));

        // Outside the scope the cache is not consulted, whatever it holds.
        Assert.DoesNotContain(Fresh(200, 100).Warnings, w => w.Code == "field.reused");
        Assert.Equal((1, 0), (cache.Solved, cache.Reused));
    }

    /// <summary>
    /// A field added up from two solves carries what each of them said. Two warnings of one code that
    /// say different things are two warnings, and one both of them gave is one.
    /// </summary>
    [Fact]
    public void ASumOfTwoSolvesKeepsWhatEachOfThemWarned()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Keep(1.0, 0.0, "both", "the first alone");
            Keep(0.0, 1.0, "both", "the second alone");

            Assert.True(cache.TryCombine(Mask(3.0, 2.0), 1e-9, out ScalarField2D? sum, out var report, out _));
            Assert.NotNull(sum);

            Assert.Equal(
                ["both", "the first alone", "the second alone"],
                report!.Warnings.Where(w => w.Code == "test.said").Select(w => w.Message).Order());
        }

        static DirichletMask Mask(double left, double right)
        {
            var mask = new DirichletMask(new Grid2D(0.0, 0.0, 1e-3, 9, 9));

            mask.Fix(0, 4, left);
            mask.Fix(8, 4, right);
            return mask;
        }

        void Keep(double left, double right, params string[] said)
        {
            var mask = Mask(left, right);

            cache.Remember(
                mask,
                1e-9,
                new ScalarField2D(mask.Grid),
                new SolveReport(true, 1, 1.0, 0.0, 0.1)
                {
                    Warnings = [.. said.Select(message =>
                        new Einzel.Core.Results.ValidityWarning(
                            "test.said", message, Einzel.Core.Results.WarningSeverity.Qualified))],
                });
        }
    }

    [Fact]
    public void AMovedElectrodeIsAnotherGeometryAndIsSolved()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Build(100, 50);
            Build(100, 50, plateBMm: 13.0);

            Assert.Equal((2, 0), (cache.Solved, cache.Reused));

            // Each geometry is still held, and answers for itself.
            var moved = Build(40, 20, plateBMm: 13.0);

            Assert.Equal((2, 1), (cache.Solved, cache.Reused));
            Assert.True(WorstDifference(moved.Field, Fresh(40, 20, plateBMm: 13.0).Field) <= 1e-5);
        }
    }

    /// <summary>
    /// The two halves of "the same geometry", each made the only thing that differs. A plate
    /// whose faces lie on node planes, moved a whole cell, cuts no arm before or after and
    /// fixes other nodes; a plate between node planes, moved a fifth of a cell, fixes the
    /// same nodes and cuts their neighbors' arms elsewhere.
    /// </summary>
    [Fact]
    public void AGeometryIsComparedNodeByNodeAndCutByCut()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Build(100, 50, plateBMm: 12.0, aligned: true);
            Build(100, 50, plateBMm: 12.25, aligned: true);
            Assert.Equal((2, 0), (cache.Solved, cache.Reused));

            Build(100, 50, plateBMm: 12.1);
            Build(100, 50, plateBMm: 12.15);
            Assert.Equal((4, 0), (cache.Solved, cache.Reused));
        }
    }

    /// <summary>The same two questions asked of a volume, and a voltage change answered.</summary>
    [Fact]
    public void AVolumeGeometryIsComparedTheSameWay()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Volume(100, 6.0, 8.0);
            var again = Volume(-35, 6.0, 8.0);

            Assert.Equal((1, 1), (cache.Solved, cache.Reused));
            Assert.Contains(again.Warnings, w => w.Code == "field.reused");

            IElectrostaticField fresh;

            using (SolveReuse.None())
            {
                fresh = Volume(-35, 6.0, 8.0).Field;
            }

            var worst = 0.0;

            for (var k = 0; k <= 20; k++)
            {
                var at = new Vec3(2e-3 + (k * 0.6e-3), 7.3e-3, 3e-3 + (k * 0.5e-3));

                worst = Math.Max(worst, Math.Abs(again.Field.PotentialAt(at) - fresh.PotentialAt(at)));
            }

            Assert.True(worst <= 1e-6, $"a reused volume field is {worst} V from a fresh solve");

            // A whole cell along x: other nodes fixed, on node planes before and after.
            Volume(100, 7.0, 9.0);
            Assert.Equal((2, 1), (cache.Solved, cache.Reused));

            // Between node planes, moved a fifth of a cell: the same nodes, other cuts.
            Volume(100, 6.3, 7.7);
            Volume(100, 6.5, 7.9);
            Assert.Equal((4, 1), (cache.Solved, cache.Reused));
        }
    }

    private static (IElectrostaticField Field, IReadOnlyList<Core.Results.ValidityWarning> Warnings) Volume(
        double volts, double fromMm, double toMm)
    {
        static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        static string Q(string value) => "{ \"value\": " + value + ", \"unit\": \"mm\" }";

        var text = "{\n"
            + "\"schemaVersion\": \"0.17\", \"name\": \"box\",\n"
            + "\"ion\": { \"massToCharge\": { \"value\": 500.0, \"unit\": \"Da\" }, \"chargeNumber\": 1 },\n"
            + "\"source\": { \"position\": { \"value\": [2, 2, 2], \"unit\": \"mm\" }, \"direction\": { \"value\": [1, 0, 0] },\n"
            + "  \"accelerationPotential\": { \"value\": 10.0, \"unit\": \"V\" } },\n"
            + "\"fields\": [ { \"type\": \"solved3d\", \"solve3d\": {\n"
            + "  \"minX\": " + Q("0") + ", \"maxX\": " + Q("16") + ", \"minY\": " + Q("0") + ", \"maxY\": " + Q("16") + ",\n"
            + "  \"minZ\": " + Q("0") + ", \"maxZ\": " + Q("16") + ", \"cellSize\": " + Q("1") + ", \"tolerance\": 1e-10,\n"
            + "  \"electrodes\": [ { \"name\": \"block\", \"shape\": \"box\",\n"
            + "    \"minX\": " + Q(N(fromMm)) + ", \"maxX\": " + Q(N(toMm)) + ", \"minY\": " + Q("5") + ", \"maxY\": " + Q("9") + ",\n"
            + "    \"minZ\": " + Q("6") + ", \"maxZ\": " + Q("10") + ", \"potential\": { \"value\": " + N(volts) + ", \"unit\": \"V\" } } ] } } ],\n"
            + "\"detector\": { \"planePoint\": { \"value\": [15, 2, 2], \"unit\": \"mm\" }, \"normal\": { \"value\": [-1, 0, 0] } },\n"
            + "\"transport\": { \"mode\": \"trajectory\", \"relativeTolerance\": 1e-9,\n"
            + "  \"maximumFlightTime\": { \"value\": 50, \"unit\": \"us\" } }\n"
            + "}\n";

        var (field, warnings) = FieldAssembly.BuildReported(Compile(Io.ModelJson.Parse(text)));

        return (field, warnings);
    }

    /// <summary>
    /// Two held solutions that nearly coincide span the plane only by cancellation: the sum
    /// that makes (0, 100) out of (1000, 1000) and (1000, 1000.5) has coefficients of two
    /// hundred, and its error is two hundred times theirs. Refused, and solved.
    /// </summary>
    [Fact]
    public void ACombinationByCancellationIsSolvedInstead()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Build(1000, 1000);
            Build(1000, 1000.5);
            var wanted = Build(0, 100);

            Assert.Equal((3, 0), (cache.Solved, cache.Reused));
            Assert.DoesNotContain(wanted.Warnings, w => w.Code == "field.reused");
        }
    }

    [Fact]
    public void ATighterToleranceThanWasHeldIsSolved()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Build(100, 50, tolerance: 1e-8);
            Build(50, 25, tolerance: 1e-11);
            Assert.Equal((2, 0), (cache.Solved, cache.Reused));

            // The tight solution serves a looser request.
            Build(10, 5, tolerance: 1e-8);
            Assert.Equal((2, 1), (cache.Solved, cache.Reused));
        }
    }

    /// <summary>
    /// A driven geometry is solved as patterns at unit weight, so its amplitude is not in
    /// the solve at all: a second amplitude re-solves nothing.
    /// </summary>
    [Fact]
    public void ADrivenGeometryAtAnotherAmplitudeSolvesNothing()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            FieldAssembly.BuildReported(Quadrupole(500));
            var solved = cache.Solved;

            Assert.True(solved >= 1);

            var (_, warnings) = FieldAssembly.BuildReported(Quadrupole(300));

            Assert.Equal(solved, cache.Solved);
            Assert.True(cache.Reused >= 1);
            Assert.Contains(warnings, w => w.Code == "field.reused");
        }
    }

    /// <summary>
    /// An axisymmetric field added up from held ones keeps its axis: a mirror, on which the
    /// radial field is exactly zero, and not a wall the interpolant extrapolates across.
    /// </summary>
    [Fact]
    public void AReusedAxisymmetricFieldKeepsItsAxis()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            FieldAssembly.BuildReported(Lens(500));

            var (reused, warnings) = FieldAssembly.BuildReported(Lens(350));

            Assert.Contains(warnings, w => w.Code == "field.reused");

            IElectrostaticField fresh;

            using (SolveReuse.None())
            {
                fresh = FieldAssembly.BuildReported(Lens(350)).Field;
            }

            var worst = 0.0;

            for (var k = 0; k <= 60; k++)
            {
                var onAxis = new Vec3(20e-3 + (k * 1e-3), 0.0, 0.0);
                var beside = new Vec3(20e-3 + (k * 1e-3), 0.1e-3, 0.0);

                // On the axis there is no radial direction.
                Assert.Equal(0.0, reused.ElectricFieldAt(onAxis).Y);

                worst = Math.Max(worst, (reused.ElectricFieldAt(onAxis) - fresh.ElectricFieldAt(onAxis)).Length);
                worst = Math.Max(worst, (reused.ElectricFieldAt(beside) - fresh.ElectricFieldAt(beside)).Length);
            }

            // Against fields of tens of kilovolts a meter.
            Assert.True(worst < 1e-3, $"a reused axisymmetric field is {worst} V/m from a fresh one near the axis");
        }
    }

    private static CompiledModel Lens(double volts)
    {
        var document = Io.ModelJson.Parse(DeviceTemplates.Read("einzel-lens"));
        var parameters = new Dictionary<string, ParameterDocument>(document.Parameters!, StringComparer.Ordinal);

        parameters["centerPotential"] = parameters["centerPotential"] with { Value = volts };

        return Compile(document with { Parameters = parameters });
    }

    private static CompiledModel Quadrupole(double amplitude)
    {
        var document = Io.ModelJson.Parse(DeviceTemplates.Read("quadrupole-rf"));
        var parameters = new Dictionary<string, ParameterDocument>(document.Parameters!, StringComparer.Ordinal);

        parameters["rfAmplitude"] = parameters["rfAmplitude"] with { Value = amplitude };

        return Compile(document with { Parameters = parameters });
    }

    private static (IElectrostaticField Field, IReadOnlyList<Core.Results.ValidityWarning> Warnings) Fresh(
        double a, double b, double plateBMm = 12.0)
    {
        // A flow of its own, so no cache a caller holds is in it.
        return Task.Run(() =>
        {
            using var none = new Suppress();
            return Build(a, b, plateBMm);
        }).GetAwaiter().GetResult();
    }

    private static (IElectrostaticField Field, IReadOnlyList<Core.Results.ValidityWarning> Warnings) Build(
        double a, double b, double plateBMm = 12.0, double tolerance = 1e-10, bool aligned = false)
    {
        var (field, warnings) = FieldAssembly.BuildReported(Compile(Io.ModelJson.Parse(Model(a, b, plateBMm, tolerance, aligned))));

        return (field, warnings);
    }

    private static CompiledModel Compile(ModelDocument document)
    {
        var validation = ModelValidator.Validate(document);

        Assert.True(validation.Model is not null, string.Join("; ", validation.Errors.Select(e => e.Constraint)));

        return validation.Model!;
    }

    private static double WorstDifference(IElectrostaticField one, IElectrostaticField other)
    {
        var worst = 0.0;

        for (var i = 0; i <= 40; i++)
        {
            for (var j = 0; j <= 16; j++)
            {
                var at = new Vec3(0.5e-3 + (i * 0.475e-3), -3.6e-3 + (j * 0.45e-3), 0.0);

                worst = Math.Max(worst, Math.Abs(one.PotentialAt(at) - other.PotentialAt(at)));
                worst = Math.Max(worst, (one.ElectricFieldAt(at) - other.ElectricFieldAt(at)).Length * 1e-3);
            }
        }

        return worst;
    }

    private static string Model(double a, double b, double plateBMm, double tolerance, bool aligned)
    {
        static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        static string Plate(string name, string from, string to, string lowY, string highY, string volts) =>
            $"{{ \"name\": \"{name}\", \"shape\": \"rectangle\", "
            + $"\"minX\": {{ \"value\": {from}, \"unit\": \"mm\" }}, \"maxX\": {{ \"value\": {to}, \"unit\": \"mm\" }}, "
            + $"\"minY\": {{ \"value\": {lowY}, \"unit\": \"mm\" }}, \"maxY\": {{ \"value\": {highY}, \"unit\": \"mm\" }}, "
            + $"\"potential\": {{ \"value\": {volts}, \"unit\": \"V\" }} }}";

        return "{\n"
            + "\"schemaVersion\": \"0.17\", \"name\": \"two-plates\",\n"
            + "\"ion\": { \"massToCharge\": { \"value\": 500.0, \"unit\": \"Da\" }, \"chargeNumber\": 1 },\n"
            + "\"source\": { \"position\": { \"value\": [10, 0, 0], \"unit\": \"mm\" }, \"direction\": { \"value\": [1, 0, 0] },\n"
            + "  \"accelerationPotential\": { \"value\": 10.0, \"unit\": \"V\" } },\n"
            + "\"fields\": [ { \"type\": \"solved2d\", \"solve\": {\n"
            + "  \"minX\": { \"value\": 0, \"unit\": \"mm\" }, \"maxX\": { \"value\": 20, \"unit\": \"mm\" },\n"
            + "  \"minY\": { \"value\": -4, \"unit\": \"mm\" }, \"maxY\": { \"value\": 4, \"unit\": \"mm\" },\n"
            + "  \"cellSize\": { \"value\": 0.25, \"unit\": \"mm\" }, \"tolerance\": " + N(tolerance) + ",\n"
            + "  \"electrodes\": [\n"
            + Plate("plateA", "4.1", "5.3", "-2.2", "1.7", N(a)) + ",\n"
            + (aligned
                ? Plate("plateB", N(plateBMm), N(plateBMm + 1.5), "-1.25", "2.5", N(b))
                : Plate("plateB", N(plateBMm), N(plateBMm + 1.4), "-1.3", "2.6", N(b))) + " ] } } ],\n"
            + "\"detector\": { \"planePoint\": { \"value\": [19, 0, 0], \"unit\": \"mm\" }, \"normal\": { \"value\": [-1, 0, 0] } },\n"
            + "\"transport\": { \"mode\": \"trajectory\", \"relativeTolerance\": 1e-9,\n"
            + "  \"maximumFlightTime\": { \"value\": 50, \"unit\": \"us\" } }\n"
            + "}\n";
    }

    /// <summary>Takes any cache out of the calling flow until disposed.</summary>
    private sealed class Suppress : IDisposable
    {
        private readonly IDisposable _inner = SolveReuse.None();

        public void Dispose() => _inner.Dispose();
    }
}
