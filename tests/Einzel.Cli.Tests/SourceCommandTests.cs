using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;
using Einzel.Project;

using Xunit;

namespace Einzel.Cli.Tests;

/// <summary>Starting a model's ions from what another model's run recorded, by a command.</summary>
[Collection("console")]
public sealed class SourceCommandTests : IDisposable
{
    private const string Header = "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s\n";

    private readonly string _root = Directory.CreateTempSubdirectory("einzel-sources").FullName;

    /// <summary>A project with one model of free flight along x, 100 mm of it, that records at its middle.</summary>
    public SourceCommandTests()
    {
        ProjectCommands.New(First, "example", "free-flight");
        Edit(First, root =>
        {
            root["source"]!["cloud"] = new JsonObject
            {
                ["ions"] = 40,
                ["seed"] = 3,
                ["temperature"] = new JsonObject { ["value"] = 300, ["unit"] = "K" },
                ["transverseSpread"] = new JsonObject { ["value"] = 0.2, ["unit"] = "mm" },
            };
        });
        File.WriteAllText(First, PlaneCommand.Add(First, name: "middle").Text);
        RunCommand.Execute(First, new ProjectLayout(_root), false, DateTimeOffset.UnixEpoch);
    }

    private string First => Path.Combine(_root, "models", "first.json");

    private string Recording => Path.Combine(_root, "results", "first.crossings.csv");

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>
    /// The second half of a flight, flown by a copy that starts from the recording of the first, is the flight: each ion arrives when
    /// it did, less the instant the first of them was recorded.
    /// </summary>
    [Fact]
    public void AFlightGoesOnWhereItWasRecorded()
    {
        var second = Second();
        Assert.Equal(0, Program.Main(["source", "from", second, "--file", Recording, "--in-place"]));

        var recorded = ModelJson.Parse(File.ReadAllText(second)).Source!.Recorded!;
        Assert.Equal("../results/first.crossings.csv", recorded.File);
        Assert.Equal(recorded.Pivot!.Value, recorded.Position!.Value);
        Assert.Null(recorded.Rotate);
        Assert.Null(recorded.Direction);

        Assert.StartsWith("the ions start as another run recorded them", FiguresOfMerit.WhyNone("turnAroundTime", Compiled(second)), StringComparison.Ordinal);

        var whole = Ensemble(First);
        var half = Ensemble(second);
        Assert.Equal(whole.Arrived, half.Arrived);

        // The spread of arrivals is the flight's own, which a cloud drawn again would not have.
        Assert.Equal(whole.GaussianFwhmNs!.Value, half.GaussianFwhmNs!.Value, whole.GaussianFwhmNs.Value * 1e-5);
    }

