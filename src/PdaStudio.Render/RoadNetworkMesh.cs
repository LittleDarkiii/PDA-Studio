using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>
/// Turns roads into a flat surface that lies on the height model, cut into tiles. Between junctions every road is a
/// plain strip. A junction is one surface of its own: the union of the roads that meet there, with rounded corners,
/// so that the dark edge of a road runs around the junction and never across it. Asphalt lies before field tracks:
/// a track ends at the edge of the asphalt and widens into it.
/// </summary>
public static class RoadNetworkMesh
{
    public const float TileSize = 256;
    private const float Step = 2;
    private const float Fillet = 6;         // how far a rounded corner reaches along the edges
    private const float Block = 4;          // side of the squares that are either junction or plain strip
    private const int Fine = 4;             // a junction square is made of Fine x Fine small ones

    /// <summary>One vertex in the road's own terms: distance along it and offset from its middle (both metres).</summary>
    public readonly record struct Corner(Vector3 Position, float Along, float Across, float Width);

    public sealed record Tile(int X, int Z)
    {
        public Vector3 Centre => new((X + 0.5f) * TileSize, 0, (Z + 0.5f) * TileSize);
        public List<Corner> Vertices { get; } = [];
        public List<int> Indices { get; } = [];
        internal Dictionary<(int Road, int X, int Z), int> Known { get; } = [];
    }

    private readonly record struct Point(Vector2 P, float Along, float Across);

    /// <param name="Round">Whether the two ends are rounded: only where another road ends in the same spot.</param>
    private sealed record Lane(Road Road, List<Vector2> Line, float[] Along, Vector2[] Side, float Half, bool Track, (bool Start, bool End) Round);

    /// <summary>The tiles of the surface that belongs to roads <paramref name="wanted"/> picks.</summary>
    public static List<Tile> Build(IReadOnlyList<Road> roads, IReadOnlyList<Bridge> bridges, Terrain terrain, Func<Road, bool> wanted)
    {
        var lines = Joined(roads).Select(road => (Road: road, Line: Smooth(road.Points))).Where(r => r.Line.Count > 1).ToList();
        TrimOverhangs(lines.Select(l => (l.Line, l.Road.Width / 2)).ToList());
        bool Meets(int self, Vector2 end) => Enumerable.Range(0, lines.Count).Any(o => o != self
            && (Vector2.Distance(end, lines[o].Line[0]) < 1.5f || Vector2.Distance(end, lines[o].Line[^1]) < 1.5f));
        var lanes = lines.Select((l, i) => LaneOf(l.Road, l.Line, (Meets(i, l.Line[0]), Meets(i, l.Line[^1])))).ToList();
        bool asphalt = lanes.Any(l => !l.Track && wanted(l.Road)), tracks = lanes.Any(l => l.Track && wanted(l.Road));

        var junctions = Junctions(lanes);
        var tiles = new Dictionary<(int, int), Tile>();
        for (int i = 0; i < lanes.Count; i++)
            if (wanted(lanes[i].Road)) Strip(lanes[i], i, terrain, bridges, junctions.Keys, tiles);
        foreach (var (square, near) in junctions)
            Junction(square, near, lanes, asphalt, tracks, terrain, bridges, tiles);
        return [.. tiles.Values.Where(t => t.Indices.Count > 0).OrderBy(t => t.Z).ThenBy(t => t.X)];
    }

    private static Lane LaneOf(Road road, List<Vector2> line, (bool, bool) round)
    {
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
        if (ring) round = (true, true);
        return new Lane(road, line, along, side, road.Width / 2, road.Kind == RoadKind.Track, round);
    }

    /// <summary>
    /// The squares in which two roads come near each other, each with the segments around it. Outside them no two
    /// roads overlap or take part in each other's corners.
    /// </summary>
    private static Dictionary<(int X, int Z), List<(int Lane, int Segment)>> Junctions(List<Lane> lanes)
    {
        const float reach = Fillet + 3;
        var around = new Dictionary<(int, int), List<(int Lane, int Segment)>>();
        for (int l = 0; l < lanes.Count; l++)
        {
            var (line, half) = (lanes[l].Line, lanes[l].Half);
            for (int i = 0; i + 1 < line.Count; i++)
            {
                Vector2 a = line[i], b = line[i + 1];
                float wide = half + reach;
                for (int x = Square(MathF.Min(a.X, b.X) - wide); x <= Square(MathF.Max(a.X, b.X) + wide); x++)
                for (int z = Square(MathF.Min(a.Y, b.Y) - wide); z <= Square(MathF.Max(a.Y, b.Y) + wide); z++)
                {
                    if (Distance(new Vector2(x + 0.5f, z + 0.5f) * Block, a, b) >= wide) continue;
                    (around.TryGetValue((x, z), out var list) ? list : around[(x, z)] = []).Add((l, i));
                }
            }
        }
        return around.Where(s => s.Value.Any(e => e.Lane != s.Value[0].Lane)).ToDictionary(s => s.Key, s => s.Value);
    }

