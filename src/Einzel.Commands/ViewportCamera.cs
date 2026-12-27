namespace Einzel.Commands;

/// <summary>
/// The viewport's camera over one scene: which named view it looks from, and a frame that
/// holds everything drawn, including what a watched run has drifted into.
/// </summary>
/// <remarks>
/// <para>
/// <b>Here rather than in the window's GL control, because the control cannot be tested.</b>
/// The first version of this bookkeeping lived in <c>SceneView</c> and unioned the frame
/// fitted for a new view with the frame of the previous view. The two are boxes in different
/// view coordinates, so the union carried the old box's rotated corners across: the frame
/// never shrank and grew on every click of a named view. A cube filled about half the frame
/// after one iso-to-side switch and less after each round trip. Nothing caught it, because
/// the only code that could was inside a control that needs a GL context.
/// </para>
/// <para>
/// <b>What a watch adds is kept as a box in the model's own coordinates</b>, which does not
/// depend on the view. Turning the camera fits the scene afresh at the new angles and takes
/// that box in at those same angles, so switching views and back gives the frame you started
/// with. Within one view a new frame of a watch is taken in exactly, since two boxes at the
/// same angles have a union that is a box.
/// </para>
/// <para>
/// <b>A person can also orbit, pan and zoom, and none of it is a named view.</b> Zoom and pan
/// are kept apart from the fitted frame, as a scale and a shift applied in clip space after
/// it, so a named view or <see cref="Fit()"/> is still exact and still repeatable whatever was
/// done with the mouse in between. An orbit keeps the scale and the center it started from
/// and turns about them: refitting at every angle, as a named view does, would make the
/// picture swell and shrink under the cursor - a long thin analyzer turned end-on fills the
/// screen - which is the frame changing because the camera moved, not because the person
/// asked it to.
/// </para>
/// <para>
/// <b>A turn may be about any point, and from the window it is about the point under the
/// cursor.</b> Turning about the middle of the instrument is right for the whole instrument
/// and wrong for a detail: zoomed in on a slot, the first drag swings the slot out of the
/// picture, because the pivot is somewhere else. A pivot keeps its place on the screen and
/// its depth, so the frame's center is carried round it (<see cref="Framing.CenterAbout"/>)
/// and what is pointed at turns where it is.
/// </para>
/// <para>
/// Locked, because a named view is chosen on the UI thread and a watched frame arrives on the
/// render thread.
/// </para>
/// </remarks>
public sealed class ViewportCamera
{
    /// <summary>The least and the most a person can zoom, as multiples of the fitted frame.</summary>
    private const double MinimumZoom = 1e-3, MaximumZoom = 1e4;

    private readonly Lock _gate = new();
    private readonly ViewportOutcome _scene;

    private (double Azimuth, double Elevation) _view;
    private Framing _framing;
    private ((double X, double Y, double Z) Low, (double X, double Y, double Z) High)? _watched;
    private ((double X, double Y, double Z) Low, (double X, double Y, double Z) High)? _reach;
    private IReadOnlyList<(double X, double Y, double Z)> _cut = [];

    // The corners the frame was last fitted to with the instrument: a tilted plane's, or none.
    private IReadOnlyList<(double X, double Y, double Z)> _fittedCut = [];
    private double _zoom = 1.0;
    private (double X, double Y) _pan;
    private bool _turnedByHand;

    /// <summary>Frames a scene from a view.</summary>
    /// <param name="scene">What the command layer measured.</param>
    /// <param name="view">Azimuth and elevation, in degrees.</param>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is null.</exception>
    public ViewportCamera(ViewportOutcome scene, (double Azimuth, double Elevation) view)
    {
        ArgumentNullException.ThrowIfNull(scene);

        _scene = scene;
        _view = view;
        _framing = Framing.Measure(scene, view.Azimuth, view.Elevation);
    }

    /// <summary>The view the camera looks from, in degrees of azimuth and elevation.</summary>
    public (double Azimuth, double Elevation) View
    {
        get
        {
            lock (_gate)
            {
                return _view;
            }
        }
    }

    /// <summary>How far the person has zoomed in from the fitted frame; one is not at all.</summary>
    public double Zoom
    {
        get
        {
            lock (_gate)
            {
                return _zoom;
            }
        }
    }

    /// <summary>The frame, at the current view, before any zoom or pan.</summary>
    public Framing Framing
    {
        get
        {
            lock (_gate)
            {
                return _framing;
            }
        }
    }

