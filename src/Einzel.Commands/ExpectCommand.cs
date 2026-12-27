using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;
using Einzel.Project;

namespace Einzel.Commands;

/// <summary>A test of one figure of a model: written, changed or taken away.</summary>
/// <param name="ModelPath">The model.</param>
/// <param name="TestPath">The test's file.</param>
/// <param name="FigureOfMerit">The figure it is of.</param>
/// <param name="Found">What the model gives now against what is expected, or null where a test was taken away.</param>
/// <param name="Replaced">Whether there was a test of this figure already.</param>
/// <param name="Written">Whether the file was written or, where it was to go, removed. False for a dry run.</param>
public sealed record ExpectOutcome(
    string ModelPath, string TestPath, string FigureOfMerit, Assertion? Found, bool Replaced, bool Written);

/// <summary>
/// Writes a test of what a model should give: <c>einzel expect</c>, and "Make it a test" beside a figure in the window.
/// </summary>
/// <remarks>
/// <para>
/// A test is worth most where the value is known from elsewhere, and <c>value</c> is that one. Left out it is what the model
/// gives now, which says nothing about whether that is right and does say when it changes; the file's description says
/// which of the two it is.
/// </para>
/// <para>
/// Each figure has a file of its own, so one written by hand is never rewritten, and is left alone where it has the name.
/// </para>
/// </remarks>
public static class ExpectCommand
{
    /// <summary>How far off a figure may be where nobody says: a hundredth of it.</summary>
    public const double DefaultTolerance = 0.01;

    private const string AsMeasured = "What the model gave when this was written, not a value from elsewhere: it says when the answer changes, not that it is right.";
    private const string AsGiven = "Written by einzel expect from a value given on the command line or in the window.";

