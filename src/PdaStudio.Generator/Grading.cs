using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>Shapes the ground for what stands on it: level places for villages, smooth beds for roads.</summary>
internal static class Grading
{
    /// <summary>A village stands on an even, slightly tilted area that runs softly into the land around.</summary>
    public static void Villages(Grid g, Planner plan, List<Village> villages)
    {
        foreach (var village in villages)
        {
            float inner = village.Radius, outer = village.Radius + Math.Min(village.Radius * 1.2f, 220);
            // the plane that fits the ground best, tilted by 2 % at most
            double sum = 0, sx = 0, sz = 0, xx = 0, zz = 0;
            int count = 0;
            foreach (var (i, offset) in Around(g, village.Centre, inner))
            {
                sum += g.H[i]; sx += offset.X * g.H[i]; sz += offset.Y * g.H[i];
                xx += offset.X * offset.X; zz += offset.Y * offset.Y;
                count++;
            }
            if (count == 0) continue;
            var tilt = new Vector2((float)(sx / Math.Max(1, xx)), (float)(sz / Math.Max(1, zz)));
            if (tilt.Length() > 0.02f) tilt *= 0.02f / tilt.Length();
            float mean = (float)(sum / count);

            foreach (var (i, offset) in Around(g, village.Centre, outer))
            {
                var at = village.Centre + offset;
                int c = plan.CellOf(at);
                float water = Math.Clamp((plan.WaterDistance[c] - 12) / 40, 0, 1);       // banks stay as they are
                float t = Math.Clamp((offset.Length() - inner) / (outer - inner), 0, 1);
                float weight = (1 - t * t * (3 - 2 * t)) * water;
                if (weight <= 0) continue;
                float flat = mean + Vector2.Dot(tilt, offset);
                if (plan.WaterDistance[c] < 120) flat = Math.Max(flat, plan.WaterLevel[c] + 0.8f);
                g.H[i] += (flat - g.H[i]) * weight;
            }
        }
    }

    private static IEnumerable<(int Cell, Vector2 Offset)> Around(Grid g, Vector2 centre, float radius)
    {
        int Index(float m) => Math.Clamp((int)((m + g.Size / 2) / g.Cell), 0, g.N - 1);
        for (int z = Index(centre.Y - radius); z <= Index(centre.Y + radius); z++)
        for (int x = Index(centre.X - radius); x <= Index(centre.X + radius); x++)
        {
            var offset = g.WorldOf(x, z) - centre;
            if (offset.Length() <= radius) yield return (z * g.N + x, offset);
        }
    }

    /// <summary>Level yards at the height of the road they lie on, running softly into the land around.</summary>
    public static void Sites(Grid g, Planner plan, List<Site> sites, List<Road> roads, float side)
    {
        var drives = roads.Where(r => r.Drive).ToList();
        roads = [.. roads.Where(r => !r.Drive)];
        foreach (var site in sites)
        {
            float level = 0, closest = float.MaxValue;
            foreach (var road in roads)
                for (int i = 0; i + 1 < road.Points.Length; i++)
                {
                    var (d, t) = WaterStage.Nearest(site.Centre, road.Points[i], road.Points[i + 1]);
                    if (d < closest) (closest, level) = (d, road.Heights[i] + (road.Heights[i + 1] - road.Heights[i]) * t);
                }
            if (closest == float.MaxValue) level = g.At(site.Centre);
            // a yard with its own drive lies at the height where that leaves the road, so that the drive stays flat
            if (drives.FirstOrDefault(d => site.Distance(d.Points[^1]) < 0.5f) is { } own) level = own.Heights[0];

            const float reach = 72;      // large yards need long, soft banks
            var near = roads.SelectMany(r => Enumerable.Range(0, r.Points.Length - 1)
                .Where(i => Vector2.Distance(r.Points[i], site.Centre) < site.Length + site.Depth + reach)
                .Select(i => (A: r.Points[i], B: r.Points[i + 1], Half: r.Width / 2 + 5))).ToList();
            foreach (var (i, offset) in Around(g, site.Centre, (site.Length + site.Depth) / 2 + reach))
            {
                var at = site.Centre + offset;
                float away = site.Distance(at);
                if (away > reach || near.Any(s => WaterStage.Nearest(at, s.A, s.B).Distance < s.Half)) continue;
                if (plan.WaterDistance[plan.CellOf(at)] < 8) continue;
                float margin = away * side;
                g.H[i] = Math.Clamp(g.H[i], level - margin, level + margin);
            }
        }
        // a drive runs evenly from the height of its road to that of the yard it has reached
        foreach (var drive in drives)
        {
            float from = drive.Heights[0], to = g.At(drive.Points[^1]);
            drive.Heights = [.. drive.Points.Select((_, i) => from + (to - from) * i / (drive.Points.Length - 1))];
        }
    }