    /// <summary>Turns the camera to another view and fits the frame to what it sees.</summary>
    /// <param name="view">Azimuth and elevation, in degrees.</param>
    /// <returns>The new frame.</returns>
    public Framing Turn((double Azimuth, double Elevation) view)
    {
        lock (_gate)
        {
            _view = view;
            _turnedByHand = false;

            var fitted = Framing.Measure(_scene, view.Azimuth, view.Elevation);

            _framing = _watched is { } box
                ? fitted.Union(Framing.Around(Corners(box), view.Azimuth, view.Elevation))
                : fitted;

            _fittedCut = _cut;
            _framing = Taking(_framing, _fittedCut);

            return _framing;
        }
    }

    /// <summary>A frame with a tilted plane's corners taken in; as it was where there are none.</summary>
    private static Framing Taking(Framing framing, IReadOnlyList<(double X, double Y, double Z)> corners) =>
        corners.Count > 0 ? framing.Union(Framing.Around(corners, framing.Azimuth, framing.Elevation)) : framing;

    /// <summary>Says what plane the instrument is cut open on, so that the next fit shows all of it.</summary>
    /// <param name="cut">The cut, or null for none.</param>
    /// <remarks>
    /// The frame does not move now. A plane is tilted by a slider, and a picture that swelled and
    /// shrank as it was dragged would hide what the slider does.
    /// </remarks>
    public void Holding(ViewportCut? cut)
    {
        lock (_gate)
        {
            _cut = cut?.Corners ?? [];
        }
    }

    /// <summary>The matrix the scene is drawn with: the frame, then the person's zoom and pan.</summary>
    /// <param name="aspect">Viewport width over height.</param>
    /// <returns>A column-major 4x4: element <c>[column * 4 + row]</c>.</returns>
    /// <remarks>
    /// Exactly <see cref="Framing.Matrix"/> until somebody zooms or pans, so a camera nobody
    /// has touched draws what a still of the same view draws.
    /// </remarks>
    public double[] Matrix(double aspect)
    {
        lock (_gate)
        {
            var matrix = _framing.Matrix(aspect);

            if (_zoom == 1.0 && _pan == (0.0, 0.0))
            {
                return matrix;
            }

            // Clip x' = zoom * x + pan * w, written into the rows of the matrix so the GPU and
            // the ruler both get it from one place. w is the bottom row, one for an
            // orthographic projection, but written generally rather than assumed.
            for (var column = 0; column < 4; column++)
            {
                var w = matrix[(column * 4) + 3];

                matrix[(column * 4) + 0] = (_zoom * matrix[(column * 4) + 0]) + (_pan.X * w);
                matrix[(column * 4) + 1] = (_zoom * matrix[(column * 4) + 1]) + (_pan.Y * w);
            }

            return matrix;
        }
    }

    /// <summary>What this camera shows on a screen of a shape, as a still can be told it.</summary>
    /// <param name="aspect">Viewport width over height.</param>
    /// <returns>The camera; a still of the same shape drawn from it is this picture.</returns>
    /// <remarks>
    /// How a view turned and zoomed by hand is written down: <c>einzel render still --camera</c>
    /// takes the spelling, so saving the picture from the window and drawing it from the command
    /// line are one picture.
    /// </remarks>
    public StillCamera Still(double aspect)
    {
        lock (_gate)
        {
            return _framing.Shown(aspect, _zoom, _pan.X, _pan.Y);
        }
    }

    /// <summary>The same matrix in single precision, as the GPU wants it.</summary>
    /// <param name="aspect">Viewport width over height.</param>
    /// <returns>A column-major 4x4.</returns>
    public float[] Project(double aspect) => [.. Matrix(aspect).Select(v => (float)v)];

    /// <summary>Zooms by a factor, keeping the point under the cursor where it is.</summary>
    /// <param name="factor">Above one zooms in.</param>
    /// <param name="clipX">The cursor, in clip coordinates from minus one to one.</param>
    /// <param name="clipY">The cursor, in clip coordinates, upward.</param>
    /// <remarks>
    /// About the cursor rather than the middle of the screen, because what a person zooms
    /// toward is what they are pointing at. Bounded at a thousandth and ten thousand times the
    /// fit, so a wheel spun far enough cannot drive the scale to zero or to infinity.
    /// </remarks>
    public void ZoomAbout(double factor, double clipX, double clipY)
    {
        lock (_gate)
        {
            var zoom = Math.Clamp(_zoom * factor, MinimumZoom, MaximumZoom);
            var ratio = zoom / _zoom;

            _pan = (clipX - (ratio * (clipX - _pan.X)), clipY - (ratio * (clipY - _pan.Y)));
            _zoom = zoom;
        }
    }

