using Einzel.Core.Model;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Einzel.Project;

/// <summary>
/// The record that fully determines a run.
/// </summary>
/// <remarks>
/// <para>
/// PRJ-3: "A run manifest fully determines its run. Model hash, seeds, engine
/// version, transport mode, solver settings, extension identities. Results are
/// therefore regenerable rather than precious."
/// </para>
/// <para>
/// That property is what makes the rest of spec section 3 work. It is why
/// <c>.einzel/</c> can be discarded without losing anything, why version control
/// is optional rather than required, and why GRD-10 can detect drift in both
/// directions — a stored result can be checked against both the current model and
/// the currently installed engine, on a network share or a plain folder, with no
/// repository involved.
/// </para>
/// <para>
/// <see cref="SolverBehaviorVersion"/> is separate from
/// <see cref="EngineVersion"/> on purpose. FLD-3 makes it part of the field-cache
/// key and calls it "not optional, since after an engine update a cache computed
/// by the previous solver is silently wrong and nothing else would catch it". It
/// changes only when numerical behavior changes, so a release that alters
/// nothing physical does not invalidate every cache in every project.
/// </para>
/// </remarks>
public sealed record RunManifest
{
    /// <summary>Content hash of the model document, as <c>sha256:</c> and 64 hex characters.</summary>
    public required string ModelHash { get; init; }

    /// <summary>The model this result is about, relative to the project root.</summary>
    /// <remarks>
    /// <para>
    /// <b>Which model, as distinct from which content.</b> The hash determines the run -
    /// that is PRJ-3, and it is what makes a result regenerable - but it does not say which
    /// file in the project the result is <em>about</em>, and two models may legitimately
    /// hold the same content.
    /// </para>
    /// <para>
    /// Without this, <c>verify</c> had to find the model by searching for one whose content
    /// still hashed to the recorded value, and the failure that produced is in the unsafe
    /// direction: editing the model that was actually run made its drift <b>disappear</b>,
    /// because the result silently re-attached to some other file that still matched and
    /// reported itself current. A project scaffolded by <c>init</c> and then given a corpus
    /// example of the same device is enough to reach it.
    /// </para>
    /// <para>
    /// Absent on manifests written before this field existed, and the hash search remains
    /// the fallback for those and for a model that has since been renamed - a hash survives
    /// a rename and a path does not, which is why the search was right to exist.
    /// </para>
    /// </remarks>
    public string? ModelPath { get; init; }

    /// <summary>SHA-256 hashes of imported data and the study file, keyed by project-relative path.</summary>
    /// <remarks>Null denotes a legacy manifest with no dependency inventory; an empty map means none were consumed.</remarks>
    public IReadOnlyDictionary<string, string>? InputHashes { get; init; }

    /// <summary>SHA-256 hashes of what the run wrote - its result and every file beside it - keyed by project-relative path.</summary>
    /// <remarks>
    /// <para>
    /// <b>The manifest is the run's commit marker.</b> A run writes its files first and its
    /// manifest last, and the manifest vouches for each file by hash. So a process killed after
    /// the result was placed and before the manifest leaves an old manifest beside a new result,
    /// and a sidecar left by another run, or edited by hand, no longer matches what its manifest
    /// recorded; <c>einzel verify</c> reports either as the run having been interrupted or its
    /// files changed, where before they read as current.
    /// </para>
    /// <para>Null on manifests written before this field existed, which vouch for nothing.</para>
    /// </remarks>
    public IReadOnlyDictionary<string, string>? ArtifactHashes { get; init; }

    /// <summary>A relative path as a manifest should carry it.</summary>
    /// <param name="path">The path, in whatever the platform uses.</param>
    /// <returns>The same path with forward slashes.</returns>
    /// <remarks>
    /// <b>A manifest travels.</b> <c>results/</c> is small text and gets committed, and CI
    /// here runs on both Linux and Windows - so a backslash path written on one does not
    /// resolve on the other. Verify would then miss, fall back to the hash, find the model
    /// anyway and report a <em>rename</em> on every result that had crossed a platform: a
    /// false alarm on output the tool produced itself, which is the kind that teaches
    /// people to stop reading the tool.
    /// </remarks>
    public static string Portable(string path) =>
        path?.Replace('\\', '/') ?? string.Empty;

    /// <summary>A recorded path as this platform spells it.</summary>
    /// <param name="path">The path as the manifest carries it.</param>
    /// <returns>The same path with this platform's separator.</returns>
    public static string Local(string path) =>
        path?.Replace('/', System.IO.Path.DirectorySeparatorChar) ?? string.Empty;

    /// <summary>The model's declared schema version.</summary>
    public required string SchemaVersion { get; init; }

    /// <summary>The engine build that produced the run.</summary>
    public required string EngineVersion { get; init; }

    /// <summary>
    /// Bumped only when numerical behavior changes, independently of the engine
    /// version. Part of the field-cache key (FLD-3).
    /// </summary>
    public required int SolverBehaviorVersion { get; init; }

    /// <summary>The transport mode used.</summary>
    public required string TransportMode { get; init; }

    /// <summary>
    /// What the fields were computed on: <c>scalar</c> for the processor, and the graphics card
    /// too where one took part in a solve. Either gives the same field to the last bit (CMP-1).
    /// </summary>
    public required string ComputePath { get; init; }

    /// <summary>Random seeds. Empty for a deterministic single-ion run.</summary>
    public IReadOnlyList<long> Seeds { get; init; } = [];

