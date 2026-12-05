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
/// The control is the same survey of one template with one node moved after its solve: a
/// sweep that read the wrong list, or solved nothing, would pass the first test and fail
/// that one.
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

    [Fact]
    public void NoShippedSolveLeavesItsAppliedRange()
    {
        var solves = 0;
        var elements = 0;
        var findings = new List<string>();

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

        output.WriteLine($"{elements} solved elements, {solves} solves");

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

            // Every channel's report carries the whole element's findings, so the first is all of them.
            if (reports.Count > 0)
            {
                findings.AddRange(reports[0].Warnings
                    .Where(w => w.Code == MaximumPrinciple.Code)
                    .Select(w => $"{label}, field {index}: {w.Message}"));
            }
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
