using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Numerics;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>What about a gas a file gives from place to place.</summary>
public enum GasField
{
    /// <summary>How fast the gas moves, and which way.</summary>
    Flow,

    /// <summary>Its pressure.</summary>
    Pressure,
}

/// <summary>A file copied to beside the model that reads it.</summary>
/// <param name="From">Where it is.</param>
/// <param name="To">Where it goes.</param>
public sealed record GasFileCopy(string From, string To);

/// <summary>What a change to the files a gas is read from would do, or did.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="Field">flow or pressure.</param>
/// <param name="File">The file, as the model names it, or null where it was taken out.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed, a line each.</param>
/// <param name="Notes">What to know about the file that is not wrong with it.</param>
/// <param name="Errors">Why it was not applied, or what was wrong with the model before it.</param>
public sealed record GasFieldOutcome(
    string ModelPath, string Field, string? File, bool Applied,
    IReadOnlyList<string> Changed, IReadOnlyList<string> Notes, IReadOnlyList<EinzelError> Errors)
{
    /// <summary>The file that has to be copied for the model to find it, and where to, or null where it is read from where it is.</summary>
    public GasFileCopy? Copy { get; init; }
}

/// <summary>
/// Gives a gas a flow or a pressure from a file, and takes it out again: <c>einzel gas</c>, and the window's Gas settings.
/// </summary>
/// <remarks>
/// The model names the file and validating it does not open one, so a file that cannot be used was found out by the next
/// run. It is read here first, and is refused with the model as it was.
/// </remarks>
public static class GasFieldCommand
{
    /// <summary>The arrays of a file that could be this field: three numbers at a place for a flow, one for a pressure.</summary>
    /// <param name="field">Which field.</param>
    /// <param name="file">The file.</param>
    /// <returns>Their names, in the order written.</returns>
    public static IReadOnlyList<string> Arrays(GasField field, string file) => Candidates(field, Text(file));

    /// <summary>The file a model reads a field from.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="field">Which field.</param>
    /// <returns>The file as the model names it, the array and the unit, or null where it reads none.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static (string File, string? Array, string? Unit)? Of(string modelPath, GasField field)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var gas = ModelJson.Parse(File.ReadAllText(modelPath)).Transport?.Gas;

