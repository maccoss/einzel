namespace Einzel.Render;

/// <summary>A triangle mesh to rasterize, already colored.</summary>
/// <param name="VerticesMm">Positions as consecutive x, y, z triples, in millimeters.</param>
/// <param name="Normals">Normals, one triple per vertex; need not be unit length.</param>
/// <param name="Triangles">Vertex indices, three per triangle.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
/// <param name="Colors">
/// Per-vertex red, green and blue triples, zero to one, interpolated across each triangle; null
/// colors the whole mesh <paramref name="R"/>, <paramref name="G"/>, <paramref name="B"/>.
/// </param>
public sealed record RasterMesh(
    IReadOnlyList<double> VerticesMm,
    IReadOnlyList<double> Normals,
    IReadOnlyList<int> Triangles,
    double R,
    double G,
    double B,
    IReadOnlyList<double>? Colors = null)
{
    /// <summary>What is wrong with the mesh's per-vertex colors, or null where they fit its vertices.</summary>
    /// <returns>A sentence naming both counts, or null.</returns>
    /// <remarks>
    /// The same rule as <see cref="RasterLine.SegmentColorsProblem"/>, three numbers for each
    /// vertex, asked by <see cref="Rasterizer.Draw"/> of every mesh before anything is drawn: the
    /// colors were indexed by vertex unchecked, so a short list was an index out of range part
    /// way through a picture, reported as a defect in the engine.
    /// </remarks>
    public string? ColorsProblem() =>
        Colors is { } colors && colors.Count != VerticesMm.Count - (VerticesMm.Count % 3)
            ? $"{colors.Count} vertex color values for {VerticesMm.Count / 3} vertices; a mesh needs three for each"
            : null;
}

/// <summary>A polyline to rasterize, already colored.</summary>
/// <param name="PointsMm">Consecutive x, y, z triples, in millimeters.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
/// <param name="SegmentColors">
/// A color for each segment, three numbers each, in place of the line's one color; null for one
/// color throughout. Each segment is drawn exactly as a line of that segment alone would be.
/// </param>
public sealed record RasterLine(
    IReadOnlyList<double> PointsMm, double R, double G, double B, IReadOnlyList<double>? SegmentColors = null)
{
    /// <summary>What is wrong with the line's segment colors, or null where they fit its segments.</summary>
    /// <returns>A sentence naming both counts, or null.</returns>
    /// <remarks>
    /// The one statement of the rule - three numbers for each segment - asked once, by
    /// <see cref="Rasterizer.Draw"/> of every line it is handed. A check in a constructor is
    /// skipped by a <c>with</c> copy, which runs no initializer, and every line that is drawn
    /// passes through <c>Draw</c> however it was made.
    /// </remarks>
    public string? SegmentColorsProblem()
    {
        var segments = Math.Max(0, (PointsMm.Count / 3) - 1);

        return SegmentColors is { } colors && colors.Count != 3 * segments
            ? $"{colors.Count} segment color values for {segments} segments; a line needs three for each"
            : null;
    }
}

/// <summary>One layer, drawn whole before the next.</summary>
/// <param name="Meshes">Its surfaces.</param>
/// <param name="Lines">Its polylines.</param>
/// <param name="Alpha">How opaque it is, from zero to one.</param>
/// <param name="WritesDepth">Whether it hides what is drawn after it.</param>
/// <param name="DepthBias">
/// How much nearer than its geometry the layer is depth-tested, in clip-space depth units: a
/// wire mesh drawn exactly on a surface has the surface's depth, and without a bias whether a
/// line pixel survives the test is a coin toss on rounding. A biased layer must be opaque. Biased
/// layers are resolved together,
/// after every opaque layer and before every translucent one: each is tested against the opaque
/// depth up to its bias, the fragment of a sample nearest once each is brought forward by its own
/// layer's bias is drawn, and one that writes depth stores its true depth - so the order layers are
/// listed in does not change the picture, and of two marks in one place the more biased is seen.
/// </param>
/// <param name="Name">What the layer is, for a refusal to name; null where it has no name.</param>
/// <param name="Behind">
/// Whether the layer is drawn only where something already drawn is in front of it: the hidden
/// part of a line, shown through what hides it. It is judged against the layers listed before it,
/// so what may hide it is chosen by where it is listed. Opaque, with no bias, and writes no depth.
/// </param>
public sealed record RasterLayer(
    IReadOnlyList<RasterMesh> Meshes,
    IReadOnlyList<RasterLine> Lines,
    double Alpha,
    bool WritesDepth,
    double DepthBias = 0.0,
    string? Name = null,
    bool Behind = false)
{
    /// <summary>The width of the layer's lines, in output pixels; null for the picture's own.</summary>
    public double? LineWidthPx { get; init; }

    /// <summary>
    /// Which of the biased layers is seen where the marks of two are, neither hidden by an opaque layer: the one
    /// of the greater rank, however far behind the other it is. Within a rank it is the nearer, as <see cref="DepthBias"/> says.
    /// </summary>
    /// <remarks>For an edge under a line: on a slope the edge of one line is nearer than the line beside it, and would cover it.</remarks>
    public int Rank { get; init; }
}