    /// <summary>
    /// Gives every road its height line (smooth, not steeper than allowed, level with the roads it meets), turns the
    /// stretches over water into bridges and moves the ground to the road: level across, soft slopes beside it.
    /// </summary>
    /// <param name="beside">Roads that have their height already and stay as they are.</param>
    public static List<Bridge> Roads(Grid g, Planner plan, List<Road> roads, List<River> rivers, float side, List<Road>? beside = null)
    {
        var bridges = new List<Bridge>();
        var graded = new List<Road>(beside ?? []);
        foreach (var road in roads)
        {
            var points = road.Points;
            int n = points.Length;
            var wet = new bool[n];
            for (int i = 0; i < n; i++)
                wet[i] = rivers.Any(r => Enumerable.Range(0, r.Points.Length - 1)
                    .Any(k => WaterStage.Nearest(points[i], r.Points[k], r.Points[k + 1]).Distance < r.Widths[k] / 2 + 2.5f));

            var height = new float[n];
            for (int i = 0; i < n; i++) height[i] = g.At(points[i]);
            var spans = new List<(int A, int B)>();
            for (int i = 0; i < n; i++)
            {
                if (!wet[i]) continue;
                int a = i;
                while (i + 1 < n && (wet[i + 1] || i + 3 < n && (wet[i + 2] || wet[i + 3]))) i++;
                spans.Add((Math.Max(0, a - 2), Math.Min(n - 1, i + 2)));
            }
            foreach (var (a, b) in spans)
            {
                // a bridge is straight and clear of the water
                for (int i = a + 1; i < b; i++) points[i] = Vector2.Lerp(points[a], points[b], (i - a) / (float)(b - a));
                float water = plan.WaterLevel[plan.CellOf(points[(a + b) / 2])];
                height[a] = Math.Max(height[a], water + 1.6f);
                height[b] = Math.Max(height[b], water + 1.6f);
                for (int i = a + 1; i < b; i++) height[i] = height[a] + (height[b] - height[a]) * (i - a) / (b - a);
            }

            // even out bumps over about 60 m
            var smooth = (float[])height.Clone();
            int window = road.Kind == RoadKind.Main ? 6 : 3;
            for (int i = 1; i + 1 < n; i++)
            {
                int w = Math.Min(window, Math.Min(i, n - 1 - i));
                float total = 0;
                for (int k = -w; k <= w; k++) total += height[i + k];
                smooth[i] = total / (2 * w + 1);
                int c = plan.CellOf(points[i]);
                if (plan.WaterDistance[c] < 60) smooth[i] = Math.Max(smooth[i], plan.WaterLevel[c] + 0.8f);
            }

            // beside a road that already has its height, this one may only differ as far as a gentle slope between them allows
            var low = new float[n];
            var high = new float[n];
            Array.Fill(low, float.MinValue);
            Array.Fill(high, float.MaxValue);
            foreach (var other in graded)
                for (int i = 0; i < n; i++)
                    for (int k = 0; k + 1 < other.Points.Length; k++)
                    {
                        var (d, t) = WaterStage.Nearest(points[i], other.Points[k], other.Points[k + 1]);
                        float gap = d - (road.Width + other.Width) / 2 - 2;
                        if (gap > 40) continue;
                        float there = other.Heights[k] + (other.Heights[k + 1] - other.Heights[k]) * t;
                        float free = Math.Max(0, gap) * 0.15f;
                        low[i] = Math.Max(low[i], there - free);
                        high[i] = Math.Min(high[i], there + free);
                    }
            var fix = new float?[n];
            for (int i = 0; i < n; i++)
            {
                if (low[i] >= high[i] - 0.05f) fix[i] = smooth[i] = (low[i] + high[i]) / 2;     // on a junction
                else smooth[i] = Math.Clamp(smooth[i], low[i], high[i]);
            }

            Limit(points, smooth, fix, road.MaxSlope);
            road.Heights = smooth;
            graded.Add(road);
            foreach (var (a, b) in spans) bridges.Add(new Bridge(points[a], points[b], smooth[a], smooth[b], road.Width + 3));
        }
        if (beside is null) Shape(g, plan, roads, bridges, side);
        else Shape(g, plan, [.. beside, .. roads], bridges, side, only: roads);
        return bridges;
    }

