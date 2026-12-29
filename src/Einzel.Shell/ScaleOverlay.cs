using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

using Einzel.Commands;

namespace Einzel.Shell;

/// <summary>
/// The scale indicator and the marks where flights stopped, drawn over the viewport as ordinary lines.
/// </summary>
/// <remarks>
/// <para>
/// <b>It decides nothing.</b> The round length, which arms show, where everything sits and the
/// glyphs of its text come from <see cref="ScaleIndicator.For"/> and
/// <see cref="ScaleIndicator.Strokes"/>, laid out from the matrix the viewport is drawing with
/// and the picture it is drawing - the same calls <c>einzel render still</c> makes, so a still
/// and the window draw the same ruler, stroke for stroke, in the same corner.
/// </para>
/// <para>
/// <b>Text as strokes, not as a font.</b> The window first set the label and the letters in its
/// own font from the layout's numbers. The layout's text height is a digit's height and a font
/// is sized by its em, which is taller, so every label came out two thirds the size of the
/// still's; and scaled up to match, the font ran a little wider than the box the layout had
/// reserved, which it measures from the still's glyphs. A look at the live window caught the
/// first; a review of the fix caught the second. Drawing the still's own strokes ends both.
/// </para>
/// <para>
/// <b>Over the GL control rather than inside it</b>, because an annotation is not part of the
/// scene: nothing in the instrument may hide it. The marks where flights stopped are drawn here
/// too, a few pixels across at every zoom, from <see cref="ViewportPicture.StopCrosses"/>, which
/// a still draws with the same numbers. It takes no pointer input, so it never stands
/// between a reader and the picture.
/// </para>
/// </remarks>
public sealed class ScaleOverlay : Control
{
    // Half the side of a handle's square, in pixels.
    private const double HandlePx = 4.5;

    private readonly SceneView _view;

    /// <summary>Draws a scale indicator over a viewport.</summary>
    /// <param name="view">The viewport whose camera the ruler measures.</param>
    public ScaleOverlay(SceneView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        _view = view;
        IsHitTestVisible = false;

        // A stop mark at the picture's edge is drawn whole by the command layer; what lies past
        // the edge must not land on the panels beside the viewport.
        ClipToBounds = true;

        // The framing can change on the render thread - a watched packet grows the frame - and
        // a control may only be invalidated on the UI thread.
        _view.FramingChanged += (_, _) => Dispatcher.UIThread.Post(InvalidateVisual);
    }

    /// <summary>The path of the ion selected, over everything, and where on it its card is about.</summary>
    private void DrawFlight(DrawingContext context, double[] matrix, double width, double height)
    {
        if (_view.SelectedFlight is not { } ion)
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
        context.DrawEllipse(Brushes.White, new Pen(FlightInk, 2.0), On(ion.Here.X, ion.Here.Y, ion.Here.Z), HandlePx, HandlePx);
    }

    private static readonly SolidColorBrush FlightInk = new(Color.FromRgb(0x7A, 0x1F, 0xA2));

