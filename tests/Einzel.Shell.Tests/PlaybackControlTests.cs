using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>What a person does to the time, on the bar that plays the ions.</summary>
public sealed class PlaybackControlTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-play-bar", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private ViewportOutcome Scene(string example, Action<JsonNode>? edit = null)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, $"{Guid.NewGuid():N}.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-example", example]));

        if (edit is not null)
        {
            var model = JsonNode.Parse(File.ReadAllText(path))!;
            edit(model);
            File.WriteAllText(path, model.ToJsonString());
        }

        return ViewportCommand.Execute(path);
    }

    /// <summary>Open, it starts from the beginning and runs; time takes it to the end, where it stops and can be started again.</summary>
    [Fact]
    public void ItPlaysFromTheStartToTheEnd()
    {
        var bar = new PlaybackControl();
        bar.Open(true);

        // Nothing to play yet.
        Assert.False(bar.On);
        Assert.Null(bar.AtUs);

        bar.Take(Scene("free-flight"));
        Assert.False(bar.On);
        Assert.Null(bar.AtUs);

        bar.Open(true);
        Assert.True(bar.On && bar.Running);
        Assert.Equal(bar.Flights!.StartUs, bar.AtUs);
        Assert.Equal("Pause", bar.PlayText);
        Assert.Equal("1 ion in flight", bar.Count);

        Assert.True(bar.Pass(2.0));
        Assert.Equal(0.25, bar.Fraction, 12);
        Assert.Equal(bar.Flights.EndUs / 4.0, bar.AtUs!.Value, 9);

        Assert.True(bar.Pass(100.0));
        Assert.Equal((1.0, false, "Play again"), (bar.Fraction, bar.Running, bar.PlayText));
        Assert.Equal(bar.Flights.EndUs, bar.AtUs);
        Assert.False(bar.Pass(1.0));

        bar.Toggle();
        Assert.Equal((0.0, true), (bar.Fraction, bar.Running));

        bar.Open(false);
        Assert.Null(bar.AtUs);
        Assert.False(bar.Pass(1.0));
        Assert.Equal((string.Empty, string.Empty, string.Empty), (bar.Clock, bar.Rate, bar.Count));
    }

    /// <summary>Stopped, no time passes; a speed is how much faster it does, and the rate said follows it.</summary>
    [Fact]
    public void ItCanBeStoppedAndSlowed()
    {
        var bar = new PlaybackControl();
        bar.Take(Scene("free-flight"));
        bar.Open(true);

        var ordinary = bar.Rate;
        bar.Choose(0.25);
        bar.Pass(4.0);
        Assert.Equal(0.125, bar.Fraction, 12);
        Assert.NotEqual(ordinary, bar.Rate);

        bar.Toggle();
        Assert.Equal("Play", bar.PlayText);
        Assert.False(bar.Pass(4.0));
        Assert.Equal(0.125, bar.Fraction, 12);

        bar.Toggle();
        Assert.True(bar.Running);
        Assert.Equal(0.125, bar.Fraction, 12);

        // Every speed listed is one that can be chosen, and the ordinary one is there.
        Assert.Contains(1.0, PlaybackControl.Speeds);
        Assert.Equal(PlaybackControl.Speeds.Count, PlaybackControl.SpeedNames.Distinct().Count());
    }

    /// <summary>A step is a fiftieth of the phase it is in, and stops the time; a step back out of a phase is by the one before's.</summary>
    [Fact]
    public void AStepIsAShareOfThePhase()
    {
        var bar = new PlaybackControl();
        bar.Take(Scene("sequenced-extraction"));
        bar.Open(true);

        var (hold, pulse) = (bar.Flights!.Stretches[0], bar.Flights.Stretches[1]);

        bar.Step(forward: true);
        Assert.False(bar.Running);
        Assert.Equal((hold.ToUs - hold.FromUs) / 50.0, bar.AtUs!.Value, 9);

        bar.Step(forward: false);
        bar.Step(forward: false);
        Assert.Equal(0.0, bar.AtUs);

        // To where the pulse begins, on, and back over the boundary.
        bar.Seek(hold.PlaySeconds / bar.Flights.Seconds);
        Assert.Equal(pulse.FromUs, bar.AtUs!.Value, 9);
        bar.Step(forward: true);
        Assert.Equal(pulse.FromUs + ((pulse.ToUs - pulse.FromUs) / 50.0), bar.AtUs!.Value, 9);
        bar.Step(forward: false);
        bar.Step(forward: false);
        Assert.Equal(hold.ToUs - ((hold.ToUs - hold.FromUs) / 50.0), bar.AtUs!.Value, 9);

        bar.Seek(2.0);
        Assert.Equal(bar.Flights.EndUs, bar.AtUs);
        bar.Step(forward: true);
        Assert.Equal(1.0, bar.Fraction);
    }

    /// <summary>A new picture of an edited model stands at the instant the old one did; one with nothing to play closes the bar.</summary>
    [Fact]
    public void AnEditKeepsTheInstant()
    {
        var bar = new PlaybackControl();
        bar.Take(Scene("free-flight"));
        bar.Open(true);
        bar.Pass(2.0);

        var at = bar.AtUs!.Value;
        var fast = Scene("free-flight", m => m["source"]!["accelerationPotential"]!["value"] = 6000.0);

        bar.Take(fast);
        Assert.True(bar.On && bar.Running);
        Assert.Equal(at, bar.AtUs!.Value, 9);
        Assert.True(bar.Fraction > 0.25);

        // Past the end of a flight that is over by then, it is at its end.
        bar.Seek(1.0);
        bar.Take(Scene("free-flight", m => m["source"]!["accelerationPotential"]!["value"] = 60000.0));
        Assert.Equal(1.0, bar.Fraction);

        bar.Take(null);
        Assert.False(bar.On || bar.Running);
        Assert.Null(bar.Flights);
        bar.Take(fast);
        Assert.False(bar.On);
    }
}
