using System.Text.Json;

using Einzel.Commands;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// An account of a project's runs that a person can read (Amendment 43).
/// </summary>
/// <remarks>
/// <para>
/// The inputs all existed and nothing rendered them: <c>results/*.result.json</c> carries
/// the numbers with their GRD-1 envelopes and the manifests carry the provenance PRJ-3 says
/// determines a run, all of it for a consumer that parses. What these check is the property
/// that makes a report trustworthy rather than merely present — that it is a <em>view</em>,
/// so it cannot say something the stored documents do not.
/// </para>
/// <para>
/// <b>It found two defects on its first run against a real project</b>, both recorded in
/// the code it now guards: the sequenced run path stored a manifest and no result at all,
/// and result documents did not read back into the record that wrote them. Neither was
/// visible to anything else here, because nothing else read a result.
/// </para>
/// </remarks>
public sealed class ReportTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-report", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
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
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }

    /// <summary>A field-free drift with a cloud, so there is an ensemble to report.</summary>
    private string Model(string name, int detectorMm = 100)
    {
        Assert.Equal(0, Run("init", _root).ExitCode);

        var path = Path.Combine(_root, "models", $"{name}.json");

        File.WriteAllText(path, $$"""
            {
              "schemaVersion": "0.13",
              "name": "{{name}}",
              "ion": { "massToCharge": { "value": 500, "unit": "Da" }, "chargeNumber": 1 },
              "source": {
                "position": { "value": [0, 0, 0], "unit": "mm" },
                "direction": { "value": [1, 0, 0] },
                "accelerationPotential": { "value": 1000, "unit": "V" },
                "cloud": {
                  "ions": 16,
                  "seed": 3,
                  "temperature": { "value": 300, "unit": "K" },
                  "transverseSpread": { "value": 0.3, "unit": "mm" }
                }
              },
              "detector": {
                "planePoint": { "value": [{{detectorMm}}, 0, 0], "unit": "mm" },
                "normal": { "value": [-1, 0, 0] }
              },
              "transport": {
                "mode": "trajectory",
                "maximumFlightTime": { "value": 1, "unit": "ms" }
              },
              "fields": [{ "type": "fieldFree" }]
            }
            """);

        return path;
    }

    /// <summary>Every stored run appears, with the numbers it stored.</summary>
    [Fact]
    public void EveryStoredRunIsAccountedFor()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);

        var (exit, stdout, stderr) = Run("report", _root, "--json");

        Assert.True(exit == 0, stdout + stderr);

        var report = JsonDocument.Parse(stdout).RootElement;
        var runs = report.GetProperty("runs").EnumerateArray().ToArray();

        Assert.Single(runs);

        var run = runs[0];

        // The provenance PRJ-3 names, and the answer beside it. Either alone is what the
        // platform already had.
        Assert.Equal("trajectory", run.GetProperty("transportMode").GetString());
        Assert.StartsWith("sha256:", run.GetProperty("modelHash").GetString()!, StringComparison.Ordinal);
        Assert.True(run.GetProperty("current").GetBoolean());

        var names = run.GetProperty("numbers").EnumerateArray()
            .Select(n => n.GetProperty("name").GetString()!)
            .ToArray();

        output.WriteLine(string.Join(", ", names));

        Assert.Contains("flight time", names);
        Assert.Contains("transmission", names);

        // Every number carries its unit, which is GRD-1's own subject: this surface
        // offers no way to obtain the scalar alone, so a report of it may not either.
        foreach (var number in run.GetProperty("numbers").EnumerateArray())
        {
            var name = number.GetProperty("name").GetString();

            Assert.False(
                string.IsNullOrEmpty(number.GetProperty("value").GetString()),
                $"'{name}' has no value");

            Assert.True(
                number.TryGetProperty("unit", out _)
                    || name is "launched" or "arrived" or "steps",
                $"'{name}' names no unit and is not a count");
        }
    }

    /// <summary>
    /// A run that stored no answer is reported as that, not as a run with no numbers.
    /// </summary>
    /// <remarks>
    /// <b>The defect this command was built on top of.</b> A manifest with no result beside
    /// it and a run that genuinely produced no reportable quantity look identical from a
    /// list of numbers, and only one of them is a statement about the physics. So the
    /// distinction is a field rather than an inference, and it is warned about at the top of
    /// the report — a reader looking at a run with nothing under it should be told why.
    /// </remarks>
    [Fact]
    public void AManifestWithNoResultIsSaidToBeOne()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);

        // The state the sequenced run path was in for every TIMS study this project ran.
        var resultPath = Path.Combine(_root, "results", "drift.result.json");

        Assert.True(File.Exists(resultPath), "the run stored no result to remove");
        File.Delete(resultPath);

        var (exit, stdout, stderr) = Run("report", _root, "--json");

        Assert.True(exit == 0, stdout + stderr);

        var report = JsonDocument.Parse(stdout).RootElement;
        var run = report.GetProperty("runs").EnumerateArray().Single();

        Assert.False(run.TryGetProperty("result", out _));
        Assert.Equal(1, report.GetProperty("withoutResult").GetInt32());

        var codes = report.GetProperty("warnings").EnumerateArray()
            .Select(w => w.GetProperty("code").GetString())
            .ToArray();

        output.WriteLine(string.Join(", ", codes));

        Assert.Contains("report.manifest-without-result", codes);

        // And the page says it in words rather than leaving a run with an empty table.
        Assert.Equal(0, Run("report", _root).ExitCode);

        var page = File.ReadAllText(Path.Combine(_root, "report.html"));

        Assert.Contains("no result stored", page, StringComparison.Ordinal);
        Assert.Contains("its answer is nowhere", page, StringComparison.Ordinal);
    }

    /// <summary>A run the model has moved out from under is marked, with verify's reason.</summary>
    /// <remarks>
    /// Drift is not recomputed here. <c>einzel verify</c> already separates an edited model
    /// from a changed engine build — the distinction FLD-3 calls "not optional" — and a
    /// second implementation of it would eventually disagree with the first.
    /// </remarks>
    [Fact]
    public void ADriftedRunIsMarkedWithTheReasonVerifyGives()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);

        var edited = File.ReadAllText(model)
            .Replace("\"value\": 1000", "\"value\": 1200", StringComparison.Ordinal);

        File.WriteAllText(model, edited);

        var report = JsonDocument.Parse(Run("report", _root, "--json").Stdout).RootElement;
        var run = report.GetProperty("runs").EnumerateArray().Single();

        Assert.False(run.GetProperty("current").GetBoolean());
        Assert.Equal(0, report.GetProperty("current").GetInt32());

        var drift = run.GetProperty("drift").EnumerateArray()
            .Select(d => d.GetString()!)
            .ToArray();

        output.WriteLine(string.Join("\n", drift));

        Assert.NotEmpty(drift);

        // The numbers are still reported. Taint, never block: a superseded result is
        // still what the run measured, and hiding it would make the report less use than
        // the file it reads.
        Assert.NotEmpty(run.GetProperty("numbers").EnumerateArray().ToArray());

        Assert.Equal(0, Run("report", _root).ExitCode);
        Assert.Contains(
            "superseded",
            File.ReadAllText(Path.Combine(_root, "report.html")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// It records nothing, which is the property that keeps it honest.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PRJ-4 puts the durable record of a design in the model document and its history,
    /// with <c>results/</c> regenerable. A report that kept state would be a second account
    /// of the same events, and the two would part company — the failure the generated half
    /// of <c>AGENTS.md</c> exists to prevent, one level up.
    /// </para>
    /// <para>
    /// Two halves, and the second is the one with teeth: nothing is added to
    /// <c>results/</c>, <em>and</em> two reports over the same runs are the same page but
    /// for the instant they were rendered at. A recorder would pass the first.
    /// </para>
    /// </remarks>
    [Fact]
    public void ItRecordsNothingOfItsOwn()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);

        var before = Directory.GetFiles(Path.Combine(_root, "results"))
            .Select(Path.GetFileName)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(0, Run("report", _root).ExitCode);

        var first = File.ReadAllText(Path.Combine(_root, "report.html"));

        Assert.Equal(0, Run("report", _root).ExitCode);

        var second = File.ReadAllText(Path.Combine(_root, "report.html"));

        var after = Directory.GetFiles(Path.Combine(_root, "results"))
            .Select(Path.GetFileName)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(before, after);

        // Same page but for the render instant, which is the one line that is about the
        // report rather than about the runs.
        static string WithoutTheClock(string page) => string.Join(
            "\n",
            page.Split('\n').Where(l => !l.Contains("rendered <b>", StringComparison.Ordinal)));

        Assert.Equal(WithoutTheClock(first), WithoutTheClock(second));

        output.WriteLine(
            $"{before.Length} file(s) in results/ before and after, "
            + $"{first.Length:N0}-byte page reproduced");
    }

    /// <summary>
    /// The page and <c>--json</c> carry the same numbers (AGT-2).
    /// </summary>
    /// <remarks>
    /// Nothing may exist only in one surface. The formatting happens in the command rather
    /// than in the page for the same reason: a page that formatted its own numbers would be
    /// a second opinion about how many digits a quantity deserves, and an agent and a person
    /// would be reading different figures off the same run.
    /// </remarks>
    [Fact]
    public void ThePageAndTheMachineSurfaceAgree()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);

        var report = JsonDocument.Parse(Run("report", _root, "--json").Stdout).RootElement;

        Assert.Equal(0, Run("report", _root).ExitCode);

        var page = File.ReadAllText(Path.Combine(_root, "report.html"));
        var checked_ = 0;

        foreach (var run in report.GetProperty("runs").EnumerateArray())
        {
            foreach (var number in run.GetProperty("numbers").EnumerateArray())
            {
                var value = number.GetProperty("value").GetString()!;

                Assert.Contains(value, page, StringComparison.Ordinal);
                checked_++;
            }
        }

        // The control: a page that shared no formatting with the command would fail the
        // loop above, and a loop over nothing would pass it.
        Assert.True(checked_ >= 4, $"only {checked_} numbers were compared");

        output.WriteLine($"{checked_} formatted numbers appear in both surfaces");
    }

    /// <summary>
    /// The page stands on its own, with no asset and no script.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A report is the artifact most likely to be sent to somebody or opened months later,
    /// and one that needed a stylesheet beside it is one that arrives broken. The style is
    /// inline, as both of this project's design documents are.
    /// </para>
    /// <para>
    /// No script, which is a claim about what the page is rather than a security posture: a
    /// view over stored numbers has nothing to compute, and a page that computed something
    /// would be able to disagree with the documents it was made from.
    /// </para>
    /// </remarks>
    [Fact]
    public void ThePageStandsOnItsOwn()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);
        Assert.Equal(0, Run("report", _root).ExitCode);

        var page = File.ReadAllText(Path.Combine(_root, "report.html"));

        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<style>", page, StringComparison.Ordinal);

        // Every external reference is a font stylesheet. Anything else would be an asset
        // the page cannot carry, and the fonts degrade to a declared fallback stack.
        foreach (var href in System.Text.RegularExpressions.Regex
            .Matches(page, "href=\"(?<url>[^\"]+)\"")
            .Select(m => m.Groups["url"].Value)
            .Where(u => u.Contains("//", StringComparison.Ordinal)))
        {
            Assert.StartsWith("https://fonts.g", href, StringComparison.Ordinal);
        }

        Assert.Contains("IBM Plex", page, StringComparison.Ordinal);

        // A fallback for every face, so the page reads with no network at all - which
        // matters because AGT-8 keeps the CLI off the network and a page that only
        // rendered online would be a network dependency by the back door.
        Assert.Contains("ui-monospace", page, StringComparison.Ordinal);
        Assert.Contains("Georgia", page, StringComparison.Ordinal);

        output.WriteLine($"{page.Length:N0} bytes, no script, style inline");
    }

    /// <summary>A project with nothing in it says so rather than rendering an empty page.</summary>
    [Fact]
    public void AProjectWithNoRunsSaysSo()
    {
        Assert.Equal(0, Run("init", _root).ExitCode);

        var (exit, stdout, stderr) = Run("report", _root, "--json");

        Assert.True(exit == 0, stdout + stderr);

        var report = JsonDocument.Parse(stdout).RootElement;

        Assert.Empty(report.GetProperty("runs").EnumerateArray().ToArray());

        var codes = report.GetProperty("warnings").EnumerateArray()
            .Select(w => w.GetProperty("code").GetString())
            .ToArray();

        Assert.Contains("report.nothing-run", codes);

        Assert.Equal(0, Run("report", _root).ExitCode);

        var page = File.ReadAllText(Path.Combine(_root, "report.html"));

        // An ordinary state rather than a loss, and the page says which - results are
        // regenerable by design (PRJ-4), so an empty results/ is not a missing thing.
        Assert.Contains("Nothing has been run", page, StringComparison.Ordinal);
        Assert.Contains("regenerable", page, StringComparison.Ordinal);

        output.WriteLine(stderr.Trim());
    }

    /// <summary>
    /// Every kind of study a project holds is drawn, with what it found in words and its caveats.
    /// </summary>
    /// <remarks>
    /// The studies are run rather than written by hand, so the documents are the ones the verbs store.
    /// </remarks>
    [Theory]
    [InlineData("scan", ".scan.json", "scan", """ "scan": { "parameter": "capPotential", "from": 3.6, "to": 4.4, "unit": "kV", "points": 5 } """)]
    [InlineData("boundary", ".boundary.json", "search for an edge", """ "boundary": { "parameter": "capPotential", "from": 3.2, "to": 4.8, "unit": "kV", "threshold": 10.2, "inside": "above" } """)]
    [InlineData("optimize", ".optimize.json", "search for the best", """ "variables": [ { "parameter": "capPotential", "minimum": 3.6, "maximum": 4.4, "unit": "kV" } ], "target": 10.2 """)]
    [InlineData("sweep", ".sweep.json", "tolerance check", """ "draws": 8, "channels": [ { "parameter": "capPotential", "halfWidth": 0.01, "unit": "kV" } ] """)]
    public void AStudyIsDrawn(string verb, string ending, string kind, string block)
    {
        Model("drift");

        var study = Path.Combine(_root, "studies", "one.json");
        Directory.CreateDirectory(Path.GetDirectoryName(study)!);
        File.WriteAllText(study, $$"""{ "schemaVersion": "0.1", "name": "one", "model": "../models/reflectron.json", "figureOfMerit": "flightTime", {{block}} }""");

        var ran = Run(verb, study);
        Assert.True(ran.ExitCode == 0, ran.Stdout + ran.Stderr);

        var (exit, stdout, stderr) = Run("report", _root, "--json");
        Assert.True(exit == 0, stdout + stderr);

        var report = JsonDocument.Parse(stdout).RootElement;
        var one = Assert.Single(report.GetProperty("runs").EnumerateArray());
        var found = one.GetProperty("study");

        Assert.Equal(1, report.GetProperty("studies").GetInt32());
        Assert.Equal(0, report.GetProperty("withoutResult").GetInt32());
        Assert.Equal(kind, found.GetProperty("kind").GetString());
        Assert.EndsWith(ending, found.GetProperty("document").GetString(), StringComparison.Ordinal);
        Assert.Equal(found.GetProperty("document").GetString(), one.GetProperty("result").GetString());
        Assert.False(one.TryGetProperty("unreadable", out _));

        var says = found.GetProperty("says").EnumerateArray().Select(s => s.GetString()!).ToList();
        output.WriteLine(string.Join(Environment.NewLine, says));

        // The window and `einzel render plot` say the same of it: one reading, not a second.
        var stored = Path.Combine(_root, found.GetProperty("document").GetString()!);
        Assert.Equal(PlotCommand.Read(stored).Notes, says);

        Assert.Equal(0, Run("report", _root).ExitCode);
        var page = File.ReadAllText(Path.Combine(_root, "report.html"));

        const string opens = "src=\"data:image/svg+xml;base64,";
        var at = page.IndexOf(opens, StringComparison.Ordinal) + opens.Length;
        Assert.True(at > opens.Length, "the page holds no graph");
        var drawn = System.Xml.Linq.XDocument.Parse(
            System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(page[at..page.IndexOf('"', at)])));

        Assert.Contains("flight time", drawn.Root!.Value, StringComparison.Ordinal);
        Assert.Contains(drawn.Descendants(), e => e.Name.LocalName is "path" or "polyline");
        Assert.DoesNotContain(says[0], drawn.Root.Value, StringComparison.Ordinal);
        Assert.All(says, said => Assert.Contains(System.Net.WebUtility.HtmlEncode(said), page, StringComparison.Ordinal));
        Assert.All(
            one.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()!),
            code => Assert.Contains(code, page, StringComparison.Ordinal));
        Assert.Contains($">{kind}</span>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("its answer is nowhere", page, StringComparison.Ordinal);
    }

    /// <summary>A study of a model edited since is marked as one, and its graph is still there.</summary>
    [Fact]
    public void AStudyOfAnEditedModelIsSuperseded()
    {
        Model("drift");
        var model = Path.Combine(_root, "models", "reflectron.json");

        Assert.Equal(0, Run("scan", model, "--parameter", "capPotential", "--from", "3.6", "--to", "4.4", "--figure", "flightTime", "--points", "3").ExitCode);

        var text = File.ReadAllText(model);
        var edited = text.Replace("\"value\": 50,", "\"value\": 51,", StringComparison.Ordinal);
        Assert.NotEqual(text, edited);
        File.WriteAllText(model, edited);

        var written = Run("report", _root);
        var page = File.ReadAllText(Path.Combine(_root, "report.html"));

        Assert.Contains("STALE", written.Stderr, StringComparison.Ordinal);
        Assert.Contains(">scan, superseded</span>", page, StringComparison.Ordinal);
        Assert.Contains("data:image/svg+xml", page, StringComparison.Ordinal);
        Assert.Contains("Why this is no longer the answer", page, StringComparison.Ordinal);

        // Said once, by the check every entry goes through, and not again as the graph's own caveat.
        var codes = JsonDocument.Parse(Run("report", _root, "--json").Stdout).RootElement
            .GetProperty("runs")[0].GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString());
        Assert.DoesNotContain(PlotCommand.ModelChangedCode, codes);
    }

    /// <summary>
    /// A study that gave nothing says so, and one that cannot be read is a fault: two different things.
    /// </summary>
    [Fact]
    public void AStudyWithNothingToDrawIsNotAnUnreadableOne()
    {
        var model = Model("drift");
        Assert.Equal(0, Run("run", model).ExitCode);

        var results = Path.Combine(_root, "results");
        var manifest = File.ReadAllText(Path.Combine(results, "drift.manifest.json"));

        File.WriteAllText(Path.Combine(results, "old.sweep.manifest.json"), manifest);
        File.WriteAllText(
            Path.Combine(results, "old.sweep.json"),
            """
            { "studyPath": "s", "modelPath": "m", "figureOfMerit": { "name": "flightTime", "unit": "us", "description": "d", "largerIsBetter": false },
              "nominal": 1.0, "succeeded": 0, "draws": 4, "sensitivity": [], "artifacts": [],
              "warnings": [ { "code": "DRAWS_FAILED", "message": "none of them gave a value", "severity": 2 } ] }
            """);

        File.WriteAllText(Path.Combine(results, "bad.sweep.manifest.json"), manifest);
        File.WriteAllText(Path.Combine(results, "bad.sweep.json"), """{ "draws": 8, "seed": 7 }""");

        File.WriteAllText(Path.Combine(results, "odd.kind.manifest.json"), manifest);
        File.WriteAllText(Path.Combine(results, "odd.kind.json"), "{}");

        var report = JsonDocument.Parse(Run("report", _root, "--json").Stdout).RootElement;

        JsonElement Of(string name) => report.GetProperty("runs").EnumerateArray()
            .Single(r => r.GetProperty("manifest").GetString()!.Contains(name, StringComparison.Ordinal));

        var nothing = Of("old.sweep");
        Assert.Contains("nothing to draw", nothing.GetProperty("study").GetProperty("says")[0].GetString(), StringComparison.Ordinal);
        Assert.False(nothing.TryGetProperty("unreadable", out _));


        // What it warned of is said, and where this machine keeps it is not.
        Assert.Contains("DRAWS_FAILED", nothing.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()));
        Assert.Equal("nothing to draw: it does not say what each draw gave", nothing.GetProperty("study").GetProperty("says")[0].GetString());

        foreach (var name in new[] { "bad.sweep", "odd.kind" })
        {
            var broken = Of(name);
            output.WriteLine(broken.GetProperty("unreadable").GetString()!);
            Assert.False(broken.TryGetProperty("study", out _));
        }

        Assert.Equal(1, report.GetProperty("studies").GetInt32());
        Assert.Equal(2, report.GetProperty("unreadable").GetInt32());
        Assert.Equal(0, report.GetProperty("withoutResult").GetInt32());

        Assert.Equal(0, Run("report", _root).ExitCode);
        var page = File.ReadAllText(Path.Combine(_root, "report.html"));
        Assert.Contains("nothing to draw", page, StringComparison.Ordinal);
        Assert.Contains("DRAWS_FAILED", page, StringComparison.Ordinal);

        // Its heading names the project's folder; what went wrong with a file names the file.
        Assert.DoesNotContain(Path.GetFullPath(results), page, StringComparison.Ordinal);
    }

    /// <summary>
    /// The counts and the diagnostics cannot disagree with each other.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>They did.</b> Each state was counted by a property and warned about by a locally
    /// spelled-out predicate, and when a third state arrived only one of the two learned
    /// about it - so one report said <c>withoutResult: 0</c> and, in the same document,
    /// warned that a run had stored no result. Two implementations of one quantity is the
    /// defect that made <c>run</c> and <c>test</c> disagree twice in this project; a
    /// predicate is small enough to look harmless spelled twice, which is why it was.
    /// </para>
    /// <para>
    /// So the invariant is asserted rather than the arithmetic: a warning is present exactly
    /// when its count is non-zero, in a project holding one run of every state at once.
    /// Checking one state at a time is what let the third slip through.
    /// </para>
    /// <para>
    /// <b>It does not catch the original slip, and saying so is the point.</b> Restoring the
    /// two-clause predicate fails <see cref="AStudyIsDrawn"/> and passes this,
    /// because in a fixture that has a genuine manifest-without-result *as well* as a study's
    /// answer both spellings return one. What this holds is the shape of the next slip - a
    /// fourth state, or a count and a warning parting company somewhere else - and a test
    /// whose teeth are claimed rather than measured is what this project keeps writing down.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheCountsAndTheWarningsAgree()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);

        var results = Path.Combine(_root, "results");
        var manifest = File.ReadAllText(Path.Combine(results, "drift.manifest.json"));

        // One of every state in one project: a good run, a study's answer, a manifest with
        // nothing beside it, and a result this build cannot read.
        File.WriteAllText(Path.Combine(results, "tol.sweep.manifest.json"), manifest);
        File.WriteAllText(Path.Combine(results, "tol.sweep.json"), """
            { "studyPath": "s", "modelPath": "m", "figureOfMerit": { "name": "flightTime", "unit": "us", "description": "d", "largerIsBetter": false },
              "nominal": 1.0, "succeeded": 0, "draws": 8, "sensitivity": [], "artifacts": [] }
            """);

        File.WriteAllText(Path.Combine(results, "gone.manifest.json"), manifest);

        File.WriteAllText(Path.Combine(results, "junk.manifest.json"), manifest);
        File.WriteAllText(Path.Combine(results, "junk.result.json"), """{ "outcome": 7 }""");

        var report = JsonDocument.Parse(Run("report", _root, "--json").Stdout).RootElement;

        var codes = report.GetProperty("warnings").EnumerateArray()
            .Select(w => w.GetProperty("code").GetString()!)
            .ToArray();

        output.WriteLine(string.Join(", ", codes));

        var pairs = new (string Count, string Code)[]
        {
            ("withoutResult", "report.manifest-without-result"),
            ("unreadable", "report.result-unreadable"),
        };

        foreach (var (count, code) in pairs)
        {
            var n = report.GetProperty(count).GetInt32();

            Assert.Equal(n > 0, codes.Contains(code));

            output.WriteLine($"{count} = {n}, '{code}' {(codes.Contains(code) ? "present" : "absent")}");
        }

        // The premise: all four states really are in play, so each pair above was tested
        // against a non-zero count rather than against two zeros agreeing.
        Assert.Equal(4, report.GetProperty("runs").GetArrayLength());
        Assert.Equal(1, report.GetProperty("withoutResult").GetInt32());
        Assert.Equal(1, report.GetProperty("studies").GetInt32());
        Assert.Equal(1, report.GetProperty("unreadable").GetInt32());
    }

    /// <summary>Nothing is written under a dry run (CLI-4).</summary>
    [Fact]
    public void ADryRunWritesNothing()
    {
        var model = Model("drift");

        Assert.Equal(0, Run("run", model).ExitCode);

        var (exit, stdout, _) = Run("report", _root, "--dry-run");

        Assert.Equal(0, exit);
        Assert.False(File.Exists(Path.Combine(_root, "report.html")));
        Assert.Contains("would write", stdout, StringComparison.Ordinal);

        output.WriteLine(stdout.Trim());
    }

    /// <summary>Every way a run can end has its sentence, and a build is known by seven characters of its commit.</summary>
    [Fact]
    public void WhatTheReportSaysIsInWords()
    {
        foreach (var end in Enum.GetNames<Einzel.Transport.Integration.TrajectoryOutcome>()
            .Concat(["MissedDetector", "DensityEvolved", "SequenceCompleted", "SpeciesFlown"]))
        {
            Assert.DoesNotContain(end, Einzel.Commands.ReportPage.Ended(end), StringComparison.Ordinal);
        }

        Assert.Equal("It ended as Odd.", Einzel.Commands.ReportPage.Ended("Odd"));
        Assert.Equal("26.2.0+e77327b", Einzel.Commands.VerifyCommand.ShortBuild("26.2.0+e77327b42ed5b2e5"));
        Assert.Equal("26.2.0+e77327b", Einzel.Commands.VerifyCommand.ShortBuild("26.2.0+e77327b"));
        Assert.Equal("26.2.0", Einzel.Commands.VerifyCommand.ShortBuild("26.2.0"));
        Assert.Equal("13.1", Einzel.Commands.RunCommand.Millivolts(0.0131));
        Assert.Equal("0.0068", Einzel.Commands.RunCommand.Millivolts(6.83e-6));
        Assert.Equal("0", Einzel.Commands.RunCommand.Millivolts(0.0));
    }
}