    /// <summary>Moves the picture across the screen.</summary>
    /// <param name="clipX">How far, in clip coordinates.</param>
    /// <param name="clipY">How far, in clip coordinates, upward.</param>
    public void PanBy(double clipX, double clipY)
    {
        lock (_gate)
        {
            _pan = (_pan.X + clipX, _pan.Y + clipY);
        }
    }

    /// <summary>Zooms by a factor and brings a point of the screen to its middle.</summary>
    /// <param name="clipX">The point across, in clip coordinates from minus one to one.</param>
    /// <param name="clipY">The point up, in clip coordinates.</param>
    /// <param name="factor">Above one zooms in.</param>
    /// <remarks>
    /// What a double click on the instrument does: the thing clicked is what the person wants
    /// more of, so it is put in the middle and enlarged. Bounded as <see cref="ZoomAbout"/> is.
    /// </remarks>
    public void CenterOn(double clipX, double clipY, double factor)
    {
        lock (_gate)
        {
            var zoom = Math.Clamp(_zoom * factor, MinimumZoom, MaximumZoom);
            var ratio = zoom / _zoom;

            _pan = (-ratio * (clipX - _pan.X), -ratio * (clipY - _pan.Y));
            _zoom = zoom;
        }
    }

    /// <summary>Enlarges a rectangle of the screen until it fills the viewport.</summary>
    /// <param name="clipX0">One corner across, in clip coordinates.</param>
    /// <param name="clipY0">That corner up.</param>
    /// <param name="clipX1">The opposite corner across.</param>
    /// <param name="clipY1">The opposite corner up.</param>
    /// <returns>False, with nothing changed, where the rectangle has no width or no height.</returns>
    /// <remarks>
    /// The rectangle's middle goes to the middle of the screen and the whole of it stays in
    /// view: the scale is the smaller of the two that fit its width and its height, so a wide
    /// rectangle in a tall window is fitted by its width. Clip coordinates run two units
    /// across either way, whatever the window's shape, so no aspect ratio is needed.
    /// </remarks>
    public bool ZoomTo(double clipX0, double clipY0, double clipX1, double clipY1)
    {
        var width = Math.Abs(clipX1 - clipX0);
        var height = Math.Abs(clipY1 - clipY0);

        if (!(width > 0.0) || !(height > 0.0) || !double.IsFinite(width) || !double.IsFinite(height))
        {
            return false;
        }

        CenterOn((clipX0 + clipX1) / 2.0, (clipY0 + clipY1) / 2.0, Math.Min(2.0 / width, 2.0 / height));

        return true;
    }

    /// <summary>Finds the point of the instrument under a place on the screen.</summary>
    /// <param name="picture">The composed picture, as drawn.</param>
    /// <param name="aspect">Viewport width over height.</param>
    /// <param name="clipX">The place across, in clip coordinates.</param>
    /// <param name="clipY">The place up, in clip coordinates.</param>
    /// <returns>
    /// The nearest drawn surface there; where there is none, the point on the line of sight at
    /// the depth of what is drawn nearest on screen, or of the middle of the scene when nothing
    /// is in view.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="picture"/> is null.</exception>
    public PickedPoint Pick(IReadOnlyList<PictureLayer> picture, double aspect, double clipX, double clipY)
    {
        ArgumentNullException.ThrowIfNull(picture);

        double[] matrix;
        (double X, double Y, double Z) middle;

        lock (_gate)
        {
            matrix = Matrix(aspect);

            var (low, high) = Reach();
            middle = ((low.X + high.X) / 2.0, (low.Y + high.Y) / 2.0, (low.Z + high.Z) / 2.0);
        }

        return ViewportPick.At(picture, matrix, aspect, clipX, clipY, middle);
    }

