using System.Numerics;

namespace PdaStudio.Core;

/// <summary>The outer boundary of a set of raster cells, for woods and lakes that are known cell by cell.</summary>
public static class CellOutline
{
    /// <param name="cells">Cells as z * width + x.</param>
    /// <param name="corner">World position of the grid corner (x, z); cell (x, z) reaches to corner (x + 1, z + 1).</param>
    /// <returns>Holes and detached parts are left out: the loop that encloses the most.</returns>
    public static Vector2[] Trace(IReadOnlyCollection<int> cells, int width, Func<int, int, Vector2> corner)
    {
        var inside = cells as HashSet<int> ?? [.. cells];
        bool Has(int x, int z) => x >= 0 && x < width && z >= 0 && inside.Contains(z * width + x);

        // every side towards a cell outside the set, all directed the same way round
        var next = new Dictionary<(int X, int Z), List<(int X, int Z)>>();
        void Edge(int x0, int z0, int x1, int z1)
        {
            if (!next.TryGetValue((x0, z0), out var list)) next[(x0, z0)] = list = [];
            list.Add((x1, z1));
        }
        foreach (var cell in inside)
        {
            int x = cell % width, z = cell / width;
            if (!Has(x, z - 1)) Edge(x, z, x + 1, z);
            if (!Has(x + 1, z)) Edge(x + 1, z, x + 1, z + 1);
            if (!Has(x, z + 1)) Edge(x + 1, z + 1, x, z + 1);
            if (!Has(x - 1, z)) Edge(x, z + 1, x, z);
        }

        List<(int X, int Z)> best = [];
        long most = 0;
        while (next.Count > 0)
        {
            var start = next.Keys.First();
            var loop = new List<(int X, int Z)>();
            var at = start;
            do
            {
                loop.Add(at);
                var list = next[at];
                var to = list[^1];
                list.RemoveAt(list.Count - 1);
                if (list.Count == 0) next.Remove(at);
                at = to;
            }
            while (at != start && next.ContainsKey(at));

            long area = 0;
            for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++) area += (long)loop[j].X * loop[i].Z - (long)loop[i].X * loop[j].Z;
            if (Math.Abs(area) > most) (most, best) = (Math.Abs(area), loop);
        }

        // only the corners where the direction changes
        return best.Where((p, i) =>
        {
            var before = best[(i + best.Count - 1) % best.Count];
            var after = best[(i + 1) % best.Count];
            return (p.X - before.X) * (after.Z - p.Z) != (p.Z - before.Z) * (after.X - p.X);
        }).Select(p => corner(p.X, p.Z)).ToArray();
    }
}
