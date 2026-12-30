using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

using static Einzel.Commands.ModelFormulas;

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

    /// <summary>The axes it can be turned about by itself: some of <c>x</c>, <c>y</c> and <c>z</c>, or none.</summary>
    public string Turns { get; init; } = string.Empty;

    /// <summary>The axes a hole can be cut through it along, as letters; empty where none can.</summary>
    public string Cuts { get; init; } = string.Empty;

    /// <summary>Whether it can be made into a row of electrodes like it.</summary>
    public bool Repeats { get; init; }

    /// <summary>The axes its outline can run along where it can be shaped by its corners, as letters; empty where it cannot.</summary>
    public string Outlines { get; init; } = string.Empty;

    /// <summary>
    /// The corners of its outline in order, a rectangle's from its lowest one round; empty for a box, which has one outline for each
    /// axis, and where it cannot be shaped by them.
    /// </summary>
    public IReadOnlyList<ElectrodeCorner> Corners { get; init; } = [];

    /// <summary>How many holes are cut in it.</summary>
    public int Holes { get; init; }

    /// <summary>
    /// The constant potential it holds, in volts; null where its copies hold different ones, where it is a printed
    /// board, or where the model does not validate.
    /// </summary>
    public double? Volts { get; init; }

    /// <summary>What works its potential out, where that is more than a setting of its own; null where it is not.</summary>
    public string? Formula { get; init; }

    /// <summary>What it has from each generator of its field, in the order they are declared; empty where there is none.</summary>
    public IReadOnlyList<DeclaredSupply> Supplies { get; init; } = [];

    /// <summary>Each copy's own corners in millimeters; empty where the model does not validate.</summary>
    internal IReadOnlyList<(string Name, double[] Low, double[] High)> Parts { get; init; } = [];

    /// <summary>Each copy of a volume's ring as it is before it is turned; empty for anything else, and where the model does not validate.</summary>
    internal IReadOnlyList<RingPart> Rings { get; init; } = [];

    /// <summary>
    /// Each copy that can be turned, in millimeters: what it is turned about, a box round it, and how far that box is turned in degrees and about which axis. A tilted
    /// box is as it was before it was tilted; anything else is as it stands, and a part from a file is turned about the middle its file gives it, which is not the
    /// middle of the box round it once it is turned.
    /// </summary>
    internal IReadOnlyList<(string Name, double[] About, double[] Low, double[] High, double Degrees, int Axis)> Blocks { get; init; } = [];

    /// <summary>
    /// Each copy that is turned: its corners in millimeters as they are before it is turned, and the turn. Empty where it is not turned, which is what the picture's outline and
    /// the handles of its sides follow.
    /// </summary>
    internal IReadOnlyList<(string Name, double[] Low, double[] High, Core.Geometry.TurnAbout Turn)> Own { get; init; } = [];

    // One copy of those: a place of it in millimeters, and which way a direction of it goes, as it is turned.
    internal (double[] Low, double[] High, Func<double[], double[]> Place, Func<double[], double[]> Way)? OwnOf(string copy)
    {
        if (Own.Count == 0)
        {
            return null;
        }

        var (_, low, high, turn) = Own.FirstOrDefault(o => o.Name == copy, Own[0]);

        return (low, high,
            p => turn.Apply(1e-3 * p[0], 1e-3 * p[1], 1e-3 * p[2]) is var (x, y, z) ? [1e3 * x, 1e3 * y, 1e3 * z] : p,
            d => turn.Turn.Apply(d[0], d[1], d[2]) is var (x, y, z) ? [x, y, z] : d);
    }

    /// <summary>The corners of one copy's outline.</summary>
    /// <param name="along">The axis the outline runs along, of <see cref="Outlines"/>.</param>
    /// <param name="copy">The copy's name; the first for one there is not.</param>
    /// <returns>The corners and curves in order; none where it cannot be worked out.</returns>
    public IReadOnlyList<ElectrodeCorner> CornersAlong(char along, string? copy = null)
    {
        if (!Drawn.TryGetValue(along, out var copies) || copies.Count == 0)
        {
            return [];
        }

        var which = Math.Max(0, Parts.ToList().FindIndex(p => p.Name == copy));

        return
        [
            .. copies[Math.Min(which, copies.Count - 1)].GroupBy(p => p.Entry).Select(e =>
                new ElectrodeCorner(e.Key + 1, e.First().Corner ? [e.First().A, e.First().B] : null, e.Count())),
        ];
    }

    /// <summary>The outline of each copy for each axis of <see cref="Outlines"/>, in the order of <see cref="Parts"/>; empty where it cannot be worked out.</summary>
    internal IReadOnlyDictionary<char, IReadOnlyList<IReadOnlyList<ElectrodeCommand.OutlinePoint>>> Drawn { get; init; } =
        new Dictionary<char, IReadOnlyList<IReadOnlyList<ElectrodeCommand.OutlinePoint>>>();

    /// <summary>The corners of the box its field is solved in, past which none of it is drawn; null where the model does not validate.</summary>
    internal (double[] Low, double[] High)? Solved { get; init; }
}

