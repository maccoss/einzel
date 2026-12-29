using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

using Einzel.Commands;

namespace Einzel.Shell;

/// <summary>The ions at an instant with their trails, and the marks where those that have stopped did, and the path of the one selected, drawn over the viewport.</summary>
/// <remarks>
/// Where each is and what color come from <see cref="FlightPlayback.Dots"/>, and the trails from
/// <see cref="FlightPlayback.Trails"/>, which a still draws with too. A
/// control of its own and not the ruler's, since this is drawn thirty times a second and where
/// the ruler goes is worked out from every triangle in the picture.
/// </remarks>
public sealed class IonOverlay : Control
{
    private readonly SceneView _view;
    private FlightPlayback? _flights;
    private double? _atUs;
    private PickedFlight? _selected;

    /// <summary>Draws ions over a viewport.</summary>
    /// <param name="view">The viewport whose camera they are seen from.</param>
    public IonOverlay(SceneView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        _view = view;
        IsHitTestVisible = false;
        ClipToBounds = true;
        _view.FramingChanged += (_, _) => Dispatcher.UIThread.Post(InvalidateVisual);
    }

    /// <summary>Draws an instant.</summary>
    /// <param name="flights">What is played.</param>
    /// <param name="atUs">The instant, in microseconds; null draws nothing.</param>
    public void Show(FlightPlayback? flights, double? atUs)
    {
        (_flights, _atUs) = (flights, atUs);
        InvalidateVisual();
    }

    /// <summary>Draws the path of one ion over the others.</summary>
    /// <param name="ion">The ion, at the place to mark, or null for none.</param>
    public void Select(PickedFlight? ion)
    {
        if (!ReferenceEquals(_selected, ion))
        {
            _selected = ion;
            InvalidateVisual();
        }
    }

    /// <summary>The path of the ion selected, over everything, and where on it its card is about.</summary>
    private void DrawFlight(DrawingContext context, double[] matrix, double width, double height)
    {
        if (_selected is not { } ion)
        {
            return;
        }

        Point On(double x, double y, double z) => ViewportMeasure.Pixel(matrix, width, height, (x, y, z)) is var p ? new Point(p.X, p.Y) : default;

        var line = new StreamGeometry();

        using (var draw = line.Open())
        {
            var points = ion.Flight.PointsMm;
            draw.BeginFigure(On(points[0][0], points[0][1], points[0][2]), isFilled: false);

            for (var i = 1; i < points.Count; i++)
            {
                draw.LineTo(On(points[i][0], points[i][1], points[i][2]));
            }

            draw.EndFigure(isClosed: false);
        }

        // Pale under dark, so it shows on metal of any color and on white.
        context.DrawGeometry(null, new Pen(Brushes.White, 4.0, lineJoin: PenLineJoin.Round), line);
        context.DrawGeometry(null, new Pen(FlightInk, 1.6, lineJoin: PenLineJoin.Round), line);
        context.DrawEllipse(Brushes.White, new Pen(FlightInk, 2.0), On(ion.Here.X, ion.Here.Y, ion.Here.Z), ScaleOverlay.HandlePx, ScaleOverlay.HandlePx);
    }

    private static readonly SolidColorBrush FlightInk = ScaleOverlay.Brush(PictureNotes.FlightInk);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.Render(context);

        var (width, height) = (Bounds.Width, Bounds.Height);

        if (!(width > 0.0) || !(height > 0.0) || (_selected is null && _atUs is null) || _view.CurrentMatrix(width / height) is not { } matrix)
        {
            return;
        }

        matrix = _view.OnFlights(matrix);
        DrawFlight(context, matrix, width, height);

        if (_flights is not { } flights || _atUs is not { } at)
        {
            return;
        }

        if (_view.Scene is { } scene)
        {
            ScaleOverlay.DrawStops(context, ViewportPicture.StopCrosses(scene, matrix, width, height, at));
        }

        var dots = flights.Dots(at, matrix, width, height, _view.FlightsColoredBy);
        var radius = FlightPlayback.DotRadiusPxFor(width, height, flights.Flown);
        var (ir, ig, ib) = ScaleIndicator.Ink;
        var edge = new SolidColorBrush(Color.FromRgb(ScaleOverlay.Byte(ir), ScaleOverlay.Byte(ig), ScaleOverlay.Byte(ib)));

        foreach (var trail in flights.Trails(at, matrix, width, height, _view.FlightsColoredBy))
        {
            var brush = new SolidColorBrush(Color.FromRgb(ScaleOverlay.Byte(trail.R), ScaleOverlay.Byte(trail.G), ScaleOverlay.Byte(trail.B)));

            context.DrawLine(
                new Pen(brush, trail.WidthPx, lineCap: PenLineCap.Round), new Point(trail.FromX, trail.FromY), new Point(trail.ToX, trail.ToY));
        }

        foreach (var dot in dots)
        {
            var center = new Point(dot.X, dot.Y);
            var fill = new SolidColorBrush(Color.FromRgb(ScaleOverlay.Byte(dot.R), ScaleOverlay.Byte(dot.G), ScaleOverlay.Byte(dot.B)));

            context.DrawEllipse(edge, null, center, radius, radius);
            context.DrawEllipse(fill, null, center, FlightPlayback.DotColored * radius, FlightPlayback.DotColored * radius);
        }
    }
}
