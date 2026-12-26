using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>The cutting plane a person has asked for, and the one they are looking at.</summary>
/// <remarks>
/// <para>
/// What the window's cut bar holds, decided here so that it is tested without a window. Cutting
/// is the command layer's (<see cref="CuttingPlane"/>), which <c>einzel render still --cut</c>
/// asks too.
/// </para>
/// <para>
/// <b>The side is chosen once and kept.</b> A cut opens toward wherever the viewer is when its
/// plane is chosen. Chosen again at every move of the slider, or every turn, it would swap the
/// metal from one side of the plane to the other as the camera passed edge-on.
/// </para>
/// <para>
/// <b>What is asked for is counted, and so is what has been answered.</b> A cut is made in the
/// background, beside a redraw that makes one of its own, so a change can fall between the two:
/// asked for after the redraw took its question and set aside because a redraw was under way.
/// <see cref="Owed"/> says one has, and the window asks again when the redraw ends.
/// </para>
/// </remarks>
public sealed class CutControl
{
    private bool? _keepsPositive;
    private bool _flip;

    // How many changes had been asked for when the side was last left to be chosen: a cut asked for
    // before that was opened toward somebody looking from somewhere else.
    private int _sideFrom;

    /// <summary>The planes there are to choose from.</summary>
    public static IReadOnlyList<string> Planes { get; } = ["xy", "xz", "yz"];

    /// <summary>Whether the instrument is to be drawn cut open.</summary>
    public bool On { get; private set; }

    /// <summary>The plane asked for, or null for the one the instrument suggests.</summary>
    public string? Plane { get; private set; }

    /// <summary>Where along its normal, in millimeters, or null for where the command layer puts it.</summary>
    public double? OffsetMm { get; private set; }

    /// <summary>How far the plane is to be turned out of <see cref="Plane"/>.</summary>
    public CutTilt Tilt { get; private set; }

    /// <summary>Whether the plane is to be colored by the field's strength rather than by the potential.</summary>
    public bool ByStrength { get; private set; }

    /// <summary>The cut last made, or null when there is none to show.</summary>
    public ViewportCut? Cut { get; private set; }

    /// <summary>How many changes have been asked for: the question a cut being made answers.</summary>
    public int Asked { get; private set; }

    /// <summary><see cref="Asked"/> as it was when the cut now shown was made.</summary>
    public int Answered { get; private set; }

    /// <summary>Whether something was asked for that no cut shown yet answers.</summary>
    public bool Owed => Answered != Asked;

    /// <summary>What sampling the plane found, in words; null where it found nothing.</summary>
    /// <remarks>GRD-2: a plane whose readings were clamped or refused must not look clean.</remarks>
    public string? Warned => Cut is { Warnings.Count: > 0 } cut
        ? string.Join(" ", WarningNote.Of(cut.Warnings).Select(n => n.Says).Distinct(StringComparer.Ordinal))
        : null;

    /// <summary>The same in the engine's own words, with the numbers and the codes.</summary>
    public string? WarnedInFull => Cut is { Warnings.Count: > 0 } cut
        ? WarningNote.InFull(cut.Warnings)
        : null;

    /// <summary>What the bar says about where the plane is.</summary>
    public string Text => Cut is { } cut
        ? string.Create(CultureInfo.InvariantCulture, $"{cut.NormalAxis} = {cut.OffsetMm:F2} mm")
        : string.Empty;

    /// <summary>What the first of the two tilts is about and how far it is, for its slider.</summary>
    public string FirstTiltText => Leaning(0, (Cut?.Tilt ?? default).First);

    /// <summary>The second, likewise.</summary>
    public string SecondTiltText => Leaning(1, (Cut?.Tilt ?? default).Second);

    private string Leaning(int axis, double degrees) => Cut is { } cut
        ? string.Create(CultureInfo.InvariantCulture, $"about {cut.Plane[axis]}: {degrees:0.#}\u00b0")
        : string.Empty;

    /// <summary>Opens the instrument, or closes it.</summary>
    /// <param name="on">Whether to cut.</param>
    public void Open(bool on)
    {
        On = on;
        Asked++;

        if (!on)
        {
            Cut = null;
        }
    }

    /// <summary>Forgets everything, for another model.</summary>
    public void Forget()
    {
        Open(false);
        Plane = null;
        Middle();
    }

    /// <summary>Chooses a plane, where the command layer puts it and open toward the viewer.</summary>
    /// <param name="plane">One of <see cref="Planes"/>.</param>
    public void Choose(string plane)
    {
        if (plane == (Plane ?? Cut?.Plane))
        {
            Plane = plane;
            return;
        }

        Plane = plane;
        Middle();
    }

    /// <summary>Turns the plane out of the one it is named after, about the middle of what it cuts.</summary>
    /// <param name="tilt">How far.</param>
    /// <remarks>
    /// The side kept stays, as it does when the plane is moved: a tilt is under a quarter turn, so the
    /// plane still faces the way it did.
    /// </remarks>
    public void Lean(CutTilt tilt)
    {
        if (tilt == Tilt)
        {
            return;
        }

        Tilt = tilt;
        Asked++;
    }

