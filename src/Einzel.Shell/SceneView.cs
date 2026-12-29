using System.Globalization;

using Avalonia;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using Avalonia.VisualTree;

using Einzel.Commands;

using Silk.NET.OpenGL;

namespace Einzel.Shell;

/// <summary>
/// The interactive viewport: conductors, the field, and the ions, drawn with OpenGL
/// through Avalonia's own GL control.
/// </summary>
/// <remarks>
/// <para>
/// <b>Avalonia is a 2-D toolkit, so the drawing is ours.</b> WPF had Helix Toolkit and a
/// scene graph; here there is a shader, a camera and a mesh upload, and nothing more -
/// the scene has no textures, no shadows, no animation and no picking. That is the price
/// of the shell running where the engine runs, and it is small because the hard part
/// stayed where UI-1 put it: <see cref="ViewportCommand"/> extracts the conductor
/// surfaces and flies the ions, and this control draws what it is handed.
/// </para>
/// <para>
/// <b>It decides nothing about what the picture looks like.</b> Colors, layers, their order,
/// which are translucent and whether they hide what is behind them all come from
/// <see cref="ViewportPicture.Compose"/>, and the lighting in the shader is built from the
/// same constants - because <c>einzel render still</c> draws from that composition too, and a
/// still that is not the window's picture is no use to an agent trying to see what a person
/// sees. This control uploads layers and draws them in order.
/// </para>
/// <para>
/// <b>Three things a spike found the hard way, all of which look like a black window.</b>
/// A shader written <c>#version 330 core</c> fails on Windows, where Avalonia hands back
/// an OpenGL ES 3.0 context through ANGLE, and Avalonia catches the exception out of
/// <see cref="OnOpenGlInit"/> and quietly disables the control - the window opens, the
/// scene is black, and nothing says why. The control does not draw to the default
/// framebuffer, because Avalonia composites it, so every draw has to bind the one it is
/// handed. And the framebuffer is in physical pixels while <see cref="Visual.Bounds"/> is
/// in logical ones, so on a scaled display the scene lands in a corner of the surface.
/// </para>
/// </remarks>
public sealed class SceneView : OpenGlControlBase
{
    // One body, two dialects. GLSL 3.30 and GLSL ES 3.00 share layout qualifiers and
    // in/out, which is all this needs, so only the header differs.
    private const string VertexBody = """
    layout(location = 0) in vec3 aPosition;
    layout(location = 1) in vec3 aNormal;
    layout(location = 2) in vec3 aColor;
    uniform mat4 uModelViewProjection;
    out vec3 vNormal;
    out vec3 vColor;
    void main()
    {
        vNormal = aNormal;
        vColor = aColor;
        gl_Position = uModelViewProjection * vec4(aPosition, 1.0);
    }
    """;

    private readonly Dictionary<string, (List<Mesh> Meshes, List<Line> Lines)> _uploaded = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    private IReadOnlyList<PictureLayer> _picture = [];
    private ViewportOutcome? _pending;
    private ViewportOutcome? _replacement;
    private ViewportCut? _replacementCut;

    // Whether the replacement waiting is drawn from where the camera is, and not fitted again.
    private bool _replacementHeld;

    // Read on the UI thread by the see-through toggle and replaced on the render thread when
    // an edit redraws the scene, so every read sees one whole scene or the other.
    private volatile ViewportOutcome? _scene;

    private GL? _gl;
    private uint _program;
    private int _mvpLocation;
    private int _colorLocation;
    private int _alphaLocation;
    // Set on the render thread when the scene is first drawn and read on the UI thread by
    // the scale indicator, so every read sees a whole reference. The camera locks its own state.
    private volatile ViewportCamera? _camera;

    /// <summary>Raised whenever the camera's framing changes, from whichever thread changed it.</summary>
    /// <remarks>
    /// The scale indicator drawn over this control listens, because its length on screen is
    /// the framing's: turning to another named view, or a watched packet growing the frame,
    /// changes how many pixels a millimeter is.
    /// </remarks>
    public event EventHandler? FramingChanged;

    /// <summary>The matrix the scene is drawn with, for a viewport of this shape.</summary>
    /// <param name="aspect">Width over height.</param>
    /// <returns>Column-major 4x4 from millimeters to clip space, or null before anything is framed.</returns>
    /// <remarks>
    /// The same matrix the render pass hands the GPU, so a ruler laid out from it measures the
    /// picture it is drawn over rather than a second account of the camera.
    /// </remarks>
    public double[]? CurrentMatrix(double aspect) => _camera?.Matrix(aspect);

    // The shift of the flights for the scene and the cut it was worked out for: it goes through
    // every point of every path, and is asked for at every frame of ions being played.
    private (ViewportOutcome Scene, ViewportCut? Cut, (double X, double Y, double Z) Shift)? _flightShift;

