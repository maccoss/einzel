using System.Globalization;
using System.Text.RegularExpressions;

using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Library;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Every count, version and vocabulary the documentation states about the code is what the
/// code has.
/// </summary>
/// <remarks>
/// <para>
/// <b>Written because the pages had drifted.</b> A review on 2026-11-14 found the README and
/// four pages under <c>docs/</c> saying 19 templates, schema 0.9 and a Windows shell against 23,
/// 0.14 and Avalonia. Those were corrected by hand, and by the time this test was written the
/// hand corrections had drifted again: the figure-of-merit table in <c>docs/cli.md</c> listed 14
/// of 23, <c>docs/model-format.md</c> said a volume solve has three electrode shapes where it
/// has five, <c>docs/architecture.md</c>'s table left out an assembly, and <c>SPEC.md</c>'s
/// opening line counted 39 examples against 42.
/// </para>
/// <para>
/// <b>The same pattern as <see cref="SpecRegisterTests"/></b>: where prose states a number that
/// the code decides, read the number out of the prose and compare it with the code. Every
/// expectation here is counted from the thing itself - <see cref="DeviceTemplates.Names"/>,
/// <see cref="ExampleModels.Names"/>, <see cref="ModelSchema.SupportedVersions"/>,
/// <see cref="FiguresOfMerit.All"/>, <see cref="ExitCode"/>, the dispatcher's switch, the
/// directories under <c>src/</c>, the shell's markup, the release workflow - and never from a
/// list kept in this file, which would drift for the reason the pages did.
/// </para>
/// <para>
/// <b>Each claim asserts that it was found.</b> A page reworded so that a pattern no longer
/// matches would otherwise pass over nothing, which is the vacuous truth this repository has
/// been caught by several times. When that happens the fix is to restate the claim so it can
/// be read again, or to delete the claim from the page and from here together.
/// </para>
/// </remarks>
public sealed partial class DocumentationCountTests(ITestOutputHelper output)
{
    /// <summary>The number of shipped templates, wherever a page states it.</summary>
    [Fact]
    public void TheTemplateCountIsTheNumberOfTemplates()
    {
        var templates = DeviceTemplates.Names().Count;

        foreach (var (page, pattern) in new[]
        {
            ("docs/extending.md", @"\*\*([A-Za-z-]+|\d+) device templates have cost"),
            ("SPEC.md", @"\| `LIB-1` \|[^\n]*\| \*\*Met\*\* \| ([A-Za-z-]+|\d+) device templates, all data"),
            ("SPEC.md", @"\| `LIB-1` \|[^\n]* ([A-Za-z-]+|\d+) templates have cost [a-z-]+ schema versions"),
        })
        {
            var stated = Claim(page, pattern);

            output.WriteLine($"{page,-20} templates: stated {stated}, shipped {templates}");

            Assert.True(
                Number(stated) == templates,
                $"{page} says {stated} templates and {templates} ship");
        }

        // The register row's count of schema versions, as the extending page's below.
        Assert.Equal(
            VersionsTemplatesHaveCost,
            Number(Claim("SPEC.md", @"\| `LIB-1` \|[^\n]* templates have cost ([a-z-]+) schema versions")));
    }

    /// <summary>
    /// A count of fifteen or more templates or examples, on any page that describes the
    /// present, is the count of all of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The claims the other tests read are sentences this file knows about. The defect this
    /// class was written for was a number on five pages at once, and the next such number will
    /// be in a sentence nobody listed. So every page is swept: a small number before
    /// "templates" or "examples" is a subset ("three examples", "eleven templates and six
    /// examples trip"), and a large one is a statement about the library.
    /// </para>
    /// <para>
    /// A dated count is allowed where the paragraph says it is dated, and
    /// <see cref="DatedCounts"/> lists each with the words that date it. An entry that no
    /// longer matches anything fails, so the list cannot outlive what it excuses.
    /// </para>
    /// </remarks>
    [Fact]
    public void ALargeCountOfTemplatesOrExamplesIsTheWholeCount()
    {
        var templates = DeviceTemplates.Names().Count;
        var examples = ExampleModels.Names.Count;
        var wrong = new List<string>();
        var read = 0;
        var excused = new HashSet<(string, string)>();

        foreach (var page in LivePages())
        {
            foreach (var (paragraph, line) in Paragraphs(Read(page)))
            {
                foreach (Match claim in LargeCount().Matches(paragraph))
                {
                    int stated;

                    try
                    {
                        stated = Number(claim.Groups[1].Value);
                    }
                    catch (FormatException)
                    {
                        // "the templates", "these examples": not a count.
                        continue;
                    }

                    if (stated < 15)
                    {
                        continue;
                    }

                    read++;

                    var dated = DatedCounts.FirstOrDefault(d => d.Page == page && paragraph.Contains(d.Words, StringComparison.Ordinal));

                    if (dated != default)
                    {
                        excused.Add(dated);
                        continue;
                    }

                    var actual = claim.Groups[2].Value == "templates" ? templates : examples;

                    if (stated != actual)
                    {
                        wrong.Add($"{page}:{line}: '{claim.Value}', and there are {actual}");
                    }
                }
            }
        }

        output.WriteLine($"{read} large counts read; {templates} templates, {examples} examples; {excused.Count} dated");

        // The control: the sweep reads the sentence the first test in this class reads.
        Assert.True(read >= 2, $"only {read} counts of templates or examples were read from the pages");
        Assert.True(wrong.Count == 0, "not the whole count:\n  " + string.Join("\n  ", wrong));

        foreach (var dated in DatedCounts)
        {
            Assert.True(excused.Contains(dated), $"{dated.Page} no longer has a dated count beside '{dated.Words}': remove it from DatedCounts");
        }
    }

