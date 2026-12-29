using System.Text.RegularExpressions;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Every consumer that flies an ion is enumerated, and each one flies the declared gas.
/// </summary>
/// <remarks>
/// <para>
/// The integrator's <c>collisions</c> parameter defaults to none, so the shortest call to
/// it is a vacuum flight whatever the model declares. The figures of merit, the section
/// and animation renderers, the viewport, the secular-frequency figure and
/// <c>einzel preview</c> each wrote that call. A behavioral test per consumer catches
/// the consumers that exist; this reads the sources, so it catches the next one on the
/// day it is written.
/// </para>
/// <para>
/// Four rules, over every source file outside <c>Einzel.Transport</c>. Nothing constructs
/// a collision sampler: it is asked of <c>DeclaredCollisions</c> or <c>DeclaredFlight</c>.
/// Every call to an integrator passes a collision argument that is not spelled as none,
/// unless its file is listed below as having no model and so no gas. The gas itself is
/// resolved from the model's directory by <c>DeclaredFlight.GasFor</c> alone. And the
/// files that fly an ion are exactly the listed ones, so a new consumer has to be added
/// here by somebody who has read this.
/// </para>
/// <para>
/// It is a text scan and says what it is: it sees that an argument is passed, not that
/// the right one is. <c>DeclaredFlightTests</c> holds the viewport and the preview to the
/// physics.
/// </para>
/// </remarks>
public sealed partial class DeclaredFlightConsumerTests(ITestOutputHelper output)
{
    /// <summary>The files that fly an ion through a model, each through its declared gas.</summary>
    private static readonly string[] Consumers =
    [
        "src/Einzel.Commands/DeclaredFlight.cs",
        "src/Einzel.Commands/EstimateCommand.cs",
        "src/Einzel.Commands/FiguresOfMerit.Envelopes.cs",
        "src/Einzel.Commands/FiguresOfMerit.WhyNone.cs",
        "src/Einzel.Commands/FiguresOfMerit.cs",
        "src/Einzel.Commands/ModeComparison.cs",
        "src/Einzel.Commands/PreviewCommand.cs",
        "src/Einzel.Commands/RegimeCommand.cs",
        "src/Einzel.Commands/RunCommand.cs",
        "src/Einzel.Commands/SequencedRun.cs",
        "src/Einzel.Commands/ViewportCommand.cs",
        "src/Einzel.Render/AnimationRenderer.cs",
        "src/Einzel.Render/SectionRenderer.cs",
    ];

    /// <summary>The files that fly an ion with no model behind it, and why that is a vacuum.</summary>
    private static readonly Dictionary<string, string> NoGasToFly = new(StringComparer.Ordinal)
    {
        ["src/Einzel.Library/MirrorPair.cs"] =
            "a mirror pair built in code from a profile: no model document, so no gas block",
        ["src/Einzel.Commands/MeshUncertainty.cs"] =
            "the mesh estimate's companion flight, which declines any model that declares a gas "
            + "before it flies, so it only ever flies a vacuum",
    };

    /// <summary>The calls that start a flight.</summary>
    /// <remarks>
    /// <c>FlyReported</c> is the figures of merit's own wrapper round the integrator, which
    /// keeps the stream's warnings; it takes its collisions as an argument like the rest.
    /// </remarks>
    [GeneratedRegex(@"\b(TrajectoryIntegrator\.Integrate|PacketIntegrator\.Fly|FlightTimeStudy\.Run|RecordedFlight\.Fly|RecordedFlight\.FlyOnce|DeclaredFlight\.Fly|DeclaredFlight\.Record|DeclaredFlight\.RecordOnce|FlyReported)\s*\(")]
    private static partial Regex FlightCall();

    /// <summary>A sampler constructed by name, or target-typed into a declared variable.</summary>
    [GeneratedRegex(@"\bnew\s+([A-Za-z_.]+\.)?CollisionSampler\s*\(|\bCollisionSampler\??\s+\w+\s*=\s*new\s*\(")]
    private static partial Regex SamplerConstruction();

