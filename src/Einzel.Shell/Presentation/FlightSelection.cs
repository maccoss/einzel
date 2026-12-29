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
    private IReadOnlyList<int>? _flights;

    // As it was asked for. A tried picture may have no such ion, or lose it before that instant, and the one after it has both again.
    private PickedFlight? _asked;

    /// <summary>The ion, at the place its card is about, or null where none was clicked or the picture has not got it.</summary>
    public PickedFlight? Selected { get; private set; }

    /// <summary>It as a saved picture is asked for it, or null.</summary>
    public SelectedIon? Asked => Selected is { } ion ? new SelectedIon(ion.Flight.Member, ion.Flight.Species, ion.AtUs) : null;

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
        (Behind, Refused) = (ion is null ? null : electrode, null);

        if (ion is not null || (electrode is null && !mark))
        {
            _asked = ion;
            Resolve();
        }
    }

    /// <summary>Whether there is an ion in the picture to find.</summary>
    public bool CanFind => Flights.Count > 0;

    /// <summary>Whether there is more than one, so that a card of one has others to go to.</summary>
    public bool Several => Flights.Count > 1;

    /// <summary>The kinds of ion there are to choose from; empty where there is one.</summary>
    public IReadOnlyList<string> Kinds =>
        Flights.Select(p => _scene!.Trajectories[p].Species).OfType<string>().Distinct(StringComparer.Ordinal).ToList() is { Count: > 1 } kinds ? kinds : [];

    /// <summary>The number of the one selected, as its box shows it.</summary>
    public string Number => Selected?.Flight.Member.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>What the button that goes on to one that was lost says, or null where none was, or all were.</summary>
    public string? LostText => Flights.Count(Lost) is > 0 and var lost && lost < Flights.Count ? $"Next lost ({lost} of {Flights.Count})" : null;

    /// <summary>Why the number typed was not gone to, or null.</summary>
    public string? Refused { get; private set; }

    /// <summary>Selects an ion where none was clicked: the first that was lost, which is the one mostly looked for, or the first.</summary>
    /// <param name="us">The instant the ions are played at, or null for where its path ends.</param>
    public void Find(double? us) => Go(Flights.Any(Lost) ? Flights.First(Lost) : Flights.Count > 0 ? Flights[0] : null, us);

    /// <summary>Selects one of the same kind by its number.</summary>
    /// <param name="typed">The number, as typed.</param>
    /// <param name="us">The instant the ions are played at, or null for where its path ends.</param>
    public void ByNumber(string typed, double? us)
    {
        var kind = Selected?.Flight.Species;
        var found = _scene is { } scene && int.TryParse(typed, System.Globalization.NumberStyles.AllowLeadingWhite | System.Globalization.NumberStyles.AllowTrailingWhite, System.Globalization.CultureInfo.InvariantCulture, out var member)
            ? ViewportFlights.Numbered(scene, member, kind) : null;

        if (found is null)
        {
            Refused = _scene is { } drawn && ViewportFlights.Numbers(drawn, kind) is { } numbers ? $"There is no ion {typed.Trim()}. They are numbered {numbers}." : null;
            return;
        }

        Go(found, us);
    }

    /// <summary>Selects one of another kind: the one of the same number, or its first.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="us">The instant the ions are played at, or null for where its path ends.</param>
    public void OfKind(string kind, double? us)
    {
        if (_scene is { } scene && kind != Selected?.Flight.Species)
        {
            Go(ViewportFlights.Numbered(scene, Selected?.Flight.Member ?? 1, kind) ?? Flights.Where(p => scene.Trajectories[p].Species == kind).Select(p => (int?)p).FirstOrDefault(), us);
        }
    }

    /// <summary>Goes to the one after or before, and past the last to the first.</summary>
    /// <param name="by">One, or minus one.</param>
    /// <param name="lost">Whether only those that were lost are gone to.</param>
    /// <param name="us">The instant the ions are played at, or null for where its path ends.</param>
    public void Step(int by, bool lost, double? us)
    {
        var all = Flights;
        var here = Selected is { } ion ? all.ToList().IndexOf(ion.Path) : -1;

        for (var i = 1; i <= all.Count; i++)
        {
            var next = all[(((here + (i * by)) % all.Count) + all.Count) % all.Count];

            if (!lost || Lost(next))
            {
                Go(next, us);
                return;
            }
        }
    }

    // Those with a path in time, as an ion clicked has to have.
    private IReadOnlyList<int> Flights => _flights ??= _scene is { } scene ? ViewportFlights.Findable(scene) : [];

    private bool Lost(int path) => _scene!.Trajectories[path].End == PathEnd.Lost;

    private void Go(int? path, double? us)
    {
        if (path is { } to && _scene is { } scene)
        {
            Click(ViewportFlights.On(scene, to, us ?? double.PositiveInfinity));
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

        (_scene, _flights, Behind, Refused) = (scene, null, null, null);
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