    /// <summary>
    /// Put into a model whose ions set off another way, they start where its own did and set off that way, by quarter turns; and
    /// where its own started by a formula, they do.
    /// </summary>
    /// <param name="x">Which way the second model's ions set off, along x.</param>
    /// <param name="y">And along y.</param>
    /// <param name="z">And along z.</param>
    /// <param name="about">What the recording is turned about, or nothing.</param>
    /// <param name="halfTurns">By how much.</param>
    [Theory]
    [InlineData(1.0, 0.1, 0.0, null, 0.0)]
    [InlineData(0.0, 1.0, 0.0, "z", 0.5)]
    [InlineData(0.0, -1.0, 0.0, "z", -0.5)]
    [InlineData(-1.0, 0.0, 0.0, "z", 1.0)]
    [InlineData(0.0, 0.0, 1.0, "y", -0.5)]
    [InlineData(0.0, 0.0, -1.0, "y", 0.5)]
    public void TheySetOffTheWayTheModelsOwnDid(double x, double y, double z, string? about, double halfTurns)
    {
        var second = Second();
        Edit(second, root =>
        {
            root["parameters"] = new JsonObject { ["along"] = new JsonObject { ["value"] = 7, ["unit"] = "mm" } };
            root["source"]!["position"] = new JsonObject { ["expression"] = new JsonArray("0", "2 * along", "0"), ["unit"] = "mm" };
            root["source"]!["direction"]!["value"] = new JsonArray(x, y, z);
            root["detector"]!["planePoint"]!["value"] = new JsonArray(100.0 * x, 100.0 * y, 100.0 * z);
            root["detector"]!["normal"]!["value"] = new JsonArray(-x, -y, -z);
        });

        Assert.Equal(0, Program.Main(["source", "from", second, "--file", Recording, "--plane", "middle", "--way", "through"]));

        var recorded = ModelJson.Parse(File.ReadAllText(second)).Source!.Recorded!;
        Assert.Equal("2 * along", recorded.Position!.Expression![1]);
        Assert.Equal((about, halfTurns), recorded.Rotate is null ? (null, 0.0) : (recorded.Rotate.Single().About, recorded.Rotate.Single().HalfTurns!.Value));

        var model = Compiled(second);
        Assert.Equal(14e-3, model.SourcePosition.Y, 1e-8);
        Assert.Equal(1.0, (about is null ? 1.0 : (x * model.SourceDirection.X) + (y * model.SourceDirection.Y) + (z * model.SourceDirection.Z)), 1e-3);

        // Where they are put and how they are turned are settings.
        var settings = OutlineCommand.Execute(second).Settings.Where(s => s.Path.StartsWith("source/recorded/", StringComparison.Ordinal)).ToList();
        Assert.Contains(settings, s => s.Path == "source/recorded/position/x" && s.Label == "start x" && s.Group == ModelSettings.Ions);
        Assert.Equal(about is null ? 0 : 1, settings.Count(s => s.Label == $"ions turned about {about}"));

        Assert.Equal(0, Program.Main(["outline", second, "--set", "source/recorded/population=5000", "--set", "source/recorded/position/x=3"]));
        Assert.Equal(5000, Compiled(second).Cloud.Population);
        Assert.Equal(3e-3, Compiled(second).SourcePosition.X, 1e-8);
    }

    /// <summary>
    /// A packet a hair off its heading is not turned for it, one left in place is not turned at all, and another recording chosen for a model that
    /// starts from one already goes where that one was put.
    /// </summary>
    [Fact]
    public void ATurnIsMadeOnlyWhereItIsNeeded()
    {
        var second = Second();
        Edit(second, root =>
        {
            root["source"]!["direction"]!["value"] = new JsonArray(1.0, 1.0, 0.0);
            root["detector"]!["planePoint"]!["value"] = new JsonArray(100.0, 100.0, 0.0);
            root["detector"]!["normal"]!["value"] = new JsonArray(-1.0, -1.0, 0.0);
        });
        var file = Path.Combine(_root, "results", "hair.crossings.csv");

        // Halfway between two quarter turns, and nearer the one that turns it by a hundredth of a percent.
        File.WriteAllText(file, Header + "gate,0,1,1,2,10,0,0,20000,-2,0\n");
        Assert.Null(ModelJson.Parse(SourceCommand.From(second, file).Text).Source!.Recorded!.Rotate);

        Edit(second, root =>
        {
            root["source"]!["position"]!["value"] = new JsonArray(1.0, 2.0, 3.0);
            root["source"]!["direction"]!["value"] = new JsonArray(0.0, 1.0, 0.0);
        });
        File.WriteAllText(second, SourceCommand.From(second, file).Text);
        var placed = ModelJson.Parse(File.ReadAllText(second)).Source!.Recorded!;
        Assert.NotNull(placed.Rotate);
        Assert.Equal([1.0, 2.0, 3.0], placed.Position!.Value);

        // Where the second recording's ions head along x, and the model's were turned to head along y.
        var other = ModelJson.Parse(SourceCommand.From(second, Recording).Text).Source!.Recorded!;
        Assert.Equal([1.0, 2.0, 3.0], other.Position!.Value);
        Assert.Equal("../results/first.crossings.csv", other.File);
        Assert.Equal(("z", 0.5), (other.Rotate!.Single().About, other.Rotate!.Single().HalfTurns!.Value));

        var left = ModelJson.Parse(SourceCommand.From(second, Recording, inPlace: true).Text).Source!.Recorded!;
        Assert.Null(left.Rotate);
        Assert.Equal(left.Pivot!.Value, left.Position!.Value);
    }

