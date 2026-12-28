using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// <c>docs/tutorial-first-lens.md</c> is run: every command on the page, in order, with the
/// edits the page describes, and what each prints is compared with what the page quotes.
/// </summary>
/// <remarks>
/// <para>
/// <b>Written because the page had already rotted.</b> The tutorial was written on 2026-11-14
/// by following it, and three weeks later both of its <c>einzel estimate</c> excerpts quoted a
/// solve rate, a time and a memory figure the program no longer prints, beside a sentence
/// calling the estimate pessimistic that a later change had made untrue. A newcomer's first
/// hour is the worst place for a page to disagree with the program, and nothing was holding
/// the two together.
/// </para>
/// <para>
/// <b>The page is the script.</b> Nothing about the session is repeated here: the commands are
/// the page's <c>$ einzel ...</c> lines, the study and the test are the page's own JSON blocks
/// written to the paths the page names, and each model edit is a pair of adjacent JSON blocks
/// on the page - the text to find and the text to put in its place. So a step added to the
/// page is run, and an edit the page gets wrong fails here as it would for a reader.
/// </para>
/// <para>
/// <b>What is compared.</b> Every quoted line must appear in what the command printed. Text is
/// compared exactly after path separators and runs of spaces are normalized; <c>...</c> stands
/// for anything, as the page says it does; numbers are compared to a relative 1e-5, because a
/// flight time's last digits differ between the Windows and Linux math libraries. Lines whose
/// content is a property of the machine or of the commit - timings, the measured solve rate,
/// the engine's commit, hashes, an interval that is integrator noise - are not compared whole,
/// and <see cref="MachineDependent"/> lists each kind with its reason and with what of it is
/// still held: the version before the commit, the runtime's major version, an estimate's
/// memory and the sentences of its account that do not depend on the machine. A kind with
/// nothing to hold is held to its label, which is never empty.
/// </para>
/// <para>
/// <b>This is not an engine regression test and its numbers are not expectations of the
/// physics.</b> It asserts that a document and the program agree, in whichever direction they
/// came apart. The closed-form checks of the lens itself are in the Fields and Library tests.
/// What it does assert of the physics is only the page's own arithmetic: that the focal
/// lengths the prose states follow from the positions the commands printed.
/// </para>
/// </remarks>
public sealed partial class TutorialFirstLensTests(ITestOutputHelper output)
{
    /// <summary>
    /// A kind of quoted line that cannot be compared whole: what marks it, why, and what of it
    /// is held all the same. <see cref="Hold"/> returns what is wrong, or null; where it is
    /// absent the line is held to its label.
    /// </summary>
    private sealed record Kind(Regex Pattern, string Why, Func<string, Command, IReadOnlyList<string>, string?>? Hold = null);

    /// <summary>The kinds, each with why its content cannot be held whole.</summary>
    private static readonly Kind[] MachineDependent =
    [
        new(new(@"^\d+\.\d+\.\d+\+"), "the version line carries the commit",
            (quoted, _, lines) => VersionThenCommit(quoted, lines, @"^", @"$")),
        new(new(@"^ok engine\b"), "doctor's engine line carries the commit",
            (quoted, _, lines) => VersionThenCommit(quoted, lines, @"^ok engine ", @"$")),
        new(new(@"^ok runtime\b"), "the runtime's patch version is this machine's", RuntimeMajor),
        new(new(@"^ok platform\b"), "doctor's account of this machine"),
        new(new(@"^(?:scan|sweep) \d+ evaluations, in the time of\b"), "how long they take together follows from how many cores there are", InTheTimeOf),
        new(new(@"^in flight\b"), "how many evaluations run at once is how many cores there are", InFlight),
        new(new(@"^total\b"), "a time rounded to a second, and a peak that is the memory of however many run at once", Total),
        new(new(@"^process\b"), "how far the program itself may grow, which its collector's settings decide and a test's do not share", Process),
        new(new(@"^basis:"), "the estimate's account of its own pilot, which takes one of two wordings by how long the pilot ran", Basis),
        new(new(@"^engine\b"), "the commit, and a hash of the model text",
            (quoted, _, lines) => VersionThenCommit(quoted, lines, @"^engine ", @", model sha256:[0-9a-f]+")),
        new(new(@"cycles at factor"), "a residual at the edge of double precision",
            (_, _, lines) => lines.Any(l => Regex.IsMatch(l, @"^\d+ cycles at factor \d+\.\d+, residual \S+ of initial$"))
                ? null
                : "and the command printed no line of the form 'N cycles at factor F, residual R of initial'"),
        new(new(@"^convergence in\b"), "the observed order is a fit to integrator noise"),
        new(new(@"^interval = integrator\b"), "the integrator's share of a flight time's interval is integrator noise, different on each math library; the mesh's share and which dominates are held", IntervalComponents),
        new(new(@"^energy drift\b"), "parts in a billion, different on each math library"),
        new(new(@"^energyDrift\b"), "the same quantity, in a test's report"),
        new(new(@"^steps\b"), "the step count follows the step controller's last bits"),
        new(new(@"^decimated to\b"), "the point counts follow the step count; the tolerance is the drawing's and is compared", Decimation),
        new(new(@"^\[Qualified\] CONVERGENCE_ORDER_BELOW_NOMINAL"), "an order fitted to noise, and on how many points"),
        new(ReportRow(), "a run's warning count includes CONVERGENCE_ORDER_BELOW_NOMINAL, an order fitted to noise", ReportCount),
    ];

    /// <summary>
    /// A line that carries the version and then the commit: the version the page writes is the
    /// tree's, and the command printed that version, followed by a commit where the build had
    /// one. The commit comes from SourceLink, which reads the <c>.git</c> directory, so a build
    /// from a source archive prints the version alone; the version is held either way.
    /// </summary>
    private static string? VersionThenCommit(string quoted, IReadOnlyList<string> lines, string before, string after)
    {
        var version = TreeVersion.Value;
        var written = Regex.Match(Normalize(quoted), before + @"(\d+\.\d+\.\d+)\+");

        if (!written.Success || written.Groups[1].Value != version)
        {
            return $"and the version in the tree is {version}";
        }

        var wanted = new Regex(before + Regex.Escape(version) + @"(?:\+[0-9a-f]{7,40})?" + after);

        return lines.Any(wanted.IsMatch) ? null : $"and the command printed no line matching {wanted}";
    }

