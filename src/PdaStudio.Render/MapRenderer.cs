using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

public sealed record RenderOptions(int Pixels = 2048, bool FieldNumbers = false, bool FarmlandBorders = false, bool Symbols = false, MapStyle? Style = null, MapEdits? Edits = null, RenderCache? Cache = null,
    IReadOnlyList<RoadLineInfo>? Planned = null);

/// <summary>Draws the playable area of a map in the style of <see cref="MapStyle"/>.</summary>
public static class MapRenderer
{
    public static SKBitmap Render(MapModel model, RenderOptions options)
    {
        int px = options.Pixels;
        float scale = px / model.Size;   // pixels per metre
        SKPoint P(float x, float z) => new((x + model.Size / 2) * scale, (z + model.Size / 2) * scale);

        var edits = options.Edits ?? new MapEdits();
        var style = edits.Apply(options.Style ?? MapStyle.Presets["agrar"]);
        var fields = edits.FieldsOf(model);
        GroundTexture? Tiled(GroundTexture? look) => edits.Textures && look is not null && model.Textures.ContainsKey(look.Path) ? look : null;
        static SKColor C(string hex) => MapStyle.Color(hex);
        SKColor track = C(style.Track), tarmac = C(style.Tarmac), roadEdge = C(style.RoadEdge);

        var bitmap = new SKBitmap(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(C(style.Land));
        using var paint = new SKPaint { IsAntialias = true };

        // a layer is drawn straight onto the map, or kept by the cache and laid on top
        void Layer(string name, string key, Action<SKCanvas> draw)
        {
            if (options.Cache is { } cache) cache.Put(canvas, model, name, key, px, null, draw);
            else draw(canvas);
        }
        // a layer of one colour: the cache keeps its shape only (drawn in white) and gives it the colour of the style
        void Shape(string name, string key, SKColor color, Action<SKCanvas, SKColor> draw)
        {
            if (options.Cache is { } cache) cache.Put(canvas, model, name, key, px, color, on => draw(on, SKColors.White));
            else draw(canvas, color);
        }

        // forest: soft areas from tree density, then the single trees
        if (edits.Shows(MapLayer.Forest))
        {
            Shape("forest", "", C(style.Forest).WithAlpha(200), (on, color) =>
            {
                using var forest = new SKPath { FillType = SKPathFillType.Winding };
                foreach (var t in model.Trees) forest.AddCircle(P(t.X, t.Y).X, P(t.X, t.Y).Y, 6 * scale);
                paint.Color = color;
                on.DrawPath(forest, paint);
            });
            if (style.SingleTrees)
                Shape("trees", "", C(style.Tree), (on, color) =>
                {
                    paint.Color = color;
                    foreach (var t in model.Trees) on.DrawCircle(P(t.X, t.Y), Math.Max(1.2f, 2.2f * scale), paint);
                });
        }

        if (model.Paint is { } ground && edits.Shows(MapLayer.Paths))
        {
            if (edits.TrackTexture is { } mine)
                Layer("ground-tracks-own", Key(mine), on => DrawOwn(on, mine, model, px, c => DrawCoverage(c, ground.Tracks, ground.Size, px, SKColors.White)));
            else if (Tiled(ground.TrackTexture) is { } way)
                Layer("ground-tracks-texture", way.Path, on => DrawTiled(on, ground.Tracks, ground.Size, way, model, px));
            else Shape("ground-tracks", "", track, (on, color) => DrawCoverage(on, ground.Tracks, ground.Size, px, color));
            if (Tiled(ground.YardTexture) is { } yard)
                Layer("ground-yards-texture", yard.Path, on => DrawTiled(on, ground.Yards, ground.Size, yard, model, px));
            else Shape("ground-yards", "", C(style.Yard), (on, color) => DrawCoverage(on, ground.Yards, ground.Size, px, color));
        }

        paint.Style = SKPaintStyle.Fill;
        foreach (var field in edits.Shows(MapLayer.Fields) ? fields : [])
        {
            using var path = Outline(field, P);
            paint.Style = SKPaintStyle.Fill;
            // decoration only: neighbouring numbers get different tones, no crop is implied
            var fill = C(style.Fields[(int)((uint)field.Number * 2654435761u % (uint)style.Fields.Length)]);
            paint.Color = fill;
            canvas.DrawPath(path, paint);
            if (style.Furrows > 0) DrawFurrows(canvas, path, field, P, fill, style.Furrows, 5 * scale);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = Math.Max(1.5f, px / 1100f) * style.FieldEdgeWidth;
            paint.Color = C(style.FieldEdge);
            canvas.DrawPath(path, paint);
        }
        paint.Style = SKPaintStyle.Fill;

        if (edits.TrackTexture is { } own && edits.Shows(MapLayer.Paths))
            Layer("tracks-own", Key(own), on => DrawOwn(on, own, model, px, c => FillRoads(c, model.Tracks, P)));
        else if (edits.Shows(MapLayer.Paths))
        using (var tracks = TrianglePath(model.Tracks, P))
        {
            paint.Color = track;
            paint.Style = SKPaintStyle.StrokeAndFill;
            paint.StrokeWidth = 0.8f;
            canvas.DrawPath(tracks, paint);
            paint.Style = SKPaintStyle.Fill;
        }
        if (edits.Textures && edits.TrackTexture is null && edits.Shows(MapLayer.Paths))
            Layer("tracks-texture", "", on => DrawTextured(on, model, model.Tracks, px, P));

        if (style.Grain > 0) Grain(bitmap, model.Size, style.Grain);
        if (model.Terrain is { } terrain && style.Relief > 0 && edits.Shows(MapLayer.Relief)) Hillshade(bitmap, terrain, style.Relief);

        if (edits.Shows(MapLayer.Water)) DrawWater(canvas, model, px, C(style.Water), C(style.Shore));
        if (model.Paint is { } g2 && edits.Shows(MapLayer.Roads))
        {
            // painted tarmac gets a thin edge so that painted roads read like roads
            Shape("paint-edge", "", roadEdge, (on, color) =>
            {
                float o = px / 1400f;
                foreach (var coverage in new[] { g2.Asphalt, g2.Cobble })
                {
                    using var edge = Coverage(coverage, g2.Size, color);
                    foreach (var (dx, dy) in new[] { (-o, 0f), (o, 0f), (0f, -o), (0f, o) })
                    {
                        // moved as a whole: a moved target rectangle would sample the paint a little differently
                        on.Save();
                        on.Translate(dx, dy);
                        on.DrawImage(edge, new SKRect(0, 0, px, px), new SKSamplingOptions(SKFilterMode.Linear));
                        on.Restore();
                    }
                }
            });
            if (Tiled(g2.CobbleTexture) is { } stones)
                Layer("paint-cobble-texture", stones.Path, on => DrawTiled(on, g2.Cobble, g2.Size, stones, model, px));
            else Shape("paint-cobble", "", C(style.Cobble), (on, color) => DrawCoverage(on, g2.Cobble, g2.Size, px, color));
            if (edits.RoadTexture is { } mine)
                Layer("paint-asphalt-own", Key(mine), on => DrawOwn(on, mine, model, px, c => DrawCoverage(c, g2.Asphalt, g2.Size, px, SKColors.White)));
            else if (Tiled(g2.AsphaltTexture) is { } tar)
                Layer("paint-asphalt-texture", tar.Path, on => DrawTiled(on, g2.Asphalt, g2.Size, tar, model, px));
            else Shape("paint-asphalt", "", tarmac, (on, color) => DrawCoverage(on, g2.Asphalt, g2.Size, px, color));
        }

        // before the roads, so that bridge structures never hide the carriageway
        if (model.Objects is { } objects && edits.Shows(MapLayer.Buildings))
            Layer("objects", $"{style.Roof}|{style.Tarmac}|{style.Shadows}|{style.RealRoofColors}", on => DrawObjects(on, objects, px, style));

        if (edits.Shows(MapLayer.Roads))
        {
            // building the path is the expensive part: done once for both, and not at all if both are cached
            SKPath? roads = null;
            // one layer per width: switching between styles does not draw them again
            Shape($"road-edge-{style.RoadEdgeWidth}", "", roadEdge, (on, color) =>
            {
                roads ??= TrianglePath(model.Roads, P);
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeJoin = SKStrokeJoin.Round;
                paint.StrokeWidth = px / 500f * style.RoadEdgeWidth;
                paint.Color = color;
                on.DrawPath(roads, paint);
            });
            // with textures the plain road below is only the ground for markings and other see-through parts
            var bed = edits.Textures && MeanColour(model, model.Roads) is { } mean ? mean : C(style.Road);
            if (edits.RoadTexture is { } tarred)
                Layer("road-own", Key(tarred), on => DrawOwn(on, tarred, model, px, c => FillRoads(c, model.Roads, P)));
            else Shape("road", "", bed, (on, color) =>
            {
                roads ??= TrianglePath(model.Roads, P);
                paint.Style = SKPaintStyle.StrokeAndFill;
                paint.StrokeWidth = 0.8f;
                paint.Color = color;
                on.DrawPath(roads, paint);
            });
            roads?.Dispose();
            if (edits.Textures && edits.RoadTexture is null) Layer("road-texture", "", on => DrawTextured(on, model, model.Roads, px, P));
        }
        paint.Style = SKPaintStyle.Fill;

        if (options.Planned is { } planned && edits.Shows(MapLayer.Roads)) DrawPlanned(canvas, planned, px, scale, P);
        if (options.FarmlandBorders && model.Farmlands is { } farmlands) DrawFarmlands(canvas, farmlands, px, C(style.FarmlandBorder));
        if (options.FieldNumbers) DrawNumbers(canvas, fields, px, P, style, edits.NumberSize);
        if (options.Symbols)
        {
            var all = edits.PlacesOf(model);
            var icons = new Dictionary<Place, CustomIcon>(ReferenceEqualityComparer.Instance);
            foreach (var (key, place) in all)
                if (edits.IconOf(key, place) is { } icon) icons[place] = icon;
            PlaceSymbols.Draw(canvas, Visible(all.Select(a => a.Place), style), px, P, style.SymbolSize * edits.SymbolSize, icons.GetValueOrDefault);
        }
        if (edits.Shows(MapLayer.Labels)) DrawLabels(canvas, edits.Labels, px, P, style);
        canvas.Flush();
        return bitmap;
    }

    private static string Key(OwnTexture own) =>
        FormattableString.Invariant($"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(own.Png), 0, 8)}|{own.Metres}");

    private static void FillRoads(SKCanvas canvas, List<Surface> surfaces, Func<float, float, SKPoint> p)
    {
        using var path = TrianglePath(surfaces, p);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 0.8f, Color = SKColors.White };
        canvas.DrawPath(path, paint);
    }

