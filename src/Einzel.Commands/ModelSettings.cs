using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>One value a model gives outside its parameters: its ion, its gas, its detector, its flight.</summary>
/// <param name="Path">
/// What <c>einzel outline --set</c> knows it by: where it is in the document, with the axis for a component of a
/// place (<c>source/position/x</c>).
/// </param>
/// <param name="Group">What it belongs with: ions, gas, flight, field or phases.</param>
/// <param name="Label">What it is, in words.</param>
/// <param name="Value">Its magnitude in <paramref name="Unit"/>, or null for a word or for nothing.</param>
/// <param name="Choice">The word it holds, where it is one of <paramref name="Choices"/>.</param>
/// <param name="Choices">The words it may hold, or null for a number.</param>
/// <param name="Expression">What works it out, where the model gives a formula.</param>
/// <param name="Unit">The unit the value is in.</param>
/// <param name="ResolvedSi">What a formula comes to, in SI.</param>
/// <param name="Minimum">The least it may be, in its unit.</param>
/// <param name="Whole">Whether it is a whole number.</param>
/// <param name="Declared">Whether the document gives it. Where it does not, the value is the one a run takes.</param>
/// <param name="Editable">Whether it may be set here. A formula's value is the formula's.</param>
/// <param name="Description">What it means.</param>
public sealed record SettingOutline(
    string Path,
    string Group,
    string Label,
    double? Value,
    string? Choice,
    IReadOnlyList<string>? Choices,
    string? Expression,
    string Unit,
    double? ResolvedSi,
    double? Minimum,
    bool Whole,
    bool Declared,
    bool Editable,
    string Description)
{
    /// <summary>Whether a study can vary it: a value with a unit, or a place along one axis, that no formula gives.</summary>
    /// <remarks>How many ions fly, how many charges one carries and a choice of words are not steps along a range.</remarks>
    public bool Variable { get; init; }

    /// <summary>What a number with no unit is a number of, in a few words, or null for one whose unit or name says it.</summary>
    /// <remarks>5 typed for an energy spread, by somebody who meant 5 eV or 5 percent, flew ions at nineteen times their energy.</remarks>
    public string? Reads { get; init; }

    /// <summary>The most it may be, in its unit; null where nothing says.</summary>
    public double? Maximum { get; init; }

    /// <summary>The free parameter that gives it and gives nothing else, so that setting this sets that; null for any other.</summary>
    public string? SetBy { get; init; }
}

/// <summary>The values a model gives outside its parameter surface, listed and set by name.</summary>
/// <remarks>
/// <para>
/// <b>Which ion flies was not a setting of twenty of the twenty-five shipped instruments.</b> A template declares
/// parameters for what a design turns on - radii, voltages - and writes the ion, the gas and the longest flight
/// where they are used. <c>einzel outline</c> lists parameters, and the window lists what the outline does, so
/// somebody with only the window could not ask what m/z 800 does without opening the file in an editor.
/// </para>
/// <para>
/// A table and not a walk of the document, because which of its numbers a person experiments with, and what each is
/// called, is not in the format. What is not listed is edited in the file, as before.
/// </para>
/// <para>
/// <b>A setting is written without the slash an error's path starts with</b>, and is read with or without it. Git Bash
/// takes an argument that starts with one for a file and hands the program <c>C:/Program Files/Git/ion/massToCharge</c>.
/// </para>
/// </remarks>
public static partial class ModelSettings
{
    /// <summary>What a setting is given to take it out of the model again.</summary>
    public const string None = "none";

    /// <summary>The group the settings of the ions are in.</summary>
    public const string Ions = "Ions";

    /// <summary>The group the settings of the gas are in.</summary>
    public const string Gas = "Gas";

    /// <summary>The group the settings of the flight are in, and of what it ends at and is recorded at.</summary>
    public const string Flight = "Flight";

    private const string Mode = "/transport/mode";
    private const string Density = "diffusion";
    private const string DensityScheme = "/transport/densityStep/scheme";
    private const string DensityGain = "/transport/densityStep/gain";
    private const string DensityGrid = "/transport/densityGrid";
    private const string GasModel = "/transport/gas/model";
    private const string SpaceCharge = "/transport/spaceCharge";
    private const string SpaceChargeGrid = "/transport/spaceChargeGrid";
    private const string CloudIons = "/source/cloud/ions";

    private static readonly string[] Axes = ["x", "y", "z"];

    // The blocks a model may leave out whole, which --set <block>=none puts back.
    private static readonly string[] Blocks = ["/source/cloud", "/transport/gas", "/transport/mobility", "/transport/densityGrid", "/transport/densityStep", "/transport/spaceChargeGrid", "/source/cloud/rate", DriftVelocity];

    // Those, and a beam of each kind of ion.
    private static bool IsBlock(string path) => Blocks.Contains(path, StringComparer.Ordinal)
        || (path.StartsWith("/species/", StringComparison.Ordinal) && path.EndsWith("/rate", StringComparison.Ordinal) && path.Split('/').Length == 4);

    private enum Kind
    {
        // {"value": 500, "unit": "Da"}, or a formula.
        Quantity,

        // A bare number, and a bare whole number.
        Number,
        Whole,

        // A bare number, or a formula.
        Ratio,

        // One of a few words.
        Word,

        // One component of a place: {"value": [x, y, z], "unit": "mm"}, or three formulas.
        Component,
    }

    private const string GasMass = "/transport/gas/mass";
    private const string GasPolarizability = "/transport/gas/polarizability";

    // Which gas a mass is, or that a name will do.
    private static string? GasReads(QuantityValue? mass)
    {
        if (mass?.Expression is not null)
        {
            return null;
        }

        try
        {
            return NamedGas.Of(mass is null ? null : InUnit(mass.Value, mass.Unit, "Da")) is { } gas ? gas.Name + "; another is taken by its name" : "or type a gas, such as helium";
        }
        catch (EinzelException)
        {
            // A unit that is none, which the model is told of where it is read.
            return null;
        }
    }

    private sealed record Definition(
        string Path, string Group, string Label, Kind Kind, string Unit, double? Default, string Description)
    {
        public double? Minimum { get; init; }

        public double? Maximum { get; init; }

        public IReadOnlyList<string>? Choices { get; init; }

        /// <summary>What a number with no unit is a number of.</summary>
        public string? Reads { get; init; }

        /// <summary>The word a run takes where the model gives none.</summary>
        public string Word { get; init; } = None;

        /// <summary>Whether taking it out leaves a model that means something.</summary>
        public bool Optional { get; init; } = true;
    }

    /// <summary>Lists what a model gives outside its parameters.</summary>
    /// <param name="document">The model.</param>
    /// <param name="resolved">Its parameters' values, or null where it does not validate.</param>
    /// <returns>The settings that mean something for this model, in the order a person asks about them.</returns>
    public static IReadOnlyList<SettingOutline> Of(ModelDocument document, IReadOnlyDictionary<string, Quantity>? resolved)
    {
        ArgumentNullException.ThrowIfNull(document);

        var root = Node(document);

        // The region is settable where a density is followed, and worth listing only where the model gives one.
        return [.. Definitions(document)
            .Where(d => document.Transport?.DensityGrid is not null || !d.Path.StartsWith(DensityGrid, StringComparison.Ordinal))
            .Select(d => Read(root, d, resolved))
            .Select(s => s with { SetBy = SetBy(root, s) })];
    }