    /// <summary>
    /// A row of <c>einzel report</c>: its mark, its manifest and its count of numbers are the
    /// session's and are compared; its count of warnings is the page's or one more. Each run's
    /// tolerance ladder fits an observed order to integrator noise, and where the fit lands
    /// below the threshold the run carries CONVERGENCE_ORDER_BELOW_NOMINAL. On the Linux runner
    /// the <c>lens-focus</c> row read one warning where Windows reads none, and the three
    /// 500 V runs of it each printed one line more than on Windows while the 600 V run did
    /// not. A run carries that code once at most, so one more is the whole range.
    /// </summary>
    private static string? ReportCount(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var written = ReportRow().Match(Normalize(quoted));

        if (!written.Success)
        {
            return "and it is not of the form 'MARK manifest N number(s), W warning(s)'";
        }

        var warnings = int.Parse(written.Groups[4].Value, CultureInfo.InvariantCulture);

        foreach (var line in lines)
        {
            var printed = ReportRow().Match(line);

            if (printed.Success
                && printed.Groups[1].Value == written.Groups[1].Value
                && printed.Groups[2].Value == written.Groups[2].Value
                && printed.Groups[3].Value == written.Groups[3].Value
                && printed.Groups[5].Value == written.Groups[5].Value)
            {
                var count = int.Parse(printed.Groups[4].Value, CultureInfo.InvariantCulture);

                return count == warnings || count == warnings + 1
                    ? null
                    : $"and the command printed {count} warning(s) for {written.Groups[2].Value}";
            }
        }

        return $"and the command printed no '{written.Groups[1].Value} {written.Groups[2].Value} {written.Groups[3].Value} number(s)' row";
    }

    /// <summary>The runtime's major version is the one this test, and so the command, runs on.</summary>
    private static string? RuntimeMajor(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var major = Environment.Version.Major.ToString(CultureInfo.InvariantCulture);

        if (!Regex.IsMatch(Normalize(quoted), @"^ok runtime " + major + @"\.\d"))
        {
            return $"and the runtime is .NET {major}";
        }

        return lines.Any(l => l.StartsWith($"ok runtime {major}.", StringComparison.Ordinal))
            ? null
            : $"and the command printed no 'ok runtime {major}.' line";
    }

    /// <summary>
    /// "decimated to D mm; trajectory N points to M": the counts follow the step controller,
    /// but D comes from the render specification and the page's dimensions, so it is compared.
    /// </summary>
    private static string? Decimation(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var written = DecimationLine().Match(Normalize(quoted));
        var printed = lines.Select(l => DecimationLine().Match(l)).FirstOrDefault(m => m.Success);

        if (!written.Success || printed is null)
        {
            return "and one of the two is not of the form 'decimated to D mm; trajectory N points to M'";
        }

        return written.Groups[1].Value == printed.Groups[1].Value
            ? null
            : $"and the command decimated to {printed.Groups[1].Value} mm";
    }

    /// <summary>"in flight N at once, M MiB each": M is the model's, N is the machine's.</summary>
    private static string? InFlight(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var written = InFlightLine().Match(Normalize(quoted));
        var printed = lines.Select(l => InFlightLine().Match(l)).FirstOrDefault(m => m.Success);

        if (!written.Success || printed is null)
        {
            return "and one of the two is not of the form 'in flight N at once, M MiB each'";
        }

        return written.Groups[2].Value == printed.Groups[2].Value
            ? null
            : $"and the command printed {printed.Groups[2].Value} MiB each";
    }

    /// <summary>
    /// "scan N evaluations, in the time of T": N is the study's and is compared; T is what the page's own N and
    /// its own "in flight" make it, since the machine's are others. A machine of one or two processors prints no T.
    /// </summary>
    private static string? InTheTimeOf(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var written = InTheTimeOfLine().Match(Normalize(quoted));
        var parallel = command.Quoted.Select(q => InFlightLine().Match(Normalize(q))).FirstOrDefault(m => m.Success);

        if (!written.Success || parallel is null)
        {
            return "and it is not of the form 'scan N evaluations, in the time of T' above an 'in flight' line";
        }

        var said = written.Groups[1].Value;

        if (!lines.Any(l => InTheTimeOfLine().Match(l) is { Success: true } printed && printed.Groups[1].Value == said))
        {
            return $"and the command printed no '{said}'";
        }

        var together = 1.0 + (double.Parse(written.Groups[2].Value, CultureInfo.InvariantCulture)
            / Math.Max(1.0, 0.7 * Math.Sqrt(double.Parse(parallel.Groups[1].Value, CultureInfo.InvariantCulture))));

        return Math.Abs(double.Parse(written.Groups[3].Value, CultureInfo.InvariantCulture) - together) <= 0.051
            ? null
            : $"and the page's own 'in flight' line makes it {together.ToString("0.0", CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// "total T s, peak P MiB". Where one thing runs at a time the peak is the model's and is
    /// compared; where several do, it is the page's own N times its own M, since N is the
    /// machine's. T is not compared, nor is its unit: a runner that stalled while the estimate was timed printed minutes.
    /// </summary>
    private static string? Total(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var written = TotalLine().Match(Normalize(quoted));
        var printed = lines.Select(l => TotalLine().Match(l)).FirstOrDefault(m => m.Success);

        if (!written.Success || printed is null)
        {
            return "and one of the two is not of the form 'total T s, peak P MiB'";
        }

        var peak = double.Parse(written.Groups[1].Value, CultureInfo.InvariantCulture);
        var parallel = command.Quoted.Select(q => InFlightLine().Match(Normalize(q))).FirstOrDefault(m => m.Success);

        if (parallel is null)
        {
            return written.Groups[1].Value == printed.Groups[1].Value
                ? null
                : $"and the command printed a peak of {printed.Groups[1].Value} MiB";
        }

        var product = int.Parse(parallel.Groups[1].Value, CultureInfo.InvariantCulture)
            * double.Parse(parallel.Groups[2].Value, CultureInfo.InvariantCulture);

        return Math.Abs(peak - product) <= 0.01 * product
            ? null
            : $"and the page's own 'in flight' line makes the peak {product.ToString("0.0", CultureInfo.InvariantCulture)} MiB";
    }

    /// <summary>
    /// "process up to P MiB while there is memory to spare": what the program's own settings make of
    /// the peak on the page's line above, since this test's process has the collector's ordinary ones.
    /// </summary>
    private static string? Process(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var written = ProcessLine().Match(Normalize(quoted));
        var total = command.Quoted.Select(q => TotalLine().Match(Normalize(q))).FirstOrDefault(m => m.Success);

        if (!written.Success || total is null || !lines.Any(l => ProcessLine().IsMatch(l)))
        {
            return "and one of the two is not of the form 'process up to P MiB while there is memory to spare', under a total";
        }

        var peak = double.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture);
        var grown = Einzel.Commands.EstimateOutcome.ProcessMemory(peak, new Dictionary<string, object> { ["GCConserveMem"] = 5L });

        return Math.Abs(double.Parse(written.Groups[1].Value, CultureInfo.InvariantCulture) - grown) <= 0.1 + (0.01 * grown)
            ? null
            : $"and the page's own peak makes it {grown.ToString("0.0", CultureInfo.InvariantCulture)} MiB";
    }

