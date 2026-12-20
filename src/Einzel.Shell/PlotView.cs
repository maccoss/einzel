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
/// <para>
/// <b>What is under the pointer is drawn by a control of its own, over the plot.</b> Drawn with
/// the plot, each move of the pointer drew all of it again, and a landing pattern of a hundred
/// thousand ions is a hundred thousand outlines.
/// </para>
/// </remarks>
public sealed class PlotView : Control
{
    private const double TextSize = 11.5;

    private PlotOutcome? _plot;
    private PlotDrawing? _drawing;
    private Point? _pointer;
    private readonly ReadingOverlay _over = new();

    /// <summary>Makes an empty plot.</summary>
    public PlotView()
    {
        LogicalChildren.Add(_over);
        VisualChildren.Add(_over);
    }

    /// <summary>What is plotted, or null for an empty control.</summary>
    public PlotOutcome? Plot
    {
        get => _plot;
        set
        {
            _plot = value;
            Redraw();
        }
    }

    /// <inheritdoc />
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Redraw();
    }

    private void Redraw()
    {
        _drawing = null;
        InvalidateVisual();
        Read();
    }

    /// <summary>The plot laid out at the size the control has, or null where there is none to lay out.</summary>
    private PlotDrawing? Laid() => _plot is null || !(Bounds.Width > 40.0) || !(Bounds.Height > 40.0)
        ? null
        : _drawing ??= PlotDrawing.For(_plot, Bounds.Width, Bounds.Height, TextSize);

    // The reading follows the pointer, and the plot is left as it was drawn.
    private void Read() => _over.Show(_pointer is { } at ? Laid()?.Nearest(at.X, at.Y) : null);

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        Read();
    }

    /// <inheritdoc />
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        Read();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        base.Render(context);

        // White whatever the panel behind it, as a saved figure is. It is also what the pointer
        // is over: a control that draws nothing in a place is not there to be pointed at.
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));

        if (Laid() is not { } drawing)
        {
            return;
        }

        foreach (var shape in drawing.Shapes)
        {
            Draw(context, shape);
        }

        foreach (var label in drawing.Labels)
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

    private static FormattedText Text(string text, double size, string color) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, Brush(color, 1.0));

    private static SolidColorBrush Brush(string color, double opacity) => new(Color.Parse(color), opacity);

    /// <summary>The value under the pointer, over the plot it is read from.</summary>
    private sealed class ReadingOverlay : Control
    {
        private PlotReading? _reading;

        public ReadingOverlay() => IsHitTestVisible = false;

        public void Show(PlotReading? reading)
        {
            if (_reading != reading)
            {
                _reading = reading;
                InvalidateVisual();
            }
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);

            if (_reading is not { } reading)
            {
                return;
            }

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
    }
}
