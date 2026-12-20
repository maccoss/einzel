using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

using Einzel.Commands;

namespace Einzel.Shell;

/// <summary>
/// A plot, drawn at the size of the control, with the value under the pointer.
/// </summary>
/// <remarks>
/// <b>It decides nothing.</b> The ticks, the ranges, the colors and the words are
/// <see cref="PlotDrawing"/>'s, which is also what <c>einzel render plot</c> writes to a file;
/// this puts them on the screen and passes on where the pointer is.
/// </remarks>
public sealed class PlotView : Control
{
    private const double TextSize = 11.5;

    private PlotOutcome? _plot;
    private PlotDrawing? _drawing;
    private Point? _pointer;

    /// <summary>What is plotted, or null for an empty control.</summary>
    public PlotOutcome? Plot
    {
        get => _plot;
        set
        {
            _plot = value;
            _drawing = null;
            InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _drawing = null;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        base.Render(context);

        // White whatever the panel behind it, as a saved figure is. It is also what the pointer
        // is over: a control that draws nothing in a place is not there to be pointed at.
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));

        if (_plot is null || !(Bounds.Width > 40.0) || !(Bounds.Height > 40.0))
        {
            return;
        }

        _drawing ??= PlotDrawing.For(_plot, Bounds.Width, Bounds.Height, TextSize);

        foreach (var shape in _drawing.Shapes)
        {
            Draw(context, shape);
        }

        foreach (var label in _drawing.Labels)
        {
            var text = Text(label.Text, label.Size, label.Color);

            var left = label.Anchor switch
            {
                PlotAnchor.Middle => label.X - (text.Width / 2.0),
                PlotAnchor.End => label.X - text.Width,
                _ => label.X,
            };

            context.DrawText(text, new Point(left, label.Y - text.Baseline));
        }

        if (_pointer is { } at && _drawing.Nearest(at.X, at.Y) is { } reading)
        {
            Read(context, reading);
        }
    }

    private static void Draw(DrawingContext context, PlotShape shape)
    {
        if (shape.Points.Count < 2)
        {
            return;
        }

        var geometry = new StreamGeometry();

        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(shape.Points[0].X, shape.Points[0].Y), shape.Fill is not null);

            foreach (var (x, y) in shape.Points.Skip(1))
            {
                path.LineTo(new Point(x, y));
            }

            path.EndFigure(shape.Closed);
        }

        context.DrawGeometry(
            shape.Fill is { } fill ? Brush(fill, shape.Opacity) : null,
            shape.Stroke is { } stroke
                ? new Pen(Brush(stroke, shape.Opacity), Math.Max(shape.Width, 1.0), shape.Dashed ? DashStyle.Dash : null, lineJoin: PenLineJoin.Round)
                : null,
            geometry);
    }

    private void Read(DrawingContext context, PlotReading reading)
    {
        context.DrawEllipse(null, new Pen(Brush(PlotDrawing.Ink, 1.0), 1.2), new Point(reading.X, reading.Y), 4.5, 4.5);

        var text = Text(reading.Text, TextSize, PlotDrawing.Ink);
        text.MaxTextWidth = Math.Max(40.0, Bounds.Width - 16.0);

        // Beside the value, moved in from whichever edges it would cross.
        var left = Math.Clamp(reading.X + 8.0, 4.0, Math.Max(4.0, Bounds.Width - text.Width - 10.0));
        var top = Math.Clamp(reading.Y - text.Height - 10.0, 2.0, Math.Max(2.0, Bounds.Height - text.Height - 6.0));
        var box = new Rect(left - 4.0, top - 2.0, text.Width + 8.0, text.Height + 4.0);

        context.DrawRectangle(Brush("#FFFFFF", 0.94), new Pen(Brush("#9AA4AC", 1.0), 1.0), box, 3.0, 3.0);
        context.DrawText(text, new Point(left, top));
    }

    private static FormattedText Text(string text, double size, string color) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, Brush(color, 1.0));

    private static SolidColorBrush Brush(string color, double opacity) => new(Color.Parse(color), opacity);
}