    /// <summary>A recording's clock is set in microseconds, and where its middle is put is a setting only where the model puts it somewhere.</summary>
    [Fact]
    public void WhatARecordingHasIsASetting()
    {
        var second = Second();
        File.WriteAllText(second, SourceCommand.From(second, Recording).Text);
        Assert.Equal(0, Program.Main(["outline", second, "--set", "source/recorded/timeZero=2"]));
        var zero = ModelJson.Parse(File.ReadAllText(second)).Source!.Recorded!.TimeZero!;
        Assert.Equal((2.0, "us"), (zero.Value, zero.Unit));

        Edit(second, root => ((JsonObject)root["source"]!["recorded"]!).Remove("position"));
        Assert.DoesNotContain(OutlineCommand.Execute(second).Settings, s => s.Path.StartsWith("source/recorded/position", StringComparison.Ordinal));
    }

    /// <summary>What a project has recorded is listed, each way apart and an ion that came through again counted once; a model's own is not.</summary>
    [Fact]
    public void WhatThereIsIsListed()
    {
        var second = Second();
        File.WriteAllText(Path.Combine(_root, "results", "trap.crossings.csv"), Header
            + "gate,0,1,1,2,-40,0,0,20000,0,0\ngate,1,1,1,2,-40,0,0,20000,0,0\ngate,0,2,-1,3,-40,1,0,-20000,0,0\ngate,0,3,1,4,-30,0,0,20000,0,0\n");
        File.WriteAllText(Path.Combine(_root, "results", "torn.crossings.csv"), "plane,ion\nx,1\n");

        var there = SourceCommand.List(second);

        Assert.Null(there.From);
        Assert.Equal(
            ["the 40 ions going through middle in first", "the 2 ions going through gate in trap, the first time any did", "the ion coming back through gate in trap"],
            there.Choices.Select(choice => choice.Said));
        Assert.Contains("torn.crossings.csv", Assert.Single(there.Unread), StringComparison.Ordinal);
        Assert.Equal(["trap", "trap"], SourceCommand.List(First).Choices.Select(c => Path.GetFileName(c.File).Split('.')[0]));

        // One that was on the other side, and so came back before it ever went through, has no first crossing that way.
        File.WriteAllText(Path.Combine(_root, "results", "torn.crossings.csv"), Header
            + "gate,0,1,1,2,-40,0,0,20000,0,0\ngate,0,2,-1,3,-40,1,0,-20000,0,0\ngate,0,3,1,4,-30,0,0,20000,0,0\n"
            + "gate,1,1,-1,2,-40,0,0,-20000,0,0\ngate,1,2,1,3,-40,0,0,20000,0,0\n");
        Assert.Equal(
            ["the ion going through gate in torn, the first time any did; 1 more that did so only later is left out", "the 2 ions coming back through gate in torn"],
            SourceCommand.List(second).Choices.Where(c => c.File.Contains("torn", StringComparison.Ordinal)).Select(c => c.Said));

        // The first time, and not the time after.
        Assert.Equal(0, Program.Main(["source", "from", second, "--file", there.Choices[1].File, "--way", "through", "--in-place", "--dry-run"]));
        var made = ModelJson.Parse(SourceCommand.From(second, there.Choices[1].File, way: "through", inPlace: true).Text).Source!.Recorded!;
        Assert.Equal(("alongNormal", 1, -40.0), (made.Direction, made.Crossing, made.Pivot!.Value[0]));
        File.WriteAllText(second, SourceCommand.From(second, there.Choices[1].File, way: "back").Text);
        Assert.Equal("againstNormal", ModelJson.Parse(File.ReadAllText(second)).Source!.Recorded!.Direction);
        Assert.Equal("the ions recorded at gate in trap, coming back", SourceCommand.List(second).From);
    }

