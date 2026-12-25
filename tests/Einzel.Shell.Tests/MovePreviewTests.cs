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
    [Fact]
    public void ThePictureDuringTheDragIsThePictureAfterTheDrop()
    {
        var (path, session, editor) = Opened("einzel-lens", "center");
        var before = File.ReadAllBytes(path);
        var unmoved = session.Viewport();
        var actions = session.Actions.Count;
        double[] by = [1.5, 0.0, 0.0];

        var during = MovePreview.Draw(path, editor.Target!, by);

        output.WriteLine($"drawn in {during.Took.TotalMilliseconds:F0} ms");
        Assert.Null(during.Refused);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(actions, session.Actions.Count);
        Assert.Empty(session.Journal.Entries);

        Assert.True(editor.MoveBy(by), editor.Status);
        var after = ViewportCommand.Execute(path);

        Assert.Equal(Points(after), Points(during.Scene!));
        Assert.Equal(Metal(after), Metal(during.Scene!));
        Assert.Equal(after.Warnings, during.Scene!.Warnings);

        // And it is another picture than the one the drag began on.
        Assert.NotEqual(Points(unmoved), Points(during.Scene));
        Assert.NotEqual(Metal(unmoved), Metal(during.Scene));
    }

    /// <summary>Where the electrode cannot stand there is no picture, and the reason is the drop's own.</summary>
    [Fact]
    public void WhereItCannotStandThereIsNoPicture()
    {
        var (path, _, editor) = Opened("einzel-lens", "center");
        double[] by = [40.0, 0.0, 0.0];

        var during = MovePreview.Draw(path, editor.Target!, by);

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

        var during = MovePreview.Draw(path, editor.Target!, [1.0, 0.0, 0.0]);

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

        following.Drew(MovePreview.Longest, moved: false);
        Assert.True(following.Follows);

        following.Drew(slow, moved: false);
        Assert.False(following.Follows);

        // A voltage was changed: the held field is added up in no time.
        following.Drew(quick, moved: false);
        Assert.False(following.Follows);

        // An electrode was moved, so this one was solved.
        following.Drew(quick, moved: true);
        Assert.True(following.Follows);

        following.Forget();
        Assert.False(following.Follows);
    }

    private static double[] Points(ViewportOutcome scene) =>
        [.. scene.Trajectories.SelectMany(t => t.PointsMm).SelectMany(p => p)];

    private static double[] Metal(ViewportOutcome scene) =>
        [.. scene.Conductors.SelectMany(c => c.VerticesMm)];
}
