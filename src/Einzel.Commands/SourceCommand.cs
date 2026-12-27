using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>Ions a run recorded crossing one plane one way, which a model could start from.</summary>
/// <param name="File">The crossings table.</param>
/// <param name="Plane">The plane they were recorded at.</param>
/// <param name="Way"><c>through</c> it, or <c>back</c>.</param>
/// <param name="Ions">How many ions.</param>
/// <param name="Said">That, in words.</param>
public sealed record RecordedChoice(string File, string Plane, string Way, int Ions, string Said);

/// <summary>What recorded ions a model could start from.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="From">What it starts from now, in words, or null where its source is described.</param>
/// <param name="Choices">What the project's results hold.</param>
/// <param name="Unread">The tables that did not read, each with the reason.</param>
public sealed record SourceListOutcome(string ModelPath, string? From, IReadOnlyList<RecordedChoice> Choices, IReadOnlyList<string> Unread);

/// <summary>What a change to where a model's ions come from would do, or did.</summary>
/// <param name="ModelPath">The model document.</param>
/// <param name="Action">from or reset.</param>
/// <param name="Applied">Whether the change can stand. False where it would leave a valid model invalid.</param>
/// <param name="Changed">What changed, in words.</param>
/// <param name="Errors">What is wrong with the document as it would be.</param>
public sealed record SourceEditOutcome(
    string ModelPath, string Action, bool Applied, IReadOnlyList<string> Changed, IReadOnlyList<EinzelError> Errors);

/// <summary>
/// Starts a model's ions from what another model's run recorded, or describes them again.
/// </summary>
/// <remarks>
/// Two instruments modeled apart and flown one after the other are joined by a file, a plane in it, a point in the coordinates of
/// the first and where that is put in the second. All of it can be read off the two models, so none has to be typed: the packet is
/// put where the ions started before, turned by the quarter turns that have it set off the way they did.
/// </remarks>
public static class SourceCommand
{
    private const string Table = ".crossings.csv";

    private const string Through = "through";
    private const string Back = "back";

    /// <summary>Lists the recordings a model's project holds.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>What each holds, by file and then in the order recorded.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static SourceListOutcome List(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var path = Path.GetFullPath(modelPath);
        var document = ModelJson.Parse(File.ReadAllText(path));
        var results = PlotCommand.ProjectOf(path).Results;
        var choices = new List<RecordedChoice>();
        var unread = new List<string>();

        foreach (var file in Directory.Exists(results)
            ? Directory.EnumerateFiles(results, "*" + Table).Where(file => !IsOwn(path, file)).Order(StringComparer.Ordinal)
            : Enumerable.Empty<string>())
        {
            if (Stopped(path, file) is { } model)
            {
                unread.Add($"{Path.GetFileName(file)}: left by an earlier run, as {model} records its ions at no plane now");
                continue;
            }

            try
            {
                choices.AddRange(In(file));
            }
            catch (Exception failure) when (failure is EinzelException or IOException or UnauthorizedAccessException)
            {
                unread.Add($"{Path.GetFileName(file)}: {failure.Message}");
            }
        }

