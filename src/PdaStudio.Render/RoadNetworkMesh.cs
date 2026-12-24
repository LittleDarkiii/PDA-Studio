using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>
/// Turns roads into flat strips that lie on the height model, cut into tiles. Where two roads meet, the one of
/// lower rank ends exactly at the edge of the other, so that no two surfaces lie on top of each other.
/// Ranks: roundabouts, main roads, streets, tracks; among equals the one listed first.
/// </summary>
public static class RoadNetworkMesh
{
    public const float TileSize = 256;
    private const float Step = 2;

    /// <summary>One vertex in the road's own terms: distance along it and offset from its middle (both metres).</summary>
    public readonly record struct Corner(Vector3 Position, float Along, float Across, float Width);

    public sealed record Tile(int X, int Z)
    {
        public Vector3 Centre => new((X + 0.5f) * TileSize, 0, (Z + 0.5f) * TileSize);
        public List<Corner> Vertices { get; } = [];
        public List<int> Indices { get; } = [];
        internal Dictionary<(int Road, int Along, int Across), int> Known { get; } = [];
    }

    private readonly record struct Cut(Vector2 A, Vector2 B, float Half, int Rank, bool First, bool Last);

    /// <summary>The tiles of all roads that <paramref name="wanted"/> picks; the others still cut into them.</summary>
    public static List<Tile> Build(IReadOnlyList<Road> roads, IReadOnlyList<Bridge> bridges, Terrain terrain, Func<Road, bool> wanted)
    {
        var order = Joined(roads).Select((road, i) => (Road: road, Line: Smooth(road.Points), Index: i))
            .Where(r => r.Line.Count > 1)
            .OrderBy(r => IsRing(r.Line) ? 0 : 1 + (int)r.Road.Kind).ThenBy(r => r.Index).ToList();

        CloseCorners(order.Select(o => (o.Line, o.Road.Width / 2)).ToList());

        var cells = new Dictionary<(int, int), List<Cut>>();
        void Block(Vector2 a, Vector2 b, float half, int rank, bool first, bool last)
        {
            var cut = new Cut(a, b, half, rank, first, last);
            for (int x = Cell(MathF.Min(a.X, b.X) - half); x <= Cell(MathF.Max(a.X, b.X) + half); x++)
            for (int z = Cell(MathF.Min(a.Y, b.Y) - half); z <= Cell(MathF.Max(a.Y, b.Y) + half); z++)
                (cells.TryGetValue((x, z), out var list) ? list : cells[(x, z)] = []).Add(cut);
        }
        for (int rank = 0; rank < order.Count; rank++)
        {
            var line = order[rank].Line;
            for (int i = 0; i + 1 < line.Count; i++)
                Block(line[i], line[i + 1], order[rank].Road.Width / 2, rank, i == 0, i + 2 == line.Count);
        }
        // bridges are not built yet: no road surface is laid into the water under them
        foreach (var bridge in bridges) Block(bridge.From, bridge.To, bridge.Width / 2 + 1, -1, true, true);

        bool Covered(Vector2 p, int rank)
        {
            if (!cells.TryGetValue((Cell(p.X), Cell(p.Y)), out var list)) return false;
            foreach (var cut in list)
            {
                if (cut.Rank >= rank) continue;
                var ab = cut.B - cut.A;
                float t = Vector2.Dot(p - cut.A, ab) / MathF.Max(ab.LengthSquared(), 1e-6f);
                // flat at the ends of a road, round at its bends
                if (t < 0 && cut.First || t > 1 && cut.Last) continue;
                if (Vector2.Distance(p, cut.A + ab * Math.Clamp(t, 0, 1)) < cut.Half - 0.05f) return true;
            }
            return false;
        }

        var tiles = new Dictionary<(int, int), Tile>();
        for (int rank = 0; rank < order.Count; rank++)
        {
            var (road, line, index) = order[rank];
            if (wanted(road)) Strip(road, line, index, rank, terrain, Covered, tiles);
        }
        return [.. tiles.Values.Where(t => t.Indices.Count > 0).OrderBy(t => t.Z).ThenBy(t => t.X)];
    }