    [GeneratedRegex("collisions|sampler", RegexOptions.IgnoreCase)]
    private static partial Regex CollisionArgument();

    /// <summary>A collision argument that names the parameter and hands it nothing.</summary>
    [GeneratedRegex(@"\b(collisions|sampler)\s*:\s*(null|default)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NullCollisionArgument();

    /// <summary>Whether a call's arguments hand it a collision stream that is not spelled as none.</summary>
    private static bool HandsCollisions(string arguments) =>
        CollisionArgument().IsMatch(arguments) && !NullCollisionArgument().IsMatch(arguments);

    /// <summary>Resolving a model's gas from its directory, which one function does.</summary>
    [GeneratedRegex(@"\bGasFlowImport\.Resolve\s*\(")]
    private static partial Regex GasResolution();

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

    /// <summary>Every source file outside the transport assembly, with its comments blanked.</summary>
    private static List<(string File, string Code)> Sources()
    {
        var root = RepositoryRoot();
        var separator = Path.DirectorySeparatorChar;

        var sources = Directory
            .EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
                && !path.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
                && !path.Contains($"{separator}Einzel.Transport{separator}", StringComparison.Ordinal))
            .Select(path => (
                Path.GetRelativePath(root, path).Replace('\\', '/'),
                string.Join(
                    '\n',
                    File.ReadAllLines(path).Select(
                        line => line.TrimStart().StartsWith("//", StringComparison.Ordinal) ? string.Empty : line))))
            .OrderBy(source => source.Item1, StringComparer.Ordinal)
            .ToList();

        Assert.True(sources.Count > 100, "the source was not found");

        return sources;
    }

    /// <summary>The text between a call's opening parenthesis and the one that closes it.</summary>
    private static string Arguments(string code, int open)
    {
        var depth = 0;

        for (var at = open; at < code.Length; at++)
        {
            depth += code[at] switch { '(' => 1, ')' => -1, _ => 0 };

            if (depth == 0)
            {
                return code[(open + 1)..at];
            }
        }

        return code[(open + 1)..];
    }

    /// <summary>The files that start a flight are the listed ones, and no others.</summary>
    [Fact]
    public void TheConsumersThatFlyAnIonAreTheListedOnes()
    {
        var found = Sources()
            .Where(source => FlightCall().IsMatch(source.Code))
            .Select(source => source.File)
            .ToList();

        foreach (var file in found)
        {
            output.WriteLine(file);
        }

        Assert.Equal(
            Consumers.Concat(NoGasToFly.Keys).Order(StringComparer.Ordinal),
            found.Order(StringComparer.Ordinal));
    }

    /// <summary>Every flight a consumer starts is handed a collision argument.</summary>
    /// <remarks>
    /// <c>DeclaredFlight.Fly</c>, <c>DeclaredFlight.Record</c> and
    /// <c>DeclaredFlight.RecordOnce</c> have no way to be called without the gas, so they are
    /// not checked for one. <c>RecordedFlight.Fly</c> and <c>RecordedFlight.FlyOnce</c> require
    /// their stream too, and are checked anyway. Every other entry point defaults to vacuum.
    /// </remarks>
    [Fact]
    public void EveryFlightIsHandedTheDeclaredCollisions()
    {
        var bare = new List<string>();
        var calls = 0;

        foreach (var (file, code) in Sources())
        {
            if (NoGasToFly.ContainsKey(file))
            {
                continue;
            }

            foreach (Match call in FlightCall().Matches(code))
            {
                calls++;

                if (call.Groups[1].Value is "DeclaredFlight.Fly" or "DeclaredFlight.Record" or "DeclaredFlight.RecordOnce")
                {
                    continue;
                }

                var arguments = Arguments(code, call.Index + call.Length - 1);

                if (!HandsCollisions(arguments))
                {
                    var line = code[..call.Index].Count(c => c == '\n') + 1;

                    bare.Add($"{file}:{line} {call.Groups[1].Value}({Regex.Replace(arguments, @"\s+", " ")})");
                }
            }
        }

        output.WriteLine($"{calls} flights started outside Einzel.Transport");

        Assert.True(calls >= 20, "the calls were not found");
        Assert.Empty(bare);
    }

    /// <summary>Nothing outside the transport assembly makes a collision stream of its own.</summary>
    [Fact]
    public void NothingOutsideTheTransportConstructsACollisionSampler()
    {
        var found = Sources()
            .SelectMany(source => SamplerConstruction().Matches(source.Code)
                .Select(match => $"{source.File}:{source.Code[..match.Index].Count(c => c == '\n') + 1}"))
            .ToList();

        Assert.Empty(found);
    }

    /// <summary>The scan's own rules catch the ways the defect has been and could be written.</summary>
    [Theory]
    [InlineData("TrajectoryIntegrator.Integrate(launch, species, field, settings, detector, recorder);", false)]
    [InlineData("TrajectoryIntegrator.Integrate(\n    launch, species, field, settings, detector);", false)]
    [InlineData("TrajectoryIntegrator.Integrate(launch, species, field, settings, detector, scout, Sampler());", true)]
    [InlineData("TrajectoryIntegrator.Integrate(a, s, f, t, (in PhaseState p) => Dot(p), collisions: c);", true)]
    [InlineData("TrajectoryIntegrator.Integrate(a, s, f, t, d, recorder, collisions: null);", false)]
    [InlineData("TrajectoryIntegrator.Integrate(a, s, f, t, d, recorder, collisions: default);", false)]
    [InlineData("TrajectoryIntegrator.Integrate(a, s, f, t, d, recorder, null);", false)]
    public void TheScanTellsABareFlightFromOneWithCollisions(string code, bool passes)
    {
        var call = FlightCall().Match(code);

        Assert.True(call.Success);
        Assert.Equal(passes, HandsCollisions(Arguments(code, call.Index + call.Length - 1)));
    }

    /// <summary>A sampler made by either spelling of a constructor is seen.</summary>
    [Theory]
    [InlineData("var s = new CollisionSampler(gas, m, q, seed);")]
    [InlineData("var s = new Transport.Collisions.CollisionSampler(gas, m, q, seed);")]
    [InlineData("CollisionSampler s = new(gas, m, q, seed);")]
    [InlineData("CollisionSampler? s = new (gas, m, q, seed);")]
    public void TheScanSeesASamplerMadeEitherWay(string code) =>
        Assert.Matches(SamplerConstruction(), code);

    /// <summary>The gas is resolved from the model's directory in one place.</summary>
    /// <remarks>
    /// <para>
    /// A shared collision stream is not enough on its own: the gas it is drawn from was
    /// resolved inline at a dozen call sites, and they did not agree about a model with no
    /// directory - <c>DeclaredFlight.GasFor</c> refuses an imported field it cannot place,
    /// while the regime inspector and the viewport's density paths resolved it against the
    /// working directory instead. So the regime inspector flew <c>DeclaredFlight.Record</c>
    /// through a gas <c>DeclaredFlight</c> had not built.
    /// </para>
    /// <para>
    /// <c>GasFlowImport.Resolve</c> is now called from <c>DeclaredFlight.GasFor</c> alone,
    /// outside the reader itself.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheGasIsResolvedInOnePlace()
    {
        var found = Sources()
            .Where(source => !source.File.StartsWith("src/Einzel.Io/", StringComparison.Ordinal))
            .SelectMany(source => GasResolution().Matches(source.Code)
                .Select(match => (source.File, Line: source.Code[..match.Index].Count(c => c == '\n') + 1)))
            .ToList();

        foreach (var (file, line) in found)
        {
            output.WriteLine($"{file}:{line}");
        }

        Assert.Equal(["src/Einzel.Commands/DeclaredFlight.cs"], found.Select(f => f.File));
    }
}
