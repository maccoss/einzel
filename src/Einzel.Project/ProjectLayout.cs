using System.Reflection;
using System.Text.Json;

namespace Einzel.Project;

/// <summary>
/// A project: a directory, and the conventional paths inside it.
/// </summary>
/// <remarks>
/// <para>
/// Spec section 3: "A project is a directory. Everything defining a modeling
/// effort is files under one root, and every operation is a command run against
/// that root. This is what enables the agent loop: read files, edit files, run
/// commands, read output. No protocol, no session."
/// </para>
/// <para>
/// PRJ-4 makes a plain folder the default and fully supported case: "Every
/// feature, guardrail, and agent workflow works in a directory with no
/// repository. Requiring one would reinstate exactly the barrier section 1 exists
/// to remove." Nothing here touches git.
/// </para>
/// <para>
/// The split that matters is between what is small, text, and tracked, and what
/// is large, binary, and regenerable. Everything in <see cref="Scratch"/> can be
/// deleted without losing anything, because the manifest determines the run.
/// </para>
/// </remarks>
public sealed class ProjectLayout
{
    /// <summary>The name of the scratch directory, which is safe to discard.</summary>
    public const string ScratchDirectoryName = ".einzel";

    /// <summary>Creates a layout rooted at a directory.</summary>
    /// <param name="root">The project root.</param>
    /// <exception cref="ArgumentException"><paramref name="root"/> is null or blank.</exception>
    public ProjectLayout(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    /// <summary>
    /// The project a path sits in, by walking up until a <c>models/</c> is found.
    /// </summary>
    /// <param name="startingAt">A file or directory inside the project.</param>
    /// <returns>The layout, or null when no project encloses it.</returns>
    /// <exception cref="ArgumentException"><paramref name="startingAt"/> is null or blank.</exception>
    /// <remarks>
    /// PRJ-4: a project is a plain directory, so it is identified by its shape
    /// rather than by a marker file - there is nothing to register and nothing to
    /// corrupt. Null rather than a guess: a caller that wants the working directory
    /// as a fallback can say so, and one that does not should not get it silently.
    /// </remarks>
    public static ProjectLayout? Find(string startingAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startingAt);

        var directory = Directory.Exists(startingAt)
            ? new DirectoryInfo(startingAt)
            : new FileInfo(startingAt).Directory;

        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "models")))
            {
                return new ProjectLayout(directory.FullName);
            }

            directory = directory.Parent;
        }

        return null;
    }

    /// <summary>The project a file belongs to: the one it sits in, or the folder of its model where it sits in none.</summary>
    /// <param name="path">The file, or a folder.</param>
    /// <returns>The project.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    /// <remarks>
    /// Never the working directory: a study kept outside any project once wrote its results into whatever tree
    /// the caller happened to be standing in. Everything kept beside a model asks here, so its results, its studies, its
    /// tests and its extensions are in one place. The window had asked otherwise for the extensions alone, and told somebody whose
    /// results it had just listed that there was no project.
    /// </remarks>
    public static ProjectLayout Of(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var full = Path.GetFullPath(path);

        if (Find(full) is { } project)
        {
            return project;
        }

        if (Directory.Exists(full))
        {
            return new ProjectLayout(full);
        }

        var beside = Path.GetDirectoryName(full) ?? full;

        // A study written for a model in a plain folder is in that folder's studies/, and its results are with the model's.
        return Kept.Contains(Path.GetFileName(beside), StringComparer.OrdinalIgnoreCase) && Path.GetDirectoryName(beside) is { } above && !LooksLikeAModel(full)
            ? new ProjectLayout(above)
            : new ProjectLayout(beside);
    }

    // The folders made beside a model for what is kept with it, whose files are read by path.
    private static readonly string[] Kept = ["studies", "tests", "figures"];

    /// <summary>The project root, as an absolute path.</summary>
    public string Root { get; }

    /// <summary>Model documents. Small, text, tracked.</summary>
    public string Models => Path.Combine(Root, "models");

    // Past this a file is data and not a model somebody wrote.
    private const long LargestModelBytes = 16L * 1024 * 1024;

    /// <summary>The model documents there are, in order: every JSON file under <see cref="Models"/>.</summary>
    /// <returns>Their paths; empty where there are none.</returns>
    /// <remarks>
    /// <b>Without that folder, the models that lie in the root itself.</b> A model may be saved anywhere, and its results,
    /// studies and tests are then kept beside it as they are in a project, so a listing that looked only under
    /// <c>models/</c> said there were none beside a model that had just been run. There a file has to look like a model
    /// to be one, as a folder of any kind may hold other JSON.
    /// </remarks>
    public IReadOnlyList<string> ModelFiles()
    {
        string[] files = Directory.Exists(Models) ? Directory.GetFiles(Models, "*.json", SearchOption.AllDirectories)
            : Directory.Exists(Root) ? [.. Directory.GetFiles(Root, "*.json").Where(LooksLikeAModel)]
            : [];

        Array.Sort(files, StringComparer.Ordinal);

        return files;
    }

    private static bool LooksLikeAModel(string path)
    {
        try
        {
            using var file = File.OpenRead(path);

            if (file.Length > LargestModelBytes)
            {
                return false;
            }

            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("schemaVersion", out _)
                && document.RootElement.TryGetProperty("fields", out _);
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Python extensions. Small, text, tracked.</summary>
    public string Extensions => Path.Combine(Root, "extensions");

    /// <summary>Sweep and optimization configurations. Small, text, tracked.</summary>
    public string Studies => Path.Combine(Root, "studies");

    /// <summary>Render specifications, and the SVG and PDF they produce. Text, tracked (RND-2).</summary>
    public string Figures => Path.Combine(Root, "figures");

    /// <summary>Run manifests and figures of merit. Small, text, tracked.</summary>
    public string Results => Path.Combine(Root, "results");

    /// <summary>Assertions on expected performance, runnable as <c>einzel test</c> (PRJ-7).</summary>
    public string Tests => Path.Combine(Root, "tests");

    /// <summary>Generated platform guidance plus hand-written project guidance (AGD-1).</summary>
    public string AgentsFile => Path.Combine(Root, "AGENTS.md");

    /// <summary>Field caches, trajectories, frames. Large, binary, regenerable, ignored.</summary>
    public string Scratch => Path.Combine(Root, ScratchDirectoryName);

    /// <summary>Every tracked directory, in the order <c>einzel init</c> creates them.</summary>
    public IReadOnlyList<string> TrackedDirectories => [Models, Extensions, Studies, Figures, Results, Tests];

    /// <summary>Whether the root looks like an existing project.</summary>
    public bool Exists => Directory.Exists(Models) && File.Exists(AgentsFile);

    /// <summary>Creates the directory structure. Existing directories are left alone.</summary>
    public void CreateDirectories()
    {
        Directory.CreateDirectory(Root);

        foreach (var directory in TrackedDirectories)
        {
            Directory.CreateDirectory(directory);
        }

        Directory.CreateDirectory(Scratch);
    }
}

/// <summary>Identity of the running build.</summary>
public static class EngineBuild
{
    /// <summary>
    /// Bumped only when numerical behavior changes. Part of the field-cache key
    /// (FLD-3) and recorded in every manifest.
    /// </summary>
    /// <remarks>
    /// 4: every seeded result in a gas moved when each ion's collision stream was made
    /// independent (a mixed per-member key rather than seed plus index); and the space-charge
    /// packet integrator gained the single-ion path's time guards - a step per twentieth of the
    /// drive period, a step per resolution length from the speed and acceleration the packet has
    /// now, the smallest step enforced - so a packet's numbers moved; and the mesh began taking a
    /// conductor face as on a plane of nodes within a billionth of a cell, so the stencil arms
    /// in that plane end at the face's edge rather than by a rounding and every mask with such a
    /// face moved. A manifest written before any of these must read as drifted rather than current.
    /// <para>
    /// 5: a single ion released at rest where the potential is zero had no resolution step cap - its
    /// launch gave no speed to derive one from - and now takes one each step from its speed and
    /// acceleration, so every such flight through a gridded field (a trap held at ground, a staged
    /// extraction) takes different steps and moves within its tolerance.
    /// </para>
    /// <para>
    /// 6: the particle-in-cell box no longer ends at a member's edge with nothing beyond it: a
    /// member outside the box is given the packet's far field rather than zero, so
    /// particle-in-cell results moved.
    /// </para>
    /// <para>
    /// 8: in a gas the energy drift is measured between collisions, so the drift a gas run stores
    /// moved, and with it the violation it used to carry.
    /// </para>
    /// <para>
    /// 9: an at-rest launch's travel check also bounds an out-and-back step, takes no smallest-step
    /// exemption, skips a turning-point cap of zero, and treats a launch speed under a hundredth of
    /// what the field gives across one resolution length as at rest - so such flights take
    /// different steps, and some that underflowed now complete.
    /// </para>
    /// <para>
    /// 10: the turning-point cap is scaled by the larger of the launch's speed and the ion's own,
    /// so a flight that decelerates while faster than it was launched takes different steps.
    /// </para>
    /// <para>
    /// 11: beside a conductor a solved cross-section's field is interpolated over the potential
    /// continued into the metal, not over the flat values inside it, so every flight that passes
    /// within two cells of a surface moves - by tens of percent of the local field on a coarse mesh.
    /// </para>
    /// <para>
    /// 12: a rectangular drive's edges are landed on, so a flight through one takes different steps.
    /// </para>
    /// <para>
    /// 13: beside a conductor a solved volume's field is interpolated over the potential continued
    /// into the metal too, so every flight through a volume solve that passes within two cells of a
    /// surface moves. With it: the inside of a transparent electrode is read as the electrode's own
    /// potential, in cross-sections and volumes, so every flight through an ideal grid moves; and a
    /// cross-section whose mesh cuts no link - every face on a line of nodes - is continued as any
    /// other is, so its flights within two cells of a surface move.
    /// </para>
    /// <para>
    /// 14: a cross-section's continuation beside a conductor gives each node inside the metal one
    /// value, where it kept a stencil for each cell, so every flight through a cross-section that
    /// passes within two cells of a surface moves.
    /// </para>
    /// <para>
    /// 15: a volume electrode with a hole cut out of it keeps the nodes along the hole's rim where the
    /// hole's walls and the electrode's faces both lie on planes of mesh nodes; they were left free,
    /// so such a model's mesh, and every flight through its field, moves.
    /// </para>
    /// <para>
    /// 16: a packet under space charge counts its members still in flight at the end as confined.
    /// They were reported as none, so a packet held in a trap read 0 percent.
    /// </para>
    /// <para>
    /// 17: a volume with metal in it is always solved on the coarse levels formed from the fine
    /// operator. Where it was solved on the ones rebuilt from the geometry, as <c>c-trap</c> and
    /// <c>segmented-quadrupole</c> were, its field moves within the solver's tolerance.
    /// </para>
    /// <para>
    /// 18: an ion still flying when the time ran out, outside everything the model describes and with nothing ahead of it, has left the
    /// instrument. It was counted as confined, and in the mean energy of what is held.
    /// </para>
    /// <para>
    /// 19: the Knudsen number a run in gas stores is of the gas's own free path over the space it is in, and the collisions are
    /// counted at the speed between the ion and the gas. No flight moves but in a gas that flows, whose collisions are drawn under
    /// a bound that has the flow in it: the same rate, by other draws.
    /// </para>
    /// <para>
    /// 20: a line through a revolved outline with a hole in it meets the metal on either side of the hole. A stretch with the hole at its middle was
    /// taken for open, so such a model's mesh, and where its ions end, moves.
    /// </para>
    /// </remarks>
    public const int SolverBehaviorVersion = 20;

    /// <summary>The engine version string.</summary>
    public static string Version { get; } =
        typeof(EngineBuild).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
        ?? typeof(EngineBuild).Assembly.GetName().Version?.ToString()
        ?? "0.0.0";
}
