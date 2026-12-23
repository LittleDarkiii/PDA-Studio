using System.Globalization;
using System.Numerics;
using System.Text;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>
/// The land around a generated map as hintergrund.i3d with hintergrund.png: coarse ground that continues the map's
/// edge heights into hills, rivers and roads that run on, and simple trees. Scenery only, without collision.
/// The i3d layout follows what the GIANTS i3d exporter writes.
/// </summary>
public static class Backdrop
{
    private const int TextureSize = 2048, MostVertices = 60_000;

    private sealed record Mesh(string Name, int Material, List<(Vector3 P, Vector3 N, Vector2 T)> Vertices, List<(int A, int B, int C)> Triangles);

    public static void Write(WorldPlan plan, string folder)
    {
        var land = new Land(plan);
        var meshes = new List<Mesh> { land.Ground() };
        meshes.AddRange(land.Trees());
        File.WriteAllBytes(Path.Combine(folder, "hintergrund.png"), land.Texture());
        File.WriteAllText(Path.Combine(folder, "hintergrund.i3d"), Xml(meshes), Encoding.Latin1);
    }

    private sealed class Land
    {
        private readonly WorldPlan _plan;
        private readonly float _half, _width, _step, _relief, _base;
        private readonly Noise _hills, _woods, _fields;
        /// <summary>Rivers and roads that leave the map, drawn on beyond its edge.</summary>
        private readonly List<(Vector2[] Line, float Width, float Level, bool Water)> _ways = [];

        public Land(WorldPlan plan)
        {
            _plan = plan;
            _half = plan.Settings.Size / 2f;
            _width = Math.Max(1024, _half);
            _step = Math.Max(20, plan.Settings.Size / 100f);
            _relief = Profile.Of(plan.Settings.Landscape).Relief;
            _hills = new Noise(new Rng(plan.Settings.Seed, "hintergrund"));
            _woods = new Noise(new Rng(plan.Settings.Seed, "hintergrundwald"));
            _fields = new Noise(new Rng(plan.Settings.Seed, "hintergrundfelder"));
            var edge = new List<float>();
            for (float t = -_half; t <= _half; t += 32)
            {
                edge.Add(plan.Heights.At(new(t, -_half))); edge.Add(plan.Heights.At(new(t, _half)));
                edge.Add(plan.Heights.At(new(-_half, t))); edge.Add(plan.Heights.At(new(_half, t)));
            }
            _base = edge.Average();

            foreach (var river in plan.Rivers)
            {
                Onwards(river.Points, river.Widths[0], river.Levels[0], water: true);
                Onwards(river.Points.Reverse().ToArray(), river.Widths[^1], river.Levels[^1], water: true);
            }
            foreach (var road in plan.Roads.Where(r => r.Kind == RoadKind.Main && r.Points.Length > 8))
            {
                Onwards(road.Points, road.Width, 0, water: false);
                Onwards(road.Points.Reverse().ToArray(), road.Width, 0, water: false);
            }
        }

        /// <summary>A line that starts at the map edge goes on in the same direction, winding a little.</summary>
        private void Onwards(Vector2[] points, float width, float level, bool water)
        {
            var start = points[0];
            if (Math.Max(Math.Abs(start.X), Math.Abs(start.Y)) < _half - 24 || points.Length < 2) return;
            var back = points[Math.Min(8, points.Length - 1)];
            var way = Vector2.Normalize(start - back);
            // it has to leave the map, not run along its edge
            var outwards = Math.Abs(start.X) > Math.Abs(start.Y) ? new Vector2(Math.Sign(start.X), 0) : new Vector2(0, Math.Sign(start.Y));
            way = Vector2.Normalize(way + outwards * 0.6f);
            var side = new Vector2(-way.Y, way.X);
            var line = new List<Vector2> { start };
            for (float d = 40; d <= _width * 1.5f; d += 40)
                line.Add(start + way * d + side * _hills.At(d / 320, start.X / 97 + start.Y / 53) * Math.Min(d, 140));
            _ways.Add(([.. line], width, level, water));
        }

        private Vector2 Inside(Vector2 p) => Vector2.Clamp(p, new(-_half), new(_half));