/// <summary>What <c>einzel electrode list</c> reports.</summary>
/// <param name="ModelPath">The model read.</param>
/// <param name="Electrodes">Every declaration, in the order written.</param>
public sealed record ElectrodeListOutcome(string ModelPath, IReadOnlyList<DeclaredElectrode> Electrodes);

/// <summary>An electrode to add.</summary>
/// <param name="Shape">
/// <c>rectangle</c> or <c>disk</c> in a cross-section, <c>box</c>, <c>sphere</c>, <c>cylinder</c>, <c>ring</c>, which may go part of the way
/// round, or <c>mesh</c>, a part read from a file, in a volume.
/// </param>
/// <param name="AtMm">Its middle in millimeters: x and y, and z in a volume. Empty for a part left where its file puts it.</param>
public sealed record NewElectrode(string Shape, IReadOnlyList<double> AtMm)
{
    /// <summary>Its name, or null for one made from its shape.</summary>
    public string? Name { get; init; }

    /// <summary>Which field element to add it to; null where the model has one that takes electrodes.</summary>
    public int? Element { get; init; }

    /// <summary>A rectangle's or a box's size along each axis, in millimeters.</summary>
    public IReadOnlyList<double>? SizeMm { get; init; }

    /// <summary>
    /// The radius of a ring's bore, in millimeters. In a cross-section turned about the x axis a ring is a rectangle, and with
    /// <see cref="OuterMm"/> it takes the place of the second number of <see cref="AtMm"/> and of <see cref="SizeMm"/>.
    /// </summary>
    public double? InnerMm { get; init; }

    /// <summary>How far out a ring's metal goes from its axis, in millimeters.</summary>
    public double? OuterMm { get; init; }

    /// <summary>A disk's, a sphere's or a cylinder's radius, in millimeters.</summary>
    public double? RadiusMm { get; init; }

    /// <summary>A cylinder's length, or a volume's ring's, in millimeters.</summary>
    public double? LengthMm { get; init; }

    /// <summary>The axis a cylinder or a volume's ring runs along: <c>x</c>, <c>y</c> or <c>z</c>.</summary>
    public string? Axis { get; init; }

    /// <summary>
    /// Where a part of a volume's ring begins, in degrees round its axis; with <see cref="ToDegrees"/>, or neither for all of one. From the first of the
    /// two axes across it toward the second, in the order x, y, z: about z from x toward y, about y from x toward z, and about x from y toward z.
    /// </summary>
    public double? FromDegrees { get; init; }

    /// <summary>Where it ends, in degrees.</summary>
    public double? ToDegrees { get; init; }

    /// <summary>What it holds: a number of volts, or a formula over the model's settings.</summary>
    public ElectrodeVolts Volts { get; init; }

    /// <summary>The STL or STEP file a part is read from.</summary>
    public string? File { get; init; }

    /// <summary>What the file's lengths are in: one of <see cref="ElectrodeCommand.PartUnits"/>. Null where the file says, as a STEP file does.</summary>
    public string? FileUnit { get; init; }

    /// <summary>Whether a file outside the model's project is copied to beside the model.</summary>
    public bool CopyFile { get; init; }
}

