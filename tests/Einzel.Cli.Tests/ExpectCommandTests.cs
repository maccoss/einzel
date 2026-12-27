using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Project;

namespace Einzel.Cli.Tests;

/// <summary>A figure of a model made a test of the project, changed and taken away.</summary>
public sealed class ExpectCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-expect", Guid.NewGuid().ToString("N"));

    private readonly string _model;
    private readonly ProjectLayout _project;

    /// <summary>A project with a lens in it.</summary>
    public ExpectCommandTests()
    {
        Assert.Equal(0, Program.Main(["init", _root]));
        _model = Path.Combine(_root, "models", "lens.json");
        Assert.Equal(0, Program.Main(["new", _model, "--from-template", "einzel-lens"]));
        _project = new ProjectLayout(_root);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private TestResult Ran(string path) =>
        Assert.Single(TestCommand.Execute(_root).Tests, t => Path.GetFullPath(Path.Combine(_root, t.Path)) == path);

    private static string Description(string path) =>
        JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("description").GetString()!;

    private void SetCenterVolts(string volts) => Assert.Equal(0, Program.Main(["outline", _model, "--set", "centerPotential=" + volts]));

    /// <summary>With no value it holds the model to what it gives now, exactly, and fails when the model is changed.</summary>
    [Fact]
    public void WithNoValueItIsWhatTheModelGivesAndFailsOnceThatChanges()
    {
        var written = ExpectCommand.Execute(_model, "axisCrossing", null, null, _project);

        Assert.True(written is { Written: true, Replaced: false, Found.Passed: true });

        var ran = Ran(written.TestPath);
        var assertion = Assert.Single(ran.Assertions);
        Assert.True(ran.Passed);
        Assert.Equal(0.0, assertion.RelativeError);
        Assert.Equal(ExpectCommand.DefaultTolerance, assertion.Tolerance);
        Assert.Contains("not a value from elsewhere", Description(written.TestPath), StringComparison.Ordinal);

        SetCenterVolts("550");
        Assert.False(Ran(written.TestPath).Passed);
    }

    /// <summary>A value the model does not give is written all the same, and said not to hold: a test may be written before the design meets it.</summary>
    [Fact]
    public void AValueNotMetIsWrittenAndSaidNotToHold()
    {
        var outcome = ExpectCommand.Execute(_model, "axisCrossing", 20.0, 0.05, _project, "cm", "  the bench, in June ");

        Assert.True(outcome.Written);
        Assert.False(outcome.Found!.Passed);
        Assert.Contains("should be 20 cm within 5%", ExpectCommand.Says(outcome), StringComparison.Ordinal);
        Assert.Contains("does not hold", ExpectCommand.Says(outcome), StringComparison.Ordinal);
        Assert.Equal("the bench, in June", Description(outcome.TestPath));

        // In its own unit, so it is off by a third and not by a factor of ten.
        Assert.InRange(outcome.Found.Observed!.Value, 12.0, 14.0);
        Assert.False(Ran(outcome.TestPath).Passed);
    }

    /// <summary>Changing one part keeps the others, and a description is not kept of a value it is no longer about.</summary>
    [Fact]
    public void ChangingItKeepsWhatIsNotSaid()
    {
        var path = ExpectCommand.Execute(_model, "axisCrossing", 130.0, 0.05, _project, about: "the bench").TestPath;

        // A name and a number of ions given by hand stay too.
        File.WriteAllText(path, File.ReadAllText(path).Replace("lens axisCrossing", "focus", StringComparison.Ordinal).Replace("\"ions\": 21", "\"ions\": 33", StringComparison.Ordinal));

        var again = ExpectCommand.Execute(_model, "axisCrossing", 129.0, null, _project);

        Assert.True(again.Replaced);
        Assert.Equal(0.05, again.Found!.Tolerance);
        Assert.Equal("the bench", Description(path));
        Assert.Equal("focus", Ran(path).Name);
        Assert.Equal(33, ExpectCommand.Of(_model, _project)["axisCrossing"].Ions);

        ExpectCommand.Execute(_model, "axisCrossing", null, null, _project);
        Assert.Contains("not a value from elsewhere", Description(path), StringComparison.Ordinal);

        ExpectCommand.Execute(_model, "axisCrossing", 129.0, null, _project);
        Assert.DoesNotContain("not a value from elsewhere", Description(path), StringComparison.Ordinal);
    }

    /// <summary>A dry run writes nothing and takes nothing away.</summary>
    [Fact]
    public void ADryRunChangesNothing()
    {
        var would = ExpectCommand.Execute(_model, "flightTime", null, null, _project, dryRun: true);
        Assert.False(would.Written);
        Assert.False(File.Exists(would.TestPath));

        ExpectCommand.Execute(_model, "flightTime", null, null, _project);
        Assert.False(ExpectCommand.Remove(_model, "flightTime", _project, dryRun: true).Written);
        Assert.True(File.Exists(would.TestPath));

        Assert.True(ExpectCommand.Remove(_model, "flightTime", _project).Written);
        Assert.False(File.Exists(would.TestPath));
        Assert.Empty(ExpectCommand.Of(_model, _project));
    }

    /// <summary>A file of the name that is not this kind of test is never written over or removed.</summary>
    /// <param name="text">What is in it.</param>
    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "model": "../models/lens.json", "expect": [null] }""")]
    [InlineData("""{ "model": "../models/lens.json", "expect": [{ "figureOfMerit": "flightTime", "value": 1, "unit": "usec" }] }""")]
    [InlineData("""{ "model": "../models/lens.json", "expect": [{ "figureOfMerit": "flightTime", "value": 1, "unit": "mm" }] }""")]
    [InlineData("""{ "model": "../models/reflectron.json", "expect": [{ "figureOfMerit": "flightTime", "value": 1, "unit": "us" }] }""")]
    [InlineData("""{ "model": "../models/lens.json", "expect": [{ "figureOfMerit": "transmission", "value": 1 }] }""")]
    [InlineData("""{ "model": "../models/lens.json", "expect": [{ "figureOfMerit": "flightTime", "value": 1, "unit": "us" }, { "figureOfMerit": "transmission", "value": 1 }] }""")]
    public void AFileOfSomebodysOwnIsLeft(string text)
    {
        var path = Path.Combine(_project.Tests, "lens-flightTime.json");
        File.WriteAllText(path, text);

        Assert.Equal(ErrorCodes.IoRefused, Assert.Throws<EinzelException>(() => ExpectCommand.Execute(_model, "flightTime", null, null, _project)).Error.Code);
        Assert.Throws<EinzelException>(() => ExpectCommand.Remove(_model, "flightTime", _project));
        Assert.Empty(ExpectCommand.Of(_model, _project));
        Assert.Equal(text, File.ReadAllText(path));
    }

    /// <summary>What does not make a test is refused at the flag, and nothing is written.</summary>
    /// <param name="flag">The flag at fault.</param>
    /// <param name="value">The value.</param>
    /// <param name="tolerance">The tolerance.</param>
    /// <param name="unit">The unit.</param>
    [Theory]
    [InlineData("tolerance", 1.0, 0.0, null)]
    [InlineData("tolerance", 1.0, -0.1, null)]
    [InlineData("tolerance", 1.0, double.PositiveInfinity, null)]
    [InlineData("value", double.NaN, 0.1, null)]
    [InlineData("unit", null, 0.1, "us")]
    [InlineData("unit", 1.0, 0.1, "mm")]
    [InlineData("unit", 1.0, 0.1, "furlong")]
    public void WhatMakesNoTestIsRefusedAtItsFlag(string flag, double? value, double? tolerance, string? unit)
    {
        var refused = Assert.Throws<EinzelException>(() => ExpectCommand.Execute(_model, "flightTime", value, tolerance, _project, unit));

        Assert.Equal("/args/--" + flag, refused.Error.Path);
        Assert.False(File.Exists(Path.Combine(_project.Tests, "lens-flightTime.json")));
    }

    /// <summary>A figure the model does not give cannot be taken as it is, and can be asked for.</summary>
    [Fact]
    public void AFigureNotGivenHasToBeSaid()
    {
        Assert.Throws<EinzelException>(() => ExpectCommand.Execute(_model, "secularFrequencyX", null, null, _project));

        var asked = ExpectCommand.Execute(_model, "secularFrequencyX", 100.0, null, _project);
        Assert.Null(asked.Found!.Observed);
        Assert.Contains("the model gives none now", ExpectCommand.Says(asked), StringComparison.Ordinal);
    }

    /// <summary>A value of zero is held to the tolerance itself, and the words say so.</summary>
    [Fact]
    public void ZeroIsHeldToTheToleranceItself()
    {
        Assert.Equal("0 mm within 0.5 mm", ExpectCommand.Within(0.0, "mm", 0.5));
        Assert.Equal("0 within 0.5", ExpectCommand.Within(0.0, "1", 0.5));
        Assert.Equal("2 mm within 50%", ExpectCommand.Within(2.0, "mm", 0.5));
    }

    /// <summary>A figure in hand is judged as the test would judge it, whatever unit either is in.</summary>
    [Fact]
    public void AFigureInHandIsJudgedAsTheTestWouldJudgeIt()
    {
        var length = new ExpectationDocument { FigureOfMerit = "axisCrossing", Value = 20.0, Unit = "cm", Tolerance = 0.05 };
        Assert.True(ExpectCommand.Holds(length, 209.9, "mm"));
        Assert.False(ExpectCommand.Holds(length, 210.1, "mm"));
        Assert.Equal(200.0, ExpectCommand.In(length, "mm"), 1e-9);

        // Of zero, the tolerance is a difference in the test's own unit: half a centimeter.
        var none = length with { Value = 0.0, Tolerance = 0.5 };
        Assert.True(ExpectCommand.Holds(none, 4.9, "mm"));
        Assert.False(ExpectCommand.Holds(none, 5.1, "mm"));
    }

    /// <summary>Removing takes no word about what the figure should be.</summary>
    [Fact]
    public void RemovingTakesNothingElse()
    {
        ExpectCommand.Execute(_model, "flightTime", null, null, _project);

        Assert.Equal(1, Program.Main(["expect", _model, "--figure", "flightTime", "--remove", "--tolerance", "0.1"]));
        Assert.NotEmpty(ExpectCommand.Of(_model, _project));
        Assert.Equal(0, Program.Main(["expect", _model, "--figure", "flightTime", "--remove"]));
        Assert.Empty(ExpectCommand.Of(_model, _project));
    }

    /// <summary>
    /// A test that asks for a figure there is none of, or in a unit that is not of it, fails by itself: what was found before
    /// it in its file, and of every other test, is still reported.
    /// </summary>
    /// <param name="expectation">The second expectation of the file.</param>
    /// <param name="why">What its failure says.</param>
    [Theory]
    [InlineData("""{ "figureOfMerit": "flightTme", "value": 1, "tolerance": 0.1 }""", "flightTime")]
    [InlineData("""{ "figureOfMerit": "flightTime", "value": 1, "unit": "mm", "tolerance": 0.1 }""", "is reported in us")]
    [InlineData("""{ "value": 1, "tolerance": 0.1 }""", "names the figure of merit")]
    public void ATestThatCannotBeCheckedFailsAlone(string expectation, string why)
    {
        ExpectCommand.Execute(_model, "axisCrossing", null, null, _project);
        var bad = Path.Combine(_root, "tests", "aaa-first.json");
        File.WriteAllText(bad, $$"""
            { "schemaVersion": "0.1", "name": "bad", "model": "../models/lens.json",
              "expect": [ { "figureOfMerit": "axisCrossing", "value": 1, "unit": "mm", "tolerance": 1000 }, {{expectation}} ] }
            """);

        var ran = TestCommand.Execute(_root);
        var failed = Assert.Single(ran.Tests, t => t.Name == "bad");

        Assert.False(failed.Passed);
        Assert.StartsWith("expectation 2 could not be checked: ", failed.Failure, StringComparison.Ordinal);
        Assert.Contains(why, failed.Failure, StringComparison.Ordinal);
        Assert.True(Assert.Single(failed.Assertions).Passed);
        Assert.All(ran.Tests.Where(t => t != failed), t => Assert.True(t.Passed));
        Assert.True(ran.Tests.Count > 1);

        // And a person reading it is told both.
        var (output, errors) = (Console.Out, Console.Error);
        var (told, wrong) = (new StringWriter(), new StringWriter());

        try
        {
            Console.SetOut(told);
            Console.SetError(wrong);
            Assert.Equal(1, Program.Main(["test", _root]));
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(errors);
        }

        Assert.Contains(failed.Failure!, wrong.ToString(), StringComparison.Ordinal);
        Assert.Contains("expected 1,", told.ToString(), StringComparison.Ordinal);
    }
}
