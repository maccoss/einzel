using Einzel.Commands;
using Einzel.Shell.Presentation;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Shell.Tests;

/// <summary>The picture that follows an electrode while it is dragged.</summary>
public sealed class MovePreviewTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("einzel-follow").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private (string Path, ShellSession Session, ElectrodeEditor Editor) Opened(string template, string electrode)
    {
        var path = Path.Combine(_root, template + ".json");
        ProjectCommands.New(path, "template", template);
        var session = new ShellSession(path, new JournalAuthor("tester", AuthorKind.Human));
        var editor = new ElectrodeEditor(session);
        editor.Select(new ElectrodeHolding(electrode, 0, false, []));

        return (path, session, editor);
    }

    /// <summary>
    /// What is drawn during the drag is what is drawn after the drop, to the bit; and until the drop
    /// nothing is written and nothing journaled.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("high-x")]
    [InlineData("low-y")]
    [InlineData("corner")]
    public async Task ThePictureDuringTheDragIsThePictureAfterTheDrop(string? face)
    {
        var (path, session, editor) = Opened("einzel-lens", "center");
        var before = File.ReadAllBytes(path);
        var unmoved = await session.ViewportAsync();
        var actions = session.Actions.Count;
        var step = new ElectrodeStep('x', 1.5, face is null ? [1.5, 0.0, 0.0] : [0.0, 0.0, 0.0])
        {
            Face = face == "corner" ? null : face,
            Corner = face == "corner" ? new CornerChange(2, [1.5, -1.0]) : null,
        };

        var during = MovePreview.Draw(path, editor.Target!, step);

        output.WriteLine($"drawn in {during.Took.TotalMilliseconds:F0} ms");
        Assert.Null(during.Refused);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(actions, session.Actions.Count);
        Assert.Empty(session.Journal.Entries);

        Assert.True(editor.Make(step), editor.Status);
        var after = ViewportCommand.Execute(path);

        Assert.Equal(Points(after), Points(during.Scene!));
        Assert.Equal(Metal(after), Metal(during.Scene!));
        Assert.Equal(after.Warnings, during.Scene!.Warnings);

        // And it is another picture than the one the drag began on.
        Assert.NotEqual(Points(unmoved), Points(during.Scene));
        Assert.NotEqual(Metal(unmoved), Metal(during.Scene));
    }

    /// <summary>So it is for a turn, which is journaled as the command that makes it.</summary>
    [Fact]
    public void ATurnIsDrawnAsItWillBe()
    {
        var (path, session, editor) = Opened("empty-3d-box", "plate");
        var before = File.ReadAllBytes(path);
        var step = new ElectrodeStep('z', 25.0, [0.0, 0.0, 0.0]) { Turned = true };

        Assert.Equal("+25 degrees about z", editor.Said(step));
        Assert.Contains("square handles", editor.DragHint, StringComparison.Ordinal);
        Assert.Contains("round handle off its corner to turn it", editor.DragHint, StringComparison.Ordinal);

        var during = MovePreview.Draw(path, editor.Target!, step);
        Assert.Null(during.Refused);
        Assert.Equal(before, File.ReadAllBytes(path));

        Assert.True(editor.Make(step), editor.Status);
        var after = ViewportCommand.Execute(path);
        Assert.Equal(Metal(after), Metal(during.Scene!));
        Assert.Equal(Points(after), Points(during.Scene!));
        Assert.EndsWith("--name plate --element 0 --about z --degrees 25", session.Actions[^1].Command, StringComparison.Ordinal);

        // As the window does when it has drawn the model again.
        editor.Select(new ElectrodeHolding("plate", 0, false, []));

        Assert.DoesNotContain("square handles", editor.DragHint, StringComparison.Ordinal);
        Assert.Contains("round handle", editor.DragHint, StringComparison.Ordinal);
        Assert.DoesNotContain("round handle", Opened("einzel-lens", "center").Editor.DragHint, StringComparison.Ordinal);
    }

    /// <summary>Where the electrode cannot stand there is no picture, and the reason is the drop's own.</summary>
    [Fact]
    public void WhereItCannotStandThereIsNoPicture()
    {
        var (path, _, editor) = Opened("einzel-lens", "center");
        double[] by = [40.0, 0.0, 0.0];

        var during = MovePreview.Draw(path, editor.Target!, new ElectrodeStep('x', by[0], by));

        Assert.Null(during.Scene);
        Assert.False(editor.MoveBy(by));
        Assert.Contains(during.Refused!, editor.Status, StringComparison.Ordinal);
    }

    /// <summary>A document that cannot be read just now is a reason, not a fault out of a mouse move.</summary>
    [Fact]
    public void ADocumentThatCannotBeReadIsAReason()
    {
        var (path, _, editor) = Opened("einzel-lens", "center");
        File.WriteAllText(path, "{ \"half");

        var during = MovePreview.Draw(path, editor.Target!, new ElectrodeStep('x', 1.0, [1.0, 0.0, 0.0]));

        Assert.Null(during.Scene);
        Assert.False(string.IsNullOrWhiteSpace(during.Refused));
    }

    /// <summary>
    /// Only a model whose pictures are quick is drawn during a drag, judged by a picture that was solved:
    /// one added up from fields already held is quick whatever the model is.
    /// </summary>
    [Fact]
    public void OnlyAQuickModelFollowsTheDrag()
    {
        var (quick, slow) = (MovePreview.Longest / 10, MovePreview.Longest * 10);
        var following = new MovePreview();

        Assert.False(following.Follows);

        following.Drew(MovePreview.Longest, solved: false);
        Assert.True(following.Follows);

        following.Drew(slow, solved: false);
        Assert.False(following.Follows);

        // A voltage was changed: the held field is added up in no time.
        following.Drew(quick, solved: false);
        Assert.False(following.Follows);

        // This one was solved.
        following.Drew(quick, solved: true);
        Assert.True(following.Follows);

        following.Forget();
        Assert.False(following.Follows);
    }

    /// <summary>
    /// An electrode moved and put back is a geometry the session still holds, so that redraw is no measure of
    /// a solve though an electrode had moved, and the window's test of one says so.
    /// </summary>
    [Fact]
    public async Task ARedrawOfAnElectrodePutBackIsNotASolve()
    {
        var (_, session, editor) = Opened("einzel-lens", "center");

        async Task<bool> Solved()
        {
            var reused = session.Solves.Reused;
            await session.ViewportAsync();

            return session.Solves.Reused == reused;
        }

        Assert.True(await Solved());
        Assert.True(editor.MoveBy([1.0, 0.0, 0.0]), editor.Status);
        Assert.True(await Solved());
        Assert.True(editor.MoveBy([-1.0, 0.0, 0.0]), editor.Status);
        Assert.False(await Solved());
    }

    private static double[] Points(ViewportOutcome scene) =>
        [.. scene.Trajectories.SelectMany(t => t.PointsMm).SelectMany(p => p)];

    private static double[] Metal(ViewportOutcome scene) =>
        [.. scene.Conductors.SelectMany(c => c.VerticesMm)];
}