/// <summary>What changing a model's electrodes did, or why it was not done.</summary>
/// <param name="ModelPath">The model.</param>
/// <param name="Action"><c>add</c>, <c>copy</c>, <c>move</c>, <c>resize</c>, <c>turn</c>, <c>set</c>, <c>rename</c> or <c>remove</c>.</param>
/// <param name="Name">The electrode's name.</param>
/// <param name="Element">The field element that declares it.</param>
/// <param name="Copies">How many electrodes the change was to: more than one where the declaration repeats.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed in the document, a line each.</param>
/// <param name="Notes">What a reader should know that is not a refusal.</param>
/// <param name="Errors">Why it was not applied, or what was wrong with the model before it.</param>
public sealed record ElectrodeEditOutcome(
    string ModelPath, string Action, string Name, int Element, int Copies, bool Applied,
    IReadOnlyList<string> Changed, IReadOnlyList<string> Notes, IReadOnlyList<EinzelError> Errors) : IEditOutcome
{
    /// <summary>Whether the declaration is a repeated set, whose copies are named <c>name-0</c>, <c>name-1</c>.</summary>
    public bool Repeated { get; init; }

    /// <summary>The file that has to be copied for the model to find it, and where to, or null where none is.</summary>
    public FileCopy? Copy { get; init; }
}

