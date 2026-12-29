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

    // As it was asked for. A tried picture may have no such ion, or lose it before that instant, and the one after it has both again.
    private PickedFlight? _asked;

    /// <summary>The ion, at the place its card is about, or null where none was clicked or the picture has not got it.</summary>
    public PickedFlight? Selected { get; private set; }

    /// <summary>The electrode its line was clicked in front of, or that hides it, or null.</summary>
    /// <remarks>A beam fills the bore of a lens, and what is behind it has to be reachable too.</remarks>
    public ElectrodeHolding? Behind { get; private set; }

    /// <summary>What the button that goes to that electrode says, or null where there is none.</summary>
    public string? BehindText => Behind is { } behind ? $"Select {behind.Name}" : null;

    /// <summary>Takes a click.</summary>
    /// <param name="ion">The ion there, or null where the click was on none.</param>
    /// <param name="electrode">The electrode there as well.</param>
    /// <param name="mark">Whether a source, a detector or a plane is what was clicked.</param>
    /// <remarks>
    /// An ion stays selected when an electrode or a mark is clicked after it: what they are clicked for is to be moved, and what that does to the ion is
    /// the question. A click on nothing lets it go.
    /// </remarks>
    public void Click(PickedFlight? ion, ElectrodeHolding? electrode = null, bool mark = false)
    {
        Behind = ion is null ? null : electrode;

        if (ion is not null || (electrode is null && !mark))
        {
            _asked = ion;
            Resolve();
        }
    }

    /// <summary>Takes that the electrode behind it has been gone to.</summary>
    public void WentBehind() => Behind = null;

    /// <summary>Takes in a scene, tried or kept: the same ion at the instant asked for is still the one selected, wherever the picture has it.</summary>
    /// <param name="scene">The scene, or null, which forgets the ion.</param>
    public void Show(ViewportOutcome? scene)
    {
        if (ReferenceEquals(scene, _scene))
        {
            return;
        }

        (_scene, Behind) = (scene, null);
        _asked = scene is null ? null : _asked;
        Resolve();
    }

    /// <summary>Goes along the path to an instant, where the ions are being played.</summary>
    /// <param name="us">The instant, in microseconds, or null where they are not.</param>
    public void Follow(double? us)
    {
        if (us is { } at && _asked is { } ion && ion.AtUs != at)
        {
            _asked = ion with { AtUs = at };
            Resolve();
        }
    }

    // By which ion it is and never by its place in a list: the picture clicked may be the one before this scene, still on the screen.
    private void Resolve() => Selected = _asked is { } ion && _scene is { } scene ? ViewportFlights.Same(scene, ion) : null;
}