    /// <summary>
    /// The estimate's account of itself. Its sentences about the pilot - a rate, a time, a
    /// spread - are this machine's; the ones about the mesh and the next step in cost are the
    /// model's, and each of those the page quotes must be in what was printed.
    /// </summary>
    private static string? Basis(string quoted, Command command, IReadOnlyList<string> lines)
    {
        var printed = lines.FirstOrDefault(l => l.StartsWith("basis:", StringComparison.Ordinal));

        if (printed is null)
        {
            return "and the command printed no 'basis:' line";
        }

        var held = 0;

        foreach (var fragment in Normalize(quoted).Split("...", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var sentence in Regex.Split(fragment, @"(?<=\.) ").Select(f => f.Trim().TrimEnd(',').Trim()))
            {
                if (sentence.Length == 0 || OfThePilot().IsMatch(sentence))
                {
                    continue;
                }

                held++;

                if (!printed.Contains(sentence, StringComparison.Ordinal))
                {
                    return $"and the command's basis line does not say\n      {sentence}";
                }
            }
        }

        return held >= 2 ? null : "and fewer than two of its sentences are ones that can be held to the model";
    }

    /// <summary>
    /// The components line of a flight time through a solved field: its integrator share is the
    /// tolerance ladder's residual, which is integrator noise and read 1.49E-08 us on Windows
    /// against 3.59E-08 on Linux for the same lens; the mesh share and the dominance sentence
    /// are the same on both, and are held exactly.
    /// </summary>
    private static string? IntervalComponents(string quoted, Command command, IReadOnlyList<string> lines)
    {
        static string Masked(string line) =>
            IntegratorShare().Replace(Normalize(line), "integrator #");

        var wanted = Masked(quoted);

        return lines.Any(line => Masked(line) == wanted)
            ? null
            : $"and the command printed no line reading '{wanted}' with any integrator share";
    }

    [GeneratedRegex(@"integrator \S+")]
    private static partial Regex IntegratorShare();

    private static readonly Lazy<string> TreeVersion = new(() => Regex.Match(
        File.ReadAllText(Path.Combine(RepositoryRoot(), "Directory.Build.props")),
        @"<VersionPrefix>\s*([0-9.]+)\s*</VersionPrefix>").Groups[1].Value);

    /// <summary>Text after which a number is an interval or a residual, and is not compared.</summary>
    private static readonly string[] FreeAfter = ["+/- ", "off by "];

    /// <summary>
    /// A number of seconds or milliseconds is a wall-clock time, and is not compared: "solved in
    /// 271 ms", "0.08 s" in an estimate row. Microseconds are flight times and are compared.
    /// </summary>
    private static bool IsWallClock(string line, int after) =>
        WallClockUnit().Match(line, after) is { Success: true } unit && unit.Index == after;

    /// <summary>The tutorial, run.</summary>
    [Fact]
    public void EveryCommandOnThePagePrintsWhatThePageQuotes()
    {
        var page = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "tutorial-first-lens.md"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);

        var items = Items(page);
        var commands = items.OfType<Session>().SelectMany(s => s.Commands).ToList();

        // The controls. A parser that stopped finding commands would pass over nothing.
        Assert.True(commands.Count >= 25, $"only {commands.Count} commands were read from the tutorial");
        Assert.True(
            commands.Sum(c => c.Quoted.Count) >= 120,
            "fewer than 120 quoted output lines were read from the tutorial");

        foreach (var verb in new[] { "init", "new", "outline", "validate", "estimate", "solve", "run", "render", "scan", "test", "verify", "report" })
        {
            Assert.Contains(commands, c => c.Arguments.Length > 0 && c.Arguments[0] == verb);
        }

        var work = Path.Combine(Path.GetTempPath(), "einzel-tutorial-" + Guid.NewGuid().ToString("N"));
        var before = Directory.GetCurrentDirectory();
        var wrong = new List<string>();
        var printed = new List<(Command Command, List<string> Lines)>();
        var compared = 0;
        var inPart = 0;
        var byLabel = 0;

        Directory.CreateDirectory(work);

