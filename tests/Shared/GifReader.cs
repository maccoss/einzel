namespace Einzel.Testing;

/// <summary>Reads a GIF back as whole frames, by the format and sharing nothing with what wrote it.</summary>
internal static class GifReader
{
    /// <summary>A GIF as somebody watching it sees it.</summary>
    /// <param name="Width">Pixels across.</param>
    /// <param name="Height">Pixels down.</param>
    /// <param name="Frames">Each frame with what was left on the screen under it, three bytes a pixel, and its time in hundredths of a second.</param>
    /// <param name="Loops">Whether it plays over and over.</param>
    /// <param name="Comment">The words in it.</param>
    internal sealed record Gif(int Width, int Height, IReadOnlyList<(byte[] Rgb, int Hundredths)> Frames, bool Loops, string Comment);

    internal static Gif Read(byte[] file)
    {
        Assert.Equal("GIF89a", System.Text.Encoding.ASCII.GetString(file, 0, 6));

        int Word(int at) => file[at] | (file[at + 1] << 8);

        var (width, height) = (Word(6), Word(8));

        // A palette for the whole of it, of 256 colors.
        Assert.Equal(0x87, file[10] & 0x87);

        var palette = file[13..(13 + 768)];
        var at = 13 + 768;
        var screen = new byte[3 * width * height];
        var frames = new List<(byte[], int)>();
        var (loops, comment, hundredths, transparent) = (false, string.Empty, 0, -1);

        byte[] Blocks()
        {
            var bytes = new List<byte>();

            while (file[at] != 0)
            {
                bytes.AddRange(file[(at + 1)..(at + 1 + file[at])]);
                at += 1 + file[at];
            }

            at++;

            return [.. bytes];
        }

        while (file[at] != 0x3B)
        {
            if (file[at] == 0x21)
            {
                var kind = file[at + 1];
                at += 2;
                var start = at;
                var data = Blocks();

                if (kind == 0xF9)
                {
                    Assert.Equal(1, (data[0] >> 2) & 7);
                    hundredths = data[1] | (data[2] << 8);
                    transparent = (data[0] & 1) != 0 ? data[3] : -1;
                }
                else if (kind == 0xFE)
                {
                    comment = System.Text.Encoding.UTF8.GetString(data);
                }
                else
                {
                    Assert.Equal(11, file[start]);
                    loops = data.Length == 14 && data[12] == 0 && data[13] == 0;
                }

                continue;
            }

            Assert.Equal(0x2C, file[at]);
            var (x0, y0, w, h) = (Word(at + 1), Word(at + 3), Word(at + 5), Word(at + 7));
            Assert.Equal(0, file[at + 9]);
            var least = file[at + 10];
            at += 11;
            var places = Unpacked(Blocks(), least, w * h);

            for (var p = 0; p < places.Length; p++)
            {
                if (places[p] == transparent)
                {
                    continue;
                }

                var to = 3 * (((y0 + (p / w)) * width) + x0 + (p % w));
                Array.Copy(palette, 3 * places[p], screen, to, 3);
            }

            frames.Add(([.. screen], hundredths));
        }

        Assert.Equal(file.Length - 1, at);

        return new Gif(width, height, frames, loops, comment);
    }

    /// <summary>The other half of LZW: each code is a run already seen, or that run and its own first place again.</summary>
    private static byte[] Unpacked(byte[] packed, int least, int expected)
    {
        var (clear, end) = (1 << least, (1 << least) + 1);
        var runs = new List<byte[]>();
        var places = new List<byte>(expected);
        var (size, bit) = (least + 1, 0);
        byte[]? before = null;

        void Begin()
        {
            runs.Clear();

            for (var k = 0; k < clear + 2; k++)
            {
                runs.Add(k < clear ? [(byte)k] : []);
            }

            (size, before) = (least + 1, null);
        }

        Begin();

        while (true)
        {
            var code = 0;

            for (var k = 0; k < size; k++, bit++)
            {
                code |= ((packed[bit / 8] >> (bit % 8)) & 1) << k;
            }

            if (code == clear)
            {
                Begin();
                continue;
            }

            if (code == end)
            {
                break;
            }

            Assert.InRange(code, 0, runs.Count);
            byte[] run = code < runs.Count ? runs[code] : [.. before!, before![0]];
            places.AddRange(run);

            if (before is not null && runs.Count < 4096)
            {
                runs.Add([.. before, run[0]]);
            }

            if (runs.Count == 1 << size && size < 12)
            {
                size++;
            }

            before = run;
        }

        Assert.Equal(expected, places.Count);

        return [.. places];
    }
}
