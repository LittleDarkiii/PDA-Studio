using System.Buffers.Binary;
using System.Numerics;
using SkiaSharp;

namespace PdaStudio.Core;

/// <summary>A texture reduced to about 64 pixels: enough to tell which colour a roof has.</summary>
public sealed class Swatch
{
    private const int Target = 64;

    private readonly int _width, _height;
    private readonly Vector3[] _pixels;       // sRGB, 0..1
    private readonly float[] _alpha;

    private Swatch(int width, int height, Vector3[] pixels, float[] alpha) =>
        (_width, _height, _pixels, _alpha) = (width, height, pixels, alpha);

    /// <summary>The picture itself, to lay it onto the map: four bytes per pixel, not premultiplied.</summary>
    public (int Width, int Height, byte[] Rgba) Picture()
    {
        var bytes = new byte[_pixels.Length * 4];
        static byte Byte(float v) => (byte)(Math.Clamp(v, 0, 1) * 255 + 0.5f);
        for (int i = 0; i < _pixels.Length; i++)
            (bytes[i * 4], bytes[i * 4 + 1], bytes[i * 4 + 2], bytes[i * 4 + 3]) = (Byte(_pixels[i].X), Byte(_pixels[i].Y), Byte(_pixels[i].Z), Byte(_alpha[i]));
        return (_width, _height, bytes);
    }

    /// <summary>Texture coordinates repeat, as in the game.</summary>
    public Vector3 At(Vector2 uv)
    {
        float u = uv.X - MathF.Floor(uv.X), v = uv.Y - MathF.Floor(uv.Y);
        if (!float.IsFinite(u) || !float.IsFinite(v)) (u, v) = (0.5f, 0.5f);
        return _pixels[Math.Min(_height - 1, (int)(v * _height)) * _width + Math.Min(_width - 1, (int)(u * _width))];
    }

