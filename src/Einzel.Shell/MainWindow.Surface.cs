using Avalonia.Controls;
using Avalonia.Media.Imaging;

using Einzel.Shell.Presentation;

namespace Einzel.Shell;

/// <summary>The Surface tab: the potential on a plane, drawn by <c>einzel render surface</c>.</summary>
public sealed partial class MainWindow
{
    private readonly SurfaceViewModel _surface = new();

    /// <summary>Whether the tab shows a picture an edit has not yet dated.</summary>
    private bool _surfaceShown;

    private bool _surfaceDrawing;

    /// <summary>Connects the Surface tab's controls.</summary>
    private void WireSurface()
    {
        var plane = this.FindControl<ComboBox>("SurfacePlane")!;
        var height = this.FindControl<ComboBox>("SurfaceHeightBox")!;
        var view = this.FindControl<ComboBox>("SurfaceView")!;

        plane.ItemsSource = SurfaceViewModel.Planes;
        plane.SelectedItem = _surface.Plane;
        height.ItemsSource = SurfaceViewModel.Heights;
        height.SelectedItem = _surface.Height;
        view.ItemsSource = SurfaceViewModel.Views;
        view.SelectedItem = _surface.View;

        this.FindControl<Button>("SurfaceDraw")!.Click += (_, _) => _ = DrawSurfaceAsync();
    }

    /// <summary>Asks for the surface the controls describe, and shows it.</summary>
    /// <remarks>
    /// <para>
    /// <b>At twice the tab's width in device pixels</b>, so the picture is sharp when the panel is
    /// widened, and in the proportions of the tab's room, held to the command's 16 to 8192 pixels.
    /// </para>
    /// <para>
    /// <b>Read from the file into memory</b> before it is shown, so the window holds no lock on a file
    /// the next draw, or the command line, is to write.
    /// </para>
    /// </remarks>
    private async Task DrawSurfaceAsync()
    {
        if (_session is not { } session || _surfaceDrawing)
        {
            return;
        }

        _surface.Plane = this.FindControl<ComboBox>("SurfacePlane")!.SelectedItem as string ?? SurfaceViewModel.Planes[0];
        _surface.Offset = this.FindControl<TextBox>("SurfaceOffset")!.Text ?? string.Empty;
        _surface.Height = this.FindControl<ComboBox>("SurfaceHeightBox")!.SelectedItem as string ?? SurfaceViewModel.Heights[0];
        _surface.CycleMean = this.FindControl<CheckBox>("SurfaceCycleMean")!.IsChecked == true;
        _surface.View = this.FindControl<ComboBox>("SurfaceView")!.SelectedItem as string ?? "iso";

        var (request, problem) = _surface.Request();

        if (request is null)
        {
            Text("SurfaceStatus", problem!);
            return;
        }

        var image = this.FindControl<Image>("SurfacePicture")!;
        var room = image.Parent is Control holder ? holder.Bounds : image.Bounds;
        var width = (int)Math.Clamp(Math.Round(2.0 * Math.Max(room.Width, 200.0) * RenderScaling), 16, 8192);
        var height = (int)Math.Clamp(Math.Round(0.62 * width), 16, 8192);

        var edits = _surface.Edits;

        _surfaceDrawing = true;
        this.FindControl<Button>("SurfaceDraw")!.IsEnabled = false;
        Text("SurfaceStatus", "drawing... the field is solved first, which on a volume model takes a while");

        try
        {
            var drawn = await session.SurfaceAsync(request, _surface.View, width, height).ConfigureAwait(true);
            var bytes = await File.ReadAllBytesAsync(drawn.Artifact).ConfigureAwait(true);

            // Another model was opened while this one was drawn: its tab is not this picture's.
            if (!ReferenceEquals(session, _session))
            {
                return;
            }

            using (var stream = new MemoryStream(bytes))
            {
                (image.Source as IDisposable)?.Dispose();
                image.Source = new Bitmap(stream);
            }

            // An edit made while it was drawn dates it at once; the next edit has nothing left to date.
            var dated = _surface.EditedSince(edits);

            _surfaceShown = !dated;
            Text("SurfaceStatus", SurfaceViewModel.Said(drawn) + " · " + drawn.Artifact + (dated ? Dated : string.Empty));
        }
        catch (Exception refused)
        {
            if (ReferenceEquals(session, _session))
            {
                Text("SurfaceStatus", "Could not draw the surface: " + Reason(refused));
            }
        }
        finally
        {
            _surfaceDrawing = false;
            this.FindControl<Button>("SurfaceDraw")!.IsEnabled = true;
            _tree?.RefreshHistory();
        }
    }

    /// <summary>Says the picture shown is of the model before an edit, and counts the edit for a draw under way.</summary>
    private void DateSurface()
    {
        _surface.NoteEdit();

        if (_surfaceShown)
        {
            _surfaceShown = false;
            Text("SurfaceStatus", this.FindControl<SelectableTextBlock>("SurfaceStatus")!.Text + Dated);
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

        _surfaceShown = false;
        Text("SurfaceStatus", string.Empty);
    }
}
