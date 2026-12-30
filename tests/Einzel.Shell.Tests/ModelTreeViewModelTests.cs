using System.Globalization;

using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>
/// The model tree as a person meets it at the keyboard: what typing does, what it refuses,
/// and what reaches the journal (§16, MCP-1, Amendment 25).
/// </summary>
/// <remarks>
/// <para>
/// <b>Every rule here is one a screenshot cannot check.</b> A box left as it was must write
/// nothing to the journal, or tabbing through the tree records an edit per row; a comma must
/// be refused, or a German keyboard turns 4,5 kV into 45; an edit must be attributed to the
/// person rather than to nobody, or an agent on the same session cannot tell whose change it
/// is undoing. Each fails silently in a window and loudly here.
/// </para>
/// <para>
/// On the single-stage reflectron because it is the smallest model with both kinds of row:
/// three free parameters with bounds, and a gradient derived from two of them.
/// </para>
/// </remarks>
public sealed class ModelTreeViewModelTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-shell-tree", Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private (ShellSession Session, ModelTreeViewModel Tree) Open(Func<string, string>? prepare = null)
    {
        Assert.Equal(0, Einzel.Cli.Program.Main(["init", _root]));

        var path = Path.Combine(_root, "models", "mirror.json");

        Assert.Equal(
            0,
            Einzel.Cli.Program.Main(["new", path, "--from-example", "single-stage-reflectron"]));

        if (prepare is not null)
        {
            File.WriteAllText(path, prepare(File.ReadAllText(path)));
        }

        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));

        return (session, new ModelTreeViewModel(session));
    }

    private static ParameterRow Row(ModelTreeViewModel tree, string name) =>
        tree.Parameters.Single(p => p.Name == name);

    /// <summary>A value is shown with the digits it has, so that a seed can be written down and a length read back.</summary>
    [Theory]
    [InlineData(20240101, "20240101")]
    [InlineData(1234.567, "1234.567")]
    [InlineData(0.1 + 0.2, "0.3")]
    [InlineData(-0.0, "0")]
    [InlineData(2e20, "2E+20")]
    [InlineData(-1e6, "-1000000")]
    public void AValueIsShownInFull(double value, string shown) =>
        Assert.Equal(shown, new ParameterRow(new ParameterOutline("a", value, null, "1", value, null, null, null, true)).Shown);

    /// <summary>The help on a setting with a list calls each choice what the list does, in every shipped device, and leaves other words alone.</summary>
    [Fact]
    public void TheHelpCallsAChoiceWhatTheListDoes()
    {
        Directory.CreateDirectory(_root);
        var seen = new HashSet<string>();

        foreach (var name in Einzel.Library.DeviceTemplates.Names())
        {
            var path = Path.Combine(_root, name + ".json");
            ProjectCommands.New(path, "template", name);

            foreach (var setting in OutlineCommand.Execute(path).Settings.Where(s => s.Choices is not null))
            {
                var row = ParameterRow.For(setting);
                seen.Add(row.Name);

                foreach (var (word, shown) in row.Choices.Zip(row.ChoicesShown).Where(c => c.First != c.Second))
                {
                    var said = System.Text.RegularExpressions.Regex.Replace(row.Description, "\"[^\"]*\"", string.Empty);

                    Assert.DoesNotMatch($"\\b{word}\\b", said);
                    Assert.True(!setting.Description!.Contains(word, StringComparison.Ordinal) || row.Description.Contains($"\"{shown}\"", StringComparison.Ordinal), row.Description);
                }

                Assert.True(row.Matches(setting.Description!.Split(' ')[0]));
            }
        }

        Assert.Superset(new HashSet<string> { "transport/gas/model", "transport/mode", "transport/spaceCharge" }, seen);
    }

    /// <summary>An edit reaches the file through the journal, under the person's name.</summary>
    /// <remarks>
    /// <b>Three assertions about one edit, because each catches a different shortcut.</b> The
    /// file changed says it was applied; the journal entry carrying the person's name says it
    /// went through the journal rather than straight to disk, which is what lets an agent on
    /// the same session undo it; and the derived gradient moving says the tree was re-read
    /// rather than patched, which is the reason a model has a parameter surface at all.
    /// </remarks>
    [Fact]
    public void AnEditGoesThroughTheJournalUnderThePersonsName()
    {
        var (session, tree) = Open();

        var before = Row(tree, "gradient").Calculated;

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "turningDepth"), "40"));

        output.WriteLine($"gradient: {before}  ->  {Row(tree, "gradient").Calculated}");

        Assert.Equal("40", Row(tree, "turningDepth").Shown);
        Assert.Contains("\"value\": 40", File.ReadAllText(session.Journal.ModelPath), StringComparison.Ordinal);

        var entry = Assert.Single(session.Journal.Entries);
        Assert.Equal("tester", entry.Author.Name);
        Assert.Equal(AuthorKind.Human, entry.Author.Kind);
        Assert.Single(tree.Journal);

        // 4 kV over 40 mm, where it was over 50: the consequence moved with its cause.
        Assert.NotEqual(before, Row(tree, "gradient").Calculated);
        Assert.Contains("100000", Row(tree, "gradient").Calculated, StringComparison.Ordinal);

        // Amendment 25: the edit is listed as the command a person could type.
        Assert.Contains(tree.Commands, c => c.StartsWith("einzel outline ", StringComparison.Ordinal) && c.EndsWith(" --set turningDepth=40", StringComparison.Ordinal));
    }

    /// <summary>A box left as it was records nothing.</summary>
    /// <remarks>
    /// The window commits when a box loses focus, so this is what tabbing through the tree
    /// does to every row it passes. Surrounding spaces are what a careless paste leaves.
    /// </remarks>
    [Fact]
    public void ABoxLeftAsItWasRecordsNothing()
    {
        var (session, tree) = Open();

        var row = Row(tree, "capPotential");

        Assert.Equal(ParameterEdit.Unchanged, tree.Commit(row, row.Shown));
        Assert.Equal(ParameterEdit.Unchanged, tree.Commit(row, "  " + row.Shown + " "));

        Assert.Empty(session.Journal.Entries);
        Assert.False(tree.CanUndo);
    }

    /// <summary>
    /// Under a locale that writes a decimal comma, a comma is refused and a point is read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Under that locale, because nowhere else does it test anything.</b> The CLI runs
    /// globalization-invariant and this test project does not, for the same reason the shell
    /// does not: a window cannot run in that mode. So the shell is the one process where the
    /// host's locale reaches number formatting, and the check has to be made there.
    /// </para>
    /// <para>
    /// The bounds line is the half that found something: <c>OutlineCommand.BoundsText</c>
    /// formatted with the current culture, so a German desktop printed "0,1 to 20 kV" beside
    /// a box that parses "0.1" and refuses "0,1".
    /// </para>
    /// </remarks>
    [Fact]
    public void UnderADecimalCommaLocaleACommaIsRefusedAndThePointIsRead()
    {
        var (session, tree) = Open();

        var original = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Assert.Equal(",", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator);

            Assert.Equal(ParameterEdit.Refused, tree.Commit(Row(tree, "capPotential"), "4,5"));

            output.WriteLine(tree.Status);

            Assert.Contains("not a number", tree.Status, StringComparison.Ordinal);
            Assert.Empty(session.Journal.Entries);

            Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "capPotential"), "4.5"));
            Assert.Equal("4.5", Row(tree, "capPotential").Shown);

            tree.Refresh();

            output.WriteLine(Row(tree, "capPotential").Bounds);

            Assert.Equal("0.1 to 20 kV", Row(tree, "capPotential").Bounds);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    /// <summary>
    /// A number typed over a formula has the setting hold it, a formula typed in a box ties that one, and each is a line
    /// somebody could run that one undo takes back.
    /// </summary>
    [Fact]
    public void AFormulaIsTypedInABoxAndANumberOverIt()
    {
        var (session, tree) = Open();
        var before = File.ReadAllText(session.Journal.ModelPath);

        Assert.True(Row(tree, "gradient").Tied);
        Assert.Equal("= capPotential / turningDepth", Row(tree, "gradient").InBox);
        Assert.Equal(ParameterEdit.Unchanged, tree.Commit(Row(tree, "gradient"), "= capPotential / turningDepth"));
        Assert.Empty(session.Journal.Entries);

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "gradient"), "75000"));
        Assert.True(Row(tree, "gradient") is { Editable: true, Tied: false, Value: 75000 });
        Assert.Contains("einzel parameter free ", tree.Commands[^1], StringComparison.Ordinal);
        Assert.EndsWith("--name gradient --value 75000", tree.Commands[^1], StringComparison.Ordinal);

        Assert.False(tree.ShowCalculated);
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "gradient"), "=capPotential / turningDepth"));
        Assert.True(Row(tree, "gradient").Tied);
        Assert.EndsWith("--name gradient --formula \"capPotential / turningDepth\"", tree.Commands[^1], StringComparison.Ordinal);

        // Or the row just typed in would have gone from the list.
        Assert.True(tree.ShowCalculated);
        Assert.Contains(tree.Listed, r => r.Name == "gradient");

        tree.Undo();
        tree.Undo();
        Assert.Equal(before, File.ReadAllText(session.Journal.ModelPath));
    }

    /// <summary>What is no number and has a setting in it is a formula without its equals sign being asked for.</summary>
    [Fact]
    public void AFormulaNeedsNoEqualsSign()
    {
        var (_, tree) = Open();

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "gradient"), "-2 * cap potential / turningDepth"));
        Assert.EndsWith("--name gradient --formula \"-2 * capPotential / turningDepth\"", tree.Commands[^1], StringComparison.Ordinal);
        Assert.True(tree.Add("half depth", "turning depth / 2", "mm"), tree.Status);
        Assert.True(Row(tree, "halfDepth").Tied);

        Assert.Equal(ParameterEdit.Refused, tree.Commit(Row(tree, "turningDepth"), "a bit more"));
        Assert.Contains("start with = for a formula", tree.Status, StringComparison.Ordinal);
    }

    /// <summary>What cannot be worked out is refused with the reason, and the model stays as it was.</summary>
    [Theory]
    [InlineData("gradient", "= capPotental / turningDepth", "capPotental")]
    [InlineData("gradient", "= capPotential", "dimension")]
    [InlineData("gradient", "= ", "a formula is needed")]
    [InlineData("gradient", "4,5", "not a number")]
    [InlineData("gradient", "", "not a number")]
    [InlineData("turningDepth", "= gradient * 2", "")]
    [InlineData("ion/massToCharge", "= turningDepth", "takes a number")]
    public void AFormulaThatDoesNotWorkOutIsRefused(string name, string typed, string why)
    {
        var (session, tree) = Open();
        var before = File.ReadAllText(session.Journal.ModelPath);

        Assert.Equal(ParameterEdit.Refused, tree.Commit(Row(tree, name), typed));

        output.WriteLine(tree.Status);
        Assert.Contains(why, tree.Status, StringComparison.Ordinal);
        Assert.Empty(session.Journal.Entries);
        Assert.Equal(before, File.ReadAllText(session.Journal.ModelPath));
    }

    /// <summary>A setting of one's own is added in words, may be used by the others, and taken out while nothing does.</summary>
    [Fact]
    public void ASettingIsAddedUsedAndTakenOut()
    {
        var (session, tree) = Open();

        Assert.False(tree.Add(" ", "3", "mm"));
        Assert.Contains("needs a name", tree.Status, StringComparison.Ordinal);
        Assert.False(tree.Add("mirror gap", "three", "mm"));
        Assert.False(tree.Add("2 gaps", "3", "mm"));
        Assert.Empty(session.Journal.Entries);

        Assert.True(tree.Add("mirror gap", "3.5", "mm"));
        Assert.EndsWith("--name mirrorGap --unit \"mm\" --value 3.5", tree.Commands[^1], StringComparison.Ordinal);
        Assert.True(Row(tree, "mirrorGap") is { Removable: true, Value: 3.5, Unit: "mm" });

        // The gradient is worked out for the reader, and nothing in this model is worked out from it.
        Assert.All(tree.Parameters.Where(p => p.Name is not ("mirrorGap" or "gradient")), p => Assert.False(p.Removable));
        Assert.False(tree.Add("mirror gap", "4", "mm"));
        Assert.Contains("already", tree.Status, StringComparison.Ordinal);

        Assert.True(tree.Add("twice", "= mirrorGap * 2", "mm"));
        Assert.EndsWith("--name twice --unit \"mm\" --formula \"mirrorGap * 2\"", tree.Commands[^1], StringComparison.Ordinal);
        Assert.False(Row(tree, "mirrorGap").Removable);
        Assert.False(tree.Remove(Row(tree, "mirrorGap")));
        Assert.Contains("twice is worked out from it", tree.Status, StringComparison.Ordinal);

        Assert.True(tree.Remove(Row(tree, "twice")));
        Assert.EndsWith("--name twice", tree.Commands[^1], StringComparison.Ordinal);
        Assert.True(tree.Remove(Row(tree, "mirrorGap")));
        Assert.DoesNotContain(tree.Parameters, p => p.Name is "mirrorGap" or "twice");
    }

    /// <summary>A formula takes a setting's name as the list has it, the longer of two that begin alike first.</summary>
    [Fact]
    public void AFormulaMayUseTheWordsOfTheList()
    {
        var (_, tree) = Open();

        Assert.Equal("turning depth", Row(tree, "turningDepth").Label);
        Assert.True(tree.Add("turning depth margin", "2", "mm"));
        Assert.True(tree.Add("whole", "= Turning depth * 2 + turning depth margin", "mm"));
        Assert.Equal("= turningDepth * 2 + turningDepthMargin", Row(tree, "whole").InBox);
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "whole"), "= turning depth"));
        Assert.EndsWith("--formula \"turningDepth\"", tree.Commands[^1], StringComparison.Ordinal);
    }

    /// <summary>What a box takes besides a number is said with a setting of the model's own, in the same unit.</summary>
    [Fact]
    public void TheHintNamesASettingThatWouldFit()
    {
        var (_, tree) = Open();

        foreach (var row in tree.Parameters.Where(p => p is { Declared: true, Editable: true }))
        {
            if (tree.Hint(row) is { Length: > 0 } hint)
            {
                var other = Row(tree, hint.Split('=')[1].Split('*')[0].Trim());
                Assert.Equal(row.Unit, other.Unit);
                Assert.NotEqual(row.Name, other.Name);
            }
        }

        Assert.Contains("over the formula", tree.Hint(Row(tree, "gradient")), StringComparison.Ordinal);
        Assert.Empty(tree.Hint(Row(tree, "ion/massToCharge")));
        Assert.Equal(tree.Units.Distinct(), tree.Units);
        Assert.Contains("1", tree.Units);
    }

    /// <summary>
    /// A value out of its bounds applies, the tree stands with the complaint against it, and
    /// undoing it puts both back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Taint, never block, applied to input.</b> A tree that vanished when a value went
    /// invalid would disappear exactly when it is most needed, and refusing every invalid
    /// document forbids any sequence of edits that passes through one.
    /// </para>
    /// <para>
    /// The undo is the person's, by name, and is appended rather than popped: MCP-1 asks that
    /// somebody undoing something be on the record too.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnOutOfBoundsValueAppliesAndUndoPutsItBack()
    {
        var (session, tree) = Open();

        Assert.False(tree.CanUndo);

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "turningDepth"), "500"));

        output.WriteLine(tree.Status);

        Assert.False(tree.Valid);
        Assert.Equal(4, tree.Parameters.Count(p => p.Declared));
        Assert.Equal("500", Row(tree, "turningDepth").Shown);
        Assert.Contains("(the setting \"turning depth\")", tree.Status, StringComparison.Ordinal);
        Assert.True(tree.CanUndo);

        Assert.True(tree.Undo());

        Assert.True(tree.Valid);
        Assert.Equal("50", Row(tree, "turningDepth").Shown);
        Assert.False(tree.CanUndo);

        Assert.Equal(2, session.Journal.Entries.Count);
        Assert.True(session.Journal.Entries[^1].IsUndo);
        Assert.Equal("tester", session.Journal.Entries[^1].Author.Name);
        Assert.EndsWith(" --set turningDepth=50", tree.Commands[^1], StringComparison.Ordinal);
    }

    /// <summary>A screen reader hears a box's unit and bounds, not only its number.</summary>
    /// <remarks>
    /// The window names each box by its parameter and gives this as its help text, because the
    /// label beside the box is not associated with it. A value read out as "50" with no unit
    /// is the ambiguity §9 refuses in a document.
    /// </remarks>
    [Fact]
    public void EachBoxSaysItsUnitAndBoundsAloud()
    {
        var (_, tree) = Open();

        Assert.Equal("turningDepth, in mm, 5 to 200 mm", Row(tree, "turningDepth").Help);
        Assert.Equal("capPotential, in kV, 0.1 to 20 kV", Row(tree, "capPotential").Help);

        // One with no unit has what it is a number of under it, and read out.
        var spread = Row(tree, "source/cloud/energyFractionSpread");
        Assert.Equal("part of the energy: 0.01 is 1 %", spread.Detail);
        Assert.Equal("source/cloud/energyFractionSpread, part of the energy: 0.01 is 1 %, at least 0", spread.Help);
    }

    /// <summary>A redraw is listed as a command without rebuilding the rows.</summary>
    /// <remarks>
    /// The window refreshes the history whenever an action starts, and a redraw finishes
    /// while somebody may be typing in another row. Rebuilding the rows then would take the
    /// keyboard out of their box, so the rows must be the same objects afterwards.
    /// </remarks>
    [Fact]
    public async Task RefreshingTheHistoryLeavesTheRowsAlone()
    {
        var (session, tree) = Open();

        var rows = tree.Parameters.ToList();

        _ = await session.ViewportAsync();
        tree.RefreshHistory();

        Assert.Equal(rows, tree.Parameters);
        Assert.Contains(tree.Commands, c => c.StartsWith("einzel render still ", StringComparison.Ordinal));
    }

    /// <summary>The journal replays: its commands, run on the original, give the session's model.</summary>
    /// <remarks>
    /// <para>
    /// Amendment 25 says every shell action is journaled as the <c>einzel</c> invocation that
    /// would reproduce it, and this is that claim run rather than read. An edit was recorded as
    /// <c>einzel validate</c>, which reproduces nothing, and undo as <c>einzel undo</c>, which is
    /// not a verb - so a person handing their session to an agent handed over a list that, run,
    /// left the model where it began.
    /// </para>
    /// <para>
    /// Two edits, one undone, and a value that needs every digit to come back (0.1 kV is not a
    /// short binary fraction), so a spelling that rounded would replay to a different model.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheJournalReplaysAsTheCommandsItLists()
    {
        var (session, tree) = Open();
        var replay = Path.Combine(_root, "models", "replay.json");
        File.Copy(session.Journal.ModelPath, replay);

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "turningDepth"), "40"));
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "capPotential"), "3.7"));
        Assert.True(tree.Undo());
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "acceleration"), "0.30000000000000004"));

        var replayed = 0;

        foreach (var command in tree.Commands)
        {
            output.WriteLine(command);

            if (!command.StartsWith("einzel ", StringComparison.Ordinal)
                || command.StartsWith("einzel validate ", StringComparison.Ordinal))
            {
                continue;
            }

            var words = Words(command["einzel ".Length..])
                .Select(w => w == session.Journal.ModelPath ? replay : w)
                .ToArray();

            Assert.Equal(0, Einzel.Cli.Program.Main(words));
            replayed++;
        }

        Assert.Equal(4, replayed);

        var expected = Einzel.Io.ModelJson.Parse(File.ReadAllText(session.Journal.ModelPath)).Parameters!;
        var actual = Einzel.Io.ModelJson.Parse(File.ReadAllText(replay)).Parameters!;

        foreach (var (name, declared) in expected)
        {
            Assert.Equal(declared.Value, actual[name].Value);
        }

        Assert.Equal(40.0, actual["turningDepth"].Value);
        Assert.Equal(4.0, actual["capPotential"].Value);
        Assert.Equal(0.30000000000000004, actual["acceleration"].Value);
    }

    /// <summary>A change beyond the parameters is listed as one no command reproduces.</summary>
    /// <remarks>
    /// An agent on the same session may rewrite any part of the document, and undoing that
    /// is a whole-document change with no <c>einzel</c> spelling. The journal says so rather
    /// than listing a command that would do something else.
    /// </remarks>
    [Fact]
    public void AnUndoOfAChangeBeyondTheParametersSaysNoCommandReproducesIt()
    {
        var (session, tree) = Open();
        var agent = new JournalAuthor("agent", AuthorKind.Agent);
        var text = File.ReadAllText(session.Journal.ModelPath);

        session.Journal.Apply(agent, "rename", text.Replace("\"name\": \"", "\"name\": \"renamed ", StringComparison.Ordinal));

        Assert.True(tree.Undo());

        var last = tree.Commands[^1];
        output.WriteLine(last);

        Assert.StartsWith("#", last, StringComparison.Ordinal);
        Assert.Contains("no einzel command", last, StringComparison.Ordinal);
    }

    /// <summary>A parameter whose name has a space in it is journaled as one quoted word.</summary>
    /// <remarks>
    /// Nothing restricts a parameter's name to an identifier, and <c>--set spare voltage=2</c>
    /// reads as <c>--set spare</c> and a stray argument. The assignment is quoted as a path is.
    /// </remarks>
    [Fact]
    public void ANameWithASpaceReplays()
    {
        var (session, tree) = Open(SpareParameter("spare voltage"));
        var replay = Path.Combine(_root, "models", "replay.json");
        File.Copy(session.Journal.ModelPath, replay);

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "spare voltage"), "2"));

        var command = tree.Commands[^1];
        output.WriteLine(command);
        Assert.EndsWith("--set \"spare voltage=2\"", command, StringComparison.Ordinal);

        var words = Words(command["einzel ".Length..])
            .Select(w => w == session.Journal.ModelPath ? replay : w)
            .ToArray();

        Assert.Equal(0, Einzel.Cli.Program.Main(words));
        Assert.Equal(2.0, Einzel.Io.ModelJson.Parse(File.ReadAllText(replay)).Parameters!["spare voltage"].Value);
    }

    /// <summary>A name holding '=' has no --set spelling, and the journal says so.</summary>
    [Fact]
    public void ANameWithAnEqualsSignSaysNoCommandReproducesIt()
    {
        var (_, tree) = Open(SpareParameter("a=b"));

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "a=b"), "2"));

        output.WriteLine(tree.Commands[^1]);
        Assert.StartsWith("#", tree.Commands[^1], StringComparison.Ordinal);
    }

    /// <summary>An agent's change that nulls a definition is turned down, since the tree could not be built from it.</summary>
    [Fact]
    public void ANulledDefinitionIsRefusedAndTheTreeStands()
    {
        var (session, tree) = Open();
        var agent = new JournalAuthor("agent", AuthorKind.Agent);
        var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(session.Journal.ModelPath))!;
        document["parameters"]!["turningDepth"] = null;

        var refused = Assert.Throws<Einzel.Core.Errors.EinzelException>(
            () => session.Journal.Apply(agent, "null a definition", document.ToJsonString()));

        Assert.Equal("/parameters/turningDepth", refused.Error.Path);
        tree.Refresh();
        Assert.Contains(tree.Parameters, p => p.Name == "turningDepth");
    }

    // A free, unused parameter added to the reflectron, under the name given.
    private static Func<string, string> SpareParameter(string name) => text =>
    {
        var document = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        document["parameters"]![name] = new System.Text.Json.Nodes.JsonObject { ["value"] = 1.0, ["unit"] = "V" };
        return document.ToJsonString();
    };

    // A command line split as a shell would: on spaces, a double-quoted run kept as one word.
    /// <summary>Only what can be typed into is listed, until calculated values are asked for or searched for.</summary>
    [Fact]
    public void TheListIsOfSettingsUntilMoreIsAskedFor()
    {
        var (_, tree) = Open();

        Assert.All(tree.Listed, row => Assert.True(row.Editable));
        Assert.Contains(tree.Parameters, row => !row.Editable);
        Assert.Equal(tree.Parameters.Count(p => p.Declared && p.Editable), tree.Listed.Count);

        tree.ShowCalculated = true;
        Assert.Equal(tree.Parameters.Where(p => p.Declared), tree.Listed);

        tree.ShowCalculated = false;
        tree.Search = "gradient";
        Assert.Contains(tree.Listed, row => row.Name == "gradient");
    }

    /// <summary>A search finds a setting by its words, in any order, or by what it means.</summary>
    [Theory]
    [InlineData("turningDepth")]
    [InlineData("turning depth")]
    [InlineData("DEPTH turning")]
    public void ASearchFindsASettingByItsWords(string typed)
    {
        var (_, tree) = Open();
        tree.Search = typed;

        // Found in the description of another setting as well, which comes after it.
        Assert.Equal("turningDepth", tree.Listed[0].Name);
        Assert.Contains(tree.Listed, row => row.Name == "capPotential");
        Assert.DoesNotContain(tree.Listed, row => !row.Matches(typed));

        tree.Search = "no such thing";
        Assert.Empty(tree.Listed);
        Assert.Contains("no such thing", tree.ListedText, StringComparison.Ordinal);
    }

    /// <summary>An edit made while a search is on leaves the list as it was asked for.</summary>
    [Fact]
    public void AnEditKeepsTheSearch()
    {
        var (_, tree) = Open();
        tree.Search = "turningDepth";
        var listed = tree.Listed.Select(r => r.Name).ToList();

        Assert.Equal(ParameterEdit.Applied, tree.Commit(tree.Listed.First(r => r.Name == "turningDepth"), "60"));
        Assert.Equal(listed, tree.Listed.Select(r => r.Name));
        Assert.Equal("60", tree.Listed.First(r => r.Name == "turningDepth").Shown);
    }

    private static List<string> Words(string line)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        var any = false;

        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (c == ' ' && !quoted)
            {
                if (any || current.Length > 0)
                {
                    words.Add(current.ToString());
                }

                current.Clear();
                any = false;
            }
            else
            {
                current.Append(c);
            }
        }

        if (any || current.Length > 0)
        {
            words.Add(current.ToString());
        }

        return words;
    }

    /// <summary>The ion of a model that declares no parameter for it is changed in the window, and journaled as a command.</summary>
    [Fact]
    public void TheIonIsChangedLikeAnyOtherSetting()
    {
        var (session, tree) = Open();

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "ion/massToCharge"), "800"));

        Assert.Equal(800.0, Row(tree, "ion/massToCharge").Value);
        Assert.Contains("einzel outline", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Contains("ion/massToCharge=800", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Contains("m/z", tree.Journal[^1], StringComparison.Ordinal);
    }

    /// <summary>What each phase sets says so where it is listed, since what is typed there changes nothing; the phases' own values are a group.</summary>
    [Fact]
    public void ASettingEveryPhaseSetsSaysSo()
    {
        var path = Path.Combine(_root, "front.json");
        Einzel.Commands.ProjectCommands.New(path, "template", "tims-front-end");
        var tree = new ModelTreeViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));

        var gate = tree.Parameters.Single(p => p.Name == "gatePotential");
        Assert.Equal((true, false, "each phase sets this: see Phases"), (gate.Held, gate.Scannable, gate.Detail));
        Assert.DoesNotContain(tree.Parameters, p => p.Held && p.Name is not ("gatePotential" or "exitPotential"));

        tree.Group = "Phases";
        Assert.Contains(tree.Listed, r => r is { Scannable: true, Label: var l } && l.StartsWith("length of ", StringComparison.Ordinal));
        Assert.Contains(tree.Listed, r => r.Label.StartsWith("exit potential at the end of ", StringComparison.Ordinal));
    }

    /// <summary>One group is listed at a time, a search looks through them all, and the count is of what is listed.</summary>
    [Fact]
    public void SettingsAreListedAGroupAtATime()
    {
        var (_, tree) = Open();

        Assert.Equal(["Instrument", "Ions", "Gas", "Flight", "Field"], tree.Groups);
        Assert.Equal("Instrument", tree.Group);
        Assert.All(tree.Listed, row => Assert.True(row.Declared));

        tree.Group = "Ions";

        Assert.Equal("m/z", tree.Listed[0].Label);
        Assert.All(tree.Listed, row => Assert.Equal("Ions", row.Group));

        // What a formula gives is there too, saying where to change it: an ion with no energy listed looks like one that has none.
        var energy = tree.Listed.Single(row => row.Name == "source/accelerationPotential");
        Assert.True(energy.Typed);
        Assert.Contains(tree.Parameters, p => p.Declared && p.Name == energy.SetBy);

        var place = tree.Parameters.First(row => row.Elsewhere);
        tree.Group = place.Group;
        Assert.Contains(place, tree.Listed);
        Assert.False(place.Editable);
        Assert.EndsWith(", under Instrument", place.Detail, StringComparison.Ordinal);
        Assert.True(place.Elsewhere);
        Assert.Equal((ParameterRow.Instrument, true), (tree.WorkedOutFrom(place)?.Group, place.Shown.Contains(tree.WorkedOutFrom(place)!.Name, StringComparison.Ordinal)));
        Assert.All(tree.Parameters.Where(p => p.Declared || p.Editable), p => Assert.False(p.Elsewhere));

        tree.Search = "gas";

        Assert.Contains(tree.Listed, row => row.Group == "Gas");
    }

    /// <summary>
    /// A place typed over a number beside a formula becomes a setting of its own, and its row keeps its box, which then sets that.
    /// </summary>
    [Fact]
    public void ARowThatOneSettingGivesKeepsItsBox()
    {
        var path = Path.Combine(_root, "box.json");
        Directory.CreateDirectory(_root);
        ProjectCommands.New(path, "template", "empty-3d-box");

        var tree = new ModelTreeViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));
        ParameterRow Row() => tree.Parameters.Single(p => p.Name == "detector/planePoint/y");

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(), "-6"));
        Assert.True(Row().Typed);
        Assert.False(Row().Elsewhere);
        Assert.Equal(("-6", "mm", "detectorY"), (Row().Shown, Row().Unit, Row().SetBy));
        Assert.EndsWith("the same as detector Y, under Instrument", Row().Detail, StringComparison.Ordinal);
        Assert.Equal((true, "detectorY"), (Row().Scannable, Row().Varied));

        Assert.Equal(ParameterEdit.Unchanged, tree.Commit(Row(), "-6"));
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(), "-7"));
        Assert.Equal(("-7", "-7"), (Row().Shown, tree.Parameters.Single(p => p.Name == "detectorY").Shown));
        Assert.EndsWith("--set detectorY=-7", tree.Commands.Last(c => c.Contains("outline", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>A model with no parameters opens on what it does give.</summary>
    [Fact]
    public void AModelWithNoParametersOpensOnItsIons()
    {
        var path = Path.Combine(_root, "lens.json");

        Directory.CreateDirectory(_root);
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-example", "einzel-lens"]));

        var tree = new ModelTreeViewModel(new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human)));

        Assert.Equal("Ions", tree.Group);
        Assert.NotEmpty(tree.Listed);
    }

    /// <summary>A gas chosen comes with what it needs, says so, and goes with one undo.</summary>
    [Fact]
    public void AGasIsChosenWholeAndTakenBackWhole()
    {
        var (session, tree) = Open();
        var before = File.ReadAllText(session.Journal.ModelPath);
        var gas = Row(tree, "transport/gas/model");

        Assert.True(gas.Chosen);
        Assert.False(gas.Typed);
        Assert.Equal(ParameterEdit.Unchanged, tree.Choose(gas, gas.ChoiceIndex));
        Assert.Equal(ParameterEdit.Unchanged, tree.Choose(gas, -1));

        Assert.Equal(ParameterEdit.Applied, tree.Choose(gas, gas.Choices.ToList().IndexOf("hardSphere")));

        Assert.True(tree.Valid);
        Assert.Contains("gas pressure 1E-06 mbar", tree.Status, StringComparison.Ordinal);
        Assert.Contains("transport/gas/model=hardSphere", session.Actions[^1].Command, StringComparison.Ordinal);
        Assert.Contains("transport/gas/crossSection=250", session.Actions[^1].Command, StringComparison.Ordinal);

        Assert.True(tree.Undo());
        Assert.Equal(before, File.ReadAllText(session.Journal.ModelPath));
        Assert.DoesNotContain("# entry", session.Actions[^1].Command, StringComparison.Ordinal);
    }

    /// <summary>An emptied box leaves a value out where a model may, and is refused where it may not.</summary>
    [Fact]
    public void AnEmptiedBoxLeavesTheValueOut()
    {
        var (_, tree) = Open();

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "source/cloud/population"), "5000"));
        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "source/cloud/population"), " "));
        Assert.Null(Row(tree, "source/cloud/population").Value);
        Assert.Equal("as flown", Row(tree, "source/cloud/population").Blank);

        Assert.Equal(ParameterEdit.Refused, tree.Commit(Row(tree, "ion/massToCharge"), string.Empty));
        Assert.Contains("cannot do without", tree.Status, StringComparison.Ordinal);

        // A parameter is never left out: its box emptied is a slip.
        Assert.Equal(ParameterEdit.Refused, tree.Commit(Row(tree, "turningDepth"), string.Empty));
    }

    /// <summary>The slider of a count goes by whole ones, and from one ion reaches further than two.</summary>
    [Fact]
    public void ACountIsSteppedByWholeOnes()
    {
        var (_, tree) = Open();
        var range = SettingRange.Round(Row(tree, "source/cloud/ions"))!.Value;

        Assert.Equal(1.0, range.Step);
        Assert.Equal((1.0, 11.0), (range.Low, range.High));
    }

    /// <summary>A gas's name typed for its molecule's mass sets the gas, journaled as the mass it is, and says the cross section is of another.</summary>
    [Fact]
    public void AGasIsTypedByItsName()
    {
        var (session, tree) = Open();

        var model = Row(tree, "transport/gas/model");
        Assert.Equal(ParameterEdit.Applied, tree.Choose(model, model.Choices.ToList().IndexOf("hardSphere")));
        Assert.StartsWith("nitrogen", Row(tree, "transport/gas/mass").Detail, StringComparison.Ordinal);

        Assert.Equal(ParameterEdit.Applied, tree.Commit(Row(tree, "transport/gas/mass"), "Helium"));
        Assert.Equal("4.0026", Row(tree, "transport/gas/mass").Shown);
        Assert.StartsWith("helium", Row(tree, "transport/gas/mass").Detail, StringComparison.Ordinal);
        Assert.Contains("enter this ion's in helium", tree.Status, StringComparison.Ordinal);
        Assert.EndsWith("--set transport/gas/mass=4.0026", session.Actions[^1].Command, StringComparison.Ordinal);

        Assert.Equal(ParameterEdit.Refused, tree.Commit(Row(tree, "transport/gas/mass"), "radon"));
        Assert.Contains("helium, nitrogen, argon", tree.Status, StringComparison.Ordinal);

        // A gas is no pressure.
        Assert.Equal(ParameterEdit.Refused, tree.Commit(Row(tree, "transport/gas/pressure"), "helium"));
        Assert.Contains("is in mbar", tree.Status, StringComparison.Ordinal);
    }

    /// <summary>
    /// A number typed over any formula of any shipped instrument is kept or refused with a reason, whatever it does to the model. One that the
    /// model does not validate with had been thrown out of the box it was typed in, which ends the window.
    /// </summary>
    [Theory]
    [InlineData("einzel-lens")]
    [InlineData("lcq-ion-trap")]
    [InlineData("quadrupole-rf")]
    [InlineData("empty-round-box")]
    public void ANumberTypedOverAFormulaIsNeverThrown(string template)
    {
        Directory.CreateDirectory(_root);

        var path = Path.Combine(_root, "typed.json");
        Assert.Equal(0, Einzel.Cli.Program.Main(["new", path, "--from-template", template]));

        var start = File.ReadAllText(path);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var tree = new ModelTreeViewModel(session);
        var broken = 0;

        foreach (var name in tree.Parameters.Where(p => p.Declared && !p.Editable).Select(p => p.Name).ToList())
        {
            tree.Commit(tree.Parameters.Single(p => p.Name == name), "3");
            Assert.True(tree.Parameters.Single(p => p.Name == name).Editable, name);
            Assert.NotEqual(start, File.ReadAllText(path));
            Assert.NotEmpty(tree.Status);
            broken += tree.Valid ? 0 : 1;

            tree.Undo();
            Assert.Equal(start, File.ReadAllText(path));
        }

        output.WriteLine($"{broken} left the model invalid");
        Assert.True(broken > 0);
    }

    /// <summary>A model whose file has gone, or is another program's for now, says so at the next edit. Thrown out of a click it would end the window.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModelThatHasGoneIsSaidAndNotThrown(bool deleted)
    {
        var (session, tree) = Open();
        var path = session.Journal.ModelPath;
        var row = tree.Parameters.First(p => p.Declared && p.Editable);
        var worked = tree.Parameters.First(p => p.Declared && !p.Editable);
        var word = tree.Parameters.First(p => p.Choices.Count > 1);
        var rows = tree.Parameters.Count;

        if (deleted)
        {
            File.Delete(path);
        }

        using var held = deleted ? null : new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        foreach (var act in new Action[]
        {
            () => tree.Refresh(),
            () => Assert.False(tree.Set(row.Name, 1.5)),
            () => tree.Choose(word, word.ChoiceIndex == 0 ? 1 : 0),
            () => tree.Commit(worked, "3"),
            () => tree.Commit(row, "= 2 * " + row.Name),
        })
        {
            act();
            output.WriteLine(tree.Status);
            Assert.NotEmpty(tree.Status);
            Assert.Equal(rows, tree.Parameters.Count);
        }
    }

}
