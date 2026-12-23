using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>A coarse raster over the finished terrain: where the water is, how high the ground lies, where roads run.</summary>
internal sealed class Planner
{
    public const float Cell = 8;
    public readonly int N;
    public readonly float Size;
    public readonly float[] Height;
    public readonly bool[] River, Lake, Road;
    /// <summary>Metres to the nearest water and the level of that water.</summary>
    public readonly float[] WaterDistance, WaterLevel;

    public Planner(Grid fine, List<River> rivers, List<Lake> lakes, int[] lakeOf, int lakeGrid)
    {
        Size = fine.Size;
        N = (int)(Size / Cell) + 1;
        Height = new float[N * N];
        River = new bool[N * N];
        Lake = new bool[N * N];
        Road = new bool[N * N];
        WaterDistance = new float[N * N];
        WaterLevel = new float[N * N];
        Array.Fill(WaterDistance, float.MaxValue);
        var queue = new PriorityQueue<(int Cell, int Source), float>();
        var source = new Vector2[N * N];

        for (int i = 0; i < N * N; i++)
        {
            var at = At(i);
            Height[i] = fine.At(at);
            int lx = Math.Clamp((int)MathF.Round((at.X + Size / 2) / Size * (lakeGrid - 1)), 0, lakeGrid - 1);
            int lz = Math.Clamp((int)MathF.Round((at.Y + Size / 2) / Size * (lakeGrid - 1)), 0, lakeGrid - 1);
            int lake = lakeOf[lz * lakeGrid + lx];
            if (lake > 0)
            {
                Lake[i] = true;
                (WaterDistance[i], WaterLevel[i], source[i]) = (0, lakes[lake - 1].Level, at);
                queue.Enqueue((i, i), 0);
            }
        }
        foreach (var river in rivers)
            for (int k = 0; k + 1 < river.Points.Length; k++)
            {
                Vector2 a = river.Points[k], b = river.Points[k + 1];
                float half = river.Widths[k] / 2 + 2;
                int Index(float m) => Math.Clamp((int)MathF.Round((m + Size / 2) / Cell), 0, N - 1);
                for (int z = Index(Math.Min(a.Y, b.Y) - half); z <= Index(Math.Max(a.Y, b.Y) + half); z++)
                for (int x = Index(Math.Min(a.X, b.X) - half); x <= Index(Math.Max(a.X, b.X) + half); x++)
                {
                    int i = z * N + x;
                    var (distance, t) = WaterStage.Nearest(At(i), a, b);
                    if (distance > half + Cell * 0.5f || River[i]) continue;
                    River[i] = true;
                    (WaterDistance[i], WaterLevel[i], source[i]) = (0, river.Levels[k] + (river.Levels[k + 1] - river.Levels[k]) * t, At(i));
                    queue.Enqueue((i, i), 0);
                }
            }
        while (queue.TryDequeue(out var item, out float distance))
        {
            if (distance > WaterDistance[item.Cell]) continue;
            foreach (var next in Neighbours(item.Cell))
            {
                float d = Vector2.Distance(At(next), source[item.Source]);
                if (d >= WaterDistance[next] || d > 250) continue;
                (WaterDistance[next], WaterLevel[next]) = (d, WaterLevel[item.Source]);
                queue.Enqueue((next, item.Source), d);
            }
        }
    }

    public Vector2 At(int i) => new(i % N * Cell - Size / 2, i / N * Cell - Size / 2);

    public int CellOf(Vector2 p) =>
        Math.Clamp((int)MathF.Round((p.Y + Size / 2) / Cell), 0, N - 1) * N + Math.Clamp((int)MathF.Round((p.X + Size / 2) / Cell), 0, N - 1);

    public IEnumerable<int> Neighbours(int c)
    {
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int x = c % N + dx, z = c / N + dz;
            if ((dx | dz) != 0 && x >= 0 && z >= 0 && x < N && z < N) yield return z * N + x;
        }
    }

    /// <summary>Height difference per metre around a cell.</summary>
    public float Slope(int c)
    {
        int x = c % N, z = c / N;
        float dx = (Height[z * N + Math.Min(x + 1, N - 1)] - Height[z * N + Math.Max(x - 1, 0)]) / (2 * Cell);
        float dz = (Height[Math.Min(z + 1, N - 1) * N + x] - Height[Math.Max(z - 1, 0) * N + x]) / (2 * Cell);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private static readonly (int X, int Z)[] Steps =
    [
        (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1),
        (2, 1), (-2, 1), (2, -1), (-2, -1), (1, 2), (-1, 2), (1, -2), (-1, -2),
    ];

    /// <summary>
    /// The cheapest way from any start to the goal. Steep ground, water and banks cost extra, lakes are closed,
    /// existing roads are cheap, so that new ways join them.
    /// </summary>
    public List<int>? Route(IEnumerable<int> starts, int goal, float maxSlope)
    {
        var cost = new float[N * N];
        var from = new int[N * N];
        Array.Fill(cost, float.MaxValue);
        var queue = new PriorityQueue<int, float>();
        var target = At(goal);
        float Guess(int c) => Vector2.Distance(At(c), target) * 0.5f;
        foreach (var start in starts)
        {
            (cost[start], from[start]) = (0, -1);
            queue.Enqueue(start, Guess(start));
        }
        while (queue.TryDequeue(out int c, out float priority))
        {
            if (c == goal)
            {
                var path = new List<int>();
                for (int k = goal; k >= 0; k = from[k]) path.Add(k);
                path.Reverse();
                return path;
            }
            if (priority > cost[c] + Guess(c) + 0.01f) continue;
            foreach (var (dx, dz) in Steps)
            {
                int x = c % N + dx, z = c / N + dz;
                if (x < 0 || z < 0 || x >= N || z >= N) continue;
                int next = z * N + x;
                int mid = (c / N + dz / 2) * N + c % N + dx / 2;
                if (Lake[next] || Lake[mid]) continue;
                float length = Cell * MathF.Sqrt(dx * dx + dz * dz);
                float slope = Math.Abs(Height[next] - Height[c]) / length / maxSlope;
                bool wet = River[next] || River[mid];
                float factor = wet ? 9 : 1 + 3 * slope * slope + (slope > 1 ? 25 * (slope - 1) : 0) + 4 * Math.Max(0, Slope(next) - maxSlope * 2);
                if (!wet && WaterDistance[next] < 20) factor += 1.5f;
                if (x < 3 || z < 3 || x >= N - 3 || z >= N - 3) factor += 2;       // not along the map edge
                if (Road[next] && Road[c]) factor *= 0.4f;
                float total = cost[c] + length * factor;
                if (total >= cost[next]) continue;
                (cost[next], from[next]) = (total, c);
                queue.Enqueue(next, total + Guess(next));
            }
        }
        return null;
    }
}
