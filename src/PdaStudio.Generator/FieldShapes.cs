using System.Numerics;
using PdaStudio.Core;

namespace PdaStudio.Generator;

/// <summary>
/// The last look over the fields, after every way has its final course: no field reaches onto a way, narrow tongues and
/// notches are gone and the corners are round, as one would plough it.
/// </summary>
internal static class FieldShapes
{
    private const float Cell = 2;

    public static List<Parcel> Tidy(List<Parcel> fields, IReadOnlyList<Road> roads, IReadOnlyList<House> houses,
        IReadOnlyList<Site> sites, IReadOnlyList<Vector2> trees, Planner plan, Grid ground, Agriculture farming, int room)
    {
        int n = (int)(plan.Size / Cell);
        float half = plan.Size / 2;
        Vector2 At(int x, int z) => new((x + 0.5f) * Cell - half, (z + 0.5f) * Cell - half);
        int Index(float m) => Math.Clamp((int)((m + half) / Cell), 0, n - 1);

        var blocked = new bool[n * n];
        void Block(Vector2 min, Vector2 max, Func<Vector2, bool> inside)
        {
            for (int z = Index(min.Y); z <= Index(max.Y); z++)
            for (int x = Index(min.X); x <= Index(max.X); x++)
                if (inside(At(x, z))) blocked[z * n + x] = true;
        }
        foreach (var road in roads)
        {
            float keep = road.Width / 2 + 3;
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                Vector2 a = road.Points[i], b = road.Points[i + 1];
                Block(Vector2.Min(a, b) - new Vector2(keep), Vector2.Max(a, b) + new Vector2(keep), p => WaterStage.Nearest(p, a, b).Distance < keep);
            }
        }
        foreach (var house in houses)
        {
            float r = house.Length / 2 + 8;
            Block(house.Centre - new Vector2(r), house.Centre + new Vector2(r), p => Vector2.Distance(p, house.Centre) < r);
        }
        foreach (var site in sites)
        {
            var r = new Vector2(site.Length + site.Depth);
            Block(site.Centre - r, site.Centre + r, p => site.Distance(p) < 6);
        }
        foreach (var tree in trees) Block(tree - new Vector2(4), tree + new Vector2(4), p => Vector2.Distance(p, tree) < 4);
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
            if (plan.WaterDistance[plan.CellOf(At(x, z))] < 9) blocked[z * n + x] = true;

        // which field a spot belongs to, so that no field grows into its neighbour
        var owner = new int[n * n];
        foreach (var field in fields)
        {
            var (min, max) = Box(field.Outline);
            for (int z = Index(min.Y); z <= Index(max.Y); z++)
            for (int x = Index(min.X); x <= Index(max.X); x++)
                if (TerrainChecks.Inside(field.Outline, At(x, z))) owner[z * n + x] = field.Number;
        }

        // meadow left between a field and the next way, wood or field is ploughed with it
        var boxes = fields.ToDictionary(f => f.Number, f => Box(f.Outline));
        int reach = farming switch { Agriculture.Viel => 40, Agriculture.Wenig => 0, _ => 20 };    // cells of 2 m
        if (reach > 0) Grow(owner, blocked, boxes, houses, sites, ground, At, Index, n, reach);

        var result = new List<(Vector2[] Outline, Vector2 Label, float Area, int From)>();
        foreach (var field in fields)
        {
            var (min, max) = boxes[field.Number];
            int x0 = Index(min.X) - 8, z0 = Index(min.Y) - 8, w = Index(max.X) - Index(min.X) + 17, h = Index(max.Y) - Index(min.Y) + 17;
            var own = new bool[w * h];
            var closed = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (x + x0 >= 0 && z + z0 >= 0 && x + x0 < n && z + z0 < n) own[z * w + x] = owner[(z + z0) * n + x + x0] == field.Number;
            closed = Erode(Dilate(own, w, h, 5), w, h, 5);      // notches up to 20 m are filled
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int i = z * w + x, gx = x + x0, gz = z + z0;
                if (!closed[i]) continue;
                if (gx < 6 || gz < 6 || gx >= n - 6 || gz >= n - 6 || blocked[gz * n + gx]) closed[i] = false;
                else if (!own[i])
                    for (int dz = -2; dz <= 2 && closed[i]; dz++)
                    for (int dx = -2; dx <= 2 && closed[i]; dx++)
                        if (owner[(gz + dz) * n + gx + dx] is not 0 and var other && other != field.Number) closed[i] = false;
            }
            // tongues narrower than 20 m go
            var open = Dilate(Erode(closed, w, h, 5), w, h, 5);
            for (int i = 0; i < open.Length; i++) open[i] &= closed[i];