    /// <summary>No stretch steeper than allowed; fixed points (junctions) keep their height.</summary>
    private static void Limit(Vector2[] points, float[] height, float?[] fix, float slope)
    {
        for (int round = 0; round < 60; round++)
        {
            bool moved = false;
            for (int pass = 0; pass < 2; pass++)
                for (int k = 1; k < points.Length; k++)
                {
                    int i = pass == 0 ? k : points.Length - 1 - k, from = pass == 0 ? i - 1 : i + 1;
                    float most = slope * 0.95f * Vector2.Distance(points[i], points[from]);
                    float over = Math.Abs(height[i] - height[from]) - most;
                    if (over <= 0.001f) continue;
                    float way = Math.Sign(height[i] - height[from]) * over;
                    if (fix[i] is null) height[i] -= way;
                    else if (fix[from] is null) height[from] += way;
                    else continue;
                    moved = true;
                }
            if (!moved) return;
        }
    }

    /// <summary>How far beside a road the ground may still be moved to it.</summary>
    private const float Reach = 48;

    /// <summary>
    /// Moves the ground to the roads: level across the carriageway and its verge, beside it a bank that leaves the
    /// road without an edge and runs out into the land without one. A bank is never steeper than <paramref name="side"/>.
    /// </summary>
    /// <param name="only">If given, only the ground near these roads moves.</param>
    public static void Shape(Grid g, Planner plan, List<Road> roads, List<Bridge> bridges, float side,
        IReadOnlyList<Road>? only = null)
    {
        var near = only is null ? null : Distances(g, only, bridges, Reach);
        var outside = new float[g.H.Length];        // from the nearest verge
        var target = new float[g.H.Length];         // the height of that road
        var weight = new float[g.H.Length];         // where roads are close together, their heights blend
        var total = new float[g.H.Length];
        Array.Fill(outside, float.MaxValue);
        var own = new float[g.H.Length];
        var height = new float[g.H.Length];
        Array.Fill(own, float.MaxValue);
        var touched = new List<int>();
        foreach (var road in roads)
        {
            foreach (var (c, o, level) in Beside(g, road, bridges, Reach))
            {
                if (o >= own[c]) continue;
                if (own[c] == float.MaxValue) touched.Add(c);
                (own[c], height[c]) = (o, level);
            }
            foreach (int c in touched)
            {
                float gap = Math.Max(0, own[c]), w = 1 / (gap * gap + 0.05f);
                weight[c] += w;
                total[c] += w * height[c];
                if (own[c] < outside[c]) (outside[c], target[c]) = (own[c], height[c]);
                own[c] = float.MaxValue;
            }
            touched.Clear();
        }
        for (int c = 0; c < g.H.Length; c++)
        {
            if (outside[c] == float.MaxValue || near is not null && near[c] == float.MaxValue) continue;
            var at = g.WorldOf(c % g.N, c / g.N);
            float water = WaterAt(plan, at);
            if (water < 6) continue;                // never into the water
            if (outside[c] <= 0) { g.H[c] = target[c]; continue; }
            float level = total[c] / weight[c], rise = g.H[c] - level;
            // how far the ground may differ from the road here: a round shoulder first, then as steep as the landscape
            float margin = side * outside[c] * outside[c] / (outside[c] + 4);
            // the foot of the bank is rounded too: the ground bends into the slope instead of hitting it
            float knee = Math.Min(margin, 2.5f), size = Math.Abs(rise);
            if (size > margin - knee)
                size = size >= margin + knee || knee <= 0 ? margin : size - (size - margin + knee) * (size - margin + knee) / (4 * knee);
            float shaped = level + MathF.CopySign(size, rise);
            g.H[c] += (shaped - g.H[c]) * Math.Clamp((water - 6) / 10, 0, 1);     // banks of waters stay as they are
        }
    }