    /// <summary>The user's texture, repeated over the ground, wherever <paramref name="shape"/> draws.</summary>
    private static void DrawOwn(SKCanvas canvas, OwnTexture own, MapModel model, int px, Action<SKCanvas> shape)
    {
        using var image = SKImage.FromEncodedData(own.Png);
        if (image is null) return;
        float scale = Math.Max(0.5f, own.Metres) * px / model.Size / image.Width;
        using var shader = image.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat,
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), SKMatrix.CreateScale(scale, scale));
        canvas.SaveLayer();
        shape(canvas);
        using var fill = new SKPaint { Shader = shader, BlendMode = SKBlendMode.SrcIn };
        canvas.DrawRect(new SKRect(0, 0, px, px), fill);
        canvas.Restore();
    }

    /// <summary>The road surfaces with their own textures, lowest first, so that markings lie on top.</summary>
    private static void DrawTextured(SKCanvas canvas, MapModel model, List<Surface> surfaces, int px, Func<float, float, SKPoint> p)
    {
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        var shaders = new Dictionary<string, (SKImage Image, SKPaint Paint)>(StringComparer.OrdinalIgnoreCase);
        foreach (var surface in surfaces.Where(s => s.Texture is not null && s.Uv is not null && s.Triangles.Length >= 3)
                     .OrderBy(s => s.Triangles.Average(v => v.Y)))
        {
            if (!shaders.TryGetValue(surface.Texture!, out var look))
            {
                var image = ImageOf(model.Textures[surface.Texture!]);
                look = (image, new SKPaint { IsAntialias = true, Shader = image.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, sampling) });
                shaders[surface.Texture!] = look;
            }
            var points = surface.Triangles.Select(v => p(v.X, v.Z)).ToArray();
            var at = surface.Uv!.Select(uv => new SKPoint(uv.X * look.Image.Width, uv.Y * look.Image.Height)).ToArray();
            // the vertex list of one call is limited: whole triangles in portions
            for (int i = 0; i < points.Length; i += 3000)
                canvas.DrawVertices(SKVertexMode.Triangles, points[i..Math.Min(points.Length, i + 3000)],
                                    at[i..Math.Min(at.Length, i + 3000)], null, look.Paint);
        }
        foreach (var (image, paint) in shaders.Values) { paint.Dispose(); image.Dispose(); }
    }

    /// <summary>A painted ground layer: its texture, repeated as large as in the game, inside the painted area.</summary>
    private static void DrawTiled(SKCanvas canvas, byte[] coverage, int size, GroundTexture look, MapModel model, int px)
    {
        // ground textures are solid: their alpha channel holds something else in the game
        using var image = ImageOf(model.Textures[look.Path], solid: true);
        float tile = look.Metres * px / model.Size;     // pixels per repeat
        using var shader = image.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat,
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), SKMatrix.CreateScale(tile / image.Width, tile / image.Height));
        canvas.SaveLayer();
        DrawCoverage(canvas, coverage, size, px, SKColors.White);
        using var fill = new SKPaint { Shader = shader, BlendMode = SKBlendMode.SrcIn };
        canvas.DrawRect(new SKRect(0, 0, px, px), fill);
        canvas.Restore();
    }

    private static SKImage ImageOf(Texture texture, bool solid = false)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(texture.Width, texture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var rgba = texture.Rgba;
        if (solid)
        {
            rgba = (byte[])rgba.Clone();
            for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        }
        System.Runtime.InteropServices.Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        return SKImage.FromBitmap(bitmap);
    }

    /// <summary>The average colour of the solid parts of the road textures, by area.</summary>
    private static SKColor? MeanColour(MapModel model, List<Surface> surfaces)
    {
        var areas = surfaces.Where(s => s.Texture is not null).GroupBy(s => s.Texture!)
            .Select(g => (Path: g.Key, Area: g.Sum(s => s.GroundArea()))).ToList();
        double r = 0, g = 0, b = 0, total = 0;
        foreach (var (path, area) in areas)
        {
            var rgba = model.Textures[path].Rgba;
            double tr = 0, tg = 0, tb = 0, n = 0;
            for (int i = 0; i < rgba.Length; i += 4)
                if (rgba[i + 3] > 200) { tr += rgba[i]; tg += rgba[i + 1]; tb += rgba[i + 2]; n++; }
            if (n < rgba.Length / 8) continue;       // markings and decals do not set the colour
            r += tr / n * area; g += tg / n * area; b += tb / n * area; total += area;
        }
        return total > 0 ? new SKColor((byte)(r / total), (byte)(g / total), (byte)(b / total)) : null;
    }

    /// <summary>Planned roads on an existing map: dashed, so that nobody takes them for roads that are there.</summary>
    private static void DrawPlanned(SKCanvas canvas, IReadOnlyList<RoadLineInfo> roads, int px, float scale, Func<float, float, SKPoint> p)
    {
        using var dash = SKPathEffect.CreateDash([px / 140f, px / 220f], 0);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Butt, Color = new SKColor(0xD9, 0x3A, 0x8C) };
        foreach (var road in roads)
        {
            using var builder = new SKPathBuilder();
            builder.AddPoly(road.Line.Select(v => p(v.X, v.Y)).ToArray(), false);
            using var path = builder.Detach();
            paint.StrokeWidth = Math.Max(px / 600f, road.Width * scale);
            paint.PathEffect = road.Kind == RoadKind.Track ? dash : null;
            if (road.Kind != RoadKind.Track) paint.Color = paint.Color.WithAlpha(170);
            else paint.Color = paint.Color.WithAlpha(255);
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>Roofs and machines from above: shaded like the terrain, with a dark rim and a soft shadow.</summary>
    private static void DrawObjects(SKCanvas canvas, ObjectRaster objects, int px, MapStyle style)
    {
        SKColor roof = MapStyle.Color(style.Roof), tarmac = MapStyle.Color(style.Tarmac);
        byte shadow = style.Shadows ? (byte)80 : (byte)0;
        int n = objects.Cells;
        var shade = objects.Shade;
        var pixels = new byte[n * n * 4];       // premultiplied RGBA
        int offset = Math.Max(1, (int)MathF.Round(1.6f / (objects.MapSize / n)));    // shadow falls to the south-east
        Parallel.For(0, n, y =>
        {
            for (int x = 0; x < n; x++)
            {
                int i = y * n + x;
                if (shade[i] == 0)
                {
                    if (x >= offset && y >= offset && shade[i - offset * n - offset] != 0) pixels[i * 4 + 3] = shadow;
                    continue;
                }
                bool rim = x == 0 || y == 0 || x == n - 1 || y == n - 1 ||
                           shade[i - 1] == 0 || shade[i + 1] == 0 || shade[i - n] == 0 || shade[i + n] == 0;
                float light = rim ? 0.55f : 0.78f + 0.45f * shade[i] / 255f;
                var color = objects.Bridge[i] ? tarmac : style.RealRoofColors && objects.Color[i] is var own && own != 0 ? Readable(own) : roof;
                pixels[i * 4] = (byte)Math.Min(255, color.Red * light);
                pixels[i * 4 + 1] = (byte)Math.Min(255, color.Green * light);
                pixels[i * 4 + 2] = (byte)Math.Min(255, color.Blue * light);
                pixels[i * 4 + 3] = 255;
            }
        });
        using var layer = new SKBitmap(new SKImageInfo(n, n, SKColorType.Rgba8888, SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, layer.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(layer);
        canvas.DrawImage(image, new SKRect(0, 0, px, px), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    /// <summary>The roof's own colour, only lifted where it would be a black blot and dimmed where it would look like a hole.</summary>
    private static SKColor Readable(int rgb)
    {
        float r = rgb >> 16, g = (rgb >> 8) & 255, b = rgb & 255;
        float brightness = 0.3f * r + 0.59f * g + 0.11f * b;
        float lift = brightness < 90 ? (90 - brightness) * 0.6f : 0;
        float dim = brightness > 205 ? (205 + (brightness - 205) * 0.3f) / brightness : 1;
        return new SKColor((byte)Math.Min(255, r * dim + lift), (byte)Math.Min(255, g * dim + lift), (byte)Math.Min(255, b * dim + lift));
    }

    private static SKPath TrianglePath(IEnumerable<Surface> surfaces, Func<float, float, SKPoint> p)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var surface in surfaces)
            for (int i = 0; i + 2 < surface.Triangles.Length; i += 3)
            {
                var (a, b, c) = (surface.Triangles[i], surface.Triangles[i + 1], surface.Triangles[i + 2]);
                var (pa, pb, pc) = (p(a.X, a.Z), p(b.X, b.Z), p(c.X, c.Z));
                float area = (pb.X - pa.X) * (pc.Y - pa.Y) - (pc.X - pa.X) * (pb.Y - pa.Y);
                if (Math.Abs(area) < 0.01f) continue;
                if (area < 0) (pb, pc) = (pc, pb);      // same winding, so overlaps do not cancel out
                path.MoveTo(pa);
                path.LineTo(pb);
                path.LineTo(pc);
                path.Close();
            }
        return path;
    }

    private static SKPath Outline(Field field, Func<float, float, SKPoint> p)
    {
        var path = new SKPath();
        path.AddPoly(field.Outline.Select(v => p(v.X, v.Y)).ToArray(), true);
        return path;
    }

    private static void DrawCoverage(SKCanvas canvas, byte[] coverage, int size, int px, SKColor color)
    {
        using var image = Coverage(coverage, size, color);
        canvas.DrawImage(image, new SKRect(0, 0, px, px), new SKSamplingOptions(SKFilterMode.Linear));
    }

    /// <summary>Ground paint as closed areas of one colour.</summary>
    private static SKImage Coverage(byte[] coverage, int size, SKColor color)
    {
        using var layer = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var pixels = new byte[size * size * 4];
        var smooth = Blur(coverage, size, 2);
        for (int i = 0; i < smooth.Length; i++)
        {
            int alpha = Math.Clamp((smooth[i] - 60) * 4, 0, 255);
            pixels[i * 4] = color.Red;
            pixels[i * 4 + 1] = color.Green;
            pixels[i * 4 + 2] = color.Blue;
            pixels[i * 4 + 3] = (byte)alpha;
        }
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, layer.GetPixels(), pixels.Length);
        return SKImage.FromBitmap(layer);
    }

    /// <summary>True when (almost) the whole mesh lies more than a metre under the terrain.</summary>
    private static bool IsBuried(System.Numerics.Vector3[] vertices, Terrain terrain) =>
        vertices.Count(v => v.Y > terrain.At(v.X, v.Z) - 1) < vertices.Length / 10;

    /// <summary>Box blur. Ground paint is grainy by design; on a map it should read as closed areas.</summary>
    private static byte[] Blur(byte[] source, int size, int radius)
    {
        var rows = new byte[source.Length];
        var result = new byte[source.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            var (from, to) = pass == 0 ? (source, rows) : (rows, result);
            int step = pass == 0 ? 1 : size, line = pass == 0 ? size : 1;
            for (int l = 0; l < size; l++)
            {
                int start = l * line, sum = 0;
                for (int k = -radius; k <= radius; k++) sum += from[start + Math.Clamp(k, 0, size - 1) * step];
                for (int i = 0; i < size; i++)
                {
                    to[start + i * step] = (byte)(sum / (2 * radius + 1));
                    sum += from[start + Math.Min(i + radius + 1, size - 1) * step] - from[start + Math.Max(i - radius, 0) * step];
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Water meshes are often large flat plates that continue under the ground, so wide ones are clipped
    /// against the terrain. Narrow ones (streams) are already shaped and would break up when clipped.
    /// </summary>
    private static void DrawWater(SKCanvas canvas, MapModel model, int px, SKColor water, SKColor shore)
    {
        var mask = new bool[px * px];
        float metres = model.Size / px;
        foreach (var surface in model.Water)
        {
            var t = surface.Triangles;
            if (t.Length < 3) continue;
            float minX = t.Min(v => v.X), maxX = t.Max(v => v.X), minZ = t.Min(v => v.Z), maxZ = t.Max(v => v.Z);
            float length = Math.Max(1, MathF.Sqrt((maxX - minX) * (maxX - minX) + (maxZ - minZ) * (maxZ - minZ)));
            bool clip = model.Terrain is not null && surface.GroundArea() / length > 6;
            // narrow water is drawn unclipped, so planes buried far under the ground must be dropped here
            if (!clip && model.Terrain is not null && IsBuried(t, model.Terrain)) continue;
            // pixels of this surface, and how far the ground there lies below the water
            var covered = new List<(int Pixel, float Depth)>();

            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                var (a, b, c) = (t[i], t[i + 1], t[i + 2]);
                float det = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
                if (Math.Abs(det) < 1e-4f) continue;
                int x0 = Math.Max(0, (int)((MathF.Min(a.X, MathF.Min(b.X, c.X)) + model.Size / 2) / metres));
                int x1 = Math.Min(px - 1, (int)((MathF.Max(a.X, MathF.Max(b.X, c.X)) + model.Size / 2) / metres) + 1);
                int y0 = Math.Max(0, (int)((MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) + model.Size / 2) / metres));
                int y1 = Math.Min(px - 1, (int)((MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) + model.Size / 2) / metres) + 1);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float wx = (x + 0.5f) * metres - model.Size / 2, wz = (y + 0.5f) * metres - model.Size / 2;
                    float u = ((wx - a.X) * (c.Z - a.Z) - (c.X - a.X) * (wz - a.Z)) / det;
                    float v = ((b.X - a.X) * (wz - a.Z) - (wx - a.X) * (b.Z - a.Z)) / det;
                    if (u < -0.02f || v < -0.02f || u + v > 1.02f) continue;
                    float level = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
                    if (!clip) { mask[y * px + x] = true; continue; }
                    float ground = model.Terrain!.At(wx, wz);
                    if (ground < level + 0.1f) covered.Add((y * px + x, level - ground));
                }
            }
            // Map templates keep a water plane exactly as high as their untouched ground. Where that is a large
            // part of the surface and of the map it is no lake; at a shore only a little ground is level with the water.
            int flat = covered.Count(c => Math.Abs(c.Depth) <= 0.02f);
            bool plate = flat > covered.Count / 5 && flat > px * px / 50;
            // on such a plate only real hollows are wet, or thin lines would follow every bump of the ground
            foreach (var (pixel, depth) in covered)
                if (!plate || depth > 0.02f) mask[pixel] = true;
        }

        var pixels = new byte[px * px * 4];
        for (int y = 0; y < px; y++)
        for (int x = 0; x < px; x++)
        {
            int i = y * px + x;
            if (!mask[i]) continue;
            bool edge = (x > 1 && !mask[i - 2]) || (x < px - 2 && !mask[i + 2]) || (y > 1 && !mask[i - 2 * px]) || (y < px - 2 && !mask[i + 2 * px]);
            var color = edge ? shore : water;
            pixels[i * 4] = color.Red;
            pixels[i * 4 + 1] = color.Green;
            pixels[i * 4 + 2] = color.Blue;
            pixels[i * 4 + 3] = 255;
        }
        using var layer = new SKBitmap(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, layer.GetPixels(), pixels.Length);
        canvas.DrawBitmap(layer, 0, 0);
    }

    /// <summary>Short lines along the longest side of a field, like the tracks left by tillage.</summary>
    private static void DrawFurrows(SKCanvas canvas, SKPath outline, Field field, Func<float, float, SKPoint> p,
        SKColor fill, float strength, float spacing)
    {
        var points = field.Outline.Select(v => p(v.X, v.Y)).ToArray();
        if (points.Length < 3) return;
        var longest = Enumerable.Range(0, points.Length)
            .Select(i => points[(i + 1) % points.Length] - points[i])
            .MaxBy(d => d.X * d.X + d.Y * d.Y);
        float angle = MathF.Atan2(longest.Y, longest.X) * 180 / MathF.PI;
        var box = outline.Bounds;
        float reach = MathF.Sqrt(box.Width * box.Width + box.Height * box.Height) / 2;
        spacing = Math.Max(3, spacing);
        using var line = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = spacing * 0.4f,
            Color = new SKColor((byte)(fill.Red * 0.75f), (byte)(fill.Green * 0.75f), (byte)(fill.Blue * 0.75f), (byte)(255 * Math.Clamp(strength, 0, 1))),
        };
        canvas.Save();
        canvas.ClipPath(outline, antialias: true);
        canvas.Translate(box.MidX, box.MidY);
        canvas.RotateDegrees(angle);
        for (float y = -reach; y <= reach; y += spacing) canvas.DrawLine(-reach, y, reach, y, line);
        canvas.Restore();
    }

    /// <summary>Fine and coarse noise fixed to world positions, so that areas look grown rather than painted.</summary>
    private static unsafe void Grain(SKBitmap bitmap, float size, float strength)
    {
        int px = bitmap.Width;
        float metres = size / px;
        static float Value(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177;
            return (h & 1023) / 511.5f - 1;
        }
        static float Smooth(float x, float y)
        {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            float fx = x - ix, fy = y - iy;
            float top = Value(ix, iy) * (1 - fx) + Value(ix + 1, iy) * fx;
            return top * (1 - fy) + (Value(ix, iy + 1) * (1 - fx) + Value(ix + 1, iy + 1) * fx) * fy;
        }
        byte* data = (byte*)bitmap.GetPixels();
        Parallel.For(0, px, y =>
        {
            for (int x = 0; x < px; x++)
            {
                float wx = x * metres, wz = y * metres;
                float factor = 1 + strength * (0.55f * Smooth(wx / 3, wz / 3) + 0.9f * Smooth(wx / 40, wz / 40));
                byte* p = data + ((long)y * px + x) * 4;
                for (int c = 0; c < 3; c++) p[c] = (byte)Math.Clamp(p[c] * factor, 0, 255);
            }
        });
    }

    private static unsafe void Hillshade(SKBitmap bitmap, Terrain terrain, float strength)
    {
        int px = bitmap.Width;
        float metres = terrain.Size / px;
        var light = Vector3.Normalize(new Vector3(-1, 1.4f, -1));    // from the north-west
        byte* data = (byte*)bitmap.GetPixels();
        Parallel.For(0, px, y =>
        {
            for (int x = 0; x < px; x++)
            {
                float wx = (x + 0.5f) * metres - terrain.Size / 2, wz = (y + 0.5f) * metres - terrain.Size / 2;
                const float d = 3;
                var normal = Vector3.Normalize(new Vector3(
                    (terrain.At(wx - d, wz) - terrain.At(wx + d, wz)) * 1.8f, 2 * d,
                    (terrain.At(wx, wz - d) - terrain.At(wx, wz + d)) * 1.8f));
                float factor = Math.Clamp(1 + (Vector3.Dot(normal, light) - light.Y) * 0.55f * strength, 0.68f, 1.22f);
                byte* p = data + ((long)y * px + x) * 4;
                for (int c = 0; c < 3; c++) p[c] = (byte)Math.Min(255, p[c] * factor);
            }
        });
    }

    private static void DrawFarmlands(SKCanvas canvas, Raster8 f, int px, SKColor color)
    {
        using var paint = new SKPaint { Color = color.WithAlpha(170) };
        for (int y = 0; y < px - 1; y++)
        for (int x = 0; x < px - 1; x++)
        {
            int Id(int ix, int iy) => f.Data[(long)iy * f.Height / px * f.Width + (long)ix * f.Width / px];
            int v = Id(x, y);
            if (v != Id(x + 1, y) || v != Id(x, y + 1)) canvas.DrawRect(x, y, 2, 2, paint);
        }
    }

    /// <summary>The places that get a symbol, after the user's corrections and the style's hidden kinds.</summary>
    public static List<Place> VisiblePlaces(MapModel model, MapEdits edits, MapStyle style) => Visible(edits.PlacesOf(model).Select(p => p.Place), style);

    internal static List<Place> Visible(IEnumerable<Place> places, MapStyle style) => places
        .Where(p => !style.HiddenSymbols.Contains(MapAnalyzer.NameOf(p.Kinds[0]), StringComparer.OrdinalIgnoreCase))
        .ToList();

    private static void DrawNumbers(SKCanvas canvas, List<Field> fields, int px, Func<float, float, SKPoint> p, MapStyle style, float size)
    {
        using var typeface = SKTypeface.FromFamilyName(style.Font, SKFontStyle.Bold);
        using var font = new SKFont(typeface, Math.Max(12, px / 100f) * style.NumberSize * size);
        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = px / 450f, Color = MapStyle.Color(style.NumberHalo) };
        using var ink = new SKPaint { IsAntialias = true, Color = MapStyle.Color(style.NumberColor) };
        foreach (var field in fields)
        {
            var at = p(field.LabelPosition.X, field.LabelPosition.Y);
            var text = field.Number.ToString();
            canvas.DrawText(text, at.X, at.Y + font.Size / 3, SKTextAlign.Center, font, halo);
            canvas.DrawText(text, at.X, at.Y + font.Size / 3, SKTextAlign.Center, font, ink);
        }
    }

    private static void DrawLabels(SKCanvas canvas, List<LabelEdit> labels, int px, Func<float, float, SKPoint> p, MapStyle style)
    {
        using var typeface = SKTypeface.FromFamilyName(style.Font, SKFontStyle.Bold);
        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = px / 320f, StrokeJoin = SKStrokeJoin.Round, Color = MapStyle.Color(style.NumberHalo) };
        using var ink = new SKPaint { IsAntialias = true, Color = MapStyle.Color(style.NumberColor) };
        foreach (var label in labels)
        {
            using var font = new SKFont(typeface, Math.Max(12, px / 75f) * label.Size);
            var at = p(label.X, label.Z);
            canvas.DrawText(label.Text, at.X, at.Y + font.Size / 3, SKTextAlign.Center, font, halo);
            canvas.DrawText(label.Text, at.X, at.Y + font.Size / 3, SKTextAlign.Center, font, ink);
        }
    }

    public static void Save(SKBitmap bitmap, string path)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}
