using System.Text.Json;
using System.Text.Json.Nodes;

using Einzel.Commands;

namespace Einzel.Cli.Tests;

/// <summary>A place in a model's text from its path, and back, and what the format says of it.</summary>
[Collection("console")]
public sealed class ModelTextTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-text").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static IEnumerable<(string Kind, string Name, string Text)> Shipped() =>
    [
        .. CatalogCommand.Templates().Entries.Select(e => ("template", e.Name, CatalogCommand.Read("template", e.Name))),
        .. CatalogCommand.Examples().Entries.Select(e => ("example", e.Name, CatalogCommand.Read("example", e.Name))),
    ];

    private static IEnumerable<(string Path, string? Name)> Paths(JsonNode? node, string path = "", string? name = null)
    {
        yield return (path, name);

        var held = node switch
        {
            JsonObject o => o.SelectMany(p => Paths(p.Value, path + "/" + p.Key, p.Key)),
            JsonArray a => a.SelectMany((v, i) => Paths(v, path + "/" + i)),
            _ => [],
        };

        foreach (var inner in held)
        {
            yield return inner;
        }
    }

    [Fact]
    public void EveryPathOfEveryShippedModelIsFoundAndFoundAgain()
    {
        var looked = 0;

        // Side by side, since each place is looked for from the start of its text.
        Parallel.ForEach(Shipped().Select((s, i) => (s.Name, s.Text, Ends: i % 2 == 0 ? "\n" : "\r\n")), one =>
        {
            var (model, shipped, ends) = one;

            // A letter of two bytes ahead of everything, so that a count of bytes is not a count of characters.
            var text = shipped.ReplaceLineEndings(ends).Replace("\"description\": \"", "\"description\": \"µé ", StringComparison.Ordinal);

            foreach (var (path, name) in Paths(JsonNode.Parse(text)).Skip(1))
            {
                var place = ModelText.Find(text, path);

                Assert.True(place is not null, $"{model} {path}");

                if (name is not null)
                {
                    Assert.StartsWith($"\"{name}\"", text[place.Start..], StringComparison.Ordinal);
                }

                Assert.Equal(text[..place.Start].Count(c => c == '\n') + 1, place.Line);
                Assert.Equal(path, ModelText.At(text, place.Start + (name is null ? 0 : 1)));
                Interlocked.Increment(ref looked);
            }
        });

        Assert.True(looked > 5000, $"{looked}");
    }

    [Fact]
    public void TheFormatHasSomethingToSayOfEveryPlaceInEveryShippedModel()
    {
        foreach (var (_, model, text) in Shipped())
        {
            foreach (var (path, _) in Paths(JsonNode.Parse(text)))
            {
                var help = ModelText.Help(path);

                Assert.True(help is not null, $"{model} {path}");
                Assert.False(string.IsNullOrWhiteSpace(help.Type));

                // The number of a requirement is for whoever writes the format, and not for whoever uses it.
                foreach (var said in help.Fields.Select(f => f.Description).Append(help.Description).OfType<string>())
                {
                    Assert.DoesNotMatch("[A-Z]{3,4}-[0-9]", said);
                }
            }
        }

        var cloud = ModelText.Help("source/cloud")!;

        Assert.Contains(cloud.Fields, f => f is { Name: "transverseSpread", Description.Length: > 0 });
        Assert.Equal("a value and its unit", ModelText.Help("/ion/massToCharge")!.Type);

        // A list is described by what goes in it.
        Assert.Contains(ModelText.Help("species")!.Fields, f => f.Name == "population");
        Assert.Null(ModelText.Help("source/cloudy"));
        Assert.Null(ModelText.Help("species/first"));
    }

    [Fact]
    public void ANameBeingTypedIsWhereTheCursorIs()
    {
        const string Unfinished = "{ \"source\": { \"position\": { \"unit\": \"mm\" }, \"clo";

        Assert.Equal("/source", ModelText.At(Unfinished, Unfinished.Length));

        const string Named = "{ \"source\": { \"cloud\" ";

        Assert.Equal("/source/cloud", ModelText.At(Named, Named.IndexOf("cloud", StringComparison.Ordinal)));
        Assert.Equal("/source/cloud", ModelText.HelpAt(Named, Named.IndexOf("cloud", StringComparison.Ordinal)).Path);

        // A place the format does not know is explained by the block it is in.
        const string Wrong = "{ \"source\": { \"cloudy\": 1 } }";

        Assert.Equal("/source", ModelText.HelpAt(Wrong, Wrong.IndexOf("cloudy", StringComparison.Ordinal)).Path);
    }

    [Fact]
    public void AnErrorIsOnTheLineItIsOn()
    {
        var path = Path.Combine(_root, "lens.json");
        var text = CatalogCommand.Read("template", "einzel-lens").ReplaceLineEndings("\n");

        Assert.True(ModelText.Check(path, text).Valid);

        int LineOf(string of) => text[..text.IndexOf(of, StringComparison.Ordinal)].Count(c => c == '\n') + 1;

        // Not JSON: the comma after the ion's block is gone, and reading stops at the next name.
        var ion = LineOf("\"ion\"");
        var lines = text.Split('\n');
        var after = Array.FindIndex(lines, ion, l => l.StartsWith("  }", StringComparison.Ordinal));

        lines[after] = "  }";

        var broken = ModelText.Check(path, string.Join('\n', lines));

        Assert.False(broken.Reads);

        var stopped = Assert.Single(broken.Problems);

        Assert.InRange(stopped.Place!.Line, after + 1, after + 3);
        Assert.DoesNotContain("BytePositionInLine", stopped.Error.Constraint, StringComparison.Ordinal);

        // A comma left over is refused, and it is the comma that is said and not how a quantity is written.
        var last = Array.FindIndex(lines, ion, l => l.StartsWith("  }", StringComparison.Ordinal));
        var over = text.Split('\n');

        over[last - 1] += ",";

        var left = ModelText.Check(path, string.Join('\n', over));
        var comma = Assert.Single(left.Problems);

        Assert.False(left.Reads);
        Assert.InRange(comma.Place!.Line, last, last + 1);
        Assert.StartsWith("a comma", comma.Error.Suggestion, StringComparison.Ordinal);

        // A name the format does not have.
        var misspelled = ModelText.Check(path, text.Replace("\"massToCharge\"", "\"massToChange\"", StringComparison.Ordinal));

        Assert.False(misspelled.Reads);

        var name = Assert.Single(misspelled.Problems);

        Assert.Equal(LineOf("\"massToCharge\""), name.Place!.Line);
        Assert.StartsWith("\"massToChange\"", text.Replace("\"massToCharge\"", "\"massToChange\"", StringComparison.Ordinal)[name.Place.Start..], StringComparison.Ordinal);
        Assert.Equal("there is no 'massToChange' in /ion", name.Error.Constraint);
        Assert.StartsWith("did you mean 'massToCharge'?", name.Error.Suggestion, StringComparison.Ordinal);

        // A field that is missing is on the line of the block it is missing from.
        var unit = ModelText.Check(path, text.Replace("\"Da\"", "\"furlong\"", StringComparison.Ordinal));

        Assert.True(unit.Reads);
        Assert.Contains(unit.Problems, p => p.Place!.Line == LineOf("\"massToCharge\""));
    }

    /// <summary>An entry of a list or a map that is null is said where it is, wherever the format has one, and a field that is null is left out.</summary>
    [Theory]
    [InlineData("{ \"parameters\": { \"a/b\": null } }", "/parameters/a~1b")]
    [InlineData("{ \"species\": [null] }", "/species/0")]
    [InlineData("{ \"fields\": [{ \"type\": \"solved2d\", \"solve\": { \"electrodes\": [null] } }] }", "/fields/0/solve/electrodes/0")]
    [InlineData("{ \"sequence\": [{ \"name\": \"a\", \"set\": { \"v\": null } }] }", "/sequence/0/set/v")]
    [InlineData("{ \"species\": null, \"source\": null }", null)]
    public void ANullEntryIsRefusedWhereItIs(string text, string? at)
    {
        var check = ModelText.Check(Path.Combine(_root, "a.json"), text);

        Assert.Equal(at is null, check.Reads);

        if (at is not null)
        {
            var (place, error) = Assert.Single(check.Problems);

            Assert.Equal(at, error.Path);
            Assert.Equal("null", text.Substring(text.IndexOf("null", StringComparison.Ordinal), 4));
            Assert.NotNull(place);
        }
    }

    [Fact]
    public void ValidateSaysTheLineAndSoDoesItsJson()
    {
        var path = Path.Combine(_root, "lens.json");
        var text = CatalogCommand.Read("template", "einzel-lens").Replace("\"Da\"", "\"furlong\"", StringComparison.Ordinal);

        File.WriteAllText(path, text);

        var line = text[..text.IndexOf("\"massToCharge\"", StringComparison.Ordinal)].Count(c => c == '\n') + 1;
        var (code, _, said) = Run("validate", path);

        Assert.Equal(1, code);
        Assert.Contains($", line {line}", said, StringComparison.Ordinal);

        var (_, json, _) = Run("validate", path, "--json");
        using var read = JsonDocument.Parse(json);

        Assert.Equal(read.RootElement.GetProperty("errors").GetArrayLength(), read.RootElement.GetProperty("lines").GetArrayLength());
        Assert.Contains(read.RootElement.GetProperty("lines").EnumerateArray(), l => l.GetInt32() == line);
    }

    [Fact]
    public void SchemaSaysWhatOnePlaceMayHold()
    {
        var (code, said, _) = Run("schema", "--field", "source/cloud");

        Assert.Equal(0, code);
        Assert.StartsWith("/source/cloud  a block", said, StringComparison.Ordinal);
        Assert.Contains("transverseSpread", said, StringComparison.Ordinal);

        var (refused, _, why) = Run("schema", "--field", "source/cloudy");

        Assert.Equal(1, refused);
        Assert.Contains("source/cloudy", why, StringComparison.Ordinal);
    }

    private static (int Code, string Out, string Error) Run(params string[] args)
    {
        var (o, e) = (Console.Out, Console.Error);
        using var said = new StringWriter();
        using var wrong = new StringWriter();

        try
        {
            Console.SetOut(said);
            Console.SetError(wrong);

            return (Program.Main(args), said.ToString(), wrong.ToString());
        }
        finally
        {
            Console.SetOut(o);
            Console.SetError(e);
        }
    }
}