        /// <summary>Distance to the nearest continued line, less half its width.</summary>
        private float Off(Vector2 p, bool water, out float level)
        {
            float best = float.MaxValue;
            level = 0;
            foreach (var way in _ways.Where(w => w.Water == water))
                for (int i = 0; i + 1 < way.Line.Length; i++)
                {
                    Vector2 a = way.Line[i], ab = way.Line[i + 1] - a;
                    float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
                    float d = Vector2.Distance(p, a + ab * t) - way.Width / 2;
                    if (d < best) (best, level) = (d, way.Level);
                }
            return best;
        }

        public float Height(Vector2 p)
        {
            var q = Inside(p);
            float edge = _plan.Heights.At(q), away = Vector2.Distance(p, q);
            if (away < 0.5f) return edge;
            float hills = _hills.At(p.X / 650, p.Y / 650) + 0.45f * _hills.At(p.X / 240 + 9, p.Y / 240);
            // further out the hills stand higher and close the horizon
            float far = _base + _relief * (0.55f * hills + 0.7f * Math.Clamp(away / _width, 0, 1));
            float k = Math.Clamp(away / 320, 0, 1);
            float height = edge + (far - edge) * k * k * (3 - 2 * k);
            float off = Off(p, water: true, out float level);
            if (off < 140) height = Math.Min(height, level - 0.6f + Math.Max(0, off) * 0.22f);
            return Math.Clamp(height, 0, 254);
        }

        private bool Wood(Vector2 p)
        {
            var q = Inside(p);
            float away = Vector2.Distance(p, q);
            float cover = _woods.At(p.X / 420, p.Y / 420) + 0.18f * _woods.At(p.X / 120, p.Y / 120);
            var slope = new Vector2(Height(p + new Vector2(12, 0)) - Height(p - new Vector2(12, 0)),
                Height(p + new Vector2(0, 12)) - Height(p - new Vector2(0, 12))).Length() / 24;
            return away > 6 && cover + slope * 0.9f > 0.66f && Off(p, true, out _) > 14 && Off(p, false, out _) > 12;
        }

        /// <summary>A square ring of ground; its inner edge lies on the map's edge, with a skirt against gaps.</summary>
        public Mesh Ground()
        {
            var lines = new List<float>();
            // shares of the width: the game pays for every triangle, and far away nobody sees the difference
            float[] rings = [0.016f, 0.04f, 0.075f, 0.12f, 0.18f, 0.26f, 0.36f, 0.48f, 0.62f, 0.8f, 1];
            int inner = (int)Math.Ceiling(2 * _half / _step), outer = rings.Length;
            for (int i = outer - 1; i >= 0; i--) lines.Add(-_half - _width * rings[i]);
            for (int i = 0; i <= inner; i++) lines.Add(-_half + 2 * _half * i / inner);
            foreach (var ring in rings) lines.Add(_half + _width * ring);
            int n = lines.Count;

            var mesh = new Mesh("gelaende", 1, [], []);
            var index = new int[n * n];
            Array.Fill(index, -1);
            float all = 2 * (_half + _width);
            int Vertex(int x, int z)
            {
                if (index[z * n + x] >= 0) return index[z * n + x];
                var p = new Vector2(lines[x], lines[z]);
                var normal = Vector3.Normalize(new Vector3(Height(p - new Vector2(8, 0)) - Height(p + new Vector2(8, 0)), 16,
                    Height(p - new Vector2(0, 8)) - Height(p + new Vector2(0, 8))));
                mesh.Vertices.Add((new(p.X, Height(p), p.Y), normal, new((p.X + _half + _width) / all, 1 - (p.Y + _half + _width) / all)));
                return index[z * n + x] = mesh.Vertices.Count - 1;
            }
            for (int z = 0; z + 1 < n; z++)
            for (int x = 0; x + 1 < n; x++)
            {
                if (x >= outer && x < outer + inner && z >= outer && z < outer + inner) continue;      // the map itself
                int a = Vertex(x, z), b = Vertex(x, z + 1), c = Vertex(x + 1, z), d = Vertex(x + 1, z + 1);
                mesh.Triangles.Add((a, b, c));
                mesh.Triangles.Add((c, b, d));
            }
            // the skirt: from the inner edge straight down
            void Skirt(int x0, int z0, int x1, int z1)
            {
                int a = Vertex(x0, z0), b = Vertex(x1, z1);
                int Below(int i)
                {
                    var v = mesh.Vertices[i];
                    mesh.Vertices.Add((v.P - new Vector3(0, 12, 0), v.N, v.T));
                    return mesh.Vertices.Count - 1;
                }
                int c = Below(a), d = Below(b);
                // seen from both sides, whichever way the gap opens
                mesh.Triangles.Add((a, b, c)); mesh.Triangles.Add((c, b, d));
                mesh.Triangles.Add((a, c, b)); mesh.Triangles.Add((c, d, b));
            }
            for (int i = 0; i < inner; i++)
            {
                Skirt(outer + i, outer, outer + i + 1, outer);
                Skirt(outer + i, outer + inner, outer + i + 1, outer + inner);
                Skirt(outer, outer + i, outer, outer + i + 1);
                Skirt(outer + inner, outer + i, outer + inner, outer + i + 1);
            }
            return mesh;
        }

