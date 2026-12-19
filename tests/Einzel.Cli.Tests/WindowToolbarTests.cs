using System.Xml.Linq;

namespace Einzel.Cli.Tests;

/// <summary>
/// The window's toolbar wraps, so no button is past the edge of a narrow window.
/// </summary>
/// <remarks>
/// <para>
/// The toolbar was one row that did not wrap, and a button past the window's right edge was
/// simply not there. Two buttons added for enlarging the picture made the row about 1100
/// pixels long, so at half of an ordinary screen Watch run and Stop were cut off - and Stop is
/// the one way to end a watched run from the window.
/// </para>
/// <para>
/// <b>What this holds, and what it does not.</b> It reads the markup and requires that the
/// panel holding Stop is one that wraps. It does not lay a window out: that the row wraps at
/// 960 pixels, with Watch run and Stop on a second row, was looked at in a live window.
/// </para>
/// </remarks>
public sealed class WindowToolbarTests
{
    /// <summary>Stop, and every button beside it, is in a panel that wraps.</summary>
    [Fact]
    public void TheToolbarWraps()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        var markup = XDocument.Load(Path.Combine(
            RepositoryRoot(), "src", "Einzel.Shell", "MainWindow.axaml"));

        var stop = markup.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "StopRun");
        var bar = stop.Parent!;

        Assert.Equal("WrapPanel", bar.Name.LocalName);

        // The buttons a person reaches for while a run is going are in the same panel, so
        // none of them is in a row of its own that could be cut off instead.
        foreach (var name in new[] { "WatchRun", "ViewFit", "ZoomBox", "PictureOnly", "OpenModel" })
        {
            var button = markup.Descendants().Single(element => (string?)element.Attribute(x + "Name") == name);

            Assert.Same(bar, button.Parent);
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
