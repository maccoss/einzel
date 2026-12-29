using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The Surface tab: the potential on a plane, drawn by <c>einzel render surface</c>.</summary>
public sealed partial class MainWindow
{
    /// <summary>The widest a picture is drawn while it is being turned, in pixels.</summary>
    /// <remarks>So that it keeps up with the mouse in a wide panel; the picture left when the button is let go is sharp.</remarks>
    private const double TurningWidth = 640.0;

    private readonly SurfaceViewModel _surface = new();

    /// <summary>Draws the held surface from where it is now looked at, one frame at a time.</summary>
    private Coalescing? _surfaceFrames;

    /// <summary>The surface on the tab, to be drawn from any angle; null before one is drawn.</summary>
    private SurfacePicture? _surfaceHeld;

    /// <summary>What was asked for to get it, and what the tab says of it.</summary>
    private (SurfaceRequest Request, SurfaceOutcome Drawn)? _surfaceOf;

    /// <summary>The picture and coloring the key on the tab is of; null where none is.</summary>
    private (SurfacePicture Held, FlightColoring? ColoredBy)? _surfaceKeyOf;

    /// <summary>Where the mouse was when the surface was last turned; null when it is not being turned.</summary>
    private Point? _surfaceDrag;

    /// <summary>Where the mouse was last pressed on the surface.</summary>
    private Point _surfacePressed;

    private readonly DoubleClicks _surfaceClicks = new();

    /// <summary>Whether the model has been edited since the surface shown was taken.</summary>
    private bool _surfaceDated;

    private bool _surfaceDrawing;

    /// <summary>Connects the Surface tab's controls.</summary>
    private void WireSurface()
    {
        var plane = this.FindControl<ComboBox>("SurfacePlane")!;
        var height = this.FindControl<ComboBox>("SurfaceHeightBox")!;
        var view = this.FindControl<ComboBox>("SurfaceView")!;
        var image = this.FindControl<Image>("SurfacePicture")!;

        plane.ItemsSource = SurfaceViewModel.Planes;
        plane.SelectedItem = _surface.Plane;
        height.ItemsSource = SurfaceViewModel.Heights;
        height.SelectedItem = _surface.Height;
        view.ItemsSource = SurfaceViewModel.ViewNames;
        view.SelectedItem = SurfaceViewModel.NameOf(_surface.View);
        Text("SurfaceStatus", SurfaceViewModel.Start);

        _surfaceFrames = new Coalescing(DrawSurfaceFrameAsync);

        view.SelectionChanged += (_, _) => LookAtSurface();
        this.FindControl<CheckBox>("SurfaceIons")!.IsCheckedChanged += (sender, _) =>
        {
            _surface.Ions = ((CheckBox)sender!).IsChecked == true;
            RedrawSurface();
        };

        var colors = this.FindControl<ComboBox>("SurfaceIonColors")!;

        colors.ItemsSource = Words.SurfaceColorings;
        colors.SelectedIndex = 0;
        colors.SelectionChanged += (_, _) =>
        {
            _surface.ColoredBy = colors.SelectedIndex > 0 ? (FlightColoring)colors.SelectedIndex : null;
            RedrawSurface();
        };

        this.FindControl<Button>("SurfaceDraw")!.Click += (_, _) => _ = DrawSurfaceAsync(asked: null);
        this.FindControl<Button>("SurfaceSave")!.Click += (_, _) => _ = DrawSurfaceAsync(_surfaceOf?.Request);

        image.PointerPressed += (_, e) =>
        {
            if (_surfaceHeld is null || !e.GetCurrentPoint(image).Properties.IsLeftButtonPressed)
            {
                return;
            }

            _surfaceClicks.Press();
            _surfaceDrag = _surfacePressed = e.GetPosition(image);
            e.Pointer.Capture(image);
            e.Handled = true;
        };

        image.PointerMoved += (_, e) =>
        {
            if (_surfaceDrag is not { } from)
            {
                return;
            }

            var at = e.GetPosition(image);

            // A hand is not quite still during a click, and a click must not turn the picture.
            if (!_surfaceClicks.Dragged && ViewportGestures.IsClick(_surfacePressed.X, _surfacePressed.Y, at.X, at.Y))
            {
                return;
            }

            _surfaceClicks.Drag();
            _surface.Drag(at.X - from.X, at.Y - from.Y);
            _surfaceDrag = at;
            RedrawSurface();
        };

        image.DoubleTapped += (_, _) =>
        {
            if (_surfaceClicks.Possible)
            {
                LookAtSurface();
            }
        };

        image.PointerReleased += (_, e) => e.Pointer.Capture(null);
        image.PointerCaptureLost += (_, _) =>
        {
            if (_surfaceDrag is not null)
            {
                _surfaceDrag = null;
                RedrawSurface();
            }
        };
    }