    /// <summary>The matrix for marks that belong on the flights, which a cut draws in front of its plane.</summary>
    /// <param name="matrix">What <see cref="CurrentMatrix"/> gave.</param>
    /// <returns>The matrix, the same one where nothing is cut.</returns>
    public double[] OnFlights(double[] matrix)
    {
        if (Scene is not { } scene || Cut is not { } cut)
        {
            return matrix;
        }

        if (_flightShift is not { } held || !ReferenceEquals(held.Scene, scene) || !ReferenceEquals(held.Cut, cut))
        {
            _flightShift = held = (scene, cut, ViewportPicture.FlightShift(scene, cut));
        }

        return ViewportPicture.OnFlights(matrix, held.Shift);
    }

    /// <summary>
    /// The outline of the electrode being moved, or of the mark that is selected, where it is or would go, as lines in pixels, and the
    /// handles its faces are taken hold of by, for a
    /// matrix, a width and a height; null when none is. Asked by the overlay each time it draws, so
    /// it follows the camera.
    /// </summary>
    public Func<double[], double, double, (IReadOnlyList<IReadOnlyList<double>> Lines, IReadOnlyList<ElectrodeHandle> Handles)>? Ghost
    {
        get => _ghost;
        set
        {
            _ghost = value;
            FramingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private Func<double[], double, double, (IReadOnlyList<IReadOnlyList<double>> Lines, IReadOnlyList<ElectrodeHandle> Handles)>? _ghost;

    /// <summary>The composed picture the viewport is drawing, layer by layer.</summary>
    /// <remarks>
    /// For the scale indicator, which places itself in the corner this picture covers least.
    /// Empty before the first draw. A whole reference is swapped in when a watched frame or the
    /// see-through toggle replaces it, so a reader on another thread sees one picture or the other.
    /// </remarks>
    public IReadOnlyList<PictureLayer> Picture => _picture;

    /// <summary>What to draw, as the command layer measured it.</summary>
    /// <remarks>
    /// Set before the control is first realized; <see cref="Replace"/> changes it after.
    /// </remarks>
    public ViewportOutcome? Scene
    {
        get => _scene;
        init => _scene = value;
    }

    /// <summary>Draws a different scene in place of the one on screen.</summary>
    /// <param name="scene">The model as the command layer measured it after an edit.</param>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is null.</exception>
    /// <param name="cut">The plane to draw it cut open on, or null for the whole of it.</param>
    /// <remarks>
    /// <para>
    /// <b>For an edit, which changes everything a watch does not.</b> A parameter moves an
    /// electrode, so the meshes, the field and the paths are all new, and every buffer is
    /// released and uploaded again - on the render thread, because that is where the GL
    /// context is. This only hands the scene over and asks for a redraw.
    /// </para>
    /// <para>
    /// <b>A watched frame still waiting is dropped</b>: it is a frame of the model as it was
    /// before the edit, and drawing its packet over the new geometry would put an instant of
    /// one instrument inside another.
    /// </para>
    /// <para>
    /// <b>The angle and the zoom are kept, and the frame is refitted to the new scene.</b>
    /// Somebody zoomed in on a slit to see what an edit does to it wants to stay on the slit,
    /// so the zoom and pan carry over as a scale and shift of the fit; the fit itself does
    /// not, since an edit that doubles a drift length would otherwise put half the instrument
    /// off screen. The ruler drawn over the viewport is what says the scale moved.
    /// </para>
    /// </remarks>
    public void Replace(ViewportOutcome scene, ViewportCut? cut = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        lock (_gate)
        {
            _replacement = scene;
            _replacementCut = cut;
            _replacementHeld = false;
            _pending = null;
        }

        RequestNextFrameRendering();
    }

    /// <summary>Shows a scene in place of this one with the camera left where it is.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="cut">The plane it is cut open on, or null for none.</param>
    /// <remarks>
    /// For the picture that follows an electrode being dragged. <see cref="Replace"/> fits the frame
    /// again, which would slide the instrument under the mouse and change how far a pixel of the drag is.
    /// </remarks>
    public void ShowMoved(ViewportOutcome scene, ViewportCut? cut = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        lock (_gate)
        {
            // A redraw still waiting to be drawn has not been fitted yet, and is owed that.
            _replacementHeld = _replacement is null || _replacementHeld;
            _replacement = scene;
            _replacementCut = cut;
            _pending = null;
        }

        RequestNextFrameRendering();
    }

    /// <summary>How opaque the conductors are, from zero to one.</summary>
    /// <remarks>
    /// <b>Opaque by default.</b> Transparency draws every buried interface where conductors
    /// touch or overlap - a segmented chain reads as a heap rather than as a rod - so it is
    /// asked for where it earns its keep, which is a lens or a guide whose ion flies down the
    /// bore. Changing it recomposes the layers' rules and re-uploads nothing, because the
    /// colors do not depend on it.
    /// </remarks>
    public double ConductorOpacity
    {
        get;
        set
        {
            field = value;

            if (Scene is { } scene)
            {
                var recomposed = Composed(scene, value, _hidden, _cut);

                // The density may have moved on since the scene was measured, and it is the
                // one layer a watch replaces - so it is carried over rather than reset.
                _picture = [.. recomposed.Select(layer =>
                    layer.Name == "density" && Find(_picture, "density") is { } live ? live : layer)];
            }

            RequestNextFrameRendering();
        }
    } = 1.0;

    private volatile IReadOnlySet<string> _hidden = new HashSet<string>(StringComparer.Ordinal);
    private volatile bool _metalChanged;

    /// <summary>The electrodes left out of the picture, by name.</summary>
    /// <remarks>
    /// Only the metal is composed and uploaded again, and that on the render thread, where the GL
    /// context is. The camera and the colors do not move: the electrode is still in the
    /// instrument and only its drawing is gone (<see cref="ViewportPicture.Compose"/>). A pick
    /// made before the next frame is of the picture still on screen.
    /// </remarks>
    public IReadOnlySet<string> HiddenElectrodes
    {
        get => _hidden;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            _hidden = value;
            _metalChanged = true;
            RequestNextFrameRendering();
        }
    }

    private volatile bool _throughMetal;

    /// <summary>Whether the part of a flight that metal hides is drawn, as a pale line over the metal.</summary>
    public bool FlightsThroughMetal
    {
        get => _throughMetal;
        set
        {
            _throughMetal = value;
            _metalChanged = true;
            RequestNextFrameRendering();
        }
    }

    private volatile FlightColoring _coloredBy;

    /// <summary>What the flights, and the ions played along them, are colored by.</summary>
    public FlightColoring FlightsColoredBy
    {
        get => _coloredBy;
        set
        {
            _coloredBy = value;
            _metalChanged = true;
            RequestNextFrameRendering();
        }
    }

    private IReadOnlyList<PictureLayer> Composed(ViewportOutcome scene, double opacity, IReadOnlySet<string> hidden, ViewportCut? cut)
    {
        var picture = ViewportPicture.Compose(scene, opacity, hidden, cut, _selected, _throughMetal, _coloredBy);

        return _playing ? ViewportPicture.WhilePlayed(picture) : picture;
    }

    private volatile bool _playing;

    /// <summary>Whether the ions are being played along their paths, whose lines are then faint.</summary>
    public bool Playing
    {
        get => _playing;
        set
        {
            if (_playing == value)
            {
                return;
            }

            _playing = value;
            _metalChanged = true;
            RequestNextFrameRendering();
        }
    }

    private volatile ElectrodeHolding? _selected;

    /// <summary>The electrode clicked, which the picture marks; null for none.</summary>
    /// <remarks>
    /// The others are drawn faded and a box is drawn round it (<see cref="ViewportPicture.Compose"/>),
    /// so only the metal and the box are composed and uploaded again, as for hiding one.
    /// </remarks>
    public ElectrodeHolding? SelectedElectrode
    {
        get => _selected;
        set
        {
            _selected = value;
            _metalChanged = true;
            RequestNextFrameRendering();
        }
    }

    /// <summary>What the camera shows, as a still can be told it; null before anything is drawn.</summary>
    /// <returns>The camera at the viewport's own shape.</returns>
    public StillCamera? StillCamera() =>
        _camera is { } camera && Bounds is { Width: > 0.0, Height: > 0.0 } bounds
            ? camera.Still(bounds.Width / bounds.Height)
            : null;

    private volatile ViewportCut? _cut;

    /// <summary>The plane the instrument is drawn cut open on, or null for the whole of it.</summary>
    /// <remarks>
    /// Of the scene now drawn: a cut of another one would put one field's colors inside another's
    /// metal, so <see cref="Replace"/> takes a new scene's cut with it.
    /// </remarks>
    public ViewportCut? Cut
    {
        get => _cut;
        set
        {
            lock (_gate)
            {
                _cut = value;

                // A scene handed over and not drawn yet brings its own cut with it, which is the
                // older of the two.
                if (_replacement is not null)
                {
                    _replacementCut = value;
                }
            }

            _metalChanged = true;
            RequestNextFrameRendering();
        }
    }

    private (double Azimuth, double Elevation) _view = ViewportPicture.Views["iso"];

    /// <summary>Where the camera sits, in degrees of azimuth and elevation.</summary>
    /// <remarks>
    /// <para>
    /// <b>Iso by default, and a cross-section is why.</b> Both zero looks straight down the
    /// extrusion axis, which for a translational solve is the one direction that shows no
    /// face: the conductors are deliberately <em>uncapped</em> prisms, because a
    /// cross-section says the geometry repeats along z and capping it would draw an end the
    /// model does not have. Looking down that axis there are no faces to light, and what is
    /// left of each conductor is the outline of its two ends, which the composition draws as
    /// lines (<see cref="ViewportPicture.Rims"/>). Before it did, the conductors disappeared
    /// and only the trajectories were left - measured, on the linear ion trap, where the
    /// section view drew 300 flights and none of the 11 electrodes.
    /// </para>
    /// <para>
    /// <b>The frame is fitted to what the new view sees and keeps what a watch has grown
    /// into</b>, which <see cref="ViewportCamera"/> decides: re-measured from the scene alone,
    /// turning the camera during a watch would drop the packet that had drifted out of the box
    /// the scene opened in.
    /// </para>
    /// </remarks>
    public (double Azimuth, double Elevation) View
    {
        get => _view;
        set
        {
            _view = value;

            // Re-measuring is cheap and the upload is not: the meshes do not move when the
            // camera does, so only the framing is rebuilt. Before the first draw there is no
            // camera yet, and the one made then starts at this view.
            if (_camera is { } camera)
            {
                camera.Turn(value);
                FramingChanged?.Invoke(this, EventArgs.Empty);
                RequestNextFrameRendering();
            }
        }
    }

    /// <summary>Turns the instrument by a mouse drag, about a point that stays where it is.</summary>
    /// <param name="azimuth">Degrees about the vertical.</param>
    /// <param name="elevation">Degrees of tilt.</param>
    /// <param name="pivotMm">The point of the model to turn about; null turns about the frame's center.</param>
    /// <remarks>
    /// The arithmetic is <see cref="ViewportCamera.Orbit"/>'s, where it is tested; this only
    /// keeps the named view in step, so an edit's rebuild starts from where the camera is.
    /// </remarks>
    public void Orbit(double azimuth, double elevation, (double X, double Y, double Z)? pivotMm = null) =>
        Moved(camera =>
        {
            camera.Orbit(azimuth, elevation, pivotMm);
            _view = camera.View;
        });

    /// <summary>The point of the instrument under a place on the viewport.</summary>
    /// <param name="clipX">Across, in clip coordinates.</param>
    /// <param name="clipY">Up, in clip coordinates.</param>
    /// <returns>What <see cref="ViewportCamera.Pick"/> finds, or null before anything is drawn.</returns>
    public PickedPoint? Pick(double clipX, double clipY)
    {
        if (_camera is not { } camera || Bounds.Width <= 0.0 || Bounds.Height <= 0.0)
        {
            return null;
        }

        return camera.Pick(_picture, Bounds.Width / Bounds.Height, clipX, clipY);
    }

    /// <summary>The electrode under a place on the viewport.</summary>
    /// <param name="clipX">Across, in clip coordinates.</param>
    /// <param name="clipY">Up, in clip coordinates.</param>
    /// <returns>The electrode and what it holds, or null where none is drawn there.</returns>
    public ElectrodeHolding? ElectrodeAt(double clipX, double clipY) =>
        Scene is { } scene && _camera is { } camera && Bounds is { Width: > 0.0, Height: > 0.0 }
            ? ViewportElectrodes.Under(scene, _drawnHidden, _picture, camera, Bounds.Width / Bounds.Height, clipX, clipY, _drawnCut)
            : null;

    /// <summary>The source, detector or recording plane marked at a place on the viewport.</summary>
    /// <param name="xPx">Pixels from the left.</param>
    /// <param name="yPx">Pixels from the top.</param>
    /// <returns>The mark, or null where none can be seen there.</returns>
    public PlacedMark? MarkAt(double xPx, double yPx) =>
        Scene is { } scene && Bounds is { Width: > 0.0, Height: > 0.0 } bounds && CurrentMatrix(bounds.Width / bounds.Height) is { } matrix
            ? ViewportMarks.At(scene, _picture, matrix, OnFlights(matrix), bounds.Width, bounds.Height, xPx, yPx)
            : null;

    /// <summary>The ion whose path is at a place on the viewport.</summary>
    /// <param name="xPx">Pixels from the left.</param>
    /// <param name="yPx">Pixels from the top.</param>
    /// <returns>The ion where it is nearest to there, or null where no path can be seen.</returns>
    public PickedFlight? FlightAt(double xPx, double yPx) =>
        Scene is { } scene && Bounds is { Width: > 0.0, Height: > 0.0 } bounds && CurrentMatrix(bounds.Width / bounds.Height) is { } matrix
            ? ViewportFlights.At(scene, _picture, matrix, OnFlights(matrix), bounds.Width, bounds.Height, xPx, yPx)
            : null;

    /// <summary>The ion selected, whose path the overlay draws over the picture, or null.</summary>
    public PickedFlight? SelectedFlight
    {
        get => _selectedFlight;
        set
        {
            if (!ReferenceEquals(_selectedFlight, value))
            {
                _selectedFlight = value;
                FramingChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private PickedFlight? _selectedFlight;

    /// <summary>The place a distance would be measured from at a place on the viewport.</summary>
    /// <param name="xPx">Pixels from the left.</param>
    /// <param name="yPx">Pixels from the top.</param>
    /// <returns>The place, or null where there is none.</returns>
    public MeasuredPoint? MeasuredAt(double xPx, double yPx) =>
        Scene is { } scene && _camera is { } camera && Bounds is { Width: > 0.0, Height: > 0.0 } bounds
            ? ViewportMeasure.At(
                scene, _drawnHidden, _picture, camera, OnFlights(camera.Matrix(bounds.Width / bounds.Height)), bounds.Width, bounds.Height, xPx, yPx, _drawnCut)
            : null;

    /// <summary>The ends of the line being measured, drawn over the picture by the overlay: none, one or two.</summary>
    public IReadOnlyList<MeasuredPoint> Measured
    {
        get => _measured;
        set
        {
            if (!_measured.SequenceEqual(value))
            {
                _measured = value;
                FramingChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private IReadOnlyList<MeasuredPoint> _measured = [];

    /// <summary>What is at a place on the viewport: where it is, and the potential or the electrode there.</summary>
    /// <param name="clipX">Across, in clip coordinates.</param>
    /// <param name="clipY">Up, in clip coordinates.</param>
    /// <returns>The reading, or null where the place is not a point of the instrument.</returns>
    public ViewportReading? ReadingAt(double clipX, double clipY) =>
        Scene is { } scene && _camera is { } camera && Bounds is { Width: > 0.0, Height: > 0.0 }
            ? ViewportReading.At(scene, _drawnHidden, _picture, camera, Bounds.Width / Bounds.Height, clipX, clipY, _drawnCut)
            : null;

    /// <summary>Brings a point of the viewport to its middle and zooms.</summary>
    /// <param name="clipX">The point across, in clip coordinates.</param>
    /// <param name="clipY">The point up.</param>
    /// <param name="factor">Above one zooms in.</param>
    public void CenterOn(double clipX, double clipY, double factor) =>
        Moved(camera => camera.CenterOn(clipX, clipY, factor));

    /// <summary>Enlarges a rectangle of the viewport until it fills it.</summary>
    /// <param name="clipX0">One corner across, in clip coordinates.</param>
    /// <param name="clipY0">That corner up.</param>
    /// <param name="clipX1">The opposite corner across.</param>
    /// <param name="clipY1">The opposite corner up.</param>
    public void ZoomTo(double clipX0, double clipY0, double clipX1, double clipY1) =>
        Moved(camera => camera.ZoomTo(clipX0, clipY0, clipX1, clipY1));

    /// <summary>Moves the picture across the screen, in clip coordinates.</summary>
    /// <param name="clipX">How far across.</param>
    /// <param name="clipY">How far up.</param>
    public void PanBy(double clipX, double clipY) => Moved(camera => camera.PanBy(clipX, clipY));

    /// <summary>Zooms about a point on the screen, in clip coordinates.</summary>
    /// <param name="factor">Above one zooms in.</param>
    /// <param name="clipX">The cursor across.</param>
    /// <param name="clipY">The cursor up.</param>
    public void ZoomAbout(double factor, double clipX, double clipY) =>
        Moved(camera => camera.ZoomAbout(factor, clipX, clipY));

    /// <summary>Turns to a view and fits it exactly, leaving nothing of the mouse behind.</summary>
    /// <param name="view">Azimuth and elevation, in degrees.</param>
    public void Fit((double Azimuth, double Elevation) view)
    {
        _view = view;
        Moved(camera => camera.Fit(view));
    }

    private void Moved(Action<ViewportCamera> move)
    {
        if (_camera is not { } camera)
        {
            return;
        }

        move(camera);
        FramingChanged?.Invoke(this, EventArgs.Empty);
        RequestNextFrameRendering();
    }

    /// <summary>Shows a newer frame of a run that is still going.</summary>
    /// <param name="frame">The run as it stands.</param>
    /// <remarks>
    /// <para>
    /// <b>Coalesced rather than queued, and that is the decision.</b> A viewport wants the
    /// newest packet, not every packet: a queue shows one from four frames ago with three
    /// behind it, falling further behind the longer it is watched. So a frame that arrives
    /// before the last one was drawn replaces it.
    /// </para>
    /// <para>
    /// The upload itself has to happen on the render thread, because that is where the GL
    /// context is - so this only hands the frame over and asks for a redraw.
    /// </para>
    /// </remarks>
    public void Show(ViewportOutcome frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        lock (_gate)
        {
            _pending = frame;
        }

        RequestNextFrameRendering();
    }

    /// <inheritdoc />
    protected override void OnOpenGlInit(GlInterface gl)
    {
        _gl = GL.GetApi(gl.GetProcAddress);

        _program = Link(_gl, Header(GlVersion));
        _mvpLocation = _gl.GetUniformLocation(_program, "uModelViewProjection");
        _colorLocation = _gl.GetUniformLocation(_program, "uColor");
        _alphaLocation = _gl.GetUniformLocation(_program, "uAlpha");

        if (Scene is not { } scene)
        {
            return;
        }

        _picture = Composed(scene, ConductorOpacity, _hidden, _cut);
        _drawnHidden = _hidden;
        _drawnCut = _cut;
        _metalChanged = false;

        foreach (var layer in _picture)
        {
            _uploaded[layer.Name] = Upload(_gl, layer);
        }

        var camera = new ViewportCamera(scene, _view);
        camera.Holding(_drawnCut);
        _camera = camera;
        FramingChanged?.Invoke(this, EventArgs.Empty);

        _gl.Enable(EnableCap.DepthTest);
    }

    /// <inheritdoc />
    protected override unsafe void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_gl is not { } api)
        {
            return;
        }

        ViewportOutcome? arrived;
        ViewportOutcome? replaced;
        bool held;

        lock (_gate)
        {
            // Cleared BEFORE the frame is read, so the race can post twice and can never
            // drop the last one.
            arrived = _pending;
            _pending = null;
            replaced = _replacement;
            _replacement = null;
            held = _replacementHeld;

            if (replaced is not null)
            {
                _cut = _replacementCut;
            }
        }

        // The scene before the frame: a frame posted after a replacement is a frame of the
        // new scene, and taking it into the old one's camera would be lost on the rebuild.
        if (replaced is { } scene)
        {
            Rebuild(api, scene, held);
        }

        if (_metalChanged)
        {
            ReplaceMetal(api);
        }

        if (arrived is { } frame)
        {
            Arrive(api, frame);
        }

        var scaling = (this.GetVisualRoot() as IRenderRoot)?.RenderScaling ?? 1.0;
        var width = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
        var height = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));

        // Avalonia composites this control, so it hands over a framebuffer object and
        // every draw has to name it. Drawing without binding it gives a frame that is
        // black even where the clear color should be, which reads as a renderer that
        // drew nothing at all.
        api.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
        api.Viewport(0, 0, (uint)width, (uint)height);

        var (gr, gg, gb) = ColorRamp.Ground;
        api.ClearColor((float)gr, (float)gg, (float)gb, 1.0f);
        api.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));
        api.Enable(EnableCap.DepthTest);
        api.UseProgram(_program);

        // Rebuilt per frame because it depends on the window's shape; the expensive half,
        // measuring the instrument, was done once.
        var mvp = _camera is { } camera
            ? camera.Project((double)width / height)
            : Framing.Identity();

        fixed (float* m = mvp)
        {
            api.UniformMatrix4(_mvpLocation, 1, false, m);
        }

        var picture = _picture;

        foreach (var layer in picture)
        {
            if (_uploaded.TryGetValue(layer.Name, out var uploaded))
            {
                Draw(api, layer, uploaded);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (_gl is not { } api)
        {
            return;
        }

        foreach (var layer in _uploaded.Values)
        {
            Release(api, layer);
        }

        _uploaded.Clear();

        if (_program != 0)
        {
            api.DeleteProgram(_program);
            _program = 0;
        }

        _gl = null;
    }

    /// <summary>The <c>#version</c> line, and whatever the dialect makes mandatory.</summary>
    /// <remarks>
    /// ES additionally requires a declared default precision for floats, which desktop GL
    /// ignores rather than refuses - so it could be emitted unconditionally. It is emitted
    /// only for ES because a header that says what the context is is worth more than one
    /// that is merely accepted.
    /// </remarks>
    private static string Header(GlVersion version) =>
        version.Type == GlProfileType.OpenGLES
            ? "#version 300 es\nprecision highp float;\n\n"
            : "#version 330 core\n\n";

    /// <summary>The fragment shader, with the lighting the rasterizer uses written into it.</summary>
    /// <remarks>
    /// <para>
    /// <b>Built from <see cref="ViewportPicture.Light"/> and <see cref="ViewportPicture.Ambient"/>
    /// rather than written out</b>, so a still and the window cannot light the same surface
    /// differently: a number typed into GLSL is a second copy of a decision.
    /// </para>
    /// <para>
    /// Two-sided lambert with the ambient term, and a zero normal gets the ambient alone - GLSL
    /// leaves the normalization of a zero vector undefined, which is not a direction.
    /// </para>
    /// </remarks>
    private static string FragmentBody()
    {
        var (lx, ly, lz) = ViewportPicture.Light;
        var ambient = ViewportPicture.Ambient;

        return $$"""
            in vec3 vNormal;
            in vec3 vColor;
            uniform vec3 uColor;
            uniform float uAlpha;
            out vec4 fragColor;
            void main()
            {
                vec3 light = normalize(vec3({{Float(lx)}}, {{Float(ly)}}, {{Float(lz)}}));
                float size = length(vNormal);
                float lambert = size > 0.0 ? abs(dot(vNormal / size, light)) : 0.0;
                fragColor = vec4(uColor * vColor * ({{Float(ambient)}} + {{Float(1.0 - ambient)}} * lambert), uAlpha);
            }
            """;
    }

    /// <summary>A GLSL float literal.</summary>
    /// <remarks>
    /// Always with a decimal point, because GLSL ES does not convert an integer in float
    /// arithmetic - a constant that happened to be whole would print as <c>1</c>, and
    /// <c>1 * lambert</c> is a compile error that Avalonia reports as a black window.
    /// </remarks>
    private static string Float(double value) =>
        value.ToString("0.0###############", CultureInfo.InvariantCulture);

    private static PictureLayer? Find(IReadOnlyList<PictureLayer> picture, string name) =>
        picture.FirstOrDefault(layer => layer.Name == name);

    private static (List<Mesh> Meshes, List<Line> Lines) Upload(GL api, PictureLayer layer) =>
        ([.. layer.Meshes.Select(m => Mesh.Upload(api, m))], [.. layer.Lines.Select(l => Line.Upload(api, l))]);

    private static void Release(GL api, (List<Mesh> Meshes, List<Line> Lines) layer)
    {
        foreach (var mesh in layer.Meshes)
        {
            api.DeleteVertexArray(mesh.Vao);
            api.DeleteBuffer(mesh.Vbo);
            api.DeleteBuffer(mesh.Ebo);
        }

        foreach (var line in layer.Lines)
        {
            api.DeleteVertexArray(line.Vao);
            api.DeleteBuffer(line.Vbo);
        }
    }

    /// <summary>Releases everything uploaded and uploads a new scene in its place.</summary>
    private void Rebuild(GL api, ViewportOutcome scene, bool held)
    {
        foreach (var layer in _uploaded.Values)
        {
            Release(api, layer);
        }

        _uploaded.Clear();

        _scene = scene;

        var picture = Composed(scene, ConductorOpacity, _hidden, _cut);

        foreach (var layer in picture)
        {
            _uploaded[layer.Name] = Upload(api, layer);
        }

        _picture = picture;
        _drawnHidden = _hidden;
        _drawnCut = _cut;
        _metalChanged = false;

        if (held && _camera is { } standing)
        {
            standing.Holding(_drawnCut);

            // The camera has not moved, but the flights have, and the marks where they stopped are the overlays'.
            FramingChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var camera = new ViewportCamera(scene, _view);
        camera.Holding(_drawnCut);

        if (_camera is { } previous)
        {
            camera.KeepZoomFrom(previous);
        }

        _camera = camera;
        FramingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What was left out of the picture now drawn, which a pick is made in.</summary>
    private IReadOnlySet<string> _drawnHidden = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The plane the picture now drawn is cut on.</summary>
    private ViewportCut? _drawnCut;

    /// <summary>Draws the instrument again with other electrodes hidden, or cut on another plane.</summary>
    /// <remarks>
    /// Every layer but the density, which a watch may have moved on since the scene was measured
    /// and which keeps its buffers.
    /// </remarks>
    private void ReplaceMetal(GL api)
    {
        // Cleared before the names are read, so a change made meanwhile is drawn next frame
        // rather than lost.
        _metalChanged = false;

        if (Scene is not { } scene)
        {
            return;
        }

        var hidden = _hidden;
        var cut = _cut;
        var composed = Composed(scene, ConductorOpacity, hidden, cut);
        var live = Find(_picture, "density");

        // All but the density, which a watch may have moved on since the scene was measured. The
        // order is the new composition's: showing flights through the metal draws the metal first.
        foreach (var layer in composed.Where(l => l.Name != "density" || live is null))
        {
            if (_uploaded.TryGetValue(layer.Name, out var old))
            {
                Release(api, old);
            }

            _uploaded[layer.Name] = Upload(api, layer);
        }

        _picture = [.. composed.Select(layer => layer.Name == "density" && live is not null ? live : layer)];
        _drawnHidden = hidden;
        _drawnCut = cut;
        _camera?.Holding(cut);

        // The camera has not moved, and the ruler may: it sits where the picture is emptiest.
        FramingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes in a frame of a run that is still going.</summary>
    /// <remarks>
    /// <para>
    /// Only the density is rebuilt. The sequencer refuses a stage that moves an electrode, so
    /// the conductors are identical at every instant by construction - and re-uploading a
    /// trap's whole mesh every frame is what makes a watch stutter.
    /// </para>
    /// <para>
    /// The frame only grows. A packet that drifts out of the box it was framed in leaves an
    /// empty viewport, and re-measuring per frame would make the camera breathe with the
    /// packet instead of letting the packet move.
    /// </para>
    /// </remarks>
    private void Arrive(GL api, ViewportOutcome frame)
    {
        var density = ViewportPicture.DensityLayer(frame);
        var index = _picture.ToList().FindIndex(layer => layer.Name == "density");

        if (index < 0 || !_uploaded.TryGetValue(density.Name, out var old))
        {
            return;
        }

        Release(api, old);
        _uploaded[density.Name] = Upload(api, density);

        var layers = _picture.ToArray();
        layers[index] = density;
        _picture = layers;

        if (_camera is { } camera)
        {
            camera.Take(frame);
            FramingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The attribute a vertex's own color is in.</summary>
    /// <remarks>
    /// A mesh or a line with no colors leaves it off and reads the current value, which is white
    /// and has to be set before <b>each</b> draw: after a draw that had it on, as the cutting
    /// plane's does, OpenGL leaves the value unspecified, and once a frame would tint all the
    /// metal drawn after the plane on a driver that keeps the last vertex's color there.
    /// </remarks>
    private const uint ColorAttribute = 2;

    /// <summary>Draws one layer by the rules the composition gave it.</summary>
    private unsafe void Draw(GL api, PictureLayer layer, (List<Mesh> Meshes, List<Line> Lines) uploaded)
    {
        var translucent = layer.Alpha < 1.0;

        if (translucent)
        {
            api.Enable(EnableCap.Blend);

            // The color is blended and the frame's own opacity is not. Blended alike, translucent
            // metal left the frame part transparent, the window then blended it over the white
            // page a second time, and seen-through grounded metal all but disappeared - in the
            // window only, since a still has nothing behind it.
            api.BlendFuncSeparate(
                BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.Zero, BlendingFactor.One);
        }

        if (!layer.WritesDepth)
        {
            api.DepthMask(false);
        }

        if (layer.Behind)
        {
            api.DepthFunc(DepthFunction.Greater);
        }

        api.Uniform1(_alphaLocation, (float)layer.Alpha);

        foreach (var line in uploaded.Lines)
        {
            api.Uniform3(_colorLocation, line.R, line.G, line.B);
            api.VertexAttrib3(ColorAttribute, 1f, 1f, 1f);
            api.BindVertexArray(line.Vao);
            api.DrawArrays(PrimitiveType.LineStrip, 0, (uint)line.Count);
        }

        foreach (var mesh in uploaded.Meshes)
        {
            api.Uniform3(_colorLocation, mesh.R, mesh.G, mesh.B);
            api.VertexAttrib3(ColorAttribute, 1f, 1f, 1f);
            api.BindVertexArray(mesh.Vao);
            api.DrawElements(PrimitiveType.Triangles, (uint)mesh.Count, DrawElementsType.UnsignedInt, null);
        }

        if (layer.Behind)
        {
            api.DepthFunc(DepthFunction.Less);
        }

        if (!layer.WritesDepth)
        {
            api.DepthMask(true);
        }

        if (translucent)
        {
            api.Disable(EnableCap.Blend);
        }
    }

    private static uint Link(GL api, string header)
    {
        var vertex = Compile(api, ShaderType.VertexShader, header + VertexBody);
        var fragment = Compile(api, ShaderType.FragmentShader, header + FragmentBody());

        var program = api.CreateProgram();
        api.AttachShader(program, vertex);
        api.AttachShader(program, fragment);
        api.LinkProgram(program);

        api.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);

        if (linked == 0)
        {
            throw new InvalidOperationException(
                "the viewport's shader program did not link: " + api.GetProgramInfoLog(program));
        }

        api.DetachShader(program, vertex);
        api.DetachShader(program, fragment);
        api.DeleteShader(vertex);
        api.DeleteShader(fragment);

        return program;
    }

    private static uint Compile(GL api, ShaderType type, string source)
    {
        var shader = api.CreateShader(type);
        api.ShaderSource(shader, source);
        api.CompileShader(shader);

        api.GetShader(shader, ShaderParameterName.CompileStatus, out var compiled);

        if (compiled == 0)
        {
            // Named rather than swallowed. Avalonia catches what comes out of
            // OnOpenGlInit and disables the control, so a silent failure here is a black
            // window with no explanation anywhere - which is exactly how the dialect
            // mismatch presented.
            throw new InvalidOperationException(
                $"the viewport's {type} did not compile: {api.GetShaderInfoLog(shader)}");
        }

        return shader;
    }
}
