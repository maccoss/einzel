// legacy-spelling: file
// This test names the British spellings it looks for, so it is one of the files it skips.

using System.Text.RegularExpressions;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Everything this repository says, it says in American spelling: identifiers, keys of the
/// formats, verbs, warning codes, file names, comments and the documentation.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a scan.</b> The repository was written British for its first year, so anything
/// added to it was written British to match, which is how the model format came to have
/// <c>centreX</c> and the command line an <c>optimise</c> verb. They were renamed before the
/// first release, and a rename is only kept by something that fails when the old spelling
/// comes back: a page that reads British gets British added to it.
/// </para>
/// <para>
/// <b>What is looked at.</b> Words, wherever they are: the pieces of a camel-case or
/// snake-case identifier, a JSON key, a file name and a sentence are read the same way, so
/// <c>SolverBehaviourVersion</c> fails for the same reason "behaviour" does in prose. The
/// rules name stems rather than endings, because an ending alone would refuse "otherwise"
/// and "promise".
/// </para>
/// <para>
/// <b>What is not.</b> The specification as written (r06 is the record of intent and is not
/// edited); a line carrying the marker <c>legacy-spelling</c>, and a file carrying
/// <c>legacy-spelling: file</c> near its top, which is how the old spellings that are still
/// <em>read</em> can be named; links; and <c>METRE</c> in capitals, which is the unit's name
/// in a STEP file and ISO's to spell. Two words that are vocabulary and not spelling are
/// looked for because they were asked for by name: a potential reference is "ground" and a
/// round plate a "disk". Other vocabulary is not looked at: "towards" passes.
/// </para>
/// </remarks>
public sealed partial class AmericanSpellingTests(ITestOutputHelper output)
{
    private const string Marker = "legacy-spelling";

