using System.Text;

namespace Einzel.Render;

/// <summary>Writes a moving picture as a GIF, which slides and web pages play without being asked to.</summary>
/// <remarks>
/// <para>
/// <b>Written here, as the PNG and the PDF are</b> (LIC-1): the format is two pages long and what it
/// needs is a palette and a packing, neither worth a dependency.
/// </para>
/// <para>
/// <b>One palette for the whole of it.</b> A GIF has 256 colors a palette, and one of its own for every frame
/// would have the metal, which does not move, shimmer from frame to frame. The colors are chosen from
/// frames through the length of it, and only what changed since the frame before is written.
/// </para>
/// </remarks>
public static class GifWriter
{
    // The last of the 256 is what an unchanged pixel is written as.
    private const int Transparent = 255;

    /// <summary>The colors of a set of pictures, as few as a GIF can hold.</summary>
    public sealed class Palette
    {
        private readonly byte[] _nearest = new byte[1 << 15];

        /// <summary>The colors, three bytes each, 256 of them; the last is not used.</summary>
        public byte[] Colors { get; } = new byte[768];

        private Palette()
        {
        }

        /// <summary>Chooses the colors that stand for the ones in some pictures best.</summary>
        /// <param name="pictures">Pictures of three bytes a pixel.</param>
        /// <returns>The palette.</returns>
        /// <remarks>
        /// By cutting the box round the colors in two at its middle, the box with most in it first, until
        /// there are 255. A color is weighed by the square root of how often it occurs, so a white
        /// page does not take the palette from the few pixels of an ion.
        /// </remarks>
        public static Palette Of(IEnumerable<byte[]> pictures)
        {
            ArgumentNullException.ThrowIfNull(pictures);

            // Five bits a channel to be counted by; the colors themselves are averaged in full.
            var count = new long[1 << 15];
            var sum = new double[3 << 15];

            foreach (var rgb in pictures)
            {
                for (var i = 0; i + 2 < rgb.Length; i += 3)
                {
                    var cell = Cell(rgb[i], rgb[i + 1], rgb[i + 2]);
                    count[cell]++;
                    sum[3 * cell] += rgb[i];
                    sum[(3 * cell) + 1] += rgb[i + 1];
                    sum[(3 * cell) + 2] += rgb[i + 2];
                }
            }

            var used = Enumerable.Range(0, count.Length).Where(c => count[c] > 0)
                .Select(c => (R: sum[3 * c] / count[c], G: sum[(3 * c) + 1] / count[c], B: sum[(3 * c) + 2] / count[c], Weight: Math.Sqrt(count[c])))
                .ToList();

            var boxes = new List<List<(double R, double G, double B, double Weight)>>();

            if (used.Count > 0)
            {
                boxes.Add(used);
            }

            while (boxes.Count is > 0 and < Transparent)
            {
                var widest = boxes.Where(b => b.Count > 1).MaxBy(Spread);

                if (widest is null)
                {
                    break;
                }

                boxes.Remove(widest);
                boxes.AddRange(Halved(widest));
            }

            var palette = new Palette();

            for (var k = 0; k < boxes.Count; k++)
            {
                var weight = boxes[k].Sum(c => c.Weight);
                palette.Colors[3 * k] = (byte)Math.Round(boxes[k].Sum(c => c.R * c.Weight) / weight);
                palette.Colors[(3 * k) + 1] = (byte)Math.Round(boxes[k].Sum(c => c.G * c.Weight) / weight);
                palette.Colors[(3 * k) + 2] = (byte)Math.Round(boxes[k].Sum(c => c.B * c.Weight) / weight);
            }

            for (var cell = 0; cell < palette._nearest.Length; cell++)
            {
                var (r, g, b) = ((((cell >> 10) & 31) << 3) + 4, (((cell >> 5) & 31) << 3) + 4, ((cell & 31) << 3) + 4);
                var (best, least) = (0, double.PositiveInfinity);

                // Of a color that is there, its own average and not the middle of its cell: white is 255.
                if (count[cell] > 0)
                {
                    (r, g, b) = ((int)Math.Round(sum[3 * cell] / count[cell]), (int)Math.Round(sum[(3 * cell) + 1] / count[cell]), (int)Math.Round(sum[(3 * cell) + 2] / count[cell]));
                }

                for (var k = 0; k < boxes.Count; k++)
                {
                    var (dr, dg, db) = (r - palette.Colors[3 * k], g - palette.Colors[(3 * k) + 1], b - palette.Colors[(3 * k) + 2]);
                    var far = (dr * dr) + (dg * dg) + (db * db);

                    if (far < least)
                    {
                        (best, least) = (k, far);
                    }
                }

                palette._nearest[cell] = (byte)best;
            }

            return palette;
        }