    /// <summary>
    /// Two pieces of the same kind and width that meet end to end without turning sharply are one road, so that
    /// the bend between them is a curve and not two ends.
    /// </summary>
    private static List<Road> Joined(IReadOnlyList<Road> roads)
    {
        var all = roads.Where(r => r.Points.Length > 1).ToList();
        for (int i = 0; i < all.Count; i++)
        {
            for (int j = i + 1; j < all.Count; j++)
            {
                Road a = all[i], b = all[j];
                if (a.Kind != b.Kind || a.Width != b.Width || IsRing([.. a.Points]) || IsRing([.. b.Points])) continue;
                Vector2[]? joined = null;
                foreach (var (first, second) in new[]
                         {
                             (a.Points, b.Points), (a.Points, b.Points.Reverse().ToArray()),
                             (b.Points, a.Points), (b.Points.Reverse().ToArray(), a.Points),
                         })
                {
                    if (Vector2.Distance(first[^1], second[0]) >= 0.5f) continue;
                    var into = Vector2.Normalize(first[^1] - first[^2]);
                    var onward = Vector2.Normalize(second[1] - second[0]);
                    if (Vector2.Dot(into, onward) < 0.4f) continue;       // more than about 65 degrees: a junction
                    joined = [.. first, .. second.Skip(1)];
                    break;
                }
                if (joined is null) continue;
                all[i] = a with { Points = joined };
                all.RemoveAt(j);
                j = i;          // the longer road may take on further pieces
            }
        }
        return all;
    }

    /// <summary>
    /// Where roads end in the same spot, the one of higher rank is carried on by half the other's width, which
    /// fills the notch at the outer corner; the other one is cut off at its edge like at any junction.
    /// </summary>
    private static void CloseCorners(List<(List<Vector2> Line, float Half)> roads)
    {
        var ends = roads.Select(r => (Start: r.Line[0], End: r.Line[^1])).ToList();
        for (int i = 0; i < roads.Count; i++)
        {
            var line = roads[i].Line;
            if (IsRing(line)) continue;
            foreach (bool start in new[] { true, false })
            {
                var end = start ? ends[i].Start : ends[i].End;
                float reach = 0;
                for (int j = i + 1; j < roads.Count; j++)
                    if (Vector2.Distance(end, ends[j].Start) < 1.5f || Vector2.Distance(end, ends[j].End) < 1.5f)
                        reach = MathF.Max(reach, roads[j].Half);
                if (reach == 0) continue;
                var inner = start ? line[1] : line[^2];
                var outward = Vector2.Normalize(end - inner);
                int steps = (int)MathF.Ceiling(reach / Step);
                for (int k = 1; k <= steps; k++)
                    line.Insert(start ? 0 : line.Count, end + outward * (reach * k / steps));
            }
        }
    }

    private static int Cell(float m) => (int)MathF.Floor(m / 16);

    private static bool IsRing(List<Vector2> line) => line.Count > 3 && Vector2.Distance(line[0], line[^1]) < 0.5f;