    /// <summary>
    /// Takes the last edges out of the ground beside the roads (where banks meet each other, yards or the limit of
    /// steepness). The roads themselves and the ground at the water stay as they are.
    /// </summary>
    public static void Soften(Grid g, Planner plan, IReadOnlyList<Road> roads, List<Bridge> bridges, IReadOnlyList<Road>? only = null)
    {
        const float wide = 20;
        var outside = Distances(g, roads, bridges, wide);
        var near = only is null ? null : Distances(g, only, bridges, Reach);
        int n = g.N;
        var cells = new List<(int Cell, float Strength)>();
        for (int z = 1; z + 1 < n; z++)
        for (int x = 1; x + 1 < n; x++)
        {
            int c = z * n + x;
            float o = outside[c];
            if (o <= 0 || o > wide || near is not null && near[c] == float.MaxValue) continue;
            float water = WaterAt(plan, g.WorldOf(x, z));
            float strength = Math.Min(Math.Clamp((wide - o) / 6, 0, 1), Math.Clamp((water - 6) / 8, 0, 1));
            if (strength > 0) cells.Add((c, strength));
        }
        var next = new float[cells.Count];
        for (int pass = 0; pass < 8; pass++)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                int c = cells[i].Cell;
                float mean = (4 * g.H[c] + 2 * (g.H[c - 1] + g.H[c + 1] + g.H[c - n] + g.H[c + n])
                              + g.H[c - n - 1] + g.H[c - n + 1] + g.H[c + n - 1] + g.H[c + n + 1]) / 16;
                next[i] = g.H[c] + (mean - g.H[c]) * cells[i].Strength;
            }
            for (int i = 0; i < cells.Count; i++) g.H[cells[i].Cell] = next[i];
        }
    }

    /// <summary>
    /// The land is worked out on a coarse raster and would show it as steps and ripples. Away from ways, yards and
    /// water, which keep their shape, the fine ground is smoothed over that raster.
    /// </summary>
    public static void Even(Grid g, Planner plan, IReadOnlyList<Road> roads, IReadOnlyList<Site> sites, List<Bridge> bridges)
    {
        const float wide = 12;
        var outside = Distances(g, roads, bridges, wide);
        var smooth = new Grid(g.N, g.Size);
        g.H.CopyTo(smooth.H, 0);
        int radius = Math.Max(2, (int)MathF.Round(8 / g.Cell));
        for (int pass = 0; pass < 3; pass++) Box(smooth, radius);
        int n = g.N;
        Parallel.For(0, n, z =>
        {
            for (int x = 0; x < n; x++)
            {
                int c = z * n + x;
                var at = g.WorldOf(x, z);
                // the road itself and its verge stay; ways further than the reach do not count
                float way = outside[c] == float.MaxValue ? 1 : Math.Clamp(outside[c] / wide, 0, 1);
                float strength = Math.Min(way, Math.Clamp((WaterAt(plan, at) - 6) / 10, 0, 1));
                foreach (var site in sites)
                    if (Math.Abs(site.Centre.X - at.X) < site.Length + 16 && Math.Abs(site.Centre.Y - at.Y) < site.Length + 16)
                        strength = Math.Min(strength, Math.Clamp(site.Distance(at) / 14, 0, 1));
                if (strength > 0) g.H[c] += (smooth.H[c] - g.H[c]) * strength;
            }
        });
    }

    /// <summary>Mean over a square around every point, first along the rows, then along the columns.</summary>
    private static void Box(Grid g, int radius)
    {
        int n = g.N;
        for (int turn = 0; turn < 2; turn++)
        {
            int stride = turn == 0 ? 1 : n, line = turn == 0 ? n : 1;
            Parallel.For(0, n, k =>
            {
                var from = new float[n];
                for (int i = 0; i < n; i++) from[i] = g.H[k * line + i * stride];
                double sum = 0;
                for (int i = -radius; i <= radius; i++) sum += from[Math.Clamp(i, 0, n - 1)];
                for (int i = 0; i < n; i++)
                {
                    g.H[k * line + i * stride] = (float)(sum / (2 * radius + 1));
                    sum += from[Math.Min(n - 1, i + radius + 1)] - from[Math.Max(0, i - radius)];
                }
            });
        }
    }

    /// <summary>The cells beside a road with their distance from its verge and the road's height there.</summary>
    private static IEnumerable<(int Cell, float Outside, float Level)> Beside(Grid g, Road road, List<Bridge> bridges, float reach)
    {
        int Index(float m) => Math.Clamp((int)((m + g.Size / 2) / g.Cell), 0, g.N - 1);
        for (int i = 0; i + 1 < road.Points.Length; i++)
        {
            Vector2 a = road.Points[i], b = road.Points[i + 1];
            if (bridges.Any(s => Vector2.Distance((a + b) / 2, s.From) + Vector2.Distance((a + b) / 2, s.To) < Vector2.Distance(s.From, s.To) + 0.5f))
                continue;       // the ground under a bridge stays
            float around = road.Width / 2 + 1 + reach;
            for (int z = Index(Math.Min(a.Y, b.Y) - around); z <= Index(Math.Max(a.Y, b.Y) + around); z++)
            for (int x = Index(Math.Min(a.X, b.X) - around); x <= Index(Math.Max(a.X, b.X) + around); x++)
            {
                var (d, t) = WaterStage.Nearest(g.WorldOf(x, z), a, b);
                float o = d - road.Width / 2 - 1;        // one metre of level verge
                if (o <= reach) yield return (z * g.N + x, o, road.Heights.Length > i + 1 ? road.Heights[i] + (road.Heights[i + 1] - road.Heights[i]) * t : 0);
            }
        }
    }

    private static float[] Distances(Grid g, IReadOnlyList<Road> roads, List<Bridge> bridges, float reach)
    {
        var outside = new float[g.H.Length];
        Array.Fill(outside, float.MaxValue);
        foreach (var road in roads)
            foreach (var (c, o, _) in Beside(g, road, bridges, reach))
                outside[c] = Math.Min(outside[c], o);
        return outside;
    }

    /// <summary>The distance to water between the cells of the planner, without steps.</summary>
    private static float WaterAt(Planner plan, Vector2 p)
    {
        float x = Math.Clamp((p.X + plan.Size / 2) / Planner.Cell, 0, plan.N - 1.001f);
        float z = Math.Clamp((p.Y + plan.Size / 2) / Planner.Cell, 0, plan.N - 1.001f);
        int ix = (int)x, iz = (int)z;
        float D(int dx, int dz) => Math.Min(100, plan.WaterDistance[(iz + dz) * plan.N + ix + dx]);
        return float.Lerp(float.Lerp(D(0, 0), D(1, 0), x - ix), float.Lerp(D(0, 1), D(1, 1), x - ix), z - iz);
    }
}
