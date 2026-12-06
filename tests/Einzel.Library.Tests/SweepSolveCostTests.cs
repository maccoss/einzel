using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// An energy sweep solves the field once, not once per member.
/// </summary>
/// <remarks>
/// <para>
/// The deterministic energy sweep behind <c>resolvingPower</c> and <c>transmission</c>
/// called <c>Setup</c> — and so <see cref="FieldAssembly"/> — <b>inside</b> its member
/// loop. An energy offset changes how fast the ion is launched and nothing whatever about
/// the field it flies through, so that was the same solve every time.
/// </para>
/// <para>
/// On the shipped mirror pair it cost <b>249 ms per ion, flat</b>, against a whole solve
/// of about 270 ms — so twenty-one ions took 5.23 s to do one solve's worth of work and
/// twenty-one flights. Hoisting it took the same figure to 1.53 s with every value
/// <b>bit-identical</b>, and the per-ion cost now falls with the ion count as the one
/// fixed solve amortises.
/// </para>
/// <para>
/// It matters most where this project is going. The saving is the solve, so it grows with
/// it: on a volume geometry whose solve is seconds and whose flight is milliseconds it
/// approaches the member count. A 240-evaluation optimiser run at nine members was paying
/// 2,160 solves for 240 distinct fields.
/// </para>
/// </remarks>
public sealed class SweepSolveCostTests(ITestOutputHelper output)
{
    private static CompiledModel Model(string template)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read(template)));
        Assert.True(validation.IsValid, validation.IsValid ? string.Empty : validation.Errors[0].Constraint);
        return validation.Model!;
    }

    /// <summary>
    /// The cheapest of several timings of each piece of work, taken in interleaved rounds.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The minimum because the property is a floor - the statistic
    /// <c>AllocationDoesNotGrowWithStepCount</c> settled on, for the same reason: the runtime
    /// charges one-off costs to whichever window they fire in, and what is being measured is
    /// the work itself.
    /// </para>
    /// <para>
    /// <b>Interleaved, because the test is a ratio.</b> Timing each piece three times in a row
    /// let a burst of load land on one piece and not the others: on a Windows CI runner the
    /// solve came out at 23.2 ms while the 3- and 21-member sweeps came out at 219.8 and
    /// 627.9 ms, seven times this workstation's 30 and 77 against a third of its 68 ms solve
    /// - so the marginal member read 0.98 solves against 0.04 here, on a build that does not
    /// solve per member (the same 0.04 on <c>main</c>). Taken round by round, a load that
    /// lasts long enough to slow one piece slows its neighbours in the same round too. Even so
    /// it failed again on Windows CI, so no assertion rests on it now: the timings are printed
    /// for information, and the test counts field assemblies instead.
    /// </para>
    /// </remarks>
    private static double[] CheapestInterleaved(int rounds, params Action[] work)
    {
        var best = Enumerable.Repeat(double.PositiveInfinity, work.Length).ToArray();

        for (var round = 0; round < rounds; round++)
        {
            for (var k = 0; k < work.Length; k++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                work[k]();
                best[k] = Math.Min(best[k], clock.Elapsed.TotalSeconds);
            }
        }

        return best;
    }

    /// <summary>Adding an energy member must not cost a field solve.</summary>
    /// <remarks>
    /// <para>
    /// <b>Counted, not timed.</b> Whether the sweep solves once or once per member is a number of
    /// field assemblies, and that number does not depend on what else the machine is doing. The
    /// test this replaces compared the marginal member's wall-clock cost against a whole solve's,
    /// and on a shared Windows runner it read the solve three times faster and the member six
    /// times slower than a workstation does - failing on a build that solves once, twice, and
    /// passing in between. The timings are still printed, as information.
    /// </para>
    /// <para>
    /// Three members and twenty-one assemble the same number of fields; putting the solve back
    /// inside the member loop makes the second seven times the first.
    /// </para>
    /// </remarks>
    [Fact]
    public void AddingAnEnergyMemberDoesNotCostAFieldSolve()
    {
        var model = Model("planar-mirror-pair");

        int Builds(int members)
        {
            using (FieldAssembly.CountBuildsForTest(out var counter))
            {
                FiguresOfMerit.Evaluator("resolvingPower", energySpread: 0.03, ions: members)(model);
                return counter.Builds;
            }
        }

        var few = Builds(3);
        var many = Builds(21);

        var timed = CheapestInterleaved(
            3,
            () => FieldAssembly.Build(model),
            () => FiguresOfMerit.Evaluator("resolvingPower", 0.03, 3)(model),
            () => FiguresOfMerit.Evaluator("resolvingPower", 0.03, 21)(model));

        output.WriteLine($"fields assembled: {few} for 3 members, {many} for 21");
        output.WriteLine(
            $"for information: one solve {timed[0] * 1000:F1} ms, 3 members {timed[1] * 1000:F1} ms, "
            + $"21 members {timed[2] * 1000:F1} ms");

        Assert.True(few > 0, "the sweep must assemble its field for the count to mean anything");
        Assert.Equal(few, many);
    }

    /// <summary>
    /// A transmission or confinement sweep in a gas assembles its field once, not once per
    /// member.
    /// </summary>
    /// <remarks>
    /// <para>
    /// In a gas the members of a no-cloud sweep each draw their own collision stream, so they
    /// stay distinct even where the launch makes them alike - a source at rest, or no energy
    /// spread - and the sweep flies all of them. <c>transmission</c> and <c>confined</c>
    /// built the field inside that loop, so a gas sweep of twenty-one members solved
    /// twenty-one times and forwarded the field's warnings twenty-one times. Counted with
    /// zero spread, where only the gas keeps the members apart: three members and twenty-one
    /// assemble one field each way, and with the build back in the loop the counts are the
    /// member counts.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("transmission")]
    [InlineData("confined")]
    public void AGasSweepAssemblesItsFieldOnce(string figure)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(GasTube));
        Assert.True(validation.IsValid, validation.IsValid ? string.Empty : validation.Errors[0].Constraint);
        var model = validation.Model!;

        int Builds(int members)
        {
            using (FieldAssembly.CountBuildsForTest(out var counter))
            {
                FiguresOfMerit.Evaluator(figure, energySpread: 0.0, ions: members)(model);
                return counter.Builds;
            }
        }

        Assert.Equal(1, Builds(3));
        Assert.Equal(1, Builds(21));
    }

    // A field-free tube in a thin gas: the ion arrives, and nothing about the launch tells the
    // members apart, so the sweep is distinct only through the gas.
    private const string GasTube = """
        {
          "schemaVersion": "0.5",
          "name": "gas-sweep-solve-count",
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
            "maximumFlightTime": { "value": 500.0, "unit": "us" },
            "gas": {
              "model": "hardSphere",
              "pressure": { "value": 0.001, "unit": "mbar" },
              "temperature": { "value": 300.0, "unit": "K" },
              "mass": { "value": 28.0134, "unit": "Da" },
              "crossSection": { "value": 2.5e-18, "unit": "m^2" }
            }
          }
        }
        """;

    /// <summary>Hoisting the solve did not move the answer.</summary>
    /// <remarks>
    /// <para>
    /// <b>Asserted on flight time, not on resolving power, and the reason is the whole
    /// point.</b> A first version pinned resolving power to the values this build produced
    /// before the hoist, to full round-trip precision, and <b>failed on Linux</b>: 122623.78
    /// against 123107.75, four parts in a thousand.
    /// </para>
    /// <para>
    /// That is not a regression and not a platform bug. Resolving power is <c>t / 2dt</c>
    /// where <c>dt</c> is a difference of nearly-equal flight times, so <b>catastrophic
    /// cancellation amplifies a last-bit difference into a per-mille one</b> — and last-bit
    /// differences across platforms are ordinary, since <c>exp</c>, <c>pow</c> and friends are
    /// not bit-specified and the JIT makes its own vectorisation and FMA choices.
    /// </para>
    /// <para>
    /// So the regression guard is on the quantity that does <i>not</i> cancel. A flight time
    /// is an accumulation, not a difference, and agrees across platforms to round-off.
    /// </para>
    /// <para>
    /// <b>What it guards is the refactor, not the hoist</b>, and the distinction is worth
    /// being exact about: solving per member gives the <i>identical</i> answer — that is the
    /// whole point of the hoist being bit-identical — so no value assertion can detect it.
    /// The cost test above is what guards the hoist. This guards what the refactor actually
    /// touched: <c>LaunchAt</c>, extracted so one implementation of the energy-to-speed square
    /// root serves both callers, and the field construction moved outside the loop. A wrong
    /// square root there moves a flight time grossly.
    /// </para>
    /// <para>
    /// The bit-identity of the hoist itself was verified at the time, on one machine, by
    /// running both paths — which is the right way to check it and is not something a
    /// hardcoded constant can preserve. <b>Pinning a number this engine produced once, as a
    /// permanent cross-platform assertion, is the anti-pattern the examples corpus exists to
    /// avoid.</b>
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("planar-mirror-pair", 2.796764383083119e-05)]
    [InlineData("einzel-lens", 8.394351041578162e-06)]
    public void HoistingTheSolveDidNotMoveTheAnswer(string template, double flightSeconds)
    {
        var model = Model(template);

        var flight = FiguresOfMerit.Evaluator("flightTime")(model);

        output.WriteLine($"{template,-20} flight {flight:R} s   expected {flightSeconds:R}");

        Assert.NotNull(flight);

        // An accumulation rather than a difference, so a real bound rather than a band
        // chosen to fit. Loose enough for cross-platform libm and JIT differences at the
        // integrator's own 1e-10 tolerance, and orders tighter than a wrong launch speed:
        // treating the energy offset as a velocity fraction is a factor of two in the
        // linear term, which is what this exists to catch.
        Assert.Equal(flightSeconds, flight!.Value, 1e-7 * Math.Abs(flightSeconds));
    }

    /// <summary>The sweep still forms a peak, and its width is not degenerate.</summary>
    /// <remarks>
    /// The complement to the flight-time guard: that checks the launch and the field, this
    /// checks that the members really do differ from one another. A sweep that collapsed to
    /// one energy would give an infinitely sharp peak and an enormous resolving power, which
    /// is the failure a flight time alone cannot see.
    /// </remarks>
    [Theory]
    [InlineData("planar-mirror-pair", 9, 136915.0)]
    [InlineData("planar-mirror-pair", 21, 123108.0)]
    [InlineData("einzel-lens", 9, 27.3155)]
    public void TheSweepFormsThePeakItFormedBefore(string template, int ions, double expected)
    {
        var r = FiguresOfMerit.Evaluator("resolvingPower", energySpread: 0.03, ions: ions)(Model(template));

        Assert.NotNull(r);

        output.WriteLine(
            $"{template,-20} {ions,3} ions   R = {r!.Value,12:N2}   expected {expected,12:N2}"
            + $"   ({Math.Abs(r.Value - expected) / expected:P3})");

        // One per cent, from the cancellation rather than from taste. Linux and Windows
        // differ by up to 0.4 per cent here for the reason in the class remarks, while a
        // sweep that had stopped varying the energy would report an enormous R - so the
        // band is wide enough to be portable and narrow enough to catch that.
        Assert.Equal(expected, r.Value, 0.01 * expected);
    }
}