/// <summary>
/// Adds, copies, moves, resizes, turns and removes the electrodes a model declares, and sets what they hold:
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
        volume ? ["box", "cylinder", Ring, "sphere", "mesh"] : ["rectangle", "disk"];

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

    /// <summary>Gives an electrode another name, and its own settings names to go with it.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name renames the whole repeated set.</param>
    /// <param name="to">What to call it.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// A setting goes with it where it is called after the electrode and no other electrode is made of it. Formulas that
    /// use one are rewritten. One that a phase of the sequence sets keeps its name, and a study saved in the project goes
    /// on asking for the old one.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or the name is taken.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Rename(string modelPath, string name, string to, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(to);

        var edit = new Editing(modelPath);

        return edit.Finish("rename", edit.Rename(edit.Find(name, element), to.Trim()));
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
            InnerMm = shape == Ring ? Snap(size / 2.0, size / 20.0) : null,
            OuterMm = shape == Ring ? size : null,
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
        var known = model?.Parameters.Values();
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
                var ring = known is null || !volume ? null : SidesOf(electrode, q => ValueOf(q, known, electrode));
                var rings = ring is null || model is null ? [] : RingsOf(model, element, name, electrode["repeat"] is not null);
                var outlines = OutlinesOf(solve, electrode, volume);
                var drawn = outlines.ToDictionary(
                    way => way,
                    way => (IReadOnlyList<IReadOnlyList<OutlinePoint>>)[.. parts.Select((p, copy) => OutlineOf(electrode, "xyz".IndexOf(way, StringComparison.Ordinal), known!, copy, (p.Low, p.High)) ?? [])]);
                var (volts, supplies) = HeldBy(model, root, solve, electrode, element, name, electrode["repeat"] is not null);

                found.Add(new DeclaredElectrode(
                    name, element, (string?)electrode["shape"] ?? string.Empty,
                    Math.Max(1, parts.Count),
                    string.Concat(Enumerable.Range(0, Turned(solve) ? 0 : volume ? 3 : 2).Where(a => Slots(electrode, volume, a) is not null).Select(a => AxisNames[a])),
                    parts.Count == 0 ? null : Corner(parts.Select(p => p.Low), Math.Min),
                    parts.Count == 0 ? null : Corner(parts.Select(p => p.High), Math.Max))
                {
                    Repeated = electrode["repeat"] is not null,
                    Radial = Rings(solve),
                    Faces = ring is not null ? RingFaces(solve, electrode, ring, rings.All(r => r.InnerMm <= AxisMm), rings.Count > 0 && !rings.Exists(r => r.Whole))
                        : [.. FacesOf(solve, electrode, volume, parts.Count > 0 && !parts.Any(p => p.Low[1] > AxisMm))],
                    Rings = rings,
                    Turns = TurnsOf(solve, electrode, volume, Square(model, element, electrode, name)),
                    Cuts = CutsOf(solve, electrode, volume, Square(model, element, electrode, name)),
                    Repeats = Repeats(solve, electrode, volume),
                    Outlines = outlines,
                    Corners = outlines.Length == 1 ? CornersOf(electrode, (drawn[outlines[0]] is [var first, ..] ? first : null)) : [],
                    Drawn = drawn,
                    Holes = (electrode["subtract"] as JsonArray)?.Count ?? 0,
                    Volts = volts,
                    Formula = WorkedOutAs(root, electrode["potential"]),
                    Supplies = supplies,
                    Parts = parts,
                    Blocks = model is null ? [] : BlocksOf(model, element, name, electrode["repeat"] is not null),
                    Own = model is null ? [] : OwnBoxesOf(model, element, name, electrode),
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

    // Whether a typed shape is written with an angle of its own, of either kind. A part from a file has its own way of saying where it is.
    private static bool Tilted(JsonObject shape) =>
        shape["tiltHalfTurns"] is not null || ((string?)shape["shape"] != "mesh" && shape["rotate"] is JsonArray { Count: > 0 });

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
            // Its outline says where it is along its axis, unless the point the outline is counted from does.
            "revolve" => axis == along && shape["center" + letter] is null ? Vertices("y") : [(shape, "center" + letter, null)],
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

    private static List<(string Name, double[] About, double[] Low, double[] High, double Degrees, int Axis)> BlocksOf(CompiledModel model, int element, string name, bool repeated) =>
    [
        .. (model.Fields[element].Solve3D?.Electrodes ?? []).Where(e => e.Shape != Electrode3DShape.Sphere && Names(name, repeated, e.Name)).Select(e =>
        {
            var part = e.Shape != Electrode3DShape.Box || e.TurnedWith is not null;
            var (x, y, z) = e.TurnsAbout;
            var b = part ? e.Bounds : (e.MinX, e.MinY, e.MinZ, e.MaxX, e.MaxY, e.MaxZ);

            return (e.Name, new[] { 1e3 * x, 1e3 * y, 1e3 * z }, new[] { 1e3 * b.MinX, 1e3 * b.MinY, 1e3 * b.MinZ }, new[] { 1e3 * b.MaxX, 1e3 * b.MaxY, 1e3 * b.MaxZ },
                part ? 0.0 : 180.0 * e.TiltHalfTurns, (int)e.TiltAxis);
        }),
    ];

    private static List<(string Name, double[] Low, double[] High, Core.Geometry.TurnAbout Turn)> OwnBoxesOf(CompiledModel model, int element, string name, JsonObject shape)
    {
        var middle = (string?)shape["rotateAbout"] == "middle";

        return
        [
            .. (model.Fields[element].Solve3D?.Electrodes ?? []).Where(e => Names(name, shape["repeat"] is not null, e.Name) && e.TurnedBy(middle) is not null).Select(e =>
            {
                var b = e.Unturned(middle).Bounds;
                return (e.Name, new[] { 1e3 * b.MinX, 1e3 * b.MinY, 1e3 * b.MinZ }, new[] { 1e3 * b.MaxX, 1e3 * b.MaxY, 1e3 * b.MaxZ }, e.TurnedBy(middle)!.Value);
            }),
        ];
    }

    /// <summary>The corners of a cross-section's electrode as the model declares it, in millimeters; null for a printed board.</summary>
    internal static (double[] Low, double[] High)? PlaneBounds(CompiledElectrode e) => e.Shape switch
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
                    : "nothing in it says where it is along that axis: change the model's text");

                Shift(target, axis, 1e-3 * byMm[axis], slots!);
            }
        }

        // A part read from a file stands at its own origin until it is given an offset, and a swept outline's axis goes through the model's.
        private static bool NoneIsZero(JsonObject holder, string key) =>
            key.StartsWith("offset", StringComparison.Ordinal) || (string?)holder["shape"] == "revolve";

        private void Shift(Target target, int axis, double by, List<(JsonObject Holder, string Key, string? Index)> slots)
        {
            var written = new List<WrittenPlace>();

            foreach (var (holder, key, index) in slots)
            {
                if (holder[key] is not JsonObject quantity)
                {
                    if (!NoneIsZero(holder, key))
                    {
                        continue;
                    }

                    quantity = new JsonObject { ["value"] = 0.0, ["unit"] = "mm" };
                    holder[key] = quantity;
                }

                if ((string?)quantity["expression"] is { } expression)
                {
                    written.Add(new WrittenPlace(expression, formula => quantity["expression"] = formula, index, index is null ? 1 : Whole(holder["count"])));
                }
                else
                {
                    var unit = UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty);

                    quantity["value"] = Tidy((double)quantity["value"]! + (by / unit.SiFactor));
                }
            }

            var repeat = target.Electrode["repeat"] is JsonObject r ? (string?)r["index"] ?? "index" : null;

            _changed.AddRange(Placement.Move(
                _root, _values, target.Name, Stem(target.Name), axis, by, written,
                repeat, repeat is null ? 1 : Whole(target.Electrode["repeat"]!["count"])));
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
            var ring = wanted.Shape == "rectangle" && !volume && Rings(solve);

            Require(
                wanted.Shape == Ring || (wanted.FromDegrees ?? wanted.ToDegrees) is null, FlagPath.Of("from-deg"), "only a ring goes part of the way round",
                "leave --from-deg and --to-deg out");

            if (wanted.Shape == Ring && volume)
            {
                return AddRing(wanted, element, solve);
            }

            if (wanted.InnerMm is not null || wanted.OuterMm is not null)
            {
                Require(
                    ring, FlagPath.Of("inner-mm"), "only a ring has an inner and an outer radius",
                    "a ring is a rectangle in a field that is the same all the way round its axis; give anything else its size");
                if (wanted is not { InnerMm: >= 0.0 and var near, OuterMm: { } far } || !double.IsFinite(far) || far <= near)
                {
                    throw Refusal(
                        FlagPath.Of("outer-mm"), "a ring goes from an inner radius to a larger outer one",
                        "give both, --inner-mm and --outer-mm, neither less than 0");
                }

                if (wanted is not { AtMm: [var middle], SizeMm: [var length] })
                {
                    throw Refusal(
                        FlagPath.Of("at-mm"), "a ring given by its radii has one place and one length, along the axis",
                        "give one number to --at-mm and one to --size-mm");
                }

                wanted = wanted with { AtMm = [middle, 0.5 * (near + far)], SizeMm = [length, far - near] };
            }

            Require(
                Shapes(volume).Contains(wanted.Shape, StringComparer.Ordinal), FlagPath.Of("shape"),
                $"a {(volume ? "volume" : "cross-section")} takes no '{wanted.Shape}'", $"it takes {string.Join(", ", Shapes(volume))}");

            if (wanted.Shape == "mesh")
            {
                return AddPart(wanted, element, solve);
            }

            Require(
                wanted.File is null, FlagPath.Of("file"), $"a {wanted.Shape} is not read from a file", "a part that is has --shape mesh");
            Require(
                wanted.AtMm.Count == dimensions && wanted.AtMm.All(double.IsFinite), FlagPath.Of("at-mm"),
                $"the middle is {dimensions} numbers here", dimensions == 3 ? "give x,y,z in millimeters" : "give x,y in millimeters");

            var name = wanted.Name ?? FreshName(solve, wanted.Shape);
            var stem = Stem(name);

            Require(!string.IsNullOrWhiteSpace(name), FlagPath.Of("name"), "an electrode's name cannot be blank", "give a word");
            RequireFree(solve, name);

            var electrode = new JsonObject { ["name"] = name, ["shape"] = wanted.Shape };
            var target = new Target(element, volume, solve, electrode, name);

            string Length(string what, double mm, string about, bool positive = false)
            {
                Require(double.IsFinite(mm) && (!positive || mm > 0.0), FlagPath.Of(what.StartsWith("center", StringComparison.Ordinal) ? "at-mm" : what.StartsWith("size", StringComparison.Ordinal) || what.EndsWith("erRadius", StringComparison.Ordinal) ? "size-mm" : what + "-mm"), $"its {what} must be a {(positive ? "positive" : "finite")} length", "give it in millimeters");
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

                        // A ring is spoken of by its bore, and a setting for each radius is what a drawing has.
                        if (ring && axis == 1)
                        {
                            var (at, half) = (wanted.AtMm[1], wanted.SizeMm![1] / 2.0);

                            Require(half > 0.0 && double.IsFinite(half), FlagPath.Of("size-mm"), "its sizeY must be a positive length", "give it in millimeters");
                            electrode["minY"] = Formula(Length("innerRadius", Tidy(wanted.InnerMm ?? (at - half)), $"The radius of the bore of '{name}'."));
                            electrode["maxY"] = Formula(Length("outerRadius", Tidy(wanted.OuterMm ?? (at + half)), $"How far '{name}' reaches from the axis."));
                            continue;
                        }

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
            Parameters[potential] = Held(wanted.Volts, $"The potential of '{name}'.");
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

        public Target Rename(Target target, string to)
        {
            Require(to.Length > 0, FlagPath.Of("as"), "an electrode's name cannot be blank", "give a word");

            if (to == target.Name)
            {
                return target;
            }

            RequireFree(target.Solve, to, "as");

            // The detector's collectors name electrodes, by a stem where there are several.
            var collectors = _root["detector"]?["collectors"] as JsonArray ?? [];
            var stem = collectors.Select(c => (string?)c).FirstOrDefault(c => c is not null && ViewportElectrodes.Covers(c, to));
            var collected = collectors.Any(c => c is not null && ViewportElectrodes.Covers((string)c!, target.Name));

            Require(
                collected || stem is null, FlagPath.Of("as"),
                $"the detector collects every electrode called '{stem}', so '{to}' would become a part of it", "give another name");

            // A name there may be other electrodes' as well, and they go on being collected as they were.
            var alongside = Solves().SelectMany(s => (s.Solve["electrodes"] as JsonArray ?? []).Select((e, i) => (Electrode: e as JsonObject, i)))
                .Where(e => e.Electrode is not null && e.Electrode != target.Electrode)
                .Select(e => (Name: NameOf(e.Electrode!, e.i), Several: e.Electrode!["repeat"] is not null)).ToList();

            bool Others(string collector) => alongside.Exists(e => ViewportElectrodes.Covers(collector, e.Name)
                || (e.Several && collector.StartsWith(e.Name + "-", StringComparison.Ordinal)));

            Require(
                !collected || !alongside.Exists(e =>
                    ViewportElectrodes.Covers(to, e.Name) && !collectors.Any(c => ViewportElectrodes.Covers((string)c!, e.Name))), FlagPath.Of("as"),
                $"the detector collects '{target.Name}', and would collect every electrode whose name starts with '{to}-' with it", "give another name");

            foreach (var one in collectors.Select(c => (string?)c).OfType<string>().Where(c => c == target.Name
                || (target.Electrode["repeat"] is not null && c.StartsWith(target.Name + "-", StringComparison.Ordinal))).ToList())
            {
                var at = collectors.Select(c => (string?)c).ToList().IndexOf(one);

                if (Others(one))
                {
                    collectors.Insert(at + 1, to + one[target.Name.Length..]);
                    _changed.Add($"the detector collects {to + one[target.Name.Length..]}, and {one} as before");
                }
                else
                {
                    collectors[at] = to + one[target.Name.Length..];
                }
            }

            if (collected && !collectors.Any(c => ViewportElectrodes.Covers((string)c!, to) || ((string)c!).StartsWith(to + "-", StringComparison.Ordinal)))
            {
                collectors.Add(to);
                _changed.Add($"{to} is among what the detector collects by its own name now");
            }

            var (from, into) = (Stem(target.Name), Stem(to));
            var others = Solves().SelectMany(s => s.Solve["electrodes"] as JsonArray ?? []).OfType<JsonObject>().Where(e => e != target.Electrode).ToList();

            foreach (var setting in Parameters.Select(p => p.Key).ToList())
            {
                if (!setting.StartsWith(from, StringComparison.Ordinal) || setting.Length == from.Length || !char.IsUpper(setting[from.Length])
                    || !Refers(target.Electrode, setting) || others.Exists(e => Refers(e, setting)) || SetByAPhase(setting))
                {
                    continue;
                }

                var own = Unused(into + setting[from.Length..]);

                Recall(setting, own);

                if ((string?)Parameters[own]!["description"] is { } about)
                {
                    Parameters[own]!["description"] = about.Replace($"'{target.Name}'", $"'{to}'", StringComparison.Ordinal);
                }

                _changed.Add($"setting {setting} is called {own}");
            }

            target.Electrode["name"] = to;
            _changed.Add($"{to} was called {target.Name}");

            return target with { Name = to };
        }

        /// <summary>Calls a setting something else, wherever the document uses it.</summary>
        private void Recall(string setting, string own)
        {
            // In its place among the others, since that is the order they are listed in.
            var all = Parameters.Select(p => (Name: p.Key == setting ? own : p.Key, Value: p.Value?.DeepClone())).ToList();

            Parameters.Clear();

            foreach (var (called, value) in all)
            {
                Parameters[called] = value;
            }

            Rename(_root, setting, own);

            if (_values is { } known && known.Remove(setting, out var stands))
            {
                known[own] = stands;
            }
        }

        public void Remove(Target target)
        {
            var own = Parameters.Select(p => p.Key).Where(k => Refers(target.Electrode, k)).ToList();
            var electrodes = (target.Solve["electrodes"] as JsonArray)!;

            Require(electrodes.Count > 1, FlagPath.Of("name"), $"{target.Name} is the only electrode, and a field is solved round at least one", "add what is to take its place first, and then remove it");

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
            Sweep(own);
        }

        // Takes out the settings that something taken out used and nothing else does.
        private void Sweep(IEnumerable<string> used)
        {
            var orphans = new Queue<string>(used);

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
            var after = ModelValidator.Validate(document, null, Path.GetDirectoryName(_path));

            if (_named is not null)
            {
                target.Electrode["file"] = _named;
                document = ModelJson.Parse(_root.ToJsonString());
            }

            var text = ModelJson.Write(document);
            var repeated = target.Electrode["repeat"] is not null;
            var notes = _notes;
            var errors = after.Errors;
            var refused = false;
            var parts = after.Model is { } model && action != "remove" ? PartsOf(model, target.Element, target.Name, repeated) : [];
            var copies = Math.Max(1, action == "remove" && _before.Model is { } was
                ? PartsOf(was, target.Element, target.Name, repeated).Count
                : parts.Count);

            var stoodAt = _before.Model is { } earlier && action is "move" or "resize" or "corner" ? PartsOf(earlier, target.Element, target.Name, repeated) : [];

            // What it holds says nothing of where it is.
            if (action is not ("set" or "rename") && parts.Count > 0 && BoxOf(after.Model!, target.Element) is { } box)
            {
                bool Outside((string Name, double[] Low, double[] High) p) =>
                    Enumerable.Range(0, box.Low.Length).Any(a => p.High[a] <= box.Low[a] || p.Low[a] >= box.High[a]);

                double Past(IEnumerable<(string Name, double[] Low, double[] High)> of) => of
                    .SelectMany(p => Enumerable.Range(0, box.Low.Length).Select(a => Math.Max(box.Low[a] - p.Low[a], p.High[a] - box.High[a])))
                    .DefaultIfEmpty(0.0).Max();

                // A stop is put outside its field's box on purpose, to catch what gets past; it can
                // be moved about out there. Where one stood is not known of a model that did not
                // validate, and the note below says enough.
                if (parts.All(Outside) && (action is not ("move" or "resize" or "corner") || (stoodAt.Count > 0 && !stoodAt.All(Outside))))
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
            if (_emptied || (action is "resize" or "cut" or "corner" && errors.Count == 0 && parts.Count > 0 && Hollow(after.Model!, target.Element, target.Name, repeated)))
            {
                refused = true;
                errors =
                [
                    new EinzelError
                    {
                        Code = ErrorCodes.ValueOutOfBounds,
                        Path = $"/fields/{target.Element}",
                        Constraint = $"nothing would be left of '{target.Name}'",
                        Suggestion = action == "cut" ? "make the hole smaller than the electrode" : "remove it if it is not wanted",
                    },
                ];
            }

            if (action is "resize" or "corner" && errors.Count == 0 && _before.Model is { } open && after.Model is { } now
                && (action == "resize" ? Stopped(open, now, target.Element, target.Name, repeated) : Covered(open, now, target.Element, target.Name, repeated)))
            {
                notes.Add($"a hole that came out of '{target.Name}' no longer does: the metal now goes past the hole's end, so make the hole longer if it is to stay open");
            }

            if (copies > 1 && action != "repeat")
            {
                notes.Add($"'{target.Name}' is a set of {copies} written once, so all {copies} changed together");
            }

            // What was wrong before the edit does not stop it, or a broken model could not be mended this way. What the
            // edit itself may not do does, whatever was wrong before.
            var applied = !refused && (errors.Count == 0 || !_before.IsValid);

            return (text, new ElectrodeEditOutcome(_path, action, target.Name, target.Element, copies, applied, _changed, notes, errors)
            {
                Repeated = repeated,
                Copy = applied ? _copy : null,
            });
        }

        private static JsonObject Formula(string expression) => new() { ["expression"] = expression };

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

        private static string Stem(string name) => StemOf(name, "electrode");

        private string Unused(string wanted) => ModelFormulas.Unused(_root, wanted);

        private bool SetByAPhase(string setting) => ModelFormulas.SetByAPhase(_root, setting);

        private int Uses(string setting) => Within(_root, setting);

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
    }
}