    /// <summary>Looks at the surface from the view chosen, whatever the mouse did.</summary>
    private void LookAtSurface()
    {
        _surface.Look(SurfaceViewModel.Views[Math.Max(0, this.FindControl<ComboBox>("SurfaceView")!.SelectedIndex)]);
        RedrawSurface();
    }

    /// <summary>Asks for a frame of the surface held, and says where it is looked at from.</summary>
    private void RedrawSurface()
    {
        if (_surfaceHeld is not null)
        {
            SaySurface();
            _ = _surfaceFrames!.RequestAsync();
        }
    }

    /// <summary>Draws one frame of the surface held, in the background, by the command's own drawing.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Started from a mouse move with nobody awaiting it, so a failure is said on the tab rather than lost.")]
    private async Task DrawSurfaceFrameAsync()
    {
        if (_surfaceHeld is not { } held)
        {
            return;
        }

        var (camera, ions, coloredBy) = (_surface.Camera, _surface.Ions, _surface.ColoredBy);
        var (width, height) = SurfaceSize(turning: _surfaceDrag is not null);

        try
        {
            var rgb = await Task.Run(() => held.Draw(camera, width, height, ions: ions, coloredBy: coloredBy)).ConfigureAwait(true);

            // Another surface was drawn, or another model opened, while this one was.
            if (ReferenceEquals(held, _surfaceHeld))
            {
                ShowSurface(rgb, width, height);
                ShowIonKey(held, ions ? coloredBy : null);
            }
        }
        catch (Exception refused)
        {
            Text("SurfaceStatus", "Could not turn the surface: " + Reason(refused));
        }
    }

    /// <summary>The size to draw at, in the proportions of the tab's picture.</summary>
    private (int Width, int Height) SurfaceSize(bool turning)
    {
        var image = this.FindControl<Image>("SurfacePicture")!;
        var room = Math.Max((image.Parent is Control holder ? holder.Bounds : image.Bounds).Width, 200.0);
        var width = (int)Math.Clamp(Math.Round(turning ? Math.Min(room, TurningWidth) : 2.0 * room * RenderScaling), 16, 8192);

        return (width, (int)Math.Clamp(Math.Round(0.62 * width), 16, 8192));
    }

