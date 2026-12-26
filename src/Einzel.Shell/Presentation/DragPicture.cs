using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>The picture that is on the screen while an electrode is dragged, and what goes back when it is not dropped.</summary>
/// <remarks>
/// Decided here so that it is tested without a window. The cutting plane is of one scene, so while
/// another is on the screen a cut has to be of that one, and the cut put back afterwards has to be known
/// for the question it answered: one asked for meanwhile is still owed.
/// </remarks>
public sealed class DragPicture
{
    private ViewportCut? _before;
    private int _answered;

    /// <summary>The instrument with the electrode where the drag has it, or null while the undragged one is showing.</summary>
    public ViewportOutcome? Scene { get; private set; }

    /// <summary>Takes in a picture of the drag that is about to be shown.</summary>
    /// <param name="scene">The picture.</param>
    /// <param name="cut">Its cut, or null for none.</param>
    /// <param name="asked"><see cref="CutControl.Asked"/> as it was when the cut was made.</param>
    /// <param name="bar">The cut bar.</param>
    public void Show(ViewportOutcome scene, ViewportCut? cut, int asked, CutControl bar)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(bar);

        if (Scene is null)
        {
            (_before, _answered) = (bar.Cut, bar.Answered);
        }

        bar.Show(cut, asked);
        Scene = scene;
    }

    /// <summary>Takes the drag's picture away and gives the bar back the cut from before it.</summary>
    /// <param name="bar">The cut bar, which afterwards owes whatever was asked for during the drag.</param>
    /// <returns>Whether there was one.</returns>
    public bool TakeBack(CutControl bar)
    {
        ArgumentNullException.ThrowIfNull(bar);

        if (Scene is null)
        {
            return false;
        }

        bar.Show(_before, _answered);
        Forget();

        return true;
    }

    /// <summary>Forgets it, where another picture has taken its place.</summary>
    public void Forget() => (Scene, _before) = (null, null);
}