        return field == GasField.Flow
            ? gas?.VelocityField is { Path: { } flow } velocity ? (flow, velocity.Array, null) : null
            : gas?.PressureField is { Path: { } graded } pressure ? (graded, pressure.Array, pressure.Unit) : null;
    }

    /// <summary>Whether a model has a gas for a field to be of.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>Whether it has.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static bool HasGas(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        return ModelJson.Parse(File.ReadAllText(modelPath)).Transport?.Gas is { Model: not (null or "none") };
    }

    /// <summary>Whether a model gives its gas one velocity everywhere, which a flow from a file takes the place of.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>Whether it does. A velocity of nothing is a gas that stands still.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static bool Moves(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        return Moves(ModelJson.Parse(File.ReadAllText(modelPath)));
    }

    /// <summary>Whether a file is where a model's project does not reach, so that it has to be copied to go with it.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="file">The file.</param>
    /// <returns>Whether it is outside.</returns>
    public static bool Outside(string modelPath, string file)
    {
        var from = Path.GetRelativePath(PlotCommand.ProjectOf(Path.GetFullPath(modelPath)).Root, Path.GetFullPath(file));

        return Path.IsPathRooted(from) || from.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Has a model read a field from a file.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="field">Which field.</param>
    /// <param name="file">The file, VTK ImageData written as text.</param>
    /// <param name="array">Which of its arrays, or null where only one could be meant.</param>
    /// <param name="unit">What a pressure's numbers are in. A flow's are meters per second.</param>
    /// <param name="copy">Whether a file outside the project is copied to beside the model.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written or copied: <see cref="Beside"/> is what has to be.</returns>
    /// <exception cref="EinzelException">The model has no gas, or the file is not one this can be read from.</exception>
    public static (string Text, GasFieldOutcome Outcome) Import(
        string modelPath, GasField field, string file, string? array = null, string? unit = null, bool copy = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        if (string.IsNullOrWhiteSpace(file))
        {
            throw Refused("file", "a file has a name", "say which file");
        }

        var path = Path.GetFullPath(modelPath);
        var from = Path.GetFullPath(file);
        var document = ModelJson.Parse(File.ReadAllText(path));

        if (document.Transport?.Gas is not { Model: not (null or "none") })
        {
            throw Refused("/transport/gas", "the model has no gas for this to be of", "give it one: 'einzel outline <model.json> --set transport/gas/model=hardSphere', with its pressure and molecule");
        }

        var pressure = field == GasField.Pressure;

        // Said and never supposed: a file of millibars read as pascals is a gas a hundred times too thin, and nothing looks wrong.
        if (pressure && string.IsNullOrWhiteSpace(unit))
        {
            throw Refused("unit", "a file of pressures does not say what its numbers are in", "say Pa, mbar or Torr");
        }

        var text = Text(from);
        var candidates = Candidates(field, text);

        if (array is not null && ImageDataText.Arrays(text) is { Count: > 0 } all && all.All(a => a.Name != array))
        {
            throw Refused("array", $"the file has no array named '{array}'", "it has " + string.Join(", ", all.Select(a => a.Name)));
        }

        array ??= candidates switch
        {
            [var only] => only,
            [] when ImageDataText.Arrays(text) is { Count: > 0 } others => throw Refused(
                "file",
                pressure ? "none of the file's arrays has one number at each place, as a pressure does" : "none of the file's arrays has three numbers at each place, as a velocity does",
                "it has " + string.Join(", ", others.Select(o => string.Create(CultureInfo.InvariantCulture, $"{o.Name} ({o.Components})")))),
            [] => null,
            _ => throw Refused("array", $"the file has {candidates.Count} arrays this could be", "say which: " + string.Join(", ", candidates)),
        };

        var outside = Outside(path, from);
        var at = outside && copy ? Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileName(from)) : from;

        var there = at != from && File.Exists(at);

        if (there && !File.ReadAllBytes(at).AsSpan().SequenceEqual(File.ReadAllBytes(from)))
        {
            throw Refused("copy", $"there is another file called {Path.GetFileName(at)} beside the model, and this would replace it", "give one of them another name");
        }

        var named = Path.GetRelativePath(Path.GetDirectoryName(path)!, at).Replace(Path.DirectorySeparatorChar, '/');

        if (Path.IsPathRooted(named))
        {
            throw Refused("file", $"{from} is on another drive from the model, which can only name a file by the way to it", "add --copy, which puts it beside the model");
        }

        var root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();
        var block = new JsonObject { ["path"] = named };

        if (array is not null)
        {
            block["array"] = array;
        }

        if (pressure)
        {
            block["unit"] = unit;
        }

        root["transport"]!["gas"]![pressure ? "pressureField" : "velocityField"] = block;

        var changed = new List<string> { Read(field, named, text, array, unit) };
        var notes = new List<string>();

        // The document keeps both, and a run uses the file.
        if (!pressure && Moves(document))
        {
            changed.Add("the one velocity the model gives the gas everywhere is not used while the flow is read from a file");
        }

        if (at != from && !there)
        {
            changed.Add($"copied {Path.GetFileName(from)} to beside the model");
        }
        else if (at == from && outside)
        {
            notes.Add($"{named} is outside the project, which cannot be moved without it; --copy puts it beside the model");
        }

        var (after, outcome) = Finish(path, document, root, field, named, changed, notes, from);

        return (after, outcome with { Copy = outcome.Applied && at != from && !there ? new GasFileCopy(from, at) : null });
    }

    /// <summary>Has a model's gas be the same everywhere again.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="field">Which field is taken out. The file stays.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The model reads no such field.</exception>
    public static (string Text, GasFieldOutcome Outcome) Remove(string modelPath, GasField field)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var path = Path.GetFullPath(modelPath);

        if (Of(path, field) is not { } was)
        {
            throw Refused("remove", $"the model reads no {Word(field)} from a file", "there is nothing to take out");
        }

        var document = ModelJson.Parse(File.ReadAllText(path));
        var root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();

        root["transport"]!["gas"]!.AsObject().Remove(field == GasField.Pressure ? "pressureField" : "velocityField");

        return Finish(path, document, root, field, null, [$"the {Word(field)} of the gas is no longer read from {was.File}"], [], null);
    }

    /// <summary>The file a change copies, to be written with the model so that neither is there without the other.</summary>
    /// <param name="outcome">The change.</param>
    /// <returns>Where it goes and what is in it, as <see cref="ArtifactFiles"/> takes them, or nothing where nothing is copied.</returns>
    public static IReadOnlyList<(string? Flag, string Path, byte[] Content)> Beside(GasFieldOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        return outcome is { Applied: true, Copy: { } copy } ? [(null, copy.To, File.ReadAllBytes(copy.From))] : [];
    }

    /// <summary>Puts the file a change copies where the model will look for it, for a caller that writes the model another way.</summary>
    /// <param name="outcome">The change.</param>
    /// <exception cref="EinzelException">It could not be written.</exception>
    public static void Place(GasFieldOutcome outcome)
    {
        if (Beside(outcome) is { Count: > 0 } files)
        {
            ArtifactFiles.WriteAll(files);
        }
    }

    /// <summary>Takes away the file <see cref="Place"/> put there, where the change was not made after all.</summary>
    /// <param name="outcome">The change.</param>
    public static void TakeBack(GasFieldOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        // Copied only to where there was no file, so what is there is the copy.
        if (outcome is { Applied: true, Copy: { } copy })
        {
            File.Delete(copy.To);
        }
    }

    private static bool Moves(ModelDocument document) =>
        document.Transport?.Gas?.DriftVelocity is { } drift && (drift.Expression is not null || drift.Value.Any(v => v != 0.0));

    private static string Word(GasField field) => field == GasField.Pressure ? "pressure" : "flow";

    private static IReadOnlyList<string> Candidates(GasField field, string text) =>
        [.. ImageDataText.Arrays(text).Where(a => a.Components == (field == GasField.Pressure ? 1 : 3)).Select(a => a.Name)];

    private static string Text(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return File.Exists(file)
            ? File.ReadAllText(file)
            : throw Refused("file", $"there is no file at {Path.GetFullPath(file)}", "check the name");
    }

    // The place and the numbers, which are how a box in millimeters taken for meters is seen.
    private static string Read(GasField field, string named, string text, string? array, string? unit)
    {
        var read = ImageDataText.Read(text, array, FlagPath.Of("file"));

        if (read.Components != (field == GasField.Pressure ? 1 : 3))
        {
            throw Refused("array", $"'{read.Name}' has {read.Components} numbers at each place, and a {Word(field)} has {(field == GasField.Pressure ? "one" : "three")}", "name another array");
        }

        double least = double.PositiveInfinity, most = double.NegativeInfinity;

        for (var i = 0; i < read.Values.Length; i += read.Components)
        {
            var size = read.Components == 1
                ? read.Values[i]
                : Math.Sqrt((read.Values[i] * read.Values[i]) + (read.Values[i + 1] * read.Values[i + 1]) + (read.Values[i + 2] * read.Values[i + 2]));

            (least, most) = (Math.Min(least, size), Math.Max(most, size));
        }

        var sides = new[]
        {
            Side("x", read.OriginSi.X, read.SpacingSi.X, read.CountX),
            Side("y", read.OriginSi.Y, read.SpacingSi.Y, read.CountY),
            Side("z", read.OriginSi.Z, read.SpacingSi.Z, read.CountZ),
        };

        return string.Create(
            CultureInfo.InvariantCulture,
            $"the {Word(field)} of the gas is {read.Name} in {named}: {least:G4} to {most:G4} {(field == GasField.Pressure ? unit : "m/s")}, over {string.Join(", ", sides.Where(s => s is not null))}");

        static string? Side(string axis, double origin, double spacing, int count) => count < 2
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{axis} {origin * 1000.0:G4} to {(origin + (spacing * (count - 1))) * 1000.0:G4} mm");
    }

    private static (string Text, GasFieldOutcome Outcome) Finish(
        string path, ModelDocument before, JsonObject root, GasField field, string? named,
        IReadOnlyList<string> changed, IReadOnlyList<string> notes, string? from)
    {
        var folder = Path.GetDirectoryName(path)!;
        var document = ModelJson.Parse(root.ToJsonString());
        var after = ModelValidator.Validate(document, null, folder);
        var applied = after.IsValid || !ModelValidator.Validate(before, null, folder).IsValid;

        // What a run does with it, which refuses a pressure below nothing.
        if (from is not null && after.Model?.Gas is { } gas)
        {
            _ = field == GasField.Pressure
                ? (object?)GasFlowImport.LoadDensity(gas with { PressureFieldPath = from }, folder)
                : GasFlowImport.Load(gas with { VelocityFieldPath = from }, folder);
        }

        return (ModelJson.Write(document), new GasFieldOutcome(path, Word(field), named, applied, applied ? changed : [], applied ? notes : [], after.Errors));
    }

    private static EinzelException Refused(string flag, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = flag.StartsWith('/') ? flag : FlagPath.Of(flag),
        Constraint = constraint,
        Suggestion = suggestion,
    });
}