    /// <summary>Turns the plane about its first axis, leaving the other tilt as asked for.</summary>
    /// <param name="degrees">How far.</param>
    /// <remarks>The other is what was last asked for and not what its slider shows, which waits for the cut to be drawn.</remarks>
    public void LeanFirst(double degrees) => Lean(Tilt with { First = degrees });

    /// <summary>Turns the plane about its second axis, likewise.</summary>
    /// <param name="degrees">How far.</param>
    public void LeanSecond(double degrees) => Lean(Tilt with { Second = degrees });

    /// <summary>Turns the plane to face the viewer squarely, open toward them.</summary>
    /// <param name="matrix">The matrix the picture is drawn with.</param>
    /// <remarks>
    /// Where that is still the plane it was, tilted, it stays where it was moved to; on another it goes
    /// where the command layer puts it. The side is chosen afresh, since squarely in front of the
    /// plane is where there is no doubt about it.
    /// </remarks>
    public void Face(IReadOnlyList<double> matrix)
    {
        var (plane, tilt) = CuttingPlane.SquareTo(matrix);
        var stays = plane == (Plane ?? Cut?.Plane);

        // Of the cut drawn only where that is on this plane: just after another is chosen it is the
        // last one's, and a place along x is no place along z.
        var offset = stays ? OffsetMm ?? (Cut is { } drawn && drawn.Plane == plane ? drawn.OffsetMm : null) : null;

        Plane = plane;
        Middle();
        OffsetMm = offset;
        Tilt = tilt;
    }

    /// <summary>Moves the plane along its normal.</summary>
    /// <param name="offsetMm">Where, in millimeters.</param>
    public void Move(double offsetMm)
    {
        OffsetMm = offsetMm;
        Asked++;
    }

    /// <summary>Colors the plane by the field's strength, or by the potential again.</summary>
    /// <param name="strength">Whether to color by the strength.</param>
    /// <remarks>Kept across a change of plane or offset, as the side is: it is how the person wants to look.</remarks>
    public void ColorByStrength(bool strength)
    {
        if (strength == ByStrength)
        {
            return;
        }

        ByStrength = strength;
        Asked++;
    }

    /// <summary>Keeps the other side's metal.</summary>
    public void TurnRound()
    {
        _flip = !_flip;
        Asked++;
    }

    /// <summary>The cut of a scene as it is asked for now, to be made in the background.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="matrix">
    /// The matrix the picture is drawn with, or the one it will be where nothing is drawn yet:
    /// the side the cut opens toward is kept from then on, so it cannot be left to a default.
    /// </param>
    /// <returns>What makes it: null from it when none is asked for.</returns>
    /// <remarks>
    /// The plane is read at some hundred thousand points, so a window makes it off its own
    /// thread - and what is asked for is taken here, on it, so that a slider moved meanwhile
    /// cannot change the question part way. <see cref="Show"/> takes the answer in. A plane left
    /// past the end of an instrument that an edit made shorter is brought back to its end.
    /// </remarks>
    public Func<ViewportCut?> Making(ViewportOutcome scene, IReadOnlyList<double> matrix)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(matrix);

        if (!On)
        {
            return () => null;
        }

        var (plane, asked, kept, flip, strength, tilt) = (Plane, OffsetMm, _keepsPositive, _flip, ByStrength, Tilt);

        return () =>
        {
            var offset = asked;

            if (asked is { } at)
            {
                var (low, high) = CuttingPlane.Range(scene, plane);
                offset = Math.Clamp(at, low, high);
            }

            var cut = CuttingPlane.Make(scene, plane, offset, strength, tilt);

            cut = kept is { } side
                ? cut with { KeepsPositive = side, LinesOnPositive = !side }
                : cut.Facing(matrix);

            return flip ? cut with { KeepsPositive = !cut.KeepsPositive } : cut;
        };
    }

    /// <summary>Takes in a cut that has been made.</summary>
    /// <param name="cut">What <see cref="Making"/> gave.</param>
    /// <param name="asked"><see cref="Asked"/> as it was when that was called.</param>
    public void Show(ViewportCut? cut, int asked)
    {
        Cut = On ? cut : null;
        Answered = asked;

        // The side it opened toward, once, and only for the plane still asked for: turning it
        // round is kept apart, and a cut of the plane before this one says nothing about it.
        if (_keepsPositive is null && !_flip && asked >= _sideFrom && Cut is { } shown && (Plane is null || Plane == shown.Plane))
        {
            _keepsPositive = shown.KeepsPositive;
        }
    }

    /// <summary>Asks for the plane where the command layer puts it, untilted and open toward the viewer.</summary>
    private void Middle()
    {
        Asked++;
        _sideFrom = Asked;
        OffsetMm = null;
        _keepsPositive = null;
        _flip = false;
        Tilt = default;
    }
}