    /// <summary>Turns the camera by an amount about a point, keeping the scale.</summary>
    /// <param name="azimuth">How far to turn about the vertical, in degrees.</param>
    /// <param name="elevation">How far to tilt, in degrees; held between straight up and down.</param>
    /// <param name="pivotMm">
    /// The point of the model that keeps its place on the screen, in millimeters; null turns
    /// about the frame's own center.
    /// </param>
    /// <returns>The new frame.</returns>
    /// <remarks>
    /// <para>
    /// <b>Not a refit.</b> The frame keeps its half-extents, so the instrument turns at the
    /// size it was; <see cref="Turn"/> and <see cref="Fit()"/> refit.
    /// </para>
    /// <para>
    /// <b>About the frame's center, the depth needs no change.</b> <see cref="Framing.Matrix"/>
    /// gives the frame a depth of twice its largest half-extent, and a box with those
    /// half-extents fits inside a sphere of at most the square root of three times the
    /// largest, so nothing that was in the frame can be carried past the near or far plane by
    /// turning about its center. A first version measured the scene's reach and widened the
    /// depth to it; breaking that changed no test, which is how it was found to be redundant.
    /// </para>
    /// <para>
    /// <b>About any other point it does.</b> The center is carried round the pivot, so after
    /// half a turn about one end of a long analyzer the frame is centered a whole length away
    /// from where the instrument is, and the far end would be cut off by the far plane. The
    /// frame's depth is then set to how far the scene reaches from the new center along the
    /// line of sight, from the box of everything drawn.
    /// </para>
    /// </remarks>
    public Framing Orbit(double azimuth, double elevation, (double X, double Y, double Z)? pivotMm = null)
    {
        lock (_gate)
        {
            var from = _view;

            _view = (
                Wrap(_view.Azimuth + azimuth),
                Math.Clamp(_view.Elevation + elevation, -90.0, 90.0));
            _turnedByHand = true;

            if (pivotMm is not { } pivot)
            {
                _framing = _framing with { Azimuth = _view.Azimuth, Elevation = _view.Elevation };

                return _framing;
            }

            var turned = _framing with
            {
                CenterMm = Framing.CenterAbout(_framing.CenterMm, pivot, from, _view),
                Azimuth = _view.Azimuth,
                Elevation = _view.Elevation,
            };

            _framing = turned with { HalfDepthMm = DepthToHold(turned) };

            return _framing;
        }
    }

    /// <summary>Refits the frame at the current view and undoes any zoom and pan.</summary>
    /// <returns>The new frame.</returns>
    public Framing Fit() => Fit(View);

    /// <summary>Turns to a view, refits the frame there, and undoes any zoom and pan.</summary>
    /// <param name="view">Azimuth and elevation, in degrees.</param>
    /// <returns>The new frame.</returns>
    /// <remarks>
    /// What a named view button does: a named view is exact, so arriving at one leaves nothing
    /// of the mouse behind.
    /// </remarks>
    public Framing Fit((double Azimuth, double Elevation) view)
    {
        lock (_gate)
        {
            _zoom = 1.0;
            _pan = (0.0, 0.0);
        }

        return Turn(view);
    }

