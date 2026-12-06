using System.Text.RegularExpressions;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// No site in the engine derives a random stream by adding to a seed.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a source scan.</b> Each ion's collision sampler was once seeded
/// <c>new Random(Gas.Seed + index)</c>, and .NET's seeded generator is linear in its seed,
/// so the members of an ensemble were a lattice in the draw rather than a sample of it.
/// <c>MemberRandom</c> now mixes the seed, the member and the leg, and its own tests show
/// the lattice is gone. But a review found that <b>reverting every call site to the old
/// spelling failed nothing</b>: no physics test in the suite is sharp enough to see the
/// lattice, because each figure it moves moves inside its own sampling error. What the
/// item asked for was that no site can add an index again, and the only check that can
/// see a call site's spelling is one that reads it.
/// </para>
/// <para>
/// The rule is narrow on purpose: an argument list of <c>new Random(...)</c>,
/// <c>new MemberRandom(...)</c> or <c>new CollisionSampler(...)</c> that contains a
/// <c>+</c>. Comments are skipped, since the documentation of the defect names it.
/// </para>
/// </remarks>
public sealed partial class MemberStreamSiteTests(ITestOutputHelper output)
{
    [Fact]
    public void NoStreamIsSeededWithASum()
    {
        var root = RepositoryRoot();
        var sites = 0;
        var wrong = new List<string>();

        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderBy(p => p, StringComparer.Ordinal))
        {
            var code = StripComments(File.ReadAllText(path));

            foreach (var match in Construction().Matches(code).Cast<Match>())
            {
                var arguments = Arguments(code, match.Index + match.Length);

                sites++;

                if (arguments.Contains('+', StringComparison.Ordinal))
                {
                    wrong.Add($"{Path.GetRelativePath(root, path)}: new {match.Groups[1].Value}({arguments})");
                }
            }
        }

        output.WriteLine($"{sites} stream construction(s) read");

        // A scan that found nothing passes vacuously. The engine had a dozen of these; every
        // model collision stream is now made in DeclaredCollisions.ForMember, which leaves
        // eight, so the floor is set below that and well above none.
        Assert.True(sites >= 5, $"only {sites} stream constructions found; the scan is not reading the source");
        Assert.True(
            wrong.Count == 0,
            "a random stream is seeded with a sum, which is the correlated spelling MemberRandom "
            + "exists to retire - pass the member as its own argument:\n" + string.Join("\n", wrong));
    }

    /// <summary>The scan's rule refuses the old spelling, so it is not passing vacuously.</summary>
    [Fact]
    public void TheRuleRefusesTheOldSpelling()
    {
        const string old = "var s = new CollisionSampler(gas, m, q, model.Gas.Seed + index, member: 0);";
        var code = StripComments(old);
        var match = Construction().Match(code);

        Assert.True(match.Success);
        Assert.Contains('+', Arguments(code, match.Index + match.Length));

        // And a comment naming it is not code.
        Assert.DoesNotMatch(Construction(), StripComments("// new Random(seed + index)"));
    }

    /// <summary>The text between an opening parenthesis and its match.</summary>
    private static string Arguments(string code, int start)
    {
        var depth = 1;

        for (var i = start; i < code.Length; i++)
        {
            depth += code[i] switch { '(' => 1, ')' => -1, _ => 0 };

            if (depth == 0)
            {
                return code[start..i];
            }
        }

        return code[start..];
    }

    private static string StripComments(string text) =>
        Comment().Replace(text, string.Empty);

    [GeneratedRegex(@"new\s+(?:[\w.]+\.)?(Random|MemberRandom|CollisionSampler)\s*\(")]
    private static partial Regex Construction();

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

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
}
