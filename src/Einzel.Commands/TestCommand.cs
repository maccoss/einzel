using System.Text.Json;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Core.Units;
using Einzel.Project;

namespace Einzel.Commands;

/// <summary>One thing a test file expects of a model.</summary>
public sealed record ExpectationDocument
{
    /// <summary>Which figure of merit. See <see cref="FiguresOfMerit"/>.</summary>
    public string? FigureOfMerit { get; init; }

    /// <summary>The value it should take.</summary>
    public double Value { get; init; }

    /// <summary>Unit of <see cref="Value"/>; must match the figure's dimension.</summary>
    public string? Unit { get; init; }

    /// <summary>
    /// How far off it may be, as a fraction of the expected value.
    /// </summary>
    /// <remarks>
    /// Relative rather than absolute, because that is how the accuracy budget is
    /// written: ACC-1 is one part in a million of a flight time, not a number of
    /// nanoseconds. A tolerance stated absolutely stops meaning the same thing the
    /// moment the geometry is scaled.
    /// </remarks>
    public double Tolerance { get; init; } = 1e-6;

    /// <summary>Fractional energy spread for the ensemble figures of merit.</summary>
    public double EnergySpread { get; init; } = FiguresOfMerit.DefaultEnergySpread;

    /// <summary>How many ions the ensemble figures of merit launch.</summary>
    public int Ions { get; init; } = FiguresOfMerit.DefaultIons;
}

/// <summary>
/// A test: a model, and what it should produce.
/// </summary>
/// <remarks>
/// <para>
/// EX-1 asks the example corpus for "a prose description, expected results, and
/// assertion tolerances". This is the shape those take in a project, and it is
/// what lets an agent establish that an edit did not break something - which is
/// the difference between editing a model and guessing at one.
/// </para>
/// <para>
/// Deliberately not a study. A study asks a question; a test asserts an answer
/// that is already known, usually from a closed form, and its value is that it
/// fails.
/// </para>
/// </remarks>
public sealed record TestDocument
{
    /// <summary>The schema version this document is written against.</summary>
    public string SchemaVersion { get; init; } = "0.1";

    /// <summary>A short name, used in reporting.</summary>
    public string? Name { get; init; }

    /// <summary>What this establishes, and where the expected value comes from.</summary>
    public string? Description { get; init; }

    /// <summary>The model under test, relative to this file.</summary>
    public string? Model { get; init; }

    /// <summary>What it should produce.</summary>
    public IReadOnlyList<ExpectationDocument>? Expect { get; init; }
}

/// <summary>One assertion, and how it went.</summary>
/// <param name="FigureOfMerit">Which figure was measured.</param>
/// <param name="Unit">The unit both values are in.</param>
/// <param name="Expected">What the test expected.</param>
/// <param name="Observed">What the model produced, or null when nothing arrived.</param>
/// <param name="RelativeError">How far off, as a fraction.</param>
/// <param name="Tolerance">How far off it was allowed to be.</param>
/// <param name="Passed">Whether it held.</param>
public sealed record Assertion(
    string FigureOfMerit,
    string Unit,
    double Expected,
    double? Observed,
    double? RelativeError,
    double Tolerance,
    bool Passed)
{
    /// <summary>
    /// Every warning computing the figure earned, once per code, in the order first met.
    /// </summary>
    /// <remarks>
    /// GRD-2: a number a test asserts on is a number like any other, and what qualified it
    /// travels with it. An assertion that passed on arrivals an unbounded detector counted
    /// outside the instrument passed on a condition, and the condition is named here. A
    /// warning never changes whether the assertion passed - taint, never block.
    /// </remarks>
    public IReadOnlyList<ValidityWarning> Warnings { get; init; } = [];
}

/// <summary>One test file, and how it went.</summary>
public sealed record TestResult
{
    /// <summary>The test file, relative to the project root.</summary>
    public required string Path { get; init; }

    /// <summary>Its name, or the file stem when it has none.</summary>
    public required string Name { get; init; }

    /// <summary>Every assertion, in document order.</summary>
    public required IReadOnlyList<Assertion> Assertions { get; init; }

    /// <summary>Why the whole file failed, when it did not get as far as asserting.</summary>
    public string? Failure { get; init; }

    /// <summary>Whether every assertion held.</summary>
    public bool Passed => Failure is null && Assertions.All(a => a.Passed);
}

/// <summary>The outcome of running a project's tests.</summary>
public sealed record TestOutcome
{
    /// <summary>The project root.</summary>
    public required string Root { get; init; }

    /// <summary>One entry per test file, ordered by path.</summary>
    public required IReadOnlyList<TestResult> Tests { get; init; }

    /// <summary>How many passed.</summary>
    public int Passed => Tests.Count(t => t.Passed);