    // One that something else is worked out from too would change that without a word, and what a phase sets is the phase's.
    private static string? SetBy(JsonObject root, SettingOutline setting) =>
        setting.Expression?.Trim() is { } name
        && root["parameters"]?[name] is JsonObject parameter && parameter["expression"] is null
        && ModelFormulas.Within(root, name) == 1 && !ModelFormulas.SetByAPhase(root, name)
            ? name : null;

    /// <summary>Whether a name is one of these and not a parameter's, which has no slash in it.</summary>
    /// <param name="name">What <c>--set</c> was given.</param>
    public static bool Is(string name) => name?.Contains('/', StringComparison.Ordinal) == true;

    /// <summary>The name of the collision cross section's setting.</summary>
    public const string GasCrossSection = "transport/gas/crossSection";

    /// <summary>Whether a setting is the mass of the gas's molecule, which a gas's name is taken for.</summary>
    /// <param name="name">The setting's name.</param>
    public static bool IsGasMass(string name) => Pointer(name) == GasMass;

    /// <summary>A setting's name as it is listed: without the slash its place in the document starts with.</summary>
    /// <param name="path">The name, with the slash or without.</param>
    public static string Named(string path) => path?.TrimStart('/') ?? string.Empty;

    private static string Pointer(string name) => "/" + Named(name);

    /// <summary>The model with one of these changed.</summary>
    /// <param name="text">The document.</param>
    /// <param name="path">Which setting, as <see cref="SettingOutline.Path"/> gives it, or a block that may be left out.</param>
    /// <param name="value">
    /// Its new value, a magnitude in the unit listed for it or one of its words; <see cref="None"/> to take it out of
    /// the model.
    /// </param>
    /// <returns>The edited document.</returns>
    /// <exception cref="EinzelException">There is no such setting, a formula gives it, or it cannot hold that.</exception>
    public static string With(string text, string path, string value)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(value);

        path = Pointer(path);

        var document = ModelJson.Parse(text);
        var root = Node(document);
        var given = value.Trim();

        if (given == None && IsBlock(path))
        {
            Remove(root, path);
            return Text(root);
        }

        var definition = Definitions(document).FirstOrDefault(d => d.Path == path) ?? throw Refused(
            path,
            "the model has no setting of this name",
            "it has " + string.Join(", ", Definitions(document).Select(d => Named(d.Path))));

        var now = Read(root, definition, resolved: null);

        if (SetBy(root, now) is { } own && double.TryParse(given, NumberStyles.Float, CultureInfo.InvariantCulture, out var its) && double.IsFinite(its))
        {
            root["parameters"]![own]!["value"] = its;
            return Text(root);
        }

        if (!now.Editable)
        {
            throw Refused(
                path,
                $"the model works this out as '{now.Expression}', so its value is the formula's",
                "set one of the parameters in it: "
                    + string.Join(", ", ExpressionEvaluator.References(now.Expression!)));
        }

        if (definition.Kind == Kind.Word)
        {
            if (given == None && definition.Optional && !definition.Choices!.Contains(None, StringComparer.Ordinal))
            {
                Remove(root, path);
                return Text(root);
            }

            if (!definition.Choices!.Contains(given, StringComparer.Ordinal))
            {
                throw Refused(path, $"'{given}' is not one of the values it takes", "it is one of " + string.Join(", ", definition.Choices!));
            }

            // What a run does where the model says nothing needs no block to say so, as no gas needs no gas block.
            if (given != definition.Word || Find(root, path) is not null)
            {
                Put(root, path, given);
            }

            return Text(root);
        }

        if (given == None)
        {
            if (!definition.Optional)
            {
                throw Refused(path, "a model cannot do without this", $"give it a value{In(now.Unit)}");
            }

            Remove(root, path);
            return Text(root);
        }

        if (path == GasMass && NamedGas.Called(given) is { } gas)
        {
            Put(root, path, new JsonObject { ["value"] = InUnit(gas.MassDa, "Da", now.Unit), ["unit"] = now.Unit });

            // How easily it is drawn to an ion is the gas's as much as its mass is.
            if (Find(root, GasPolarizability) is JsonObject && Definitions(document).FirstOrDefault(d => d.Path == GasPolarizability) is { } drawn
                && Read(root, drawn, resolved: null) is { Editable: true } held)
            {
                Put(root, GasPolarizability, new JsonObject { ["value"] = InUnit(gas.PolarizabilityA3, drawn.Unit, held.Unit), ["unit"] = held.Unit });
            }

            return Text(root);
        }

