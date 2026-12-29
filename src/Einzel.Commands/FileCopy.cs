using Einzel.Core.Errors;

using static Einzel.Commands.Refusal;

namespace Einzel.Commands;

/// <summary>A file copied to beside the model that reads it.</summary>
/// <param name="From">Where it is.</param>
/// <param name="To">Where it goes.</param>
/// <remarks>
/// A model names what it reads by the way there from its own folder, so that a project can be moved. A file from
/// somewhere else has to come with it, and has to be there with the edit that names it or not at all.
/// </remarks>
public sealed record FileCopy(string From, string To)
{
    /// <summary>Whether a file is where a model's project does not reach, so that it has to be copied to go with it.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="file">The file.</param>
    /// <returns>Whether it is outside.</returns>
    public static bool Outside(string modelPath, string file)
    {
        var from = Path.GetRelativePath(PlotCommand.ProjectOf(Path.GetFullPath(modelPath)).Root, Path.GetFullPath(file));

        return Path.IsPathRooted(from) || from.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>A copy as <see cref="ArtifactFiles"/> takes files, to be written with the model so that neither is there without the other.</summary>
    /// <param name="copy">The copy, or null where nothing is copied.</param>
    /// <returns>Where it goes and what is in it, or nothing.</returns>
    public static IReadOnlyList<(string? Flag, string Path, byte[] Content)> Beside(FileCopy? copy) =>
        copy is null ? [] : [(null, copy.To, File.ReadAllBytes(copy.From))];

    /// <summary>Puts the file where the model will look for it, for a caller that writes the model another way.</summary>
    /// <exception cref="EinzelException">It could not be written.</exception>
    public void Place() => ArtifactFiles.WriteAll([.. Beside(this)]);

    /// <summary>Takes away what <see cref="Place"/> put there, where the change was not made after all.</summary>
    /// <remarks>A file is copied only to where there was none, so what is there is the copy.</remarks>
    public void TakeBack() => File.Delete(To);

    /// <summary>What a model is to call a file, and the copy that takes.</summary>
    /// <param name="modelPath">The model document, as a full path.</param>
    /// <param name="from">The file, as a full path.</param>
    /// <param name="copy">Whether a file outside the project is copied to beside the model.</param>
    /// <param name="changed">Told of a copy.</param>
    /// <param name="notes">Told of a file left outside the project.</param>
    /// <returns>Its name from the model's folder, and the copy, or null where there is none to make.</returns>
    /// <exception cref="EinzelException">There is another file of its name there, or no way to it from the model.</exception>
    internal static (string Named, FileCopy? Copy) Name(string modelPath, string from, bool copy, ICollection<string> changed, ICollection<string> notes)
    {
        var folder = Path.GetDirectoryName(modelPath)!;
        var outside = Outside(modelPath, from);
        var at = outside && copy ? Path.Combine(folder, Path.GetFileName(from)) : from;
        var there = at != from && File.Exists(at);

        if (there && !File.ReadAllBytes(at).AsSpan().SequenceEqual(File.ReadAllBytes(from)))
        {
            throw Refused("copy", $"there is another file called {Path.GetFileName(at)} beside the model, and this would replace it", "give one of them another name");
        }

        var named = Path.GetRelativePath(folder, at).Replace(Path.DirectorySeparatorChar, '/');

        if (Path.IsPathRooted(named))
        {
            throw Refused("file", $"{from} is on another drive from the model, which can only name a file by the way to it", "add --copy, which puts it beside the model");
        }

        if (at != from && !there)
        {
            changed.Add($"copied {Path.GetFileName(from)} to beside the model");
            return (named, new FileCopy(from, at));
        }

        if (at == from && outside)
        {
            notes.Add($"{named} is outside the project, which cannot be moved without it; --copy puts it beside the model");
        }

        return (named, null);
    }
}
