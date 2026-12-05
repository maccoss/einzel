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

        var stated = Claim(
            "docs/extending.md",
            @"\*\*([A-Za-z-]+|\d+) device templates have cost");

        output.WriteLine($"templates: stated {stated}, shipped {templates}");

        Assert.Equal(templates, Number(stated));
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

        // "Twenty-three device templates have cost fourteen schema versions": the versions a
        // template has cost are the ones after the first, which every build could read.
        var bumps = Number(Claim(
            "docs/extending.md",
            @"device templates have cost ([A-Za-z-]+|\d+)\s+schema versions"));

        Assert.Equal(ModelSchema.SupportedVersions.Count - 1, bumps);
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
            ("README.md", @"\*\*Version (\d+\.\d+\.\d+) is the version in the tree"),
            ("README.md", @"engine\s+(\d+\.\d+\.\d+)\+<commit>"),
            ("docs/README.md", @"version (\d+\.\d+\.\d+) is in the tree"),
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
        var program = Read("src/Einzel.Cli/Program.cs");
        var start = program.IndexOf("return args[0] switch", StringComparison.Ordinal);

        Assert.True(start >= 0, "the dispatcher's switch was not found in Program.cs");

        var end = program.IndexOf("};", start, StringComparison.Ordinal);
        var verbs = Regex.Matches(program[start..end], @"^\s*""([a-z][a-z-]*)""[^\n]*=>", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToList();

        Assert.True(verbs.Count >= 20, $"only {verbs.Count} verbs were read from the switch");

        var page = Read("docs/cli.md");
        var missing = verbs.Where(v => !page.Contains($"`einzel {v}", StringComparison.Ordinal)).ToList();

        output.WriteLine($"{verbs.Count} verbs, {missing.Count} not on the page");

        Assert.True(missing.Count == 0, "docs/cli.md does not show: " + string.Join(", ", missing));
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
        var sentenceEnd = page.IndexOf('.', tableEnd + "Not yet built: `Einzel.".Length);

        foreach (var name in Regex.Matches(page[tableEnd..sentenceEnd], @"`(Einzel\.[A-Za-z]+)`").Select(m => m.Groups[1].Value))
        {
            Assert.False(present.Contains(name), $"docs/architecture.md says {name} is not yet built, and src/{name} exists");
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
        var validator = Read("src/Einzel.Core/Model/ModelValidator.cs");

        var plane = Regex.Match(validator, @"""an electrode must declare one of: ([a-zA-Z, ]+)""");
        var volume = Regex.Match(validator, @"""an electrode shape must be ([a-zA-Z', ]+)""");

        Assert.True(plane.Success && volume.Success, "the validator's shape refusals were not found");

        var shapes = Regex.Matches(plane.Groups[1].Value + " " + volume.Groups[1].Value.Replace(" or ", " ", StringComparison.Ordinal), "[a-zA-Z]+")
            .Select(m => m.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        output.WriteLine("shapes: " + string.Join(", ", shapes));

        Assert.True(shapes.Count >= 8, $"only {shapes.Count} shapes were read from the validator");

        foreach (var page in ShapePages)
        {
            var text = Read(page);
            // Backticked in prose, or quoted as the value a document writes.
            var missing = shapes
                .Where(s => !text.Contains($"`{s}`", StringComparison.Ordinal)
                    && !text.Contains($"\"shape\": \"{s}\"", StringComparison.Ordinal))
                .ToList();

            Assert.True(missing.Count == 0, $"{page} does not name the shape(s): " + string.Join(", ", missing));
        }
    }

    /// <summary>The shell page counts the views the window has.</summary>
    /// <remarks>
    /// A view is a tab beside the viewport, or one of the three that are not tabs: the model
    /// tree, the viewport itself and the update notice, each of which is a file whose presence
    /// is checked. Section 16's own total of eleven is the specification's and is not counted
    /// here.
    /// </remarks>
    [Fact]
    public void TheShellPageCountsTheViewsTheWindowHas()
    {
        var markup = Read("src/Einzel.Shell/MainWindow.axaml");
        var tabs = Regex.Matches(markup, @"<TabItem Header=""([A-Za-z]+)""").Select(m => m.Groups[1].Value).ToList();

        Assert.True(tabs.Count >= 3, $"only {tabs.Count} tabs were read from MainWindow.axaml");

        var notTabs = ViewsThatAreNotTabs.Count(f => File.Exists(Path.Combine(RepositoryRoot(), f.Replace('/', Path.DirectorySeparatorChar))));

        var stated = Number(Claim("docs/shell.md", @"\*\*([A-Za-z-]+|\d+) exist\*\*"));

        output.WriteLine($"views: stated {stated}; {tabs.Count} tabs ({string.Join(", ", tabs)}) and {notTabs} others");

        Assert.Equal(tabs.Count + notTabs, stated);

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

    /// <summary>No page says the shell is WPF or tied to Windows as a present fact.</summary>
    /// <remarks>
    /// <para>
    /// The WPF shell was deleted on 2026-11-09 and several pages went on describing it. History
    /// is allowed to mention it - <c>docs/shell.md</c> tells the story of the replacement at
    /// length, and the chronological records are records - so what is refused is narrow: the
    /// project name <c>Einzel.Wpf</c> outside a page that tells that history, a
    /// <c>net10.0-windows</c> target stated outside it, and the phrase "Windows-only" anywhere
    /// it is not about the deleted shell.
    /// </para>
    /// </remarks>
    [Fact]
    public void NoPageDescribesAWindowsOnlyShell()
    {
        var pages = new List<string> { "README.md", "CLAUDE.md", "release-notes/README.md" };

        pages.AddRange(
            Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "docs"), "*.md")
                .Select(p => "docs/" + Path.GetFileName(p))
                .Where(p => p is not ("docs/changelog.md" or "docs/astral-log.md" or "docs/lessons.md"
                    or "docs/shell.md" or "docs/spec-findings.md"))
                .Order(StringComparer.Ordinal));

        var wrong = new List<string>();
        var read = 0;

        foreach (var page in pages)
        {
            var lines = Read(page).Split('\n');
            read += lines.Length;

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                if (line.Contains("Einzel.Wpf", StringComparison.Ordinal)
                    || line.Contains("einzel-shell-wpf", StringComparison.Ordinal))
                {
                    // The release pages name the retired assembly as the thing the workflow
                    // refuses to ship, and CLAUDE.md records its deletion.
                    if (line.Contains("refus", StringComparison.Ordinal)
                        || line.Contains("gone", StringComparison.Ordinal)
                        || line.Contains("deleted", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    wrong.Add($"{page}:{i + 1}: names the WPF project as though it existed");
                }

                if (line.Contains("WPF (Windows-only)", StringComparison.Ordinal)
                    || line.Contains("Einzel.Wpf         shell", StringComparison.Ordinal)
                    || Regex.IsMatch(line, @"\bthe (WPF|Windows) shell (is|draws|opens|shows|has)\b"))
                {
                    wrong.Add($"{page}:{i + 1}: describes a WPF or Windows shell in the present tense");
                }
            }
        }

        Assert.True(read > 5000, $"only {read} lines were read across {pages.Count} pages");

        output.WriteLine($"{pages.Count} pages, {read} lines, {wrong.Count} wrong");

        Assert.Empty(wrong);
    }

    /// <summary>The model tree, the viewport and the update notice: views with no tab.</summary>
    private static readonly string[] ViewsThatAreNotTabs =
    [
        "src/Einzel.Shell/Presentation/ModelTreeViewModel.cs",
        "src/Einzel.Shell/SceneView.cs",
        "src/Einzel.Shell/UpdateNoticeBar.cs",
    ];

    /// <summary>The pages that say what a release holds.</summary>
    private static readonly string[] ReleasePages = ["README.md", "docs/install.md", "release-notes/README.md"];

    /// <summary>The pages that list the electrode shapes.</summary>
    private static readonly string[] ShapePages =
        ["docs/model-format.md", "docs/coming-from-simion.md", "docs/device-templates.md"];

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

    /// <summary>A row of the figure-of-merit table: its backticked name in the first column.</summary>
    [GeneratedRegex(@"^\| `([A-Za-z0-9]+)` \|", RegexOptions.Multiline)]
    private static partial Regex FigureRow();
}
