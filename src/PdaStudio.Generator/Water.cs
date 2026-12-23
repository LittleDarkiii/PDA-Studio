using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>A water course from source to mouth. Levels never rise downstream.</summary>
public sealed record River(Vector2[] Points, float[] Levels, float[] Widths, bool Main)
{
    /// <summary>Where it ends: at the map edge, in a lake or in another river.</summary>
    public required RiverEnd End { get; init; }
}

public enum RiverEnd { Edge, Lake, River }

public sealed record Lake(float Level, float Area, Vector2 Centre);

internal static class WaterStage
{
    private static readonly (int X, int Z)[] Around = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1)];

    public sealed class Result
    {
        public List<River> Rivers = [];
        public List<Lake> Lakes = [];
        /// <summary>Lake number + 1 for every cell of the working grid, 0 for dry land.</summary>
        public int[] LakeOf = [];
    }

    public static Result Build(GeneratorSettings s, Profile p, Grid g)
    {
        var rng = new Rng(s.Seed, "gewaesser");
        var result = new Result();
        bool main = s.Waters is Waters.Fluss or Waters.Flusssystem or Waters.FluesseUndSeen;
        bool streams = s.Waters is Waters.Flusssystem or Waters.FluesseUndSeen;
        int lakes = s.Waters switch { Waters.EinSee => 1, Waters.Seen => 4, Waters.FluesseUndSeen => 3, _ => 0 };
        lakes *= s.Size > 3000 ? 2 : 1;

        (List<Vector2> Points, float[] Floor)? course = main ? CarveValley(s, p, g, rng) : null;
        var dug = DigLakes(s, g, rng, lakes, course?.Points);
        g.LimitSlope(p.MaxSlope);

        var (filled, parent, _) = Flood(g);     // hollows stay in the land; only the way of the water uses the filled heights
        result.LakeOf = FindLakes(g, filled, result.Lakes, lakes, dug);
        if (course is { } river)
        {
            AddMain(g, result, river.Points, river.Floor);
            // banks without a trench, before the brooks look for their way over this ground
            g.SlopeDownTo(MapGenerator.Cells(g, result.Rivers[0]), Math.Clamp(p.MaxSlope * 0.6f, 0.08f, 0.25f));
            (filled, parent, _) = Flood(g);
        }
        if (streams) AddStreams(s, p, g, result, filled, parent, rng);
        return result;
    }

    /// <summary>A wide valley from one edge to the opposite one, following low ground; its floor only falls.</summary>
    private static (List<Vector2>, float[]) CarveValley(GeneratorSettings s, Profile p, Grid g, Rng rng)
    {
        bool westEast = rng.Value() < 0.5f;
        float half = s.Size / 2f;
        float a = rng.Range(-0.3f, 0.3f) * s.Size, b = rng.Range(-0.3f, 0.3f) * s.Size;
        var from = westEast ? new Vector2(-half, a) : new Vector2(a, -half);
        var to = westEast ? new Vector2(half, b) : new Vector2(b, half);
        if (g.At(from) < g.At(to)) (from, to) = (to, from);

        // meander: waves across the straight line, pulled towards lower ground
        int count = (int)(Vector2.Distance(from, to) / 25) + 2;
        var along = Vector2.Normalize(to - from);
        var across = new Vector2(-along.Y, along.X);
        var wobble = new Noise(rng);
        var points = new List<Vector2>(count);
        float shift = 0;
        for (int i = 0; i < count; i++)
        {
            float t = i / (count - 1f), fade = MathF.Sin(t * MathF.PI);
            var mid = Vector2.Lerp(from, to, t);
            float best = shift, bestCost = float.MaxValue;
            for (int k = -2; k <= 2; k++)
            {
                float candidate = shift + k * 8;
                float cost = g.At(mid + across * candidate * fade) + Math.Abs(candidate) / s.Size * p.Relief * 0.8f + Math.Abs(k) * 0.05f;
                if (cost < bestCost) (best, bestCost) = (candidate, cost);
            }
            shift = Math.Clamp(best, -s.Size * 0.18f, s.Size * 0.18f);
            float meander = wobble.At(t * s.Size / 380, 0.5f) * 90 + wobble.At(t * s.Size / 150, 7.5f) * 25;
            points.Add(Vector2.Clamp(mid + across * (shift + meander) * fade, new(-half), new(half)));
        }
        points = Smooth(points, 3);

        var floor = new float[points.Count];
        float level = float.MaxValue;
        for (int i = 0; i < points.Count; i++) floor[i] = level = Math.Min(level, g.At(points[i]) - 1);

        float flat = 30 + rng.Range(0, 30), width = Math.Max(250, p.Relief / p.MaxSlope * 1.6f);
        // eased before the valley is cut, so that valley and water stay together
        Ease(points, floor, 0.012f);
        Valley(g, points, floor.Select(f => f + 0.8f).ToArray(), flat, width);
        return (points, floor);
    }

    /// <summary>
    /// Draws the ground towards the height of a water course: fully within <paramref name="flat"/>, then less and less.
    /// The hills keep their shape, they only grow flatter towards the water.
    /// </summary>
    internal static void Valley(Grid g, IReadOnlyList<Vector2> line, float[] levels, float flat, float width)
    {
        var (distance, value) = Spread(g, line, levels, flat + width);
        for (int i = 0; i < g.H.Length; i++)
        {
            if (distance[i] == float.MaxValue) continue;
            float t = Math.Clamp((distance[i] - flat) / width, 0, 1);
            g.H[i] = value[i] + (g.H[i] - value[i]) * t * t * (3 - 2 * t);
        }
    }

    /// <summary>For cells near a line: the distance to it and the line's value at the nearest point.</summary>
    private static (float[] Distance, float[] Value) Spread(Grid g, IReadOnlyList<Vector2> line, float[] values, float radius)
    {
        var distance = new float[g.H.Length];
        var value = new float[g.H.Length];
        Array.Fill(distance, float.MaxValue);
        radius = Math.Min(radius, g.Size);
        for (int i = 0; i + 1 < line.Count; i++)
        {
            Vector2 a = line[i], b = line[i + 1];
            int Index(float m) => Math.Clamp((int)((m + g.Size / 2) / g.Cell), 0, g.N - 1);
            for (int z = Index(Math.Min(a.Y, b.Y) - radius); z <= Index(Math.Max(a.Y, b.Y) + radius); z++)
            for (int x = Index(Math.Min(a.X, b.X) - radius); x <= Index(Math.Max(a.X, b.X) + radius); x++)
            {
                var (d, t) = Nearest(g.WorldOf(x, z), a, b);
                int c = z * g.N + x;
                if (d < distance[c] && d <= radius) (distance[c], value[c]) = (d, values[i] + (values[i + 1] - values[i]) * t);
            }
        }
        return (distance, value);
    }

    internal static (float Distance, float T) Nearest(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / Math.Max(1e-6f, ab.LengthSquared()), 0, 1);
        return (Vector2.Distance(p, a + ab * t), t);
    }

    private static List<Vector2> DigLakes(GeneratorSettings s, Grid g, Rng rng, int count, List<Vector2>? river)
    {
        var shape = new Noise(rng);
        var chosen = new List<(Vector2 At, float Radius)>();
        for (int lake = 0; lake < count; lake++)
        {
            float radius = rng.Range(60, 140) * (count == 1 ? 1.5f : 1);
            Vector2 best = default;
            float bestScore = float.MaxValue;
            for (int attempt = 0; attempt < 200; attempt++)
            {
                float margin = s.Size / 2f - radius * 1.6f;
                var at = new Vector2(rng.Range(-margin, margin), rng.Range(-margin, margin));
                if (river is not null && river.Any(q => Vector2.Distance(q, at) < radius + 160)) continue;
                if (chosen.Any(c => Vector2.Distance(c.At, at) < c.Radius + radius + 200)) continue;
                // flat places first: there a lake needs no dam and no deep hole
                var rim = Enumerable.Range(0, 12).Select(i => g.At(at + radius * 1.2f * new Vector2(MathF.Cos(i * MathF.PI / 6), MathF.Sin(i * MathF.PI / 6)))).ToList();
                float score = rim.Max() - rim.Min();
                if (score < bestScore) (best, bestScore) = (at, score);
            }
            if (bestScore == float.MaxValue) continue;
            chosen.Add((best, radius));

            float level = Enumerable.Range(0, 24).Min(i => g.At(best + radius * 1.25f * new Vector2(MathF.Cos(i * MathF.PI / 12), MathF.Sin(i * MathF.PI / 12)))) - 0.5f;
            for (int z = 0; z < g.N; z++)
            for (int x = 0; x < g.N; x++)
            {
                var d = g.WorldOf(x, z) - best;
                if (d.Length() > radius * 1.5f) continue;
                float angle = MathF.Atan2(d.Y, d.X);
                float edge = radius * (1 + 0.2f * shape.At(MathF.Cos(angle) * 0.8f + lake * 9, MathF.Sin(angle) * 0.8f));
                float inside = 1 - d.Length() / edge;
                if (inside > 0) g[x, z] = Math.Min(g[x, z], level - Math.Min(3, inside * 9));
            }
        }
        return chosen.Select(c => c.At).ToList();
    }

    /// <summary>Priority flood: fills every hollow up to where it overflows and records which way water leaves each cell.</summary>
    private static (float[] Filled, int[] Parent, int[] Order) Flood(Grid g)
    {
        int n = g.N;
        var filled = new float[n * n];
        var parent = new int[n * n];
        var order = new int[n * n];
        var seen = new bool[n * n];
        var queue = new PriorityQueue<int, (float, int)>();
        int tick = 0, done = 0;
        for (int i = 0; i < n * n; i++)
        {
            int x = i % n, z = i / n;
            if (x > 0 && z > 0 && x < n - 1 && z < n - 1) continue;
            (filled[i], parent[i], seen[i]) = (g.H[i], -1, true);
            queue.Enqueue(i, (g.H[i], tick++));
        }
        while (queue.TryDequeue(out int c, out _))
        {
            order[done++] = c;
            foreach (var (dx, dz) in Around)
            {
                int x = c % n + dx, z = c / n + dz;
                if (x < 0 || z < 0 || x >= n || z >= n || seen[z * n + x]) continue;
                int i = z * n + x;
                seen[i] = true;
                parent[i] = c;
                filled[i] = Math.Max(g.H[i], filled[c] + 0.002f);     // a tiny fall, so that water always has a way
                queue.Enqueue(i, (filled[i], tick++));
            }
        }
        return (filled, parent, order);
    }

    private static int[] FindLakes(Grid g, float[] filled, List<Lake> lakes, int wanted, List<Vector2> dug)
    {
        int n = g.N;
        var of = new int[n * n];
        if (wanted == 0) return of;
        var seen = new bool[n * n];
        var found = new List<(List<int> Cells, float Volume)>();
        bool Wet(int i) => filled[i] - g.H[i] > 0.6f;
        for (int i = 0; i < n * n; i++)
        {
            if (seen[i] || !Wet(i)) continue;
            var cells = new List<int> { i };
            seen[i] = true;
            float volume = 0;
            for (int k = 0; k < cells.Count; k++)
            {
                int c = cells[k];
                volume += filled[c] - g.H[c];
                foreach (var (dx, dz) in Around.Take(4))
                {
                    int x = c % n + dx, z = c / n + dz, j = z * n + x;
                    if (x < 0 || z < 0 || x >= n || z >= n || seen[j] || !Wet(j)) continue;
                    seen[j] = true;
                    cells.Add(j);
                }
            }
            if (cells.Count * g.Cell * g.Cell >= 4000) found.Add((cells, volume));
        }
        // the lakes that were dug come first, so that none of them is left behind as a dry pit
        bool Dug((List<int> Cells, float Volume) f) => f.Cells.Any(c => dug.Any(d => Vector2.Distance(g.WorldOf(c % n, c / n), d) < g.Cell * 1.5f));
        foreach (var (cells, _) in found.OrderByDescending(Dug).ThenByDescending(f => f.Volume).Take(wanted))
        {
            float level = cells.Min(c => filled[c]);
            foreach (var c in cells) of[c] = lakes.Count + 1;
            var centre = cells.Aggregate(Vector2.Zero, (sum, c) => sum + g.WorldOf(c % n, c / n)) / cells.Count;
            lakes.Add(new Lake(level, cells.Count * g.Cell * g.Cell, centre));
        }
        return of;
    }

    /// <summary>The river lies in the valley cut for it; its water follows the valley floor.</summary>
    private static void AddMain(Grid g, Result result, List<Vector2> course, float[] floor)
    {
        // never higher than the land beside it: the river must not run on a dam above a hollow
        var levels = new float[course.Count];
        float level = float.MaxValue;
        for (int i = 0; i < course.Count; i++)
        {
            var along = Vector2.Normalize(course[Math.Min(i + 1, course.Count - 1)] - course[Math.Max(i - 1, 0)]);
            var across = new Vector2(-along.Y, along.X);
            float land = Enumerable.Range(-8, 17).Min(k => g.At(course[i] + across * k * 8));
            levels[i] = level = Math.Min(level, Math.Min(floor[i] - 0.4f, land - 0.3f));
        }
        Ease(course, levels, 0.012f);
        var widths = course.Select((_, i) => 16 + 12f * i / course.Count).ToArray();
        result.Rivers.Add(new River([.. course], levels, widths, true) { End = RiverEnd.Edge });
    }

    /// <summary>Brooks where enough rain collects, followed downhill until they reach a river, a lake or the edge.</summary>
    private static void AddStreams(GeneratorSettings s, Profile p, Grid g, Result result, float[] filled, int[] parent, Rng rng)
    {
        int n = g.N;
        var next = new int[n * n];
        var rain = new float[n * n];
        for (int i = 0; i < n * n; i++)
        {
            int x = i % n, z = i / n, best = parent[i];
            float steepest = 0;
            if (best >= 0)
                foreach (var (dx, dz) in Around)
                {
                    int j = (z + dz) * n + x + dx;
                    float fall = (filled[i] - filled[j]) / (dx != 0 && dz != 0 ? 1.414f : 1);
                    if (fall > steepest) (steepest, best) = (fall, j);
                }
            next[i] = best;
            rain[i] = g.Cell * g.Cell;
        }
        // from high to low, every cell hands its water on
        foreach (var i in Enumerable.Range(0, n * n).OrderByDescending(i => filled[i]))
            if (next[i] >= 0) rain[next[i]] += rain[i];

        const float needed = 90_000, join = 70;
        var fed = new bool[n * n];
        for (int i = 0; i < n * n; i++)
            if (rain[i] >= needed && next[i] >= 0) fed[next[i]] = true;

        var paths = new List<List<int>>();
        for (int head = 0; head < n * n; head++)
        {
            if (rain[head] < needed || fed[head] || result.LakeOf[head] > 0) continue;
            var path = new List<int>();
            for (int c = head; c >= 0 && path.Count < n * 4; c = next[c]) path.Add(c);
            paths.Add(path);
        }

        var wobble = new Noise(rng);
        int wanted = s.Size > 3000 ? 9 : 4, added = 0;
        foreach (var path in paths.OrderByDescending(c => c.Count))
        {
            if (added >= wanted) break;
            var points = new List<Vector2>();
            var end = RiverEnd.Edge;
            float endLevel = float.MinValue;
            for (int k = 0; k < path.Count; k++)
            {
                int c = path[k];
                var at = g.WorldOf(c % n, c / n);
                if (result.LakeOf[c] > 0)
                {
                    points.Add(at);
                    (end, endLevel) = (RiverEnd.Lake, result.Lakes[result.LakeOf[c] - 1].Level);
                    break;
                }
                // a brook that comes close to another water flows into it and does not run along beside it
                if (NearestWater(result.Rivers, at) is { } near && near.Distance < join)
                {
                    points.Add(at);
                    points.Add(near.Point);
                    (end, endLevel) = (RiverEnd.River, near.Level);
                    break;
                }
                if (k % 6 == 0 || k == path.Count - 1) points.Add(at);
            }
            float length = 0;
            for (int i = 1; i < points.Count; i++) length += Vector2.Distance(points[i - 1], points[i]);
            if (length < 280) continue;

            points = Meander(Smooth(points, 3), wobble, added * 13.7f);
            var levels = new float[points.Count];
            float level = float.MaxValue;
            for (int i = 0; i < points.Count; i++) levels[i] = level = Math.Min(level, g.At(points[i]) - 0.7f);
            if (end != RiverEnd.Edge)
            {
                for (int i = 0; i < levels.Length; i++) levels[i] = Math.Max(levels[i], endLevel);
                levels[^1] = endLevel;
            }
            Ease(points, levels, Math.Max(0.06f, p.MaxSlope * 0.6f));
            // water does not climb: the brook only starts below the last place where it would have to cut deep
            int spring = Enumerable.Range(0, points.Count).LastOrDefault(i => g.At(points[i]) - levels[i] > 2.5f, -1) + 1;
            (points, levels) = (points[spring..], levels[spring..]);
            float left = 0;
            for (int i = 1; i < points.Count; i++) left += Vector2.Distance(points[i - 1], points[i]);
            if (left < 220) continue;
            var widths = points.Select((_, i) => 4 + 5f * i / points.Count).ToArray();
            result.Rivers.Add(new River([.. points], levels, widths, false) { End = end });
            added++;
        }
    }

    private static (float Distance, Vector2 Point, float Level)? NearestWater(List<River> rivers, Vector2 at)
    {
        (float Distance, Vector2 Point, float Level)? best = null;
        foreach (var river in rivers)
            for (int i = 0; i + 1 < river.Points.Length; i++)
            {
                var (distance, t) = Nearest(at, river.Points[i], river.Points[i + 1]);
                distance -= river.Widths[i] / 2;
                if (best is null || distance < best.Value.Distance)
                    best = (distance, Vector2.Lerp(river.Points[i], river.Points[i + 1], t), river.Levels[i] + (river.Levels[i + 1] - river.Levels[i]) * t);
            }
        return best;
    }

    /// <summary>Small bends, so that a brook does not follow the raster it was found on. Both ends stay.</summary>
    private static List<Vector2> Meander(List<Vector2> line, Noise noise, float offset)
    {
        var result = new List<Vector2>(line.Count);
        float way = 0;
        for (int i = 0; i < line.Count; i++)
        {
            if (i > 0) way += Vector2.Distance(line[i - 1], line[i]);
            var along = line[Math.Min(i + 1, line.Count - 1)] - line[Math.Max(i - 1, 0)];
            var across = along.LengthSquared() > 0 ? Vector2.Normalize(new Vector2(-along.Y, along.X)) : Vector2.Zero;
            float fade = Math.Min(1, Math.Min(i, line.Count - 1 - i) / 6f);
            result.Add(line[i] + across * fade * (noise.At(way / 90, offset) * 11 + noise.At(way / 33, offset + 3) * 4));
        }
        return result;
    }

    /// <summary>Rounds the corners (Chaikin), keeping both ends.</summary>
    internal static List<Vector2> Smooth(List<Vector2> line, int rounds)
    {
        for (int round = 0; round < rounds && line.Count > 2; round++)
        {
            var smooth = new List<Vector2> { line[0] };
            for (int i = 0; i + 1 < line.Count; i++)
            {
                smooth.Add(Vector2.Lerp(line[i], line[i + 1], 0.25f));
                smooth.Add(Vector2.Lerp(line[i], line[i + 1], 0.75f));
            }
            smooth.Add(line[^1]);
            line = smooth;
        }
        return line;
    }

    /// <summary>
    /// Shapes beds and banks. Every stretch of water sets a highest and a lowest ground around it; both change
    /// smoothly with the distance, so no steps appear where waters meet.
    /// </summary>
    /// <param name="reach">How far from the water the ground is adjusted.</param>
    /// <param name="cliff">Steepest slope of the sides.</param>
    public static void CarveChannels(Grid grid, List<River> rivers, float reach, float cliff)
    {
        const float bank = 0.45f, shore = 3, rise = 0.12f;
        var upper = new float[grid.H.Length];
        var lower = new float[grid.H.Length];
        Array.Fill(upper, float.MaxValue);
        Array.Fill(lower, float.MinValue);
        var near = new Dictionary<int, (float Distance, float Half, float Level)>();
        foreach (var river in rivers)
        {
            // every point goes by the nearest stretch of this water, or a falling brook would build walls
            near.Clear();
            for (int i = 0; i + 1 < river.Points.Length; i++)
            {
                Vector2 a = river.Points[i], b = river.Points[i + 1];
                float around = river.Widths[i + 1] / 2 + reach;
                int Index(float m) => Math.Clamp((int)((m + grid.Size / 2) / grid.Cell), 0, grid.N - 1);
                for (int z = Index(Math.Min(a.Y, b.Y) - around); z <= Index(Math.Max(a.Y, b.Y) + around); z++)
                for (int x = Index(Math.Min(a.X, b.X) - around); x <= Index(Math.Max(a.X, b.X) + around); x++)
                {
                    var (d, t) = Nearest(grid.WorldOf(x, z), a, b);
                    int c = z * grid.N + x;
                    if (d > around || near.TryGetValue(c, out var old) && old.Distance <= d) continue;
                    near[c] = (d, (river.Widths[i] + (river.Widths[i + 1] - river.Widths[i]) * t) / 2,
                               river.Levels[i] + (river.Levels[i + 1] - river.Levels[i]) * t);
                }
            }
            foreach (var (c, (d, half, level)) in near)
            {
                float outside = d - half;
                if (outside > reach) continue;
                float high, low;
                if (outside <= 0)
                {
                    // bed: deepest in the middle, shallow at the edge
                    high = level - 0.15f - Math.Min(1.8f, half * 0.15f) * Math.Min(1, -outside / Math.Max(1, half * 0.7f));
                    low = float.MinValue;
                }
                else if (outside < shore)
                    high = low = level - 0.15f + outside / shore * (bank + 0.15f);
                else
                {
                    high = level + bank + (outside - shore) * cliff;             // no cliffs
                    low = level + bank - Math.Max(0, outside - 2 * shore) * rise;     // no dam walls
                }
                upper[c] = Math.Min(upper[c], high);
                lower[c] = Math.Max(lower[c], low);
            }
        }
        // the upper limit comes last: a bed always stays a bed
        for (int c = 0; c < grid.H.Length; c++) grid.H[c] = Math.Min(Math.Max(grid.H[c], lower[c]), upper[c]);
    }

    /// <summary>Lowers levels upstream so that no water falls more steeply than <paramref name="fall"/> per metre.</summary>
    private static void Ease(IReadOnlyList<Vector2> points, float[] levels, float fall)
    {
        for (int i = levels.Length - 2; i >= 0; i--)
            levels[i] = Math.Min(levels[i], levels[i + 1] + fall * Vector2.Distance(points[i], points[i + 1]));
    }
}