    /// <summary>DDS with BC1, BC3 or BC7, or any picture format Skia knows. Null if it cannot be read.</summary>
    public static Swatch? Load(byte[] file, int target = Target)
    {
        if (file.Length > 128 && file.AsSpan(0, 4).SequenceEqual("DDS "u8)) return Dds(file, target);
        using var full = SKBitmap.Decode(file);
        if (full is null) return null;
        using var small = full.Resize(new SKImageInfo(Math.Min(target, full.Width), Math.Min(target, full.Height)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var colours = small.Pixels;
        return new Swatch(small.Width, small.Height, colours.Select(c => new Vector3(c.Red, c.Green, c.Blue) / 255).ToArray(),
                          colours.Select(c => c.Alpha / 255f).ToArray());
    }

    private static Swatch? Dds(byte[] d, int target)
    {
        int height = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(12)), width = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(16));
        int mips = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(28)));
        int offset = 128, blockSize;
        bool bc7 = false;
        var four = d.AsSpan(84, 4);
        if (four.SequenceEqual("DXT1"u8)) blockSize = 8;
        else if (four.SequenceEqual("DXT5"u8) || four.SequenceEqual("DXT3"u8)) blockSize = 16;
        else if (four.SequenceEqual("DX10"u8) && d.Length > 148)
        {
            int format = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(128));
            bc7 = format is 98 or 99;
            blockSize = format is 71 or 72 ? 8 : format is 74 or 75 or 77 or 78 || bc7 ? 16 : 0;
            offset = 148;
        }
        else return null;
        if (blockSize == 0 || width <= 0 || height <= 0 || width > 16384 || height > 16384) return null;

        // BC7 gives one colour per block here, so it needs a level four times as large
        int wanted = bc7 ? target * 4 : target;
        for (int level = 1; level < mips && Math.Max(width, height) > wanted; level++)
        {
            offset += (width + 3) / 4 * ((height + 3) / 4) * blockSize;
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        int across = (width + 3) / 4, down = (height + 3) / 4;
        if (offset + (long)across * down * blockSize > d.Length) return null;

        if (bc7)
        {
            var blocks = new Vector3[across * down];
            var covers = new float[blocks.Length];
            for (int i = 0; i < blocks.Length; i++)
            {
                var colour = Bc7Mean(d.AsSpan(offset + i * 16, 16));
                (blocks[i], covers[i]) = (new Vector3(colour.X, colour.Y, colour.Z), colour.W);
            }
            return new Swatch(across, down, blocks, covers);
        }

        var pixels = new Vector3[width * height];
        var alpha = new float[width * height];
        bool own = four.SequenceEqual("DXT5"u8) || four.SequenceEqual("DX10"u8) && blockSize == 16;     // BC3 carries alpha
        Span<float> steps = stackalloc float[8];
        Span<Vector3> palette = stackalloc Vector3[4];
        for (int by = 0; by < down; by++)
        for (int bx = 0; bx < across; bx++)
        {
            // in the 16 byte formats the colour block is the second half
            var block = d.AsSpan(offset + (by * across + bx) * blockSize + blockSize - 8, 8);
            ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(block), c1 = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
            var (a, b) = (From565(c0), From565(c1));
            bool four4 = c0 > c1 || blockSize == 16;
            palette[0] = a;
            palette[1] = b;
            palette[2] = four4 ? (2 * a + b) / 3 : (a + b) / 2;
            palette[3] = four4 ? (a + 2 * b) / 3 : Vector3.Zero;
            ulong alphaBits = 0;
            if (own)
            {
                var head = d.AsSpan(offset + (by * across + bx) * blockSize, 8);
                float a0 = head[0] / 255f, a1 = head[1] / 255f;
                (steps[0], steps[1]) = (a0, a1);
                for (int k = 2; k < 8; k++)
                    steps[k] = head[0] > head[1] ? ((8 - k) * a0 + (k - 1) * a1) / 7
                             : k < 6 ? ((6 - k) * a0 + (k - 1) * a1) / 5 : k - 6;
                alphaBits = BinaryPrimitives.ReadUInt64LittleEndian(head) >> 16;
            }
            for (int i = 0; i < 16; i++)
            {
                int x = bx * 4 + i % 4, y = by * 4 + i / 4;
                if (x >= width || y >= height) continue;
                int index = (int)(bits >> (2 * i)) & 3;
                pixels[y * width + x] = palette[index];
                alpha[y * width + x] = own ? steps[(int)(alphaBits >> (3 * i)) & 7] : !four4 && index == 3 ? 0 : 1;
            }
        }
        return new Swatch(width, height, pixels, alpha);
    }

    // per mode: subsets, partition bits, rotation bits, index selection bit, colour bits, alpha bits, p-bit per end point, per subset
    private static readonly int[][] Modes =
    [
        [3, 4, 0, 0, 4, 0, 1, 0], [2, 6, 0, 0, 6, 0, 0, 1], [3, 6, 0, 0, 5, 0, 0, 0], [2, 6, 0, 0, 7, 0, 1, 0],
        [1, 0, 2, 1, 5, 6, 0, 0], [1, 0, 2, 0, 7, 8, 0, 0], [1, 0, 0, 0, 7, 7, 1, 0], [2, 6, 0, 0, 5, 5, 1, 0],
    ];

    /// <summary>
    /// The mean of a BC7 block's end point colours. That is all a roof colour needs, and it gets by without
    /// the partition and index tables of the full format.
    /// </summary>
    public static Vector3 Bc7Colour(ReadOnlySpan<byte> block)
    {
        var mean = Bc7Mean(block);
        return new Vector3(mean.X, mean.Y, mean.Z);
    }

    private static Vector4 Bc7Mean(ReadOnlySpan<byte> block)
    {
        int mode = System.Numerics.BitOperations.TrailingZeroCount((uint)block[0]);
        if (mode > 7) return Vector4.Zero;      // reserved
        var m = Modes[mode];
        var bits = new UInt128(BinaryPrimitives.ReadUInt64LittleEndian(block[8..]), BinaryPrimitives.ReadUInt64LittleEndian(block));
        int position = mode + 1;
        int Read(int count)
        {
            int value = (int)((ulong)(bits >> position) & ((1UL << count) - 1));
            position += count;
            return value;
        }

        int ends = m[0] * 2, colourBits = m[4], alphaBits = m[5];
        Read(m[1]);
        int rotation = Read(m[2]);
        Read(m[3]);
        Span<int> values = stackalloc int[4 * 6];
        for (int channel = 0; channel < 4; channel++)
        for (int e = 0; e < ends; e++)
            values[channel * 6 + e] = Read(channel < 3 ? colourBits : alphaBits);
        Span<int> p = stackalloc int[6];
        if (m[6] == 1) for (int e = 0; e < ends; e++) p[e] = Read(1);
        if (m[7] == 1) for (int s = 0; s < m[0]; s++) p[s * 2] = p[s * 2 + 1] = Read(1);

        var sum = Vector4.Zero;
        for (int e = 0; e < ends; e++)
        {
            float Channel(Span<int> v, Span<int> pbit, int channel, int size)
            {
                if (size == 0) return 1;
                int value = v[channel * 6 + e];
                if (m[6] + m[7] > 0) { value = value << 1 | pbit[e]; size++; }
                value <<= 8 - size;
                return (value | value >> size) / 255f;
            }
            sum += new Vector4(Channel(values, p, 0, colourBits), Channel(values, p, 1, colourBits), Channel(values, p, 2, colourBits), Channel(values, p, 3, alphaBits));
        }
        sum /= ends;
        return rotation switch          // modes 4 and 5 may store one colour channel in place of alpha
        {
            1 => new Vector4(sum.W, sum.Y, sum.Z, sum.X),
            2 => new Vector4(sum.X, sum.W, sum.Z, sum.Y),
            3 => new Vector4(sum.X, sum.Y, sum.W, sum.Z),
            _ => sum,
        };
    }

    private static Vector3 From565(ushort c) => new((c >> 11) / 31f, ((c >> 5) & 63) / 63f, (c & 31) / 31f);
}