    /// <summary>What cannot be is refused with what to do, and the file is as it was.</summary>
    [Fact]
    public void WhatCannotBeIsRefused()
    {
        var second = Second();
        var before = File.ReadAllText(second);
        var trap = Path.Combine(_root, "results", "trap.crossings.csv");
        File.WriteAllText(trap, Header + "gate,0,1,1,2,10,0,0,20000,0,0\ngate,0,2,-1,3,10,0,0,-20000,0,0\nexit,0,1,1,4,10,0,0,20000,0,0\n");
        var empty = Path.Combine(_root, "results", "empty.crossings.csv");
        File.WriteAllText(empty, Header);

        string Says(Action act) => Assert.Throws<EinzelException>(act).Message;

        Assert.Contains("several planes", Says(() => SourceCommand.From(second, trap)), StringComparison.Ordinal);
        Assert.Contains("nothing at a plane called 'door'", Says(() => SourceCommand.From(second, trap, "door")), StringComparison.Ordinal);
        Assert.Contains("both ways", Says(() => SourceCommand.From(second, trap, "gate")), StringComparison.Ordinal);
        Assert.Contains("that way", Says(() => SourceCommand.From(second, trap, "exit", "back")), StringComparison.Ordinal);
        Assert.Contains("asks for 'up'", Says(() => SourceCommand.From(second, trap, "exit", "up")), StringComparison.Ordinal);
        Assert.Contains("no ion reached", Says(() => SourceCommand.From(second, empty)), StringComparison.Ordinal);
        Assert.Contains("own run writes", Says(() => SourceCommand.From(First, Recording)), StringComparison.Ordinal);
        Assert.Contains("do not start from a recording", Says(() => SourceCommand.Reset(second)), StringComparison.Ordinal);

        // Another ion than the one recorded: the model is as it was, and why is said.
        Assert.Equal(0, Program.Main(["outline", second, "--set", "ion/massToCharge=900"]));
        var other = File.ReadAllText(second);
        Assert.NotEqual(before, other);
        Assert.NotEqual(0, Program.Main(["source", "from", second, "--file", Recording]));
        Assert.Equal(other, File.ReadAllText(second));

        File.WriteAllText(second, IonCommand.Add(second, 2000.0).Text);
        Assert.Contains("several kinds of ion", Says(() => SourceCommand.From(second, Recording)), StringComparison.Ordinal);
    }

    /// <summary>Described again, they have the place, the speed and the widths of those recorded; and where the recording is gone, the place.</summary>
    [Fact]
    public void TheyCanBeDescribedAgain()
    {
        var second = Second();
        File.WriteAllText(second, SourceCommand.From(second, Recording).Text);
        var recorded = Compiled(second);
        Assert.Equal("the ions recorded at middle in first", SourceCommand.List(second).From);

        Assert.Equal(0, Program.Main(["source", "reset", second]));
        var described = Compiled(second);

        Assert.Null(described.Cloud.Recorded);
        Assert.Equal(40, described.Cloud.Ions);
        Assert.Equal(0.0, (recorded.SourcePosition - described.SourcePosition).Length, 1e-8);
        Assert.Equal(recorded.Cloud.TransverseSpreadM, described.Cloud.TransverseSpreadM, 1e-8);
        Assert.Equal(recorded.AccelerationPotentialSi, described.AccelerationPotentialSi, recorded.AccelerationPotentialSi * 1e-5);

        // Of ions scattered along the way they go and in how fast, those widths too.
        var stretch = Path.Combine(_root, "results", "long.crossings.csv");
        File.WriteAllText(stretch, Header + "gate,0,1,1,2,-40,0,0,20000,0,0\ngate,1,1,1,2,-38,0,0,20400,0,0\n");
        File.WriteAllText(second, SourceCommand.From(second, stretch).Text);
        var stretched = Compiled(second).Cloud;
        Assert.True(stretched.LongitudinalSpreadM > 5e-4 && stretched.EnergyFractionSpread > 0.01);
        File.WriteAllText(second, SourceCommand.Reset(second).Text);
        Assert.Equal(stretched.LongitudinalSpreadM, Compiled(second).Cloud.LongitudinalSpreadM, 1e-8);
        Assert.Equal(stretched.EnergyFractionSpread, Compiled(second).Cloud.EnergyFractionSpread, 1e-5);

        File.WriteAllText(second, SourceCommand.From(second, Recording).Text);
        File.Delete(Recording);
        var gone = SourceCommand.Reset(second);
        Assert.True(gone.Outcome.Applied);
        Assert.Contains("could not be read", Assert.Single(gone.Outcome.Changed), StringComparison.Ordinal);
        File.WriteAllText(second, gone.Text);
        Assert.Equal(0.0, (recorded.SourcePosition - Compiled(second).SourcePosition).Length, 1e-8);
    }

