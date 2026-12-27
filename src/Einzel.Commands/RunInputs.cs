using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Project;

namespace Einzel.Commands;

/// <summary>Snapshots the external inputs before computing, not when writing the result (PRJ-3).</summary>
internal static class RunInputs
{
    private static IEnumerable<(string Path, string Pointer)> References(ModelDocument document)
    {
        if (document.Transport?.Gas?.VelocityField?.Path is string velocity && !string.IsNullOrWhiteSpace(velocity))
            yield return (velocity, "/transport/gas/velocityField/path");
        if (document.Transport?.Gas?.PressureField?.Path is string pressure && !string.IsNullOrWhiteSpace(pressure))
            yield return (pressure, "/transport/gas/pressureField/path");

        // The ions another run recorded, which the model or one of its species starts from.
        if (document.Source?.Recorded?.File is string recorded && !string.IsNullOrWhiteSpace(recorded))
            yield return (recorded, "/source/recorded/file");

        for (var s = 0; s < (document.Species?.Count ?? 0); s++)
        {
            if (document.Species![s].Source?.Recorded?.File is string own && !string.IsNullOrWhiteSpace(own))
                yield return (own, $"/species/{s}/source/recorded/file");
        }

        // Every part an electrode reads from a file. The same file named by several electrodes
        // is one input, recorded once by the first place that names it.
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var f = 0; f < (document.Fields?.Count ?? 0); f++)
        {
            // A magnetic field map an element reads its flux density from.
            if (document.Fields![f].File is string map && !string.IsNullOrWhiteSpace(map) && seen.Add(map))
            {
                yield return (map, $"/fields/{f}/file");
            }

            var electrodes = document.Fields![f].Solve3d?.Electrodes;

            for (var e = 0; e < (electrodes?.Count ?? 0); e++)
            {
                if (electrodes![e].File is string mesh && !string.IsNullOrWhiteSpace(mesh) && seen.Add(mesh))
                {
                    yield return (mesh, $"/fields/{f}/solve3d/electrodes/{e}/file");
                }
            }
        }
    }

    internal static IEnumerable<string> ImportedPaths(ModelDocument document) =>
        References(document).Select(reference => reference.Path);

    /// <summary>The files a model on disk reads, each as a full path: what nothing made from it may be written over.</summary>
    internal static string[] ImportedFiles(string modelPath) =>
        [.. ImportedPaths(Io.ModelJson.Parse(File.ReadAllText(modelPath))).Select(named => Path.GetFullPath(named, Path.GetDirectoryName(Path.GetFullPath(modelPath))!))];

    internal static IReadOnlyDictionary<string, string> Capture(
        ModelDocument document, string modelPath, string root, string? studyPath = null)
    {
        var paths = References(document)
            .Select(reference => (Path: Path.GetFullPath(reference.Path, Path.GetDirectoryName(modelPath)!), reference.Pointer));
        if (studyPath is not null) paths = paths.Append((studyPath, "/study"));
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, pointer) in paths)
        {
            // PORTABLE, or refused. `GetRelativePath` cannot express a path on another
            // volume and returns the absolute one, so a model on D: reading a field from
            // C: would key this inventory by where the file sat on the machine that wrote
            // it - which is the defect just fixed for artifact paths, in a manifest whose
            // whole job is to determine a run somewhere else (PRJ-3). Refused at
            // introduction rather than recorded and qualified, because nothing depends on
            // it yet and a manifest that is portable for most inputs and not for one is
            // the harder thing to reason about.
            var relative = RunManifest.Portable(Path.GetRelativePath(root, path));

            if (Path.IsPathRooted(relative))
            {
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = pointer,
                    Constraint = "an imported file must be reachable by a relative path from "
                        + "the project root so the manifest that records it travels; "
                        + $"'{path}' is on another volume",
                    Suggestion = "copy the file into the project, or put it on the same "
                        + "volume as the project root",
                });
            }

            try
            {
                hashes[relative] = ContentHash.OfInputFile(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = pointer,
                    Constraint = $"the input file {path} must be readable before its contents can be recorded",
                    Suggestion = $"check the path and read permissions: {ex.Message}",
                });
            }
        }
        return hashes;
    }

    /// <summary>Re-reads what was captured, so a file that moved under the run is caught.</summary>
    /// <param name="hashes">What <see cref="Capture"/> recorded before the work began.</param>
    /// <param name="root">The project root the keys are relative to.</param>
    /// <returns>The same hashes, once every one of them still holds.</returns>
    internal static IReadOnlyDictionary<string, string> Checked(
        IReadOnlyDictionary<string, string> hashes, string root)
    {
        foreach (var (relative, expected) in hashes)
        {
            var path = Path.GetFullPath(RunManifest.Local(relative), root);
            if (!File.Exists(path) || !ContentHash.MatchesInput(path, expected))
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,

                    // AGT-3's path is a pointer into the DOCUMENT, which is what a caller
                    // follows to find the declaration to change - the file that moved is
                    // named in the constraint instead. `Capture` a few lines up already
                    // reports the pointer; the two disagreed about what this field means.
                    Path = "/transport/gas",
                    Constraint = $"the input file '{relative}' changed during the calculation; "
                        + "its consumed content cannot be established",
                    Suggestion = "restore stable input files and rerun before publishing a result",
                });
        }
        return hashes;
    }
}