        try
        {
            Directory.SetCurrentDirectory(work);

            foreach (var item in items)
            {
                switch (item)
                {
                    case WriteFile write:
                        File.WriteAllText(write.Path, write.Content);
                        output.WriteLine($"wrote {write.Path} from the page");
                        break;

                    case EditFile edit:
                        Apply(edit);
                        output.WriteLine($"edited {edit.Path}: {edit.What}");
                        break;

                    case Session session:
                        foreach (var command in session.Commands)
                        {
                            if (command.Arguments is ["cd", var directory])
                            {
                                Directory.SetCurrentDirectory(directory);
                                continue;
                            }

                            var (exit, lines) = Cli(command.Arguments);
                            var expectedExit = command.Quoted.Any(q => q.StartsWith("STALE ", StringComparison.Ordinal)) ? 1 : 0;

                            printed.Add((command, lines));
                            output.WriteLine($"$ einzel {string.Join(' ', command.Arguments)}   -> exit {exit}, {lines.Count} lines, {command.Quoted.Count} quoted");

                            if (exit != expectedExit
                                && !OnlyThePythonInterpreterIsMissing(command, exit, lines)
                                && !OnlyTheMachineIsSlow(command, exit, lines))
                            {
                                wrong.Add($"`einzel {string.Join(' ', command.Arguments)}` exited {exit}, and the page shows it "
                                    + (expectedExit == 0 ? "succeeding" : "reporting a stale result")
                                    + ":\n      " + string.Join("\n      ", lines.Take(6)));
                                continue;
                            }

                            foreach (var quoted in command.Quoted)
                            {
                                var kind = MachineDependent.FirstOrDefault(m => m.Pattern.IsMatch(Normalize(quoted)));

                                if (kind?.Hold is not null)
                                {
                                    inPart++;

                                    if (kind.Hold(quoted, command, lines) is { } problem)
                                    {
                                        wrong.Add($"`einzel {string.Join(' ', command.Arguments)}`: the page quotes\n      {quoted}\n    {problem}");
                                    }

                                    continue;
                                }

                                if (kind is not null)
                                {
                                    var label = Label(quoted);

                                    byLabel++;

                                    // An empty label starts every line, and would hold nothing.
                                    Assert.True(label.Length > 0, $"'{quoted}' has no label to be held to: give its kind a check of its own");

                                    if (!lines.Any(l => l.StartsWith(label, StringComparison.Ordinal)))
                                    {
                                        wrong.Add($"`einzel {string.Join(' ', command.Arguments)}` printed no line starting '{label}', which the page quotes");
                                    }

                                    continue;
                                }

                                compared++;

                                var why = Mismatch(quoted, lines);

                                if (why is not null)
                                {
                                    wrong.Add($"`einzel {string.Join(' ', command.Arguments)}`: the page quotes\n      {quoted}\n    {why}");
                                }
                            }
                        }

                        break;
                }
            }

            wrong.AddRange(TheProseFollowsFromTheNumbers(page, printed));
        }
        finally
        {
            Directory.SetCurrentDirectory(before);

            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A scratch directory left behind is not what this test is about.
            }
        }

        output.WriteLine($"{printed.Count} commands run; {compared} quoted lines compared in full, {inPart} in part, {byLabel} by label");

        Assert.True(compared >= 90, $"only {compared} quoted lines were compared in full");
        Assert.True(
            wrong.Count == 0,
            $"docs/tutorial-first-lens.md and the program disagree in {wrong.Count} place(s). Re-run the "
            + "command and correct the page, or fix what changed:\n  - " + string.Join("\n  - ", wrong));
    }

    /// <summary>The comparison itself discriminates: it accepts what it should and nothing else.</summary>
    [Theory]
    [InlineData("flight time   8.394351 +/- 1.49E-08 us", "flight time 8.394352 +/- 9.9E-07 us", true)]
    [InlineData("flight time   8.394351 +/- 1.49E-08 us", "flight time 8.395351 +/- 1.49E-08 us", false)]
    [InlineData("final x       129.115873 mm", "final x 129.115873 mm", true)]
    [InlineData("final x       129.115873 mm", "final x 129.215873 mm", false)]
    [InlineData("wrote ...\\lens-tutorial\\models\\einzel-lens.json from template:einzel-lens", "wrote /tmp/x/lens-tutorial/models/einzel-lens.json from template:einzel-lens", true)]
    [InlineData("wrote ...\\lens-tutorial\\models\\einzel-lens.json from template:einzel-lens", "wrote /tmp/x/lens-tutorial/models/other.json from template:einzel-lens", false)]
    [InlineData("    schema 0.3, sha256:c0a941c293a9", "schema 0.3, sha256:ffff", true)]
    [InlineData("    schema 0.3, sha256:c0a941c293a9", "schema 0.4, sha256:c0a941c293a9", false)]
    [InlineData("3 of 3 results still stand", "2 of 3 results still stand", false)]
    [InlineData("solved in 271 ms", "solved in 1904 ms", true)]
    [InlineData("field 0  Solved2D       1025x65          0.08 s      8.6 MiB", "field 0 Solved2D 1025x65 0.31 s 8.6 MiB", true)]
    [InlineData("field 0  Solved2D       1025x65          0.87 s      9.1 MiB", "field 0 Solved2D 1025x65 0.08 s 8.6 MiB", false)]
    [InlineData("flight time   6.771252 +/- 2.94E-08 us", "flight time 6.871252 +/- 2.94E-08 us", false)]
    [InlineData("field 0  1025x65 at 0.1621 x 0.1875 mm (stretched)", "field 0 1025x65 at 0.1621 x 0.1875 mm (stretched)", true)]
    [InlineData("field 0  1025x65 at 0.1621 x 0.1875 mm (stretched)", "field 0 2049x65 at 0.1621 x 0.1875 mm (stretched)", false)]
    public void AQuotedLineMatchesOnlyWhatItQuotes(string quoted, string printedLine, bool matches) =>
        Assert.Equal(matches, Mismatch(quoted, [Normalize(printedLine)]) is null);

    /// <summary>
    /// A line that cannot be compared whole is still held to what of it is the model's or the
    /// tree's. <c>&lt;tree&gt;</c> stands for the version in the tree, which this must not
    /// restate.
    /// </summary>
    [Theory]
    [InlineData("<tree>+<commit>", "<tree>+93cc46fbfbf155aa7359516006a7ae2d018f3cbf", true)]
    [InlineData("25.9.9+<commit>", "<tree>+93cc46fbfbf155aa7359516006a7ae2d018f3cbf", false)]
    [InlineData("<tree>+<commit>", "anything at all", false)]
    [InlineData("<tree>+<commit>", "<tree>", true)]
    [InlineData("<tree>+<commit>", "<tree>+", false)]
    [InlineData("<tree>+<commit>", "<tree>-dirty", false)]
    [InlineData("<tree>+<commit>", "25.9.9", false)]
    [InlineData("ok engine <tree>+<commit>", "ok engine <tree>", true)]
    [InlineData("engine <tree>+<commit>, model sha256:8a298b2...", "engine <tree>, model sha256:ffee", true)]
    [InlineData("ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", "ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", true)]
    [InlineData("ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", "ok results/lens-focus.manifest.json 2 number(s), 1 warning(s)", true)]
    [InlineData("ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", "ok results/lens-focus.manifest.json 2 number(s), 2 warning(s)", false)]
    [InlineData("ok results/lens-focus.manifest.json 2 number(s), 1 warning(s)", "ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", false)]
    [InlineData("ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", "ok results/lens-focus.manifest.json 3 number(s), 0 warning(s)", false)]
    [InlineData("ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", "STALE results/lens-focus.manifest.json 2 number(s), 0 warning(s)", false)]
    [InlineData("ok results/lens-focus.manifest.json 2 number(s), 0 warning(s)", "ok results/einzel-lens.manifest.json 2 number(s), 0 warning(s)", false)]
    [InlineData("ok engine <tree>+<commit>", "ok engine <tree>+93cc46f", true)]
    [InlineData("ok engine 25.9.9+<commit>", "ok engine <tree>+93cc46f", false)]
    [InlineData("ok runtime 8.0.1", "ok runtime 8.0.1", false)]
    [InlineData("engine <tree>+<commit>, model sha256:8a298b2...", "engine <tree>+93cc46f, model sha256:ffee", true)]
    [InlineData("engine <tree>+<commit>, model sha256:8a298b2...", "engine 25.9.9+93cc46f, model sha256:ffee", false)]
    [InlineData("9 cycles at factor 0.0412, residual 3.43E-013 of initial", "8 cycles at factor 0.0398, residual 1.02E-012 of initial", true)]
    [InlineData("9 cycles at factor 0.0412, residual 3.43E-013 of initial", "solved in 271 ms", false)]
    [InlineData("total 0 s, peak 8.6 MiB", "total 3 s, peak 8.6 MiB", true)]
    [InlineData("total 1 s, peak 9.1 MiB", "total 0 s, peak 8.6 MiB", false)]
    [InlineData("in flight 9 at once, 8.6 MiB each", "in flight 4 at once, 8.6 MiB each", true)]
    [InlineData("in flight 9 at once, 9.1 MiB each", "in flight 9 at once, 8.6 MiB each", false)]
    [InlineData(
        "basis: Plane solves: 1.25 s per million nodes, measured on this machine - 16,929 nodes in 21 ms, ... The mesh is 0.162 x 0.188 mm against a requested 0.208 mm, ... which is 3.9x less. ...",
        "basis: Plane solves: 13 s per million nodes, the documented rate. The mesh is 0.162 x 0.188 mm against a requested 0.208 mm, because. Cost: 0.0169 M nodes, which is 3.9x less. Memory.",
        true)]
    [InlineData(
        "basis: Plane solves: 1.25 s per million nodes, measured on this machine - 16,929 nodes in 21 ms, ... The mesh is 0.162 x 0.188 mm against a requested 0.208 mm, ... which is 4.2x less. ...",
        "basis: Plane solves: 13 s per million nodes, the documented rate. The mesh is 0.162 x 0.188 mm against a requested 0.208 mm, because. Cost: 0.0169 M nodes, which is 3.9x less. Memory.",
        false)]
    public void ALineThatCannotBeComparedWholeIsStillHeld(string quoted, string printedLine, bool holds)
    {
        quoted = quoted.Replace("<tree>", TreeVersion.Value, StringComparison.Ordinal);
        printedLine = printedLine.Replace("<tree>", TreeVersion.Value, StringComparison.Ordinal);

        var kind = MachineDependent.First(m => m.Pattern.IsMatch(Normalize(quoted)));

        Assert.NotNull(kind.Hold);
        Assert.Equal(holds, kind.Hold(quoted, new Command([], [quoted]), [Normalize(printedLine)]) is null);
    }

    /// <summary>
    /// Where several evaluations run at once the quoted peak is the page's own count times its
    /// own memory for each, since the count is the machine's.
    /// </summary>
    [Theory]
    [InlineData("total 1 s, peak 77.3 MiB", true)]
    [InlineData("total 8 s, peak 81.9 MiB", false)]
    public void AParallelPeakIsThePagesOwnProduct(string total, bool holds)
    {
        var command = new Command([], ["in flight 9 at once, 8.6 MiB each", total]);

        Assert.Equal(holds, Total(total, command, ["in flight 4 at once, 8.6 MiB each", "total 2 s, peak 34.4 MiB"]) is null);
    }

    /// <summary>How long a study's evaluations take together follows from how many the page has in flight, and their count is held.</summary>
    [Theory]
    [InlineData("scan 9 evaluations, in the time of 5.3", "scan 9 evaluations, in the time of 7.4", true)]
    [InlineData("scan 9 evaluations, in the time of 5.3", "scan 9 evaluations", true)]
    [InlineData("scan 9 evaluations, in the time of 4.3", "scan 9 evaluations, in the time of 4.3", false)]
    [InlineData("scan 9 evaluations, in the time of 5.3", "scan 10 evaluations, in the time of 5.5", false)]
    public void WhatRunsTogetherIsThePagesOwnArithmetic(string quoted, string printed, bool holds) =>
        Assert.Equal(holds, InTheTimeOf(quoted, new Command([], ["in flight 9 at once, 8.6 MiB each", quoted]), [printed]) is null);

    /// <summary>What the program may grow to follows from the peak the page quotes above it.</summary>
    [Theory]
    [InlineData("process up to 93.0 MiB while there is memory to spare", true)]
    [InlineData("process up to 106.4 MiB while there is memory to spare", false)]
    public void WhatTheProcessMayGrowToFollowsFromThePagesPeak(string line, bool holds)
    {
        var command = new Command([], ["total 0 s, peak 9.0 MiB", line]);

        Assert.Equal(holds, Process(line, command, ["process up to 106.4 MiB while there is memory to spare"]) is null);
        Assert.NotNull(Process(line, command, ["total 0 s, peak 9.0 MiB"]));
    }

    /// <summary>
    /// The page's own arithmetic: the positions and focal lengths its prose states follow from
    /// what the commands printed.
    /// </summary>
    private List<string> TheProseFollowsFromTheNumbers(string page, List<(Command Command, List<string> Lines)> printed)
    {
        var wrong = new List<string>();

        double Value(List<string> lines, string label) =>
            double.Parse(
                Regex.Match(lines.First(l => l.StartsWith(label + " ", StringComparison.Ordinal)), Regex.Escape(label) + @"\s+(-?[0-9.]+)").Groups[1].Value,
                CultureInfo.InvariantCulture);

        double Parameter(string name) =>
            double.Parse(
                Regex.Match(
                    string.Join('\n', printed.First(p => p.Command.Arguments[0] == "outline").Lines),
                    @"^" + name + @"\s+([0-9.]+)\s",
                    RegexOptions.Multiline).Groups[1].Value,
                CultureInfo.InvariantCulture);

        // The four flights of the second model, in the order the page makes them: 500 V, 600 V,
        // 600 V on the doubled mesh, and 500 V again at the end.
        var focus = printed
            .Where(p => p.Command.Arguments is ["run", "models/lens-focus.json"])
            .Select(p => (X: Value(p.Lines, "final x"), T: Value(p.Lines, "flight time")))
            .ToList();

        if (focus.Count != 4)
        {
            wrong.Add($"the page runs models/lens-focus.json {focus.Count} times, and its prose is checked against four");
            return wrong;
        }

        var midplane = Parameter("entranceLength") + Parameter("gap") + (Parameter("centerLength") / 2.0);

        void Stated(string sentence)
        {
            if (!page.Replace('\n', ' ').Contains(sentence, StringComparison.Ordinal))
            {
                wrong.Add($"the commands give '{sentence}', and the page does not say so");
            }
        }

        string F(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        Stated($"{F(Parameter("entranceLength"), "0")} + {F(Parameter("gap"), "0")} + {F(Parameter("centerLength"), "0")}/2 = {F(midplane, "0")} mm");
        Stated($"crosses the axis at **{F(focus[0].X, "0.0")} mm**");
        Stated($"the focal length is about {F(focus[0].X - midplane, "0")} mm");
        Stated($"moved upstream to **{F(focus[1].X, "0.0")} mm**");
        Stated($"now about {F(focus[1].X - midplane, "0")} mm from the midplane");
        Stated($"Doubling the mesh moved the focus by {F(Math.Abs(focus[2].X - focus[1].X), "0.00")} mm and the flight time by about {F(Math.Abs(focus[2].T - focus[1].T) * 1000.0, "0")} ns");

        // "two parts in ten thousand", and the tolerance the page's own test is given.
        var relative = Math.Abs(focus[2].T - focus[1].T) / focus[1].T;

        if (relative is < 1.5e-4 or > 2.5e-4)
        {
            wrong.Add($"doubling the mesh moved the flight time by {relative:E2} relative, and the page says two parts in ten thousand");
        }

        // Putting both parameters back gives the first answer back.
        if (Math.Abs(focus[3].X - focus[0].X) > 1e-6 * focus[0].X)
        {
            wrong.Add($"the last run lands at {focus[3].X} mm and the first at {focus[0].X}: setting the parameters back did not give the model back");
        }

        // The template solves with nothing to say, and the page's deliberate edit earns the
        // warning it describes. Both matter: a newcomer's first solve must be clean.
        var solves = printed.Where(p => p.Command.Arguments[0] == "solve").ToList();

        if (solves.Count != 2
            || solves[0].Lines.Any(l => l.StartsWith('['))
            || !solves[1].Lines.Any(l => l.Contains("mesh.node-on-shared-face", StringComparison.Ordinal)))
        {
            wrong.Add("the page says the first solve is clean and the second, after the edit, warns of mesh.node-on-shared-face");
        }

        Stated("This model solves without a warning.");

        // "The 500 V and 600 V rows match the single runs in step 9."
        var scan = printed.First(p => p.Command.Arguments[0] == "scan").Lines;

        foreach (var (volts, flight) in new[] { (500, focus[0].T), (600, focus[1].T) })
        {
            var row = scan.FirstOrDefault(l => Regex.IsMatch(l, @"^" + volts + @"\s+[0-9.]+$"));

            if (row is null)
            {
                wrong.Add($"the scan printed no row for {volts} V");
                continue;
            }

            var scanned = double.Parse(row.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture);

            if (Math.Abs(scanned - flight) > 1e-6 * flight)
            {
                wrong.Add($"the scan's {volts} V row is {scanned} us and the single run printed {flight}: the page says they match");
            }
        }

        // "the scan took 1.1 s against the estimated 1 s": the second number is the page's own
        // quoted estimate. The first is a wall-clock time and is nobody's to hold.
        var took = Regex.Match(page.Replace('\n', ' '), @"the scan took [0-9.]+ s against the estimated ([0-9.]+) s\b");
        var estimated = printed
            .Where(p => p.Command.Arguments is ["estimate", var what] && what.StartsWith("studies/", StringComparison.Ordinal))
            .SelectMany(p => p.Command.Quoted)
            .Select(q => Regex.Match(Normalize(q), @"^total ([0-9.]+) s,"))
            .FirstOrDefault(m => m.Success);

        if (!took.Success || estimated is null)
        {
            wrong.Add("the page no longer says how long the scan took against its estimate, or no longer quotes the estimate's total");
        }
        else if (took.Groups[1].Value != estimated.Groups[1].Value)
        {
            wrong.Add($"the prose says the scan was estimated at {took.Groups[1].Value} s and the estimate the page quotes says {estimated.Groups[1].Value} s");
        }

        output.WriteLine($"focus at {focus[0].X:F3} mm (500 V), {focus[1].X:F3} mm (600 V), {focus[2].X:F3} mm on the doubled mesh; midplane {midplane} mm");

        return wrong;
    }

    /// <summary>
    /// The words before the first one that carries a digit, two at most: "energy drift",
    /// "ok platform", "steps".
    /// </summary>
    private static string Label(string quoted) =>
        string.Join(' ', Normalize(quoted).Split(' ').TakeWhile(w => !w.Any(char.IsAsciiDigit)).Take(2));

    /// <summary>Why no printed line matches a quoted one, or null when one does.</summary>
    private static string? Mismatch(string quoted, IReadOnlyList<string> printedLines)
    {
        var line = Normalize(quoted);
        var pattern = new StringBuilder("^");
        var numbers = new List<(double Value, bool Free)>();
        var position = 0;

        foreach (var token in Token().Matches(line).Cast<Match>())
        {
            pattern.Append(Regex.Escape(line[position..token.Index]));
            position = token.Index + token.Length;

            if (token.Value == "...")
            {
                pattern.Append(".*");
            }
            else if (token.Value.StartsWith("sha256:", StringComparison.Ordinal))
            {
                pattern.Append(@"sha256:[0-9a-f]+(?:\.\.\.)?");
            }
            else
            {
                var free = FreeAfter.Any(f => line[..token.Index].EndsWith(f, StringComparison.Ordinal))
                    || IsWallClock(line, token.Index + token.Length);

                numbers.Add((double.Parse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture), free));
                pattern.Append(@"([-+]?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)");
            }
        }

        pattern.Append(Regex.Escape(line[position..])).Append('$');

        var regex = new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
        string? nearest = null;

        foreach (var printed in printedLines)
        {
            var match = regex.Match(printed);

            if (!match.Success)
            {
                continue;
            }

            var agree = true;

            for (var i = 0; i < numbers.Count && agree; i++)
            {
                var actual = double.Parse(match.Groups[i + 1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
                var (expected, free) = numbers[i];

                agree = free || Math.Abs(actual - expected) <= Math.Max(1e-5 * Math.Abs(expected), 1e-12);
            }

            if (agree)
            {
                return null;
            }

            nearest ??= printed;
        }

        return nearest is null
            ? "and the command printed no such line"
            : $"and the command printed\n      {nearest}";
    }

    /// <summary>One line, as compared: forward slashes, single spaces, no indentation.</summary>
    private static string Normalize(string line) =>
        Spaces().Replace(line.Replace('\\', '/'), " ").Trim();

    /// <summary>
    /// <c>einzel doctor</c> exits 1 when any check fails, and a machine without Python fails
    /// the interpreter check. The page leaves those lines out and says the interpreter does not
    /// matter here, so that one failure, and only that one, is the page's success.
    /// </summary>
    private static bool OnlyThePythonInterpreterIsMissing(Command command, int exit, IReadOnlyList<string> lines)
    {
        if (exit != 1 || command.Arguments is not ["doctor", ..])
        {
            return false;
        }

        var warnings = lines.Where(l => l.StartsWith("WARN", StringComparison.Ordinal)).ToList();

        return warnings.Count == 1 && warnings[0].StartsWith("WARN python interpreter ", StringComparison.Ordinal);
    }

    /// <summary>The slowest solve rate, in seconds per million nodes, of a machine the page's estimates fit.</summary>
    /// <remarks>
    /// The page's scan is nine solves of 66,625 nodes, so it passes the cost gate's 30 s only
    /// where a solve costs more than about 45 s per million nodes; a workstation measures 15 to
    /// 30. Below this, an estimate over the gate is the engine's billing and not the machine.
    /// </remarks>
    private const double SlowMachineSecondsPerMillionNodes = 40.0;

    /// <summary>
    /// <c>einzel estimate</c> exits 3 when the cost it measured is above its gate, and it
    /// measures on the machine it runs on: a Windows runner timing a small solve at 117 s per
    /// million nodes put the page's nine-point scan at 83 s and failed the test. So exit 3 is
    /// the page's success where the estimate itself says the machine is that slow, and the
    /// rows it printed are still compared. An estimate over the gate at an ordinary rate is a
    /// change in what is billed, and fails.
    /// </summary>
    private static bool OnlyTheMachineIsSlow(Command command, int exit, IReadOnlyList<string> lines)
    {
        if (exit != 3 || command.Arguments is not ["estimate", ..])
        {
            return false;
        }

        var rate = lines
            .Select(line => Regex.Match(line, @"([0-9.]+) s per million nodes, measured on this machine"))
            .FirstOrDefault(match => match.Success);

        return rate is not null
            && double.Parse(rate.Groups[1].Value, CultureInfo.InvariantCulture) >= SlowMachineSecondsPerMillionNodes;
    }

    /// <summary>
    /// The estimate allowance admits a slow machine and nothing else: the gate passed at an
    /// ordinary rate, no measured rate, another exit code and another verb still fail.
    /// </summary>
    [Fact]
    public void EstimateMayExitThreeOnlyOnASlowMachine()
    {
        var estimate = new Command(["estimate", "studies/focus-vs-voltage.json"], []);
        const string Slow = "basis: Plane solves: 117 s per million nodes, measured on this machine by solving this geometry";
        const string Ordinary = "basis: Plane solves: 22.4 s per million nodes, measured on this machine by solving this geometry";

        Assert.True(OnlyTheMachineIsSlow(estimate, 3, ["total 83 s, peak 35.9 MiB", Slow]));
        Assert.False(OnlyTheMachineIsSlow(estimate, 3, ["total 83 s, peak 35.9 MiB", Ordinary]));
        Assert.False(OnlyTheMachineIsSlow(estimate, 3, ["total 83 s, peak 35.9 MiB", "basis: analytic"]));
        Assert.False(OnlyTheMachineIsSlow(estimate, 1, [Slow]));
        Assert.False(OnlyTheMachineIsSlow(new Command(["run", "m.json"], []), 3, [Slow]));
    }

    /// <summary>
    /// The doctor allowance admits a missing interpreter and nothing else: another failing
    /// check, a second warning beside it, or another verb are all still failures.
    /// </summary>
    [Fact]
    public void DoctorMayFailOnlyForAMissingInterpreter()
    {
        var doctor = new Command(["doctor"], []);
        string[] ok = ["ok engine 26.1.0+abc1234", "ok runtime 10.0.15"];
        var python = "WARN python interpreter not found: extensions cannot run. Install python3, or put it on the path";
        var schema = "WARN schema descriptions unavailable: no XML documentation beside the engine";

        Assert.True(OnlyThePythonInterpreterIsMissing(doctor, 1, [.. ok, python]));
        Assert.False(OnlyThePythonInterpreterIsMissing(doctor, 1, [.. ok, schema]));
        Assert.False(OnlyThePythonInterpreterIsMissing(doctor, 1, [.. ok, python, schema]));
        Assert.False(OnlyThePythonInterpreterIsMissing(doctor, 1, [.. ok]));
        Assert.False(OnlyThePythonInterpreterIsMissing(doctor, 6, [.. ok, python]));
        Assert.False(OnlyThePythonInterpreterIsMissing(new Command(["validate", "m.json"], []), 1, [.. ok, python]));
    }

    private static (int Exit, List<string> Lines) Cli(string[] arguments)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;
        int exit;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            exit = Program.Main(arguments);
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }

        // Both streams: the page shows a terminal, where a warning on stderr and a result on
        // stdout arrive in one window.
        var lines = (stdout + "\n" + stderr)
            .Split('\n')
            .Select(Normalize)
            .Where(l => l.Length > 0)
            .ToList();

        return (exit, lines);
    }

    private static void Apply(EditFile edit)
    {
        var text = File.ReadAllText(edit.Path);
        var find = new Regex(string.Join(@"\s+", edit.Find.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape)));
        var from = 0;

        if (edit.After is not null)
        {
            from = text.IndexOf(edit.After, StringComparison.Ordinal);

            Assert.True(from >= 0, $"{edit.Path} has no {edit.After}, which the page tells the reader to find");
        }
        else
        {
            Assert.True(
                find.Count(text) == 1,
                $"the text the page says to replace occurs {find.Count(text)} times in {edit.Path}, so the instruction is ambiguous");
        }

        var match = find.Match(text, from);

        // The edit must happen: a test that edits a file and does not check the edit is one
        // that can silently stop testing anything.
        Assert.True(match.Success, $"{edit.Path} does not contain the text the page says to replace:\n{edit.Find}");

        File.WriteAllText(edit.Path, text[..match.Index] + edit.Replace + text[(match.Index + match.Length)..]);
    }

    private abstract record Item;

    private sealed record Command(string[] Arguments, List<string> Quoted);

    private sealed record Session(List<Command> Commands) : Item;

    private sealed record WriteFile(string Path, string Content) : Item;

    private sealed record EditFile(string Path, string? After, string Find, string Replace, string What) : Item;

    /// <summary>
    /// The page as a sequence of things a reader does: sessions of commands, files to create,
    /// and edits to make.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A fenced block whose first line starts with <c>$ </c> is a session. A <c>json</c> block
    /// introduced by "Create `path`:" is a file to write. Any other <c>json</c> block is the
    /// first of a pair - what to find, then what to put there - in the model the prose last
    /// named; "the `center` electrode" in the prose means the text is looked for from that
    /// electrode on, since the same line appears in every tube.
    /// </para>
    /// </remarks>
    private static List<Item> Items(string page)
    {
        var items = new List<Item>();
        var blocks = Fence().Matches(page).Cast<Match>().ToList();
        var proseFrom = 0;
        string? pendingFind = null;

        foreach (var block in blocks)
        {
            var prose = page[proseFrom..block.Index];
            var language = block.Groups[1].Value;
            var body = block.Groups[2].Value;

            proseFrom = block.Index + block.Length;

            if (language.Length == 0 && body.StartsWith("$ ", StringComparison.Ordinal))
            {
                var commands = new List<Command>();

                foreach (var line in body.Split('\n'))
                {
                    if (line.StartsWith("$ ", StringComparison.Ordinal))
                    {
                        var words = line[2..].Split(' ', StringSplitOptions.RemoveEmptyEntries);

                        Assert.DoesNotContain(words, w => w.Contains('"', StringComparison.Ordinal) || w.Contains('\'', StringComparison.Ordinal));

                        if (words[0] == "einzel")
                        {
                            commands.Add(new Command(words[1..], []));
                        }
                        else
                        {
                            Assert.True(words is ["cd", _], $"the tutorial runs '{line}', which is neither einzel nor cd");
                            commands.Add(new Command(words, []));
                        }
                    }
                    else if (line.Trim().Length > 0 && line.Trim() != "...")
                    {
                        commands[^1].Quoted.Add(line);
                    }
                }

                items.Add(new Session(commands));
                continue;
            }

            if (language != "json")
            {
                continue;
            }

            var create = Regex.Match(prose, @"Create\s+`([^`]+\.json)`:\s*$");

            if (create.Success)
            {
                items.Add(new WriteFile(create.Groups[1].Value, body));
                continue;
            }

            if (pendingFind is null)
            {
                pendingFind = body;

                var named = Regex.Matches(prose, @"`(models/[a-z-]+\.json)`").LastOrDefault();

                Assert.True(named is not null || items.OfType<EditFile>().Any(), "an edit is described before any model is named");

                var path = named?.Groups[1].Value ?? items.OfType<EditFile>().Last().Path;
                var after = prose.Contains("`center` electrode", StringComparison.Ordinal) ? "\"name\": \"center\"" : null;

                items.Add(new EditFile(path, after, body, string.Empty, string.Empty));
                continue;
            }

            var open = (EditFile)items[^1];
            var complete = open with { Replace = body, What = $"replaced {Normalize(pendingFind.Split('\n')[0])} ..." };

            items[^1] = complete;
            pendingFind = null;
        }

        Assert.True(pendingFind is null, "the page ends with half an edit: text to find and nothing to replace it with");

        return items;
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

    /// <summary>A fenced block: its language, and its body without the closing fence.</summary>
    [GeneratedRegex(@"^```([a-z]*)\n(.*?)\n```$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Fence();

    /// <summary>An ellipsis, a hash, or a number that is not part of a word.</summary>
    [GeneratedRegex(@"\.\.\.|sha256:[0-9a-f]+(?:\.\.\.)?|(?<![A-Za-z_0-9.])[-+]?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?(?![A-Za-z_0-9])")]
    private static partial Regex Token();

    [GeneratedRegex(@"^(ok|STALE|study|NOANSWER|BROKEN) (results/\S+) (\d+) number\(s\), (\d+) warning\(s\)(.*)$")]
    private static partial Regex ReportRow();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^in flight (\d+) at once, (\d+(?:\.\d+)?) MiB each$")]
    private static partial Regex InFlightLine();

    [GeneratedRegex(@"^((?:scan|sweep) (\d+) evaluations)(?:, in the time of (\d+\.\d))?$")]
    private static partial Regex InTheTimeOfLine();

    [GeneratedRegex(@"^decimated to (\S+) mm; trajectory \d+ points to \d+$")]
    private static partial Regex DecimationLine();

    [GeneratedRegex(@"^total \d+(?:\.\d+)? (?:s|min|h|days), peak (\d+(?:\.\d+)?) MiB$")]
    private static partial Regex TotalLine();

    [GeneratedRegex(@"^process up to (\d+(?:\.\d+)?) MiB while there is memory to spare$")]
    private static partial Regex ProcessLine();

    /// <summary>
    /// What marks a sentence of the estimate's account as this machine's: that it was measured
    /// here, or a wall-clock time, a rate or a spread.
    /// </summary>
    [GeneratedRegex(@"measured|[0-9] m?s\b|spread|the documented rate|pilot")]
    private static partial Regex OfThePilot();

    /// <summary>The unit of a wall-clock time, directly after its number.</summary>
    [GeneratedRegex(@" m?s(?![A-Za-z])")]
    private static partial Regex WallClockUnit();
}
