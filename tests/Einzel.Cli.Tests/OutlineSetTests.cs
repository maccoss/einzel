using System.Text.Json;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// `einzel outline --set`, and the two ways it was wrong. Both were found by agents
/// attempting the acceptance suite rather than by anything written from inside the project,
/// because both are about what the command <em>appears</em> to do.
/// </summary>
/// <remarks>
/// CLI-4 says every mutating command takes `--dry-run` and that it writes nothing. This one
/// took the flag, ignored it, and wrote - and because it also printed nothing about writing,
/// its output was identical either way. One agent lost a model to it mid-task and blamed
/// the wrong command for three steps. A `--dry-run` that mutates is worse than none, since
/// it is the flag somebody reaches for in order to be careful.
/// </remarks>
public sealed class OutlineSetTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-outline-set", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Quadrupole()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "q.json");
        Assert.Equal(0, Run("new", path, "--from-template", "quadrupole").ExitCode);
        return path;
    }

    private static double Parameter(string path, string name)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("parameters").GetProperty(name)
            .GetProperty("value").GetDouble();
    }

    /// <summary>A dry run changes nothing on disk, and says what it would have done.</summary>
    [Fact]
    public void ADryRunWritesNothing()
    {
        var path = Quadrupole();
        var before = File.ReadAllText(path);
        var radius = Parameter(path, "inscribedRadius");

        var (exit, _, stderr) = Run("outline", path, "--set", "inscribedRadius=7", "--dry-run");
        output.WriteLine(stderr.Trim());

        Assert.Equal(0, exit);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(radius, Parameter(path, "inscribedRadius"));

        // And it says so, rather than being silent: the flag's whole value is that a reader
        // can tell the two cases apart.
        Assert.Contains("nothing was written", stderr, StringComparison.Ordinal);
        Assert.Contains("would set inscribedRadius", stderr, StringComparison.Ordinal);
    }

    /// <summary>A dry run gives the verdict the run would: the document it would write, judged.</summary>
    /// <remarks>
    /// A dry run outlined the file on disk rather than the document it would write, so an
    /// out-of-bounds value came back clean and exit 0 while the same command without the flag
    /// wrote it, named the bound and exited 1 - the flag somebody reaches for to be careful
    /// said the opposite of what the edit would do.
    /// </remarks>
    [Fact]
    public void ADryRunReportsWhatTheRunWould()
    {
        var path = Quadrupole();
        var before = File.ReadAllText(path);

        var (dryExit, dryOut, dryErr) = Run("outline", path, "--set", "inscribedRadius=500", "--dry-run", "--json");
        output.WriteLine(dryErr.Trim());

        Assert.Equal(before, File.ReadAllText(path));

        var (exit, stdout, _) = Run("outline", path, "--set", "inscribedRadius=500", "--json");

        Assert.Equal(1, exit);
        Assert.Equal(exit, dryExit);
        Assert.Equal(stdout, dryOut);
        Assert.Contains("VALUE_OUT_OF_BOUNDS", dryOut, StringComparison.Ordinal);
    }

    /// <summary>
    /// The printed command's words paste as themselves: bare where nothing in them is special to a
    /// shell, single-quoted otherwise - a space, a <c>$</c> or a backslash would otherwise be split
    /// or expanded (from review).
    /// </summary>
    [Theory]
    [InlineData("models/q.json", "models/q.json")]
    [InlineData("inscribedRadius=5", "inscribedRadius=5")]
    [InlineData("my models/q.json", "'my models/q.json'")]
    [InlineData("models/q$MODEL.json", "'models/q$MODEL.json'")]
    [InlineData(@"C:\work\q.json", @"'C:\work\q.json'")]
    [InlineData("spare voltage=4", "'spare voltage=4'")]
    [InlineData("it's.json", @"'it'\''s.json'")]
    public void APrintedWordPastesAsItself(string word, string printed)
    {
        Assert.Equal(printed, Program.ShellWord(word));
    }

    /// <summary>
    /// An edit that leaves the model invalid is written and exits 1, and says both: that exit 1
    /// is about the model rather than a failed edit, and the command that puts it back - which,
    /// run, leaves the model valid and as it was.
    /// </summary>
    [Fact]
    public void AnInvalidWriteSaysItWasWrittenAndHowToPutItBack()
    {
        // In a folder whose name a shell would split and expand, so the replay below tests the
        // path's quoting as well as the assignments'.
        var quadrupole = Quadrupole();
        var folder = Path.Combine(Path.GetDirectoryName(quadrupole)!, "my $MODEL dir");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "q.json");
        File.Move(quadrupole, path);
        var before = Parameter(path, "inscribedRadius");

        var (exit, stdout, stderr) = Run("outline", path, "--set", "inscribedRadius=500", "--json");
        output.WriteLine(stderr.Trim());

        Assert.Equal(1, exit);
        Assert.Equal(500.0, Parameter(path, "inscribedRadius"));
        Assert.DoesNotContain("put it back", stdout, StringComparison.Ordinal);
        Assert.Contains("exit 1 reports the model, not a failed edit", stderr, StringComparison.Ordinal);

        // The whole printed command, read as a POSIX shell reads it, path included (from review).
        var line = stderr.Split('\n').Select(l => l.TrimEnd()).Single(l => l.Contains("put it back", StringComparison.Ordinal));
        var words = ShellWords(line[line.IndexOf("einzel outline ", StringComparison.Ordinal)..]);

        Assert.Equal("einzel", words[0]);
        Assert.Equal(path, words[2]);
        Assert.Equal(0, Run([.. words.Skip(1)]).ExitCode);
        Assert.Equal(before, Parameter(path, "inscribedRadius"));

        var (validExit, _, validErr) = Run("outline", path, "--set", "inscribedRadius=7");

        Assert.Equal(0, validExit);
        Assert.DoesNotContain("fails validation", validErr, StringComparison.Ordinal);
    }

    /// <summary>Writing says that it wrote, so an edit cannot pass for a read.</summary>
    [Fact]
    public void WritingSaysSo()
    {
        var path = Quadrupole();

        var (exit, stdout, stderr) = Run("outline", path, "--set", "inscribedRadius=7");
        output.WriteLine(stderr.Trim());

        Assert.Equal(0, exit);
        Assert.Equal(7.0, Parameter(path, "inscribedRadius"));
        Assert.Contains("wrote", stderr, StringComparison.Ordinal);

        // CLI-2: the table is the result and goes to stdout; what was done to the file is a
        // diagnostic and goes to stderr.
        Assert.Contains("inscribedRadius", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("wrote", stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every `--set` is applied, not the last. The option parser is a dictionary, so a
    /// repeated flag overwrote: two edits went in, one came out, exit 0, nothing said. An
    /// agent that batched two changes believed both had landed.
    /// </summary>
    [Fact]
    public void EverySetIsApplied()
    {
        var path = Quadrupole();

        var (exit, _, stderr) = Run(
            "outline", path, "--set", "inscribedRadius=7", "--set", "rodPotential=250");
        output.WriteLine(stderr.Trim());

        Assert.Equal(0, exit);
        Assert.Equal(7.0, Parameter(path, "inscribedRadius"));
        Assert.Equal(250.0, Parameter(path, "rodPotential"));
    }

    /// <summary>Chained edits start from each other, not from the file each time.</summary>
    /// <remarks>
    /// The failure this guards is subtler than dropping one: applying each edit to the
    /// file's own text would compute two complete documents from the same starting point
    /// and keep whichever was written last, which looks identical to the parser bug from
    /// the outside and needs a different fix.
    /// </remarks>
    [Fact]
    public void ThreeEditsAllSurvive()
    {
        var path = Quadrupole();

        Assert.Equal(0, Run(
            "outline", path,
            "--set", "inscribedRadius=6",
            "--set", "rodPotential=180",
            "--set", "rodRatio=1.2").ExitCode);

        Assert.Equal(6.0, Parameter(path, "inscribedRadius"));
        Assert.Equal(180.0, Parameter(path, "rodPotential"));
        Assert.Equal(1.2, Parameter(path, "rodRatio"));
    }

    /// <summary>A malformed later `--set` refuses the whole edit rather than half-applying it.</summary>
    [Fact]
    public void AMalformedSetLeavesTheModelAlone()
    {
        var path = Quadrupole();
        var before = File.ReadAllText(path);

        var (exit, _, stderr) = Run(
            "outline", path, "--set", "inscribedRadius=7", "--set", "rodPotential=banana");

        output.WriteLine(stderr.Trim());

        Assert.NotEqual(0, exit);
        Assert.Equal(before, File.ReadAllText(path));
    }

    // Splits a command line as a POSIX shell does for the forms ShellWord writes: words separated
    // by spaces, single quotes literal, and a backslash outside quotes escaping the next character.
    private static List<string> ShellWords(string line)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        var inWord = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (c == '\'')
            {
                var close = line.IndexOf('\'', i + 1);
                word.Append(line, i + 1, close - i - 1);
                i = close;
                inWord = true;
            }
            else if (c == '\\' && i + 1 < line.Length)
            {
                word.Append(line[++i]);
                inWord = true;
            }
            else if (c == ' ')
            {
                if (inWord)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    inWord = false;
                }
            }
            else if (c == '$')
            {
                throw new InvalidOperationException($"an unquoted $ would be expanded by the shell: {line}");
            }
            else
            {
                word.Append(c);
                inWord = true;
            }
        }

        if (inWord)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var exitCode = Program.Main(args);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
