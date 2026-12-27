using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>An electrode as the document declares it, for finding one to change.</summary>
/// <param name="Name">Its name; a repeated one's is the name its copies are numbered from.</param>
/// <param name="Element">Which field element declares it, counted from zero.</param>
/// <param name="Shape">Its shape, as the document spells it.</param>
/// <param name="Copies">How many electrodes the declaration stands for: more than one where it repeats.</param>
/// <param name="Axes">The axes it can be moved along: some of <c>x</c>, <c>y</c> and <c>z</c>.</param>
/// <param name="LowMm">Its lowest corner in millimeters, over all its copies; null where the model does not validate.</param>
/// <param name="HighMm">Its highest corner in millimeters.</param>
public sealed record DeclaredElectrode(
    string Name, int Element, string Shape, int Copies, string Axes,
    IReadOnlyList<double>? LowMm, IReadOnlyList<double>? HighMm)
{
    /// <summary>
    /// Whether it is declared as a repeated set, whose copies are named <c>name-0</c>, <c>name-1</c>. A
    /// set may have one copy, and how many it has is not known in a model that does not validate.
    /// </summary>
    public bool Repeated { get; init; }

    /// <summary>
    /// Whether its cross-section is turned about the x axis into rings, so that y is the distance out
    /// from that axis and not a direction.
    /// </summary>
    public bool Radial { get; init; }

    /// <summary>The plane in x its field is mirrored about, in millimeters; null where it is not.</summary>
    public double? MirrorXMm { get; init; }

    /// <summary>The faces it can be made larger or smaller at, of <see cref="ElectrodeCommand.Faces"/>.</summary>
    public IReadOnlyList<string> Faces { get; init; } = [];

    /// <summary>
    /// The constant potential it holds, in volts; null where its copies hold different ones, where it is a printed
    /// board, or where the model does not validate.
    /// </summary>
    public double? Volts { get; init; }

    /// <summary>What it has from each generator of its field, in the order they are declared; empty where there is none.</summary>
    public IReadOnlyList<DeclaredSupply> Supplies { get; init; } = [];

    /// <summary>Each copy's own corners in millimeters; empty where the model does not validate.</summary>
    internal IReadOnlyList<(string Name, double[] Low, double[] High)> Parts { get; init; } = [];

    /// <summary>The corners of the box its field is solved in, past which none of it is drawn; null where the model does not validate.</summary>
    internal (double[] Low, double[] High)? Solved { get; init; }
}

/// <summary>What <c>einzel electrode list</c> reports.</summary>
/// <param name="ModelPath">The model read.</param>
/// <param name="Electrodes">Every declaration, in the order written.</param>
public sealed record ElectrodeListOutcome(string ModelPath, IReadOnlyList<DeclaredElectrode> Electrodes);

/// <summary>An electrode to add.</summary>
/// <param name="Shape">
/// <c>rectangle</c> or <c>disk</c> in a cross-section, <c>box</c>, <c>sphere</c> or <c>cylinder</c> in a
/// volume.
/// </param>
/// <param name="AtMm">Its middle in millimeters: x and y, and z in a volume.</param>
public sealed record NewElectrode(string Shape, IReadOnlyList<double> AtMm)
{
    /// <summary>Its name, or null for one made from its shape.</summary>
    public string? Name { get; init; }

    /// <summary>Which field element to add it to; null where the model has one that takes electrodes.</summary>
    public int? Element { get; init; }

    /// <summary>A rectangle's or a box's size along each axis, in millimeters.</summary>
    public IReadOnlyList<double>? SizeMm { get; init; }

    /// <summary>A disk's, a sphere's or a cylinder's radius, in millimeters.</summary>
    public double? RadiusMm { get; init; }

    /// <summary>A cylinder's length, in millimeters.</summary>
    public double? LengthMm { get; init; }

    /// <summary>The axis a cylinder runs along: <c>x</c>, <c>y</c> or <c>z</c>.</summary>
    public string? Axis { get; init; }

    /// <summary>What it holds, in volts.</summary>
    public double Volts { get; init; }
}

/// <summary>What changing a model's electrodes did, or why it was not done.</summary>
/// <param name="ModelPath">The model.</param>
/// <param name="Action"><c>add</c>, <c>copy</c>, <c>move</c>, <c>resize</c>, <c>set</c> or <c>remove</c>.</param>
/// <param name="Name">The electrode's name.</param>
/// <param name="Element">The field element that declares it.</param>
/// <param name="Copies">How many electrodes the change was to: more than one where the declaration repeats.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed in the document, a line each.</param>
/// <param name="Notes">What a reader should know that is not a refusal.</param>
/// <param name="Errors">Why it was not applied, or what was wrong with the model before it.</param>
public sealed record ElectrodeEditOutcome(
    string ModelPath, string Action, string Name, int Element, int Copies, bool Applied,
    IReadOnlyList<string> Changed, IReadOnlyList<string> Notes, IReadOnlyList<EinzelError> Errors)
{
    /// <summary>Whether the declaration is a repeated set, whose copies are named <c>name-0</c>, <c>name-1</c>.</summary>
    public bool Repeated { get; init; }
}

/// <summary>
/// Adds, copies, moves, resizes and removes the electrodes a model declares, and sets what they hold:
/// <c>einzel electrode</c>, and what the window does when one is dragged.
/// </summary>
/// <remarks>
/// <para>
/// <b>A move never replaces a formula with a number.</b> Nearly every placement in a model worth
/// reusing is an expression over its settings, and overwriting one would break the drawing's
/// connection to them without saying so. Where one free setting places the electrode along an axis and
/// nothing else in the document uses it, that setting is changed. Otherwise the electrode is given a
/// shift of its own, a setting added to each expression that places it - and the next move finds that
/// setting by the same rule, so there is never a second. A placement written as a number is changed
/// as a number.
/// </para>
/// <para>
/// <b>An added electrode is made of settings</b>, its place, size and potential each a named
/// parameter, because the settings list is where a person changes a number, and a parameter is what a
/// scan can vary.
/// </para>
/// <para>
/// <b>A change that would leave a valid model invalid is not applied</b>, and the outcome says why:
/// metal at two potentials in one place is refused by the validator, and a picture of such a model
/// cannot be drawn to show what went wrong. A model that was invalid already can still be edited.
/// </para>
/// </remarks>
public static partial class ElectrodeCommand
{
    private const string Volume = "solve3d";
    private const string Section = "solve";

