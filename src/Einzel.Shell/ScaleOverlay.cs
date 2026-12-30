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
    internal const double HandlePx = 4.5;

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

    /// <summary>The line being measured, with its length beside its middle.</summary>
    private void DrawMeasured(DrawingContext context, double[] matrix, double width, double height)
    {
        var ends = _view.Measured.Select(end => ViewportMeasure.Pixel(matrix, width, height, end.PointMm)).Select(p => new Point(p.X, p.Y)).ToList();

        if (ends.Count == 0)
        {
            return;
        }

        var ink = Brush(PictureNotes.MeasuredInk);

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

            var (x, y) = PictureNotes.Beside((ends[0].X, ends[0].Y), (ends[1].X, ends[1].Y), text.Width, text.Height, 10.0, width, height);
            var middle = new Point(x - (0.5 * text.Width), y - (0.5 * text.Height));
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
                if (handle.Corner is { } corner)
                {
                    // Round, and smaller where it would make a corner and not move one.
                    var size = corner.Adds ? HandlePx - 1.5 : HandlePx;

                    context.DrawEllipse(handle.Chosen ? ghost.Brush : Brushes.White, ghost, new Point(handle.XPx, handle.YPx), size, size);
                    continue;
                }

                if (handle.Face == ViewportMarks.TurnFace)
                {
                    // Round for what goes round, and square for what goes along.
                    context.DrawEllipse(Brushes.White, ghost, new Point(handle.XPx, handle.YPx), HandlePx + 1.0, HandlePx + 1.0);
                    continue;
                }

                context.DrawRectangle(Brushes.White, ghost, new Rect(handle.XPx - HandlePx, handle.YPx - HandlePx, 2.0 * HandlePx, 2.0 * HandlePx));
            }
        }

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

    internal static SolidColorBrush Brush((double R, double G, double B) ink) => new(Color.FromRgb(Byte(ink.R), Byte(ink.G), Byte(ink.B)));

    internal static byte Byte(double value) => (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);
}