        /// <summary>Few broad three-sided trees near the map; further out the dark ground of the texture stands for the wood.</summary>
        public List<Mesh> Trees()
        {
            var rng = new Rng(_plan.Settings.Seed, "hintergrundbaeume");
            var meshes = new List<Mesh>();
            Mesh? mesh = null;
            float reach = _width * 0.45f, spacing = Math.Max(22, _plan.Settings.Size / 90f);
            for (float z = -_half - reach; z < _half + reach; z += spacing)
            for (float x = -_half - reach; x < _half + reach; x += spacing)
            {
                var p = new Vector2(x + rng.Range(-0.4f, 0.4f) * spacing, z + rng.Range(-0.4f, 0.4f) * spacing);
                if (Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) < _half + 6 || !Wood(p)) continue;
                if (mesh is null || mesh.Vertices.Count + 4 > MostVertices)
                    meshes.Add(mesh = new Mesh($"baeume{meshes.Count + 1}", 2, [], []));
                float tall = rng.Range(14, 22), wide = tall * rng.Range(0.55f, 0.75f), y = Height(p) - 1.5f;
                // four points, three sides: the least that still looks like a tree from afar
                int first = mesh.Vertices.Count;
                float turn = rng.Range(0, MathF.Tau);
                Span<Vector3> foot = stackalloc Vector3[3];
                for (int k = 0; k < 3; k++) foot[k] = new Vector3(MathF.Cos(turn - k * MathF.Tau / 3), 0, MathF.Sin(turn - k * MathF.Tau / 3)) * wide;
                foreach (var corner in foot)
                    mesh.Vertices.Add((new Vector3(p.X, y, p.Y) + corner, Vector3.Normalize(corner / wide + new Vector3(0, 0.45f, 0)), new(0, 0)));
                mesh.Vertices.Add((new(p.X, y + tall, p.Y), Vector3.UnitY, new(0.5f, 1)));
                for (int side = 0; side < 3; side++) mesh.Triangles.Add((first + side, first + (side + 1) % 3, first + 3));
            }
            return meshes;
        }