/// <summary>A flat polyline drawn over the picture, in output pixels.</summary>
/// <param name="PointsPx">Consecutive x, y pairs, in pixels from the top left.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
/// <param name="WidthPx">
/// Its width, in output pixels; null draws it at the overlay's <see cref="RasterOverlay.LineWidthPx"/>.
/// </param>
public sealed record OverlayStroke(
    IReadOnlyList<double> PointsPx, double R, double G, double B, double? WidthPx = null);

/// <summary>A line of text drawn over the picture.</summary>
/// <param name="Text">What it says.</param>
/// <param name="CenterXPx">Its horizontal center, in pixels from the left.</param>
/// <param name="CenterYPx">The vertical center of a digit, in pixels from the top.</param>
/// <param name="HeightPx">The height of a digit, in pixels.</param>
/// <param name="R">Red, zero to one.</param>
/// <param name="G">Green, zero to one.</param>
/// <param name="B">Blue, zero to one.</param>
public sealed record OverlayText(
    string Text, double CenterXPx, double CenterYPx, double HeightPx, double R, double G, double B);

/// <summary>What is drawn over the finished picture, in its pixels, with no depth.</summary>
/// <param name="Strokes">Flat polylines.</param>
/// <param name="Texts">Lines of text, drawn in <see cref="StrokeFont"/>.</param>
/// <param name="LineWidthPx">The width of a stroke that does not carry its own, in output pixels.</param>
public sealed record RasterOverlay(
    IReadOnlyList<OverlayStroke> Strokes, IReadOnlyList<OverlayText> Texts, double LineWidthPx);

/// <summary>How a surface is lit: a brightness for a normal, and one for a line.</summary>
/// <param name="Surface">Brightness from zero to one, given a normal's x, y and z.</param>
/// <param name="Line">Brightness of every line.</param>
public sealed record RasterLighting(Func<double, double, double, double> Surface, double Line);

/// <summary>
/// Draws triangles and lines into pixels, with a depth buffer and no GPU.
/// </summary>
/// <remarks>
/// <para>
/// <b>It decides nothing.</b> Colors, layer order, which layers are translucent, how a
/// surface is lit and where the camera is are all handed in - the caller that composes them
/// is the same one the interactive window draws from, so a still and the window show one
/// picture rather than two that agree today. This does what a GPU does with those inputs:
/// transform, depth-test, shade, blend.
/// </para>
/// <para>
/// <b>Managed, and on purpose.</b> RND-1 puts rendering in the engine and invariant 1 wants
/// it headless on a CI runner with no display, so an offscreen GL context would bring a
/// native dependency that one of the two platforms does not have by default. A software
/// rasterizer of a few hundred lines has no such cost and no license question (LIC-1).
/// </para>
/// <para>
/// <b>Orthographic only</b>, because the camera is: depth and every attribute then
/// interpolate linearly across a triangle in screen space, which is what makes plain
/// barycentric weights correct rather than an approximation needing a perspective divide.
/// </para>
/// <para>
/// <b>Supersampled</b>, then averaged, so edges and lines are antialiased without any
/// coverage arithmetic - the plainest correct method, and cheap at a still's size.
/// </para>
/// </remarks>
public static class Rasterizer
{
    /// <summary>The pass a layer is drawn in: one rule, which the still and the window both draw by.</summary>
    /// <param name="alpha">How opaque the layer is.</param>
    /// <param name="depthBias">Its depth bias.</param>
    /// <returns>Biased where it has a bias, otherwise opaque or translucent by its alpha.</returns>
    /// <remarks>
    /// The rasterizer draws every opaque layer, then the biased ones, then the translucent ones,
    /// whatever order they are listed in. A window drawing layers in list order agrees with it only
    /// where the list is already in this order, so the command layer emits it so
    /// (<see cref="DrawOrder{T}"/>), and a still and the window cannot disagree about what veils what.
    /// </remarks>
    public static RasterPass PassOf(double alpha, double depthBias) =>
        depthBias > 0.0 ? RasterPass.Biased
            : alpha >= 1.0 ? RasterPass.Opaque
            : RasterPass.Translucent;