    /// <summary>Carries a person's zoom and pan over from the camera this one replaces.</summary>
    /// <param name="previous">The camera of the scene before an edit.</param>
    /// <exception cref="ArgumentNullException"><paramref name="previous"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// An edit refits the frame to the new scene, and a person zoomed in on a slit to watch
    /// what an edit does to it wants to stay zoomed in on the slit. Where they were looking is
    /// kept as a scale and a shift of the fitted frame, so a small edit leaves the same
    /// region on screen and a large one at least the same zoom.
    /// </para>
    /// <para>
    /// <b>A camera turned by hand keeps its whole frame.</b> Its frame is no longer the fit
    /// of any view: it has the half-extents it was turned with and, after a turn about a
    /// point, a center carried away from the middle of the instrument. Refitting the new scene
    /// at the same angles and laying the old zoom and shift over that would put a different
    /// part of the instrument on screen after every edit. So the frame itself is carried
    /// over, with its depth measured again against the new scene.
    /// </para>
    /// <para>
    /// <b>Unless the person is looking at the whole instrument and the edit changed how far
    /// it reaches.</b> Every drag turns the camera by hand, a few pixels of one included, and
    /// the first version kept the frame after any of them: lengthen a tube after nudging the
    /// view and the far end was drawn off the screen, where before this camera could be
    /// turned about a point the picture refitted. Somebody who has neither zoomed nor moved
    /// the picture is looking at all of it, so when what is drawn reaches somewhere it did not
    /// (<see cref="ReachTolerance"/>), the edit's camera fits the new scene at the angles it
    /// was turned to. Zoomed in on a part, the frame is kept whatever the edit did, and Fit
    /// or a named view is how the person asks for the rest.
    /// </para>
    /// <para>
    /// <b>A frame fitted to a tilted cutting plane stays fitted to it.</b> The corners the last fit
    /// took in are taken in again where the edit left the instrument reaching where it did, so the
    /// picture does not move; where it reaches somewhere else, the plane as it is now is.
    /// </para>
    /// </remarks>
    public void KeepZoomFrom(ViewportCamera previous)
    {
        ArgumentNullException.ThrowIfNull(previous);

        double zoom;
        (double X, double Y) pan;
        Framing? turned;
        Framing? reached = null;
        IReadOnlyList<(double X, double Y, double Z)> fittedCut;

        lock (previous._gate)
        {
            zoom = previous._zoom;
            pan = previous._pan;
            turned = previous._turnedByHand ? previous._framing : null;
            fittedCut = previous._fittedCut;

            // How far the scene before the edit reached at the angles it was turned to, asked
            // only where it decides something: of a camera looking at the whole instrument, or one
            // fitted to a plane.
            if (turned is not null ? !previous.LooksAtAPart : fittedCut.Count > 0)
            {
                reached = Framing.Measure(previous._scene, previous._view.Azimuth, previous._view.Elevation);
            }
        }

        lock (_gate)
        {
            _zoom = zoom;
            _pan = pan;
            _fittedCut = fittedCut;

            if (turned is null)
            {
                if (reached is not null)
                {
                    _fittedCut = SameReach(reached, _framing) ? fittedCut : _cut;
                    _framing = Taking(_framing, _fittedCut);
                }

                return;
            }

            _view = (turned.Azimuth, turned.Elevation);

            if (reached is not null)
            {
                var reaches = Framing.Measure(_scene, turned.Azimuth, turned.Elevation);

                if (!SameReach(reached, reaches))
                {
                    _fittedCut = fittedCut.Count > 0 ? _cut : fittedCut;
                    _framing = Taking(reaches, _fittedCut);
                    _turnedByHand = false;

                    return;
                }
            }

            _framing = turned with { HalfDepthMm = Math.Max(turned.HalfDepthMm, DepthToHold(turned)) };
            _turnedByHand = true;
        }
    }

    /// <summary>Takes in a frame of a run that is still going.</summary>
    /// <param name="frame">The run as it stands.</param>
    /// <returns>The frame, grown to hold it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="frame"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// The frame only grows. A packet that drifts out of the box it was framed in leaves an
    /// empty viewport, and re-measuring per frame would make the camera breathe with the
    /// packet instead of letting the packet move.
    /// </para>
    /// <para>
    /// <b>A view turned by hand and zoomed in on a part is left where it is.</b> Growing is a
    /// union of the frame with the run's frame, and after a turn about a point the frame is
    /// centered away from the instrument: the union of two boxes an instrument's length apart
    /// is twice as wide and centered between them, so the first frame of a watch shrank the
    /// picture and moved the detail the person had zoomed in on. Such a camera takes the
    /// run's reach into its depth, so the packet is not cut off by the near or far plane, and
    /// into what Fit and a named view fit to, and changes nothing across the screen.
    /// </para>
    /// </remarks>
    public Framing Take(ViewportOutcome frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        lock (_gate)
        {
            foreach (var (x, y, z) in Framing.Points(frame))
            {
                _watched = _watched is { } box
                    ? ((Math.Min(box.Low.X, x), Math.Min(box.Low.Y, y), Math.Min(box.Low.Z, z)),
                       (Math.Max(box.High.X, x), Math.Max(box.High.Y, y), Math.Max(box.High.Z, z)))
                    : ((x, y, z), (x, y, z));
            }

            if (LooksAtAPart)
            {
                _framing = _framing with { HalfDepthMm = Math.Max(_framing.HalfDepthMm, DepthToHold(_framing)) };

                return _framing;
            }

            _framing = _framing.Union(Framing.Measure(frame, _view.Azimuth, _view.Elevation));

            return _framing;
        }
    }

