using System.Text.Json.Nodes;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Extensions;
using Einzel.Project;

namespace Einzel.Commands;

/// <summary>
/// An extension used as a figure of merit.
/// </summary>
/// <remarks>
/// <para>
/// Section 13: an optimizer composes objectives from section 12, and those may be
/// Python extensions. This is the seam that makes that sentence true - a study
/// naming <c>ext:name</c> gets the extension by that name, handed whichever
/// built-in figures its manifest asks for plus the model's own parameters, and
/// expected to return a scalar.
/// </para>
/// <para>
/// A prefix rather than a new field in the study format, because a figure of merit
/// is already selected by name and <c>ext:</c> is a namespace rather than a second
/// mechanism. A study that names an extension reads the same as one naming a
/// built-in figure, which is what keeps the optimizer from having to know.
/// </para>
/// </remarks>
public static class ExtensionObjective
{
    /// <summary>The prefix that selects an extension rather than a built-in figure.</summary>
    public const string Prefix = "ext:";

    /// <summary>Whether a figure-of-merit name selects an extension.</summary>
    /// <param name="name">The declared name.</param>
    /// <returns><see langword="true"/> when it names an extension.</returns>
    public static bool Names(string? name) =>
        name is not null && name.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The built-in figures an installed extension's manifest declares.</summary>
    /// <param name="name">The figure-of-merit name, including the prefix.</param>
    /// <param name="extensionsRoot">The project's extensions directory.</param>
    /// <returns>The declared figures, in manifest order.</returns>
    /// <exception cref="EinzelException">
    /// No extension by that name is installed there - the study would refuse it, and an estimate
    /// that billed it as an ordinary figure would cost a study that cannot run.
    /// </exception>
    internal static IReadOnlyList<string> DeclaredFigures(string name, string extensionsRoot)
    {
        var wanted = name[Prefix.Length..];

        var installed = (Directory.Exists(extensionsRoot) ? ExtensionCatalog.Discover(extensionsRoot) : [])
            .FirstOrDefault(e => string.Equals(e.Manifest.Name, wanted, StringComparison.Ordinal))
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/figureOfMerit",
                Constraint = $"no extension named '{wanted}' is installed in {extensionsRoot}",
                Suggestion = "pass the project the study runs in with --project, run 'einzel ext list' "
                    + $"there to see what is installed, or 'einzel ext register {wanted}' to scaffold one",
            });

        return installed.Manifest.Figures;
    }

    /// <summary>The figures a study of a model can ask the project's extensions for.</summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>One figure for each extension that gives a number and runs with this engine, by name.</returns>
    /// <remarks>
    /// A folder of extensions with one that cannot be read offers none rather than keeping a model from being scanned at all:
    /// <c>ext list</c>, which is asked about them, says what is wrong.
    /// </remarks>
    internal static IReadOnlyList<FigureOfMeritInfo> Offered(string modelPath)
    {
        if (ProjectLayout.Find(modelPath) is not { } project)
        {
            return [];
        }

        try
        {
            return [.. ExtensionCatalog.Discover(project.Extensions).Select(e => e.Manifest).Where(m => m.Kind is ExtensionKind.Objective or ExtensionKind.Analysis
                && ExtensionCatalog.Incompatibility(m, EngineBuild.Version) is null).Select(m => StudyCommand.Figure(Prefix + m.Name))];
        }
        catch (Exception unreadable) when (unreadable is EinzelException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// What an extension contributed to a run, for the manifest.
    /// </summary>
    /// <param name="Identity">Name and version, per GRD-6.</param>
    /// <param name="Interpreter">The Python the extension ran against.</param>
    /// <remarks>
    /// Returned rather than accumulated in a static, because a static would be
    /// shared by every study running in one process and a manifest would then
    /// record extensions a different run used. Provenance that can be wrong is
    /// worse than none.
    /// </remarks>
    public sealed record Provenance(string Identity, string Interpreter);

    /// <summary>
    /// Builds an evaluator that is told, at each call, where to report what the figures it works out for the extension earned.
    /// </summary>
    /// <param name="name">The figure-of-merit name, including the prefix.</param>
    /// <param name="extensionsRoot">The project's extensions directory.</param>
    /// <param name="scratch">A directory the extension may run in.</param>
    /// <param name="provenance">What to record in a manifest (PRJ-3, GRD-6).</param>
    /// <param name="energySpread">Fractional energy spread for the ensemble figures.</param>
    /// <param name="ions">How many ions the ensemble figures launch.</param>
    /// <returns>A function from a validated model, and a place for its warnings, to the objective.</returns>
    /// <exception cref="ArgumentException">A required path is null or blank.</exception>
    /// <exception cref="EinzelException">
    /// No extension by that name, it does not produce a number, it declares an
    /// incompatible engine range, or no interpreter was found.
    /// </exception>
    /// <remarks>
    /// The place is an argument of the call and not of this function, because a study counts warnings by evaluation and runs
    /// evaluations side by side, while the interpreter need be looked for once.
    /// </remarks>
    internal static Func<CompiledModel, Action<ValidityWarning>?, double?> Reporting(
        string name,
        string extensionsRoot,
        string scratch,
        out Provenance provenance,
        double energySpread = FiguresOfMerit.DefaultEnergySpread,
        int ions = FiguresOfMerit.DefaultIons)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(extensionsRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(scratch);

        var wanted = name[Prefix.Length..];

        var installed = ExtensionCatalog.Discover(extensionsRoot)
            .FirstOrDefault(e => string.Equals(e.Manifest.Name, wanted, StringComparison.Ordinal))
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/figureOfMerit",
                Constraint = $"no extension named '{wanted}' is installed in {extensionsRoot}",
                Suggestion = "run 'einzel ext list' to see what is installed, or "
                    + $"'einzel ext register {wanted}' to scaffold one",
            });

        if (installed.Manifest.Kind is not (ExtensionKind.Objective or ExtensionKind.Analysis))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/kind",
                Constraint =
                    $"'{wanted}' declares kind '{installed.Manifest.Kind}', which does not produce a number",
                Suggestion = "a figure of merit comes from an 'objective' or an 'analysis' extension",
            });
        }

        if (ExtensionCatalog.Incompatibility(installed.Manifest, EngineBuild.Version) is { } why)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.EnginePinMismatch,
                Path = "/engineMinimum",
                Constraint = $"'{wanted}' {why}",
                Suggestion = "widen the extension's engine range once you have checked it still "
                    + "works, or pin the engine it was written against",
            });
        }

        var interpreter = SubprocessRunner.Discover()
            ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.InternalError,
                Path = "/",
                Constraint = "no Python 3 interpreter was found",
                Suggestion = "EXT-6 wants a vendored interpreter and this build discovers one "
                    + "instead, so extensions need python3 on the path. 'einzel doctor' reports "
                    + "what was found",
            });

        provenance = new Provenance(
            $"{installed.Manifest.Name} {installed.Manifest.Version}", interpreter);

        var runner = new SubprocessRunner(interpreter);

        return (model, report) =>
        {
            var payload = Payload(model, installed.Manifest, energySpread, ions, report);
            var result = runner.Run(installed.Manifest, installed.Directory, payload, scratch);

            return ExtensionCommand.NumberIn(result.Output);
        };
    }

    /// <summary>What an objective extension is handed.</summary>
    /// <remarks>
    /// The model's declared parameters in SI, and whichever built-in figures the
    /// manifest asked for. A figure that could not be computed - because the ion
    /// never arrived, say - is present and <c>null</c> rather than absent, so an
    /// extension can tell "this design loses its beam" from "you did not ask for
    /// that figure".
    /// </remarks>
    internal static JsonObject Payload(
        CompiledModel model,
        ExtensionManifest manifest,
        double energySpread = FiguresOfMerit.DefaultEnergySpread,
        int ions = FiguresOfMerit.DefaultIons,
        Action<ValidityWarning>? report = null)
    {
        var parameters = new JsonObject();

        foreach (var (name, resolved) in model.Parameters.Parameters
            .OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            parameters[name] = resolved.Value.SiValue;
        }

        var figures = new JsonObject();

        using var once = Fields.FieldAssembly.ShareWithin();

        foreach (var figure in manifest.Figures)
        {
            double? value;

            try
            {
                value = FiguresOfMerit.Evaluator(figure, energySpread, ions, report)(model);
            }
            catch (EinzelException refused) when (refused.Error.Code == ErrorCodes.SchemaInvalid)
            {
                // The figure is one this model has none of, and nothing else on the way said who asked for it.
                throw new EinzelException(
                    refused.Error with
                    {
                        Suggestion = $"the extension '{manifest.Name}' asks for it, in the \"figures\" of its {ExtensionCatalog.ManifestName}: name others there"
                            + (refused.Error.Suggestion is { } how ? $" - {how}" : string.Empty),
                    },
                    refused);
            }

            figures[figure] = value is { } scalar && double.IsFinite(scalar) ? scalar : null;
        }

        return new JsonObject
        {
            ["engineVersion"] = EngineBuild.Version,
            ["parameters"] = parameters,
            ["figures"] = figures,
        };
    }
}
