using System.Text.Json;

namespace Einzel.Mcp.Tests;

/// <summary>The program closes up the room its large arrays leave, so its process stays near what a run holds.</summary>
public sealed class RuntimeSettingsTests
{
    /// <summary>The setting is in the file the runtime reads beside the program, not only in the project.</summary>
    [Fact]
    public void ThePublishedProgramConservesMemory()
    {
        using var read = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "einzel-mcp.runtimeconfig.json")));

        Assert.Equal(
            5,
            read.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties")
                .GetProperty("System.GC.ConserveMemory").GetInt32());
    }
}
