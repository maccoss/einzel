using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>The window's sentences and the names it shows.</summary>
public sealed class WordsTests
{
    [Theory]
    [InlineData("boreRadius", "bore radius")]
    [InlineData("gap", "gap")]
    [InlineData("mirrorU1", "mirror U1")]
    [InlineData("rodRF", "rod RF")]
    [InlineData("rodRF2", "rod RF2")]
    [InlineData("detectorX", "detector X")]
    [InlineData("launchX", "launch X")]
    [InlineData("focusingC2", "focusing |C2|")]
    [InlineData("driftDCVolts", "drift DC volts")]
    [InlineData("hpLength", "hp length")]
    [InlineData("v12", "v12")]
    [InlineData("θ", "θ")]
    [InlineData("Δt", "Δt")]
    [InlineData("größe", "größe")]
    [InlineData("rodGröße", "rod größe")]
    [InlineData("rod_ratio", "rod ratio")]
    [InlineData("__", "__")]
    public void ANameIsSpacedIntoItsWords(string name, string expected) =>
        Assert.Equal(expected, Words.Of(name));

    [Theory]
    [InlineData(1, 0, 0, "The ion reached the detector.")]
    [InlineData(12, 0, 0, "All 12 ions drawn reached the detector.")]
    [InlineData(0, 1, 0, "The ion was lost: it ended on ring-4.")]
    [InlineData(0, 0, 1, "The ion was still in flight when the run ended.")]
    [InlineData(3, 1, 0, "Of 4 ions drawn, 3 reached the detector, 1 was lost.")]
    [InlineData(3, 2, 1, "Of 6 ions drawn, 3 reached the detector, 2 were lost, 1 was still in flight at the end.")]
    public void ThePictureSaysWhatBecameOfTheIons(int arrived, int lost, int unfinished, string expected)
    {
        TrajectoryPath Path(PathEnd end, string fate) => new([[0, 0, 0], [1, 0, 0]], [1, 1], fate) { End = end };

        Assert.Equal(expected, Words.Picture(Scene(
        [
            .. Enumerable.Repeat(Path(PathEnd.Arrived, "arrived"), arrived),
            .. Enumerable.Repeat(Path(PathEnd.Lost, "ring-4"), lost),
            .. Enumerable.Repeat(Path(PathEnd.Unfinished, "MaximumFlightTimeReached"), unfinished),
        ])));
    }

    /// <summary>A point with no value says why, and not which code and key of the file it is filed under.</summary>
    [Fact]
    public void WhyAPointHasNoValueIsWords()
    {
        var error = new Einzel.Core.Errors.EinzelError
        {
            Code = "VALUE_OUT_OF_BOUNDS", Path = "/parameters/boxLength", Constraint = "it lies outside 1 to 2000 mm", Suggestion = "bring it inside",
        };

        Assert.Equal("it lies outside 1 to 2000 mm - bring it inside", Words.Failure(error.ToString()));
        Assert.Equal("no ion of 30 arrived", Words.Failure("no ion of 30 arrived"));
    }

    /// <summary>What the engine advises writing in the file is said as the window's boxes take it.</summary>
    [Theory]
    [InlineData("add {\"value\": 28.0134, \"unit\": \"Da\"} for nitrogen", "add 28.0134 Da for nitrogen")]
    [InlineData("add {\"zeroField\": {\"value\": 2.0, \"unit\": \"cm^2/(V s)\"}}, or give the gas", "add 2.0 cm^2/(V s), or give the gas")]
    [InlineData("supply {\"value\": [x, y, z], \"unit\": \"...\"}", "supply x, y, z and their unit")]
    [InlineData("supply {\"value\": ..., \"unit\": \"...\"}", "supply a value and its unit")]
    [InlineData("supply {\"value\": [1, 0, 0]}", "supply 1, 0, 0")]
    [InlineData("raise it above {n}", "raise it above {n}")]
    [InlineData("reverse /detector/normal, or move the source", "reverse \"detector faces x, y, z\", or move the source")]
    [InlineData("shorten /transport/maximumFlightTime or see /nothing/of/ours", "shorten \"longest flight\" or see /nothing/of/ours")]
    [InlineData("a file such as C:/models/source/position or 5 m/s", "a file such as C:/models/source/position or 5 m/s")]
    public void AValueIsAdvisedAsItIsTyped(string engine, string window)
    {
        Assert.Equal(window, Words.AsTyped(engine));

        var error = new Einzel.Core.Errors.EinzelError { Code = "X", Path = "/a", Constraint = "it is missing.", Suggestion = engine };
        Assert.Equal("it is missing - " + window, Words.Refusal(new AggregateException(new Einzel.Core.Errors.EinzelException(error))));
    }