    private static int Square(float m) => (int)MathF.Floor(m / Block);

    private static float Distance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>How far a point is outside every bridge and its margin; negative under one.</summary>
    private static float Over(IReadOnlyList<Bridge> bridges, Vector2 p)
    {
        float best = 1000;
        foreach (var bridge in bridges)
        {
            var ab = bridge.To - bridge.From;
            float length = MathF.Max(ab.Length(), 1e-3f);
            var way = ab / length;
            float u = Vector2.Dot(p - bridge.From, way), v = MathF.Abs(Vector2.Dot(p - bridge.From, new Vector2(-way.Y, way.X)));
            // a bridge ends flat
            best = MathF.Min(best, MathF.Max(MathF.Max(-u, u - length), v - bridge.Width / 2 - 1));
        }
        return best;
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

    /// <summary>A road that runs a few metres past the road it meets is cut back to the meeting point.</summary>
    private static void TrimOverhangs(List<(List<Vector2> Line, float Half)> roads)
    {
        var whole = roads.Select(r => r.Line.ToArray()).ToArray();
        for (int i = 0; i < roads.Count; i++)
        {
            var line = roads[i].Line;
            if (IsRing(line)) continue;
            foreach (bool start in new[] { true, false })
            {
                if (start) line.Reverse();
                // from the end inwards: the first crossing within reach
                float past = 0;
                for (int k = line.Count - 2; k >= 0; k--)
                {
                    Vector2 a = line[k], b = line[k + 1];
                    Vector2? cut = null;
                    for (int o = 0; o < roads.Count && cut is null; o++)
                    {
                        if (o == i) continue;
                        float reach = roads[o].Half + 5;
                        if (past > reach) continue;
                        for (int n = 0; n + 1 < whole[o].Length && cut is null; n++)
                            if (Crossing(a, b, whole[o][n], whole[o][n + 1]) is { } at && past + Vector2.Distance(at, b) <= reach) cut = at;
                    }
                    if (cut is { } to)
                    {
                        if (k == 0 && Vector2.Distance(a, to) < 1) break;      // nothing would be left
                        line.RemoveRange(k + 1, line.Count - k - 1);
                        if (Vector2.Distance(line[^1], to) > 0.05f) line.Add(to);
                        break;
                    }
                    past += Vector2.Distance(a, b);
                    if (past > 12) break;
                }
                if (start) line.Reverse();
            }
        }
    }

    private static Vector2? Crossing(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        Vector2 ab = b - a, cd = d - c;
        float cross = ab.X * cd.Y - ab.Y * cd.X;
        if (MathF.Abs(cross) < 1e-6f) return null;
        float t = ((c.X - a.X) * cd.Y - (c.Y - a.Y) * cd.X) / cross, u = ((c.X - a.X) * ab.Y - (c.Y - a.Y) * ab.X) / cross;
        // with a little slack: two roads often have a point in the very same spot
        return t is >= -0.001f and <= 1.001f && u is >= -0.001f and <= 1.001f ? a + ab * t : null;
    }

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

    /// <summary>The plain strip of a road: everything of it that is not in a junction square.</summary>
    private static void Strip(Lane lane, int index, Terrain terrain, IReadOnlyList<Bridge> bridges,
                              IReadOnlyCollection<(int, int)> junctions, Dictionary<(int, int), Tile> tiles)
    {
        var (line, along, side, half) = (lane.Line, lane.Along, lane.Side, lane.Half);
        float width = lane.Road.Width;
        int columns = Math.Max(2, (int)MathF.Ceiling(width / Step));        // strips across
        var taken = junctions as ICollection<(int, int)> ?? [.. junctions];

        for (int i = 0; i + 1 < line.Count; i++)
        {
            if (along[i + 1] - along[i] < 1e-4f) continue;
            for (int c = 0; c < columns; c++)
            {
                float left = -half + width * c / columns, right = -half + width * (c + 1) / columns;
                Point At(int row, float across) => new(line[row] + side[row] * across, along[row], across);
                List<Point> square = [At(i, left), At(i + 1, left), At(i + 1, right), At(i, right)];
                if (bridges.Count > 0) square = Clip(square, p => Over(bridges, p.P));
                if (square.Count < 3) continue;

                int x0 = Square(square.Min(p => p.P.X)), x1 = Square(square.Max(p => p.P.X));
                int z0 = Square(square.Min(p => p.P.Y)), z1 = Square(square.Max(p => p.P.Y));
                bool touches = false;
                for (int x = x0; x <= x1 && !touches; x++)
                for (int z = z0; z <= z1 && !touches; z++) touches = taken.Contains((x, z));
                if (!touches) { Add(square, index, width, terrain, tiles); continue; }

                for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (taken.Contains((x, z))) continue;
                    var part = Clip(square, p => p.P.X - x * Block);
                    part = Clip(part, p => (x + 1) * Block - p.P.X);
                    part = Clip(part, p => p.P.Y - z * Block);
                    part = Clip(part, p => (z + 1) * Block - p.P.Y);
                    Add(part, index, width, terrain, tiles);
                }
            }
        }
    }

