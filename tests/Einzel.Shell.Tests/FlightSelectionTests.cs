using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;

namespace Einzel.Shell.Tests;

/// <summary>The ion clicked, and what its card follows.</summary>
public sealed class FlightSelectionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-flight").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>It stays selected in the next picture, goes along with the ions played, and playing starts where it was clicked.</summary>
    [Fact]
    public void ItIsFollowedAndPlayedFrom()
    {
        var path = Path.Combine(_root, "lens.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        var scene = ViewportCommand.Execute(path);
        var flight = scene.Trajectories[0];
        var middle = 0.5 * (flight.TimesUs[0] + flight.TimesUs[^1]);
        var selection = new FlightSelection();

        selection.Show(scene);
        selection.Click(ViewportFlights.On(scene, 0, middle), ViewportElectrodes.Of(scene)[0]);
        Assert.Equal("Select " + ViewportElectrodes.Of(scene)[0].Name, selection.BehindText);
        selection.Show(scene);
        Assert.NotNull(selection.Behind);

        var next = ViewportCommand.Execute(path);
        selection.Show(next);
        Assert.Same(next.Trajectories[0], selection.Selected!.Flight);
        Assert.Equal(middle, selection.Selected.AtUs, 9);
        Assert.Null(selection.BehindText);

        var play = new PlaybackControl();
        play.From(middle);
        Assert.False(play.On);
        play.Take(next);
        play.From(middle);
        Assert.True(play.On && play.Running);
        Assert.Equal(middle, play.AtUs!.Value, 6);

        selection.Follow(null);
        Assert.Equal(middle, selection.Selected.AtUs, 9);
        selection.Follow(1e9);
        Assert.Equal(flight.TimesUs[^1], selection.Selected.AtUs);
        play.From(1e9);
        Assert.True(play.On && !play.Running);

        // An electrode or a mark clicked after it is to be moved, with the ion followed; a click on nothing lets it go.
        selection.Click(ViewportFlights.On(next, 0, middle), ViewportElectrodes.Of(scene)[0]);
        selection.Click(null, ViewportElectrodes.Of(scene)[0]);
        Assert.Null(selection.BehindText);
        Assert.NotNull(selection.Selected);
        selection.Click(null, null, mark: true);
        Assert.NotNull(selection.Selected);
        selection.Click(ViewportFlights.On(next, 0, middle), ViewportElectrodes.Of(scene)[0]);
        selection.WentBehind();
        Assert.Null(selection.BehindText);
        Assert.NotNull(selection.Selected);
        selection.Click(null);
        Assert.Null(selection.Selected);
        selection.Click(ViewportFlights.On(next, 0, middle));

        selection.Show(null);
        Assert.Null(selection.Selected);
        selection.Follow(1.0);
        Assert.Null(selection.Selected);
        selection.Show(scene);
        Assert.Null(selection.Selected);
    }

    /// <summary>A tried picture where it is lost sooner, or that has not got it, gives it back at the instant clicked when the trial ends.</summary>
    [Fact]
    public void ATrialGivesItBack()
    {
        var path = Path.Combine(_root, "tried.json");
        ProjectCommands.New(path, "template", "einzel-lens");
        var scene = ViewportCommand.Execute(path);
        var flight = scene.Trajectories[0];
        var late = 0.9 * flight.TimesUs[^1];
        var half = flight.TimesUs.Count / 2;
        var sooner = scene with
        {
            Trajectories = [flight with { PointsMm = [.. flight.PointsMm.Take(half)], EnergyEv = [.. flight.EnergyEv.Take(half)], TimesUs = [.. flight.TimesUs.Take(half)] }],
        };
        var selection = new FlightSelection();

        selection.Show(scene);
        selection.Click(ViewportFlights.On(scene, 0, late));
        selection.Show(sooner);
        Assert.Equal(flight.TimesUs[half - 1], selection.Selected!.AtUs);
        selection.Show(scene with { Trajectories = [] });
        Assert.Null(selection.Selected);
        selection.Show(scene);
        Assert.Equal(late, selection.Selected!.AtUs);
        Assert.Same(flight, selection.Selected.Flight);

        // Clicked in the picture before this one, which is still on the screen, with more ions in it than there are now.
        var more = scene with { Trajectories = [flight, flight with { Member = 2 }, flight with { Member = 3 }] };
        selection.Click(ViewportFlights.On(more, 2, late));
        Assert.Null(selection.Selected);
        selection.Follow(1.0);
        Assert.Null(selection.Selected);
        selection.Click(ViewportFlights.On(more, 0, late));
        Assert.Same(flight, selection.Selected!.Flight);
    }
}