    /// <summary>
    /// How far two measures of a scene may differ, as a fraction of the larger one's largest
    /// half-extent, and still be the same reach: half a percent.
    /// </summary>
    /// <remarks>
    /// A frame is drawn with eight percent of room round it (<see cref="Framing.Matrix"/>),
    /// so a scene that grew by less than this is still wholly on screen in the frame it had.
    /// A flight path that ends a few micrometers from where it did before an edit is not a
    /// reason to move the picture.
    /// </remarks>
    private const double ReachTolerance = 0.005;

    /// <summary>
    /// Whether the person has turned the camera by hand and then zoomed in or moved the
    /// picture: they are looking at a part of the instrument, and the view is theirs to keep.
    /// Read under the lock.
    /// </summary>
    private bool LooksAtAPart => _turnedByHand && (_zoom != 1.0 || _pan != (0.0, 0.0));

    /// <summary>Whether two measures of a scene at the same angles reach the same places.</summary>
    private static bool SameReach(Framing before, Framing after)
    {
        var scale = Math.Max(
            Math.Max(before.HalfWidthMm, before.HalfHeightMm),
            Math.Max(Math.Max(before.HalfDepthMm, after.HalfWidthMm), Math.Max(after.HalfHeightMm, after.HalfDepthMm)));

        var allowed = ReachTolerance * scale;

        return Math.Abs(before.CenterMm.X - after.CenterMm.X) <= allowed
            && Math.Abs(before.CenterMm.Y - after.CenterMm.Y) <= allowed
            && Math.Abs(before.CenterMm.Z - after.CenterMm.Z) <= allowed
            && Math.Abs(before.HalfWidthMm - after.HalfWidthMm) <= allowed
            && Math.Abs(before.HalfHeightMm - after.HalfHeightMm) <= allowed
            && Math.Abs(before.HalfDepthMm - after.HalfDepthMm) <= allowed;
    }

    /// <summary>
    /// The box, in the model's own coordinates, of everything drawn: the scene and whatever a
    /// watched run has drifted into. Measured once, when first asked for.
    /// </summary>
    private ((double X, double Y, double Z) Low, (double X, double Y, double Z) High) Reach()
    {
        if (_reach is null)
        {
            double lowX = double.MaxValue, lowY = double.MaxValue, lowZ = double.MaxValue;
            double highX = double.MinValue, highY = double.MinValue, highZ = double.MinValue;
            var seen = false;

            foreach (var (x, y, z) in Framing.Points(_scene))
            {
                seen = true;
                lowX = Math.Min(lowX, x); highX = Math.Max(highX, x);
                lowY = Math.Min(lowY, y); highY = Math.Max(highY, y);
                lowZ = Math.Min(lowZ, z); highZ = Math.Max(highZ, z);
            }

            _reach = seen ? ((lowX, lowY, lowZ), (highX, highY, highZ)) : ((0.0, 0.0, 0.0), (0.0, 0.0, 0.0));
        }

        var scene = _reach.Value;

        return _watched is { } box
            ? ((Math.Min(scene.Low.X, box.Low.X), Math.Min(scene.Low.Y, box.Low.Y), Math.Min(scene.Low.Z, box.Low.Z)),
               (Math.Max(scene.High.X, box.High.X), Math.Max(scene.High.Y, box.High.Y), Math.Max(scene.High.Z, box.High.Z)))
            : scene;
    }

    /// <summary>
    /// Half the depth a frame needs for everything drawn to lie between its near and far
    /// planes: the farthest any corner of the scene's box is from the frame's center along the
    /// line of sight.
    /// </summary>
    private double DepthToHold(Framing framing)
    {
        var depth = 0.0;

        foreach (var corner in Corners(Reach()))
        {
            depth = Math.Max(depth, Math.Abs(framing.DepthOf(corner)));
        }

        return depth;
    }

    /// <summary>An angle in degrees, brought into the half-open range from minus 180 to 180.</summary>
    internal static double Wrap(double degrees)
    {
        var wrapped = Math.IEEERemainder(degrees, 360.0);

        return wrapped == -180.0 ? 180.0 : wrapped;
    }

    private static IEnumerable<(double X, double Y, double Z)> Corners(
        ((double X, double Y, double Z) Low, (double X, double Y, double Z) High) box)
    {
        foreach (var x in (double[])[box.Low.X, box.High.X])
        {
            foreach (var y in (double[])[box.Low.Y, box.High.Y])
            {
                foreach (var z in (double[])[box.Low.Z, box.High.Z])
                {
                    yield return (x, y, z);
                }
            }
        }
    }
}
