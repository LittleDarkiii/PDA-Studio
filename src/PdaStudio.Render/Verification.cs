using System.Buffers.Binary;
using PdaStudio.Core;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>Lays the extracted data over the map's original PDA image, to check positions by eye.</summary>
public static class Verification
{
    public static SKBitmap? Overlay(MapSource source, MapModel model, int pixels = 1024)
    {
        var path = model.PdaImagePath;
        if (path is null) return null;
        var dds = source.Read(path);
        if (dds.Length < 128 || !dds.AsSpan(84, 4).SequenceEqual("DXT1"u8)) return null;
        int h = BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12));
        int w = BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16));

        var bitmap = new SKBitmap(pixels, pixels);
        for (int y = 0; y < pixels; y++)
        for (int x = 0; x < pixels; x++)
        {
            int sx = w / 4 + x * (w / 2) / pixels, sy = h / 4 + y * (h / 2) / pixels;   // playable area = central half
            int off = 128 + (sy / 4 * (w / 4) + sx / 4) * 8;
            ushort a = BinaryPrimitives.ReadUInt16LittleEndian(dds.AsSpan(off));
            ushort b = BinaryPrimitives.ReadUInt16LittleEndian(dds.AsSpan(off + 2));
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(off + 4));
            int i = (int)(bits >> (2 * (sy % 4 * 4 + sx % 4))) & 3;
            SKColor c0 = Rgb(a), c1 = Rgb(b);
            SKColor c = i switch { 0 => c0, 1 => c1, 2 => Mix(c0, c1, 2, 1), _ => Mix(c0, c1, 1, 2) };
            bitmap.SetPixel(x, y, c);
        }

        using var canvas = new SKCanvas(bitmap);
        float scale = pixels / model.Size;
        SKPoint P(float x, float z) => new((x + model.Size / 2) * scale, (z + model.Size / 2) * scale);
        using var paint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        void Triangles(IEnumerable<Surface> surfaces, SKColor color)
        {
            paint.Color = color;
            paint.Style = SKPaintStyle.Fill;
            foreach (var s in surfaces)
                for (int i = 0; i + 2 < s.Triangles.Length; i += 3)
                {
                    using var tri = new SKPath();
                    tri.AddPoly([P(s.Triangles[i].X, s.Triangles[i].Z), P(s.Triangles[i + 1].X, s.Triangles[i + 1].Z), P(s.Triangles[i + 2].X, s.Triangles[i + 2].Z)], true);
                    canvas.DrawPath(tri, paint);
                }
        }
        Triangles(model.Water, new SKColor(0, 60, 255, 110));
        Triangles(model.Tracks, new SKColor(255, 140, 0));
        Triangles(model.Roads, new SKColor(255, 0, 200));
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = new SKColor(255, 235, 0);
        foreach (var field in model.Fields)
        {
            using var shape = new SKPath();
            shape.AddPoly(field.Outline.Select(v => P(v.X, v.Y)).ToArray(), true);
            canvas.DrawPath(shape, paint);
        }
        canvas.Flush();
        return bitmap;
    }

    private static SKColor Rgb(ushort c) => new((byte)((c >> 11) * 255 / 31), (byte)(((c >> 5) & 63) * 255 / 63), (byte)((c & 31) * 255 / 31));

    private static SKColor Mix(SKColor a, SKColor b, int wa, int wb) => new(
        (byte)((a.Red * wa + b.Red * wb) / 3), (byte)((a.Green * wa + b.Green * wb) / 3), (byte)((a.Blue * wa + b.Blue * wb) / 3));
}
