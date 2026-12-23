using Einzel.Commands;
using Einzel.Shell.Presentation;

namespace Einzel.Shell.Tests;

/// <summary>The page a window with no model open shows, and the models it remembers.</summary>
public sealed class StartPageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-start-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Every shipped instrument is offered, under the name New asks for it by, with a short word on what it is.</summary>
    [Fact]
    public void EveryShippedInstrumentIsOffered()
    {
        var templates = new ModelCatalog().Templates;
        var offered = StartPage.Instruments(templates);

        Assert.NotEmpty(offered);
        Assert.Equal(templates.Select(t => t.Name), offered.Select(o => o.Key));
        Assert.All(offered, o => Assert.InRange(o.What.Length, 20, 145));
        Assert.All(offered, o => Assert.EndsWith(".", o.What, StringComparison.Ordinal));
        Assert.Contains(offered, o => o.Title == "einzel lens");
    }

    [Theory]
    [InlineData("A lens. It focuses.", "A lens.")]
    [InlineData("A trap by Stewart et al. of 2024. It holds ions.", "A trap by Stewart et al. of 2024.")]
    [InlineData("A lens", "A lens")]
    [InlineData("Rods 0.5 mm apart. More.", "Rods 0.5 mm apart.")]
    public void ADescriptionIsCutAtItsFirstSentence(string text, string expected) =>
        Assert.Equal(expected, StartPage.FirstSentence(text));

    /// <summary>The model opened last is first, one opened again is listed once, and only so many are kept.</summary>
    [Fact]
    public void TheModelOpenedLastIsFirst()
    {
        var recent = new RecentModels(Path.Combine(_root, "deep", "recent.txt"));
        var models = Enumerable.Range(0, RecentModels.Kept + 2).Select(i => Path.Combine(_root, $"m{i}.json")).ToList();

        foreach (var model in models)
        {
            recent.Opened(model);
        }

        Assert.Equal(RecentModels.Kept, recent.Paths.Count);
        Assert.Equal(models[^1], recent.Paths[0]);

        recent.Opened(models[^3]);
        Assert.Equal([models[^3], models[^1], models[^2]], recent.Paths.Take(3));
        Assert.Equal(recent.Paths.Distinct(), recent.Paths);

        // Another window's list is the same list.
        Assert.Equal(recent.Paths, new RecentModels(Path.Combine(_root, "deep", "recent.txt")).Paths);
    }

    /// <summary>A model since deleted is not offered, and a list that cannot be kept stops nothing.</summary>
    [Fact]
    public void WhatIsGoneIsNotOffered()
    {
        var here = Path.Combine(_root, "here.json");
        File.WriteAllText(here, "{}");

        var entry = Assert.Single(StartPage.Recent([here, Path.Combine(_root, "gone.json")]));
        Assert.Equal(("here", _root, here), (entry.Title, entry.What, entry.Key));

        // Its folder is a file, so it can be neither written nor read.
        var blocked = new RecentModels(Path.Combine(here, "recent.txt"));
        blocked.Opened(here);
        Assert.Empty(blocked.Paths);
    }
}