    /// <summary>
    /// How many ions the packet really holds goes with it both ways, and what the first instant is stays for as long as the
    /// recording is the same one.
    /// </summary>
    [Fact]
    public void ThePacketHoldsAsManyIonsAsItDid()
    {
        var second = Second();
        Edit(second, root => root["source"]!["cloud"] = JsonNode.Parse(
            """{ "ions": 10, "population": 5000, "transverseSpread": { "value": 0.1, "unit": "mm" } }"""));

        File.WriteAllText(second, SourceCommand.From(second, Recording).Text);
        Assert.Equal((40, 5000), (Compiled(second).Cloud.Ions, Compiled(second).Cloud.Population));

        Edit(second, root => root["source"]!["recorded"]!["timeZero"] = JsonNode.Parse("""{ "value": 1, "unit": "us" }"""));
        var again = SourceCommand.From(second, Recording);
        Assert.Equal(1.0, ModelJson.Parse(again.Text).Source!.Recorded!.TimeZero!.Value);
        Assert.DoesNotContain("zero of time", Assert.Single(again.Outcome.Changed), StringComparison.Ordinal);

        var other = Path.Combine(_root, "results", "other.crossings.csv");
        File.Copy(Recording, other);
        var another = SourceCommand.From(second, other);
        Assert.Null(ModelJson.Parse(another.Text).Source!.Recorded!.TimeZero);
        Assert.Equal(5000, ModelJson.Parse(another.Text).Source!.Recorded!.Population);
        Assert.Contains("zero of time", Assert.Single(another.Outcome.Changed), StringComparison.Ordinal);

        var without = File.ReadAllText(second);
        File.WriteAllText(second, without.Replace("first.crossings", "gone.crossings", StringComparison.Ordinal));
        Assert.Contains("the packet's 5000", Assert.Single(SourceCommand.Reset(second).Outcome.Changed), StringComparison.Ordinal);
        File.WriteAllText(second, without);

        File.WriteAllText(second, SourceCommand.Reset(second).Text);
        Assert.Equal((40, 5000), (Compiled(second).Cloud.Ions, Compiled(second).Cloud.Population));
    }

    private string Second()
    {
        var path = Path.Combine(_root, "models", "second.json");
        ProjectCommands.New(path, "example", "free-flight");

        return path;
    }

    private EnsembleOutcome Ensemble(string path) =>
        RunCommand.Execute(path, new ProjectLayout(_root), false, DateTimeOffset.UnixEpoch).Run!.Ensemble!;

    private static CompiledModel Compiled(string path)
    {
        var read = ModelValidator.Validate(ModelJson.Parse(File.ReadAllText(path)), null, Path.GetDirectoryName(path));
        Assert.True(read.IsValid, string.Join("\n", read.Errors));

        return read.Model!;
    }

    private static void Edit(string path, Action<JsonNode> edit)
    {
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        edit(root);
        File.WriteAllText(path, root.ToJsonString());
    }

    /// <summary>Where each ion crossed once they are all taken, whichever crossing of its own it was, and so it is all of them whose middle is put.</summary>
    [Fact]
    public void TheMiddleIsOfTheIonsTaken()
    {
        var second = Second();
        var file = Path.Combine(_root, "results", "both.crossings.csv");

        File.WriteAllText(file, Header + "gate,0,1,1,2,-40,0,0,20000,0,0\ngate,1,1,-1,2,-20,0,0,-20000,0,0\ngate,1,2,1,3,-20,0,0,20000,0,0\n");
        File.WriteAllText(second, SourceCommand.From(second, file, way: "through").Text);

        var made = ModelJson.Parse(File.ReadAllText(second)).Source!.Recorded!;
        Assert.Null(made.Crossing);
        Assert.Equal(-30.0, made.Pivot!.Value[0]);
        Assert.Equal(2, Compiled(second).Cloud.Ions);
        Assert.Equal(-1.0, Compiled(second).SourcePosition.X, 1e-9);
    }