        if (!double.TryParse(given, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        {
            throw Refused(
                path,
                $"'{given}' is not a number" + (path == GasMass ? ", nor a gas known by name" : string.Empty),
                (path == GasMass ? $"name one of {string.Join(", ", NamedGas.All.Select(g => g.Name))}, or " : string.Empty)
                + $"write the magnitude alone{In(now.Unit)}" + (definition.Optional ? ", or 'none' to leave it out" : string.Empty));
        }

        switch (definition.Kind)
        {
            case Kind.Whole:
                if (number != Math.Round(number) || Math.Abs(number) > int.MaxValue)
                {
                    throw Refused(path, $"'{given}' is not a whole number", "it counts something, so it has no fraction");
                }

                Put(root, path, (int)number);
                break;

            case Kind.Number:
            case Kind.Ratio:
                Put(root, path, number);
                break;

            case Kind.Quantity:
                Put(root, path, new JsonObject { ["value"] = number, ["unit"] = now.Unit });
                break;

            default:
                PutComponent(root, definition, now, number);
                break;
        }

        return Text(root);
    }

    /// <summary>What setting a gas by its name did to the rest of what the model says of it, and what it left that is of another gas.</summary>
    /// <param name="text">The document as it is with the gas set.</param>
    /// <param name="gas">The gas.</param>
    /// <param name="given">The settings given in the same command, which are what somebody meant and are not spoken of.</param>
    /// <returns>A sentence for each.</returns>
    public static IReadOnlyList<string> WithTheGas(string text, NamedGas gas, IReadOnlyCollection<string> given)
    {
        ArgumentNullException.ThrowIfNull(gas);
        ArgumentNullException.ThrowIfNull(given);

        var settings = Of(ModelJson.Parse(text), null);
        var notes = new List<string>();

        if (Held(GasPolarizability) is { } drawn)
        {
            notes.Add(drawn.Editable
                ? $"{drawn.Path} is {drawn.Value?.ToString("G6", CultureInfo.InvariantCulture)} {drawn.Unit} with it, as {gas.Name}'s is"
                : $"{drawn.Path} is worked out as '{drawn.Expression}' and is left so; {gas.Name}'s is {gas.PolarizabilityA3.ToString(CultureInfo.InvariantCulture)} Å^3");
        }

        foreach (var path in new[] { "/" + GasCrossSection, "/transport/mobility" })
        {
            if (Held(path) is { } kept)
            {
                notes.Add($"{kept.Path} is left at {kept.Expression ?? kept.Value?.ToString("G6", CultureInfo.InvariantCulture) + " " + kept.Unit}, and is an ion's in one gas: give this ion's in {gas.Name}");
            }
        }

        return notes;

        SettingOutline? Held(string path) => given.Any(g => Pointer(g) == path)
            ? null : settings.FirstOrDefault(s => Pointer(s.Path) == path && (s.Value is not null || s.Expression is not null) && s.Declared);
    }

    private static double InUnit(double value, string from, string to) => from == to ? value : Quantity.From(value, from).In(to);

    /// <summary>What else has to be set for a choice to mean something, where the model does not say.</summary>
    /// <param name="text">The document the choice is made in.</param>
    /// <param name="path">The setting chosen.</param>
    /// <param name="value">The word chosen for it.</param>
    /// <returns>Each further setting with a value to start from, none where the model already has them.</returns>
    /// <remarks>
    /// A gas needs a pressure and a molecule, and ions that push on each other need to be several and to take up
    /// some room. On the command line a model given only the choice is refused with what is missing. A window has to
    /// have somewhere to start, so it sets these with it, in the same journaled line, where they are seen and changed.
    /// They are nitrogen's, at a pressure the model of collisions chosen is for. A density needs a gas as well, and a
    /// region that ends where the detector is, which is the only place one can be collected.
    /// </remarks>
    public static IReadOnlyList<(string Path, string Value)> ToGoWith(string text, string path, string value)
    {
        var needed = new List<(string Path, string Value)>();
        var document = ModelJson.Parse(text);

        path = Pointer(path);

        var density = Modes(document).Contains(Density);

        if (path == Mode && value == Density)
        {
            var gas = document.Transport?.Gas;
            var none = gas is null or { Model: None };

            Need(none, GasModel, "hardSphere");
            Need(gas?.Pressure is null, "/transport/gas/pressure", "1");
            Need(gas?.Mass is null, GasMass, "28.0134");
            Need(gas?.CrossSection is null && document.Transport?.Mobility is null, "/transport/gas/crossSection", "250");
            // A phase that says its own way goes on in it, and a model that has both may keep either method.
            Need(document.Transport?.SpaceCharge is "direct" or "pic" && !PhaseModes(document).Contains("trajectory"), SpaceCharge, "meanField");

            Need(document.Transport?.SpaceChargeGrid is not null && !PhaseModes(document).Contains("trajectory"), SpaceChargeGrid, None);

            // A trajectory carries one ion's push on nobody, and a density is of so many ions.
            for (var i = 0; i < (document.Species?.Count ?? 0); i++)
            {
                Need(
                    document.Species![i] is { Population: null },
                    string.Create(CultureInfo.InvariantCulture, $"/species/{i}/population"),
                    (document.Source?.Cloud?.Ions ?? 1).ToString(CultureInfo.InvariantCulture));
            }

            if (document.Transport?.DensityGrid is null && Region(document) is { } region)
            {
                foreach (var (side, mm) in region)
                {
                    needed.Add((Named(DensityGrid) + "/" + side, Millimeters(mm)));
                }

                needed.Add((Named(DensityGrid) + "/intervalsX", CellsAlong.ToString(CultureInfo.InvariantCulture)));
                needed.Add((Named(DensityGrid) + "/intervalsY", CellsAcross.ToString(CultureInfo.InvariantCulture)));

                // A packet of no width is one cell of the mesh, and its width at the detector would be the mesh's.
                if (document.Source is { Recorded: null } source && Nothing(source.Cloud?.TransverseSpread) && Nothing(source.Cloud?.LongitudinalSpread))
                {
                    var sides = region.ToDictionary(r => r.Side, r => r.Mm, StringComparer.Ordinal);

                    needed.Add(("source/cloud/transverseSpread", Round(4.0 * (sides["maxY"] - sides["minY"]) / CellsAcross)));
                    needed.Add(("source/cloud/longitudinalSpread", Round(6.0 * (sides["maxX"] - sides["minX"]) / CellsAlong)));
                }
            }

            if (document.Transport?.DensityStep is null)
            {
                needed.Add((Named(DensityScheme), "implicit"));
                needed.Add((Named(DensityGain), "64"));
            }
        }

        if (path == Mode && value != Density)
        {
            Need(document.Transport?.SpaceCharge == "meanField" && !PhaseModes(document).Contains(Density), SpaceCharge, None);

            // Refused where nothing follows a density: how it is stepped, and ions that go on arriving.
            var none = !PhaseModes(document).Contains(Density);

            Need(document.Transport?.DensityStep is not null && none, "/transport/densityStep", None);
            Need(document.Source?.Cloud?.Rate is not null && none, "/source/cloud/rate", None);

            for (var i = 0; i < (document.Species?.Count ?? 0); i++)
            {
                Need(document.Species![i] is { Rate: not null } && none, string.Create(CultureInfo.InvariantCulture, $"/species/{i}/rate"), None);
            }
        }

        if (path == DensityScheme)
        {
            Need(value == "implicit" && document.Transport?.DensityStep?.Gain is null, DensityGain, "64");
            Need(value == "explicit" && document.Transport?.DensityStep?.Gain is not null, DensityGain, None);
        }

        if (path == GasModel && value is "hardSphere" or "langevin")
        {
            var gas = document.Transport?.Gas;

            Need(gas?.Pressure is null, "/transport/gas/pressure", density ? "1" : value == "langevin" ? "0.001" : "1E-06");
            Need(gas?.Mass is null, GasMass, "28.0134");

            if (value == "hardSphere")
            {
                Need(gas?.CrossSection is null, "/transport/gas/crossSection", "250");
            }
            else
            {
                Need(
                    gas?.Polarizability is null, GasPolarizability,
                    (NamedGas.Of(gas?.Mass is { Expression: null } mass ? InUnit(mass.Value, mass.Unit ?? "Da", "Da") : null) ?? NamedGas.Called("nitrogen")!)
                        .PolarizabilityA3.ToString(CultureInfo.InvariantCulture));
                Need(density && gas?.CrossSection is null && document.Transport?.Mobility is null, "/transport/gas/crossSection", "250");
            }
        }

        // It is the mesh of one method.
        Need(path == SpaceCharge && value != "pic" && document.Transport?.SpaceChargeGrid is not null, SpaceChargeGrid, None);

        if (path == SpaceCharge && value is "direct" or "pic" && document.Species is null && document.Source?.Recorded is null)
        {
            var cloud = document.Source?.Cloud;

            Need((cloud?.Ions ?? 1) < 2, CloudIons, "100");

            if (Nothing(cloud?.TransverseSpread) && Nothing(cloud?.LongitudinalSpread))
            {
                needed.Add(("source/cloud/transverseSpread", "0.5"));
                needed.Add(("source/cloud/longitudinalSpread", "0.5"));
            }
        }

        return needed;

        void Need(bool missing, string what, string start)
        {
            if (missing)
            {
                needed.Add((Named(what), start));
            }
        }

        static string Millimeters(double mm) => mm.ToString("R", CultureInfo.InvariantCulture);

        static string Round(double mm) => double.Parse(mm.ToString("G1", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            .ToString("R", CultureInfo.InvariantCulture);

        static bool Nothing(QuantityValue? q) => q is null || (q.Expression is null && q.Value == 0.0);
    }

    // Fine enough for a packet a few cells wide, and seconds to follow.
    private const int CellsAlong = 256;
    private const int CellsAcross = 64;

    // The cross-section the field is solved over, in millimeters, with the side the detector faces away from moved to it.
    private static List<(string Side, double Mm)>? Region(ModelDocument document)
    {
        if (ModelValidator.Validate(document).Model is not { } model || model.Fields.Select(f => f.Solve).FirstOrDefault(s => s is not null) is not { } solve)
        {
            return null;
        }

        var (normal, at) = (model.DetectorNormal, model.DetectorPoint);
        var sides = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["minX"] = solve.MinX, ["minY"] = solve.MinY, ["maxX"] = solve.MaxX, ["maxY"] = solve.MaxY,
        };

        if (normal.X != 0.0 && normal.Y == 0.0)
        {
            sides[normal.X < 0.0 ? "maxX" : "minX"] = at.X;
        }
        else if (normal.Y != 0.0 && normal.X == 0.0)
        {
            sides[normal.Y < 0.0 ? "maxY" : "minY"] = at.Y;
        }

        // A millimeter written by a person, and not the last bits of one that has been to meters and back. To so many
        // figures and not so many places: the side the detector is on has to be where the detector is, to a part in 1e12.
        return [.. sides.Select(s => (s.Key, double.Parse((s.Value * 1000.0).ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)))];
    }

    // Whether a density can be followed at all: over a cross-section, to a face of it the detector is on, and collected
    // there rather than by an electrode.
    private static bool CanStep(ModelDocument document)
    {
        var flat = (document.Fields ?? []).Select(f => f?.Solve).OfType<SolvedFieldDocument>().ToList();

        return (flat.Count > 0 || document.Transport?.DensityGrid is not null)
            && document.Detector is { Collectors: not { Count: > 0 }, Normal.Value: [var x, var y, 0.0] }
            && (y == 0.0 ? x != 0.0 : x == 0.0 && !flat.Any(s => s.Symmetry == "cylindrical"));
    }

    // How each part of a run follows the ions. A phase may say its own.
    private static HashSet<string> Modes(ModelDocument document) => [document.Transport?.Mode ?? "trajectory", .. PhaseModes(document)];

    private static IEnumerable<string> PhaseModes(ModelDocument document) =>
        (document.Sequence ?? [])
            .Concat((document.Fields ?? []).SelectMany(f => (f?.Solve?.Stages ?? []).Concat(f?.Solve3d?.Stages ?? [])))
            .Select(s => s?.Mode).OfType<string>();

    /// <summary>The settings that take one document to another, as far as there are any.</summary>
    /// <param name="before">The document as it was.</param>
    /// <param name="after">The document as it became.</param>
    /// <returns>Each that differs, with what sets it, in an order that can be applied. Whether nothing else differs is the caller's to ask.</returns>
    internal static IReadOnlyList<(string Name, string Value)> Between(string before, string after)
    {
        var (was, now) = (ModelJson.Parse(before), ModelJson.Parse(after));
        var (from, to) = (Node(was), Node(now));

        var sets = Blocks
            .Concat(Enumerable.Range(0, was.Species?.Count ?? 0).Select(i => string.Create(CultureInfo.InvariantCulture, $"/species/{i}/rate")))
            .Where(b => Find(from, b) is not null && Find(to, b) is null)
            .Select(b => (Name: b, Value: None))
            .ToList();

        // One inside another goes with it.
        sets.RemoveAll(s => sets.Exists(o => s.Name.StartsWith(o.Name + "/", StringComparison.Ordinal)));

        // Listed for the document as it becomes: a gas chosen has a pressure, and one taken out has none.
        foreach (var definition in Definitions(now))
        {
            // Taken out whole, and setting anything in it would put it back.
            if (sets.Any(s => s.Value == None && definition.Path.StartsWith(s.Name + "/", StringComparison.Ordinal)))
            {
                continue;
            }

            var then = Read(to, definition, resolved: null);
            var had = Read(from, definition, resolved: null);

            // A component that was a bare zero in a formula is set by giving it a parameter of its own.
            var value = then.Expression is { } formula && now.Parameters?.GetValueOrDefault(formula)?.Value is { } own
                && had.Editable && definition.Kind == Kind.Component
                    ? own
                    : then.Value;

            if (had.Declared && !then.Declared && definition.Optional && had.Editable)
            {
                sets.Add((definition.Path, None));
            }
            else if (then.Choice is { } word ? word != had.Choice : value is not null && value != had.Value && had.Editable)
            {
                sets.Add((definition.Path, then.Choice ?? value!.Value.ToString("R", CultureInfo.InvariantCulture)));
            }
        }

        // And what the choice made took the meaning from, which is listed for the document as it was.
        var listed = Definitions(now).Select(d => d.Path).ToHashSet(StringComparer.Ordinal);

        foreach (var gone in Definitions(was).Where(d => d is { Optional: true, Kind: not Kind.Component } && !listed.Contains(d.Path)))
        {
            if (Read(from, gone, resolved: null) is { Declared: true, Editable: true } && Find(to, gone.Path) is null
                && !sets.Any(s => s.Value == None && gone.Path.StartsWith(s.Name + "/", StringComparison.Ordinal)))
            {
                sets.Add((gone.Path, None));
            }
        }

        return [.. sets.Select(s => (Named(s.Name), s.Value))];
    }

    private static IEnumerable<Definition> Definitions(ModelDocument document) => InstrumentSettings(document).Concat(FieldSettings(document)).Concat(PhaseSettings(document));

    private static IEnumerable<Definition> InstrumentSettings(ModelDocument document)
    {
        if (document.Species is { Count: > 0 } species)
        {
            for (var i = 0; i < species.Count; i++)
            {
                var at = string.Create(CultureInfo.InvariantCulture, $"/species/{i}");
                var name = string.IsNullOrWhiteSpace(species[i]?.Name)
                    ? string.Create(CultureInfo.InvariantCulture, $"ion {i + 1}")
                    : species[i].Name!;

                foreach (var one in Species(at, name, species[i]?.Mobility is not null))
                {
                    yield return one;
                }
            }
        }
        else
        {
            foreach (var one in Ion("/ion", string.Empty))
            {
                yield return one;
            }
        }

        // Ions read from a file have the places and speeds they were recorded with.
        if (document.Source is { Recorded: null })
        {
            yield return new("/source/accelerationPotential", Ions, "accelerating voltage", Kind.Quantity, "V", 0,
                "The voltage the ions were accelerated through before they start: 1000 V gives a singly charged ion 1000 eV. "
                + "Zero starts them at rest.") { Optional = false };

            foreach (var axis in Axes)
            {
                yield return new($"/source/position/{axis}", Ions, "start " + axis, Kind.Component, "mm", null,
                    $"Where the ions start, along {axis}.") { Optional = false };
            }

            if (document.Source.Direction is not null)
            {
                foreach (var axis in Axes)
                {
                    yield return new($"/source/direction/{axis}", Ions, "heading " + axis, Kind.Component, "1", null,
                        $"How much of the way the ions set off is along {axis}. Only the three together count: 1, 0, 0 is along x, "
                        + "and 1, 1, 0 is halfway between x and y.") { Optional = false };
                }
            }

            yield return new(CloudIons, Ions, "ions flown", Kind.Whole, "1", 1,
                "How many ions are flown. More give a smoother peak and a surer transmission, and take longer.")
                { Minimum = 1, Optional = false };
            yield return new("/source/cloud/population", Ions, "ions in the packet", Kind.Whole, "1", null,
                "How many ions the packet really holds, for how hard they push on each other. Left out, it is the number flown.")
                { Minimum = 1 };
            yield return new("/source/cloud/temperature", Ions, "ion temperature", Kind.Quantity, "K", 0,
                "The temperature of the ions as they start, which gives each a random speed in every direction.") { Minimum = 0 };
            yield return new("/source/cloud/transverseSpread", Ions, "beam width", Kind.Quantity, "mm", 0,
                "How widely the starting places are scattered across the beam (one standard deviation).") { Minimum = 0 };
            yield return new("/source/cloud/longitudinalSpread", Ions, "packet length", Kind.Quantity, "mm", 0,
                "How widely the starting places are scattered along the beam (one standard deviation).") { Minimum = 0 };
            yield return new("/source/cloud/divergence", Ions, "beam angle", Kind.Quantity, "deg", 0,
                "The half-angle of the cone the ions' directions fill.") { Minimum = 0 };
            yield return new("/source/cloud/energyFractionSpread", Ions, "energy spread", Kind.Ratio, "1", 0,
                "How widely the ions' energies are scattered, as a fraction of the energy: 0.01 is one percent (one standard deviation).")
                { Minimum = 0, Optional = false, Reads = "part of the energy: 0.01 is 1 %" };
            yield return new("/source/energyFraction", Ions, "energy offset", Kind.Ratio, "1", 0,
                "How far the ions' energy is from what the accelerating voltage gives, as a fraction of it: 0.03 is three percent more, and -0.03 three "
                + "percent less.") { Optional = false, Reads = "part of the energy: 0.03 is 3 % more" };

            // One ion is flown from the middle and at zero, and nothing of it is drawn.
            if (document.Source.Cloud is { Ions: > 1 })
            {
                yield return new("/source/cloud/birthWindow", Ions, "ions start over", Kind.Quantity, "us", 0,
                    "How long the ions go on starting for, each at a moment of its own in it, as through a gate left open. Zero starts them together. For ions in "
                    + "RF, one period of it has them meet every part of the cycle.") { Minimum = 0 };
                yield return new("/source/cloud/seed", Ions, "random draw", Kind.Whole, "1", 1,
                    "Which set of random starting places and speeds the ions have. The same number gives the same ions each time; another shows how much of an "
                    + "answer is the luck of the draw.") { Optional = false };
            }
        }

        if (document.Source?.Recorded is { } recorded)
        {
            if (recorded.Position is not null)
            {
                foreach (var axis in Axes)
                {
                    yield return new($"/source/recorded/position/{axis}", Ions, "start " + axis, Kind.Component, "mm", null,
                        $"Where the point the recorded ions are turned about is put, along {axis}. It is their middle, unless the file names another.") { Optional = false };
                }
            }

            for (var i = 0; i < (recorded.Rotate?.Count ?? 0); i++)
            {
                yield return new($"/source/recorded/rotate/{i}/halfTurns", Ions, $"ions turned about {recorded.Rotate![i].About}", Kind.Quantity, "1", null,
                    "How far the recorded ions and the way they move are turned about the point that is put at their start, in half turns: 0.5 is 90 degrees.") { Optional = false, Reads = "half turns: 0.5 is 90 degrees" };
            }

            yield return new("/source/recorded/population", Ions, "ions in the packet", Kind.Whole, "1", null,
                "How many ions the packet really holds, for how hard they push on each other. Left out, it is the number recorded.")
                { Minimum = 1 };
            yield return new("/source/recorded/timeZero", Ions, "clock starts at", Kind.Quantity, "us", null,
                "The instant of the recording this model counts its time from. Left out, it is when the first of the ions was recorded.");
        }

        yield return new(GasModel, Gas, "gas", Kind.Word, "1", null,
            "How ions meet the gas: none has no gas; hardSphere is for thin gas, below about 1e-5 mbar, where a collision is rare; "
            + "langevin is for about 1e-5 to 1e-2 mbar, where an ion draws the molecule to it.")
            { Choices = [None, "hardSphere", "langevin"] };

        var modes = Modes(document);

        // A model a density cannot be followed in has the one way.
        if (document.Transport is not null && (modes.Contains(Density) || CanStep(document)))
        {
            yield return new(Mode, Gas, "what is followed", Kind.Word, "1", null,
                "trajectory flies each ion, which is right in vacuum and in thin gas, below about 1e-2 mbar; diffusion follows how densely the ions "
                + "are spread, which is right above that, where an ion meets the gas too often to have a path.")
                { Choices = ["trajectory", Density] };
        }

        if (document.Transport?.Gas is { Model: not None } gas)
        {
            yield return new("/transport/gas/pressure", Gas, "gas pressure", Kind.Quantity, "mbar", null,
                "The pressure of the gas.") { Minimum = 0, Optional = false };
            yield return new("/transport/gas/temperature", Gas, "gas temperature", Kind.Quantity, "K", 300,
                "The temperature of the gas.") { Minimum = 0 };
            yield return new(GasMass, Gas, "gas molecule mass", Kind.Quantity, "Da", null,
                "The mass of one molecule of the gas: nitrogen 28.0134, helium 4.0026, argon 39.948. The name of a gas is taken for it.")
                { Minimum = 0, Optional = false, Reads = GasReads(gas.Mass) };

            if (gas.Model == "hardSphere" || gas.CrossSection is not null || modes.Contains(Density))
            {
                yield return new("/transport/gas/crossSection", Gas, "collision cross section", Kind.Quantity, "Å^2", null,
                    "How large a target the ion is to the gas. A measured collision cross section is entered as it is.") { Minimum = 0 };
            }

            if (gas.Model == "langevin" || gas.Polarizability is not null)
            {
                yield return new(GasPolarizability, Gas, "gas polarizability", Kind.Quantity, "Å^3", null,
                    "How easily an ion draws a molecule of the gas to it: nitrogen 1.74, helium 0.205, argon 1.64.") { Minimum = 0 };
            }

            if (modes.Contains("trajectory"))
            {
                yield return new("/transport/gas/seed", Gas, "random collisions", Kind.Whole, "1", 20_240_101,
                    "Which set of random collisions the ions meet. The same number gives the same collisions each time; another shows how much of an answer is "
                    + "chance.") { Optional = false };
            }
        }

        // What a density is moved by. Left out, it is worked out from the gas's cross section.
        if (document.Species is null && (document.Transport?.Mobility is not null || document.Transport?.Mode == "diffusion"))
        {
            foreach (var one in Mobility("/transport", string.Empty, document.Transport.Mobility is not null))
            {
                yield return one;
            }
        }

        // A velocity read from a file is the one used, so one typed beside it would do nothing.
        if (document.Transport?.Gas is { Model: not None, VelocityField: null })
        {
            foreach (var axis in Axes)
            {
                yield return new($"{DriftVelocity}/{axis}", Gas, "gas flow " + axis, Kind.Component, "m/s", 0,
                    $"How fast the gas itself moves along {axis}, everywhere alike. Left alone, it stands still.") { Optional = false };
            }
        }

        if (document.Detector is { PlanePoint: not null })
        {
            foreach (var axis in Axes)
            {
                yield return new($"/detector/planePoint/{axis}", Flight, "detector " + axis, Kind.Component, "mm", null,
                    $"A point on the detector's plane, along {axis}.") { Optional = false };
            }

            if (document.Detector.Normal is not null)
            {
                foreach (var axis in Axes)
                {
                    yield return new($"/detector/normal/{axis}", Flight, "detector faces " + axis, Kind.Component, "1", null,
                        $"How much of the way the detector faces is along {axis}. It faces the ions, so one at the far end of x faces -1, 0, 0.")
                        { Optional = false };
                }
            }

            yield return new("/detector/radius", Flight, "detector radius", Kind.Quantity, "mm", null,
                "How far from its middle the detector reaches. Left out, it has no edge.") { Minimum = 0 };
        }

        foreach (var (plane, i) in (document.Record?.Planes ?? []).Select((plane, i) => (plane, i)))
        {
            if (plane is null)
            {
                continue;
            }

            var called = string.IsNullOrWhiteSpace(plane.Name) ? string.Create(CultureInfo.InvariantCulture, $"plane {i + 1}") : plane.Name;

            foreach (var setting in RecordingPlane(string.Create(CultureInfo.InvariantCulture, $"/record/planes/{i}"), called))
            {
                yield return setting;
            }
        }

        if (document.Transport is null)
        {
            yield break;
        }

        if (document.Transport.DensityGrid is not null || modes.Contains(Density))
        {
            foreach (var (side, which) in new[] { ("minX", "from x"), ("maxX", "to x"), ("minY", "from y"), ("maxY", "to y") })
            {
                yield return new($"{DensityGrid}/{side}", Flight, "density " + which, Kind.Quantity, "mm", null,
                    "One side of the region the density is followed in. The side the ions are collected at has to be where the detector is.")
                    { Optional = false };
            }

            foreach (var (axis, start) in new[] { ("X", 128), ("Y", 64) })
            {
                yield return new($"{DensityGrid}/intervals{axis}", Flight, "density cells along " + axis.ToLowerInvariant(), Kind.Whole, "1", start,
                    "How many cells the region is divided into, rounded up to 4, 8, 16 and so on. More are more exact and slower.")
                    { Minimum = 4, Optional = false };
            }

            yield return new(DensityScheme, Flight, "density steps", Kind.Word, "1", null,
                "explicit takes the short steps that are safe by themselves; implicit takes longer ones, which is many times quicker where a strong "
                + "field would make the short ones very short.") { Choices = ["explicit", "implicit"], Word = "explicit", Optional = false };

            if (document.Transport.DensityStep is { } step && (step.Scheme == "implicit" || step.Gain is not null))
            {
                yield return new(DensityGain, Flight, "density step length", Kind.Number, "1", null,
                    "How many of the short steps one long one stands for. The error grows with it: about 0.1 percent at 64 and 0.4 at 256 on the shipped "
                    + "ion funnel.") { Minimum = 1, Reads = "times the short step" };
            }
        }

        yield return new("/transport/maximumFlightTime", Flight, "longest flight", Kind.Quantity, "us", null,
            "How long an ion is followed. One still flying then is counted as not having arrived.") { Minimum = 0, Optional = false };
        yield return new(SpaceCharge, Flight, "ions push on each other", Kind.Word, "1", null,
            "none flies each ion as though alone; direct adds up every pair, and takes four times as long for twice the ions; "
            + "pic is the quicker way for a thousand ions or more. For a density it is meanField, the push of the whole on each part.")
            {
                // These fly the packet on one clock, and recorded ions each start when they were recorded.
                Choices = [None, .. modes.Contains("trajectory") && document.Source?.Recorded is null ? ["direct", "pic"] : Array.Empty<string>(), .. modes.Contains(Density) ? ["meanField"] : Array.Empty<string>()],
            };
        yield return new("/transport/relativeTolerance", Flight, "accuracy of the flight", Kind.Number, "1", null,
            "The error allowed in each step of a flight, as a fraction. Smaller is more exact and slower.") { Minimum = 0, Optional = false, Reads = "error allowed in a step: smaller is more exact" };
    }

    private static IEnumerable<Definition> RecordingPlane(string at, string called) =>
        Axes.Select(axis => new Definition($"{at}/planePoint/{axis}", Flight, $"position {axis} of {called}", Kind.Component, "mm", null,
                $"A point on the plane, along {axis}. Each ion is recorded as it crosses the plane, and flies on.") { Optional = false })
            .Concat(Axes.Select(axis => new Definition($"{at}/normal/{axis}", Flight, $"way through {called}, {axis}", Kind.Component, "1", null,
                $"How much of the way through the plane is along {axis}. Ions crossing that way are counted apart from those coming back.")
                { Optional = false }));

    private static IEnumerable<Definition> Ion(string at, string of)
    {
        yield return new(at + "/massToCharge", Ions, "m/z" + of, Kind.Quantity, "Da", null,
            "The mass of the ion over its number of charges.") { Minimum = 0, Optional = false };
        yield return new(at + "/chargeNumber", Ions, "charge" + of, Kind.Whole, "1", 1,
            "How many charges the ion carries, less than zero for a negative ion.") { Optional = false };
    }

    private static IEnumerable<Definition> Species(string at, string name, bool mobility)
    {
        foreach (var one in Ion(at, " of " + name))
        {
            yield return one;
        }

        if (mobility)
        {
            foreach (var one in Mobility(at, " of " + name, declared: true))
            {
                yield return one;
            }
        }

        yield return new($"{at}/population", Ions, "number of " + name, Kind.Number, "1", null,
            "How many ions of this kind are in the packet, for how hard they push on each other.") { Minimum = 0 };
    }

    private static IEnumerable<Definition> Mobility(string at, string of, bool declared)
    {
        yield return new(at + "/mobility/zeroField", Gas, "mobility" + of, Kind.Quantity, "m^2/(V s)", null,
            "How fast the ion drifts through the gas for each volt per meter, in a weak field and at the pressure given. It is not the "
            + "reduced mobility of a table, which is for a gas at one atmosphere and 0 C.") { Minimum = 0, Optional = false };

        // How one that is given changes. One worked out from the gas's cross section has nowhere to say it.
        if (declared)
        {
            yield return new(at + "/mobility/alpha", Gas, "mobility change with field" + of, Kind.Number, "1", 0,
                "How the mobility changes as the field is stronger: by this times the square of the field over the gas's density, in townsend. Less than zero for "
                + "one that falls.") { Optional = false };
            yield return new(at + "/mobility/validToTownsend", Gas, "mobility holds up to" + of, Kind.Number, "1", 50,
                "The strongest field over density, in townsend, the mobility was measured at. A run that goes past it says so.") { Minimum = 0, Optional = false, Reads = "in townsend" };
        }
    }

    private static SettingOutline Read(JsonObject root, Definition d, IReadOnlyDictionary<string, Quantity>? resolved)
    {
        var axis = d.Kind == Kind.Component ? Array.IndexOf(Axes, d.Path[^1..]) : -1;
        var node = Find(root, axis < 0 ? d.Path : d.Path[..^2]);
        var unit = (string?)(node as JsonObject)?["unit"] is { Length: > 0 } written ? written : d.Unit;

        double? value = null;
        string? formula = null, word = null;

        switch (node)
        {
            case JsonObject quantity when quantity["expression"] is JsonArray formulas:
                formula = axis >= 0 && axis < formulas.Count ? (string?)formulas[axis] : null;
                break;

            case JsonObject quantity when quantity["expression"] is { } one:
                formula = (string?)one;
                break;

            case JsonObject quantity when axis >= 0:
                value = quantity["value"] is JsonArray places && axis < places.Count ? (double?)places[axis] : null;
                break;

            case JsonObject quantity:
                value = (double?)quantity["value"];
                break;

            case JsonValue bare when d.Kind == Kind.Word:
                word = (string?)bare;
                break;

            case JsonValue bare:
                value = bare.GetValue<double>();
                break;
        }

        // "0" stands for nothing along an axis, whatever the unit, so it is a place somebody can move from.
        if (d.Kind == Kind.Component && ExpressionEvaluator.IsZero(formula))
        {
            (value, formula) = (0.0, null);
        }

        double? si = null;

        if (formula is not null && resolved is not null)
        {
            try
            {
                si = ExpressionEvaluator.Evaluate(formula, resolved, d.Path).SiValue;
            }
            catch (EinzelException)
            {
                // The model does not validate, and says so of this formula itself.
            }
        }

        return new SettingOutline(
            Named(d.Path),
            d.Group,
            d.Label,
            formula is null && d.Kind != Kind.Word ? value ?? d.Default : null,
            d.Kind == Kind.Word ? word ?? d.Word : null,
            d.Choices,
            formula,
            unit,
            si,
            d.Minimum,
            d.Kind == Kind.Whole,
            node is not null,
            formula is null,
            d.Description)
        {
            // One left out can be varied from what a run takes for it, where the block it belongs in is there. A block
            // made to hold it would change the model: a cloud, where there was one ion.
            Maximum = d.Maximum,
            Variable = d.Kind is Kind.Quantity or Kind.Ratio or Kind.Component && formula is null && (value ?? d.Default) is not null
                && (node is not null || Find(root, Block(d)) is not null),
            Reads = d.Reads,
        };
    }

    // What a setting is a member of. A component is of a place, and the place of something.
    private static string Block(Definition d)
    {
        var whole = d.Kind == Kind.Component ? d.Path[..^2] : d.Path;

        return whole[..whole.LastIndexOf('/')];
    }

    /// <summary>What a setting is called, from its name alone.</summary>
    /// <param name="name">The name, such as <c>ion/massToCharge</c>, or a parameter's, which is returned as it is.</param>
    /// <returns>Its label, such as <c>m/z</c>.</returns>
    /// <remarks>From the name and not from the model, for a stored result whose model may have changed since.</remarks>
    public static string LabelOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!Is(name))
        {
            return name;
        }

        var steps = Named(name).Split('/');

        if (steps is ["record", "planes", var plane, ..] && int.TryParse(plane, NumberStyles.None, CultureInfo.InvariantCulture, out var at))
        {
            return RecordingPlane("/record/planes/" + plane, string.Create(CultureInfo.InvariantCulture, $"plane {at + 1}"))
                .FirstOrDefault(d => d.Path == Pointer(name))?.Label ?? name;
        }

        // About which axis is the model's to say, and it is not here.
        if (steps is ["source", "recorded", "rotate", _, "halfTurns"])
        {
            return "turn of the ions";
        }

        return steps is ["species", var which, ..] && int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out var i)
            ? Species("/species/" + which, string.Create(CultureInfo.InvariantCulture, $"ion {i + 1}"), mobility: true)
                .FirstOrDefault(d => d.Path == Pointer(name))?.Label ?? name
            : FieldLabel(name) ?? PhaseLabel(name) ?? Labels.Value.GetValueOrDefault(Pointer(name), name);
    }

    // Of a model with every block there is.
    private static readonly Lazy<Dictionary<string, string>> Labels = new(() => new[]
    {
        """
        {"source": {"direction": {"value": [1, 0, 0]}, "cloud": {"ions": 2}},
         "detector": {"planePoint": {"value": [0, 0, 0], "unit": "mm"}, "normal": {"value": [1, 0, 0]}},
         "fields": [{"solve": {}}],
         "transport": {"mode": "diffusion", "mobility": {}, "densityGrid": {}, "densityStep": {"scheme": "implicit"}, "gas": {"model": "langevin", "crossSection": {"value": 1, "unit": "Å^2"}}},
         "sequence": [{"mode": "trajectory"}]}
        """,
        """{"source": {"recorded": {"position": {"value": [0, 0, 0], "unit": "mm"}}}}""",
    }
        .SelectMany(document => Definitions(ModelJson.Parse(document))).DistinctBy(d => d.Path).ToDictionary(d => d.Path, d => d.Label, StringComparer.Ordinal));

    /// <summary>The model with these of its settings as parameters, which is what a study varies.</summary>
    /// <param name="document">The model.</param>
    /// <param name="names">What the study varies. One with no slash in it is a parameter already.</param>
    /// <returns>The same instrument, with a parameter named by each setting and that setting given by it.</returns>
    /// <exception cref="EinzelException">There is no such setting, or it is not one a study can vary.</exception>
    /// <remarks>
    /// So a sweep, a scan, a search and a boundary each work as they do, and none of them knows a second way to change a
    /// model: bounds, units, overrides and what is reported are a parameter's. The file is not touched.
    /// </remarks>
    internal static ModelDocument Varying(ModelDocument document, IEnumerable<string?> names)
    {
        ArgumentNullException.ThrowIfNull(document);

        List<string> asked = [.. names.OfType<string>().Where(Is).Where(n => document.Parameters?.ContainsKey(n) != true).Distinct(StringComparer.Ordinal)];

        if (asked.Count == 0)
        {
            return document;
        }

        var root = Node(document);
        var definitions = Definitions(document).ToDictionary(d => d.Path, StringComparer.Ordinal);

        if (root["parameters"] is not JsonObject parameters)
        {
            root["parameters"] = parameters = [];
        }

        // The settings as the model gives them, read before any of them is changed.
        var given = asked.ToDictionary(n => n, n => definitions.TryGetValue(Pointer(n), out var d) ? (d, Read(root, d, resolved: null)) : default, StringComparer.Ordinal);

        foreach (var name in asked)
        {
            var (definition, now) = given[name];

            if (definition is null || !now.Variable)
            {
                throw Refused(
                    Pointer(name),
                    definition is null ? "the model has no setting of this name"
                        : now.Expression is { } formula ? $"the model works this out as '{formula}', so its value is the formula's"
                        : "this is not a value along a range, or the model does not give it",
                    now?.Expression is { } from
                        ? "vary one of the parameters in it: " + string.Join(", ", ExpressionEvaluator.References(from))
                        : "it can be varied over " + string.Join(", ", (document.Parameters ?? new Dictionary<string, ParameterDocument>())
                            .Where(p => p.Value.Expression is null).Select(p => p.Key)
                            .Concat(definitions.Values.Select(d => Read(root, d, resolved: null)).Where(s => s.Variable).Select(s => s.Path))));
            }

            if (definition.Kind == Kind.Component)
            {
                Loosen(root, parameters, definition.Path[..^2], definition.Unit);
                ((JsonArray)((JsonObject)Find(root, definition.Path[..^2])!)["expression"]!)[Array.IndexOf(Axes, definition.Path[^1..])] = name;
            }
            else
            {
                Put(root, definition.Path, new JsonObject { ["expression"] = name });
            }

            Declare(parameters, name, now.Value!.Value, now.Unit, definition);
        }

        return ModelJson.Parse(root.ToJsonString());
    }

    // A place given as three numbers, as three formulas: each number a parameter of its own.
    private static void Loosen(JsonObject root, JsonObject parameters, string path, string ofNone)
    {
        // One left out is nothing along each axis, in the unit it would be listed in.
        var place = Find(root, path) as JsonObject ?? new JsonObject { ["unit"] = ofNone };

        if (place["expression"] is not null)
        {
            return;
        }

        // A direction has no unit, and a length always says its own.
        var unit = (string?)place["unit"] ?? "1";
        var formulas = new JsonArray();

        for (var axis = 0; axis < Axes.Length; axis++)
        {
            var name = Named(path) + "/" + Axes[axis];

            formulas.Add(name);
            Declare(parameters, name, (double?)place["value"]?[axis] ?? 0.0, unit, null);
        }

        Put(root, path, new JsonObject { ["expression"] = formulas });
    }

    private static void Declare(JsonObject parameters, string name, double value, string unit, Definition? definition)
    {
        var declared = new JsonObject { ["value"] = value, ["unit"] = unit };

        if (definition is not null)
        {
            declared["description"] = definition.Description;
        }

        if (definition?.Minimum is { } least)
        {
            declared["minimum"] = least;
        }

        if (definition?.Maximum is { } most)
        {
            declared["maximum"] = most;
        }

        parameters[name] = declared;
    }

    /// <summary>Moves a place along one axis, keeping the formulas of the others.</summary>
    /// <remarks>
    /// Three numbers have one unit and one of them is replaced. Three formulas have none, and a bare number in one
    /// is not a length, so the component is given a parameter of its own - which is what a person would write, and is
    /// listed with the others from then on.
    /// </remarks>
    private static void PutComponent(JsonObject root, Definition d, SettingOutline now, double number)
    {
        var axis = Array.IndexOf(Axes, d.Path[^1..]);

        if (Find(root, d.Path[..^2]) is not JsonObject place)
        {
            // What a run does where the model says nothing needs no vector of nothing to say so.
            if (number == 0.0)
            {
                return;
            }

            Put(root, d.Path[..^2], place = new JsonObject { ["value"] = new JsonArray(0.0, 0.0, 0.0), ["unit"] = now.Unit });
        }

        // Fewer than three do not validate, and one more being set is how they come to be three.
        var given = place["expression"] as JsonArray ?? place["value"] as JsonArray;

        if (given is null)
        {
            place["value"] = given = [];
        }

        while (given.Count <= axis)
        {
            given.Add(place["expression"] is JsonArray ? "0" : (JsonNode)0.0);
        }

        if (place["expression"] is not JsonArray formulas)
        {
            given[axis] = number;
            return;
        }

        if (number == 0.0)
        {
            formulas[axis] = "0";
            return;
        }

        if (root["parameters"] is not JsonObject parameters)
        {
            root["parameters"] = parameters = [];
        }

        var stem = d.Path[..^2] switch
        {
            "/detector/planePoint" => "detector",
            "/detector/normal" => "detectorFaces",
            "/source/direction" => "heading",
            "/source/position" => "source",
            var other => other[(other.LastIndexOf('/') + 1)..],
        } + d.Path[^1..].ToUpperInvariant();
        var name = stem;

        for (var n = 2; parameters.ContainsKey(name); n++)
        {
            name = stem + n.ToString(CultureInfo.InvariantCulture);
        }

        parameters[name] = new JsonObject
        {
            ["value"] = number,
            ["unit"] = now.Unit,
            ["description"] = d.Description,
        };
        formulas[axis] = name;
    }

    private static JsonObject Node(ModelDocument document) => JsonNode.Parse(ModelJson.Write(document))!.AsObject();

    // Read and written once more, so an edit here is laid out as one made to a parameter is.
    private static string Text(JsonObject root) => ModelJson.Write(ModelJson.Parse(root.ToJsonString()));

    private static JsonNode? Find(JsonNode root, string path)
    {
        JsonNode? at = root;

        foreach (var step in path.Split('/')[1..])
        {
            at = at switch
            {
                JsonObject members => members[step],
                JsonArray items when int.TryParse(step, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < items.Count => items[i],
                _ => null,
            };
        }

        return at;
    }

    private static void Put(JsonObject root, string path, JsonNode? value)
    {
        var steps = path.Split('/')[1..];
        JsonNode at = root;

        foreach (var step in steps[..^1])
        {
            if (at is JsonArray items)
            {
                at = items[int.Parse(step, CultureInfo.InvariantCulture)]!;
                continue;
            }

            if (at[step] is null)
            {
                at[step] = new JsonObject();
            }

            at = at[step]!;
        }

        at[steps[^1]] = value;
    }

    private static void Remove(JsonObject root, string path)
    {
        var cut = path.LastIndexOf('/');

        if ((cut == 0 ? root : Find(root, path[..cut])) is JsonObject holder)
        {
            holder.Remove(path[(cut + 1)..]);
        }
    }

    private static string In(string unit) => unit == "1" ? string.Empty : $", in {unit}";

    private static EinzelException Refused(string path, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.SchemaInvalid,
        Path = path,
        Constraint = constraint,
        Suggestion = suggestion,
    });
}