    /// <summary>Whether every test passed, and there was at least one.</summary>
    /// <remarks>
    /// The count matters as much as the verdict. "Every test passed" over an empty
    /// list is true and useless, and it is the third place in this codebase where
    /// that shape appeared - after 'solve' answering converged for a model it had
    /// skipped, and a test asserting nothing but that a number was non-zero. A
    /// project with no tests is not a passing project; it is one nobody has checked.
    /// </remarks>
    public bool AllPassed => Tests.Count > 0 && Tests.All(t => t.Passed);
}

/// <summary>Runs the tests in a project.</summary>
public static class TestCommand
{
    private static readonly JsonSerializerOptions Reading = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Runs every test in a project.</summary>
    /// <param name="root">The project root.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentException"><paramref name="root"/> is null or blank.</exception>
    public static TestOutcome Execute(string root) => Execute(root, null, CancellationToken.None);

    /// <summary>Runs every test in a project, saying which it is on and stopping when asked.</summary>
    /// <param name="root">The project root.</param>
    /// <param name="reached">Told before each: its name, how many are done, and of how many. Null to say nothing.</param>
    /// <param name="stopping">Heard between one test and the next, never part way through a solve.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentException"><paramref name="root"/> is null or blank.</exception>
    /// <exception cref="OperationCanceledException">It was stopped, and there is no outcome: part of a project's tests passing is not the project passing.</exception>
    public static TestOutcome Execute(string root, Action<string, int, int>? reached, CancellationToken stopping)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        var layout = new ProjectLayout(Path.GetFullPath(root));
        var tests = new List<TestResult>();

        if (!Directory.Exists(layout.Tests))
        {
            return new TestOutcome { Root = layout.Root, Tests = tests };
        }

        // Recursive, because a project that groups its tests into folders was
        // getting silence and exit 0 rather than the tests it wrote. A discovery
        // rule that quietly matches less than the author meant is the same failure
        // as a vacuous pass, arriving by a different route.
        var files = Directory.GetFiles(layout.Tests, "*.json", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);

        // The field too, while one test after another is of the same model.
        using var once = Fields.FieldAssembly.ShareWithin();
        LastModel? last = null;

        foreach (var file in files)
        {
            stopping.ThrowIfCancellationRequested();
            reached?.Invoke(Path.GetFileNameWithoutExtension(file), tests.Count, files.Length);
            tests.Add(RunOne(layout, file, ref last));
        }

