using System.Text.Json;

namespace Einzel.Cli.Tests;

/// <summary>The program closes up the room its large arrays leave, so its process stays near what a run holds.</summary>
public sealed class RuntimeSettingsTests
{
    /// <summary>The setting is in the file the runtime reads beside the program, not only in the project.</summary>
    [Fact]
    public void ThePublishedProgramConservesMemory()
    {
        using var read = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "einzel.runtimeconfig.json")));

        Assert.Equal(
            5,
            read.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties")
                .GetProperty("System.GC.ConserveMemory").GetInt32());
    }

    /// <summary>
    /// An estimate says what the process may grow to beside what has to fit, and by the setting of
    /// the process it is asked in: the window does not close the room up, and grows further.
    /// </summary>
    [Fact]
    public void AnEstimateSaysWhatTheProcessMayGrowTo()
    {
        static double Of(double live, params (string Name, object Value)[] set) =>
            Einzel.Commands.EstimateOutcome.ProcessMemory(live, set.ToDictionary(s => s.Name, s => s.Value));

        Assert.Equal(275.0, Of(100.0, ("GCConserveMem", 5L)));
        Assert.Equal(425.0, Of(100.0, ("GCConserveMem", 0L)));
        Assert.Equal(425.0, Of(100.0));

        var root = Path.Combine(Path.GetTempPath(), "einzel-process-memory", Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(root);

            var model = Path.Combine(root, "lens.json");
            Assert.Equal(0, Program.Main(["new", model, "--from-template", "einzel-lens"]));

            // The program itself, whose collector is told to conserve and this test's is not.
            using var asked = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet")
            {
                ArgumentList = { Path.Combine(AppContext.BaseDirectory, "einzel.dll"), "estimate", model, "--json", "--no-calibrate" },
                RedirectStandardOutput = true,
            })!;
            using var said = JsonDocument.Parse(asked.StandardOutput.ReadToEnd());
            asked.WaitForExit();

            var live = said.RootElement.GetProperty("memoryMiB").GetDouble();

            Assert.True(live > 1.0);
            Assert.Equal(75.0 + (2.0 * live), said.RootElement.GetProperty("processMemoryMiB").GetDouble(), 1e-9);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