        return new SourceListOutcome(path, Now(document.Source?.Recorded), choices, unread);
    }

    /// <summary>What a model's ions start from now, without reading what else there is.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>That, in words, or null where its source is described.</returns>
    /// <exception cref="EinzelException">The document does not read.</exception>
    public static string? Present(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        return Now(ModelJson.Parse(File.ReadAllText(modelPath)).Source?.Recorded);
    }

    // The model whose run wrote a table and would not write it again, or null. A kind of ion has its own, after a full stop.
    private static string? Stopped(string beside, string table)
    {
        var name = Path.GetFileName(table)[..^Table.Length];
        var folder = Path.GetDirectoryName(beside)!;

        foreach (var stem in name.Contains('.', StringComparison.Ordinal) ? new[] { name, name[..name.LastIndexOf('.')] } : [name])
        {
            var model = Path.Combine(folder, stem + ".json");

            if (!File.Exists(model))
            {
                continue;
            }

            try
            {
                return ModelJson.Parse(File.ReadAllText(model)).Record?.Planes is { Count: > 0 } ? null : stem;
            }
            catch (Exception unread) when (unread is EinzelException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>What one crossings table holds.</summary>
    /// <param name="file">The table.</param>
    /// <returns>One for each plane and way through it.</returns>
    /// <exception cref="EinzelException">It is not a crossings table.</exception>
    public static IReadOnlyList<RecordedChoice> In(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return [.. RecordedIons.Contents(File.ReadAllText(file), file).Select(at => Choice(file, at))];
    }

    /// <summary>Has a model's ions start as a run recorded them.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="file">The crossings table the run wrote.</param>
    /// <param name="plane">The plane, by name, or null where the table has one.</param>
    /// <param name="way"><c>through</c> the plane or <c>back</c>, or null where ions crossed it one way.</param>
    /// <param name="inPlace">Whether to leave them at the places recorded, for two models that share their coordinates.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// Where any ion crossed that way more than once, they start from the first such crossing any made, and one that made only a later
    /// one is left out and counted.
    /// </remarks>
    /// <exception cref="EinzelException">The table does not read, or holds no such ions.</exception>
    public static (string Text, SourceEditOutcome Outcome) From(
        string modelPath, string file, string? plane = null, string? way = null, bool inPlace = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        if (string.IsNullOrWhiteSpace(file))
        {
            throw Refused("file", "the ions are read from a file, and none is named", "name the table a run wrote, results/<model>.crossings.csv");
        }

        var path = Path.GetFullPath(modelPath);
        var recording = Path.GetFullPath(file);
        var document = ModelJson.Parse(File.ReadAllText(path));
        var before = Compiled(document, path);

        if (document.Species is { Count: > 0 })
        {
            throw Refused(
                "file", "the model flies several kinds of ion, and a recording is of one",
                "take the other kinds out first ('einzel ion remove'), or give one kind a \"source\" of its own in the file");
        }

        if (IsOwn(path, recording))
        {
            throw Refused(
                "file", "this is the recording the model's own run writes, so running it would change what it starts from",
                "copy the model ('einzel new --from-model') and start the copy from it");
        }

        var (at, both) = Chosen(recording, plane, way);
        var root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();
        var was = root["source"] as JsonObject;

        // Where it started, as the formula it was where it was one.
        var place = inPlace ? null : (was?["position"] ?? was?["recorded"]?["position"])?.DeepClone();
        List<(string About, double HalfTurns)> turns =
            inPlace || before.Model is not { } model ? [] : Turning(at.MeanVelocity, model.SourceDirection);

        var recorded = new JsonObject
        {
            ["file"] = Relative(path, recording),
            ["plane"] = at.Plane,
        };

        if (both)
        {
            recorded["direction"] = at.Way > 0 ? "alongNormal" : "againstNormal";
        }

        if (at.Crossings > at.Ions)
        {
            recorded["crossing"] = at.First;
        }

        recorded["pivot"] = Place(at.MeanPosition);
        recorded["position"] = place ?? Place(at.MeanPosition);

        if (turns.Count > 0)
        {
            recorded["rotate"] = new JsonArray([.. turns.Select(turn => new JsonObject
            {
                ["about"] = turn.About,
                ["halfTurns"] = new JsonObject { ["value"] = turn.HalfTurns, ["unit"] = "1" },
            })]);
        }

        // Which way they set off before is not known of a model that does not hold together, most likely because its recording is gone.
        var kept = !inPlace && before.Model is null ? was?["recorded"]?["rotate"] : null;

        if (kept is not null)
        {
            recorded["rotate"] = kept.DeepClone();
        }

        // How many ions the packet really holds is of the packet, however its ions are described.
        if ((was?["recorded"] ?? was?["cloud"])?["population"] is { } population)
        {
            recorded["population"] = population.DeepClone();
        }

        // An instant of a recording means nothing in another one.
        var zero = was?["recorded"]?["timeZero"];
        var same = document.Source?.Recorded?.File is { Length: > 0 } old && string.Equals(
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, old)), recording, StringComparison.OrdinalIgnoreCase);

        if (zero is not null && same)
        {
            recorded["timeZero"] = zero.DeepClone();
        }

        root["source"] = new JsonObject { ["recorded"] = recorded };

        return Finish(
            root, path, before, "from",
            $"starts from {Choice(recording, at).Said}"
                + (place is null ? ", where they were" : ", put where the ions started before")
                + string.Concat(turns.Select(turn => string.Create(CultureInfo.InvariantCulture, $", turned {turn.HalfTurns * 180.0:0.##} degrees about {turn.About}")))
                + (inPlace || before.Model is not null ? string.Empty
                    : (kept is not null ? ", turned as the recording before was" : ", not turned")
                        + ": the model as it was does not hold together, so which way its ions set off is not known")
                + (zero is not null && !same ? "; the zero of time is their first crossing again, as the instant given was of the other recording" : string.Empty));
    }

    /// <summary>Describes a model's ions again, as a cloud with the place, speed and widths of those recorded.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <exception cref="EinzelException">The model does not start from a recording.</exception>
    public static (string Text, SourceEditOutcome Outcome) Reset(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var path = Path.GetFullPath(modelPath);
        var document = ModelJson.Parse(File.ReadAllText(path));

        if (document.Source?.Recorded is null)
        {
            throw Refused("/args/0", "the model's ions do not start from a recording", "there is nothing to do");
        }

        var before = Compiled(document, path);
        var root = JsonNode.Parse(ModelJson.Write(document))!.AsObject();
        string said;

        if (before.Model is { } model)
        {
            var potential = model.AccelerationPotentialSi > 0.0 ? model.AccelerationPotentialSi : model.Cloud.Recorded!.MeanPotential(model.MassSi, model.ChargeSi);
            var cloud = new JsonObject { ["ions"] = model.Cloud.Ions };

            void Wide(string key, double value, string? unit)
            {
                if (Round(value) is > 0.0 and var wide)
                {
                    cloud[key] = unit is null ? wide : new JsonObject { ["value"] = wide, ["unit"] = unit };
                }
            }

            if (model.Cloud.Population is { } population)
            {
                cloud["population"] = population;
            }

            Wide("transverseSpread", model.Cloud.TransverseSpreadM * 1e3, "mm");
            Wide("longitudinalSpread", model.Cloud.LongitudinalSpreadM * 1e3, "mm");
            Wide("energyFractionSpread", model.Cloud.EnergyFractionSpread, null);

            root["source"] = new JsonObject
            {
                ["position"] = Place(model.SourcePosition),
                ["direction"] = new JsonObject { ["value"] = Three(model.SourceDirection) },
                ["accelerationPotential"] = new JsonObject { ["value"] = Round(potential), ["unit"] = "V" },
                ["cloud"] = cloud,
            };
            said = "described again, with the place, speed and widths of the ions recorded";
        }
        else
        {
            // The table is gone or the model does not hold together: what is left to read is where they were put.
            root["source"] = new JsonObject
            {
                ["position"] = document.Source.Recorded.Position is null
                    ? Place(Vec3.Zero)
                    : root["source"]!["recorded"]!["position"]!.DeepClone(),
                ["direction"] = new JsonObject { ["value"] = Three(new Vec3(1.0, 0.0, 0.0)) },
                ["accelerationPotential"] = new JsonObject { ["value"] = 1000.0, ["unit"] = "V" },
            };
            said = "one ion of 1000 V along x, from where they were put: the recording could not be read, so say how it really sets off"
                + (document.Source.Recorded.Population is { } held ? string.Create(CultureInfo.InvariantCulture, $", and how many of the packet's {held} are flown") : string.Empty);
        }

        return Finish(root, path, before, "reset", said);
    }

    private static (string Text, SourceEditOutcome Outcome) Finish(JsonObject root, string path, ModelValidation before, string action, string said)
    {
        var after = ModelJson.Parse(root.ToJsonString());
        var valid = Compiled(after, path);
        var applied = valid.IsValid || !before.IsValid;

        return (ModelJson.Write(after), new SourceEditOutcome(path, action, applied, applied ? [said] : [], valid.Errors));
    }

    private static ModelValidation Compiled(ModelDocument document, string path) => ModelValidator.Validate(document, null, Path.GetDirectoryName(path));

    private static (RecordedCrossings At, bool Both) Chosen(string file, string? plane, string? way)
    {
        var all = RecordedIons.Contents(File.ReadAllText(file), file);
        var names = all.Select(at => at.Plane).Distinct(StringComparer.Ordinal).ToList();
        var name = plane ?? (names.Count == 1 ? names[0] : null);

        if (name is null || !names.Contains(name, StringComparer.Ordinal))
        {
            throw Refused(
                "plane",
                names.Count == 0 ? $"{file} holds no crossing: no ion reached a plane"
                    : name is null ? $"{file} has ions recorded at several planes" : $"{file} records nothing at a plane called '{name}'",
                names.Count == 0 ? "run the model that records it again, and check that ions reach the plane" : "it has " + string.Join(", ", names));
        }

        var same = all.Where(at => at.Plane == name).ToList();
        var wanted = way switch
        {
            null => same,
            Through => [.. same.Where(at => at.Way > 0)],
            Back => [.. same.Where(at => at.Way < 0)],
            _ => throw Refused("way", $"ions go '{Through}' a plane or come '{Back}', and this asks for '{way}'", $"give {Through} or {Back}"),
        };

        if (wanted.Count != 1)
        {
            throw Refused(
                "way",
                wanted.Count == 0 ? $"no ion crossed '{name}' that way" : $"ions crossed '{name}' both ways",
                wanted.Count == 0 ? "leave it out" : $"say which start this model: {Through} or {Back}");
        }

        return (wanted[0], same.Count > 1);
    }

    private static RecordedChoice Choice(string file, RecordedCrossings at)
    {
        var again = at.Crossings > at.Ions;
        var ions = again ? at.IonsAtFirst : at.Ions;
        var called = Path.GetFileName(file);
        called = called.EndsWith(Table, StringComparison.OrdinalIgnoreCase) ? called[..^Table.Length] : called;

        return new RecordedChoice(
            file, at.Plane, at.Way > 0 ? Through : Back, ions,
            string.Create(CultureInfo.InvariantCulture, $"{(ions == 1 ? "the ion" : $"the {ions} ions")} {(at.Way > 0 ? "going through" : "coming back through")} {at.Plane} in {called}")
                + (again ? ", the first time any did" : string.Empty)
                + (again && at.Ions > ions
                    ? string.Create(CultureInfo.InvariantCulture, $"; {at.Ions - ions} more that did so only later {(at.Ions - ions == 1 ? "is" : "are")} left out")
                    : string.Empty));
    }

    private static string? Now(RecordedSourceDocument? recorded)
    {
        if (recorded is null)
        {
            return null;
        }

        var called = Path.GetFileName(recorded.File ?? string.Empty);

        return $"the ions recorded at {recorded.Plane} in {(called.EndsWith(Table, StringComparison.OrdinalIgnoreCase) ? called[..^Table.Length] : called)}"
            + (recorded.Direction == "againstNormal" ? ", coming back" : string.Empty);
    }

    // The fewest quarter turns that bring one way nearest to another. Two instruments drawn apart differ by where their axes point,
    // and a turn by the few hundredths of a degree a packet's mean heading is off its axis would be a number about nothing.
    private static List<(string About, double HalfTurns)> Turning(Vec3 from, Vec3 to)
    {
        if (!(from.Length > 0.0) || !(to.Length > 0.0))
        {
            return [];
        }

        string[] axes = ["z", "y", "x"];
        var single = axes.SelectMany(about => new[] { 0.5, -0.5, 1.0 }.Select(half => (About: about, HalfTurns: half))).ToList();
        var tries = new List<List<(string About, double HalfTurns)>> { new() };
        tries.AddRange(single.Select(one => new List<(string, double)> { one }));

        double Along(List<(string About, double HalfTurns)> turns)
        {
            var turn = turns.Aggregate(Rotation3.Identity, (so, next) => so.Then(Rotation3.About(next.About[0] - 'x', next.HalfTurns)));
            var (x, y, z) = turn.Apply(from.X, from.Y, from.Z);

            return Vec3.Dot(new Vec3(x, y, z), to) / (from.Length * to.Length);
        }

        // One turn of a quarter or a half reaches every direction along an axis from every other. The first of those as good as the
        // best, so none where none is needed, and about z where that will do: a cross-section lies across z. As good as is within a
        // tenth, as the few degrees a heading is off its axis would otherwise turn a packet half round it, and what it says would be noise.
        var best = tries.Max(Along);

        return tries.First(turns => Along(turns) >= best - 0.1);
    }

    private static bool IsOwn(string model, string recording) =>
        string.Equals(Path.GetFullPath(recording), Path.Combine(PlotCommand.ProjectOf(model).Results, Path.GetFileNameWithoutExtension(model) + Table), StringComparison.OrdinalIgnoreCase);

    private static string Relative(string model, string file) => Path.GetRelativePath(Path.GetDirectoryName(model)!, file).Replace('\\', '/');

    private static JsonObject Place(Vec3 at) => new() { ["value"] = Three(at * 1e3), ["unit"] = "mm" };

    private static JsonArray Three(Vec3 at) => new(Round(at.X), Round(at.Y), Round(at.Z));

    // Six places of a millimeter is a nanometer; a negative zero is a zero.
    private static double Round(double value) => Math.Round(value, 6) + 0.0;

    private static EinzelException Refused(string flag, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = flag.StartsWith('/') ? flag : FlagPath.Of(flag),
        Constraint = constraint,
        Suggestion = suggestion,
    });
}