/// <summary>The colour a material shows: its texture, tinted like the game's building shader does it.</summary>
public sealed class SurfaceColor(Swatch? texture, Vector4[]? tints, Vector3? plain)
{
    private const float Gamma = 2.2f;

    /// <summary>Colour of a triangle with these texture coordinates as 0xRRGGBB, or 0 if unknown.</summary>
    public int Of(Vector2 a, Vector2 b, Vector2 c)
    {
        Vector3 color;
        if (texture is null)
        {
            if (plain is not { } p) return 0;
            color = p;
        }
        else
        {
            var centre = (a + b + c) / 3;
            color = (texture.At(centre) + texture.At((centre + a) / 2) + texture.At((centre + b) / 2) + texture.At((centre + c) / 2)) / 4;
            // buildingShader.xml: a negative u selects colorScale[(int)(v + 8) % 8], multiplied in linear light
            if (tints is not null && centre.X < 0)
            {
                var tint = tints[Math.Clamp((int)(centre.Y + 8) % 8, 0, 7)];
                var linear = new Vector3(MathF.Pow(color.X, Gamma), MathF.Pow(color.Y, Gamma), MathF.Pow(color.Z, Gamma));
                linear = Vector3.Clamp(Vector3.Lerp(linear, linear * new Vector3(tint.X, tint.Y, tint.Z), tint.W), Vector3.Zero, Vector3.One);
                color = new Vector3(MathF.Pow(linear.X, 1 / Gamma), MathF.Pow(linear.Y, 1 / Gamma), MathF.Pow(linear.Z, 1 / Gamma));
            }
        }
        int Byte(float v) => (int)(Math.Clamp(v, 0, 1) * 255 + 0.5f);
        return Math.Max(1, Byte(color.X) << 16 | Byte(color.Y) << 8 | Byte(color.Z));
    }
}