    /// <summary>A curve through the road's points, sampled every two metres.</summary>
    private static List<Vector2> Smooth(Vector2[] points)
    {
        var line = new List<Vector2>();
        if (points.Length < 2) return line;
        bool ring = points.Length > 3 && Vector2.Distance(points[0], points[^1]) < 0.5f;
        line.Add(points[0]);
        for (int i = 0; i + 1 < points.Length; i++)
        {
            Vector2 p1 = points[i], p2 = points[i + 1];
            var p0 = i > 0 ? points[i - 1] : ring ? points[^2] : 2 * p1 - p2;
            var p3 = i + 2 < points.Length ? points[i + 2] : ring ? points[1] : 2 * p2 - p1;
            float length = Vector2.Distance(p1, p2);
            if (length < 0.05f) continue;
            int steps = Math.Max(1, (int)MathF.Ceiling(length / Step));
            for (int k = 1; k <= steps; k++)
            {
                float t = k / (float)steps;
                line.Add(0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t));
            }
        }
        return line;
    }

    private static void Strip(Road road, List<Vector2> line, int index, int rank, Terrain terrain,
                              Func<Vector2, int, bool> covered, Dictionary<(int, int), Tile> tiles)
    {
        float width = road.Width, half = width / 2;
        int columns = Math.Max(2, (int)MathF.Ceiling(width / Step));        // strips across
        bool ring = IsRing(line);

        var along = new float[line.Count];
        var side = new Vector2[line.Count];
        for (int i = 0; i < line.Count; i++)
        {
            if (i > 0) along[i] = along[i - 1] + Vector2.Distance(line[i - 1], line[i]);
            var before = i > 0 ? line[i - 1] : ring ? line[^2] : line[i];
            var after = i + 1 < line.Count ? line[i + 1] : ring ? line[1] : line[i];
            var direction = after - before;
            direction = direction.LengthSquared() > 1e-8f ? Vector2.Normalize(direction) : Vector2.UnitY;
            side[i] = new Vector2(direction.Y, -direction.X);
        }

        // a point of row i .. i+1, given as fraction of the row and offset across
        Vector2 At(int i, float f, float across) =>
            Vector2.Lerp(line[i], line[i + 1], f) + Vector2.Normalize(Vector2.Lerp(side[i], side[i + 1], f)) * across;

        var shape = new List<Vector2>(8);       // (fraction, across) of the visible part of one square
        for (int i = 0; i + 1 < line.Count; i++)
        {
            if (along[i + 1] - along[i] < 1e-4f) continue;
            for (int c = 0; c < columns; c++)
            {
                float left = -half + width * c / columns, right = -half + width * (c + 1) / columns;
                ReadOnlySpan<Vector2> square = [new(0, left), new(1, left), new(1, right), new(0, right)];
                shape.Clear();
                for (int k = 0; k < 4; k++)
                {
                    Vector2 a = square[k], b = square[(k + 1) % 4];
                    bool hidden = covered(At(i, a.X, a.Y), rank), next = covered(At(i, b.X, b.Y), rank);
                    if (!hidden) shape.Add(a);
                    if (hidden == next) continue;
                    // where this edge enters the other road
                    Vector2 open = hidden ? b : a, shut = hidden ? a : b;
                    for (int n = 0; n < 8; n++)
                    {
                        var middle = (open + shut) / 2;
                        if (covered(At(i, middle.X, middle.Y), rank)) shut = middle;
                        else open = middle;
                    }
                    shape.Add(open);
                }
                if (shape.Count < 3) continue;

                var centre = At(i, 0.5f, (left + right) / 2);
                var key = ((int)MathF.Floor(centre.X / TileSize), (int)MathF.Floor(centre.Y / TileSize));
                if (!tiles.TryGetValue(key, out var tile)) tiles[key] = tile = new Tile(key.Item1, key.Item2);

                int Vertex(Vector2 q)
                {
                    float s = along[i] + (along[i + 1] - along[i]) * q.X;
                    var id = (index, (int)MathF.Round(s * 100), (int)MathF.Round(q.Y * 100));
                    if (tile.Known.TryGetValue(id, out var known)) return known;
                    var p = At(i, q.X, q.Y);
                    tile.Vertices.Add(new Corner(new Vector3(p.X, terrain.At(p.X, p.Y), p.Y), s, q.Y, width));
                    return tile.Known[id] = tile.Vertices.Count - 1;
                }

                int first = Vertex(shape[0]);
                for (int k = 1; k + 1 < shape.Count; k++)
                {
                    int b = Vertex(shape[k]), d = Vertex(shape[k + 1]);
                    var normal = Vector3.Cross(tile.Vertices[b].Position - tile.Vertices[first].Position,
                                               tile.Vertices[d].Position - tile.Vertices[first].Position);
                    if (first == b || first == d || b == d || MathF.Abs(normal.Y) < 1e-4f) continue;
                    tile.Indices.Add(first);
                    tile.Indices.Add(normal.Y > 0 ? b : d);
                    tile.Indices.Add(normal.Y > 0 ? d : b);
                }
            }
        }
    }
}