    /// <summary>Puts a picture on the tab: rows top to bottom, three bytes a pixel.</summary>
    private void ShowSurface(byte[] rgb, int width, int height)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);

        using (var locked = bitmap.Lock())
        {
            var row = new byte[4 * width];

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var from = 3 * ((y * width) + x);

                    (row[4 * x], row[(4 * x) + 1], row[(4 * x) + 2], row[(4 * x) + 3]) = (rgb[from + 2], rgb[from + 1], rgb[from], 255);
                }

                Marshal.Copy(row, 0, locked.Address + (y * locked.RowBytes), row.Length);
            }
        }

        var image = this.FindControl<Image>("SurfacePicture")!;
        var shown = image.Source as IDisposable;

        image.Source = bitmap;
        shown?.Dispose();
    }

    /// <summary>Shows what the colors of the ions mean.</summary>
    /// <remarks>
    /// With the picture that has the colors, and not when they are chosen: a surface can be turned and colored while the next
    /// one is solved, and that one can be refused, and a key kept for either was over a picture in other colors.
    /// </remarks>
    /// <param name="held">The surface on the picture.</param>
    /// <param name="coloredBy">What its ions are colored by; null where they are black or not on it.</param>
    private void ShowIonKey(SurfacePicture held, FlightColoring? coloredBy)
    {
        if (_surfaceKeyOf == (held, coloredBy))
        {
            return;
        }

        var list = this.FindControl<ItemsControl>("SurfaceIonKey")!;
        var key = StopKeyRow.RowsFor(held.Ions, coloredBy);

        list.ItemsSource = key;
        list.IsVisible = key.Count > 0;
        _surfaceKeyOf = (held, coloredBy);
    }

    /// <summary>Says what the picture is of, and lets it be saved where it is not what the file holds.</summary>
    private void SaySurface()
    {
        // While one is being drawn the line says so; what is said next is of the one that comes.
        if (_surfaceOf is not { } of || _surfaceHeld is not { } held || _surfaceDrawing)
        {
            return;
        }

        // Taken while the ions were off, so none were flown.
        var unflown = _surface.Ions && held.Ions is null;

        Text("SurfaceStatus", SurfaceViewModel.Said(held.Shown(of.Drawn, _surface.Ions, _surface.ColoredBy)) + " · "
            + (_surface.IsSaved ? of.Drawn.Artifact : _surface.TurnedSaid + (unflown ? ", with its ions, which are not flown yet" : string.Empty)) + (_surfaceDated ? Dated : string.Empty));
        OfferSurfaceSave();
    }

    /// <summary>Lets the view be saved where there is something to save.</summary>
    private void OfferSurfaceSave() =>
        this.FindControl<Button>("SurfaceSave")!.IsEnabled = _surface.CanSave(_surfaceHeld is not null, _surfaceDated);

    /// <summary>Draws a surface to its file, and shows it.</summary>
    /// <param name="asked">The surface to draw; null for the one the controls describe.</param>
    /// <remarks>
    /// <b>At twice the tab's width in device pixels</b>, so the picture is sharp when the panel is
    /// widened, and in the proportions of the tab's room, held to the command's 16 to 8192 pixels.
    /// </remarks>
    private async Task DrawSurfaceAsync(SurfaceRequest? asked)
    {
        if (_session is not { } session || _surfaceDrawing)
        {
            return;
        }

        if (asked is null)
        {
            _surface.Plane = this.FindControl<ComboBox>("SurfacePlane")!.SelectedItem as string ?? SurfaceViewModel.Planes[0];
            _surface.Offset = this.FindControl<TextBox>("SurfaceOffset")!.Text ?? string.Empty;
            _surface.Height = this.FindControl<ComboBox>("SurfaceHeightBox")!.SelectedItem as string ?? SurfaceViewModel.Heights[0];
            _surface.CycleMean = this.FindControl<CheckBox>("SurfaceCycleMean")!.IsChecked == true;

            (asked, var problem) = _surface.Request();

            if (asked is null)
            {
                Text("SurfaceStatus", problem!);
                return;
            }
        }

        var (width, height) = SurfaceSize(turning: false);
        var edits = _surface.Edits;
        var (camera, ions, coloredBy) = (_surface.Camera, _surface.Ions, _surface.ColoredBy);

        _surfaceDrawing = true;
        this.FindControl<Button>("SurfaceDraw")!.IsEnabled = false;
        this.FindControl<Button>("SurfaceSave")!.IsEnabled = false;
        Text("SurfaceStatus", "drawing... the field is solved first, which on a volume model takes a while");

        try
        {
            var (drawn, picture) = await session.SurfaceAsync(asked, _surface.View, width, height, _surface.Turned, _surfaceHeld, ions, coloredBy).ConfigureAwait(true);

            // Another model was opened while this one was drawn: its tab is not this picture's.
            if (!ReferenceEquals(session, _session))
            {
                return;
            }

            _surfaceHeld = picture;
            _surfaceOf = (asked, drawn);
            _surface.NoteSaved(camera, ions, coloredBy);

            // An edit made while it was drawn dates it at once.
            _surfaceDated = _surface.EditedSince(edits);
        }
        catch (Exception refused)
        {
            if (ReferenceEquals(session, _session))
            {
                Text("SurfaceStatus", "Could not draw the surface: " + Reason(refused));
            }

            return;
        }
        finally
        {
            _surfaceDrawing = false;
            this.FindControl<Button>("SurfaceDraw")!.IsEnabled = true;

            // After a refusal too, or a save that failed could not be tried again.
            OfferSurfaceSave();
            _tree?.RefreshHistory();
        }

        // Where it is looked at from now, which a drag may have changed while it was drawn.
        RedrawSurface();
    }

    /// <summary>Says the picture shown is of the model before an edit, and counts the edit for a draw under way.</summary>
    private void DateSurface()
    {
        _surface.NoteEdit();

        if (_surfaceHeld is not null && !_surfaceDated)
        {
            _surfaceDated = true;
            SaySurface();
        }
    }

    /// <summary>Clears the tab when another model is opened: its picture and status were of the last one.</summary>
    /// <remarks>The plane, height and view chosen are kept, as how a person likes to look.</remarks>
    private void ForgetSurface()
    {
        var image = this.FindControl<Image>("SurfacePicture")!;
        var shown = image.Source as IDisposable;

        image.Source = null;
        shown?.Dispose();

        (_surfaceHeld, _surfaceOf, _surfaceKeyOf, _surfaceDrag, _surfaceDated) = (null, null, null, null, false);
        this.FindControl<Button>("SurfaceSave")!.IsEnabled = false;
        this.FindControl<ItemsControl>("SurfaceIonKey")!.IsVisible = false;
        Text("SurfaceStatus", SurfaceViewModel.Start);
    }
}
