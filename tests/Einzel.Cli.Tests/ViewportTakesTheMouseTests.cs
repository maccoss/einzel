using System.Text.RegularExpressions;

namespace Einzel.Cli.Tests;

/// <summary>
/// The panel the viewport's mouse handlers are attached to is one the pointer can be over.
/// </summary>
/// <remarks>
/// <para>
/// <b>For a month the mouse did nothing over the picture, and no test could say so.</b>
/// Turning, moving and zooming are handled on the panel that holds the picture. A panel
/// with no background is not hit by the pointer, the picture inside it is drawn by the
/// compositor and is not hit either, and the scale drawn over it takes no input - so a press
/// over the picture went to the panel's parent and the handlers were never called. The
/// panel had a background in the markup when the gestures were written and checked in a
/// live window; a later layout change moved that background to the parent, and the comment
/// beside the handlers went on saying the panel had one.
/// </para>
/// <para>
/// <b>What this holds, and what it does not.</b> It reads the window's source and requires
/// that whatever is given a pointer-press handler is given a background in the same file,
/// before the handler, so the two cannot be separated by an edit to the markup. It does not
/// run a window: that a background makes the panel take the mouse was measured in a live
/// one, by posting mouse messages over the picture, which turned it with this line and did
/// nothing without.
/// </para>
/// </remarks>
public sealed class ViewportTakesTheMouseTests
{
    /// <summary>Everything given a press handler in the window is given a background first.</summary>
    [Fact]
    public void WhatTakesAPressHasABackground()
    {
        var source = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "src", "Einzel.Shell", "MainWindow.axaml.cs"));

        var pressed = Regex.Matches(source, @"(\w+)\.PointerPressed \+=").ToList();

        Assert.NotEmpty(pressed);

        foreach (var handler in pressed)
        {
            var name = handler.Groups[1].Value;
            var background = source.IndexOf(name + ".Background = ", StringComparison.Ordinal);

            Assert.True(
                background >= 0 && background < handler.Index,
                $"{name} is given a pointer-press handler and no background before it: a panel with no "
                + "background is not hit by the pointer, so the handler would never be called over the picture");
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Einzel.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("the repository root was not found");
    }
}
