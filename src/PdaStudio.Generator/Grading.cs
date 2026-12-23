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

    /// <param name="only">If given, only the ground near these roads moves.</param>
    public static void Shape(Grid g, Planner plan, List<Road> roads, List<Bridge> bridges, float side, bool carriageways = false,
        IReadOnlyList<Road>? only = null)
    {
        const float reach = 40;
        var near = only is null ? null : new bool[g.H.Length];
        foreach (var road in only ?? [])
            for (int i = 0; i + 1 < road.Points.Length; i++)
                foreach (var (c, _) in Around(g, (road.Points[i] + road.Points[i + 1]) / 2,
                             Vector2.Distance(road.Points[i], road.Points[i + 1]) / 2 + road.Width / 2 + reach))
                    near![c] = true;
        var outside = new float[g.H.Length];
        var target = new float[g.H.Length];
        Array.Fill(outside, float.MaxValue);
        foreach (var road in roads)
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                Vector2 a = road.Points[i], b = road.Points[i + 1];
                if (bridges.Any(s => Vector2.Distance((a + b) / 2, s.From) + Vector2.Distance((a + b) / 2, s.To) < Vector2.Distance(s.From, s.To) + 0.5f))
                    continue;       // the ground under a bridge stays
                float around = road.Width / 2 + reach;
                int Index(float m) => Math.Clamp((int)((m + g.Size / 2) / g.Cell), 0, g.N - 1);
                for (int z = Index(Math.Min(a.Y, b.Y) - around); z <= Index(Math.Max(a.Y, b.Y) + around); z++)
                for (int x = Index(Math.Min(a.X, b.X) - around); x <= Index(Math.Max(a.X, b.X) + around); x++)
                {
                    var (d, t) = WaterStage.Nearest(g.WorldOf(x, z), a, b);
                    float o = d - road.Width / 2 - 1;        // one metre of level verge
                    int c = z * g.N + x;
                    if (o > reach || o >= outside[c]) continue;
                    outside[c] = o;
                    target[c] = road.Heights[i] + (road.Heights[i + 1] - road.Heights[i]) * t;
                }
            }
        for (int c = 0; c < g.H.Length; c++)
        {
            if (outside[c] == float.MaxValue || near is not null && !near[c]) continue;
            int p = plan.CellOf(g.WorldOf(c % g.N, c / g.N));
            if (plan.WaterDistance[p] < 6) continue;       // never into the water
            if (outside[c] > 0 && (carriageways || plan.WaterDistance[p] < 14)) continue;
            float margin = Math.Max(0, outside[c]) * side;
            g.H[c] = Math.Clamp(g.H[c], target[c] - margin, target[c] + margin);
        }
    }
}