    private static readonly string[] AxisNames = ["x", "y", "z"];

    /// <summary>The shapes that can be added to a field element.</summary>
    /// <param name="volume">Whether the element is a volume rather than a cross-section.</param>
    /// <returns>Their names, as the document spells them.</returns>
    public static IReadOnlyList<string> Shapes(bool volume) =>
        volume ? ["box", "cylinder", "sphere"] : ["rectangle", "disk"];

    /// <summary>Every electrode a model declares.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>The declarations, in the order written.</returns>
    public static ElectrodeListOutcome List(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var absolute = Path.GetFullPath(modelPath);

        return new ElectrodeListOutcome(absolute, Declared(absolute, File.ReadAllText(absolute)));
    }

    /// <summary>The declaration behind an electrode of a drawn scene.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">The electrode's name, one copy's or the declaration's own.</param>
    /// <param name="element">The field element.</param>
    /// <returns>The declaration, or null where there is none.</returns>
    public static DeclaredElectrode? Find(string modelPath, string name, int element)
    {
        var there = List(modelPath).Electrodes.Where(e => e.Element == element).ToList();

        // An electrode's own name before a copy's: 'ring-1' may be both.
        return there.FirstOrDefault(e => e.Name == name) ?? there.FirstOrDefault(e => Names(e.Name, e.Repeated, name));
    }

    /// <summary>Moves an electrode.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name moves the whole repeated set.</param>
    /// <param name="byMm">How far along x, y and z, in millimeters.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such electrode, or it cannot move that way.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Move(
        string modelPath, string name, IReadOnlyList<double> byMm, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(byMm);

        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        Require(byMm.Count is 2 or 3 && byMm.All(double.IsFinite), FlagPath.Of("by-mm"), "a move is a finite distance along each axis", "give x,y or x,y,z in millimeters");
        Require(byMm.Any(d => d != 0.0), FlagPath.Of("by-mm"), "the move is nothing along every axis", "give a distance other than zero");

        edit.Move(target, byMm);

