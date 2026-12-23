using Einzel.Testing;

namespace Einzel.Render.Tests;

/// <summary>A film written as a GIF and read back by a reader that shares nothing with the writer.</summary>
public sealed class GifWriterTests
{
    /// <summary>Every frame comes back as it went in: noise, which fills the table of codes many times over, and a flat page.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(97, 61)]
    [InlineData(300, 200)]
    public void WhatIsWrittenIsRead(int width, int height)
    {
        var random = new Random(5);
        var palette = GifWriter.Palette.Of([Page(width * height, _ => ((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)))]);
        var pages = new[]
        {
            Places(width * height, _ => (byte)random.Next(255)),
            Places(width * height, _ => 7),
            Places(width * height, p => (byte)(p == (width * height) - 1 ? 9 : 7)),
            Places(width * height, p => (byte)(p == (width * height) - 1 ? 9 : 7)),
            Places(width * height, p => (byte)(p % 3)),
        };

        var gif = GifReader.Read(GifWriter.Write([.. pages.Select((p, k) => (p, 5 + k))], palette, width, height, "a page, 0.5 \u00b5s"));

        Assert.Equal((width, height, pages.Length), (gif.Width, gif.Height, gif.Frames.Count));
        Assert.True(gif.Loops);
        Assert.Equal("a page, 0.5 \u00b5s", gif.Comment);

        for (var k = 0; k < pages.Length; k++)
        {
            Assert.Equal(5 + k, gif.Frames[k].Hundredths);
            Assert.Equal(pages[k].SelectMany(p => palette.Colors.AsSpan(3 * p, 3).ToArray()), gif.Frames[k].Rgb);
        }
    }

    /// <summary>A picture with no more colors than a GIF holds keeps every one of them.</summary>
    [Fact]
    public void FewColorsAreKept()
    {
        // Far enough apart to be told apart by the count, and one of them once in ten thousand.
        (byte, byte, byte)[] colors = [(255, 255, 255), (0, 0, 0), (204, 28, 28), (26, 133, 56), (143, 13, 163), (68, 1, 84)];
        var page = Page(10_000, p => p == 5000 ? colors[5] : colors[p < 9000 ? 0 : 1 + (p % 4)]);
        var palette = GifWriter.Palette.Of([page]);

        Assert.Equal(page, palette.Index(page).SelectMany(p => palette.Colors.AsSpan(3 * p, 3).ToArray()));
    }

    /// <summary>A shaded picture is within a few levels of itself.</summary>
    [Fact]
    public void AShadedPageIsCloseToItself()
    {
        var page = Page(65_536, p => ((byte)(p / 256), (byte)(255 - (p / 256)), (byte)(p % 256)));
        var palette = GifWriter.Palette.Of([page]);
        var back = palette.Index(page).SelectMany(p => palette.Colors.AsSpan(3 * p, 3).ToArray()).ToArray();

        Assert.InRange(page.Zip(back, (a, b) => Math.Abs(a - b)).Average(), 0.0, 8.0);
    }

    /// <summary>A film of nothing, or with a frame of another size, is refused.</summary>
    [Fact]
    public void FramesThatAreNotThePicturesAreRefused()
    {
        var palette = GifWriter.Palette.Of([new byte[12]]);

        Assert.Throws<ArgumentException>(() => GifWriter.Write([], palette, 2, 2, string.Empty));
        Assert.Throws<ArgumentException>(() => GifWriter.Write([(new byte[3], 5)], palette, 2, 2, string.Empty));
    }

    private static byte[] Page(int pixels, Func<int, (byte R, byte G, byte B)> at) =>
        [.. Enumerable.Range(0, pixels).Select(at).SelectMany(c => new[] { c.R, c.G, c.B })];

    private static byte[] Places(int pixels, Func<int, byte> at) => [.. Enumerable.Range(0, pixels).Select(at)];
}