    /// <summary>Every shipped template has a place in the page that describes them.</summary>
    [Fact]
    public void EveryTemplateIsNamedOnTheTemplatesPage()
    {
        var page = Read("docs/device-templates.md");
        var names = DeviceTemplates.Names();

        Assert.True(names.Count >= 10, $"only {names.Count} templates were enumerated");

        var missing = names
            .Where(n => !page.Contains($"`{n}`", StringComparison.Ordinal)
                && !page.Contains($"`{n}.json`", StringComparison.Ordinal))
            .ToList();

        output.WriteLine($"{names.Count} templates, {missing.Count} not named");

        Assert.True(
            missing.Count == 0,
            "docs/device-templates.md does not name: " + string.Join(", ", missing));
    }

    /// <summary>The schema version a page states is the one this build writes.</summary>
    [Fact]
    public void TheSchemaVersionIsTheCurrentOne()
    {
        var current = ModelSchema.CurrentVersion;

        foreach (var (page, pattern) in new[]
        {
            ("docs/README.md", @"Schema (\d+\.\d+) in full"),
            ("docs/model-format.md", @"^# Model format, schema (\d+\.\d+)\s*$"),
            ("docs/model-format.md", @"Schema 0\.1 through (\d+\.\d+) all load"),
        })
        {
            var stated = Claim(page, pattern);

            output.WriteLine($"{page,-24} schema {stated}, current {current}");

            Assert.True(
                stated == current,
                $"{page} says schema {stated} and this build writes {current}");
        }

        // And anywhere else: a page that says what the schema is names this one, and no page
        // names a version this build cannot read.
        var named = 0;

        foreach (var page in LivePages())
        {
            foreach (var (paragraph, line) in Paragraphs(Read(page)))
            {
                foreach (Match version in Regex.Matches(paragraph, @"\b[Ss]chema(?: version)? \**(\d+\.\d+)\b"))
                {
                    named++;

                    Assert.True(
                        ModelSchema.SupportedVersions.Contains(version.Groups[1].Value),
                        $"{page}:{line} names schema {version.Groups[1].Value}, which this build does not read");
                }

                foreach (Match claim in Regex.Matches(paragraph, @"\b(?:at|current|currently|writes|now|is|latest) schema(?: version)?(?: is)? \**(\d+\.\d+)\b"))
                {
                    Assert.True(
                        claim.Groups[1].Value == current,
                        $"{page}:{line} says '{claim.Value}' and this build writes {current}");
                }
            }
        }

        Assert.True(named >= 10, $"only {named} schema versions were read from the pages");

        // "Twenty-three device templates have cost fourteen schema versions": the versions a
        // template has cost are the ones after the first, which every build could read, less
        // the one that added nothing.
        var bumps = Number(Claim(
            "docs/extending.md",
            @"device templates have cost ([A-Za-z-]+|\d+)\s+schema versions"));

        Assert.Equal(VersionsTemplatesHaveCost, bumps);
    }

    /// <summary>The version quoted in prose and sample output is the one in the tree.</summary>
    /// <remarks>
    /// <c>release-notes/README.md</c> already says these need bumping with
    /// <c>&lt;VersionPrefix&gt;</c> and that a mechanical bump misses them. This is what
    /// notices.
    /// </remarks>
    [Fact]
    public void TheVersionQuotedIsTheVersionInTheTree()
    {
        var version = Regex.Match(
            Read("Directory.Build.props"),
            @"<VersionPrefix>\s*([0-9.]+)\s*</VersionPrefix>").Groups[1].Value;

        Assert.Matches(@"^\d\d\.\d+\.\d+$", version);

        foreach (var (page, pattern) in new[]
        {
            ("README.md", @"\*\*The current version is (\d+\.\d+\.\d+)\*\*"),
            ("README.md", @"engine\s+(\d+\.\d+\.\d+)\+<commit>"),
            ("docs/README.md", @"current version is (\d+\.\d+\.\d+)"),
            ("docs/tutorial-first-lens.md", @"on the (\d+\.\d+\.\d+) Release build"),
        })
        {
            var stated = Claim(page, pattern);

            output.WriteLine($"{page,-30} {stated}, tree {version}");

            Assert.True(
                stated == version,
                $"{page} quotes version {stated} and Directory.Build.props carries {version}");
        }
    }

    /// <summary>SPEC.md's opening line counts the test assemblies and the examples.</summary>
    [Fact]
    public void TheSpecificationsOpeningLineCountsWhatIsThere()
    {
        var assemblies = Directory
            .EnumerateDirectories(Path.Combine(RepositoryRoot(), "tests"), "Einzel.*.Tests")
            .Count();

        var statedAssemblies = Number(Claim("SPEC.md", @"tests across ([A-Za-z-]+|\d+) assemblies"));
        var statedExamples = Number(Claim("SPEC.md", @"\(EX-2\): (\d+) examples"));

        output.WriteLine($"test assemblies: stated {statedAssemblies}, present {assemblies}");
        output.WriteLine($"examples: stated {statedExamples}, shipped {ExampleModels.Names.Count}");

        Assert.Equal(assemblies, statedAssemblies);
        Assert.Equal(ExampleModels.Names.Count, statedExamples);
    }