    /// <summary>The part of a polygon where <paramref name="inside"/> is not negative.</summary>
    private static List<Point> Clip(List<Point> shape, Func<Point, float> inside)
    {
        var result = new List<Point>(shape.Count + 2);
        for (int k = 0; k < shape.Count; k++)
        {
            Point a = shape[k], b = shape[(k + 1) % shape.Count];
            float va = inside(a), vb = inside(b);
            if (va >= 0) result.Add(a);
            if (va >= 0 == vb >= 0) continue;
            float t = va / (va - vb);
            result.Add(new Point(Vector2.Lerp(a.P, b.P, t), float.Lerp(a.Along, b.Along, t), float.Lerp(a.Across, b.Across, t)));
        }
        return result;
    }

    /// <summary>
    /// The union of two outlines with the corner between them rounded. <c>Out</c> points straight away from the
    /// outline: where both point the same way the edges simply run into each other and nothing is added.
    /// </summary>
    private static (float Value, Vector2 Out) Union((float Value, Vector2 Out) a, (float Value, Vector2 Out) b)
    {
        var nearer = a.Value <= b.Value ? a : b;
        float dot = Vector2.Dot(a.Out, b.Out), reach = Fillet * MathF.Sqrt(MathF.Max(0, 1 - dot * dot));
        if (reach < 0.01f) return nearer;
        float h = MathF.Max(reach - MathF.Abs(a.Value - b.Value), 0) / reach;
        return (nearer.Value - h * h * reach / 4, nearer.Out);
    }

    /// <summary>
    /// One junction square: the small squares are cut along the rounded outline of all roads around. How far a point
    /// lies inside the outline says where on the road's texture it is, so the edge of the texture follows the outline.
    /// </summary>
    private static void Junction((int X, int Z) square, List<(int Lane, int Segment)> near, List<Lane> lanes, bool asphalt, bool tracks,
                                 Terrain terrain, IReadOnlyList<Bridge> bridges, Dictionary<(int, int), Tile> tiles)
    {
        var groups = near.GroupBy(n => n.Lane).Select(g => (Lane: g.Key, Segments: g.Select(n => n.Segment).ToArray())).ToArray();
        bool anyAsphalt = groups.Any(g => !lanes[g.Lane].Track), anyTrack = groups.Any(g => lanes[g.Lane].Track);

        // the nearest point of one road
        (float Distance, int Segment, float T) Closest(int lane, int[] segments, Vector2 p)
        {
            (float Distance, int Segment, float T) best = (float.MaxValue, segments[0], 0);
            var line = lanes[lane].Line;
            foreach (int i in segments)
            {
                Vector2 a = line[i], ab = line[i + 1] - a;
                float t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
                float d = Vector2.Distance(p, a + ab * t);
                if (d < best.Distance) best = (d, i, t);
            }
            return best;
        }

        // how far outside one road a point is, and which way is out
        (float Value, Vector2 Out) Outline(int lane, int[] segments, Vector2 p)
        {
            var (distance, i, t) = Closest(lane, segments, p);
            var l = lanes[lane];
            Vector2 a = l.Line[i], b = l.Line[i + 1], way = Vector2.Normalize(b - a);
            bool atStart = i == 0 && t <= 0 && !l.Round.Start, atEnd = i == l.Line.Count - 2 && t >= 1 && !l.Round.End;
            if (atStart || atEnd)
            {
                // a flat end, as a strip has it
                var outward = atStart ? -way : way;
                var from = p - (atStart ? a : b);
                float beyond = Vector2.Dot(from, outward), side = Vector2.Dot(from, l.Side[i]);
                float wide = MathF.Abs(side) - l.Half;
                var sideways = l.Side[i] * MathF.Sign(side);
                if (beyond > 0 && wide > 0)
                {
                    // past the corner of the end
                    var both = new Vector2(beyond, wide);
                    return (both.Length(), Vector2.Normalize(outward * beyond + sideways * wide));
                }
                return beyond > wide ? (beyond, outward) : (wide, sideways);
            }
            var on = Vector2.Lerp(a, b, t);
            return (distance - l.Half, distance > 1e-3f ? (p - on) / distance : l.Side[i]);
        }

        const int n = Fine + 1;
        var all = new float[n * n];
        var sealed_ = new float[n * n];
        float step = Block / Fine;
        Vector2 Where(int x, int z) => new(square.X * Block + x * step, square.Z * Block + z * step);
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            (float Value, Vector2 Out) every = (1000, Vector2.Zero), hard = (1000, Vector2.Zero);
            foreach (var (lane, segments) in groups)
            {
                var d = Outline(lane, segments, Where(x, z));
                every = Union(every, d);
                if (!lanes[lane].Track) hard = Union(hard, d);
            }
            (all[z * n + x], sealed_[z * n + x]) = (every.Value, hard.Value);
        }