        return edit.Finish("move", target);
    }

    /// <summary>Adds an electrode.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="electrode">What to add.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The request is incomplete, or the model has nowhere to put it.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Add(string modelPath, NewElectrode electrode)
    {
        ArgumentNullException.ThrowIfNull(electrode);

        var edit = new Editing(modelPath);

        return edit.Finish("add", edit.Add(electrode));
    }

    /// <summary>Adds an electrode like one the model has.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="like">The electrode to copy.</param>
    /// <param name="byMm">How far from it, in millimeters.</param>
    /// <param name="name">The copy's name, or null for one made from the original's.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// A setting only the original uses is copied with it, so that changing the copy's voltage does
    /// not change the original's. A setting the rest of the model uses too is shared, since that is
    /// what keeps the copy in proportion with everything else.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or it cannot move that way.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Copy(
        string modelPath, string like, IReadOnlyList<double> byMm, string? name = null, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(byMm);
        Require(
            byMm.Count is 2 or 3 && byMm.All(double.IsFinite) && byMm.Any(d => d != 0.0),
            FlagPath.Of("by-mm"), "a copy has to stand somewhere else", "give a distance other than zero from the original");

        var edit = new Editing(modelPath);
        var copy = edit.Copy(edit.Find(like, element), name);

        edit.Move(copy, byMm);

        return edit.Finish("copy", copy);
    }

    /// <summary>Removes an electrode, and the settings nothing uses without it.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name removes the whole repeated set.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">There is no such electrode.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Remove(string modelPath, string name, int? element = null)
    {
        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        edit.Remove(target);

        return edit.Finish("remove", target);
    }

    /// <summary>Something reasonable to start from when adding an electrode by hand.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="element">The field element.</param>
    /// <param name="shape">The shape.</param>
    /// <returns>
    /// About a tenth of the solved box across, in the free space nearest to a place off its middle;
    /// null where the model does not validate.
    /// </returns>
    public static NewElectrode? Suggest(string modelPath, int element, string shape)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var absolute = Path.GetFullPath(modelPath);
        var model = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(absolute)), null, Path.GetDirectoryName(absolute)).Model;

        if (model is null || BoxOf(model, element) is not { } box)
        {
            return null;
        }

        var spans = box.Low.Zip(box.High, (a, b) => b - a).ToArray();
        var size = Round(0.1 * spans.Min());
        var at = box.Low.Zip(box.High, (a, b) => 0.5 * (a + b)).ToArray();

        // Off the middle, which is where the beam usually is.
        at[1] += 0.25 * spans[1];

        return new NewElectrode(shape, [.. Free(model, element, box, at, size).Select(v => Snap(v, size / 10.0))])
        {
            Element = element,
            SizeMm = [.. spans.Select(_ => size)],
            RadiusMm = Snap(size / 2.0, size / 20.0),
            LengthMm = size,
            Axis = "z",
        };

        static double Round(double v) => Math.Pow(10.0, Math.Floor(Math.Log10(v)));
        static double Snap(double v, double step) => Tidy(Math.Round(v / step) * step);
    }

    // The place nearest the one wanted that is clear of every electrode by the size of the thing to go
    // there, looked for on a lattice; the place wanted where there is none.
    private static double[] Free(
        CompiledModel model, int element, (double[] Low, double[] High) box, double[] wanted, double size)
    {
        const int Steps = 24;

        var (plane, volume) = (model.Fields[element].Solve, model.Fields[element].Solve3D);

        bool Clear(double[] p) => volume is not null
            ? volume.Electrodes.All(e => 1e3 * e.SignedDistance(1e-3 * p[0], 1e-3 * p[1], 1e-3 * p[2]) >= size)
            : plane!.Electrodes.Where(e => e.Shape != ElectrodeShape.EdgeProfile)
                .All(e => 1e3 * e.SignedDistance(1e-3 * p[0], 1e-3 * p[1]) >= size);

        IEnumerable<double[]> Lattice(int axis) => axis == wanted.Length
            ? [[]]
            : Lattice(axis + 1).SelectMany(rest => Enumerable.Range(1, Steps - 1)
                .Select(i => box.Low[axis] + (i * (box.High[axis] - box.Low[axis]) / Steps))
                .Where(v => v - size >= box.Low[axis] && v + size <= box.High[axis])
                .Select(v => (double[])[v, .. rest]));

        return Lattice(0).Prepend(wanted)
            .OrderBy(p => p.Zip(wanted, (a, b) => (a - b) * (a - b)).Sum())
            .FirstOrDefault(Clear) ?? wanted;
    }

    /// <summary>The field elements an electrode can be added to.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>
    /// Each one's place among the model's fields, whether it is a volume, and whether it is a
    /// cross-section turned into rings.
    /// </returns>
    public static IReadOnlyList<(int Element, bool Volume, bool Radial)> Elements(string modelPath)
    {
        var edit = new Editing(modelPath);

        return [.. edit.Solves().Select(s => (s.Element, s.Volume, Rings(s.Solve)))];
    }

    private static List<DeclaredElectrode> Declared(string absolute, string text)
    {
        var root = JsonNode.Parse(ModelJson.Write(ModelJson.Parse(text)))!.AsObject();
        var model = ModelValidator.Validate(ModelJson.Parse(text), null, Path.GetDirectoryName(absolute)).Model;
        var found = new List<DeclaredElectrode>();

        foreach (var (element, volume, solve) in SolvesOf(root))
        {
            var electrodes = solve["electrodes"] as JsonArray ?? [];

            for (var i = 0; i < electrodes.Count; i++)
            {
                if (electrodes[i] is not JsonObject electrode)
                {
                    continue;
                }

                var name = NameOf(electrode, i);
                var parts = model is null ? [] : PartsOf(model, element, name, electrode["repeat"] is not null);
                var (volts, supplies) = HeldBy(model, solve, element, name, electrode["repeat"] is not null);

                found.Add(new DeclaredElectrode(
                    name, element, (string?)electrode["shape"] ?? string.Empty,
                    Math.Max(1, parts.Count),
                    string.Concat(Enumerable.Range(0, Turned(solve) ? 0 : volume ? 3 : 2).Where(a => Slots(electrode, volume, a) is not null).Select(a => AxisNames[a])),
                    parts.Count == 0 ? null : Corner(parts.Select(p => p.Low), Math.Min),
                    parts.Count == 0 ? null : Corner(parts.Select(p => p.High), Math.Max))
                {
                    Repeated = electrode["repeat"] is not null,
                    Radial = Rings(solve),
                    Faces = [.. FacesOf(solve, electrode, volume, parts.Count > 0 && !parts.Any(p => p.Low[1] > AxisMm))],
                    Volts = volts,
                    Supplies = supplies,
                    Parts = parts,
                    Solved = model is null ? null : BoxOf(model, element),
                    MirrorXMm = 1e3 * (model?.Fields[element].Solve?.ReflectAboutX ?? model?.Fields[element].Solve3D?.ReflectAboutX),
                });
            }
        }

        return found;
    }

    private static bool Rings(JsonObject solve) => (string?)solve["symmetry"] == "cylindrical";

    // A cross-section turned as a whole: its x is not the instrument's.
    private static bool Turned(JsonObject solve) => solve["tiltHalfTurns"] is not null;

    private static double[] Corner(IEnumerable<double[]> corners, Func<double, double, double> pick) =>
        corners.Aggregate((a, b) => [.. a.Zip(b, pick)]);

    private static bool Names(string declared, bool repeated, string asked) =>
        string.Equals(declared, asked, StringComparison.Ordinal)
        || (repeated && asked.StartsWith(declared + "-", StringComparison.Ordinal)
            && int.TryParse(asked.AsSpan(declared.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _));

    private static string NameOf(JsonObject electrode, int place) =>
        (string?)electrode["name"] ?? $"electrode-{place.ToString(CultureInfo.InvariantCulture)}";

    private static IEnumerable<(int Element, bool Volume, JsonObject Solve)> SolvesOf(JsonObject root)
    {
        var fields = root["fields"] as JsonArray ?? [];

        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i]?[Section] is JsonObject section)
            {
                yield return (i, false, section);
            }
            else if (fields[i]?[Volume] is JsonObject volume)
            {
                yield return (i, true, volume);
            }
        }
    }

    /// <summary>
    /// The quantities that place a shape along one axis, each with the object holding it; null where the
    /// shape cannot be moved that way.
    /// </summary>
    private static List<(JsonObject Holder, string Key, string? Index)>? Slots(JsonObject shape, bool volume, int axis)
    {
        var letter = AxisNames[axis].ToUpperInvariant();
        var along = Array.IndexOf(AxisNames, (string?)shape["axis"] ?? "z");
        var kind = (string?)shape["shape"];
        List<(JsonObject, string, string?)>? slots = kind switch
        {
            "rectangle" or "box" => [(shape, "min" + letter, null), (shape, "max" + letter, null)],
            "disk" or "sphere" => [(shape, "center" + letter, null)],
            "polygon" => Vertices(axis == 0 ? "x" : "y"),
            // The format asks for a cylinder's middle along its own axis too, where its ends say it all.
            "cylinder" => axis == along ? [.. Ends(), (shape, "center" + letter, null)] : [(shape, "center" + letter, null)],
            // The outline's own x and y are the two axes other than the prism's, in world order.
            "prism" => axis == along ? Ends() : Vertices(axis == (along == 0 ? 1 : 0) ? "x" : "y"),
            // Swept about an axis through the origin, so along it is the only way it can go.
            "revolve" => axis == along ? Vertices("y") : null,
            "mesh" => [(shape, "offset" + letter, null)],
            _ => null,
        };

        if (slots is null || (!volume && axis == 2))
        {
            return null;
        }

        foreach (var hole in (shape["subtract"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Slots(hole, volume, axis) is not { } more)
            {
                return null;
            }

            slots.AddRange(more);
        }

        return slots;

        List<(JsonObject, string, string?)> Ends() => [(shape, "lower", null), (shape, "upper", null)];

        List<(JsonObject, string, string?)> Vertices(string key) =>
            [.. (shape["vertices"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(v => (v, key, v["count"] is null ? null : (string?)v["index"] ?? "index"))];
    }

    private static (double[] Low, double[] High)? BoxOf(CompiledModel model, int element) => model.Fields[element] switch
    {
        { Solve: { } s } => ([1e3 * s.MinX, 1e3 * s.MinY], [1e3 * s.MaxX, 1e3 * s.MaxY]),
        { Solve3D: { } v } => ([1e3 * v.MinX, 1e3 * v.MinY, 1e3 * v.MinZ], [1e3 * v.MaxX, 1e3 * v.MaxY, 1e3 * v.MaxZ]),
        _ => null,
    };

    private static double CellMm(CompiledModel model, int element) =>
        1e3 * (model.Fields[element].Solve?.CellSize ?? model.Fields[element].Solve3D?.CellSize ?? 0.0);

    private static List<(string Name, double[] Low, double[] High)> PartsOf(CompiledModel model, int element, string name, bool repeated)
    {
        bool Mine(string n) => Names(name, repeated, n);

        if (model.Fields[element].Solve3D is { } volume)
        {
            return [.. volume.Electrodes.Where(e => Mine(e.Name)).Select(e => (e.Name, Box: e.Bounds)).Select(b =>
                (b.Name, new[] { 1e3 * b.Box.MinX, 1e3 * b.Box.MinY, 1e3 * b.Box.MinZ }, new[] { 1e3 * b.Box.MaxX, 1e3 * b.Box.MaxY, 1e3 * b.Box.MaxZ }))];
        }

        return
        [
            .. (model.Fields[element].Solve?.Electrodes ?? []).Where(e => Mine(e.Name))
                .Select(e => (e.Name, Box: PlaneBounds(e))).Where(e => e.Box is not null).Select(e => (e.Name, e.Box!.Value.Low, e.Box.Value.High)),
        ];
    }

    private static (double[] Low, double[] High)? PlaneBounds(CompiledElectrode e) => e.Shape switch
    {
        ElectrodeShape.Rectangle => ([1e3 * e.MinX, 1e3 * e.MinY], [1e3 * e.MaxX, 1e3 * e.MaxY]),
        ElectrodeShape.Disk => (
            [1e3 * (e.CenterX - e.Radius), 1e3 * (e.CenterY - e.Radius)],
            [1e3 * (e.CenterX + e.Radius), 1e3 * (e.CenterY + e.Radius)]),
        ElectrodeShape.Polygon => (
            [1e3 * e.Vertices.Min(v => v.X), 1e3 * e.Vertices.Min(v => v.Y)],
            [1e3 * e.Vertices.Max(v => v.X), 1e3 * e.Vertices.Max(v => v.Y)]),
        _ => null,
    };

    // Twelve digits: 0.1 and 0.2 make 0.3 in the document rather than 0.30000000000000004, and
    // nothing a person or a mesh can tell apart is lost.
    private static double Tidy(double value) =>
        double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Said(double mm) => string.Create(CultureInfo.InvariantCulture, $"{mm:G6}");

    private static void Require(bool holds, string path, string constraint, string suggestion)
    {
        if (!holds)
        {
            throw Refusal(path, constraint, suggestion);
        }
    }

    private static EinzelException Refusal(string path, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = path,
        Constraint = constraint,
        Suggestion = suggestion,
    });

    /// <summary>One declaration being changed.</summary>
    private sealed record Target(int Element, bool Volume, JsonObject Solve, JsonObject Electrode, string Name);

    /// <summary>A document being changed, as the tree the model writer makes of it.</summary>
    private sealed partial class Editing
    {
        private readonly string _path;
        private readonly JsonObject _root;
        private readonly ModelValidation _before;
        private readonly List<string> _changed = [];

        // What each setting works out to, with those a copy was given.
        private readonly Dictionary<string, Quantity>? _values;

        public Editing(string modelPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

            _path = Path.GetFullPath(modelPath);

            var document = ModelJson.Parse(File.ReadAllText(_path));

            _before = ModelValidator.Validate(document, null, Path.GetDirectoryName(_path));

            // Asked for by themselves where the model does not validate: its settings are usually sound
            // even so, and without them every move would add another shift.
            _values = (_before.Model?.Parameters ?? ParameterSurface.Resolve(document.Parameters, null, []))
                ?.Values().ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            _root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();
        }

        private JsonObject Parameters
        {
            get
            {
                if (_root["parameters"] is not JsonObject declared)
                {
                    declared = [];
                    _root["parameters"] = declared;
                }

                return declared;
            }
        }

        public IEnumerable<(int Element, bool Volume, JsonObject Solve)> Solves() => SolvesOf(_root);

        public Target Find(string name, int? element)
        {
            ArgumentNullException.ThrowIfNull(name);

            var all = new List<Target>();

            foreach (var (place, volume, solve) in Solves())
            {
                var electrodes = solve["electrodes"] as JsonArray ?? [];

                for (var i = 0; i < electrodes.Count; i++)
                {
                    if (electrodes[i] is JsonObject electrode && (element is null || element == place))
                    {
                        all.Add(new Target(place, volume, solve, electrode, NameOf(electrode, i)));
                    }
                }
            }

            // An electrode's own name before a copy's: 'ring-1' may be both.
            var found = all.Where(t => t.Name == name).ToList();

            if (found.Count == 0)
            {
                found = [.. all.Where(t => t.Electrode["repeat"] is not null && Names(t.Name, repeated: true, name))];
            }

            Require(
                found.Count > 0, FlagPath.Of("name"), $"the model has no electrode called '{name}'",
                all.Count == 0
                    ? "it declares no electrodes there"
                    : $"it declares {string.Join(", ", all.Select(t => t.Name).Distinct(StringComparer.Ordinal))}");
            Require(
                found.Count == 1, FlagPath.Of("name"),
                $"field elements {string.Join(" and ", found.Select(t => t.Element))} each have an electrode called '{name}'",
                "say which with --element");

            return found[0];
        }

        public void Move(Target target, IReadOnlyList<double> byMm)
        {
            var turned = Turned(target.Solve);

            for (var axis = 0; axis < byMm.Count; axis++)
            {
                if (byMm[axis] == 0.0)
                {
                    continue;
                }

                var slots = Slots(target.Electrode, target.Volume, axis);

                Require(
                    slots is { Count: > 0 } && !turned, FlagPath.Of("by-mm"),
                    $"'{target.Name}' cannot be moved along {AxisNames[axis]}",
                    turned ? "its whole cross-section is turned, so its own axes are not the instrument's: change its settings instead"
                    : (string?)target.Electrode["shape"] is "edgeProfile" ? "it is a printed board, which is an edge of its field's box: move that edge instead"
                    : !target.Volume && axis == 2 ? "a cross-section is the same all along z, so there is nowhere along it to be"
                    : "it is swept about an axis through the origin, so it can only go along that axis");

                Shift(target, axis, 1e-3 * byMm[axis], slots!);
            }
        }

        private void Shift(Target target, int axis, double by, List<(JsonObject Holder, string Key, string? Index)> slots)
        {
            var written = new List<(JsonObject Quantity, string? Index, int Count)>();

            foreach (var (holder, key, index) in slots)
            {
                // A part read from a file stands at its own origin until it is given an offset.
                if (holder[key] is not JsonObject quantity)
                {
                    if (!key.StartsWith("offset", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    quantity = new JsonObject { ["value"] = 0.0, ["unit"] = "mm" };
                    holder[key] = quantity;
                }

                if (quantity["expression"] is not null)
                {
                    written.Add((quantity, index, index is null ? 1 : Whole(holder["count"])));
                }
                else
                {
                    var unit = UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty);

                    quantity["value"] = Tidy((double)quantity["value"]! + (by / unit.SiFactor));
                }
            }

            var said = $"{target.Name} {Said(1e3 * by)} mm along {AxisNames[axis]}";

            if (written.Count == 0)
            {
                _changed.Add($"{said}: its position is written as numbers, which were changed");
                return;
            }

            if (Placing(target, written, by) is not { } setting)
            {
                setting = Unused(Stem(target.Name) + "Shift" + AxisNames[axis].ToUpperInvariant());
                Parameters[setting] = Setting(
                    0.0, "mm", $"How far '{target.Name}' has been moved along {AxisNames[axis]} from where the model's other settings put it.");

                foreach (var (quantity, _, _) in written)
                {
                    quantity["expression"] = With((string)quantity["expression"]!, 1, setting);
                }

                _changed.Add($"new setting {setting}, added to the formulas that place {target.Name}");
            }

            var parameter = Parameters[setting]!.AsObject();
            var old = (double)parameter["value"]!;
            var now = Tidy(old + (by / UnitRegistry.Resolve((string)parameter["unit"]!).SiFactor));

            parameter["value"] = now;
            _changed.Add($"{said}: {setting} {Said(old)} to {Said(now)} {(string)parameter["unit"]!}");
        }

        // How many copies or vertices a count comes to; two where it cannot be worked out, which is
        // enough to tell a position that depends on which one it is.
        private int Whole(JsonNode? count)
        {
            const int Unknown = 2;

            try
            {
                var value = (string?)count?["expression"] is { } expression
                    ? ExpressionEvaluator.Evaluate(expression, _values ?? [], "/electrode").SiValue
                    : (double?)count?["value"] ?? Unknown;

                return value is >= 1.0 and <= 100_000.0 ? (int)Math.Round(value) : Unknown;
            }
            catch (EinzelException)
            {
                return Unknown;
            }
        }

        /// <summary>
        /// The free setting that places these quantities and nothing else: changing it by a distance moves
        /// every one of them by exactly that distance. Null where there is none.
        /// </summary>
        /// <remarks>
        /// Asked of the distance it is to go and of every copy and vertex, not of a small step of the
        /// first: <c>max(place, stop)</c> follows <c>place</c> until it reaches the stop, and an electrode
        /// sent past it would have been reported as moved and stood short.
        /// </remarks>
        private string? Placing(Target target, List<(JsonObject Quantity, string? Index, int Count)> written, double by)
        {
            if (_values is not { } values)
            {
                return null;
            }

            var candidates = written
                .Select(w => ExpressionEvaluator.References((string)w.Quantity["expression"]!).ToHashSet(StringComparer.Ordinal))
                .Aggregate((a, b) => [.. a.Intersect(b, StringComparer.Ordinal)]);

            var repeat = target.Electrode["repeat"] is JsonObject r ? (string?)r["index"] ?? "index" : null;
            var copies = repeat is null ? 1 : Whole(target.Electrode["repeat"]!["count"]);

            foreach (var name in candidates.Order(StringComparer.Ordinal))
            {
                if (Parameters[name] is not JsonObject { } declared || declared["value"] is null
                    || !values.TryGetValue(name, out var stands)
                    || stands.Dimension != Dimension.LengthDimension
                    || SetByAPhase(name)
                    || Uses(name) != written.Sum(w => Count((string)w.Quantity["expression"]!, name)))
                {
                    continue;
                }

                if (written.All(w => Follows(w, name)))
                {
                    return name;
                }
            }

            return null;

            bool Follows((JsonObject Quantity, string? Index, int Count) w, string name)
            {
                var at = new Dictionary<string, Quantity>(values, StringComparer.Ordinal);
                var stands = values[name];
                var expression = (string)w.Quantity["expression"]!;

                for (var place = 0; place < copies * w.Count; place++)
                {
                    if (repeat is not null)
                    {
                        at[repeat] = Quantity.From(place / w.Count, "1");
                    }

                    if (w.Index is not null)
                    {
                        at[w.Index] = Quantity.From(place % w.Count, "1");
                    }

                    try
                    {
                        // Both ways as well as the way asked: a setting that only happens to answer
                        // here is not the one that places it.
                        foreach (var step in new[] { by, 1e-3, -2e-3 })
                        {
                            at[name] = stands;
                            var from = ExpressionEvaluator.Evaluate(expression, at, "/electrode").SiValue;
                            at[name] = Quantity.From(stands.SiValue + step, "m");
                            var to = ExpressionEvaluator.Evaluate(expression, at, "/electrode").SiValue;

                            if (!(Math.Abs(to - from - step) <= 1e-9 * Math.Abs(step)))
                            {
                                return false;
                            }
                        }
                    }
                    catch (EinzelException)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public Target Add(NewElectrode wanted)
        {
            var solves = Solves().ToList();

            Require(
                solves.Count > 0, FlagPath.Of("element"), "the model has no solved field to put an electrode in",
                "its fields are formulas; start from a template with electrodes, or write a 'solve' or 'solve3d' field");
            Require(
                wanted.Element is null ? solves.Count == 1 : solves.Any(s => s.Element == wanted.Element), FlagPath.Of("element"),
                wanted.Element is null ? "the model has several fields an electrode could go in" : $"field element {wanted.Element} takes no electrodes",
                $"say which with --element: {string.Join(", ", solves.Select(s => s.Element))}");

            var (element, volume, solve) = solves.First(s => wanted.Element is null || s.Element == wanted.Element);
            var dimensions = volume ? 3 : 2;

            Require(
                Shapes(volume).Contains(wanted.Shape, StringComparer.Ordinal), FlagPath.Of("shape"),
                $"a {(volume ? "volume" : "cross-section")} takes no '{wanted.Shape}'", $"it takes {string.Join(", ", Shapes(volume))}");
            Require(
                wanted.AtMm.Count == dimensions && wanted.AtMm.All(double.IsFinite), FlagPath.Of("at-mm"),
                $"the middle is {dimensions} numbers here", dimensions == 3 ? "give x,y,z in millimeters" : "give x,y in millimeters");
            Require(double.IsFinite(wanted.Volts), FlagPath.Of("volts"), "a potential is a finite number", "give it in volts");

            var name = wanted.Name ?? FreshName(solve, wanted.Shape);
            var stem = Stem(name);

            Require(!string.IsNullOrWhiteSpace(name), FlagPath.Of("name"), "an electrode's name cannot be blank", "give a word");
            RequireFree(solve, name);

            var electrode = new JsonObject { ["name"] = name, ["shape"] = wanted.Shape };
            var target = new Target(element, volume, solve, electrode, name);

            string Length(string what, double mm, string about, bool positive = false)
            {
                Require(double.IsFinite(mm) && (!positive || mm > 0.0), FlagPath.Of(what.StartsWith("center", StringComparison.Ordinal) ? "at-mm" : what.StartsWith("size", StringComparison.Ordinal) ? "size-mm" : what + "-mm"), $"its {what} must be a {(positive ? "positive" : "finite")} length", "give it in millimeters");
                var setting = Unused(stem + char.ToUpperInvariant(what[0]) + what[1..]);
                Parameters[setting] = Setting(mm, "mm", about);
                return setting;
            }

            string Middle(int axis) => Length("center" + AxisNames[axis].ToUpperInvariant(), wanted.AtMm[axis], $"The middle of '{name}' along {AxisNames[axis]}.");

            switch (wanted.Shape)
            {
                case "rectangle" or "box":
                    Require(
                        wanted.SizeMm is { } given && given.Count == dimensions, FlagPath.Of("size-mm"),
                        $"a {wanted.Shape} needs its size along each of {dimensions} axes", "give --size-mm");

                    for (var axis = 0; axis < dimensions; axis++)
                    {
                        var letter = AxisNames[axis].ToUpperInvariant();
                        var middle = Middle(axis);
                        var size = Length("size" + letter, wanted.SizeMm![axis], $"The size of '{name}' along {AxisNames[axis]}.", positive: true);

                        electrode["min" + letter] = Formula($"{middle} - {size} / 2");
                        electrode["max" + letter] = Formula($"{middle} + {size} / 2");
                    }

                    break;

                default:
                    Require(wanted.RadiusMm is not null, FlagPath.Of("radius-mm"), $"a {wanted.Shape} needs a radius", "give --radius-mm");

                    var along = -1;

                    if (wanted.Shape == "cylinder")
                    {
                        along = Array.IndexOf(AxisNames, wanted.Axis);
                        Require(along >= 0, FlagPath.Of("axis"), "a cylinder runs along x, y or z", "give --axis");
                        Require(wanted.LengthMm is not null, FlagPath.Of("length-mm"), "a cylinder needs a length", "give --length-mm");
                        electrode["axis"] = AxisNames[along];
                    }

                    for (var axis = 0; axis < dimensions; axis++)
                    {
                        var middle = Middle(axis);

                        if (axis == along)
                        {
                            var length = Length("length", wanted.LengthMm!.Value, $"The length of '{name}'.", positive: true);
                            electrode["lower"] = Formula($"{middle} - {length} / 2");
                            electrode["upper"] = Formula($"{middle} + {length} / 2");
                        }

                        electrode["center" + AxisNames[axis].ToUpperInvariant()] = Formula(middle);
                    }

                    electrode["radius"] = Formula(Length("radius", wanted.RadiusMm!.Value, $"The radius of '{name}'.", positive: true));
                    break;
            }

            var potential = Unused(stem + "Potential");
            Parameters[potential] = Setting(wanted.Volts, "V", $"The potential of '{name}'.");
            electrode["potential"] = Formula(potential);

            Append(solve, electrode);
            _changed.Add($"new {wanted.Shape} {name}, set by {string.Join(", ", Parameters.Select(p => p.Key).Where(k => Uses(k) > 0 && Refers(electrode, k)))}");

            return target;
        }

        public Target Copy(Target original, string? name)
        {
            var called = name ?? FreshName(original.Solve, original.Name);

            Require(!string.IsNullOrWhiteSpace(called), FlagPath.Of("as"), "an electrode's name cannot be blank", "give a word");
            RequireFree(original.Solve, called, "as");

            var copy = original.Electrode.DeepClone().AsObject();
            copy["name"] = called;

            var (from, to) = (Stem(original.Name), Stem(called));

            foreach (var setting in Parameters.Select(p => p.Key).ToList())
            {
                // Only its own: one the rest of the model uses too, or a phase sets, stays shared.
                if (!Refers(original.Electrode, setting) || SetByAPhase(setting) || Uses(setting) != Within(original.Electrode, setting))
                {
                    continue;
                }

                var own = Unused(
                    setting.StartsWith(from, StringComparison.Ordinal) && setting.Length > from.Length
                        ? to + setting[from.Length..]
                        : to + char.ToUpperInvariant(setting[0]) + setting[1..]);
                var settled = Parameters[setting]!.DeepClone().AsObject();

                if ((string?)settled["description"] is { } about)
                {
                    settled["description"] = about.Replace($"'{original.Name}'", $"'{called}'", StringComparison.Ordinal);
                }

                Parameters[own] = settled;

                if (_values is { } known && known.TryGetValue(setting, out var value))
                {
                    known[own] = value;
                }

                Rename(copy, setting, own);
                _changed.Add($"new setting {own}, a copy of {setting}");
            }

            Append(original.Solve, copy);
            _changed.Add($"new electrode {called}, a copy of {original.Name}");

            return original with { Electrode = copy, Name = called };
        }

        public void Remove(Target target)
        {
            var orphans = new Queue<string>(Parameters.Select(p => p.Key).Where(k => Refers(target.Electrode, k)));
            var electrodes = (target.Solve["electrodes"] as JsonArray)!;

            // An unnamed electrode is called after its place in the list, so those after this one would
            // each take the name of the one before, and whatever names them - a detector's collectors,
            // a loss in a stored result - would mean another piece of metal.
            for (var i = electrodes.IndexOf(target.Electrode) + 1; i < electrodes.Count; i++)
            {
                if (electrodes[i] is JsonObject after && after["name"] is null)
                {
                    after["name"] = NameOf(after, i);
                    _changed.Add($"{NameOf(after, i)} had no name of its own and is given the one it went by");
                }
            }

            electrodes.Remove(target.Electrode);
            _changed.Add($"{target.Name} removed");

            while (orphans.TryDequeue(out var setting))
            {
                if (Parameters[setting] is not JsonObject declared || Uses(setting) > 0 || SetByAPhase(setting))
                {
                    continue;
                }

                Parameters.Remove(setting);
                _changed.Add($"setting {setting} removed with it, as nothing else used it");

                foreach (var under in (string?)declared["expression"] is { } expression ? ExpressionEvaluator.References(expression) : [])
                {
                    orphans.Enqueue(under);
                }
            }
        }

        public (string Text, ElectrodeEditOutcome Outcome) Finish(string action, Target target)
        {
            var document = ModelJson.Parse(_root.ToJsonString());
            var text = ModelJson.Write(document);
            var after = ModelValidator.Validate(document, null, Path.GetDirectoryName(_path));
            var repeated = target.Electrode["repeat"] is not null;
            var notes = _notes;
            var errors = after.Errors;
            var refused = false;
            var parts = after.Model is { } model && action != "remove" ? PartsOf(model, target.Element, target.Name, repeated) : [];
            var copies = Math.Max(1, action == "remove" && _before.Model is { } was
                ? PartsOf(was, target.Element, target.Name, repeated).Count
                : parts.Count);

            var stoodAt = _before.Model is { } earlier && action is "move" or "resize" ? PartsOf(earlier, target.Element, target.Name, repeated) : [];

            // What it holds says nothing of where it is.
            if (action != "set" && parts.Count > 0 && BoxOf(after.Model!, target.Element) is { } box)
            {
                bool Outside((string Name, double[] Low, double[] High) p) =>
                    Enumerable.Range(0, box.Low.Length).Any(a => p.High[a] <= box.Low[a] || p.Low[a] >= box.High[a]);

                double Past(IEnumerable<(string Name, double[] Low, double[] High)> of) => of
                    .SelectMany(p => Enumerable.Range(0, box.Low.Length).Select(a => Math.Max(box.Low[a] - p.Low[a], p.High[a] - box.High[a])))
                    .DefaultIfEmpty(0.0).Max();

                // A stop is put outside its field's box on purpose, to catch what gets past; it can
                // be moved about out there. Where one stood is not known of a model that did not
                // validate, and the note below says enough.
                if (parts.All(Outside) && (action is not ("move" or "resize") || (stoodAt.Count > 0 && !stoodAt.All(Outside))))
                {
                    refused = true;
                    errors =
                    [
                        new EinzelError
                        {
                            Code = ErrorCodes.ValueOutOfBounds,
                            Path = $"/fields/{target.Element}",
                            Constraint = $"'{target.Name}' would be outside the box its field is solved in, where it is not part of the field",
                            Suggestion = "the box runs from "
                                + $"({string.Join(", ", box.Low.Select(Said))}) to ({string.Join(", ", box.High.Select(Said))}) mm",
                        },
                    ];
                }
                else
                {
                    var stood = Past(stoodAt);
                    var stands = Past(parts);

                    // A cell past a wall is how a conductor that touches it is meant to be written, so
                    // one nudged a little further says nothing worth reading.
                    if (stands > Math.Max(stood, 2.0 * CellMm(after.Model!, target.Element)) + 1e-9)
                    {
                        notes.Add($"part of '{target.Name}' is {Said(stands)} mm outside the box its field is solved in, and that part is not in the field");
                    }
                }
            }

            // The first is known of any model, and the second only of one that validates.
            if (_emptied || (action == "resize" && errors.Count == 0 && parts.Count > 0 && Hollow(after.Model!, target.Element, target.Name, repeated)))
            {
                refused = true;
                errors =
                [
                    new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"/fields/{target.Element}",
                        Constraint = $"nothing would be left of '{target.Name}'",
                        Suggestion = "remove it if it is not wanted",
                    },
                ];
            }

            if (action == "resize" && errors.Count == 0 && _before.Model is { } open && after.Model is { } now
                && Stopped(open, now, target.Element, target.Name, repeated))
            {
                notes.Add($"a hole that came out of '{target.Name}' no longer does: the metal now goes past the hole's end, so make the hole longer if it is to stay open");
            }

            if (copies > 1)
            {
                notes.Add($"'{target.Name}' is one declaration repeated {copies} times, so all {copies} changed together");
            }

            // What was wrong before the edit does not stop it, or a broken model could not be mended this way. What the
            // edit itself may not do does, whatever was wrong before.
            var applied = !refused && (errors.Count == 0 || !_before.IsValid);

            return (text, new ElectrodeEditOutcome(_path, action, target.Name, target.Element, copies, applied, _changed, notes, errors)
            {
                Repeated = repeated,
            });
        }

        /// <summary>A formula with a setting added to it, or taken from it where the way is less than zero.</summary>
        /// <remarks>
        /// A zero written by itself stands for a length, and inside a sum it is a plain number that no length can be added to.
        /// </remarks>
        private static string With(string formula, int way, string setting) => ExpressionEvaluator.IsZero(formula)
            ? (way > 0 ? string.Empty : "-") + setting
            : $"({formula}) {(way > 0 ? "+" : "-")} {setting}";

        private static JsonObject Formula(string expression) => new() { ["expression"] = expression };

        private static JsonObject Setting(double value, string unit, string about) =>
            new() { ["value"] = Tidy(value), ["unit"] = unit, ["description"] = about };

        private static void Append(JsonObject solve, JsonObject electrode)
        {
            if (solve["electrodes"] is not JsonArray electrodes)
            {
                electrodes = [];
                solve["electrodes"] = electrodes;
            }

            electrodes.Add(electrode);
        }

        private static List<string> TakenNames(JsonObject solve) =>
            [.. (solve["electrodes"] as JsonArray ?? []).Select((e, i) => e is JsonObject o ? NameOf(o, i) : string.Empty)];

        private static void RequireFree(JsonObject solve, string name, string flag = "name") => Require(
            !TakenNames(solve).Contains(name, StringComparer.Ordinal), FlagPath.Of(flag),
            $"there is already an electrode called '{name}' in that field", "give another name");

        // plate, plate2, plate3: never plate-2, which would read as a copy of a repeated 'plate'.
        private static string FreshName(JsonObject solve, string like)
        {
            var taken = TakenNames(solve);
            var stem = like.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd('-');

            if (stem.Length == 0)
            {
                stem = "electrode";
            }

            return !taken.Contains(stem, StringComparer.Ordinal)
                ? stem
                : Enumerable.Range(2, taken.Count + 1).Select(n => stem + n.ToString(CultureInfo.InvariantCulture))
                    .First(n => !taken.Contains(n, StringComparer.Ordinal));
        }

        // A name as the start of a setting's: letters and digits, the words run together.
        private static string Stem(string name)
        {
            var words = new string([.. name.Select(c => char.IsLetterOrDigit(c) ? c : ' ')])
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var stem = string.Concat(words.Select((w, i) => i == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));

            return stem.Length == 0 || !char.IsLetter(stem[0]) ? "electrode" + stem : stem;
        }

        private string Unused(string wanted)
        {
            var name = wanted;

            // An index bound by a repeat would shadow a setting of the same name.
            for (var n = 2; Parameters.ContainsKey(name) || Uses(name) > 0 || Bound().Contains(name, StringComparer.Ordinal); n++)
            {
                name = wanted + n.ToString(CultureInfo.InvariantCulture);
            }

            return name;
        }

        private IEnumerable<string> Bound() =>
            Walk(_root).Where(n => n.Key == "index").Select(n => (string?)n.Value).OfType<string>().Append("index");

        private bool SetByAPhase(string setting) =>
            Walk(_root).Any(n => n.Key is "set" or "ramp" && n.Value is JsonObject values && values.ContainsKey(setting));

        private int Uses(string setting) => Within(_root, setting);

        private static int Within(JsonNode node, string setting) => Expressions(node).Sum(e => Count(e, setting));

        private static bool Refers(JsonNode node, string setting) => Within(node, setting) > 0;

        private static int Count(string expression, string setting)
        {
            var count = 0;
            Words(expression, w => { count += w == setting ? 1 : 0; return w; });
            return count;
        }

        // A scalar's expression is a string and a vector's is a list of them.
        private static IEnumerable<string> Expressions(JsonNode node) =>
            Walk(node).Where(n => n.Key == "expression").SelectMany(n => n.Value switch
            {
                JsonArray several => several.Select(v => v?.ToString() ?? string.Empty),
                { } one => [one.ToString()],
                _ => [],
            });

        private static IEnumerable<(string Key, JsonNode? Value)> Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject members:
                    foreach (var (key, value) in members)
                    {
                        yield return (key, value);

                        foreach (var below in Walk(value))
                        {
                            yield return below;
                        }
                    }

                    break;

                case JsonArray items:
                    foreach (var below in items.SelectMany(Walk))
                    {
                        yield return below;
                    }

                    break;
            }
        }

        private static void Rename(JsonNode node, string from, string to)
        {
            foreach (var holder in Holders(node).ToList())
            {
                if (holder["expression"] is JsonArray several)
                {
                    holder["expression"] = new JsonArray([.. several.Select(v => (JsonNode)Words(v?.ToString() ?? string.Empty, w => w == from ? to : w))]);
                }
                else
                {
                    holder["expression"] = Words((string)holder["expression"]!, w => w == from ? to : w);
                }
            }

            static IEnumerable<JsonObject> Holders(JsonNode? node) => node switch
            {
                JsonObject o => (o.ContainsKey("expression") ? new[] { o } : []).Concat(o.SelectMany(p => Holders(p.Value))),
                JsonArray a => a.SelectMany(Holders),
                _ => [],
            };
        }

        // An expression with each word replaced, a word being what the evaluator reads as one.
        private static string Words(string expression, Func<string, string> replace)
        {
            var text = new System.Text.StringBuilder(expression.Length);

            for (var i = 0; i < expression.Length;)
            {
                if (!char.IsLetter(expression[i]) && expression[i] != '_')
                {
                    // A number's exponent is not a word: 1e3.
                    var digits = char.IsAsciiDigit(expression[i]);
                    text.Append(expression[i++]);

                    while (digits && i < expression.Length && (char.IsLetterOrDigit(expression[i]) || expression[i] == '.'))
                    {
                        text.Append(expression[i++]);
                    }

                    continue;
                }

                var start = i;

                while (i < expression.Length && (char.IsLetterOrDigit(expression[i]) || expression[i] == '_'))
                {
                    i++;
                }

                text.Append(replace(expression[start..i]));
            }

            return text.ToString();
        }
    }
}