        return new TestOutcome { Root = layout.Root, Tests = tests };
    }

    /// <summary>The model the last test was of, with the text it was compiled from.</summary>
    /// <remarks>
    /// Several tests of one model are the ordinary project, and each compiled it anew and so solved
    /// its field anew. By the text as well as the path: the file may be edited while tests run. And
    /// by what the files it reads hold - a magnetic map, a part's mesh, a gas flow, recorded ions -
    /// which are compiled into the model and change without its text changing.
    /// </remarks>
    private sealed record LastModel(string Path, string Text, string Inputs, CompiledModel Model);

    /// <summary>What each file a model reads holds, or null where one of them cannot be read.</summary>
    private static string? InputsOf(ModelDocument document, string modelPath)
    {
        try
        {
            return string.Join('\n', RunInputs.ImportedPaths(document)
                .Select(named => Path.GetFullPath(named, Path.GetDirectoryName(modelPath)!))
                .Select(file => $"{file} {ContentHash.OfInputFile(file)}"));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static TestResult RunOne(ProjectLayout layout, string path, ref LastModel? last)
    {
        var relative = Path.GetRelativePath(layout.Root, path);
        var name = Path.GetFileNameWithoutExtension(path);

        TestDocument? test;

        try
        {
            test = Read(File.ReadAllText(path));
        }
        catch (JsonException failure)
        {
            return Broken(relative, name, $"not valid JSON: {failure.Message}");
        }

        if (test is null || string.IsNullOrWhiteSpace(test.Model))
        {
            return Broken(relative, name, "a test names the model it tests");
        }

        if (test.Expect is not { Count: > 0 })
        {
            // A test that asserts nothing passes, which is worse than failing: it
            // is a green tick standing for no evidence at all.
            return Broken(relative, name, "a test with no expectations asserts nothing and would always pass");
        }

        var modelPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path) ?? ".", test.Model));

        if (!File.Exists(modelPath))
        {
            return Broken(relative, test.Name ?? name, $"the model is missing: {test.Model}");
        }

        CompiledModel model;

        try
        {
            var text = File.ReadAllText(modelPath);

            var document = Io.ModelJson.Parse(text);

            // Read before the model is compiled: a file changed in between is then seen as changed.
            var inputs = InputsOf(document, modelPath);

            if (last is null || inputs is null || last.Path != modelPath || last.Text != text || last.Inputs != inputs)
            {
                var validation = ModelValidator.Validate(document, null, Path.GetDirectoryName(modelPath));

                if (!validation.IsValid)
                {
                    return Broken(relative, test.Name ?? name, $"the model does not validate: {validation.Errors[0].Constraint}");
                }

                last = new LastModel(modelPath, text, inputs ?? string.Empty, validation.Model!);
            }

            model = last.Model;
        }
        catch (EinzelException failure)
        {
            return Broken(relative, test.Name ?? name, $"the model does not load: {failure.Error.Constraint}");
        }

        var assertions = new List<Assertion>(test.Expect.Count);

        try
        {
            foreach (var expectation in test.Expect)
            {
                assertions.Add(Check(model, expectation));
            }
        }
        catch (EinzelException failure)
        {
            // This file's fault, or its model's: a figure there is none of, a unit that is not of it, a field that is
            // wrong. Thrown on, it took with it what every other test of the project had found.
            var found = $"expectation {assertions.Count + 1} could not be checked: {failure.Error}";

            return Broken(relative, test.Name ?? name, found)
                with { Assertions = assertions };
        }

        return new TestResult
        {
            Path = relative,
            Name = test.Name ?? name,
            Assertions = assertions,
        };
    }

    /// <summary>A test file's text as a document.</summary>
    internal static TestDocument? Read(string text) => JsonSerializer.Deserialize<TestDocument>(text, Reading);

    /// <summary>Measures one figure and holds it against what is expected of it.</summary>
    internal static Assertion Check(CompiledModel model, ExpectationDocument expectation)
    {
        var figure = FiguresOfMerit.Describe(
            expectation.FigureOfMerit ?? throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/expect/figureOfMerit",
                Constraint = "an expectation names the figure of merit it is about",
                Suggestion = $"one of: {string.Join(", ", FiguresOfMerit.All.Select(f => f.Name))}",
            }));

        // The unit is the test's to state and the figure's to agree with. A
        // mismatch is a dimensional error rather than a failed assertion, because
        // an expectation in millimeters about a flight time is not a wrong answer,
        // it is a wrong question.
        var unit = expectation.Unit ?? figure.Unit;
        var expected = Quantity.From(expectation.Value, unit);

        if (expected.Dimension != figure.Dimension)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.UnitsIncompatible,
                Path = "/expect/unit",
                Constraint = $"'{figure.Name}' is reported in {figure.Unit}, and '{unit}' is not of that dimension",
                Suggestion = $"express the expected value in {figure.Unit} or another unit of its dimension",
            });
        }

        // With a sink, so the warnings the evaluation earns reach the assertion rather than
        // stopping at the seam: without one, an assertion could pass on arrivals an unbounded
        // detector counted beyond the instrument and say nothing. Once per code, because an
        // ensemble figure may meet the same code once per member.
        var warnings = new List<ValidityWarning>();
        var codes = new HashSet<string>(StringComparer.Ordinal);

        void Report(ValidityWarning warning)
        {
            lock (warnings)
            {
                if (codes.Add(warning.Code))
                {
                    warnings.Add(warning);
                }
            }
        }

        var evaluate = FiguresOfMerit.Evaluator(
            figure.Name, expectation.EnergySpread, expectation.Ions, Report);

        // The sink carries the figure's warnings onto the assertion; it must not also turn a
        // field the engine knows is wrong into one more warning beside a passing assertion.
        // `einzel test` refused such a field before it had a sink, and still does.
        double? observed;
        var refusing = FiguresOfMerit.RefuseDefectiveField.Value;
        FiguresOfMerit.RefuseDefectiveField.Value = true;

        try
        {
            observed = evaluate(model);
        }
        finally
        {
            FiguresOfMerit.RefuseDefectiveField.Value = refusing;
        }

        if (observed is not { } value)
        {
            return new Assertion(
                figure.Name, unit, expectation.Value, null, null, expectation.Tolerance, Passed: false)
            {
                Warnings = warnings,
            };
        }

        var scale = 1.0 / Quantity.From(1.0, unit).SiValue;
        var inUnit = value * scale;

        var error = Off(expectation.Value, inUnit);

        return new Assertion(
            figure.Name,
            unit,
            expectation.Value,
            inUnit,
            error,
            expectation.Tolerance,
            error <= expectation.Tolerance)
        {
            Warnings = warnings,
        };
    }

    /// <summary>How far a figure is from what is expected of it, as a tolerance is written.</summary>
    /// <remarks>
    /// Relative to the expected value, with an absolute floor so an expectation
    /// of zero is testable at all rather than dividing by it.
    /// </remarks>
    internal static double Off(double expected, double observed) =>
        expected == 0.0 ? Math.Abs(observed) : Math.Abs(observed - expected) / Math.Abs(expected);

    private static TestResult Broken(string path, string name, string failure) => new()
    {
        Path = path,
        Name = name,
        Assertions = [],
        Failure = failure,
    };
}
