using PdaStudio.Text;
using System.Buffers.Binary;
using System.Numerics;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>DXT1 (BC1) as used for the PDA image: 128 byte header, one mip level, opaque 4x4 blocks of 8 bytes.</summary>
public static class Dds
{
    public const int HeaderSize = 128;

    public static (int Width, int Height) ReadDxt1Header(byte[] dds)
    {
        if (dds.Length < HeaderSize || !dds.AsSpan(0, 4).SequenceEqual("DDS "u8) || !dds.AsSpan(84, 4).SequenceEqual("DXT1"u8))
            throw new InvalidDataException(L.T("Die PDA-Datei ist keine DXT1-DDS."));
        return (BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16)), BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12)));
    }

    public static byte[] EncodeDxt1(SKBitmap image)
    {
        int w = image.Width, h = image.Height;
        if (w % 4 != 0 || h % 4 != 0) throw new ArgumentException(L.T("Bildgröße muss durch 4 teilbar sein."));
        var dds = new byte[HeaderSize + w * h / 2];
        WriteHeader(dds, w, h);
        var pixels = image.Pixels;      // SKColor, independent of the bitmap's channel order
        Parallel.For(0, h / 4, by =>
        {
            Span<Vector3> block = stackalloc Vector3[16];
            for (int bx = 0; bx < w / 4; bx++)
            {
                for (int i = 0; i < 16; i++)
                {
                    var c = pixels[(by * 4 + i / 4) * w + bx * 4 + i % 4];
                    block[i] = new Vector3(c.Red, c.Green, c.Blue);
                }
                EncodeBlock(block, dds.AsSpan(HeaderSize + (by * (w / 4) + bx) * 8, 8));
            }
        });
        return dds;
    }

    public static SKBitmap DecodeDxt1(byte[] dds)
    {
        var (w, h) = ReadDxt1Header(dds);
        var pixels = new SKColor[w * h];
        var palette = new SKColor[4];
        for (int by = 0; by < h / 4; by++)
        for (int bx = 0; bx < w / 4; bx++)
        {
            var block = dds.AsSpan(HeaderSize + (by * (w / 4) + bx) * 8, 8);
            ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(block), c1 = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
            var (a, b) = (From565(c0), From565(c1));
            palette[0] = Color(a);
            palette[1] = Color(b);
            palette[2] = c0 > c1 ? Color((2 * a + b) / 3) : Color((a + b) / 2);
            palette[3] = c0 > c1 ? Color((a + 2 * b) / 3) : new SKColor(0, 0, 0, 0);
            for (int i = 0; i < 16; i++)
                pixels[(by * 4 + i / 4) * w + bx * 4 + i % 4] = palette[(int)(bits >> (2 * i)) & 3];
        }
        return new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul)) { Pixels = pixels };
    }

    private static void WriteHeader(Span<byte> d, int w, int h)
    {
        "DDS "u8.CopyTo(d);
        BinaryPrimitives.WriteInt32LittleEndian(d[4..], 124);
        BinaryPrimitives.WriteInt32LittleEndian(d[8..], 0x1 | 0x2 | 0x4 | 0x1000 | 0x80000);   // caps, height, width, format, linear size
        BinaryPrimitives.WriteInt32LittleEndian(d[12..], h);
        BinaryPrimitives.WriteInt32LittleEndian(d[16..], w);
        BinaryPrimitives.WriteInt32LittleEndian(d[20..], w * h / 2);
        BinaryPrimitives.WriteInt32LittleEndian(d[28..], 1);                                   // mip levels
        BinaryPrimitives.WriteInt32LittleEndian(d[76..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(d[80..], 0x4);                                 // four-cc
        "DXT1"u8.CopyTo(d[84..]);
        BinaryPrimitives.WriteInt32LittleEndian(d[108..], 0x1000);                             // texture
    }

    private static void EncodeBlock(ReadOnlySpan<Vector3> p, Span<byte> output)
    {
        // end points: the extremes along the principal axis of the 16 colours
        var mean = Vector3.Zero;
        foreach (var c in p) mean += c;
        mean /= 16;
        var min = p[0];
        var max = p[0];
        foreach (var c in p) { min = Vector3.Min(min, c); max = Vector3.Max(max, c); }
        var axis = max - min;
        for (int pass = 0; pass < 4; pass++)
        {
            var next = Vector3.Zero;
            foreach (var c in p) { var d = c - mean; next += d * Vector3.Dot(d, axis); }
            if (next.LengthSquared() < 1e-6f) break;
            axis = Vector3.Normalize(next);
        }
        Vector3 lo = p[0], hi = p[0];
        foreach (var c in p)
        {
            if (Vector3.Dot(c, axis) < Vector3.Dot(lo, axis)) lo = c;
            if (Vector3.Dot(c, axis) > Vector3.Dot(hi, axis)) hi = c;
        }

        ushort c0 = To565(hi), c1 = To565(lo);
        // c0 > c1 selects the opaque four colour mode; the other order would make index 3 transparent
        if (c0 < c1) (c0, c1) = (c1, c0);
        uint bits = 0;
        if (c0 != c1)
        {
            var (a, b) = (From565(c0), From565(c1));
            Span<Vector3> palette = [a, b, (2 * a + b) / 3, (a + 2 * b) / 3];
            for (int i = 0; i < 16; i++)
            {
                int best = 0;
                for (int k = 1; k < 4; k++)
                    if (Vector3.DistanceSquared(p[i], palette[k]) < Vector3.DistanceSquared(p[i], palette[best])) best = k;
                bits |= (uint)best << (2 * i);
            }
        }
        BinaryPrimitives.WriteUInt16LittleEndian(output, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(output[2..], c1);
        BinaryPrimitives.WriteUInt32LittleEndian(output[4..], bits);
    }

    private static ushort To565(Vector3 c) =>
        (ushort)(((int)(c.X * 31 / 255 + 0.5f) << 11) | ((int)(c.Y * 63 / 255 + 0.5f) << 5) | (int)(c.Z * 31 / 255 + 0.5f));

    private static Vector3 From565(ushort c) => new((c >> 11) * 255f / 31, ((c >> 5) & 63) * 255f / 63, (c & 31) * 255f / 31);

    private static SKColor Color(Vector3 v) => new((byte)(v.X + 0.5f), (byte)(v.Y + 0.5f), (byte)(v.Z + 0.5f));
}