    /// <summary>Extension identities and versions. Empty when none were used (GRD-6).</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>
    /// The Python interpreter extensions ran against, when any did.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PRJ-3 says a manifest fully determines its run, and an extension result
    /// depends on which interpreter computed it - a different Python is a different
    /// numpy, a different rounding of a transcendental, and in the worst case a
    /// different answer from the same source file. Recording the engine version and
    /// not the interpreter would leave a run reproducible in the part this project
    /// wrote and unreproducible in the part it did not.
    /// </para>
    /// <para>
    /// Null when no extension ran, rather than filled in with whatever happened to
    /// be on the path. An interpreter that took no part in a run is not provenance,
    /// and recording it would imply it mattered. It is also why this is not
    /// discovered eagerly: finding an interpreter costs a process start, and a run
    /// that never needed one should not pay for it.
    /// </para>
    /// <para>
    /// EXT-6 wants a vendored interpreter, which would make this a version rather
    /// than a path. Until then it is whatever was discovered, and a path on one
    /// machine is not the same interpreter as the same path on another.
    /// </para>
    /// </remarks>
    public string? Interpreter { get; init; }

    /// <summary>
    /// The machine the run happened on. Recorded because spec section 8 requires
    /// run-to-run reproducibility on one machine but explicitly does not require
    /// bit-reproducibility across machines, so a comparison that crosses machines
    /// needs to know it did.
    /// </summary>
    public required string Machine { get; init; }

    /// <summary>When the run happened, in ISO 8601 UTC.</summary>
    public required string CreatedUtc { get; init; }

    /// <summary>Serializer options: stable, diffable, newline terminated.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        NewLine = "\n",
    };

    /// <summary>Serializes the manifest.</summary>
    /// <returns>The manifest text, newline terminated.</returns>
    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions) + "\n";

    /// <summary>Parses a manifest.</summary>
    /// <param name="json">The manifest text.</param>
    /// <returns>The manifest, or null when the text is not one.</returns>
    public static RunManifest? FromJson(string json) =>
        JsonSerializer.Deserialize<RunManifest>(LegacySpelling.StoredText(json), JsonOptions);
}

/// <summary>Content hashing for model documents and referenced artifacts.</summary>
/// <remarks>
/// PRJ-2: large artifacts are referenced by content hash, never embedded. The
/// same hash identifies a model in its manifest, which is what GRD-10 compares
/// against to detect that a model has moved on since a result was computed.
/// </remarks>
public static class ContentHash
{
    /// <summary>Hashes a run's output as it will be written, ignoring line-ending style.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The hash <see cref="OfArtifactFile"/> gives a file holding these bytes, or these with other line endings.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bytes"/> is null.</exception>
    /// <remarks>
    /// <c>results/</c> is small text and gets committed, and git checks text out with CRLF on
    /// Windows by default, so a raw-byte hash would call every result that crossed a platform
    /// changed - the same reason <see cref="OfText"/> normalizes a model's line endings. Every CRLF
    /// is read as LF, whatever the file holds.
    /// </remarks>
    public static string OfArtifact(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var normalized = new byte[bytes.Length];
        var length = 0;

        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == 13 && i + 1 < bytes.Length && bytes[i + 1] == 10)
            {
                continue;
            }

            normalized[length++] = bytes[i];
        }

        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(normalized.AsSpan(0, length)));
    }

    /// <summary>Hashes a run's output file, ignoring line-ending style.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The hash, as <see cref="OfArtifact"/> gives it.</returns>
    public static string OfArtifactFile(string path) => OfArtifact(File.ReadAllBytes(path));

    /// <summary>Hashes a file a run reads, ignoring line-ending style where the file is text.</summary>
    /// <param name="path">The input file.</param>
    /// <returns>The hash <see cref="OfArtifactFile"/> gives a text file, and <see cref="OfFile"/> any other.</returns>
    /// <remarks>
    /// One file can be a run's output and the next run's input - a crossings table is - and git
    /// checks text out with other line endings on another platform, so both have to look past
    /// them. A binary file is hashed as it is, since there a carriage return is data. Told apart
    /// as git does it: a file with a zero byte near its beginning is not text.
    /// </remarks>
    public static string OfInputFile(string path)
    {
        Span<byte> beginning = stackalloc byte[8000];
        int read;

        using (var stream = File.OpenRead(path))
        {
            read = stream.ReadAtLeast(beginning, beginning.Length, throwOnEndOfStream: false);
        }

        return beginning[..read].Contains((byte)0) ? OfFile(path) : OfArtifactFile(path);
    }

    /// <summary>Whether a file is the one a manifest recorded as an input.</summary>
    /// <param name="path">The input file.</param>
    /// <param name="recorded">The hash the manifest holds.</param>
    /// <returns>
    /// True for the hash <see cref="OfInputFile"/> gives now, and for that of the bytes as they
    /// are, which manifests held before line endings were looked past.
    /// </returns>
    public static bool MatchesInput(string path, string recorded) =>
        string.Equals(OfInputFile(path), recorded, StringComparison.Ordinal)
        || string.Equals(OfFile(path), recorded, StringComparison.Ordinal);

    /// <summary>Hashes file bytes without loading the whole file into memory.</summary>
    /// <param name="path">The input file.</param>
    /// <returns>A SHA-256 content hash.</returns>
    public static string OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
    }

    /// <summary>Hashes text as UTF-8, ignoring line-ending style.</summary>
    /// <param name="text">The text to hash.</param>
    /// <returns>The hash, as <c>sha256:</c> followed by 64 lowercase hex characters.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <remarks>
    /// Line endings are normalized before hashing. A model that round-trips
    /// through a Windows editor is the same model, and a hash that said otherwise
    /// would make GRD-10 report drift that did not happen — which is worse than
    /// useless, because a drift warning nobody believes is a drift warning nobody
    /// reads.
    /// </remarks>
    public static string OfText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));

        return "sha256:" + Convert.ToHexStringLower(digest);
    }
}
