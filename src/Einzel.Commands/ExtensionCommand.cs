using System.Globalization;
using System.Text.Json.Nodes;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Extensions;
using Einzel.Project;

namespace Einzel.Commands;

/// <summary>One installed extension, on the wire.</summary>
public sealed record ExtensionEntry
{
    /// <summary>The name a model or study selects it by.</summary>
    public required string Name { get; init; }

    /// <summary>Its own version, carried onto every result it produces.</summary>
    public required string Version { get; init; }

    /// <summary>What it extends.</summary>
    public required string Kind { get; init; }

    /// <summary>Which runner it asks for.</summary>
    public required string Trust { get; init; }

    /// <summary>One sentence saying what it does.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// What the extension is offered under, or null when it does not say (LIC-2).
    /// </summary>
    /// <remarks>
    /// Null rather than a placeholder, so a caller cannot mistake "did not declare one"
    /// for a license it recognizes. The renderers say "not declared" in words.
    /// </remarks>
    public string? License { get; init; }

    /// <summary>Where it lives, relative to the project root.</summary>
    public required string Directory { get; init; }

    /// <summary>Why this engine cannot run it, or null when it can (EXT-8).</summary>
    public string? Incompatibility { get; init; }
}

/// <summary>What the extension catalog holds.</summary>
public sealed record ExtensionListOutcome
{
    /// <summary>The engine version the compatibility check was made against.</summary>
    public required string EngineVersion { get; init; }

    /// <summary>The interpreter found, or null when none was.</summary>
    public string? Interpreter { get; init; }

    /// <summary>Containment measures this build does not enforce (EXT-3).</summary>
    public required IReadOnlyList<string> UnenforcedContainment { get; init; }

    /// <summary>What is installed, ordered by name.</summary>
    public required IReadOnlyList<ExtensionEntry> Extensions { get; init; }
}

/// <summary>What one extension test call produced.</summary>
public sealed record ExtensionTestOutcome
{
    /// <summary>The extension that was called.</summary>
    public required string Name { get; init; }

    /// <summary>Its version.</summary>
    public required string Version { get; init; }

    /// <summary>What it was handed.</summary>
    public required JsonNode? Input { get; init; }

    /// <summary>What it returned.</summary>
    public required JsonNode? Output { get; init; }

    /// <summary>Wall-clock milliseconds for the round trip (PERF-7).</summary>
    public required double ElapsedMs { get; init; }

    /// <summary>Whatever it wrote to standard error.</summary>
    public string? Diagnostics { get; init; }

    /// <summary>Warnings the result carries, per GRD-2 and GRD-6.</summary>
    public required IReadOnlyList<Io.WarningJson> Warnings { get; init; }
}

/// <summary>
/// The extension authoring loop: list what is installed, scaffold a new one, call
/// one and see what comes back.
/// </summary>
/// <remarks>
/// Section 15 names this loop <c>ext test</c> and <c>ext register</c>. It matters
/// more than it looks: an agent that cannot see what its extension returned has to
/// debug it through whatever consumed it, and that is the loop that decides whether
/// anybody writes a second extension.
/// </remarks>
public static class ExtensionCommand
{
    /// <summary>Lists what is installed.</summary>
    /// <param name="project">The project.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    public static ExtensionListOutcome List(ProjectLayout project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var entries = new List<ExtensionEntry>();

        foreach (var installed in ExtensionCatalog.Discover(project.Extensions))
        {
            entries.Add(new ExtensionEntry
            {
                Name = installed.Manifest.Name!,
                Version = installed.Manifest.Version,
                Kind = installed.Manifest.Kind.ToString(),
                Trust = installed.Manifest.Trust.ToString(),
                Description = installed.Manifest.Description,
                License = installed.Manifest.License,
                Directory = Path.GetRelativePath(project.Root, installed.Directory),
                Incompatibility =
                    ExtensionCatalog.Incompatibility(installed.Manifest, EngineBuild.Version),
            });
        }

