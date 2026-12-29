using Avalonia.Controls;
using Avalonia.Threading;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>What the pointer is on in the picture, said at the foot of the window.</summary>
public partial class MainWindow
{
    private Avalonia.Point? _pointer;
    private bool _reading;

    /// <summary>Says what is at a place on the picture, or nothing where the pointer has left it.</summary>
    /// <param name="at">The place, in the viewport's own units.</param>
    /// <remarks>
    /// One reading waits at a time, behind the drawing and the input, and is of the place the
    /// pointer has reached when its turn comes: a mouse reports faster than anybody reads.
    /// </remarks>
    private void ReadAt(Avalonia.Point? at)
    {
        _pointer = at;

        if (_reading)
        {
            return;
        }

        _reading = true;

        Dispatcher.UIThread.Post(
            () =>
            {
                _reading = false;

                var (width, height) = (_host.Bounds.Width, _host.Bounds.Height);

                if (_measure.Active)
                {
                    _measure.Over(_pointer is { } to ? MeasuredAt(to) : null);
                    ShowMeasure();
                }

                var mark = !_measure.Active && _pointer is { } on ? _view?.MarkAt(on.X, on.Y) : null;
                var ion = !_measure.Active && mark is null && _pointer is { } by ? _view?.FlightAt(by.X, by.Y) : null;
                var reading = mark is null && ion is null && _pointer is { } place && _view is { } view && width > 0.0 && height > 0.0
                    ? ViewportGestures.Clip(place.X, place.Y, width, height) is var (x, y) ? view.ReadingAt(x, y) : null
                    : null;

                var said = this.FindControl<TextBlock>("Pointer")!;
                said.Text = mark is not null ? mark.Title + "   ·   click it to see what it is, and to move it"
                    : ion is not null ? ion.Title + "   ·   click its path to see what became of it"
                    : reading is null ? string.Empty
                    : reading.Place + "   ·   " + reading.What;
                said.IsVisible = mark is not null || ion is not null || reading is not null;
            },
            DispatcherPriority.Background);
    }
}
