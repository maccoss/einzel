using Einzel.Commands;
using Einzel.Core.Results;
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
        Assert.Equal(templates.Select(t => t.Name).Where(n => !n.StartsWith("empty-", StringComparison.Ordinal)), offered.Select(o => o.Key));
        Assert.All(offered, o => Assert.InRange(o.What.Length, 20, 145));
        Assert.All(offered, o => Assert.EndsWith(".", o.What, StringComparison.Ordinal));
        Assert.Contains(offered, o => o.Title == "einzel lens");
    }

    /// <summary>
    /// A box of each kind is offered apart from the instruments, and first in the menu. Each runs as it is with nothing to be
    /// warned of, takes an electrode, and still runs with the one it came with removed.
    /// </summary>
    [Theory]
    [InlineData("empty-round-box", "ring")]
    [InlineData("empty-flat-box", "plate")]
    [InlineData("empty-3d-box", "plate")]
    public void AnInstrumentCanBeBuiltInAnEmptyBox(string box, string came)
    {
        var catalog = new ModelCatalog();
        var entry = StartPage.Boxes(catalog.Templates).Single(b => b.Key == box);

        Assert.StartsWith("empty ", entry.Title, StringComparison.Ordinal);
        Assert.Equal(StartPage.Boxes(catalog.Templates).Select(b => b.Key), catalog.Of(ModelSource.Template).Take(3).Select(t => t.Name));

        var path = Path.Combine(_root, box + ".json");
        var editor = new ElectrodeEditor(ShellSession.New(path, ModelSource.Template, box, new JournalAuthor("tester", AuthorKind.Human)));

        // Which side of one the observed order falls is the last bits of the machine's arithmetic.
        Assert.Empty(Run(path).Where(w => w.Severity != nameof(WarningSeverity.Provenance) && w.Code != "CONVERGENCE_ORDER_BELOW_NOMINAL").Select(w => w.Message));

        var shape = box == "empty-3d-box" ? "cylinder" : "rectangle";
        Assert.True(editor.Add(0, shape, editor.Form(0, shape)), editor.Status);
        _ = Run(path);

        editor.Select(new ElectrodeHolding(came, 0, false, []));
        Assert.True(editor.Remove(), editor.Status);
        Assert.DoesNotContain(ElectrodeCommand.List(path).Electrodes, e => e.Name == came);
        _ = Run(path);
    }

    private static IReadOnlyList<Einzel.Io.WarningJson> Run(string path)
    {
        var run = RunCommand.Execute(path, PlotCommand.ProjectOf(path), exportVtu: false, DateTimeOffset.UnixEpoch).Run!;

        Assert.Equal("StopConditionMet", run.Outcome);

        return run.FlightTime.Warnings;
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

    /// <summary>A server that does not answer holds up neither the caller nor the models that are there.</summary>
    [Fact]
    public async Task OneThatDoesNotAnswerHoldsUpNothing()
    {
        using var reachable = new ManualResetEventSlim();
        var offered = new List<string[]>();
        var both = new TaskCompletionSource();

        var finding = StartPage.FindRecentAsync(
            ["away.json", "one.json", "gone.json", "two.json"],
            found =>
            {
                offered.Add([.. found.Select(e => e.Title)]);

                if (found.Count == 2)
                {
                    both.TrySetResult();
                }
            },
            path =>
            {
                if (path == "away.json")
                {
                    reachable.Wait(TimeSpan.FromSeconds(60));
                }

                return path != "gone.json";
            });

        // Handed back at once, and the two that are there offered while the other is still waited for.
        Assert.False(finding.IsCompleted);
        await both.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(finding.IsCompleted);
        Assert.Equal(["one", "two"], offered[^1]);

        // Latest first, whatever order they answer in.
        reachable.Set();
        await finding.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(["away", "one", "two"], offered[^1]);
    }

    /// <summary>A model since deleted is not offered, and a list that cannot be kept stops nothing.</summary>
    [Fact]
    public async Task WhatIsGoneIsNotOffered()
    {
        var here = Path.Combine(_root, "here.json");
        File.WriteAllText(here, "{}");

        IReadOnlyList<StartEntry> offered = [];
        await StartPage.FindRecentAsync([here, Path.Combine(_root, "gone.json")], found => offered = found);

        var entry = Assert.Single(offered);
        Assert.Equal(("here", _root, here), (entry.Title, entry.What, entry.Key));

        // Its folder is a file, so it can be neither written nor read.
        var blocked = new RecentModels(Path.Combine(here, "recent.txt"));
        blocked.Opened(here);
        Assert.Empty(blocked.Paths);
    }
}