        /// <summary>Fields, meadows, woods, rivers and roads seen from above.</summary>
        public byte[] Texture()
        {
            using var bitmap = new SKBitmap(TextureSize, TextureSize, SKColorType.Rgba8888, SKAlphaType.Opaque);
            float all = 2 * (_half + _width), texel = all / TextureSize;
            SKColor[] crops = [new(118, 128, 72), new(146, 134, 88), new(108, 122, 64), new(134, 116, 82), new(156, 144, 94), new(112, 126, 68)];
            var pixels = new SKColor[TextureSize * TextureSize];
            Parallel.For(0, TextureSize, row =>
            {
                for (int column = 0; column < TextureSize; column++)
                {
                    var p = new Vector2(column + 0.5f, row + 0.5f) * texel - new Vector2(_half + _width);
                    // patches: a grid bent by noise, each cell its own crop
                    var bent = p + 28 * new Vector2(_fields.At(p.X / 420, p.Y / 420), _fields.At(p.X / 420 + 31, p.Y / 420));
                    var turned = new Vector2(bent.X * 0.94f - bent.Y * 0.34f, bent.X * 0.34f + bent.Y * 0.94f);
                    int cx = (int)MathF.Floor(turned.X / 260);
                    float along = (turned.Y + (cx & 1) * 90) / 170;
                    int cz = (int)MathF.Floor(along);
                    var colour = crops[(uint)(cx * 73856093 ^ cz * 19349663) % (uint)crops.Length];
                    // a narrow green margin between the fields
                    if ((turned.X - cx * 260) < 6 || (along - cz) * 170 < 6) colour = new(92, 108, 56);
                    if (Wood(p)) colour = new(52, 72, 38);
                    if (Off(p, false, out _) < 0) colour = new(150, 146, 138);
                    if (Off(p, true, out _) < 0) colour = new(66, 108, 128);
                    float grain = 1 + 0.07f * _woods.At(p.X / 14, p.Y / 14);
                    pixels[row * TextureSize + column] = new(Shade(colour.Red, grain), Shade(colour.Green, grain), Shade(colour.Blue, grain));
                }
            });
            bitmap.Pixels = pixels;
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();

            static byte Shade(byte value, float factor) => (byte)Math.Clamp(value * factor, 0, 255);
        }
    }

    private static string Xml(List<Mesh> meshes)
    {
        var text = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        string N(float v) => v.ToString("0.###", c);
        text.Append("<?xml version='1.0' encoding='iso-8859-1'?>\n");
        text.Append("<i3D name=\"hintergrund\" version=\"1.6\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"http://i3d.giants.ch/schema/i3d-1.6.xsd\">\n");
        text.Append("  <Asset>\n    <Export program=\"PDA Studio\" version=\"1\"/>\n  </Asset>\n");
        text.Append("  <Files>\n    <File fileId=\"1\" filename=\"hintergrund.png\" relativePath=\"true\"/>\n  </Files>\n");
        text.Append("  <Materials>\n");
        text.Append("    <Material name=\"hintergrund_boden\" materialId=\"1\" diffuseColor=\"1 1 1 1\" specularColor=\"0 0 0\">\n      <Texture fileId=\"1\"/>\n    </Material>\n");
        text.Append("    <Material name=\"hintergrund_baum\" materialId=\"2\" diffuseColor=\"0.035 0.068 0.022 1\" specularColor=\"0 0 0\"/>\n");
        text.Append("  </Materials>\n  <Shapes>\n");
        for (int m = 0; m < meshes.Count; m++)
        {
            var mesh = meshes[m];
            var min = mesh.Vertices.Aggregate(new Vector3(float.MaxValue), (a, v) => Vector3.Min(a, v.P));
            var max = mesh.Vertices.Aggregate(new Vector3(float.MinValue), (a, v) => Vector3.Max(a, v.P));
            var centre = (min + max) / 2;
            float radius = Vector3.Distance(centre, max);
            text.Append(c, $"    <IndexedTriangleSet name=\"{mesh.Name}\" shapeId=\"{m + 1}\" bvCenter=\"{N(centre.X)} {N(centre.Y)} {N(centre.Z)}\" bvRadius=\"{N(radius)}\">\n");
            text.Append(c, $"      <Vertices count=\"{mesh.Vertices.Count}\" normal=\"true\" uv0=\"true\">\n");
            foreach (var (p, n, t) in mesh.Vertices)
                text.Append(c, $"        <v p=\"{N(p.X)} {N(p.Y)} {N(p.Z)}\" n=\"{N(n.X)} {N(n.Y)} {N(n.Z)}\" t0=\"{t.X.ToString("0.#####", c)} {t.Y.ToString("0.#####", c)}\"/>\n");
            text.Append(c, $"      </Vertices>\n      <Triangles count=\"{mesh.Triangles.Count}\">\n");
            foreach (var (a, b, d) in mesh.Triangles) text.Append(c, $"        <t vi=\"{a} {b} {d}\"/>\n");
            text.Append(c, $"      </Triangles>\n      <Subsets count=\"1\">\n        <Subset firstVertex=\"0\" numVertices=\"{mesh.Vertices.Count}\" firstIndex=\"0\" numIndices=\"{mesh.Triangles.Count * 3}\"/>\n      </Subsets>\n");
            text.Append("    </IndexedTriangleSet>\n");
        }
        text.Append("  </Shapes>\n  <Scene>\n    <TransformGroup name=\"hintergrund\" nodeId=\"1\">\n");
        for (int m = 0; m < meshes.Count; m++)
            text.Append(c, $"      <Shape name=\"{meshes[m].Name}\" shapeId=\"{m + 1}\" nodeId=\"{m + 2}\" castsShadows=\"false\" receiveShadows=\"false\" materialIds=\"{meshes[m].Material}\"/>\n");
        text.Append("    </TransformGroup>\n  </Scene>\n</i3D>\n");
        return text.ToString();
    }
}
