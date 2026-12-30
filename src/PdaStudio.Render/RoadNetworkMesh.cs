using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>
/// Turns roads into one flat surface at height 0, cut into tiles; the user lays it on the terrain. Between junctions every road is a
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
        /// <summary>For each triangle the road whose texture it carries.</summary>
        internal List<int> Owners { get; } = [];
        internal Dictionary<(int Road, int X, int Z), int> Known { get; } = [];
    }

    private readonly record struct Point(Vector2 P, float Along, float Across);

    /// <param name="Round">Whether the two ends are rounded: only where another road ends in the same spot.</param>
    private sealed record Lane(Road Road, List<Vector2> Line, float[] Along, Vector2[] Side, float Half, bool Track, (bool Start, bool End) Round)
    {
        /// <summary>Where this asphalt ends and a track goes on.</summary>
        public List<Vector2> Handovers { get; } = [];
    }

    /// <summary>The tiles of the surface that belongs to roads <paramref name="wanted"/> picks.</summary>
    public static List<Tile> Build(IReadOnlyList<Road> roads, IReadOnlyList<Bridge> bridges, Func<Road, bool> wanted, bool? gravel = null)
    {
        var lines = Lines(roads);
        bool Meets(int self, Vector2 end) => Enumerable.Range(0, lines.Count).Any(o => o != self
            && (Vector2.Distance(end, lines[o].Line[0]) < 1.5f || Vector2.Distance(end, lines[o].Line[^1]) < 1.5f));
        // where asphalt ends and only tracks go on from there, it ends straight: a round end would bulge into the track
        bool Handover(int self, bool start)
        {
            var line = lines[self].Line;
            var end = start ? line[0] : line[^1];
            var outward = Vector2.Normalize(end - line[start ? Math.Min(2, line.Count - 1) : Math.Max(0, line.Count - 3)]);
            bool onward = false;
            for (int o = 0; o < lines.Count; o++)
            {
                if (o == self) continue;
                var other = lines[o].Line;
                bool first = Vector2.Distance(end, other[0]) < 1.5f;
                if (!first && Vector2.Distance(end, other[^1]) >= 1.5f) continue;
                if (lines[o].Road.Kind != RoadKind.Track) return false;
                var away = Vector2.Normalize(other[first ? Math.Min(2, other.Count - 1) : Math.Max(0, other.Count - 3)] - end);
                onward |= Vector2.Dot(outward, away) > 0.7f;
            }
            return onward;
        }
        bool Round(int i, bool start)
        {
            var end = start ? lines[i].Line[0] : lines[i].Line[^1];
            return Meets(i, end) && !(lines[i].Road.Kind != RoadKind.Track && Handover(i, start));
        }
        var lanes = lines.Select((l, i) => LaneOf(l.Road, l.Line, (Round(i, true), Round(i, false)))).ToList();
        for (int i = 0; i < lanes.Count; i++)
            if (!lanes[i].Track)
                foreach (bool start in new[] { true, false })
                    if (Handover(i, start)) lanes[i].Handovers.Add(start ? lines[i].Line[0] : lines[i].Line[^1]);
        bool asphalt = lanes.Any(l => !l.Track && wanted(l.Road)), tracks = lanes.Any(l => l.Track && wanted(l.Road));

        var stops = lanes.Select((_, i) => Stops(lanes, i)).ToList();
        var junctions = Junctions(lanes);
        var tiles = new Dictionary<(int, int), Tile>();
        for (int i = 0; i < lanes.Count; i++)
            if (wanted(lanes[i].Road)) Strip(lanes[i], i, bridges, junctions.Keys, tiles);
        foreach (var (square, near) in junctions)
            Junction(square, near, lanes, stops, asphalt, tracks, bridges, tiles);
        // one surface was built; gravelled and earth tracks are then told apart triangle by triangle
        if (gravel is { } kept)
            foreach (var tile in tiles.Values) Keep(tile, road => lanes[road].Road.Gravel == kept);
        return [.. tiles.Values.Where(t => t.Indices.Count > 0).OrderBy(t => t.Z).ThenBy(t => t.X)];
    }

    private static void Keep(Tile tile, Func<int, bool> road)
    {
        var vertices = tile.Vertices.ToList();
        var indices = tile.Indices.ToList();
        var moved = new Dictionary<int, int>();
        tile.Vertices.Clear();
        tile.Indices.Clear();
        for (int t = 0; t < tile.Owners.Count; t++)
        {
            if (!road(tile.Owners[t])) continue;
            for (int k = 0; k < 3; k++)
            {
                int old = indices[t * 3 + k];
                if (!moved.TryGetValue(old, out var at)) { moved[old] = at = tile.Vertices.Count; tile.Vertices.Add(vertices[old]); }
                tile.Indices.Add(at);
            }
        }
    }

    /// <summary>The roads as they are built: joined, rounded and with their ends tidied.</summary>
    internal static List<(Road Road, List<Vector2> Line)> Lines(IReadOnlyList<Road> roads)
    {
        var lines = Joined(Met([.. roads.Select(Unfolded)])).Select(road => (Road: road, Line: Smooth(road.Points))).Where(r => r.Line.Count > 1).ToList();
        Even(lines);
        TrimOverhangs(lines.Select(l => (l.Line, l.Road.Width / 2)).ToList());
        foreach (var (_, line) in lines) Unstubbed(line);
        return lines;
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
    internal static float Over(IReadOnlyList<Bridge> bridges, Vector2 p)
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
        // straight continuations first, so that at a junction the way through is not taken for a bend
        foreach (float straight in new[] { 0.9f, -1f })
        for (int i = 0; i < all.Count; i++)
        {
            for (int j = i + 1; j < all.Count; j++)
            {
                Road a = all[i], b = all[j];
                if (a.Kind != b.Kind || a.Width != b.Width || a.Gravel != b.Gravel || IsRing([.. a.Points]) || IsRing([.. b.Points])) continue;
                Vector2[]? joined = null;
                foreach (var (first, second) in new[]
                         {
                             (a.Points, b.Points), (a.Points, b.Points.Reverse().ToArray()),
                             (b.Points, a.Points), (b.Points.Reverse().ToArray(), a.Points),
                         })
                {
                    if (Vector2.Distance(first[^1], second[0]) >= 0.5f) continue;
                    // the pavements must go on on the same side; a piece taken backwards has them swapped
                    var walk = b.Sidewalk;
                    if (walk is Sidewalk.Left or Sidewalk.Right && !ReferenceEquals(first, b.Points) && !ReferenceEquals(second, b.Points)) walk ^= Sidewalk.Both;
                    if (walk != a.Sidewalk) continue;
                    var into = Vector2.Normalize(first[^1] - first[^2]);
                    var onward = Vector2.Normalize(second[1] - second[0]);
                    // more than about 65 degrees is a junction, unless nothing else ends there: then it is a sharp bend
                    var meeting = first[^1];
                    bool third = all.Where((_, k) => k != i && k != j)
                        .Any(o => Vector2.Distance(o.Points[0], meeting) < 1.5f || Vector2.Distance(o.Points[^1], meeting) < 1.5f);
                    if (Vector2.Dot(into, onward) < MathF.Max(straight, third ? 0.4f : -0.5f)) continue;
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
    /// Without points at which a road turns back on itself: a strip along such a fold is twisted into a flat shard.
    /// </summary>
    private static Road Unfolded(Road road)
    {
        var points = road.Points.ToList();
        for (int i = 1; i + 1 < points.Count; i++)
        {
            Vector2 into = points[i] - points[i - 1], onward = points[i + 1] - points[i];
            bool same = onward.LengthSquared() < 0.09f && i + 2 < points.Count;
            if (!same && Vector2.Dot(into, onward) >= -0.5f * into.Length() * onward.Length()) continue;
            points.RemoveAt(i);
            i = Math.Max(0, i - 2);
        }
        return points.Count == road.Points.Length ? road : road with { Points = [.. points] };
    }

    /// <summary>Takes small zigzags out of field tracks. Ends stay, and so does every spot where a road joins.</summary>
    private static void Even(List<(Road Road, List<Vector2> Line)> lines)
    {
        var joints = lines.SelectMany((l, i) => new[] { (Road: i, At: l.Line[0]), (Road: i, At: l.Line[^1]) }).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            var (road, line) = lines[i];
            if (road.Kind != RoadKind.Track || IsRing(line)) continue;
            var held = line.Select(p => joints.Any(j => j.Road != i && Vector2.Distance(j.At, p) < 2.5f)).ToArray();
            for (int pass = 0; pass < 12; pass++)
            {
                var before = line.ToArray();
                for (int k = 1; k + 1 < line.Count; k++)
                    if (!held[k]) line[k] = (before[k - 1] + before[k] * 2 + before[k + 1]) / 4;
            }
        }
    }

    /// <summary>Whether a track goes on to both sides of a junction square.</summary>
    private static bool Runs(Lane lane, (float Distance, int Segment, float T) near)
    {
        float along = float.Lerp(lane.Along[near.Segment], lane.Along[near.Segment + 1], near.T);
        return near.Distance < lane.Half + Block && (IsRing(lane.Line) || (along > 5 && along < lane.Along[^1] - 5));
    }

    /// <summary>
    /// Field tracks whose ends lie a few metres apart are brought to one point: they would else run past each other
    /// and bulge the surface there.
    /// </summary>
    private static List<Road> Met(List<Road> roads)
    {
        const float apart = 5;
        var ends = new List<(int Road, bool Start, Vector2 At)>();
        for (int i = 0; i < roads.Count; i++)
        {
            var road = roads[i];
            if (road.Kind != RoadKind.Track || road.Points.Length < 2 || IsRing([.. road.Points])) continue;
            ends.Add((i, true, road.Points[0]));
            ends.Add((i, false, road.Points[^1]));
        }
        var group = Enumerable.Range(0, ends.Count).ToArray();
        int Of(int i) => group[i] == i ? i : group[i] = Of(group[i]);
        for (int i = 0; i < ends.Count; i++)
        for (int j = i + 1; j < ends.Count; j++)
            if (Vector2.Distance(ends[i].At, ends[j].At) < apart) group[Of(j)] = Of(i);

        var lines = roads.Select(r => r.Points.ToList()).ToList();
        var gone = new HashSet<int>();
        foreach (var cluster in Enumerable.Range(0, ends.Count).GroupBy(Of).Select(g => g.Select(i => ends[i]).ToList()))
        {
            var at = cluster.Aggregate(Vector2.Zero, (sum, e) => sum + e.At) / cluster.Count;
            if (cluster.All(e => Vector2.Distance(e.At, at) < 0.3f)) continue;
            // a piece with both ends here is nothing but the offset itself
            foreach (var twice in cluster.GroupBy(e => e.Road).Where(g => g.Count() > 1)) gone.Add(twice.Key);
            foreach (var (road, start, _) in cluster)
            {
                var line = lines[road];
                if (start) line.Reverse();
                while (line.Count > 2 && Vector2.Distance(line[^2], at) < apart) line.RemoveAt(line.Count - 2);
                line[^1] = at;
                if (start) line.Reverse();
            }
        }
        return [.. roads.Select((r, i) => (Road: r with { Points = [.. lines[i]] }, i)).Where(r => !gone.Contains(r.i)).Select(r => r.Road)];
    }

    /// <summary>Without tiny last pieces: one that points sideways would twist the end of the strip.</summary>
    private static void Unstubbed(List<Vector2> line)
    {
        for (int i = line.Count - 2; i > 0; i--)
            if (Vector2.Distance(line[i], line[i + 1]) < 0.8f) line.RemoveAt(i);
        if (line.Count > 2 && Vector2.Distance(line[0], line[1]) < 0.8f) line.RemoveAt(1);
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

    /// <summary>
    /// Where a road ends in the middle of another: the point, and the side of the other road it comes from. Beyond
    /// that road's middle the ending road does not count, or its end would push a bump out of the far edge.
    /// </summary>
    private static List<(Vector2 At, Vector2 From)> Stops(List<Lane> lanes, int self)
    {
        var stops = new List<(Vector2, Vector2)>();
        var line = lanes[self].Line;
        foreach (bool start in new[] { true, false })
        {
            var end = start ? line[0] : line[^1];
            var before = line[start ? Math.Min(3, line.Count - 1) : Math.Max(0, line.Count - 4)];
            for (int o = 0; o < lanes.Count; o++)
            {
                if (o == self) continue;
                var other = lanes[o].Line;
                if (Vector2.Distance(end, other[0]) < 1.5f || Vector2.Distance(end, other[^1]) < 1.5f) continue;
                for (int n = 0; n + 1 < other.Count; n++)
                {
                    if (Distance(end, other[n], other[n + 1]) >= 0.6f) continue;
                    // only a road that goes on straight here has a far edge to keep clean
                    var on = Vector2.Normalize(other[Math.Min(other.Count - 1, n + 3)] - other[n]);
                    var from = Vector2.Normalize(other[n + 1] - other[Math.Max(0, n - 3)]);
                    if (Vector2.Dot(on, from) < 0.85f) continue;
                    var way = Vector2.Normalize(other[n + 1] - other[n]);
                    var normal = new Vector2(-way.Y, way.X);
                    float side = Vector2.Dot(before - end, normal);
                    if (MathF.Abs(side) > 0.5f) stops.Add((end, side > 0 ? normal : -normal));
                    break;
                }
            }
        }
        return stops;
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
    private static void Strip(Lane lane, int index, IReadOnlyList<Bridge> bridges,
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
                if (!touches) { Add(square, index, width, tiles); continue; }

                for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (taken.Contains((x, z))) continue;
                    var part = Clip(square, p => p.P.X - x * Block);
                    part = Clip(part, p => (x + 1) * Block - p.P.X);
                    part = Clip(part, p => p.P.Y - z * Block);
                    part = Clip(part, p => (z + 1) * Block - p.P.Y);
                    Add(part, index, width, tiles);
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
    internal static (float Value, Vector2 Out) Union((float Value, Vector2 Out) a, (float Value, Vector2 Out) b)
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
    private static void Junction((int X, int Z) square, List<(int Lane, int Segment)> near, List<Lane> lanes,
                                 List<List<(Vector2 At, Vector2 From)>> stops, bool asphalt, bool tracks,
                                 IReadOnlyList<Bridge> bridges, Dictionary<(int, int), Tile> tiles)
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
            float plain = 1000;
            foreach (var (lane, segments) in groups)
            {
                var p = Where(x, z);
                if (stops[lane].Any(s => Vector2.Distance(p, s.At) < 14 && Vector2.Dot(p - s.At, s.From) < 0)) continue;
                var d = Outline(lane, segments, p);
                // no rounded corner where asphalt hands over to a track: it would swell into a knob
                if (lanes[lane].Handovers.Any(h => Vector2.Distance(p, h) < 10)) plain = MathF.Min(plain, d.Value);
                else every = Union(every, d);
                if (!lanes[lane].Track) hard = Union(hard, d);
            }
            (all[z * n + x], sealed_[z * n + x]) = (MathF.Min(every.Value, plain), hard.Value);
        }

        // field tracks that run on through here: their wheel ruts stay straight
        var through = groups.Where(g => lanes[g.Lane].Track && groups.Count(o => lanes[o.Lane].Track) > 1
                && Runs(lanes[g.Lane], Closest(g.Lane, g.Segments, (new Vector2(square.X, square.Z) + new Vector2(0.5f)) * Block)))
            .OrderBy(g => g.Lane).Take(2).ToArray();
        // a single track running into asphalt keeps its ruts straight right up to the edge
        if (through.Length == 0 && anyAsphalt && groups.Count(g => lanes[g.Lane].Track) == 1)
            through = [groups.First(g => lanes[g.Lane].Track)];

        // where a point lies on a through track: offset from its middle, and how far along it
        (float Across, float Along) On((int Lane, int[] Segments) g, Vector2 p)
        {
            var (_, i, t) = Closest(g.Lane, g.Segments, p);
            var l = lanes[g.Lane];
            var on = Vector2.Lerp(l.Line[i], l.Line[i + 1], t);
            return (Vector2.Dot(p - on, l.Side[i]), float.Lerp(l.Along[i], l.Along[i + 1], t));
        }
        float Inside((int Lane, int[] Segments) g, Vector2 p) => lanes[g.Lane].Half - MathF.Abs(On(g, p).Across);

        void Lay((int Lane, int[] Segments) g, List<Point> shape)
        {
            if (shape.Count < 3) return;
            var lane = lanes[g.Lane];
            for (int k = 0; k < shape.Count; k++)
            {
                var (across, along) = On(g, shape[k].P);
                shape[k] = new Point(shape[k].P, along, Math.Clamp(across, -lane.Half, lane.Half));
            }
            Add(shape, g.Lane, lane.Road.Width, tiles);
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
                    if (track && through.Length > 0)
                    {
                        // one layer only: the first track's strip, the second one where the first has no ruts,
                        // and the rounded corners around both
                        var first = through[0];
                        float middleStrip = lanes[first.Lane].Half * 0.2f;
                        // the strip's outer margin has no rut: where a corner reaches further out there, the corner takes it
                        const float margin = 0.6f, spare = 0.25f;
                        var rest = Clip(shape, p => -Inside(first, p.P));
                        var strip = Clip(shape, p => Inside(first, p.P) - margin);
                        var side = Clip(Clip(shape, p => Inside(first, p.P)), p => margin - Inside(first, p.P));
                        var plain = Clip(side, p => p.Along + Inside(first, p.P) + spare);       // Along: the outline value
                        var corner = Clip(side, p => -spare - Inside(first, p.P) - p.Along);
                        if (through.Length > 1)
                        {
                            var second = through[1];
                            var between = Clip(Clip(strip, p => middleStrip - On(first, p.P).Across), p => middleStrip + On(first, p.P).Across);
                            Lay(first, Clip(strip, p => On(first, p.P).Across - middleStrip));
                            Lay(first, Clip(strip, p => -middleStrip - On(first, p.P).Across));
                            Lay(second, Clip(between, p => Inside(second, p.P)));
                            Lay(first, Clip(between, p => -Inside(second, p.P)));
                            Lay(second, Clip(rest, p => Inside(second, p.P)));
                            rest = Clip(rest, p => -Inside(second, p.P));
                        }
                        else Lay(first, strip);
                        Lay(first, plain);
                        foreach (var piece in new[] { rest, corner })
                        {
                            if (piece.Count < 3) continue;
                            var at = piece.Aggregate(Vector2.Zero, (sum, p) => sum + p.P) / piece.Count;
                            var from = groups.Where(g => lanes[g.Lane].Track).MinBy(g => Closest(g.Lane, g.Segments, at).Distance - lanes[g.Lane].Half);
                            for (int k = 0; k < piece.Count; k++)
                            {
                                var (across, along) = On(from, piece[k].P);
                                float depth = Math.Clamp(-piece[k].Along, 0, lanes[from.Lane].Half);
                                piece[k] = new Point(piece[k].P, along, (across < 0 ? -1 : 1) * (lanes[from.Lane].Half - depth));
                            }
                            Add(piece, from.Lane, lanes[from.Lane].Road.Width, tiles);
                        }
                        continue;
                    }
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
                    Add(shape, owner.Lane, lane.Road.Width, tiles);
                }
            }
    }

    /// <summary>Puts a convex piece into the tile it lies in, all faces looking up.</summary>
    private static void Add(List<Point> shape, int road, float width, Dictionary<(int, int), Tile> tiles)
    {
        if (shape.Count < 3) return;
        var centre = shape.Aggregate(Vector2.Zero, (sum, p) => sum + p.P) / shape.Count;
        var key = ((int)MathF.Floor(centre.X / TileSize), (int)MathF.Floor(centre.Y / TileSize));
        if (!tiles.TryGetValue(key, out var tile)) tiles[key] = tile = new Tile(key.Item1, key.Item2);

        int Vertex(Point q)
        {
            var id = (road, (int)MathF.Round(q.P.X * 100), (int)MathF.Round(q.P.Y * 100));
            if (tile.Known.TryGetValue(id, out var known)) return known;
            tile.Vertices.Add(new Corner(new Vector3(q.P.X, 0, q.P.Y), q.Along, q.Across, width));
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
            tile.Owners.Add(road);
        }
    }
}