        for (int z = 0; z < Fine; z++)
        for (int x = 0; x < Fine; x++)
            foreach (bool track in new[] { false, true })
            {
                if (track ? !(tracks && anyTrack) : !(asphalt && anyAsphalt)) continue;
                // two triangles, so that the outline is a straight cut in each
                foreach (var triangle in new[] { new[] { (x, z), (x + 1, z), (x + 1, z + 1) }, new[] { (x, z), (x + 1, z + 1), (x, z + 1) } })
                {
                    // here Along carries the outline value, Across the value for the asphalt
                    var shape = triangle.Select(c => new Point(Where(c.Item1, c.Item2), all[c.Item2 * n + c.Item1], sealed_[c.Item2 * n + c.Item1])).ToList();
                    shape = track ? Clip(Clip(shape, p => -p.Along), p => p.Across) : Clip(shape, p => -p.Across);
                    if (bridges.Count > 0) shape = Clip(shape, p => Over(bridges, p.P));
                    if (shape.Count < 3) continue;

                    // the road whose texture this piece carries: the one it lies deepest in
                    var middle = shape.Aggregate(Vector2.Zero, (sum, p) => sum + p.P) / shape.Count;
                    var owner = groups.Where(g => lanes[g.Lane].Track == track)
                        .MinBy(g => Closest(g.Lane, g.Segments, middle).Distance - lanes[g.Lane].Half);
                    var lane = lanes[owner.Lane];
                    for (int k = 0; k < shape.Count; k++)
                    {
                        var (_, segment, t) = Closest(owner.Lane, owner.Segments, shape[k].P);
                        var on = Vector2.Lerp(lane.Line[segment], lane.Line[segment + 1], t);
                        float sign = Vector2.Dot(shape[k].P - on, lane.Side[segment]) < 0 ? -1 : 1;
                        float depth = Math.Clamp(-shape[k].Along, 0, lane.Half);
                        shape[k] = new Point(shape[k].P, float.Lerp(lane.Along[segment], lane.Along[segment + 1], t), sign * (lane.Half - depth));
                    }
                    Add(shape, owner.Lane, lane.Road.Width, terrain, tiles);
                }
            }
    }

    /// <summary>Puts a convex piece into the tile it lies in, all faces looking up.</summary>
    private static void Add(List<Point> shape, int road, float width, Terrain terrain, Dictionary<(int, int), Tile> tiles)
    {
        if (shape.Count < 3) return;
        var centre = shape.Aggregate(Vector2.Zero, (sum, p) => sum + p.P) / shape.Count;
        var key = ((int)MathF.Floor(centre.X / TileSize), (int)MathF.Floor(centre.Y / TileSize));
        if (!tiles.TryGetValue(key, out var tile)) tiles[key] = tile = new Tile(key.Item1, key.Item2);

        int Vertex(Point q)
        {
            var id = (road, (int)MathF.Round(q.P.X * 100), (int)MathF.Round(q.P.Y * 100));
            if (tile.Known.TryGetValue(id, out var known)) return known;
            tile.Vertices.Add(new Corner(new Vector3(q.P.X, terrain.At(q.P.X, q.P.Y), q.P.Y), q.Along, q.Across, width));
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
