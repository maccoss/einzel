using Einzel.Testing;

using Xunit.Abstractions;

namespace Einzel.Fields.Tests;

/// <summary>
/// The room a measurement makes to follow a build's arrays may be outgrown, and what is read
/// after it has grown is still the truth.
/// </summary>
/// <remarks>
/// Measured in the child, where the process's own reading is the build's alone; beside
/// <c>GridArraysTests</c>, which holds what is tested in this process.
/// </remarks>
[Collection(nameof(MeasuredInAChild))]
public sealed class FollowedRoomTests(MeasuredBuilds builds, ITestOutputHelper output)
{
    /// <summary>
    /// A build that allocates more grid arrays than the measurement made room for is measured
    /// all the same: the storage for following them grows, outside what is charged to the build.
    /// </summary>
    /// <remarks>
    /// Measured in the child, where nothing else allocates, because what is compared is the
    /// process's own reading: in this test host other threads move it by more than the storage
    /// is worth.
    /// </remarks>
    [Fact]
    public void MoreArraysThanTheRoomMadeForThemAreMeasuredAllTheSame()
    {
        var roomy = builds.Optimized(output, "fields", LiveSet.InitialCapacity).Peak;
        var cramped = builds.Optimized(output, "fields", 1).Peak;

        Assert.Equal(40, cramped.Readings);
        Assert.Equal(40, cramped.Collections);
        Assert.Equal(roomy.Tracked, cramped.Tracked);

        // Grown six times to 64, the storage holds 1,072 bytes the build did not.
        Assert.InRange(cramped.Held, roomy.Held - 256, roomy.Held + 256);
        Assert.InRange(cramped.Bound, roomy.Bound - 256, roomy.Bound + 256);
    }

    /// <summary>
    /// A build that outgrows the room made for following its arrays, at the room's real size, is
    /// read at its true peak to within a few kilobytes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The room made before the baseline is 16,384 arrays, 256 kB of storage. Growing it once
    /// replaces that storage; dropping what it replaced would take 256 kB the baseline counted out
    /// of every later reading, and the reading at this build's peak - taken after the growth - would
    /// be that much low. Kept, the reading is the truth.
    /// </para>
    /// <para>
    /// The build holds 8,000,000 bytes, holds and lets go another 8,000,000, allocates 20,000
    /// one-byte arrays it drops, then holds 8,800,000 more: its peak is the first and last together,
    /// and in the child, where nothing else allocates, a reading of it is exact to the few objects
    /// it keeps them in.
    /// </para>
    /// </remarks>
    [Fact]
    public void AReadingAfterTheRoomHasGrownIsTheTruth()
    {
        var peak = builds.Optimized(output, "grow-drop", 1).Peak;
        var truth = (double)(ArraySize.Of(8L * 1_000_000) + ArraySize.Of(8L * 1_100_000));

        // The drop let most of the small arrays be passed over; otherwise this would read twenty
        // thousand times.
        Assert.True(peak.Collections < 100, $"{peak.Collections} readings were taken");

        output.WriteLine($"truth {truth:N0}: {SolveMemoryTests.Describe(peak, 1)}");

        Assert.Equal(20_003, peak.Readings);
        Assert.InRange(peak.Held, truth, truth + 4096);
        Assert.InRange(peak.Least, truth - 4096, truth + 4096);
        Assert.InRange(peak.Bound, truth, truth + 4096);
    }

    /// <summary>
    /// A solve measured four times in one process holds the same each time and leaves nothing
    /// behind: nothing is kept from one solve into the next.
    /// </summary>
    [Theory]
    [InlineData("sphere", 0.000625)]
    [InlineData("rods", 0.0001)]
    public void ARepeatedSolveLeavesNothingBehind(string kind, double size)
    {
        var runs = builds.Optimized(output, kind, size, times: 4).Every;

        output.WriteLine(string.Join("; ", runs.Select(r => $"{r.Least:N0} to {r.Bound:N0}, {r.Retained:N0} left")));

        MemoryVerdict.Repeatable($"the {kind} build", runs);
    }

    /// <summary>
    /// Two repetitions may read differently by what other threads allocated and by no more, and
    /// their own arrays by nothing.
    /// </summary>
    /// <remarks>
    /// The numbers are a Linux runner's: three sphere solves read their arrays' 1,624,424 bytes
    /// and one read 408 more, in the run where other threads had allocated 27,216 bytes. That
    /// is not a build holding something different, and the rule that said so was asking other
    /// threads to be still.
    /// </remarks>
    [Fact]
    public void RepetitionsMayDifferByWhatOtherThreadsAllocated()
    {
        var quiet = new LivePeak(1_624_424, 1_626_568, 1_626_512, 1_624_424, 142, 142, 2880, 25_696, 21_504, 336, 0, null);
        var disturbed = quiet with { Least = 1_624_832, Foreign = 27_216 };

        MemoryVerdict.Repeatable("the runner's sphere", [quiet, quiet, disturbed, quiet]);

        // Further apart than other threads allocated in either run: a different reading.
        var far = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => MemoryVerdict.Repeatable(
            "a build", [quiet, quiet, quiet with { Least = quiet.Least + 27_217, Foreign = 27_216 }]));

        Assert.Contains("read differently", far.Message, StringComparison.Ordinal);

        // With no other thread allocating, exactly.
        var alone = quiet with { Foreign = 0 };

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => MemoryVerdict.Repeatable(
            "a build", [alone, alone, alone with { Least = alone.Least + 8 }]));

        // And its own arrays to the byte, whatever other threads did.
        var arrays = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => MemoryVerdict.Repeatable(
            "a build", [quiet, quiet, quiet with { Tracked = quiet.Tracked + 8 }]));

        Assert.Contains("held different arrays", arrays.Message, StringComparison.Ordinal);

        // Something left alive after a run is a failure whatever the readings.
        var kept = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => MemoryVerdict.Repeatable(
            "a build", [quiet, quiet, quiet with { Retained = 8 }]));

        Assert.Contains("left 8 bytes", kept.Message, StringComparison.Ordinal);
    }
}
