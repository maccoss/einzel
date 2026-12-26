using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>The electrode a person clicked and the ones they have put out of the way.</summary>
/// <remarks>
/// <para>
/// What the window's electrode card shows, decided here so that it is tested without a window.
/// What an electrode holds, and which electrodes a stem names, are the command layer's
/// (<see cref="ViewportElectrodes"/>), which is what <c>einzel render still --hide</c> asks too.
/// </para>
/// <para>
/// <b>Hiding is by name, so it outlives an edit</b>: somebody who has taken the housing off to see
/// the rods wants it off after changing a voltage. A name the edited model no longer has is
/// forgotten, or a picture could be missing metal that nothing on the screen accounts for.
/// </para>
/// </remarks>
public sealed class ElectrodeSelection
{
    private ViewportOutcome? _scene;
    private bool _looking;
    private (string Name, int Element)? _expected;
    private HashSet<string> _hidden = new(StringComparer.Ordinal);

    /// <summary>Raised when anything here changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The electrode last clicked, or null.</summary>
    public ElectrodeHolding? Selected { get; private set; }

    /// <summary>An electrode just added, to be selected by the first picture it is in.</summary>
    /// <param name="made">Its name and field element, or null for none.</param>
    public void Expect((string Name, int Element)? made) => _expected = made;

    /// <summary>The names left out of the picture.</summary>
    public IReadOnlySet<string> Hidden => _hidden;

    /// <summary>The selected electrode's siblings, when it is one of several such as a ring of a stack.</summary>
    public (string Stem, IReadOnlyList<string> Names)? Group =>
        _scene is { } scene && Selected is { } selected ? ViewportElectrodes.Group(scene, selected.Name) : null;

    /// <summary>What the button that hides the siblings says, or null where there are none.</summary>
    public string? GroupText => Group is { } group ? $"Hide {group.Stem} (all {group.Names.Count})" : null;

    /// <summary>What is missing from the picture, or null where nothing is.</summary>
    /// <remarks>Shown for as long as anything is hidden: a drawing with metal left out must say so.</remarks>
    public string? HiddenText
    {
        get
        {
            if (_hidden.Count == 0)
            {
                return null;
            }

            const int Named = 4;

            // In the order the model declares them, so a stack reads ring-0, ring-1, ring-2.
            var names = _scene is { } scene
                ? ViewportElectrodes.Of(scene).Select(h => h.Name).Where(_hidden.Contains).Distinct(StringComparer.Ordinal).ToList()
                : [.. _hidden];

            return $"{names.Count} hidden: " + string.Join(", ", names.Take(Named))
                + (names.Count > Named ? $" and {names.Count - Named} more" : string.Empty);
        }
    }

    /// <summary>Takes in a scene of the model as it would be, which is only being tried.</summary>
    /// <param name="scene">The scene.</param>
    /// <remarks>
    /// The card says what the electrode holds in the picture on the screen. An electrode the tried model has
    /// not got stays selected, and a hidden one hidden: it is there again when the trial ends.
    /// </remarks>
    public void Look(ViewportOutcome scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        _scene = scene;
        _looking = true;
        Selected = Selected is { } was ? Same(scene, was) ?? was : null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Goes back to the scene of the model as it is, where one being tried was looked at.</summary>
    /// <param name="scene">That scene.</param>
    public void LookedEnough(ViewportOutcome scene)
    {
        if (_looking)
        {
            Show(scene);
        }
    }

    private static ElectrodeHolding? Same(ViewportOutcome scene, ElectrodeHolding was) =>
        ViewportElectrodes.Of(scene).FirstOrDefault(e => e.Element == was.Element && e.Name == was.Name);

    /// <summary>Takes in a newly drawn scene of the same model.</summary>
    /// <param name="scene">The scene, or null when the window has none.</param>
    public void Show(ViewportOutcome? scene)
    {
        _scene = scene;
        _looking = false;

        if (scene is null)
        {
            Selected = null;
            _expected = null;
            _hidden = new HashSet<string>(StringComparer.Ordinal);
        }
        else
        {
            var electrodes = ViewportElectrodes.Of(scene);

            // The same electrode with what it holds now, so the card follows an edit.
            Selected = Selected is { } was ? Same(scene, was) : null;

            if (_expected is { } made && electrodes.FirstOrDefault(e => e.Element == made.Element && e.Name == made.Name) is { } there)
            {
                Selected = there;
                _expected = null;
            }

            _hidden = [.. _hidden.Intersect(electrodes.Select(e => e.Name), StringComparer.Ordinal)];
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Selects what was clicked; nothing clears the selection.</summary>
    /// <param name="electrode">The electrode under the cursor, or null for the background.</param>
    public void Click(ElectrodeHolding? electrode)
    {
        Selected = electrode;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Leaves the selected electrode out of the picture.</summary>
    public void Hide()
    {
        if (Selected is { } selected)
        {
            Add([selected.Name]);
        }
    }

    /// <summary>Leaves the selected electrode and its siblings out of the picture.</summary>
    public void HideGroup()
    {
        if (Group is { } group)
        {
            Add(group.Names);
        }
    }

    /// <summary>Draws every electrode again.</summary>
    public void ShowAll()
    {
        _hidden = new HashSet<string>(StringComparer.Ordinal);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Add(IReadOnlyList<string> names)
    {
        // A new set each time, never the one the viewport is holding.
        _hidden = [.. _hidden, .. names];

        // What is no longer drawn is no longer selected; the line below it says what is hidden.
        Selected = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