    /// <summary>Layers in the order the rasterizer draws them: by pass, list order kept within one.</summary>
    /// <typeparam name="T">The layer type.</typeparam>
    /// <param name="layers">The layers.</param>
    /// <param name="alpha">A layer's opacity.</param>
    /// <param name="depthBias">A layer's depth bias.</param>
    /// <returns>Them, opaque first, then biased, then translucent.</returns>
    public static IReadOnlyList<T> DrawOrder<T>(IEnumerable<T> layers, Func<T, double> alpha, Func<T, double> depthBias)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(alpha);
        ArgumentNullException.ThrowIfNull(depthBias);

        return [.. layers.OrderBy(l => PassOf(alpha(l), depthBias(l)))];
    }

    /// <summary>Draws layers, in order, into an RGB image.</summary>
    /// <param name="layers">What to draw, in the order to draw it.</param>
    /// <param name="matrix">Column-major 4x4 from millimeters to clip space.</param>
    /// <param name="lighting">How surfaces and lines are lit.</param>
    /// <param name="ground">The background, as red, green and blue from zero to one.</param>
    /// <param name="width">Output width in pixels.</param>
    /// <param name="height">Output height in pixels.</param>
    /// <param name="supersample">Samples per output pixel along each axis.</param>
    /// <param name="lineWidth">Line width in output pixels.</param>
    /// <param name="overlay">What to draw over the finished scene, in its pixels, or null.</param>
    /// <param name="samplesPerBand">
    /// The most samples held in memory at once. The picture is drawn in horizontal bands of
    /// at most this many samples, one band after another into one reused buffer.
    /// </param>
    /// <returns>Rows top to bottom, three bytes a pixel.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is not positive.</exception>
    /// <exception cref="ArgumentException">The matrix is not 4x4.</exception>
    /// <remarks>
    /// <para>
    /// <b>In bands, because a whole supersampled canvas does not fit.</b> Each sample holds
    /// three doubles of color and one of depth, 32 bytes, so a still at the largest size
    /// <c>einzel render still</c> accepts - 8192 pixels a side, two samples a pixel each way -
    /// would need 8.6 GB at once, and ran out of memory as an internal error. A band of
    /// <see cref="DefaultSamplesPerBand"/> samples is about 134 MB whatever the picture's size.
    /// </para>
    /// <para>
    /// <b>The same bytes as one pass over the whole picture.</b> A sample's color depends only
    /// on what is drawn over that sample and in what order, and every band draws every layer
    /// in order. Sample positions stay in the whole picture's coordinates, so each band does
    /// exactly the arithmetic a single pass would; only the row it stores into moves.
    /// </para>
    /// </remarks>
    public static byte[] Draw(
        IReadOnlyList<RasterLayer> layers,
        IReadOnlyList<double> matrix,
        RasterLighting lighting,
        (double R, double G, double B) ground,
        int width,
        int height,
        int supersample = 2,
        double lineWidth = 1.5,
        RasterOverlay? overlay = null,
        int samplesPerBand = DefaultSamplesPerBand)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(lighting);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(supersample);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samplesPerBand);

        if (matrix.Count != 16)
        {
            throw new ArgumentException("a projection is a 4x4 matrix", nameof(matrix));
        }

        // Before anything is drawn, and naming the layer, rather than an index out of range part
        // way through a picture. Here because every line drawn comes through here, whichever
        // constructor or `with` made it.
        for (var l = 0; l < layers.Count; l++)
        {
            for (var i = 0; i < layers[l].Meshes.Count; i++)
            {
                if (layers[l].Meshes[i].ColorsProblem() is { } problem)
                {
                    throw new ArgumentException(
                        $"layer {LayerLabel(layers[l], l)}, mesh {i}: {problem}",
                        nameof(layers));
                }
            }

            // A biased layer is a mark on an opaque surface - a wire mesh on the surface it
            // outlines - and is resolved as one fragment a sample. A translucent one would fully
            // hide another biased layer behind it, which is not what translucent means; refused by
            // name rather than drawn wrong.

            // A bias is a non-negative distance and an opacity a fraction: a NaN or a negative bias
            // drew nothing or everything with no word, and an opacity past one blended outside the
            // colors the layer has.
            if (!double.IsFinite(layers[l].DepthBias) || layers[l].DepthBias < 0.0)
            {
                throw new ArgumentException(
                    $"layer {LayerLabel(layers[l], l)}: a depth bias is a finite, non-negative depth, and this one is {layers[l].DepthBias.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                    nameof(layers));
            }

            if (!(layers[l].Alpha >= 0.0 && layers[l].Alpha <= 1.0))
            {
                throw new ArgumentException(
                    $"layer {LayerLabel(layers[l], l)}: an opacity is from 0 to 1, and this one is {layers[l].Alpha.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                    nameof(layers));
            }

            if (layers[l].DepthBias > 0.0 && !(layers[l].Alpha >= 1.0))
            {
                throw new ArgumentException(
                    $"layer {LayerLabel(layers[l], l)}: a depth-biased layer must be opaque, and this one has an opacity of {layers[l].Alpha.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                    nameof(layers));
            }

            if (layers[l].Behind && (layers[l].WritesDepth || layers[l].DepthBias > 0.0 || layers[l].Alpha < 1.0))
            {
                throw new ArgumentException(
                    $"layer {LayerLabel(layers[l], l)}: a layer drawn behind others is opaque, has no depth bias and writes no depth",
                    nameof(layers));
            }

            for (var i = 0; i < layers[l].Lines.Count; i++)
            {
                if (layers[l].Lines[i].SegmentColorsProblem() is { } problem)
                {
                    throw new ArgumentException(
                        $"layer {LayerLabel(layers[l], l)}, line {i}: {problem}",
                        nameof(layers));
                }
            }
        }

        // Whole output rows to a band, and at least one however small the budget.
        var samplesPerRow = (long)width * supersample * supersample;
        var rowsPerBand = (int)Math.Clamp(samplesPerBand / samplesPerRow, 1L, height);

        var rgb = new byte[3 * width * height];
        var biased = layers.Where(l => PassOf(l.Alpha, l.DepthBias) == RasterPass.Biased).ToList();
        var opaque = layers.Where(l => PassOf(l.Alpha, l.DepthBias) == RasterPass.Opaque).ToList();
        var translucent = layers.Where(l => PassOf(l.Alpha, l.DepthBias) == RasterPass.Translucent).ToList();

        var canvas = new Canvas(
            width * supersample, rowsPerBand * supersample, matrix, height * supersample, biased.Count > 0);

        void Draw(Canvas on, RasterLayer layer)
        {
            foreach (var line in layer.Lines)
            {
                on.Behind = layer.Behind;
                on.Rank = layer.Rank;
                on.Polyline(line, layer.Alpha, layer.WritesDepth, lighting.Line, (layer.LineWidthPx ?? lineWidth) * supersample, layer.DepthBias);
            }

            foreach (var mesh in layer.Meshes)
            {
                on.Behind = layer.Behind;
                on.Rank = layer.Rank;
                on.Mesh(mesh, layer.Alpha, layer.WritesDepth, lighting.Surface, layer.DepthBias);
            }
        }
        var annotations = Annotations(overlay, supersample);

        for (var top = 0; top < height; top += rowsPerBand)
        {
            var rows = Math.Min(rowsPerBand, height - top);
            canvas.Begin(top * supersample, rows * supersample, ground);

            // In three passes, whatever order the layers were listed in: every opaque layer; then
            // the biased layers resolved together against the opaque depth, the nearest passing
            // fragment of each sample composited; then the translucent layers, which veil a biased
            // mark as they veil the surface it lies on. Within a pass the list order is kept, so
            // two translucent layers still blend in the order given.
            foreach (var layer in opaque)
            {
                Draw(canvas, layer);
            }

            if (biased.Count > 0)
            {
                canvas.BeginBiased();

                foreach (var layer in biased)
                {
                    Draw(canvas, layer);
                }

                canvas.ResolveBiased();
            }

            foreach (var layer in translucent)
            {
                Draw(canvas, layer);
            }

            // Over everything and tested against nothing: an annotation is not in the scene,
            // so no electrode may hide it. Drawn on the supersampled canvas so it is
            // antialiased like the rest of the picture.
            foreach (var (points, r, g, b, strokeWidth) in annotations)
            {
                canvas.Flat(points, r, g, b, strokeWidth);
            }

            canvas.Downsample(supersample, rgb, top);
        }

        return rgb;
    }

    // What a refusal calls a layer: its name, or its place in the list. Built only when a refusal
    // is raised, so a picture that is drawn spends nothing on it.
    private static string LayerLabel(RasterLayer layer, int index) =>
        layer.Name is { } named ? $"'{named}'" : index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>An overlay's strokes and glyphs in canvas pixels, each with its color and width.</summary>
    private static List<(double[] Points, double R, double G, double B, double Width)> Annotations(
        RasterOverlay? overlay, int supersample)
    {
        var laid = new List<(double[], double, double, double, double)>();

        if (overlay is null)
        {
            return laid;
        }

        foreach (var stroke in overlay.Strokes)
        {
            var strokeWidth = (stroke.WidthPx ?? overlay.LineWidthPx) * supersample;
            laid.Add(([.. stroke.PointsPx.Select(v => v * supersample)], stroke.R, stroke.G, stroke.B, strokeWidth));
        }

        foreach (var text in overlay.Texts)
        {
            var textWidth = StrokeFont.StrokeWidth(text.HeightPx, overlay.LineWidthPx) * supersample;

            foreach (var glyph in StrokeFont.Layout(
                text.Text, text.CenterXPx * supersample, text.CenterYPx * supersample, text.HeightPx * supersample))
            {
                laid.Add((glyph, text.R, text.G, text.B, textWidth));
            }
        }

        return laid;
    }

    /// <summary>The samples a band holds at most unless told otherwise: about 134 MB of them.</summary>
    public const int DefaultSamplesPerBand = 1 << 22;

    /// <summary>How tall <see cref="Hatch"/>'s band is on a picture of this height.</summary>
    /// <param name="height">The picture's height, in pixels.</param>
    /// <returns>The band's height, in pixels.</returns>
    /// <remarks>
    /// Public so that anything placed near the bottom edge - a scale indicator - can stay clear
    /// of the band rather than being struck through by it.
    /// </remarks>
    public static int HatchHeight(int height) => Math.Max(6, height / 40);

    /// <summary>
    /// Crosses the bottom of an image with a hatched band, marking the figure as carrying a
    /// validity violation.
    /// </summary>
    /// <param name="rgb">The image, rows top to bottom, three bytes a pixel; changed in place.</param>
    /// <param name="width">Its width in pixels.</param>
    /// <param name="height">Its height in pixels.</param>
    /// <remarks>
    /// <b>RND-11 and GRD-5, in pixels.</b> A figure is the artifact most likely to be shown with
    /// none of the uncertainty apparatus attached, so a tainted one must look tainted without
    /// its metadata - the vector section draws the same band. It is kept to the bottom edge so
    /// it marks the figure without covering the instrument.
    /// </remarks>
    public static void Hatch(byte[] rgb, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(rgb);

        var band = HatchHeight(height);
        var stripe = Math.Max(3, band / 2);

        for (var y = height - band; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var on = ((x + y) / stripe) % 2 == 0;
                var i = 3 * ((y * width) + x);

                (rgb[i], rgb[i + 1], rgb[i + 2]) = on ? ((byte)165, (byte)19, (byte)28) : ((byte)255, (byte)255, (byte)255);
            }
        }
    }

    /// <summary>
    /// One band of the supersampled picture: the sample rows from <c>_top</c> for
    /// <c>_rows</c> rows, addressed in the whole picture's coordinates.
    /// </summary>
    private sealed class Canvas
    {
        private readonly int _width;
        private readonly int _height;
        private readonly double[] _color;
        private readonly double[] _depth;

        // The nearest biased fragment of each sample that passes against the opaque depth: its
        // true depth (infinity for none), its bias, its color and whether its layer writes depth - a
        // biased layer is opaque, so there is no opacity to keep. Held
        // only when a picture has a biased layer at all.
        private readonly double[]? _biased;
        private readonly double[]? _biasedBy;
        private readonly int[]? _biasedRank;
        private readonly double[]? _biasedColor;
        private readonly bool[]? _biasedWrites;
        private readonly IReadOnlyList<double> _m;

        private int _top;
        private int _rows;

        /// <summary>A buffer for bands of up to <paramref name="capacity"/> sample rows.</summary>
        /// <param name="width">Samples across the whole picture.</param>
        /// <param name="capacity">The most sample rows one band holds.</param>
        /// <param name="matrix">Millimeters to clip space.</param>
        /// <param name="height">Sample rows in the whole picture, which the projection spans.</param>
        /// <param name="biased">Whether any layer is depth-biased, so the biased owners are tracked.</param>
        public Canvas(int width, int capacity, IReadOnlyList<double> matrix, int height, bool biased = false)
        {
            _width = width;
            _height = height;
            _m = matrix;
            _color = new double[3 * width * capacity];
            _depth = new double[width * capacity];
            _biased = biased ? new double[width * capacity] : null;
            _biasedBy = biased ? new double[width * capacity] : null;
            _biasedRank = biased ? new int[width * capacity] : null;
            _biasedColor = biased ? new double[3 * width * capacity] : null;
            _biasedWrites = biased ? new bool[width * capacity] : null;
        }

        /// <summary>Clears the biased fragments before the biased layers are drawn.</summary>
        public void BeginBiased()
        {
            if (_biased is not null)
            {
                Array.Fill(_biased, double.PositiveInfinity, 0, _width * _rows);
            }
        }

        /// <summary>
        /// Composites each sample's nearest biased fragment over the opaque picture, and writes its
        /// depth where its layer writes depth and it is nearer than what is stored.
        /// </summary>
        public void ResolveBiased()
        {
            if (_biased is null)
            {
                return;
            }

            for (var i = 0; i < _width * _rows; i++)
            {
                var depth = _biased[i];

                if (double.IsPositiveInfinity(depth))
                {
                    continue;
                }

                Put(i, _biasedColor![3 * i], _biasedColor[(3 * i) + 1], _biasedColor[(3 * i) + 2], 1.0);

                if (_biasedWrites![i] && depth < _depth[i])
                {
                    _depth[i] = depth;
                }
            }
        }

        /// <summary>Clears the buffer for the band starting at a sample row.</summary>
        public void Begin(int top, int rows, (double R, double G, double B) ground)
        {
            _top = top;
            _rows = rows;

            var count = _width * rows;

            Array.Fill(_depth, double.PositiveInfinity, 0, count);

            for (var i = 0; i < count; i++)
            {
                _color[3 * i] = ground.R;
                _color[(3 * i) + 1] = ground.G;
                _color[(3 * i) + 2] = ground.B;
            }
        }

        /// <summary>Millimeters to pixel column, pixel row and depth.</summary>
        /// <remarks>
        /// Row zero is the top, as an image is stored, where clip space has +y up - the flip
        /// every framebuffer read-back needs. Smaller depth is nearer, which is the window's
        /// depth test.
        /// </remarks>
        private (double X, double Y, double Z) Project(double x, double y, double z)
        {
            var cx = (_m[0] * x) + (_m[4] * y) + (_m[8] * z) + _m[12];
            var cy = (_m[1] * x) + (_m[5] * y) + (_m[9] * z) + _m[13];
            var cz = (_m[2] * x) + (_m[6] * y) + (_m[10] * z) + _m[14];

            return ((cx + 1.0) * 0.5 * _width, (1.0 - cy) * 0.5 * _height, cz);
        }

        /// <summary>Whether what is drawn next is drawn only behind what is there.</summary>
        public bool Behind { get; set; }

        /// <summary>The rank of the layer being drawn, among the biased ones.</summary>
        public int Rank { get; set; }

        /// <summary>Whether a fragment of a layer is drawn, or kept as its sample's biased fragment.</summary>
        /// <remarks>
        /// <para>
        /// <b>A biased layer is resolved apart, so the picture does not depend on the order of the
        /// layers.</b> A bias lets a layer through a surface it lies on or just behind - a wire mesh
        /// on the surface it outlines - so it is tested against the opaque depth up to the bias
        /// nearer than it is, and of every biased fragment at a sample that passes, the nearest, each
        /// brought forward by its own bias, is kept. Those are composited once, after every opaque layer and before every translucent
        /// one (<see cref="Draw"/>). Per-sample bookkeeping inside one pass had kept growing
        /// exceptions - a translucent layer reset the owner; a bias only reached a surface drawn
        /// before it - and each was another way for two orders to give two pictures.
        /// </para>
        /// <para>
        /// <b>By its own bias, because marks on one surface coincide.</b> An ion's line along a line of
        /// the wire mesh has the mesh's depth, and compared by that alone which was seen was a matter of
        /// rounding, sample by sample: a line meant to be over the mesh came out dotted. Fragments of
        /// one bias at exactly one depth keep the first drawn, which is the one order dependence left.
        /// </para>
        /// </remarks>
        private bool Passes(int index, double depth, double bias) =>
            Behind ? depth > _depth[index]
            : bias > 0.0
                ? depth - bias < _depth[index]
                    && (double.IsPositiveInfinity(_biased![index]) || Rank > _biasedRank![index]
                        || (Rank == _biasedRank[index] && depth - _biased[index] < bias - _biasedBy![index]))
                : depth < _depth[index];

        // A fragment that passed: kept as the sample's biased fragment, or drawn and its depth
        // written, as the nearer of its own and what was stored.
        private void Emit(int index, double depth, double bias, double r, double g, double b, double alpha, bool writesDepth)
        {
            if (bias > 0.0)
            {
                _biased![index] = depth;
                _biasedBy![index] = bias;
                _biasedRank![index] = Rank;
                _biasedColor![3 * index] = r;
                _biasedColor[(3 * index) + 1] = g;
                _biasedColor[(3 * index) + 2] = b;
                _biasedWrites![index] = writesDepth;
                return;
            }

            Put(index, r, g, b, alpha);

            if (writesDepth && depth < _depth[index])
            {
                _depth[index] = depth;
            }
        }

        public void Mesh(
            RasterMesh mesh,
            double alpha,
            bool writesDepth,
            Func<double, double, double, double> brightness,
            double bias = 0.0)
        {
            var v = mesh.VerticesMm;
            var n = mesh.Normals;
            var colors = mesh.Colors;
            var count = v.Count / 3;
            var screen = new (double X, double Y, double Z)[count];

            for (var i = 0; i < count; i++)
            {
                screen[i] = Project(v[3 * i], v[(3 * i) + 1], v[(3 * i) + 2]);
            }

            for (var t = 0; t + 2 < mesh.Triangles.Count; t += 3)
            {
                int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
                var (p0, p1, p2) = (screen[a], screen[b], screen[c]);

                var area = Edge(p0.X, p0.Y, p1.X, p1.Y, p2.X, p2.Y);

                // Zero area covers no pixel center; drawn edge-on it is a line and the
                // neighboring faces carry it.
                if (area == 0.0 || !double.IsFinite(area))
                {
                    continue;
                }

                var minX = Math.Max(0, (int)Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
                var maxX = Math.Min(_width - 1, (int)Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
                var minY = Math.Max(_top, (int)Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
                var maxY = Math.Min(_top + _rows - 1, (int)Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));

                for (var py = minY; py <= maxY; py++)
                {
                    var sy = py + 0.5;

                    for (var px = minX; px <= maxX; px++)
                    {
                        var sx = px + 0.5;

                        var w0 = Edge(p1.X, p1.Y, p2.X, p2.Y, sx, sy) / area;
                        var w1 = Edge(p2.X, p2.Y, p0.X, p0.Y, sx, sy) / area;
                        var w2 = 1.0 - w0 - w1;

                        if (w0 < 0.0 || w1 < 0.0 || w2 < 0.0)
                        {
                            continue;
                        }

                        // The bias moves the test, not the surface: what is stored is the true
                        // depth, so a biased layer that writes depth hides what is behind its
                        // geometry and not what lies between its geometry and the bias.
                        var depth = (w0 * p0.Z) + (w1 * p1.Z) + (w2 * p2.Z);
                        var index = ((py - _top) * _width) + px;

                        if (!Passes(index, depth, bias))
                        {
                            continue;
                        }

                        // Interpolated and then lit, per pixel, as the window's fragment
                        // shader does - not lit per vertex and interpolated.
                        var nx = (w0 * n[3 * a]) + (w1 * n[3 * b]) + (w2 * n[3 * c]);
                        var ny = (w0 * n[(3 * a) + 1]) + (w1 * n[(3 * b) + 1]) + (w2 * n[(3 * c) + 1]);
                        var nz = (w0 * n[(3 * a) + 2]) + (w1 * n[(3 * b) + 2]) + (w2 * n[(3 * c) + 2]);

                        var shade = brightness(nx, ny, nz);

                        if (colors is null)
                        {
                            Emit(index, depth, bias, mesh.R * shade, mesh.G * shade, mesh.B * shade, alpha, writesDepth);
                        }
                        else
                        {
                            var cr = (w0 * colors[3 * a]) + (w1 * colors[3 * b]) + (w2 * colors[3 * c]);
                            var cg = (w0 * colors[(3 * a) + 1]) + (w1 * colors[(3 * b) + 1]) + (w2 * colors[(3 * c) + 1]);
                            var cb = (w0 * colors[(3 * a) + 2]) + (w1 * colors[(3 * b) + 2]) + (w2 * colors[(3 * c) + 2]);

                            Emit(index, depth, bias, cr * shade, cg * shade, cb * shade, alpha, writesDepth);
                        }
                    }
                }
            }
        }

        public void Polyline(
            RasterLine line, double alpha, bool writesDepth, double shade, double width, double bias = 0.0)
        {
            var p = line.PointsMm;
            var half = 0.5 * width;

            for (var i = 0; i + 5 < p.Count; i += 3)
            {
                var a = Project(p[i], p[i + 1], p[i + 2]);
                var b = Project(p[i + 3], p[i + 4], p[i + 5]);

                var minX = Math.Max(0, (int)Math.Floor(Math.Min(a.X, b.X) - half));
                var maxX = Math.Min(_width - 1, (int)Math.Ceiling(Math.Max(a.X, b.X) + half));
                var minY = Math.Max(_top, (int)Math.Floor(Math.Min(a.Y, b.Y) - half));
                var maxY = Math.Min(_top + _rows - 1, (int)Math.Ceiling(Math.Max(a.Y, b.Y) + half));

                var dx = b.X - a.X;
                var dy = b.Y - a.Y;
                var length2 = (dx * dx) + (dy * dy);

                for (var py = minY; py <= maxY; py++)
                {
                    for (var px = minX; px <= maxX; px++)
                    {
                        var sx = px + 0.5;
                        var sy = py + 0.5;

                        // Clamped to the segment, so a line ends where it ends rather than
                        // continuing along its own direction.
                        var t = length2 > 0.0
                            ? Math.Clamp((((sx - a.X) * dx) + ((sy - a.Y) * dy)) / length2, 0.0, 1.0)
                            : 0.0;

                        var ex = sx - (a.X + (t * dx));
                        var ey = sy - (a.Y + (t * dy));

                        if ((ex * ex) + (ey * ey) > half * half)
                        {
                            continue;
                        }

                        // Tested biased, stored true, as a mesh is.
                        var depth = a.Z + (t * (b.Z - a.Z));
                        var index = ((py - _top) * _width) + px;

                        if (!Passes(index, depth, bias))
                        {
                            continue;
                        }

                        var (lr, lg, lb) = line.SegmentColors is { } colors
                            ? (colors[i], colors[i + 1], colors[i + 2])
                            : (line.R, line.G, line.B);

                        Emit(index, depth, bias, lr * shade, lg * shade, lb * shade, alpha, writesDepth);
                    }
                }
            }
        }

        /// <summary>
        /// A polyline already in the whole canvas's pixels, drawn over everything with no depth,
        /// into whichever of its rows this band holds.
        /// </summary>
        public void Flat(double[] xy, double r, double g, double b, double width)
        {
            var half = 0.5 * width;

            for (var i = 0; i + 3 < xy.Length; i += 2)
            {
                double ax = xy[i], ay = xy[i + 1], bx = xy[i + 2], by = xy[i + 3];

                var minX = Math.Max(0, (int)Math.Floor(Math.Min(ax, bx) - half));
                var maxX = Math.Min(_width - 1, (int)Math.Ceiling(Math.Max(ax, bx) + half));
                var minY = Math.Max(_top, (int)Math.Floor(Math.Min(ay, by) - half));
                var maxY = Math.Min(_top + _rows - 1, (int)Math.Ceiling(Math.Max(ay, by) + half));

                var dx = bx - ax;
                var dy = by - ay;
                var length2 = (dx * dx) + (dy * dy);

                for (var py = minY; py <= maxY; py++)
                {
                    for (var px = minX; px <= maxX; px++)
                    {
                        var sx = px + 0.5;
                        var sy = py + 0.5;

                        var t = length2 > 0.0
                            ? Math.Clamp((((sx - ax) * dx) + ((sy - ay) * dy)) / length2, 0.0, 1.0)
                            : 0.0;

                        var ex = sx - (ax + (t * dx));
                        var ey = sy - (ay + (t * dy));

                        if ((ex * ex) + (ey * ey) <= half * half)
                        {
                            Put(((py - _top) * _width) + px, r, g, b, 1.0);
                        }
                    }
                }
            }
        }

        /// <summary>Averages this band's samples into its rows of the output.</summary>
        public void Downsample(int factor, byte[] rgb, int outputTop)
        {
            var width = _width / factor;
            var height = _rows / factor;
            var samples = factor * factor;

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    double r = 0, g = 0, b = 0;

                    for (var j = 0; j < factor; j++)
                    {
                        for (var i = 0; i < factor; i++)
                        {
                            var s = 3 * ((((y * factor) + j) * _width) + (x * factor) + i);
                            r += _color[s];
                            g += _color[s + 1];
                            b += _color[s + 2];
                        }
                    }

                    var o = 3 * (((outputTop + y) * width) + x);
                    rgb[o] = Byte(r / samples);
                    rgb[o + 1] = Byte(g / samples);
                    rgb[o + 2] = Byte(b / samples);
                }
            }
        }

        private void Put(int index, double r, double g, double b, double alpha)
        {
            var i = 3 * index;

            if (alpha >= 1.0)
            {
                _color[i] = r;
                _color[i + 1] = g;
                _color[i + 2] = b;
                return;
            }

            _color[i] = (r * alpha) + (_color[i] * (1.0 - alpha));
            _color[i + 1] = (g * alpha) + (_color[i + 1] * (1.0 - alpha));
            _color[i + 2] = (b * alpha) + (_color[i + 2] * (1.0 - alpha));
        }

        private static byte Byte(double value) =>
            (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);

        private static double Edge(double ax, double ay, double bx, double by, double px, double py) =>
            ((bx - ax) * (py - ay)) - ((by - ay) * (px - ax));
    }
}

/// <summary>The pass a raster layer is drawn in, in the order the passes run.</summary>
public enum RasterPass
{
    /// <summary>Opaque, unbiased: drawn first, into depth.</summary>
    Opaque,

    /// <summary>Depth-biased: resolved together against the opaque depth.</summary>
    Biased,

    /// <summary>Translucent: drawn last, over both.</summary>
    Translucent,
}
