using System.Text.Json;
using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Io;

namespace Einzel.Library.Tests;

/// <summary>A list of figures of one model solves its field once, and every number is the one it was.</summary>
public sealed class SharedFieldTests
{
    private static CompiledModel Lens()
    {
        var examples = Path.Combine(AppContext.BaseDirectory, "Examples");

        return ModelValidator.Validate(
            ModelJson.Parse(ExampleModels.Read("einzel-lens")), null, examples).Model!;
    }

    private static string Figures(CompiledModel model)
    {
        var said = new List<string>();

        foreach (var figure in FiguresOfMerit.All)
        {
            try
            {
                var measured = FiguresOfMerit.Measure(figure.Name, model);
                said.Add($"{figure.Name} {(measured is null ? "none" : JsonSerializer.Serialize(MeasuredJson.From(measured, figure.Unit)))}");
            }
            catch (Core.Errors.EinzelException refused)
            {
                said.Add($"{figure.Name} {refused.Error.Constraint}");
            }
        }

        return string.Join('\n', said);
    }

    /// <summary>
    /// Shared, the figures build one field of the mesh declared, and one more on a mesh twice as
    /// coarse for how far the focus moves; apart, several; and they say the same to the last digit.
    /// </summary>
    [Fact]
    public void EveryFigureOfAModelIsMeasuredInOneField()
    {
        var model = Lens();
        string apart;
        string together;
        int alone;
        int shared;

        using (FieldAssembly.CountBuildsForTest(out var builds))
        {
            apart = Figures(model);
            alone = builds.Builds;
        }

        using (FieldAssembly.CountBuildsForTest(out var builds))
        using (FieldAssembly.ShareWithin())
        {
            together = Figures(model);
            shared = builds.Builds;
        }

        Assert.True(alone > 2, $"{alone} fields were built apart, so there is nothing to share");
        Assert.Equal(2, shared);
        Assert.Equal(apart, together);
    }

    /// <summary>Another model is another field, a changed cloud is not, and nothing is kept once the sharing ends.</summary>
    [Fact]
    public void OnlyTheSameModelIsHandedTheSameField()
    {
        var model = Lens();
        var (first, again, moved, after) = (default(IElectrostaticField), default(IElectrostaticField), default(IElectrostaticField), default(IElectrostaticField));

        using (FieldAssembly.ShareWithin())
        {
            first = FieldAssembly.BuildReported(model).Field;
            again = FieldAssembly.BuildReported(model with { SpaceChargeMode = "direct" }).Field;
            Assert.Same(first, FieldAssembly.BuildReported(model with { Cloud = model.Cloud with { Seed = 7 }, RelativeTolerance = 1e-7 }).Field);
            moved = FieldAssembly.BuildReported(model with { Fields = [.. model.Fields] }).Field;
        }

        after = FieldAssembly.BuildReported(model).Field;

        Assert.Same(first, again);
        Assert.NotSame(first, moved);
        Assert.NotSame(first, after);
    }
}