    /// <summary>What is wrong with a model is said first, and then where in its text.</summary>
    [Theory]
    [InlineData("/source/position", "the source starts inside 'plate'.", "The source starts inside 'plate' (the settings \"start x, y, z\").")]
    [InlineData("/fields/0/solve/electrodes/2", "two electrodes share metal", "Two electrodes share metal (in the text: fields / 0 / solve / electrodes / 2).")]
    [InlineData("/", "a model has a source", "A model has a source.")]
    [InlineData("/transport/gas/mass", "a gas must declare the mass of one neutral", "A gas must declare the mass of one neutral (the setting \"gas molecule mass\").")]
    [InlineData("/parameters/boreRadius", "boreRadius is more than 5 mm", "boreRadius is more than 5 mm (the setting \"bore radius\").")]
    public void WhatIsWrongComesBeforeWhereItIs(string path, string constraint, string expected) =>
        Assert.Equal(expected, Words.Problem(new Einzel.Core.Errors.EinzelError { Code = "X", Path = path, Constraint = constraint }));

    /// <summary>A flight the calculation gave up on is not one still in flight.</summary>
    [Fact]
    public void AFlightThatWasNotFinishedIsSaidToBeThat()
    {
        TrajectoryPath held = new([[0, 0, 0], [1, 0, 0]], [1, 1], "MaximumFlightTimeReached");
        var stopped = held with { GaveUp = true };

        Assert.StartsWith("The calculation stopped", Words.Picture(Scene([stopped])), StringComparison.Ordinal);
        Assert.Equal(
            "Of 3 ions drawn, 0 reached the detector, 1 was still in flight at the end, and the calculation stopped before 2 were finished.",
            Words.Picture(Scene([held, stopped, stopped])));
    }

    /// <summary>Control or Command alone, so neither AltGr, which is Control and Alt, is taken, but for the Shift that makes Z redo.</summary>
    [Fact]
    public void AShortcutIsOneModifierAndNoOther()
    {
        foreach (var (key, asked) in new[] { ('Z', Shortcut.Undo), ('O', Shortcut.Open), ('F', Shortcut.Find), ('Y', Shortcut.Redo), ('Q', Shortcut.None) })
        {
            Assert.Equal(asked, Shortcuts.For(key, control: true, command: false, alt: false, shift: false));
            Assert.Equal(asked, Shortcuts.For(key, control: false, command: true, alt: false, shift: false));

            Assert.Equal(Shortcut.None, Shortcuts.For(key, control: false, command: false, alt: false, shift: false));
            Assert.Equal(Shortcut.None, Shortcuts.For(key, control: true, command: false, alt: true, shift: false));
            Assert.Equal(key == 'Z' ? Shortcut.Redo : Shortcut.None, Shortcuts.For(key, control: true, command: false, alt: false, shift: true));
            Assert.Equal(Shortcut.None, Shortcuts.For(key, control: true, command: true, alt: false, shift: false));
        }
    }

    /// <summary>A density is not an instrument that lost every ion.</summary>
    [Fact]
    public void ADensityIsSaidToHaveNoFlights()
    {
        Assert.Contains("density", Words.Picture(Scene([]) with { ProducesTrajectories = false }), StringComparison.Ordinal);
        Assert.Equal("No ions were drawn.", Words.Picture(Scene([])));
    }

    /// <summary>The heading is the file and not the folders above it.</summary>
    [Fact]
    public void TheHeadingNamesTheFile() =>
        Assert.Equal("lens.json   ·   no electrodes", Words.Heading(Scene([])));

    private static ViewportOutcome Scene(IReadOnlyList<TrajectoryPath> paths) => new(
        Path.Combine("a", "b", "lens.json"), paths, true, null, null, [], [], null, null, [], null, null, null, []);
}

/// <summary>How a row of the settings list reads.</summary>
public sealed class ParameterRowTests
{
    /// <summary>A calculated length is in the unit it is declared in, beside the ones it came from.</summary>
    [Fact]
    public void ACalculatedValueIsInItsDeclaredUnit()
    {
        var row = new ParameterRow(new ParameterOutline(
            "outerRadius", null, "boreRadius + wallThickness", "mm", 0.012, null, null, "The outside.", false));

        Assert.Equal("12", row.Calculated);
        Assert.Equal("mm", row.UnitShown);
        Assert.Equal(("= boreRadius + wallThickness", string.Empty), (row.InBox, row.Detail));
        Assert.Equal("outerRadius - The outside.", row.About);
    }

    /// <summary>The format writes a plain number's unit as 1, and a reader is not shown it.</summary>
    [Fact]
    public void APlainNumberHasNoUnit()
    {
        var row = new ParameterRow(new ParameterOutline("cellsPerRadius", 24, null, "1", 24, 4, 128, null, true));

        Assert.Equal("4 to 128", row.Bounds);
        Assert.Equal(string.Empty, row.UnitShown);
        Assert.Equal(string.Empty, row.Calculated);
        Assert.Equal("0.0366", Words.WithUnit("0.0366", "1"));
        Assert.Equal("8.39 us", Words.WithUnit("8.39", "us"));
    }
}