    /// <summary>A few degrees either side of a heading, most often the packet's own noise, are not a reason to turn it over about that heading.</summary>
    [Fact]
    public void AFewDegreesAreNotWorthATurn()
    {
        var second = Second();
        Edit(second, root => root["source"]!["direction"]!["value"] = new JsonArray(1.0, 0.0, -0.05));
        var file = Path.Combine(_root, "results", "hair.crossings.csv");
        File.WriteAllText(file, Header + "gate,0,1,1,2,10,0,0,20000,0,1000\n");

        Assert.Null(ModelJson.Parse(SourceCommand.From(second, file).Text).Source!.Recorded!.Rotate);
    }

    /// <summary>Where the recording a model starts from is gone, which way its ions set off is not known: a turn it had is kept, and that is said.</summary>
    [Fact]
    public void ATurnIsKeptWhereTheLastRecordingIsGone()
    {
        var second = Second();
        Edit(second, root => root["source"]!["direction"]!["value"] = new JsonArray(0.0, 1.0, 0.0));
        var gone = Path.Combine(_root, "results", "gone.crossings.csv");
        File.Copy(Recording, gone);
        File.WriteAllText(second, SourceCommand.From(second, gone).Text);
        File.Delete(gone);

        var (text, outcome) = SourceCommand.From(second, Recording);
        var made = ModelJson.Parse(text).Source!.Recorded!;
        Assert.Equal(("z", 0.5), (made.Rotate!.Single().About, made.Rotate!.Single().HalfTurns!.Value));
        Assert.Contains("turned as the recording before was", Assert.Single(outcome.Changed), StringComparison.Ordinal);
        Assert.Null(ModelJson.Parse(SourceCommand.From(second, Recording, inPlace: true).Text).Source!.Recorded!.Rotate);

        Edit(second, root => ((JsonObject)root["source"]!["recorded"]!).Remove("rotate"));
        Assert.Contains("not turned", Assert.Single(SourceCommand.From(second, Recording).Outcome.Changed), StringComparison.Ordinal);
    }

    /// <summary>What a run wrote of planes its model no longer has is not offered as what that model records, and what is there is said.</summary>
    [Fact]
    public void WhatAModelNoLongerRecordsIsNotOffered()
    {
        var second = Second();
        File.Copy(Recording, Path.Combine(_root, "results", "first.heavy.crossings.csv"));
        Assert.Equal(2, SourceCommand.List(second).Choices.Count);

        Edit(First, root => ((JsonObject)root).Remove("record"));
        var there = SourceCommand.List(second);
        Assert.Empty(there.Choices);
        Assert.Equal(2, there.Unread.Count);
        Assert.All(there.Unread, u => Assert.Contains("first records its ions at no plane now", u, StringComparison.Ordinal));

        // One nobody here made is still somebody's.
        File.Move(Recording, Path.Combine(_root, "results", "brought.crossings.csv"));
        Assert.Single(SourceCommand.List(second).Choices);
    }

    /// <summary>
    /// Recorded ions are not offered a push that flies them on one clock, which is refused of ions that start at different times, and asking
    /// for it all the same brings no cloud with it.
    /// </summary>
    [Fact]
    public void RecordedIonsAreNotOfferedOneClock()
    {
        var second = Second();
        IReadOnlyList<string> Offered() => OutlineCommand.Execute(second).Settings.Single(s => s.Path == "transport/spaceCharge").Choices!;

        Assert.Equal(["none", "direct", "pic"], Offered());
        File.WriteAllText(second, SourceCommand.From(second, Recording).Text);

        Assert.Equal(["none"], Offered());
        Assert.Empty(ModelSettings.ToGoWith(File.ReadAllText(second), "transport/spaceCharge", "direct"));
    }
}