    /// <summary>The figure-of-merit table lists the registry, in both directions.</summary>
    [Fact]
    public void TheFigureOfMeritTableIsTheRegistry()
    {
        var page = Read("docs/cli.md");
        var start = page.IndexOf("### Figures of merit", StringComparison.Ordinal);

        Assert.True(start >= 0, "docs/cli.md has no 'Figures of merit' section");

        var end = page.IndexOf("\n### ", start + 10, StringComparison.Ordinal);
        var section = page[start..(end < 0 ? page.Length : end)];

        var rows = FigureRow().Matches(section).Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var registered = FiguresOfMerit.All.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

        Assert.True(registered.Count >= 10, $"only {registered.Count} figures are registered");

        var missing = registered.Except(rows, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var extra = rows.Except(registered, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        output.WriteLine($"{registered.Count} registered, {rows.Count} in the table");

        Assert.True(missing.Count == 0, "docs/cli.md's table lacks: " + string.Join(", ", missing));
        Assert.True(extra.Count == 0, "docs/cli.md's table lists figures that are not registered: " + string.Join(", ", extra));

        // The unit column too: a figure whose unit the table gets wrong is read wrongly.
        foreach (var figure in FiguresOfMerit.All)
        {
            var row = Regex.Match(section, @"^\| `" + Regex.Escape(figure.Name) + @"` \| ([^|]+) \|", RegexOptions.Multiline);
            var unit = row.Groups[1].Value.Trim().Replace("µ", "u", StringComparison.Ordinal);

            Assert.True(
                unit == figure.Unit,
                $"docs/cli.md gives {figure.Name} the unit '{row.Groups[1].Value.Trim()}' and the registry says '{figure.Unit}'");
        }
    }

    /// <summary>The exit-code table in the CLI page is the enumeration.</summary>
    [Fact]
    public void TheExitCodeTableIsTheEnumeration()
    {
        var page = Read("docs/cli.md");
        var start = page.IndexOf("**Exit codes are distinct per failure class**", StringComparison.Ordinal);

        Assert.True(start >= 0, "docs/cli.md no longer has its exit-code paragraph");

        var end = page.IndexOf("**Output ordering", start, StringComparison.Ordinal);
        var stated = Regex.Matches(page[start..end], @"^\| (\d+) \|", RegexOptions.Multiline)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .Order()
            .ToList();

        var codes = Enum.GetValues<ExitCode>().Select(c => (int)c).Order().ToList();

        output.WriteLine($"stated {string.Join(' ', stated)}; enumeration {string.Join(' ', codes)}");

        Assert.Equal(codes, stated);
    }

    /// <summary>Every verb the CLI dispatches is written somewhere in the CLI page.</summary>
    [Fact]
    public void EveryVerbIsOnTheCommandLinePage()
    {
        var program = ReadParts("src/Einzel.Cli/Program.cs");
        var start = program.IndexOf("return args[0] switch", StringComparison.Ordinal);

        Assert.True(start >= 0, "the dispatcher's switch was not found in Program.cs");

        var end = program.IndexOf("};", start, StringComparison.Ordinal);
        var verbs = Regex.Matches(program[start..end], @"^\s*""([a-z][a-z-]*)""[^\n]*=>", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToList();

        Assert.True(verbs.Count >= 20, $"only {verbs.Count} verbs were read from the switch");

        var page = Read("docs/cli.md");
        // The verb whole: `einzel agents-md` does not show `einzel agents`.
        var missing = verbs
            .Where(v => !Regex.IsMatch(page, "`einzel " + Regex.Escape(v) + @"(?![A-Za-z-])"))
            .ToList();

        output.WriteLine($"{verbs.Count} verbs, {missing.Count} not on the page");

        Assert.True(missing.Count == 0, "docs/cli.md does not show: " + string.Join(", ", missing));

        // The things `render` draws, read from where the dispatcher tells them apart.
        var render = Regex.Match(program, "word is ((?:\"[a-z]+\"(?: or )?)+)");

        Assert.True(render.Success, "the render sub-verbs were not found in Program.cs");

        var kinds = Regex.Matches(render.Groups[1].Value, "\"([a-z]+)\"").Select(m => m.Groups[1].Value).ToList();

        Assert.True(kinds.Count >= 4 && kinds.Contains("still"), $"only {string.Join(", ", kinds)} were read as render sub-verbs");

        foreach (var kind in kinds)
        {
            Assert.True(
                page.Contains($"| `einzel render {kind} ", StringComparison.Ordinal),
                $"docs/cli.md's verb table has no row for `einzel render {kind}`");

            // The page once said `still` "is named and refused with a reason", across a line
            // break and with no "not built" in it, so the sentence is read whole.
            Assert.DoesNotMatch(@"`(render )?" + kind + @"`[^.]{0,160}\b((is|are) not (yet )?built|named and refused)", page);
        }

        // And the page says so in one sentence, which names every one and counts them.
        Assert.Equal(kinds.Count, Number(Claim("docs/cli.md", @"All ([a-z]+) render verbs -\s+[^-]+?\s+- exist\.", RegexOptions.Singleline)));

        var named = Claim("docs/cli.md", @"All [a-z]+ render verbs -\s+([^-]+?)\s+- exist\.", RegexOptions.Singleline);

        foreach (var kind in kinds)
        {
            Assert.True(
                named.Contains($"`{kind}`", StringComparison.Ordinal),
                $"docs/cli.md's sentence on the render verbs does not name `{kind}`");
        }

        // A verb the page says is not built is one the dispatcher does not take, and an
        // assembly it says a verb needs is one that is missing.
        foreach (Match notBuilt in Regex.Matches(page, @"Not (?:yet )?built: (?:an? )?`([a-z-]+)`"))
        {
            Assert.False(verbs.Contains(notBuilt.Groups[1].Value), $"docs/cli.md says `{notBuilt.Groups[1].Value}` is not built, and the dispatcher takes it");
        }

        foreach (Match needs in Regex.Matches(page, @"`([a-z-]+)`, which needs `Einzel\.([A-Za-z]+)`"))
        {
            Assert.False(
                Directory.Exists(Path.Combine(RepositoryRoot(), "src", "Einzel." + needs.Groups[2].Value)),
                $"docs/cli.md says `{needs.Groups[1].Value}` needs Einzel.{needs.Groups[2].Value}, as though that were missing, and it exists");
        }
    }

    /// <summary>The architecture page's table is the assemblies under <c>src/</c>.</summary>
    [Fact]
    public void TheAssemblyTableIsTheSourceTree()
    {
        var present = Directory.EnumerateDirectories(Path.Combine(RepositoryRoot(), "src"), "Einzel.*")
            .Select(Path.GetFileName)
            .Select(n => n!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.True(present.Count >= 10, $"only {present.Count} assemblies were found under src/");

        var page = Read("docs/architecture.md");
        var tableEnd = page.IndexOf("Not yet built:", StringComparison.Ordinal);

        Assert.True(tableEnd > 0, "docs/architecture.md no longer says what is not yet built");

        var rows = Regex.Matches(page[..tableEnd], @"^\| `(Einzel\.[A-Za-z]+)` \|", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var missing = present.Except(rows, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var gone = rows.Except(present, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        output.WriteLine($"{present.Count} under src/, {rows.Count} in the table");

        Assert.True(missing.Count == 0, "docs/architecture.md's table lacks: " + string.Join(", ", missing));
        Assert.True(gone.Count == 0, "docs/architecture.md's table lists assemblies that do not exist: " + string.Join(", ", gone));

        // What the page says is not built must really be absent.
        // The sentence ends at a full stop followed by white space: the one inside `Einzel.X`
        // is followed by a letter.
        var sentence = Regex.Match(page[tableEnd..], @"^.*?\.(?=\s)", RegexOptions.Singleline).Value;
        var notBuilt = Regex.Matches(sentence, @"`(Einzel\.[A-Za-z]+)`").Select(m => m.Groups[1].Value).ToList();

        // Since Einzel.Compute every assembly has been there, and the page has to say that too.
        Assert.True(
            notBuilt.Count > 0 || sentence == "Not yet built: no assembly.",
            "docs/architecture.md's 'Not yet built' sentence neither names an assembly nor says there is none");

        foreach (var name in notBuilt)
        {
            Assert.False(present.Contains(name), $"docs/architecture.md says {name} is not yet built, and src/{name} exists");
        }

        // CLAUDE.md carries the same list as a block of `Einzel.Name   what it is` lines: every
        // assembly that exists has a line, and a line for one that does not says so.
        var block = Regex.Matches(Read("CLAUDE.md"), @"^(Einzel\.[A-Za-z]+) {2,}([^\r\n]*)", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);

        Assert.True(block.Count >= 10, $"only {block.Count} assemblies were read from CLAUDE.md's block");

        foreach (var name in present)
        {
            Assert.True(block.ContainsKey(name), $"CLAUDE.md's assembly block has no line for {name}");
        }

        foreach (var (name, what) in block.Where(b => !present.Contains(b.Key)))
        {
            Assert.True(
                what.Contains("not built", StringComparison.Ordinal),
                $"CLAUDE.md's assembly block lists {name}, which is not under src/, without saying it is not built");
        }

        // SPEC.md says it as two blocks, and for a month listed the deleted WPF project under
        // the first and Einzel.Update under the second.
        var spec = Read("SPEC.md");
        var exists = Regex.Match(spec, @"### What exists\s+```\s+(.*?)```", RegexOptions.Singleline);
        var doesNot = Regex.Match(spec, @"### What does not\s+```\s+(.*?)```", RegexOptions.Singleline);

        Assert.True(exists.Success && doesNot.Success, "SPEC.md no longer has its 'What exists' and 'What does not' blocks");

        var listed = Regex.Matches(exists.Groups[1].Value, @"[A-Z][A-Za-z]+")
            .Select(m => m.Value)
            .Where(w => w != "Einzel")
            .Select(w => "Einzel." + w)
            .ToHashSet(StringComparer.Ordinal);

        Assert.True(
            listed.SetEquals(present),
            "SPEC.md's 'What exists' block and src/ differ by: "
            + string.Join(", ", listed.Except(present).Concat(present.Except(listed)).Order(StringComparer.Ordinal)));

        foreach (var name in Regex.Matches(doesNot.Groups[1].Value, @"^(Einzel\.[A-Za-z]+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value))
        {
            Assert.False(present.Contains(name), $"SPEC.md lists {name} under 'What does not' exist, and src/{name} exists");
        }
    }

    /// <summary>
    /// The electrode shapes each page lists are the ones the validator accepts.
    /// </summary>
    /// <remarks>
    /// The vocabulary is read from the validator's own refusal of an unknown shape, which is
    /// the one place the code states the whole list in words.
    /// </remarks>
    [Fact]
    public void EveryElectrodeShapeIsNamedWhereShapesAreListed()
    {
        var validator = ReadParts("src/Einzel.Core/Model/ModelValidator.cs");

        var plane = Regex.Match(validator, @"""an electrode must declare one of: ([a-zA-Z, ]+)""");
        var volume = Regex.Match(validator, @"""an electrode shape must be ([a-zA-Z', ]+)""");

        Assert.True(plane.Success && volume.Success, "the validator's shape refusals were not found");

        var shapes = Regex.Matches(plane.Groups[1].Value + " " + volume.Groups[1].Value.Replace(" or ", " ", StringComparison.Ordinal), "[a-zA-Z]+")
            .Select(m => m.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        output.WriteLine("shapes: " + string.Join(", ", shapes));

        Assert.True(shapes.Count >= 8, $"only {shapes.Count} shapes were read from the validator");

        var planeShapes = Regex.Matches(plane.Groups[1].Value, "[a-zA-Z]+").Select(m => m.Value).ToList();
        var volumeShapes = shapes.Except(planeShapes, StringComparer.Ordinal).ToList();

        Assert.True(planeShapes.Count >= 4 && volumeShapes.Count >= 5, "the plane and volume shapes were not told apart");

        // Where a page lists the shapes, the list is whole. Each list is found by the words
        // that open it, because every shape is also mentioned somewhere else on its page, and
        // a check that a shape appears anywhere on the page holds no list to anything.
        foreach (var (page, opens, expected) in new[]
        {
            ("docs/model-format.md", "primitives to begin with", planeShapes),
            ("docs/model-format.md", "Three simple primitives:", volumeShapes),
            ("docs/device-templates.md", "The two-dimensional primitives are", shapes),
            ("docs/coming-from-simion.md", "- **2-D:**", planeShapes),
            ("docs/coming-from-simion.md", "- **3-D:**", volumeShapes),
        })
        {
            var list = Paragraphs(Read(page)).Select(p => p.Text).FirstOrDefault(p => p.Contains(opens, StringComparison.Ordinal));

            Assert.True(list is not null, $"{page} no longer has the list that opens '{opens}'");

            var missing = expected.Where(s => !list!.Contains($"`{s}`", StringComparison.Ordinal)).ToList();

            Assert.True(missing.Count == 0, $"{page}'s list opening '{opens}' does not name: " + string.Join(", ", missing));
        }
    }

    /// <summary>
    /// The table of what a source cloud declares has a row for every property the document
    /// type has.
    /// </summary>
    /// <remarks>
    /// Two pages said there is no angular-divergence setting for as long as there had been one.
    /// That was prose with no count in it; this is the nearest thing to it that can be counted.
    /// </remarks>
    [Fact]
    public void TheCloudTableIsTheCloudDocument()
    {
        var properties = typeof(CloudDocument).GetProperties()
            .Where(p => p.DeclaringType == typeof(CloudDocument) && p.Name != "EqualityContract")
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..])
            .ToList();

        Assert.True(properties.Count >= 6 && properties.Contains("ions"), $"only {string.Join(", ", properties)} were read from CloudDocument");

        var page = Read("docs/model-format.md");
        var start = page.IndexOf("### The source cloud", StringComparison.Ordinal);

        Assert.True(start >= 0, "docs/model-format.md has no 'The source cloud' section");

        // To the next heading of any depth: what follows is about another kind of source.
        var section = page[start..page.IndexOf("\n##", start, StringComparison.Ordinal)];
        var rows = FigureRow().Matches(section).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

        output.WriteLine($"{properties.Count} properties, {rows.Count} rows");

        var missing = properties.Where(p => !rows.Contains(p)).ToList();
        var extra = rows.Where(r => !properties.Contains(r)).ToList();

        Assert.True(missing.Count == 0, "docs/model-format.md's cloud table lacks: " + string.Join(", ", missing));
        Assert.True(extra.Count == 0, "docs/model-format.md's cloud table lists what a cloud does not have: " + string.Join(", ", extra));

        // The SIMION page describes the same cloud in a sentence.
        var simion = Read("docs/coming-from-simion.md");

        if (properties.Contains("divergence"))
        {
            Assert.True(simion.Contains("`divergence`", StringComparison.Ordinal), "docs/coming-from-simion.md does not name the cloud's `divergence`");
        }

        foreach (var text in new[] { section, simion })
        {
            Assert.DoesNotMatch(@"[Tt]here is (deliberately )?no (angular[- ])?divergence setting", text);

            // The form the SIMION page had: a bullet or heading that opens with the negative.
            // Prose saying the cloud once "had no divergence setting" is history and passes.
            Assert.DoesNotMatch(
                new Regex(@"^[ \t]*(?:[-*+][ \t]+|#+[ \t]+)?(?:\*\*|__|\*|_)?No (?:angular[- ])?divergence\b", RegexOptions.Multiline | RegexOptions.IgnoreCase),
                text);
        }
    }

    /// <summary>The shell page counts the views the window has.</summary>
    /// <remarks>
    /// A view is a tab beside the viewport, or one of the four that are not tabs: the model
    /// tree, the viewport itself, the playing of the ions and the update notice, each of which is a file whose presence
    /// is checked. Section 16's own total of eleven is the specification's and is not counted
    /// here. A tab that section does not ask for is not one of its views, and the page has to
    /// say that it is an addition.
    /// </remarks>
    [Fact]
    public void TheShellPageCountsTheViewsTheWindowHas()
    {
        var markup = Read("src/Einzel.Shell/MainWindow.axaml");
        var tabs = Regex.Matches(markup, @"<TabItem Header=""([A-Za-z ]+)""").Select(m => m.Groups[1].Value).ToList();

        Assert.True(tabs.Count >= 3, $"only {tabs.Count} tabs were read from MainWindow.axaml");

        var notTabs = ViewsThatAreNotTabs.Count(f => File.Exists(Path.Combine(RepositoryRoot(), f.Replace('/', Path.DirectorySeparatorChar))));

        var stated = Number(Claim("docs/shell.md", @"\*\*([A-Za-z-]+|\d+) exist\*\*"));

        output.WriteLine($"views: stated {stated}; {tabs.Count} tabs ({string.Join(", ", tabs)}) and {notTabs} others");

        foreach (var added in new[] { "Scan", "Surface" })
        {
            Assert.True(tabs.Remove(added), $"the window has no {added} tab");
            Assert.Contains($"**{added}** tab, which §16 does not ask for", Read("docs/shell.md"), StringComparison.Ordinal);
        }

        Assert.Equal(tabs.Count + notTabs, stated);

        // SPEC.md says it three times, and for a while said eight in all three while the
        // shell page said nine.
        var spec = Read("SPEC.md");
        var inSpec = Regex.Matches(spec, @"\*\*([A-Za-z-]+) of the eleven views exist\*\*")
            .Concat(Regex.Matches(spec, @"The shell exists with ([a-z-]+) of\s+§16's eleven views built"))
            .Select(m => m.Groups[1].Value)
            .ToList();

        Assert.True(inSpec.Count == 3, $"SPEC.md states the view count in {inSpec.Count} places this test can read, and it was three");

        foreach (var count in inSpec)
        {
            Assert.True(Number(count) == tabs.Count + notTabs, $"SPEC.md says {count} of the eleven views exist, and the window has {tabs.Count + notTabs}");
        }

        // The update notice is one of them: no page may say it waits on an assembly that is there.
        if (Directory.Exists(Path.Combine(RepositoryRoot(), "src", "Einzel.Update")))
        {
            Assert.DoesNotMatch(@"`Einzel\.Update`,? which does not exist|waits on `Einzel\.Update`", spec);
            Assert.DoesNotMatch(@"\| Update notice[^|]*\| Not built \|", spec);
        }

        var opening = Read("docs/shell.md");
        opening = opening[..opening.IndexOf("**There was a second shell", StringComparison.Ordinal)];

        foreach (var tab in tabs)
        {
            Assert.True(
                opening.Contains(tab, StringComparison.OrdinalIgnoreCase),
                $"docs/shell.md's opening does not mention the {tab} tab");
        }
    }

    /// <summary>
    /// The release and install pages name the assets the release workflow builds.
    /// </summary>
    [Fact]
    public void TheReleasePagesNameWhatTheWorkflowBuilds()
    {
        var workflow = Read(".github/workflows/release.yml");

        var rids = Regex.Matches(workflow, @"rid: ([a-z0-9-]+),").Select(m => m.Groups[1].Value).ToList();
        var expected = int.Parse(
            Regex.Match(workflow, @"\[ ""\$archives"" -eq (\d+) \]").Groups[1].Value,
            CultureInfo.InvariantCulture);

        Assert.Equal(expected, rids.Count);

        var releases = Read("release-notes/README.md");

        Assert.Equal(rids.Count, Number(Claim("release-notes/README.md", @"^([A-Za-z-]+|\d+) archives, one per platform", RegexOptions.Multiline)));

        foreach (var rid in rids)
        {
            Assert.True(releases.Contains($"`einzel-{rid}`", StringComparison.Ordinal), $"release-notes/README.md has no row for einzel-{rid}");
        }

        var packId = Regex.Match(workflow, @"PACK_ID: (\S+)").Groups[1].Value;
        var channel = Regex.Match(workflow, @"CHANNEL: (\S+)").Groups[1].Value;
        var vpk = Regex.Match(workflow, @"VPK_VERSION: '([^']+)'").Groups[1].Value;
        var setup = $"{packId}-{channel}-Setup.exe";

        Assert.Matches(@"^[A-Za-z.]+-[a-z]+-Setup\.exe$", setup);

        // Every installer a page names is that one: a page that names it right in one place and
        // wrong in another sends somebody looking for a file the release does not have.
        foreach (var page in ReleasePages)
        {
            var named = Regex.Matches(Read(page), @"[A-Za-z][A-Za-z.-]*-Setup\.exe").Select(m => m.Value).ToList();

            Assert.True(named.Count > 0, $"{page} does not name the installer {setup}");
            Assert.True(
                named.All(n => n == setup),
                $"{page} names an installer the workflow does not build: " + string.Join(", ", named.Where(n => n != setup).Distinct()));
        }

        Assert.True(
            releases.Contains($"--version {vpk} ", StringComparison.Ordinal),
            $"release-notes/README.md's local packing recipe does not use vpk {vpk}, which the workflow pins");

        // What the one checksum file covers is what the workflow feeds to sha256sum.
        var sums = Regex.Match(workflow, @"\{ find ([^\n]+)\n\s+find ([^\n]+)\n\s+\} \| xargs -0 sha256sum");

        Assert.True(sums.Success, "the checksum step was not found in release.yml");
        Assert.Contains("einzel-installer", sums.Groups[2].Value, StringComparison.Ordinal);

        var covers = Claim("release-notes/README.md", @"`SHA256SUMS\.txt`, one file over ([^.]+)\.", RegexOptions.Singleline);

        Assert.True(
            covers.Contains("installer", StringComparison.Ordinal) && covers.Contains("archives", StringComparison.Ordinal),
            $"release-notes/README.md says SHA256SUMS.txt is over '{covers}', and the workflow sums the archives and the installer's files");

        // The three executables every archive is checked to hold.
        var apps = Regex.Match(workflow, @"for app in ((?:[a-z-]+:[A-Za-z.]+ ?)+);").Groups[1].Value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(a => a[..a.IndexOf(':', StringComparison.Ordinal)])
            .ToList();

        Assert.Equal(3, apps.Count);

        foreach (var page in ReleasePages)
        {
            var text = Read(page);

            foreach (var app in apps)
            {
                Assert.True(text.Contains($"`{app}`", StringComparison.Ordinal), $"{page} does not name {app}");
            }
        }

        // Framework-dependent archives, self-contained installer: the two pages a user reads
        // say which needs a runtime, and the workflow is where that is decided.
        Assert.Contains("--self-contained false", workflow, StringComparison.Ordinal);
        Assert.Contains("--self-contained true", workflow, StringComparison.Ordinal);
        Assert.Contains("framework-dependent", Read("docs/install.md"), StringComparison.Ordinal);
        Assert.Contains("runtime is included", Read("docs/install.md"), StringComparison.Ordinal);

        output.WriteLine($"{rids.Count} archives ({string.Join(", ", rids)}), installer {setup}, vpk {vpk}");
    }

    /// <summary>
    /// The changelog every Claude Code session loads stays short enough to load, and the archive
    /// its older entries go to is not loaded.
    /// </summary>
    /// <remarks>
    /// It had reached 1.1 MB, and <c>CLAUDE.md</c> imports it whole, so a session was full before it
    /// had done anything. Nobody meets that by reading the file, so it is counted here.
    /// </remarks>
    [Fact]
    public void TheChangelogASessionLoadsIsShort()
    {
        var imports = Read("CLAUDE.md").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('@')).ToList();

        Assert.Equal(["@docs/changelog.md"], imports);

        var changelog = Read("docs/changelog.md");
        var size = System.Text.Encoding.UTF8.GetByteCount(changelog);

        Assert.True(size <= 100_000, $"docs/changelog.md is {size} bytes: move its oldest entries to the end of docs/changelog-archive.md");
        Assert.Contains("(changelog-archive.md)", changelog, StringComparison.Ordinal);
        Assert.Contains("\n- **", Read("docs/changelog-archive.md"), StringComparison.Ordinal);
    }

    /// <summary>No page says the shell is WPF or tied to Windows as a present fact.</summary>
    /// <remarks>
    /// <para>
    /// The WPF shell was deleted on 2026-11-09 and several pages went on describing it. History
    /// is allowed to mention it, so what is refused is a sentence that names it - "WPF",
    /// "Windows-only", a <c>-windows</c> target, the project or its assembly - with nothing in
    /// the same sentence that puts it in the past or denies it: was, had, gone, deleted, no,
    /// not, refuses. A line of a fenced block is a sentence of its own, which is what an
    /// assembly table row is.
    /// </para>
    /// <para>
    /// <b>What this cannot see.</b> A sentence that says the shell is Windows-only and also
    /// happens to contain "was" or "not" passes; so does one that says it without any of the
    /// words above ("the window needs DirectX"). It is a net for the statements that were
    /// actually left behind, not a reading of the page. The pages that are records - the
    /// changelog, the lessons, the Astral log, the findings - are not read, and of
    /// <c>docs/shell.md</c>, most of which was written about the WPF shell, only the opening
    /// that describes the present one. Of <c>SPEC.md</c>, the section that says where the
    /// project is.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoPageDescribesAWindowsOnlyShell()
    {
        var texts = new List<(string Page, string Text)>
        {
            ("CLAUDE.md", Read("CLAUDE.md")),
            ("release-notes/README.md", Read("release-notes/README.md")),
        };

        texts.AddRange(LivePages().Where(p => p != "docs/shell.md").Select(p => (p, Read(p))));

        var shell = Read("docs/shell.md");
        var history = shell.IndexOf("**There was a second shell", StringComparison.Ordinal);

        Assert.True(history > 0, "docs/shell.md no longer marks where its account of the WPF shell begins");

        texts.Add(("docs/shell.md (opening)", shell[..history]));

        var spec = Read("SPEC.md");
        var where = spec.IndexOf("## Where the project is", StringComparison.Ordinal);
        var delivery = spec.IndexOf("## Delivery: planned against actual", StringComparison.Ordinal);

        Assert.True(where > 0 && delivery > where, "SPEC.md no longer has its 'Where the project is' section");

        texts.Add(("SPEC.md (where the project is)", spec[where..delivery]));

        var wrong = new List<string>();
        var sentences = 0;
        var named = 0;

        foreach (var (page, text) in texts)
        {
            foreach (var (paragraph, line) in Paragraphs(text))
            {
                foreach (var sentence in SentenceEnd().Split(paragraph))
                {
                    sentences++;

                    if (!WindowsShellTerm().IsMatch(sentence))
                    {
                        continue;
                    }

                    named++;

                    if (!PastOrDenied().IsMatch(sentence))
                    {
                        wrong.Add($"{page}:{line}: '{sentence.Trim()}'");
                    }
                }
            }
        }

        output.WriteLine($"{texts.Count} pages, {sentences} sentences, {named} naming the WPF shell, {wrong.Count} as a present fact");

        Assert.True(sentences > 3000, $"only {sentences} sentences were read across {texts.Count} pages");

        // The control: the history is on these pages, so a net that caught nothing would be
        // one that had stopped reading.
        Assert.True(named >= 5, $"only {named} sentences naming the WPF shell were found, and the pages tell its history");
        Assert.True(wrong.Count == 0, "described as a present fact:\n  " + string.Join("\n  ", wrong));
    }

    /// <summary>The net itself: what it catches and what it lets by.</summary>
    [Theory]
    [InlineData("The shell is Windows-only and needs WPF.", true)]
    [InlineData("The window is a Windows (WPF) application targeting net10.0-windows.", true)]
    [InlineData("1,744 tests across thirteen assemblies, green on Windows and (bar the WPF project) Linux.", true)]
    [InlineData("Einzel.Wpf         shell, viewport, panels (WPF, Windows-only)", true)]
    [InlineData("There was a second shell on WPF, Windows-only, and it was deleted.", false)]
    [InlineData("There is no Windows-only test project now.", false)]
    [InlineData("The workflow refuses an archive that holds `einzel-shell-wpf`.", false)]
    [InlineData("The shell runs on Windows, Linux and macOS.", false)]
    public void ASentenceAboutTheWpfShellIsCaughtUnlessItIsHistory(string sentence, bool caught) =>
        Assert.Equal(caught, WindowsShellTerm().IsMatch(sentence) && !PastOrDenied().IsMatch(sentence));

    /// <summary>The model tree, the viewport, the playing of the ions and the update notice: views with no tab.</summary>
    private static readonly string[] ViewsThatAreNotTabs =
    [
        "src/Einzel.Shell/Presentation/ModelTreeViewModel.cs",
        "src/Einzel.Shell/SceneView.cs",
        "src/Einzel.Shell/MainWindow.Playback.cs",
        "src/Einzel.Shell/UpdateNoticeBar.cs",
    ];

    /// <summary>The pages that say what a release holds.</summary>
    /// <summary>
    /// The schema versions a device template has cost: every one after the first, less 0.33,
    /// which respelled the keys the American way and added nothing to the format.
    /// </summary>
    private static int VersionsTemplatesHaveCost => ModelSchema.SupportedVersions.Count - 2;

    private static readonly string[] ReleasePages = ["README.md", "docs/install.md", "release-notes/README.md"];

    /// <summary>
    /// Counts that are dated where they stand, and the words in the same paragraph that date
    /// them.
    /// </summary>
    private static readonly (string Page, string Words)[] DatedCounts =
    [
        ("docs/cli.md", "corpus examples there were"),
        ("docs/numerics.md", "the other twenty-six examples"),
        ("docs/device-templates.md", "templates shipped when this was written"),
    ];

    /// <summary>
    /// The README and the pages under <c>docs/</c> that describe the present. The four left out
    /// are records, in which a count or a version is what was true on the day it was written.
    /// </summary>
    private static List<string> LivePages()
    {
        var pages = new List<string> { "README.md" };

        pages.AddRange(
            Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs"), "*.md")
                .Select(p => "docs/" + Path.GetFileName(p))
                .Where(p => p is not ("docs/changelog.md" or "docs/changelog-archive.md" or "docs/astral-log.md" or "docs/lessons.md" or "docs/spec-findings.md"))
                .Order(StringComparer.Ordinal));

        Assert.True(pages.Count >= 15, $"only {pages.Count} pages were found under docs/");

        return pages;
    }

    /// <summary>
    /// A page as paragraphs with the line each starts on: wrapped lines joined with a space, a
    /// list item, a heading or a table row a paragraph of its own, and each line of a fenced
    /// block likewise.
    /// </summary>
    private static List<(string Text, int Line)> Paragraphs(string page)
    {
        var paragraphs = new List<(string, int)>();
        var current = new List<string>();
        var startedAt = 0;
        var fenced = false;
        var lines = page.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        void Close()
        {
            if (current.Count > 0)
            {
                paragraphs.Add((string.Join(' ', current), startedAt));
                current.Clear();
            }
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();

            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                Close();
                fenced = !fenced;
                continue;
            }

            if (line.Length == 0)
            {
                Close();
                continue;
            }

            var alone = fenced || line.StartsWith('|') || line.StartsWith('#');

            if (alone || line.StartsWith("- ", StringComparison.Ordinal))
            {
                Close();
            }

            if (current.Count == 0)
            {
                startedAt = i + 1;
            }

            current.Add(line);

            if (alone)
            {
                Close();
            }
        }

        Close();

        return paragraphs;
    }

    private static string Claim(string page, string pattern, RegexOptions options = RegexOptions.Multiline)
    {
        var match = Regex.Match(Read(page), pattern, options);

        // Not a skip: a claim that can no longer be read is a test that checks nothing.
        Assert.True(
            match.Success,
            $"{page} no longer contains anything matching /{pattern}/. If the page was reworded, "
            + "restate the claim so this test can read it; if the claim was removed, remove it here too.");

        return match.Groups[1].Value;
    }

    private static readonly string[] Units =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
         "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen",
         "nineteen"];

    private static readonly string[] Tens =
        ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// <summary>A count as prose writes it: digits, or a number word up to ninety-nine.</summary>
    internal static int Number(string written)
    {
        if (int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out var digits))
        {
            return digits;
        }

        var word = written.ToLowerInvariant();
        var unit = Array.IndexOf(Units, word);

        if (unit >= 0)
        {
            return unit;
        }

        var parts = word.Split('-');
        var ten = Array.IndexOf(Tens, parts[0]);

        if (ten >= 2 && parts.Length == 1)
        {
            return ten * 10;
        }

        if (ten >= 2 && parts.Length == 2 && Array.IndexOf(Units, parts[1]) is > 0 and < 10)
        {
            return (ten * 10) + Array.IndexOf(Units, parts[1]);
        }

        throw new FormatException($"'{written}' is not a count this test can read");
    }

    /// <summary>The number reader reads what the pages write.</summary>
    [Theory]
    [InlineData("23", 23)]
    [InlineData("Nine", 9)]
    [InlineData("fourteen", 14)]
    [InlineData("Twenty-three", 23)]
    [InlineData("forty", 40)]
    [InlineData("Six", 6)]
    public void ACountIsReadAsWritten(string written, int expected) =>
        Assert.Equal(expected, Number(written));

    // A class in several files: Name.cs first, then Name.*.cs beside it.
    private static string ReadParts(string relative)
    {
        var main = Path.Combine(RepositoryRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
        var parts = Directory.GetFiles(Path.GetDirectoryName(main)!, Path.GetFileNameWithoutExtension(main) + ".*.cs");

        return string.Join("\n", parts.Order(StringComparer.Ordinal).Prepend(main).Select(File.ReadAllText));
    }

    private static string Read(string relative) =>
        File.ReadAllText(Path.Combine(RepositoryRoot(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SPEC.md")))
            {
                return directory.FullName;
            }
        }

        // Not Assert.Fail, for the reason SpecRegisterTests gives: a test that silently passes
        // when it cannot find what it checks is worse than one that is absent.
        throw new FileNotFoundException("SPEC.md is not above the test binary");
    }

    /// <summary>A count written before "templates" or "examples", with the usual words between.</summary>
    [GeneratedRegex(@"\b([A-Za-z]+(?:-[a-z]+)?|\d+) (?:device |shipped |reference |corpus |worked )*(templates|examples)\b")]
    private static partial Regex LargeCount();

    /// <summary>Where one sentence ends and the next begins.</summary>
    [GeneratedRegex(@"(?<=[.!?])[*""')\]]*\s+(?=[A-Z*`""(\[])")]
    private static partial Regex SentenceEnd();

    /// <summary>What names the deleted shell or its platform.</summary>
    [GeneratedRegex(@"Windows-only|-windows\b|\bWPF\b|Einzel\.Wpf|einzel-shell-wpf")]
    private static partial Regex WindowsShellTerm();

    /// <summary>What puts a sentence in the past, or denies what it names.</summary>
    [GeneratedRegex(@"\b(was|were|had|gone|deleted|retired|removed|replaced|refus\w+|existed|preceded|froze|never|no|not|until|came first)\b")]
    private static partial Regex PastOrDenied();

    /// <summary>A row of the figure-of-merit table: its backticked name in the first column.</summary>
    [GeneratedRegex(@"^\| `([A-Za-z0-9]+)` \|", RegexOptions.Multiline)]
    private static partial Regex FigureRow();
}