        /// <summary>A picture as places in the palette, one byte a pixel.</summary>
        /// <param name="rgb">The picture, three bytes a pixel.</param>
        /// <returns>The places.</returns>
        public byte[] Index(byte[] rgb)
        {
            ArgumentNullException.ThrowIfNull(rgb);

            var places = new byte[rgb.Length / 3];

            for (var p = 0; p < places.Length; p++)
            {
                places[p] = _nearest[Cell(rgb[3 * p], rgb[(3 * p) + 1], rgb[(3 * p) + 2])];
            }

            return places;
        }

        private static int Cell(byte r, byte g, byte b) => ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);

        private static (double Side, int Axis) Longest(List<(double R, double G, double B, double Weight)> box)
        {
            var (r, g, b) = (box.Max(c => c.R) - box.Min(c => c.R), box.Max(c => c.G) - box.Min(c => c.G), box.Max(c => c.B) - box.Min(c => c.B));

            return r >= g && r >= b ? (r, 0) : g >= b ? (g, 1) : (b, 2);
        }

        private static double Spread(List<(double R, double G, double B, double Weight)> box) =>
            Longest(box).Side * Math.Sqrt(box.Sum(c => c.Weight));

        private static IEnumerable<List<(double R, double G, double B, double Weight)>> Halved(List<(double R, double G, double B, double Weight)> box)
        {
            var axis = Longest(box).Axis;
            var ordered = box.OrderBy(c => axis == 0 ? c.R : axis == 1 ? c.G : c.B).ToList();
            var half = 0.5 * ordered.Sum(c => c.Weight);
            var (cut, weight) = (0, 0.0);

            while (cut < ordered.Count - 1 && (cut == 0 || weight + ordered[cut].Weight <= half))
            {
                weight += ordered[cut++].Weight;
            }

            return [ordered[..cut], ordered[cut..]];
        }
    }

    /// <summary>Writes the moving picture.</summary>
    /// <param name="frames">Each frame as places in the palette, one byte a pixel, and how long it is shown, in hundredths of a second.</param>
    /// <param name="palette">The palette the places are in.</param>
    /// <param name="width">The width, in pixels.</param>
    /// <param name="height">The height, in pixels.</param>
    /// <param name="comment">Words carried in the file and not shown: what it is a picture of.</param>
    /// <returns>The file, played over and over.</returns>
    /// <exception cref="ArgumentException">There are no frames, or one is not the picture's size.</exception>
    public static byte[] Write(
        IReadOnlyList<(byte[] Places, int Hundredths)> frames, Palette palette, int width, int height, string comment)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(comment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, ushort.MaxValue);

        if (frames.Count == 0 || frames.Any(f => f.Places.Length != width * height))
        {
            throw new ArgumentException("every frame is the picture's size, and there is at least one", nameof(frames));
        }

        using var file = new MemoryStream();

        void Word(int value)
        {
            file.WriteByte((byte)(value & 255));
            file.WriteByte((byte)((value >> 8) & 255));
        }

        file.Write("GIF89a"u8);
        Word(width);
        Word(height);
        file.Write([0xF7, 0, 0]);
        file.Write(palette.Colors);

        file.Write([0x21, 0xFF, 11]);
        file.Write("NETSCAPE2.0"u8);
        file.Write([3, 1, 0, 0, 0]);

        file.Write([0x21, 0xFE]);
        Blocks(file, Encoding.UTF8.GetBytes(comment));

        byte[]? before = null;

        foreach (var (places, hundredths) in frames)
        {
            var (x0, y0, x1, y1) = before is null ? (0, 0, width, height) : Changed(before, places, width, height);

            // Left on the screen, with the next drawn over it.
            file.Write([0x21, 0xF9, 4, (byte)(before is null ? 0x04 : 0x05)]);
            Word(Math.Clamp(hundredths, 2, ushort.MaxValue));
            file.Write([Transparent, 0]);

            file.WriteByte(0x2C);
            Word(x0);
            Word(y0);
            Word(x1 - x0);
            Word(y1 - y0);
            file.WriteByte(0);

            var part = new byte[(x1 - x0) * (y1 - y0)];

            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                {
                    var at = (y * width) + x;
                    part[((y - y0) * (x1 - x0)) + x - x0] = before is not null && before[at] == places[at] ? (byte)Transparent : places[at];
                }
            }

            file.WriteByte(8);
            Blocks(file, Packed(part));
            before = places;
        }

        file.WriteByte(0x3B);

        return file.ToArray();
    }

    /// <summary>The box round the pixels that differ; one pixel where none do, since a frame has to have some.</summary>
    private static (int X0, int Y0, int X1, int Y1) Changed(byte[] before, byte[] after, int width, int height)
    {
        var (x0, y0, x1, y1) = (width, height, 0, 0);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (before[(y * width) + x] != after[(y * width) + x])
                {
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x + 1), Math.Max(y1, y + 1));
                }
            }
        }

        return x1 > x0 ? (x0, y0, x1, y1) : (0, 0, 1, 1);
    }

    /// <summary>Bytes in the lengths a GIF holds them in: up to 255 at a time, and a zero at the end.</summary>
    private static void Blocks(MemoryStream file, ReadOnlySpan<byte> bytes)
    {
        for (var at = 0; at < bytes.Length; at += 255)
        {
            var part = bytes[at..Math.Min(at + 255, bytes.Length)];
            file.WriteByte((byte)part.Length);
            file.Write(part);
        }

        file.WriteByte(0);
    }

    /// <summary>LZW, as a GIF has it: codes from nine bits to twelve, the lowest bit first.</summary>
    private static byte[] Packed(byte[] places)
    {
        const int Clear = 256, End = 257, Most = 4096;

        var packed = new List<byte>(places.Length / 4);
        var (held, bits, size, next) = (0, 0, 9, End + 1);
        var codes = new Dictionary<int, int>();

        void Put(int code)
        {
            held |= code << bits;
            bits += size;

            while (bits >= 8)
            {
                packed.Add((byte)(held & 255));
                held >>= 8;
                bits -= 8;
            }
        }

        Put(Clear);

        var prefix = (int)places[0];

        for (var i = 1; i < places.Length; i++)
        {
            var key = (prefix << 8) | places[i];

            if (codes.TryGetValue(key, out var code))
            {
                prefix = code;
                continue;
            }

            Put(prefix);

            if (next < Most)
            {
                // The reader learns a code one step after it is made, so the codes widen once one is
                // made that does not fit and not when it is first written.
                if (next == 1 << size)
                {
                    size++;
                }

                codes[key] = next++;
            }
            else
            {
                Put(Clear);
                codes.Clear();
                (size, next) = (9, End + 1);
            }

            prefix = places[i];
        }

        Put(prefix);

        if (next == 1 << size && size < 12)
        {
            size++;
        }

        Put(End);

        if (bits > 0)
        {
            packed.Add((byte)(held & 255));
        }

        return [.. packed];
    }
}
