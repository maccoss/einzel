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

        // A click on an electrode alone is the electrode's.
        selection.Click(null, ViewportElectrodes.Of(scene)[0]);
        Assert.Null(selection.BehindText);
        selection.Click(ViewportFlights.On(next, 0, middle));

        selection.Show(null);
        Assert.Null(selection.Selected);
        selection.Follow(1.0);
        Assert.Null(selection.Selected);
    }
}
