using System.Diagnostics;
using System.Globalization;

using Einzel.Commands;
using Einzel.Fields;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// What a window's redraw costs and where: a first draw, redraws after a voltage edit and
/// redraws after a geometry edit, through <see cref="ViewportCommand"/> inside a session's
/// <see cref="HeldSolves"/>, exactly as the shell redraws.
/// </summary>
/// <remarks>
/// A measurement and not a test: it asserts nothing about time, since a time is a statement
/// about a machine, and it runs only when <c>EINZEL_REDRAW_TIMING</c> is set, appending its
/// rows to the file <c>EINZEL_REDRAW_TIMING_OUT</c> names. Each kind of redraw is done three
/// times at three values and the quickest kept.
/// </remarks>
public sealed class RedrawTimingHarness(ITestOutputHelper output) : IDisposable
{
    private static readonly string[] Phases =
        ["field", "mask", "solve", "mesh-warnings", "continuation", "flights", "geometry", "levels"];

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-redraw-timing", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("einzel-lens", "template", "centerPotential", "350;360;370", "gap", "7;7.1;7.2")]
    [InlineData("rectilinear-trap", "template", "pushPotential", "900;950;980", "plateThickness", "1.1;1.2;1.3")]
    [InlineData("parallel-plate-gap-3d", "example", "appliedVolts", "640;700;760", "gap", "12;12.1;12.2")]
    [InlineData("c-trap", "template", "rfAmplitude", "450;460;470", "rodDepth", "6.1;6.2;6.3")]
    [InlineData("astral-3d", "template", "foilVolts", "-2.9;-2.8;-2.7", "boardThickness", "4.1;4.2;4.3")]
    [InlineData("linear-ion-trap-3d", "template", "lensPotential", "21;22;23", "lensThickness", "1.1;1.2;1.3")]
    public void ARedrawIsTimedByPhase(
        string name, string kind, string voltage, string voltages, string length, string lengths)
    {
        if (Environment.GetEnvironmentVariable("EINZEL_REDRAW_TIMING") is null)
        {
            return;
        }

        Assert.Equal(0, Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", name + ".json");

        Assert.Equal(0, Program.Main(["new", path, kind == "template" ? "--from-template" : "--from-example", name]));

        var held = new HeldSolves();
        var rows = new List<string> { Row(name, "first draw", [Draw(path, held)], held) };

        rows.Add(Row(name, "voltage edit", [.. voltages.Split(';').Select(v => Edited(path, voltage, v, held))], held));
        rows.Add(Row(name, "geometry edit", [.. lengths.Split(';').Select(v => Edited(path, length, v, held))], held));

        foreach (var row in rows)
        {
            output.WriteLine(row);
        }

        if (Environment.GetEnvironmentVariable("EINZEL_REDRAW_TIMING_OUT") is { } file)
        {
            File.AppendAllLines(file, rows);
        }
    }

    private static (double Total, PhaseClock.Reading Phases, int Paths) Edited(
        string path, string parameter, string value, HeldSolves held)
    {
        Assert.Equal(0, Program.Main(["outline", path, "--set", $"{parameter}={value}"]));

        return Draw(path, held);
    }

    private static (double Total, PhaseClock.Reading Phases, int Paths) Draw(string path, HeldSolves held)
    {
        using var reading = PhaseClock.Read(out var phases);
        using var session = held.Begin();

        var clock = Stopwatch.StartNew();
        var outcome = ViewportCommand.Execute(path);

        return (clock.Elapsed.TotalMilliseconds, phases, outcome.Trajectories.Count);
    }

    private static string Row(
        string name, string what, (double Total, PhaseClock.Reading Phases, int Paths)[] draws, HeldSolves held)
    {
        var best = draws.MinBy(d => d.Total);

        return string.Join(
            " | ",
            [
                name,
                what,
                best.Total.ToString("F0", CultureInfo.InvariantCulture),
                .. Phases.Select(p => $"{p} {best.Phases.Milliseconds(p).ToString("F0", CultureInfo.InvariantCulture)} x{best.Phases.Count(p)}"),
                $"paths {best.Paths}",
                $"solved {held.Solved} reused {held.Reused}",
            ]);
    }
}
