using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>
/// Pavements with a kerb stone beside the roads that have one. They lie around the same rounded outline the road
/// surface has, so they follow its corners, and leave a gap where another road or a track comes in. Unlike the road
/// surface they stand on the height model: a kerb laid onto the ground afterwards would be pressed flat.
/// </summary>
public static class Sidewalks
{
    public const float Wide = 2, KerbWide = 0.15f, KerbHigh = 0.12f;
    private const float Cell = 1, Deep = 0.25f, Bucket = 8, TileSize = 256;
    private const float Front = 18;      // a house this near to the edge of a street stands beside it

    public sealed record Shape(int X, int Z, bool Kerb)
    {
        public List<(Vector3 P, Vector2 Uv, Vector3 Normal)> Vertices { get; } = [];
        public List<int> Indices { get; } = [];
    }

    private sealed record Lane(Road Road, List<Vector2> Line, bool StartMet, bool EndMet);

    /// <summary>A corner of a piece: how far outside the roads, whether this side has a pavement, how far from a track.</summary>
    private readonly record struct Spot(Vector2 P, float Out, float Side, float Free);

    /// <param name="houses">The houses of the map: no pavement runs through one.</param>
    /// <param name="atHouses">A street also gets a pavement where houses stand beside it, whether or not the map data
    /// names one there. Driveways do not.</param>
    public static List<Shape> Build(IReadOnlyList<Road> roads, IReadOnlyList<Bridge> bridges, Terrain terrain,
                                    IReadOnlyList<House>? houses = null, bool atHouses = false)
    {
        var fronts = new Dictionary<(int, int), List<House>>();
        foreach (var house in houses ?? [])
        {
            var key = ((int)MathF.Floor(house.Centre.X / Front), (int)MathF.Floor(house.Centre.Y / Front));
            (fronts.TryGetValue(key, out var there) ? there : fronts[key] = []).Add(house);
        }
        IEnumerable<House> Around(Vector2 p)
        {
            int x = (int)MathF.Floor(p.X / Front), z = (int)MathF.Floor(p.Y / Front);
            for (int i = -1; i <= 1; i++)
            for (int k = -1; k <= 1; k++)
                if (fronts.TryGetValue((x + i, z + k), out var there))
                    foreach (var house in there) yield return house;
        }
        // how far a point is outside every house; negative inside one
        float Beside(Vector2 p)
        {
            float best = 1000;
            foreach (var house in Around(p))
            {
                var off = p - house.Centre;
                best = MathF.Min(best, MathF.Max(MathF.Abs(Vector2.Dot(off, house.Along)) - house.Length / 2,
                    MathF.Abs(Vector2.Dot(off, new Vector2(-house.Along.Y, house.Along.X))) - house.Depth / 2));
            }
            return best;
        }
        bool Street(Road road) => road.Kind != RoadKind.Track && !road.Drive && road.Width >= 5;

        // per point of a street and side: whether houses stand there, without short holes and short bits
        bool[] Built(List<Vector2> line, float half, float side)
        {
            var flags = new bool[line.Count];
            var along = new float[line.Count];
            for (int i = 0; i < line.Count; i++)
            {
                if (i > 0) along[i] = along[i - 1] + Vector2.Distance(line[i - 1], line[i]);
                var way = Vector2.Normalize(line[Math.Min(line.Count - 1, i + 1)] - line[Math.Max(0, i - 1)]);
                var edge = line[i] + new Vector2(way.Y, -way.X) * side * half;
                flags[i] = Around(edge).Any(h => Vector2.Distance(h.Centre, edge) < Front
                                                 && Vector2.Dot(h.Centre - line[i], new Vector2(way.Y, -way.X) * side) > 0);
            }
            void Even(bool value, float shortest, bool inner)
            {
                for (int i = 0; i < flags.Length;)
                {
                    int k = i;
                    while (k < flags.Length && flags[k] == value) k++;
                    if (k > i && along[k - 1] - along[i] < shortest && (!inner || i > 0 && k < flags.Length))
                        for (int m = i; m < k; m++) flags[m] = !value;
                    i = Math.Max(k, i + 1);
                }
            }
            Even(false, 40, inner: true);       // a gap between two houses is bridged
            Even(true, 14, inner: false);       // a lone house gets no scrap of pavement
            return flags;
        }

        var lines = RoadNetworkMesh.Lines(roads);
        bool Met(int self, Vector2 end) => Enumerable.Range(0, lines.Count).Any(o => o != self
            && (Vector2.Distance(end, lines[o].Line[0]) < 1.5f || Vector2.Distance(end, lines[o].Line[^1]) < 1.5f));
        var lanes = lines.Select((l, i) => new Lane(l.Road, l.Line, Met(i, l.Line[0]), Met(i, l.Line[^1]))).ToList();
        var built = lanes.Select(l => atHouses && Street(l.Road)
            ? (Left: Built(l.Line, l.Road.Width / 2, 1), Right: Built(l.Line, l.Road.Width / 2, -1)) : default).ToList();

        // which pieces of road can matter around a point
        var near = new Dictionary<(int, int), List<(int Lane, int Segment)>>();
        var cells = new HashSet<(int X, int Z)>();
        for (int l = 0; l < lanes.Count; l++)
            for (int i = 0; i + 1 < lanes[l].Line.Count; i++)
            {
                Vector2 a = lanes[l].Line[i], b = lanes[l].Line[i + 1];
                float reach = lanes[l].Road.Width / 2 + Wide + 7;
                Vector2 low = Vector2.Min(a, b), high = Vector2.Max(a, b);
                for (int x = (int)MathF.Floor((low.X - reach) / Bucket); x <= (int)MathF.Floor((high.X + reach) / Bucket); x++)
                for (int z = (int)MathF.Floor((low.Y - reach) / Bucket); z <= (int)MathF.Floor((high.Y + reach) / Bucket); z++)
                    (near.TryGetValue((x, z), out var list) ? list : near[(x, z)] = []).Add((l, i));
                if (lanes[l].Road.Sidewalk == Sidewalk.None && !(built[l].Left?.Contains(true) == true || built[l].Right?.Contains(true) == true)) continue;
                float wide = lanes[l].Road.Width / 2 + Wide + 1;
                for (int x = (int)MathF.Floor((low.X - wide) / Cell); x <= (int)MathF.Floor((high.X + wide) / Cell); x++)
                for (int z = (int)MathF.Floor((low.Y - wide) / Cell); z <= (int)MathF.Floor((high.Y + wide) / Cell); z++)
                    cells.Add((x, z));
            }

        var spots = new Dictionary<(int, int), Spot>();
        Spot At(int x, int z)
        {
            if (spots.TryGetValue((x, z), out var known)) return known;
            var p = new Vector2(x, z) * Cell;
            (float Value, Vector2 Out) surface = (1000, Vector2.Zero);
            float nearest = float.MaxValue, free = 1000, side = -1;
            if (near.TryGetValue(((int)MathF.Floor(p.X / Bucket), (int)MathF.Floor(p.Y / Bucket)), out var list))
                foreach (var group in list.GroupBy(e => e.Lane))
                {
                    var lane = lanes[group.Key];
                    var (distance, segment, t) = (float.MaxValue, 0, 0f);
                    foreach (var (_, i) in group)
                    {
                        Vector2 a = lane.Line[i], ab = lane.Line[i + 1] - a;
                        float along = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
                        float d = Vector2.Distance(p, a + ab * along);
                        if (d < distance) (distance, segment, t) = (d, i, along);
                    }
                    var from = lane.Line[segment];
                    var way = Vector2.Normalize(lane.Line[segment + 1] - from);
                    var on = Vector2.Lerp(from, lane.Line[segment + 1], t);
                    float outside = distance - lane.Road.Width / 2;
                    bool past = segment == 0 && t <= 0 && !lane.StartMet && Vector2.Dot(p - on, way) < -0.01f
                                || segment == lane.Line.Count - 2 && t >= 1 && !lane.EndMet && Vector2.Dot(p - on, way) > 0.01f;
                    if (lane.Road.Kind == RoadKind.Track) { free = MathF.Min(free, outside); continue; }
                    surface = RoadNetworkMesh.Union(surface, (outside, distance > 1e-3f ? (p - on) / distance : new Vector2(way.Y, -way.X)));
                    if (outside >= nearest) continue;
                    nearest = outside;
                    var wanted = Vector2.Dot(p - on, new Vector2(way.Y, -way.X)) > 0 ? Sidewalk.Left : Sidewalk.Right;
                    var there = wanted == Sidewalk.Left ? built[group.Key].Left : built[group.Key].Right;
                    side = !past && ((lane.Road.Sidewalk & wanted) != 0 || there?[t < 0.5f ? segment : segment + 1] == true) ? 1 : -1;
                }
            return spots[(x, z)] = new Spot(p, surface.Value, side, MathF.Min(free, Beside(p)));
        }

        static List<Spot> Clip(List<Spot> shape, Func<Spot, float> inside)
        {
            var result = new List<Spot>(shape.Count + 2);
            for (int k = 0; k < shape.Count; k++)
            {
                Spot a = shape[k], b = shape[(k + 1) % shape.Count];
                float va = inside(a), vb = inside(b);
                if (va >= 0) result.Add(a);
                if (va >= 0 == vb >= 0) continue;
                float t = va / (va - vb);
                result.Add(new Spot(Vector2.Lerp(a.P, b.P, t), float.Lerp(a.Out, b.Out, t), float.Lerp(a.Side, b.Side, t), float.Lerp(a.Free, b.Free, t)));
            }
            return result;
        }

        var shapes = new Dictionary<(int, int, bool), (Shape Shape, Dictionary<(int, int), int> Known, Dictionary<(int, int), (int A, int B, int Third, int Uses)> Edges)>();
        void Add(List<Spot> piece, bool kerb)
        {
            if (piece.Count < 3) return;
            var middle = piece.Aggregate(Vector2.Zero, (sum, s) => sum + s.P) / piece.Count;
            var key = ((int)MathF.Floor(middle.X / TileSize), (int)MathF.Floor(middle.Y / TileSize), kerb);
            if (!shapes.TryGetValue(key, out var tile)) shapes[key] = tile = (new Shape(key.Item1, key.Item2, kerb), [], []);
            int Vertex(Vector2 p)
            {
                var id = ((int)MathF.Round(p.X * 100), (int)MathF.Round(p.Y * 100));
                if (tile.Known.TryGetValue(id, out var known)) return known;
                tile.Shape.Vertices.Add((new Vector3(p.X, terrain.At(p.X, p.Y) + KerbHigh, p.Y), p / 2, Vector3.UnitY));
                return tile.Known[id] = tile.Shape.Vertices.Count - 1;
            }
            int first = Vertex(piece[0].P);
            for (int k = 1; k + 1 < piece.Count; k++)
            {
                int b = Vertex(piece[k].P), c = Vertex(piece[k + 1].P);
                var v = tile.Shape.Vertices;
                float up = Vector3.Cross(v[b].P - v[first].P, v[c].P - v[first].P).Y;
                if (first == b || first == c || b == c || MathF.Abs(up) < 1e-4f) continue;
                if (up < 0) (b, c) = (c, b);
                tile.Shape.Indices.AddRange([first, b, c]);
                foreach (var (from, to, third) in new[] { (first, b, c), (b, c, first), (c, first, b) })
                {
                    var edge = (Math.Min(from, to), Math.Max(from, to));
                    tile.Edges[edge] = tile.Edges.TryGetValue(edge, out var seen) ? seen with { Uses = seen.Uses + 1 } : (from, to, third, 1);
                }
            }
        }

        foreach (var (x, z) in cells.OrderBy(c => c.Z).ThenBy(c => c.X))
            foreach (var corners in new[] { new[] { (x, z), (x + 1, z), (x + 1, z + 1) }, new[] { (x, z), (x + 1, z + 1), (x, z + 1) } })
            {
                var piece = corners.Select(c => At(c.Item1, c.Item2)).ToList();
                if (piece.All(s => s.Out < 0 || s.Out > Wide || s.Side < 0) && (piece.All(s => s.Out < 0) || piece.All(s => s.Out > Wide) || piece.All(s => s.Side < 0))) continue;
                piece = Clip(Clip(Clip(Clip(piece, s => s.Out), s => Wide - s.Out), s => s.Side), s => s.Free);
                if (bridges.Count > 0) piece = Clip(piece, s => RoadNetworkMesh.Over(bridges, s.P));
                Add(Clip(piece, s => KerbWide - s.Out), kerb: true);
                Add(Clip(piece, s => s.Out - KerbWide), kerb: false);
            }

        // where the top ends, a face goes down into the ground
        foreach (var (shape, _, edges) in shapes.Values)
            foreach (var (a, b, third, _) in edges.Values.Where(e => e.Uses == 1))
            {
                Vector3 from = shape.Vertices[a].P, to = shape.Vertices[b].P, inner = shape.Vertices[third].P;
                var normal = Vector3.Cross(to - from, Vector3.UnitY);
                if (normal.LengthSquared() < 1e-8f) continue;
                normal = Vector3.Normalize(normal);
                if (Vector3.Dot(normal, inner - from) > 0) normal = -normal;
                int n = shape.Vertices.Count;
                float length = Vector3.Distance(from, to) / 2, start = (from.X + from.Z) / 2;
                var down = new Vector3(0, Deep, 0);
                shape.Vertices.AddRange([(from, new(start, 0), normal), (to, new(start + length, 0), normal), (to - down, new(start + length, Deep), normal), (from - down, new(start, Deep), normal)]);
                bool front = Vector3.Dot(Vector3.Cross(to - from, to - down - from), normal) > 0;
                shape.Indices.AddRange(front ? [n, n + 1, n + 2, n, n + 2, n + 3] : [n, n + 2, n + 1, n, n + 3, n + 2]);
            }
        return [.. shapes.Values.Select(s => s.Shape).Where(s => s.Indices.Count > 0).OrderBy(s => s.Z).ThenBy(s => s.X).ThenBy(s => s.Kerb)];
    }
}