        return new ExtensionListOutcome
        {
            EngineVersion = EngineBuild.Version,
            Interpreter = SubprocessRunner.Discover(),
            UnenforcedContainment = [.. Sandbox.Unenforced.Select(c => $"{c.Name}: {c.How}")],
            Extensions = entries,
        };
    }

    /// <summary>Calls one extension with a payload and reports what came back.</summary>
    /// <param name="project">The project.</param>
    /// <param name="name">Which extension.</param>
    /// <param name="input">The document to hand it, or null.</param>
    /// <returns>What it returned.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="EinzelException">It is not installed, or the call failed.</exception>
    public static ExtensionTestOutcome Test(ProjectLayout project, string name, JsonNode? input) =>
        Test(project, name, (_, _) => input);

    /// <summary>Runs one extension on what a study would hand it for a model: its settings, and the figures the extension asks for.</summary>
    /// <param name="project">The project.</param>
    /// <param name="name">The extension.</param>
    /// <param name="modelPath">
    /// The model, whose figures are worked out as a study works them out; null for a design nothing is known of, with no settings and
    /// every figure null.
    /// </param>
    /// <returns>What it returned.</returns>
    /// <exception cref="EinzelException">There is no such extension, the model does not validate, or the extension failed.</exception>
    public static ExtensionTestOutcome TestOnModel(ProjectLayout project, string name, string? modelPath) =>
        Test(project, name, (manifest, report) =>
        {
            if (modelPath is not null)
            {
                return ExtensionObjective.Payload(ModelFile.Compiled(Path.GetFullPath(modelPath)), manifest, report: report);
            }

            return new JsonObject
            {
                ["engineVersion"] = EngineBuild.Version,
                ["parameters"] = new JsonObject(),
                ["figures"] = new JsonObject(manifest.Figures.Select(f => KeyValuePair.Create<string, JsonNode?>(f, null))),
            };
        });

    /// <summary>What a trial of an extension came to, in words.</summary>
    /// <param name="outcome">The trial.</param>
    /// <returns>A sentence for what it answered, one for what it was given, one for what it wrote as it ran, and one for each warning.</returns>
    public static IReadOnlyList<string> Say(ExtensionTestOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var culture = CultureInfo.InvariantCulture;
        var given = (outcome.Input as JsonObject)?["figures"] as JsonObject;

        return
        [
            NumberIn(outcome.Output) is { } value
                ? string.Create(culture, $"{outcome.Name} answered {value:G6}, in {outcome.ElapsedMs:F0} ms.")
                : string.Create(culture, $"{outcome.Name} ran, in {outcome.ElapsedMs:F0} ms, and gave no number called 'value', which is what a study reads: {outcome.Output?.ToJsonString() ?? "nothing"}."),
            .. given is { Count: > 0 }
                ? new[] { "It was given " + string.Join(", ", given.Select(f => f.Value is null ? $"no {f.Key}" : string.Create(culture, $"{f.Key} {f.Value.GetValue<double>():G6}"))) + ", in SI units." }
                : [],
            .. outcome.Diagnostics is { } wrote ? new[] { "It wrote: " + wrote.Trim() } : [],
            .. outcome.Warnings.Select(w => WarningWords.Of(w.Code, w.Severity == nameof(Core.Results.WarningSeverity.ValidityViolation))?.Text ?? w.Message),
        ];
    }

    /// <summary>The number a study reads from an extension's answer, or null where there is none.</summary>
    /// <param name="answer">What the extension returned.</param>
    /// <returns>The number.</returns>
    public static double? NumberIn(JsonNode? answer) =>
        answer is JsonObject document && document.TryGetPropertyValue("value", out var value)
            && value is JsonValue scalar && scalar.TryGetValue<double>(out var number) && double.IsFinite(number)
                ? number
                : null;

    private static ExtensionTestOutcome Test(ProjectLayout project, string name, Func<ExtensionManifest, Action<ValidityWarning>, JsonNode?> hand)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var installed = ExtensionCatalog.Discover(project.Extensions)
            .FirstOrDefault(e => string.Equals(e.Manifest.Name, name, StringComparison.Ordinal))
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/",
                Constraint = $"no extension named '{name}' is installed",
                Suggestion = "run 'einzel ext list' to see what is, or 'einzel ext register "
                    + $"{name}' to scaffold it",
            });

        var interpreter = SubprocessRunner.Discover()
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.InternalError,
                Path = "/",
                Constraint = "no Python 3 interpreter was found",
                Suggestion = "EXT-6 wants a vendored interpreter and this build discovers one "
                    + "instead, so extensions need python3 on the path",
            });

        var earned = new List<ValidityWarning>();
        var input = hand(installed.Manifest, warning =>
        {
            // One figure's flights earn the same thing over and over, and it is said once.
            if (earned.All(w => w.Code != warning.Code))
            {
                earned.Add(warning);
            }
        });

        // The declared input schema is checked before the call rather than after, so
        // a payload that was never going to work fails here with a path into the
        // payload instead of somewhere inside somebody's Python.
        SchemaCheck.Validate(input, installed.Manifest.InputSchema, installed.Manifest.Name!);

        var result = new SubprocessRunner(interpreter).Run(
            installed.Manifest, installed.Directory, input, Path.Combine(project.Scratch, "ext"));

        return new ExtensionTestOutcome
        {
            Name = installed.Manifest.Name!,
            Version = installed.Manifest.Version,
            Input = input,
            Output = result.Output,
            ElapsedMs = result.ElapsedMs,
            Diagnostics = string.IsNullOrWhiteSpace(result.Diagnostics) ? null : result.Diagnostics,
            Warnings = [.. PlotCommand.Said([.. earned, .. result.Warnings])],
        };
    }

    /// <summary>Scaffolds a new extension that runs before it does anything useful.</summary>
    /// <param name="project">The project.</param>
    /// <param name="name">What to call it.</param>
    /// <param name="kind">What it extends.</param>
    /// <param name="dryRun">Report what would be written without writing it.</param>
    /// <param name="modelPath">
    /// The model it is to be tried on, whose run decides which figure it starts from: one that steps a density has no resolving power
    /// for the usual one to be of. Null for the usual one.
    /// </param>
    /// <returns>The files created, relative to the project root.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null or blank.</exception>
    /// <exception cref="EinzelException">Either file is there already, or the model does not validate.</exception>
    /// <remarks>
    /// The scaffold is a working extension rather than a stub, for the same reason
    /// <c>einzel init</c> writes a model that runs: an agent with a template that
    /// works can change one thing and see what happens, where an agent with a
    /// template that does not has to fix somebody else's code before it can start.
    /// </remarks>
    public static IReadOnlyList<string> Register(
        ProjectLayout project, string name, ExtensionKind kind = ExtensionKind.Objective, bool dryRun = false, string? modelPath = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // The name is a folder's, a study's after 'ext:' and a word on a command line.
        if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || !char.IsAsciiLetterOrDigit(name[0]))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/name",
                Constraint = $"'{name}' cannot be an extension's name: letters, digits, - and _ can be in one, and it starts with a letter or a digit",
                Suggestion = "name it for what it works out, such as sharpness",
            });
        }

        var folder = Path.Combine(project.Extensions, name);
        var manifestPath = Path.Combine(folder, ExtensionCatalog.ManifestName);
        var entryPath = Path.Combine(folder, "extension.py");

        // The Python file alone is somebody's work too, with a manifest lost or not yet written.
        if (new[] { manifestPath, entryPath }.FirstOrDefault(File.Exists) is { } taken)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = "/",
                Constraint = $"{Path.GetRelativePath(project.Root, taken)} already exists",
                Suggestion = "pick another name, or edit the extension that is there",
            });
        }

        var created = new[]
        {
            Path.GetRelativePath(project.Root, manifestPath),
            Path.GetRelativePath(project.Root, entryPath),
        };

        var density = modelPath is not null && FiguresOfMerit.StepsOnlyADensity(ModelFile.Compiled(Path.GetFullPath(modelPath)));

        if (dryRun)
        {
            return created;
        }

        ArtifactFiles.Writing("/", Path.GetRelativePath(project.Root, folder), () => WriteScaffold(folder, manifestPath, entryPath, name, kind, density));

        return created;
    }

    private static void WriteScaffold(string folder, string manifestPath, string entryPath, string name, ExtensionKind kind, bool density)
    {
        Directory.CreateDirectory(folder);

        var manifest = new ExtensionManifest
        {
            Name = name,
            Version = "0.1.0",
            Description = $"An objective composing the engine's own figures of merit.",

            // Scaffolded with a license already in it, for the reason `init` writes a
            // model that runs: a field that has to be added later is one that gets left
            // out. Apache-2.0 matches this repository's own, and an author who wants
            // something else edits one line - which is a better prompt than an absence.
            License = "Apache-2.0",
            Kind = kind,
            Trust = ExtensionTrust.Sandboxed,
            Entry = "extension.py",
            Function = "run",
            Figures = density ? ["transmission"] : ["resolvingPower", "flightTime"],
            EngineMinimum = EngineBuild.Version.Split('+')[0],
            OutputSchema = JsonNode.Parse("""
            {
              "type": "object",
              "required": ["value"],
              "properties": { "value": { "type": "number" } }
            }
            """),
        };

        File.WriteAllText(
            manifestPath,
            System.Text.Json.JsonSerializer.Serialize(manifest, ExtensionCatalog.Options) + "\n");

        var (figure, variable, called) = density ? ("transmission", "transmission", "transmission") : ("resolvingPower", "resolving_power", "resolving power");

        File.WriteAllText(entryPath, $$"""
        \"\"\"An objective extension.

        Called once per design, never per integration step (EXT-4). The payload
        carries the model's declared parameters in SI and whichever figures of merit
        the manifest asked for; a figure that could not be computed is None rather
        than missing, so losing the beam is distinguishable from not asking.

        Return a dict with a numeric 'value'. An optimizer minimizes it.
        \"\"\"


        def run(payload):
            figures = payload["figures"]

            {{variable}} = figures.get("{{figure}}")

            # A design that loses its beam has no {{called}} to report. Return
            # a large finite number rather than infinity: a simplex reflecting onto
            # infinity learns nothing about which way to go.
            if {{variable}} is None or {{variable}} <= 0.0:
                return {"value": 1e9, "reason": "no ions arrived"}

            return {"value": -{{variable}}}
        """.Replace("\\\"\\\"\\\"", "\"\"\"", StringComparison.Ordinal));
    }
}