            foreach (var part in Parts(open, w, h))
            {
                if (part.Count * Cell * Cell < 8000) continue;
                var mask = new bool[w * h];
                foreach (var i in part) mask[i] = true;
                Vector2 Spot(int i) => At(i % w + x0, i / w + z0);
                // a field a little way off its road gets a broad way in of its own ground
                (float Distance, Vector2 From, Vector2 To) way = (float.MaxValue, default, default);
                for (int k = 0; k < part.Count; k += 3)
                {
                    var p = Spot(part[k]);
                    var (distance, on) = NearestWay(roads, p, way.Distance);
                    if (distance < way.Distance) way = (distance, p, on);
                }
                if (way.Distance is > 12 and < 70)
                    for (int i = 0; i < mask.Length; i++)
                    {
                        int gx = i % w + x0, gz = i / w + z0;
                        if (gx >= 6 && gz >= 6 && gx < n - 6 && gz < n - 6 && !blocked[gz * n + gx] && owner[gz * n + gx] is var o && (o == 0 || o == field.Number)
                            && WaterStage.Nearest(Spot(i), way.From, way.To).Distance < 12) mask[i] = true;
                    }
                var line = Smooth(Trace(mask, w, h).Select(c => new Vector2((c.X + x0) * Cell - half, (c.Z + z0) * Cell - half)).ToList(), roads);
                // what still has no way stays meadow
                if (line.Length < 3 || !line.Where((_, i) => i % 2 == 0 || line.Length < 12).Concat(Middles(line)).Any(p => NearestWay(roads, p, 17).Distance < 17)) continue;
                var label = Deepest(mask, w, h);
                result.Add((line, At(label % w + x0, label / w + z0), Area(line), field.Number));
            }
        }
        // a field cut in two gives the smaller piece up if the map has no farmland left for it
        var kept = result.GroupBy(r => r.From).Select(g => g.MaxBy(r => r.Area))
            .Concat(result.GroupBy(r => r.From).SelectMany(g => g.OrderByDescending(r => r.Area).Skip(1)).OrderByDescending(r => r.Area))
            .Take(Math.Max(0, room)).ToList();
        return [.. kept.OrderBy(f => (int)((f.Label.Y + half) / 250)).ThenBy(f => f.Label.X)
            .Select((f, i) => new Parcel(i + 1, f.Outline, f.Label, f.Area))];
    }

    /// <summary>
    /// All fields grow at once, cell by cell, over free and gentle ground; a strip of meadow stays between neighbours
    /// and round the houses and yards.
    /// </summary>
    private static void Grow(int[] owner, bool[] blocked, Dictionary<int, (Vector2 Min, Vector2 Max)> boxes,
        IReadOnlyList<House> houses, IReadOnlyList<Site> sites, Grid ground, Func<int, int, Vector2> at, Func<float, int> index, int n, int reach)
    {
        var closed = (bool[])blocked.Clone();
        foreach (var house in houses)
        {
            float r = house.Length / 2 + 18;
            for (int z = index(house.Centre.Y - r); z <= index(house.Centre.Y + r); z++)
            for (int x = index(house.Centre.X - r); x <= index(house.Centre.X + r); x++)
                if (Vector2.Distance(at(x, z), house.Centre) < r) closed[z * n + x] = true;
        }
        foreach (var site in sites)
        {
            float r = site.Length + site.Depth;
            for (int z = index(site.Centre.Y - r); z <= index(site.Centre.Y + r); z++)
            for (int x = index(site.Centre.X - r); x <= index(site.Centre.X + r); x++)
                if (site.Distance(at(x, z)) < 10) closed[z * n + x] = true;
        }
        var front = new List<int>();
        for (int i = 0; i < owner.Length; i++)
            if (owner[i] != 0) front.Add(i);
        for (int step = 0; step < reach && front.Count > 0; step++)
        {
            var next = new List<int>();
            foreach (var c in front)
            {
                int number = owner[c];
                foreach (var i in (ReadOnlySpan<int>)[c - 1, c + 1, c - n, c + n])
                {
                    int x = i % n, z = i / n;
                    if (i < 0 || i >= owner.Length || x < 6 || z < 6 || x >= n - 6 || z >= n - 6 || owner[i] != 0 || closed[i]) continue;
                    bool near = false;
                    for (int dz = -3; dz <= 3 && !near; dz++)
                    for (int dx = -3; dx <= 3 && !near; dx++)
                        near = owner[i + dz * n + dx] is not 0 and var other && other != number;
                    if (near) continue;
                    var p = at(x, z);
                    var slope = new Vector2(ground.At(p + new Vector2(8, 0)) - ground.At(p - new Vector2(8, 0)),
                        ground.At(p + new Vector2(0, 8)) - ground.At(p - new Vector2(0, 8))) / 16;
                    if (slope.Length() > 0.19f) continue;
                    owner[i] = number;
                    var (min, max) = boxes[number];
                    boxes[number] = (Vector2.Min(min, p), Vector2.Max(max, p));
                    next.Add(i);
                }
            }
            front = next;
        }
    }

    /// <summary>Smaller remains of a cut field are left as meadow.</summary>
    private const float SmallestPiece = 2000;

    /// <summary>
    /// What is left of a field after roads have been laid across it, each piece with the headland to the road, the
    /// largest first. Null if none of the roads comes near it, so that it keeps its exact outline.
    /// </summary>
    public static List<(Vector2[] Outline, Vector2 Label, float Area)>? Cut(Vector2[] outline, IReadOnlyList<Road> cutting, IReadOnlyList<Road> all)
    {
        var (min, max) = Box(outline);
        int w = (int)MathF.Ceiling((max.X - min.X) / Cell) + 1, h = (int)MathF.Ceiling((max.Y - min.Y) / Cell) + 1;
        Vector2 At(int c) => min + new Vector2((c % w + 0.5f) * Cell, (c / w + 0.5f) * Cell);
        var near = new List<(Vector2 A, Vector2 B, float Keep)>();
        foreach (var road in cutting)
            for (int k = 0; k + 1 < road.Points.Length; k++)
            {
                Vector2 a = road.Points[k], b = road.Points[k + 1];
                float keep = road.Width / 2 + 3;
                if (Math.Max(a.X, b.X) + keep >= min.X && Math.Min(a.X, b.X) - keep <= max.X
                    && Math.Max(a.Y, b.Y) + keep >= min.Y && Math.Min(a.Y, b.Y) - keep <= max.Y)
                    near.Add((a, b, keep));
            }
        if (near.Count == 0) return null;

        var mask = new bool[w * h];
        int taken = 0;
        for (int c = 0; c < mask.Length; c++)
        {
            var p = At(c);
            if (!AreaDesigner.Contains(outline, p)) continue;
            if (near.Any(s => WaterStage.Nearest(p, s.A, s.B).Distance < s.Keep)) taken++;
            else mask[c] = true;
        }
        if (taken == 0) return null;

        var pieces = new List<(Vector2[] Outline, Vector2 Label, float Area)>();
        foreach (var part in Parts(mask, w, h).Where(p => p.Count * Cell * Cell >= SmallestPiece).OrderByDescending(p => p.Count))
        {
            var one = new bool[w * h];
            foreach (var c in part) one[c] = true;
            var line = Smooth([.. Trace(one, w, h).Select(v => min + new Vector2(v.X * Cell, v.Z * Cell))], all);
            if (line.Length >= 3) pieces.Add((line, At(Deepest(one, w, h)), MapData.AreaOf(line)));
        }
        return pieces;
    }

    private static IEnumerable<Vector2> Middles(Vector2[] line) => line.Select((p, i) => (p + line[(i + 1) % line.Length]) / 2);

    private static (float Distance, Vector2 On) NearestWay(IReadOnlyList<Road> roads, Vector2 p, float within)
    {
        (float Distance, Vector2 On) best = (float.MaxValue, p);
        float reach = Math.Min(within, 100) + 8;
        foreach (var road in roads)
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                if (Math.Abs(road.Points[i].X - p.X) > reach || Math.Abs(road.Points[i].Y - p.Y) > reach) continue;
                var (distance, t) = WaterStage.Nearest(p, road.Points[i], road.Points[i + 1]);
                if (distance < best.Distance) best = (distance, Vector2.Lerp(road.Points[i], road.Points[i + 1], t));
            }
        return best;
    }

    private static (Vector2 Min, Vector2 Max) Box(Vector2[] line) => (line.Aggregate(Vector2.Min), line.Aggregate(Vector2.Max));

    private static float Area(Vector2[] line) =>
        Math.Abs(Enumerable.Range(0, line.Length).Sum(i => line[i].X * line[(i + 1) % line.Length].Y - line[(i + 1) % line.Length].X * line[i].Y)) / 2;

    private static bool[] Dilate(bool[] mask, int w, int h, int radius) => Spread(mask, w, h, radius, true);
    private static bool[] Erode(bool[] mask, int w, int h, int radius) => Spread(mask, w, h, radius, false);

    /// <summary>Every cell within <paramref name="radius"/> (round) of a cell of the given value takes that value.</summary>
    private static bool[] Spread(bool[] mask, int w, int h, int radius, bool value)
    {
        var result = (bool[])mask.Clone();
        var disc = (from dz in Enumerable.Range(-radius, 2 * radius + 1) from dx in Enumerable.Range(-radius, 2 * radius + 1)
                    where dx * dx + dz * dz <= radius * radius select (dx, dz)).ToArray();
        for (int z = 0; z < h; z++)
        for (int x = 0; x < w; x++)
        {
            if (mask[z * w + x] != value) continue;
            // only the rim has anything to spread
            if (x > 0 && z > 0 && x + 1 < w && z + 1 < h && mask[z * w + x - 1] == value && mask[z * w + x + 1] == value &&
                mask[(z - 1) * w + x] == value && mask[(z + 1) * w + x] == value) continue;
            foreach (var (dx, dz) in disc)
                if (x + dx >= 0 && z + dz >= 0 && x + dx < w && z + dz < h) result[(z + dz) * w + x + dx] = value;
        }
        return result;
    }

    private static IEnumerable<List<int>> Parts(bool[] mask, int w, int h)
    {
        var seen = new bool[mask.Length];
        for (int start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start]) continue;
            var part = new List<int>();
            var work = new Stack<int>();
            work.Push(start);
            seen[start] = true;
            while (work.TryPop(out int c))
            {
                part.Add(c);
                int x = c % w, z = c / w;
                foreach (var (nx, nz) in new[] { (x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1) })
                    if (nx >= 0 && nz >= 0 && nx < w && nz < h && mask[nz * w + nx] && !seen[nz * w + nx])
                    {
                        seen[nz * w + nx] = true;
                        work.Push(nz * w + nx);
                    }
            }
            yield return part;
        }
    }

    /// <summary>The longest closed line along the outer edges of the cells; a field has no holes.</summary>
    private static List<(int X, int Z)> Trace(bool[] mask, int w, int h)
    {
        var edges = new Dictionary<(int, int), List<(int, int)>>();
        void Edge((int, int) a, (int, int) b) { if (!edges.TryGetValue(a, out var list)) edges[a] = list = []; list.Add(b); }
        bool In(int x, int z) => x >= 0 && z >= 0 && x < w && z < h && mask[z * w + x];
        for (int z = 0; z < h; z++)
        for (int x = 0; x < w; x++)
        {
            if (!mask[z * w + x]) continue;
            if (!In(x, z - 1)) Edge((x, z), (x + 1, z));
            if (!In(x + 1, z)) Edge((x + 1, z), (x + 1, z + 1));
            if (!In(x, z + 1)) Edge((x + 1, z + 1), (x, z + 1));
            if (!In(x - 1, z)) Edge((x, z + 1), (x, z));
        }
        var longest = new List<(int, int)>();
        while (edges.Count > 0)
        {
            var at = edges.Keys.First();
            var loop = new List<(int, int)>();
            while (edges.TryGetValue(at, out var list))
            {
                loop.Add(at);
                var next = list[^1];
                list.RemoveAt(list.Count - 1);
                if (list.Count == 0) edges.Remove(at);
                at = next;
            }
            if (loop.Count > longest.Count) longest = loop;
        }
        return longest;
    }

    /// <summary>The steps of the cells taken out and every corner rounded; then fewer points.</summary>
    private static Vector2[] Smooth(List<Vector2> cells, IReadOnlyList<Road> roads)
    {
        if (cells.Count < 8) return [.. cells];
        cells.Add(cells[0]);
        var line = NetworkStage.Resample(cells, 4);
        line.RemoveAt(line.Count - 1);
        var p = line.ToArray();
        // the stretches of way beside this field: the edge is rounded step by step and never crosses one
        Vector2 min = p.Aggregate(Vector2.Min) - new Vector2(20), max = p.Aggregate(Vector2.Max) + new Vector2(20);
        var ways = new List<(Vector2 A, Vector2 B, float Keep)>();
        foreach (var road in roads)
            for (int k = 0; k + 1 < road.Points.Length; k++)
            {
                Vector2 a = road.Points[k], b = road.Points[k + 1];
                if (Math.Max(a.X, b.X) >= min.X && Math.Min(a.X, b.X) <= max.X && Math.Max(a.Y, b.Y) >= min.Y && Math.Min(a.Y, b.Y) <= max.Y)
                    ways.Add((a, b, road.Width / 2 + 2));
            }
        for (int pass = 0; pass < 24; pass++)
        {
            var next = new Vector2[p.Length];
            for (int i = 0; i < p.Length; i++)
            {
                var q = (p[(i + p.Length - 1) % p.Length] + 2 * p[i] + p[(i + 1) % p.Length]) / 4;
                foreach (var (a, b, keep) in ways)
                {
                    if (Math.Min(a.X, b.X) - keep > q.X || Math.Max(a.X, b.X) + keep < q.X || Math.Min(a.Y, b.Y) - keep > q.Y || Math.Max(a.Y, b.Y) + keep < q.Y) continue;
                    var (distance, t) = WaterStage.Nearest(q, a, b);
                    if (distance >= keep || distance < 0.05f) continue;
                    var on = Vector2.Lerp(a, b, t);
                    q = on + (q - on) / distance * keep;
                }
                next[i] = q;
            }
            p = next;
        }
        // fewer points: those that lie almost on the line between their neighbours go
        var kept = new List<Vector2> { p[0] };
        int from = 0;
        for (int i = 2; i <= p.Length; i++)
        {
            var to = p[i % p.Length];
            bool straight = i - from < 12;
            for (int k = from + 1; straight && k < i; k++) straight = WaterStage.Nearest(p[k], p[from], to).Distance < 0.6f;
            if (straight) continue;
            from = i - 1;
            kept.Add(p[from]);
        }
        return [.. kept];
    }

    /// <summary>The cell of a field farthest from its border, for the number.</summary>
    private static int Deepest(bool[] mask, int w, int h)
    {
        var left = (bool[])mask.Clone();
        int last = Array.IndexOf(mask, true);
        while (true)
        {
            var border = new List<int>();
            for (int i = 0; i < left.Length; i++)
                if (left[i] && (i % w == 0 || i % w == w - 1 || i < w || i >= (h - 1) * w || !left[i - 1] || !left[i + 1] || !left[i - w] || !left[i + w]))
                    border.Add(i);
            if (border.Count == 0) return last;
            last = border[border.Count / 2];
            foreach (var i in border) left[i] = false;
        }
    }
}
