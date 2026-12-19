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
/// </remarks>
public sealed class CutControl
{
    private bool? _keepsPositive;
    private bool _flip;

    /// <summary>The planes there are to choose from.</summary>
    public static IReadOnlyList<string> Planes { get; } = ["xy", "xz", "yz"];

    /// <summary>Whether the instrument is to be drawn cut open.</summary>
    public bool On { get; private set; }

    /// <summary>The plane asked for, or null for the one the instrument suggests.</summary>
    public string? Plane { get; private set; }

    /// <summary>Where along its normal, in millimeters, or null for where the command layer puts it.</summary>
    public double? OffsetMm { get; private set; }

    /// <summary>The cut last made, or null when there is none to show.</summary>
    public ViewportCut? Cut { get; private set; }

    /// <summary>What the bar says about where the plane is.</summary>
    public string Text => Cut is { } cut
        ? string.Create(CultureInfo.InvariantCulture, $"{cut.NormalAxis} = {cut.OffsetMm:F2} mm")
        : string.Empty;

    /// <summary>Opens the instrument, or closes it.</summary>
    /// <param name="on">Whether to cut.</param>
    public void Open(bool on)
    {
        On = on;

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

    /// <summary>Moves the plane along its normal.</summary>
    /// <param name="offsetMm">Where, in millimeters.</param>
    public void Move(double offsetMm) => OffsetMm = offsetMm;

    /// <summary>Keeps the other side's metal.</summary>
    public void TurnRound() => _flip = !_flip;

    /// <summary>The cut of a scene as it is asked for now, to be made in the background.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="matrix">The matrix the picture is drawn with, or null before anything is.</param>
    /// <returns>What makes it: null from it when none is asked for.</returns>
    /// <remarks>
    /// The plane is read at some hundred thousand points, so a window makes it off its own
    /// thread - and what is asked for is taken here, on it, so that a slider moved meanwhile
    /// cannot change the question part way. <see cref="Show"/> takes the answer in. A plane left
    /// past the end of an instrument that an edit made shorter is brought back to its end.
    /// </remarks>
    public Func<ViewportCut?> Making(ViewportOutcome scene, IReadOnlyList<double>? matrix)
    {
        ArgumentNullException.ThrowIfNull(scene);

        if (!On)
        {
            return () => null;
        }

        var (plane, asked, kept, flip) = (Plane, OffsetMm, _keepsPositive, _flip);

        return () =>
        {
            var offset = asked;

            if (asked is { } at)
            {
                var (low, high) = CuttingPlane.Range(scene, plane);
                offset = Math.Clamp(at, low, high);
            }

            var cut = CuttingPlane.Make(scene, plane, offset);

            if (kept is { } side)
            {
                cut = cut with { KeepsPositive = side, LinesOnPositive = !side };
            }
            else if (matrix is not null)
            {
                cut = cut.Facing(matrix);
            }

            return flip ? cut with { KeepsPositive = !cut.KeepsPositive } : cut;
        };
    }

    /// <summary>Takes in a cut that has been made.</summary>
    /// <param name="cut">What <see cref="Making"/> gave.</param>
    public void Show(ViewportCut? cut)
    {
        Cut = On ? cut : null;

        // The side it opened toward, once, and only for the plane still asked for: turning it
        // round is kept apart, and a cut of the plane before this one says nothing about it.
        if (_keepsPositive is null && !_flip && Cut is { } shown && (Plane is null || Plane == shown.Plane))
        {
            _keepsPositive = shown.KeepsPositive;
        }
    }

    private void Middle()
    {
        OffsetMm = null;
        _keepsPositive = null;
        _flip = false;
    }
}
