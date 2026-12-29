using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>The ion whose path was clicked.</summary>
/// <remarks>
/// It is followed from one picture to the next, so somebody who drags an electrode sees what becomes of that ion, and along its path while the ions are
/// played. What its card says is <see cref="PickedFlight"/>'s.
/// </remarks>
public sealed class FlightSelection
{
    private ViewportOutcome? _scene;

    /// <summary>The ion, at the place its card is about, or null.</summary>
    public PickedFlight? Selected { get; private set; }

    /// <summary>The electrode its line was clicked in front of, or that hides it, or null.</summary>
    /// <remarks>A beam fills the bore of a lens, and what is behind it has to be reachable too.</remarks>
    public ElectrodeHolding? Behind { get; private set; }

    /// <summary>What the button that goes to that electrode says, or null where there is none.</summary>
    public string? BehindText => Behind is { } behind ? $"Select {behind.Name}" : null;

    /// <summary>Takes a click.</summary>
    /// <param name="ion">The ion there, or null where the click was on none.</param>
    /// <param name="behind">The electrode there as well.</param>
    public void Click(PickedFlight? ion, ElectrodeHolding? behind = null) => (Selected, Behind) = (ion, ion is null ? null : behind);

    /// <summary>Takes in a scene, tried or kept: the same ion at the same instant is still the one selected.</summary>
    /// <param name="scene">The scene, or null.</param>
    public void Show(ViewportOutcome? scene)
    {
        if (!ReferenceEquals(scene, _scene))
        {
            _scene = scene;
            Click(scene is not null && Selected is { } was ? ViewportFlights.Same(scene, was) : null);
        }
    }

    /// <summary>Goes along the path to an instant, where the ions are being played.</summary>
    /// <param name="us">The instant, in microseconds, or null where they are not.</param>
    public void Follow(double? us)
    {
        if (us is { } at && _scene is { } scene && Selected is { } ion && ion.AtUs != at)
        {
            Selected = ViewportFlights.On(scene, ion.Path, at);
        }
    }
}