    /// <summary>The line being measured, with its length beside its middle.</summary>
    private void DrawMeasured(DrawingContext context, double[] matrix, double width, double height)
    {
        var ends = _view.Measured.Select(end => ViewportMeasure.Pixel(matrix, width, height, end.PointMm)).Select(p => new Point(p.X, p.Y)).ToList();

        if (ends.Count == 0)
        {
            return;
        }

        var ink = new SolidColorBrush(Color.FromRgb(0x10, 0x50, 0xB0));

        if (ends.Count == 2)
        {
            // A pale line under it, so it shows on dark metal as well as on white.
            context.DrawLine(new Pen(Brushes.White, 5.0, lineCap: PenLineCap.Round), ends[0], ends[1]);
            context.DrawLine(new Pen(ink, 2.0, lineCap: PenLineCap.Round), ends[0], ends[1]);
        }

        foreach (var end in ends)
        {
            context.DrawEllipse(Brushes.White, new Pen(ink, 2.0), end, HandlePx, HandlePx);
        }

        if (ends.Count == 2)
        {
            var text = new FormattedText(
                new MeasuredLine(_view.Measured[0], _view.Measured[1]).Length, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), 13.0, ink);

            // Square to the line and above it, by as much as the words reach that way, so that no line of any slope runs through them.
            var along = ends[1] - ends[0];
            var length = Math.Max(1e-9, Math.Sqrt((along.X * along.X) + (along.Y * along.Y)));
            var (acrossX, acrossY) = (along.Y / length, -along.X / length);
            (acrossX, acrossY) = acrossY > 0.0 ? (-acrossX, -acrossY) : (acrossX, acrossY);
            var off = (0.5 * Math.Abs(acrossX) * text.Width) + (0.5 * Math.Abs(acrossY) * text.Height) + 10.0;
            var middle = new Point(
                (0.5 * (ends[0].X + ends[1].X)) + (acrossX * off) - (0.5 * text.Width), (0.5 * (ends[0].Y + ends[1].Y)) + (acrossY * off) - (0.5 * text.Height));

            // Kept on the picture where the line's middle is near its edge.
            middle = new Point(
                Math.Clamp(middle.X, 5.0, Math.Max(5.0, width - text.Width - 5.0)), Math.Clamp(middle.Y, 3.0, Math.Max(3.0, height - text.Height - 3.0)));
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), null, new Rect(middle.X - 4.0, middle.Y - 2.0, text.Width + 8.0, text.Height + 4.0), 3.0, 3.0);
            context.DrawText(text, middle);
        }
    }

    /// <inheritdoc />
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);

        // The ruler is sized from the picture's smaller side, so a resize changes its length.
        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;

        if (!(width > 0.0) || !(height > 0.0) || _view.CurrentMatrix(width / height) is not { } matrix)
        {
            return;
        }

        // Where each flight stopped, first, so the ruler is drawn over a mark that lands under it. While
        // the ions are played the marks appear as the ions stop, and are drawn with them.
        if (_view.Scene is { } scene && !_view.Playing)
        {
            DrawStops(context, ViewportPicture.StopCrosses(scene, _view.OnFlights(matrix), width, height));
        }

        // The electrode being moved, over whatever metal is in front of it, in the color its box is drawn in.
        if (_view.Ghost is { } outline)
        {
            var (hr, hg, hb) = ViewportPicture.Highlight;
            var ghost = new Pen(new SolidColorBrush(Color.FromRgb(Byte(hr), Byte(hg), Byte(hb))), 2.0, lineCap: PenLineCap.Round);
            var (lines, handles) = outline(matrix, width, height);

            foreach (var line in lines)
            {
                for (var i = 2; i + 1 < line.Count; i += 2)
                {
                    context.DrawLine(ghost, new Point(line[i - 2], line[i - 1]), new Point(line[i], line[i + 1]));
                }
            }

            foreach (var handle in handles)
            {
                context.DrawRectangle(Brushes.White, ghost, new Rect(handle.XPx - HandlePx, handle.YPx - HandlePx, 2.0 * HandlePx, 2.0 * HandlePx));
            }
        }

        DrawFlight(context, _view.OnFlights(matrix), width, height);
        DrawMeasured(context, matrix, width, height);

        if (ScaleIndicator.For(matrix, width, height, ScaleIndicator.TextHeightFor(width, height), picture: _view.Picture) is not { } ruler)
        {
            return;
        }

        var (r, g, b) = ScaleIndicator.Ink;
        var brush = new SolidColorBrush(Color.FromRgb(Byte(r), Byte(g), Byte(b)));
        Pen? pen = null;

        foreach (var stroke in ruler.Strokes())
        {
            // Round ends and joins, as the still's rasterizer strokes: everything within half a
            // width of the centerline.
            if (pen is null || pen.Thickness != stroke.WidthPx)
            {
                pen = new Pen(brush, stroke.WidthPx, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            }

            var points = stroke.PointsPx;

            for (var i = 2; i + 1 < points.Count; i += 2)
            {
                context.DrawLine(pen, new Point(points[i - 2], points[i - 1]), new Point(points[i], points[i + 1]));
            }
        }
    }

    /// <summary>Draws the marks where flights stopped.</summary>
    internal static void DrawStops(DrawingContext context, IReadOnlyList<StopCross> stops)
    {
        foreach (var cross in stops)
        {
            var pen = new Pen(
                new SolidColorBrush(Color.FromRgb(Byte(cross.R), Byte(cross.G), Byte(cross.B))),
                ViewportPicture.StopLineWidthPx,
                lineCap: PenLineCap.Round);

            context.DrawLine(pen, new Point(cross.PointsPx[0], cross.PointsPx[1]), new Point(cross.PointsPx[2], cross.PointsPx[3]));
        }
    }

    internal static byte Byte(double value) => (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);
}