    private static readonly JsonSerializerOptions Writing = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Writes a test of a figure, or changes the one there is.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="figureOfMerit">The figure, as <c>einzel schema --study</c> lists them.</param>
    /// <param name="value">What it should be, or null for what it is now.</param>
    /// <param name="tolerance">How far off it may be, as a fraction of the value; of a value of zero, in its own unit.</param>
    /// <param name="project">The project the test goes in.</param>
    /// <param name="unit">The unit of <paramref name="value"/>, or null for the figure's own.</param>
    /// <param name="about">Where the value comes from, or null.</param>
    /// <param name="dryRun">Whether to measure and write nothing.</param>
    /// <returns>The test, and whether it holds now.</returns>
    /// <exception cref="EinzelException">The model, the figure or the value does not make a test, or the file is somebody else's.</exception>
    public static ExpectOutcome Execute(
        string modelPath, string figureOfMerit, double? value, double? tolerance, ProjectLayout project,
        string? unit = null, string? about = null, bool dryRun = false)
    {
        var (model, path, existing) = Find(modelPath, figureOfMerit, project);

        if (tolerance is { } within && !(within > 0.0 && double.IsFinite(within)))
        {
            throw Refused("tolerance", "a tolerance is a fraction above zero", "0.01 allows a hundredth of the value either way");
        }

        if (value is { } given && !double.IsFinite(given))
        {
            throw Refused("value", "the value expected is a finite number", "give one, or leave it out for what the model gives now");
        }

        var figure = FiguresOfMerit.Describe(figureOfMerit);

        if (value is null && unit is not null)
        {
            throw Refused("unit", "a unit is of a value, and none is given", "give --value too, or leave --unit out");
        }

        if (unit is not null && !(UnitRegistry.TryResolve(unit, out var known) && known?.Dimension == figure.Dimension))
        {
            throw Refused("unit", $"{figureOfMerit} is in {figure.Unit}, and '{unit}' is not a unit of that kind", $"give the value in {figure.Unit}, or leave --unit out");
        }

        var validation = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(model)), null, Path.GetDirectoryName(model));

        if (validation.Model is not { } compiled || !validation.IsValid)
        {
            throw new EinzelException(validation.Errors);
        }

        // What an earlier one says of its own stays, unless this says otherwise.
        var was = existing?.Expect?[0];
        var expectation = (was ?? new ExpectationDocument()) with
        {
            FigureOfMerit = figureOfMerit,
            Unit = unit ?? figure.Unit,
            Value = value ?? 0.0,
            Tolerance = tolerance ?? was?.Tolerance ?? DefaultTolerance,
        };

        var found = TestCommand.Check(compiled, expectation);

        if (value is null)
        {
            if (found.Observed is not { } now)
            {
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.ValueOutOfBounds,
                    Path = FlagPath.Of("figure"),
                    Constraint = $"the model gives no {figureOfMerit} now, so there is nothing to expect",
                    Suggestion = "say what it should be, with --value",
                });
            }

            expectation = expectation with { Value = now };
            found = found with { Expected = now, RelativeError = 0.0, Passed = true };
        }

        // Where a value came from is no longer true of one measured in its place.
        var own = value is not null && existing?.Description is { } said && said != AsMeasured ? said : null;

        var document = new TestDocument
        {
            SchemaVersion = "0.1",
            Name = existing?.Name ?? $"{Path.GetFileNameWithoutExtension(model)} {figureOfMerit}",
            Description = string.IsNullOrWhiteSpace(about) ? own ?? (value is null ? AsMeasured : AsGiven) : about.Trim(),
            Model = Path.GetRelativePath(Path.GetDirectoryName(path)!, model).Replace('\\', '/'),
            Expect = [expectation],
        };

        if (!dryRun)
        {
            ArtifactFiles.WriteText(null, path, JsonSerializer.Serialize(document, Writing) + "\n", model);
        }

        return new ExpectOutcome(model, path, figureOfMerit, found, existing is not null, !dryRun);
    }

    /// <summary>Takes away the test of a figure that this wrote.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="figureOfMerit">The figure.</param>
    /// <param name="project">The project.</param>
    /// <param name="dryRun">Whether to leave it there.</param>
    /// <returns>Which file.</returns>
    /// <exception cref="EinzelException">There is none, or the file is not of this kind.</exception>
    public static ExpectOutcome Remove(string modelPath, string figureOfMerit, ProjectLayout project, bool dryRun = false)
    {
        var (model, path, existing) = Find(modelPath, figureOfMerit, project);

        if (existing is null)
        {
            throw Refused("figure", $"there is no test of {figureOfMerit} at {path}", "'einzel test' lists the project's tests; one written by hand is removed by hand");
        }

        if (!dryRun)
        {
            ArtifactFiles.Writing("/tests", path, () => File.Delete(path));
        }

        return new ExpectOutcome(model, path, figureOfMerit, null, Replaced: true, !dryRun);
    }

    /// <summary>What a model's own tests expect of it, by figure.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="project">The project.</param>
    /// <returns>Those this command wrote; one written by hand is not among them.</returns>
    public static IReadOnlyDictionary<string, ExpectationDocument> Of(string modelPath, ProjectLayout project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var held = new Dictionary<string, ExpectationDocument>(StringComparer.Ordinal);

        if (!Directory.Exists(project.Tests))
        {
            return held;
        }

        var model = Path.GetFullPath(modelPath);

        foreach (var figure in FiguresOfMerit.All)
        {
            if (Read(PathOf(model, figure.Name, project), model, figure.Name) is { Expect: [var expectation] })
            {
                held[figure.Name] = expectation;
            }
        }

        return held;
    }

    private static (string Model, string Path, TestDocument? Existing) Find(string modelPath, string figureOfMerit, ProjectLayout project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(project);

        var model = Path.GetFullPath(modelPath);
        FiguresOfMerit.Describe(figureOfMerit);

        var path = PathOf(model, figureOfMerit, project);
        var existing = Read(path, model, figureOfMerit);

        return existing is null && File.Exists(path)
            ? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = "/tests",
                Constraint = $"{path} is already there and is not a test of this model's {figureOfMerit} alone, so it is left as it is",
                Suggestion = "rename it, or change it in an editor",
            })
            : (model, path, existing);
    }

    private static string PathOf(string model, string figure, ProjectLayout project) =>
        Path.Combine(project.Tests, $"{Path.GetFileNameWithoutExtension(model)}-{figure}.json");

    private static TestDocument? Read(string path, string model, string figure)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var test = TestCommand.Read(File.ReadAllText(path));

            return test is { Model: { } of, Expect: [{ } only] } && only.FigureOfMerit == figure
                && (only.Unit is not { } unit || (UnitRegistry.TryResolve(unit, out var known) && known?.Dimension == FiguresOfMerit.Describe(figure).Dimension))
                && ArtifactFiles.Same(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, of)), model)
                ? test
                : null;
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static EinzelException Refused(string flag, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.ValueOutOfBounds,
        Path = FlagPath.Of(flag),
        Constraint = constraint,
        Suggestion = suggestion,
    });

    /// <summary>What is expected, in another unit of its kind.</summary>
    /// <param name="expectation">What is expected.</param>
    /// <param name="unit">The unit wanted.</param>
    /// <returns>The value in that unit.</returns>
    public static double In(ExpectationDocument expectation, string unit)
    {
        ArgumentNullException.ThrowIfNull(expectation);

        return expectation.Unit is not { } own || own == unit
            ? expectation.Value
            : Quantity.From(expectation.Value, own).SiValue / Quantity.From(1.0, unit).SiValue;
    }

    /// <summary>Whether a figure already measured is what a test expects, without measuring it again.</summary>
    /// <param name="expectation">What is expected.</param>
    /// <param name="value">The figure.</param>
    /// <param name="unit">The unit it is in.</param>
    /// <returns>What <c>einzel test</c> would say of that value.</returns>
    public static bool Holds(ExpectationDocument expectation, double value, string unit)
    {
        ArgumentNullException.ThrowIfNull(expectation);

        // Of a value of zero the tolerance is a difference in the test's own unit.
        var own = expectation.Unit ?? unit;
        var observed = own == unit ? value : Quantity.From(value, unit).SiValue / Quantity.From(1.0, own).SiValue;

        return TestCommand.Off(expectation.Value, observed) <= expectation.Tolerance;
    }

    /// <summary>What came of it, in a line.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>What is expected, and whether the model gives it now.</returns>
    public static string Says(ExpectOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        if (outcome.Found is not { } found)
        {
            return $"{outcome.FigureOfMerit} is no longer tested";
        }

        var expected = $"{outcome.FigureOfMerit} should be {Within(found.Expected, found.Unit, found.Tolerance)}";

        return found.Observed is { } now
            ? expected + string.Create(CultureInfo.InvariantCulture, $"; it is {now:G6} now, which {(found.Passed ? "holds" : "does not hold")}")
            : expected + "; the model gives none now, so it does not hold";
    }

    /// <summary>A value and how far off it may be, in words.</summary>
    /// <param name="value">The value.</param>
    /// <param name="unit">Its unit.</param>
    /// <param name="tolerance">The tolerance, as a test holds it.</param>
    /// <returns>For example <c>10.2 us within 1%</c>.</returns>
    public static string Within(double value, string unit, double tolerance)
    {
        var of = unit == "1" ? string.Empty : " " + unit;

        // A fraction of nothing is nothing, so a test of zero is held to the tolerance as it stands.
        return value == 0.0
            ? string.Create(CultureInfo.InvariantCulture, $"0{of} within {tolerance:G6}{of}")
            : string.Create(CultureInfo.InvariantCulture, $"{value:G6}{of} within {100.0 * tolerance:G6}%");
    }
}
