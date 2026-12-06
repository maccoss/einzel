using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Einzel.Io;
using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// Every solved element of every shipped template and example keeps its nodes within the
/// range of what was applied to it, channel by channel.
/// </summary>
/// <remarks>
/// <para>
/// The run-time check is a validity violation, so one firing on a shipped model would be a
/// shipped model telling its reader not to use it. This solves every one of them the way
/// <c>einzel solve</c> does and asks that none says so.
/// </para>
/// <para>
/// It surveys at an allowance a hundred times tighter than the one that ships, 1e-11 of the
/// applied scale against 1e-9, so the margin the shipped tolerance claims is held rather than
/// asserted, and a solver change that moved a shipped solve to within a hair of the tolerance
/// fails here before it fails a run.
/// </para>
/// <para>
/// The controls are the same survey of one template with one node moved after its solve: a
/// sweep that read the wrong list, or solved nothing, would pass the first test and fail
/// them. One is a static single-channel lens; the other moves a node in the second channel
/// of a driven funnel, so a sweep that read only the first channel's report would miss it.
/// </para>
/// </remarks>
public sealed class MaximumPrincipleCorpusTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _assets = Path.Combine(
        Path.GetTempPath(), "einzel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_assets))
        {
            Directory.Delete(_assets, recursive: true);
        }
    }

    /// <summary>The allowance the survey holds every shipped solve to: a hundredth of the shipped one.</summary>
    private const double SurveyTolerance = 1e-11;

    [Fact]
    public void NoShippedSolveLeavesItsAppliedRange()
    {
        var solves = 0;
        var elements = 0;
        var findings = new List<string>();

        Assert.True(SurveyTolerance < MaximumPrinciple.ToleranceFraction / 10.0);
        MaximumPrinciple.ToleranceForTest.Value = SurveyTolerance;

        try
        {
            foreach (var name in DeviceTemplates.Names())
            {
                Inspect($"template {name}", DeviceTemplates.Read(name), null, findings, ref elements, ref solves);
            }

            foreach (var name in ExampleModels.Names)
            {
                var directory = Path.Combine(_assets, name);
                Directory.CreateDirectory(directory);
                ExampleModels.WriteAssets(name, directory);
                Inspect($"example {name}", ExampleModels.Read(name), directory, findings, ref elements, ref solves);
            }
        }
        finally
        {
            MaximumPrinciple.ToleranceForTest.Value = null;
        }

        output.WriteLine($"{elements} solved elements, {solves} solves, all inside {SurveyTolerance:G2} of their applied scale");

        // A survey that inspected nothing would find nothing.
        Assert.True(elements > 30, $"only {elements} solved elements were inspected");
        Assert.True(solves >= elements, $"{solves} solves over {elements} elements");
        Assert.Empty(findings);
    }

    [Fact]
    public void TheSurveySeesASolveThatDoes()
    {
        var solves = 0;
        var elements = 0;
        var findings = new List<string>();

        MaximumPrinciple.DisturbForTest.Value = values => values[values.Length / 2] = 1e9;

        try
        {
            Inspect("template einzel-lens", DeviceTemplates.Read("einzel-lens"), null, findings, ref elements, ref solves);
        }
        finally
        {
            MaximumPrinciple.DisturbForTest.Value = null;
        }

        Assert.Equal(1, elements);
        var found = Assert.Single(findings);
        output.WriteLine(found);
        Assert.Contains("1 of ", found, StringComparison.Ordinal);
        Assert.Contains("1E+09 V", found, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSurveySeesAChannelThatIsNotTheFirst()
    {
        var solves = 0;
        var elements = 0;
        var findings = new List<string>();
        var seen = 0;

        // Only the second solve: the funnel's second basis channel.
        MaximumPrinciple.DisturbForTest.Value = values =>
        {
            if (seen++ == 1)
            {
                values[values.Length / 2] = 1e9;
            }
        };

        try
        {
            Inspect("template ion-funnel", DeviceTemplates.Read("ion-funnel"), null, findings, ref elements, ref solves);
        }
        finally
        {
            MaximumPrinciple.DisturbForTest.Value = null;
        }

        Assert.Equal(1, elements);
        Assert.Equal(2, solves);
        Assert.Equal(2, seen);

        var found = Assert.Single(findings);
        output.WriteLine(found);
        Assert.Contains("basis channel 1,", found, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1e-1)]
    [InlineData(1e-2)]
    [InlineData(1e-3)]
    public void ALooseSolveTheDocumentAskedForIsNotAFinding(double tolerance)
    {
        // A document may ask its own element for a loose solve, and the lens stopped after one
        // cycle at a relative residual of 3.6e-3 holds three nodes 9.99 V above its 500 V: the
        // iterate is short of the discrete solution by the order of its residual, which is what
        // the solve was asked for, not a solve gone somewhere else. Held to a part per billion
        // alone, every one of these exited 4.
        var solves = 0;
        var elements = 0;
        var findings = new List<string>();

        Inspect("loose einzel-lens", Loosened("einzel-lens", tolerance), null, findings, ref elements, ref solves);

        Assert.Equal(1, elements);
        Assert.Empty(findings);
    }

    [Fact]
    public void ALooseSolveIsStillHeldToItsResidual()
    {
        // The control: widening the allowance by the residual must not widen it to anything.
        // The same loose lens with a node moved to a kilovolt - twice what is applied, the
        // factor-of-several failure this check exists for - is still a finding.
        var solves = 0;
        var elements = 0;
        var findings = new List<string>();

        MaximumPrinciple.DisturbForTest.Value = values => values[values.Length / 2] = 1000.0;

        try
        {
            Inspect("loose einzel-lens", Loosened("einzel-lens", 1e-1), null, findings, ref elements, ref solves);
        }
        finally
        {
            MaximumPrinciple.DisturbForTest.Value = null;
        }

        Assert.Single(findings);
    }

    /// <summary>A template with every solved element's tolerance set to the one given.</summary>
    private static string Loosened(string template, double tolerance)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(DeviceTemplates.Read(template))!;
        var loosened = 0;

        foreach (var field in node["fields"]!.AsArray())
        {
            foreach (var key in new[] { "solve", "solve3d" })
            {
                if (field![key] is System.Text.Json.Nodes.JsonObject solve)
                {
                    solve["tolerance"] = tolerance;
                    loosened++;
                }
            }
        }

        Assert.True(loosened > 0, $"{template} has no solved element to loosen");
        return node.ToJsonString();
    }

    private void Inspect(
        string label, string json, string? directory, List<string> findings, ref int elements, ref int solves)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(json), null, directory);

        Assert.True(
            validation.IsValid,
            $"{label}: {(validation.IsValid ? string.Empty : validation.Errors[0].Constraint)}");

        for (var index = 0; index < validation.Model!.Fields.Count; index++)
        {
            var element = validation.Model.Fields[index];
            IReadOnlyList<SolveReport> reports;

            if (element.Solve is { } plane)
            {
                reports = [.. GeometryBuilder.SolveChannels(plane).Select(c => c.Report)];
            }
            else if (element.Solve3D is { } volume)
            {
                reports = [.. GeometryBuilder3D.SolveChannels(Volume(volume)).Select(c => c.Report)];
            }
            else
            {
                continue;
            }

            elements++;
            solves += reports.Count;

            output.WriteLine($"{label}, field {index}: {reports.Count} solve(s)");

            // Every channel's report is meant to carry the whole element's findings, but the
            // survey does not lean on that: it reads them all, and counts each finding once.
            findings.AddRange(reports
                .SelectMany(r => r.Warnings)
                .Where(w => w.Code == MaximumPrinciple.Code)
                .Select(w => w.Message)
                .Distinct(StringComparer.Ordinal)
                .Select(m => $"{label}, field {index}: {m}"));
        }
    }

    private static Geometry3D Volume(CompiledSolvedField3D solve) => new(
        solve.MinX, solve.MinY, solve.MinZ,
        solve.MaxX, solve.MaxY, solve.MaxZ,
        solve.CellSize, solve.Electrodes, solve.Tolerance)
    {
        Drives = solve.Drives,
        Stages = solve.Stages,
        Faces = Geometry3D.FacesOf(solve.Faces),
        ReflectAboutX = solve.ReflectAboutX,
    };
}