    private static readonly string[] Folders = ["src", "tests", "docs", "tools", "release-notes", ".github"];

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".json", ".md", ".py", ".axaml", ".csproj", ".props", ".targets", ".yml", ".ps1",
        ".slnx", ".manifest", ".html", ".svg", ".txt",
    };

    /// <summary>Text that may hold a British spelling because it is somebody else's.</summary>
    private static readonly string[] Quoted =
    [
        "einzel-software-spec-r06.html",

        // Quoted from a paper's abstract, in docs/literature-targets.md.
        "\"compares favourably\"",
    ];

    private const string IzeStems =
        "amort|apolog|character|critic|serial|digit|discret|energ|factor|general|ideal|initial|"
        + "item|linear|local|magnet|material|maxim|memo|minim|neutral|normal|optim|orthogonal|"
        + "parallel|parameter|penal|polar|quant|random|raster|real|recogn|organ|priorit|sanit|"
        + "special|summar|symmetr|synchron|thermal|vector|visual|categor|standard|emphas|util|"
        + "stabil|final|equal|custom|token|central|formal|modular|regular|scalar|diagonal|"
        + "anonym|author|capital|crystall|familiar|harmon|ion|legal|mobil|modern|public|"
        + "rational|global|homogen|marginal|mechan|memor|pressur|scrutin|sensit|steril|"
        + "synthes|system|theor|trivial|unit|colour|color|digital|fluid|hypothes|individual|"
        + "liquid|natural|optimal|person|popular|rigid|signal|solid|symbol|polymer|collimat|"
        + "dimensional|orthonormal";

    private static readonly Regex[] British =
    [
        new("^.*(" + IzeStems + ")is(e|ed|es|ing|ation|ations|ational|er|ers|able|ably|ability|abilities)$"),
        new("^.*analys(e|ed|er|ers|ing)$"),
        new("^.*(behavi|col|fav|hon|lab|neighb|harb|vap|flav|rum|arm|od|vig|rig|hum|endeav)our"
            + "(s|ed|ing|able|ably|hood|hoods|al|ally|ite|ites|less|ful)?$"),
        new("^.*centre(s|d|line|lines)?$"),
        new("^.*centring$"),
        new("^.*metre(s)?$"),
        new("^.*(fib|calib|lit|lust|spect|theat|somb|sab|meag|mit)re(s)?$"),
        new("^.*(cancel|journal|label|model|travel|funnel|level|marshal|equal|tunnel|signal|channel|"
            + "spiral|stencil|fuel|total|dial|counsel|panel|kernel|bevel|barrel|swivel|shovel|ravel|"
            + "duel|parcel|pedal|rival|trial|towel|chisel|pencil|quarrel|initial|marvel)"
            + "l(ed|ing|er|ers|able|ous)$"),
        new("^.*(lic|def|off|pret)ence(s|d)?$"),
        new("^.*(anal|catal)ogue(s|d)?$"),
        new("^.*artefact(s|ual)?$"),
        new("^.*grey(s|ed|ing|scale|ish|er|est)?$"),
        new("^.*(judgement|acknowledgement)(s|al)?$"),
        new("^(ageing|maths|anticlockwise|whilst|amongst|speciality|orientated)$"),
        new("^earth(s|ed|ing)?$"),
        new("^disc(s)?$"),
        new("^.*(skil|wil)ful(ly)?$"),
        new("^.*sceptic(s|al|ally|ism)?$"),
        new("^.*focuss(ed|ing|es)$"),
        new("^.*programme(s)?$"),
        new("^.*aluminium$"),
        new("^.*mould(s|ed|ing)?$"),
    ];

    /// <summary>The British spelling a word piece is, or null.</summary>
    internal static bool IsBritish(string piece)
    {
        if (piece == "METRE")
        {
            return false;
        }

        var low = piece.ToLowerInvariant();

        foreach (var rule in British)
        {
            if (rule.IsMatch(low))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Every British word in a text, by line.</summary>
    internal static IEnumerable<(int Line, string Word)> Find(string text)
    {
        if (text.Length > 0 && text[..Math.Min(text.Length, 400)].Contains(Marker + ": file", StringComparison.Ordinal))
        {
            yield break;
        }

        // The two words of "per cent" on two lines, which no line holds whole.
        foreach (Match wrapped in WrappedPerCent().Matches(text))
        {
            yield return (text[..wrapped.Index].Count(c => c == '\n') + 1, "per / cent");
        }

        var lines = text.Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            if (line.Contains(Marker, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var quoted in Quoted)
            {
                line = line.Replace(quoted, string.Empty, StringComparison.Ordinal);
            }

            line = Link().Replace(line, string.Empty);

            foreach (Match piece in Piece().Matches(line))
            {
                if (IsBritish(piece.Value))
                {
                    yield return (i + 1, piece.Value);
                }
            }

            foreach (Match phrase in PerCent().Matches(line))
            {
                yield return (i + 1, phrase.Value);
            }
        }
    }

    [Fact]
    public void NothingInTheRepositoryIsSpelledTheBritishWay()
    {
        var root = RepositoryRoot();
        var found = new List<string>();
        var read = 0;

        foreach (var file in Files(root))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');

            if (Quoted.Contains(relative))
            {
                continue;
            }

            // The name counts as well as the contents: a file is found by its name.
            foreach (Match piece in Piece().Matches(relative))
            {
                if (IsBritish(piece.Value))
                {
                    found.Add($"{relative}: the file's name has '{piece.Value}'");
                }
            }

            if (!Extensions.Contains(Path.GetExtension(file)))
            {
                continue;
            }

            read++;

            foreach (var (line, word) in Find(File.ReadAllText(file)))
            {
                found.Add($"{relative}:{line}: '{word}'");
            }
        }

        output.WriteLine($"read {read} files");

        foreach (var entry in found.Take(60))
        {
            output.WriteLine(entry);
        }

        // A scan that read nothing would pass.
        Assert.True(read > 800, $"only {read} files were read, so this did not look at the repository");

        Assert.True(
            found.Count == 0,
            $"{found.Count} British spelling(s), the first: {string.Join("; ", found.Take(8))}. "
            + "Spell them the American way. An old spelling that is still read from documents "
            + "belongs in LegacySpelling.cs; a line that has to name one carries 'legacy-spelling'.");
    }

    [Theory]
    [InlineData("colour")]
    [InlineData("SolverBehaviourVersion")]
    [InlineData("centreX")]
    [InlineData("tiltCentreZ")]
    [InlineData("optimise")]
    [InlineData("Optimiser")]
    [InlineData("rediscretised")]
    [InlineData("UNRECOGNISED_UNIT")]
    [InlineData("millimetres")]
    [InlineData("analyser")]
    [InlineData("travelling-wave-guide")]
    [InlineData("modelled")]
    [InlineData("licence")]
    [InlineData("grey")]
    [InlineData("artefact")]
    [InlineData("catalogue")]
    [InlineData("neighbouring")]
    [InlineData("polarisability")]
    [InlineData("an earthed box")]
    [InlineData("held at earth")]
    [InlineData("\"shape\": \"disc\"")]
    [InlineData("TwoDiscsAtTheSamePotential")]
    [InlineData("12 per cent")]
    [InlineData("/// the second ten per\n/// cent slower")]
    public void ABritishSpellingIsSeen(string text) => Assert.NotEmpty(Find(text));

    [Theory]
    [InlineData("otherwise precise noise raises a promise; exercise it likewise")]
    [InlineData("controlled, installed, called, filled, parallel, smaller, spelling")]
    [InlineData("four hours of our source contours, of course")]
    [InlineData("difference, reference, sequence, convergence, evidence")]
    [InlineData("parameter, diameter, perimeter, symmetric, geometry")]
    [InlineData("characteristic realistic emphasis analysis analyses optimistic")]
    [InlineData("color, center, meter, analyzer, optimize, modeled, license, gray, artifact")]
    [InlineData("SI_UNIT(.MILLI.,.METRE.)")]
    [InlineData("see https://example.org/colour/centre for the behaviour")]
    [InlineData("the key was centreX before 0.33 (legacy-spelling)")]
    [InlineData("grounded, disk, towards, afterwards, cancellation")]
    [InlineData("discard a discrete discovery; unearthing it")]
    public void AnAmericanOrSharedSpellingIsNot(string text)
    {
        // The link case has a British word outside its link on purpose, to show the rest of
        // such a line is still read.
        var found = Find(text).Select(f => f.Word).ToList();

        if (text.Contains("https://", StringComparison.Ordinal))
        {
            Assert.Equal(["behaviour"], found);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Fact]
    public void AMarkedFileIsLeftAlone()
    {
        Assert.Empty(Find("// legacy-spelling: file\nvar colour = centre;\n"));
        Assert.NotEmpty(Find("var colour = centre;\n"));
    }

    private static IEnumerable<string> Files(string root)
    {
        // At the top, the pages and the build's own files. Not the two design documents: the
        // specification is the record of intent and is not edited, and the memo is not
        // tracked.
        foreach (var file in Directory.EnumerateFiles(root))
        {
            if (!file.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }

        foreach (var folder in Folders)
        {
            var path = Path.Combine(root, folder);

            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');

                if (relative.Contains("/bin/", StringComparison.Ordinal)
                    || relative.Contains("/obj/", StringComparison.Ordinal)
                    || relative.Contains("/.einzel/", StringComparison.Ordinal)
                    || relative.Contains("/results/", StringComparison.Ordinal)
                    || relative.Contains("/TestResults/", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return file;
            }
        }
    }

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

        throw new FileNotFoundException("SPEC.md is not above the test binary");
    }

    [GeneratedRegex("[A-Z]?[a-z]+|[A-Z]+(?![a-z])")]
    private static partial Regex Piece();

    [GeneratedRegex(@"https?://[^\s)>\]""'`]+")]
    private static partial Regex Link();

    [GeneratedRegex(@"\b[Pp]er cent\b")]
    private static partial Regex PerCent();

    [GeneratedRegex(@"\b[Pp]er[ \t]*""?[ \t]*\r?\n[ \t]*(?:///|//|#|\*|""|\+ "")?[ \t]*cent\b")]
    private static partial Regex WrappedPerCent();
}
