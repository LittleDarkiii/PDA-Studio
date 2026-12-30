using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>
/// The roads of the map data are traced by hand and lie a few metres beside the real ones. A surveyed height model of
/// about one metre shows the carriageway with its shoulders and ditches, so each line is moved sideways onto it.
/// Where the ground shows nothing, a line stays where the data has it.
/// </summary>
public static class RoadSnap
{
    /// <summary>One piece of a way. <paramref name="Rank"/>: at a junction the lowest rank says where the joint goes;
    /// a fixed piece (a bridge, a track) is not searched and only follows its joints.</summary>
    public sealed record Line(Vector2[] Points, float Width, int Rank, bool Fixed = false);

    private const float Most = 9, Step = 0.5f, Reach = 30;
    private const int States = (int)(2 * Most / Step) + 1;

    public static List<Vector2[]> Apply(IReadOnlyList<Line> lines, Func<Vector2, float> ground, IReadOnlyList<Vector2[]> buildings)
    {
        var houses = Buckets(buildings);
        var moves = new Vector2[lines.Count][];
        Parallel.For(0, lines.Count, l => moves[l] = lines[l].Fixed ? new Vector2[lines[l].Points.Length] : Search(lines[l], ground, houses));

        // ways that share a point of the map data still share it afterwards: the better road says where it goes
        static (int, int) Key(Vector2 p) => ((int)MathF.Round(p.X * 5), (int)MathF.Round(p.Y * 5));
        var joints = new Dictionary<(int, int), List<(int Line, int Point)>>();
        for (int l = 0; l < lines.Count; l++)
            for (int i = 0; i < lines[l].Points.Length; i++)
            {
                var key = Key(lines[l].Points[i]);
                (joints.TryGetValue(key, out var there) ? there : joints[key] = []).Add((l, i));
            }
        var pins = new Dictionary<int, List<(int Point, Vector2 Difference)>>();
        foreach (var joint in joints.Values.Where(j => j.Select(x => x.Line).Distinct().Count() > 1))
        {
            var leader = joint.OrderBy(j => lines[j.Line].Rank).ThenByDescending(j => lines[j.Line].Points.Length).ThenBy(j => j.Line).First();
            var move = moves[leader.Line][leader.Point];
            foreach (var (l, i) in joint)
                (pins.TryGetValue(l, out var list) ? list : pins[l] = []).Add((i, move - moves[l][i]));
        }

        var moved = new List<Vector2[]>(lines.Count);
        for (int l = 0; l < lines.Count; l++)
        {
            var points = lines[l].Points;
            var along = new float[points.Length];
            for (int i = 1; i < points.Length; i++) along[i] = along[i - 1] + Vector2.Distance(points[i - 1], points[i]);
            var here = pins.GetValueOrDefault(l);
            moved.Add([.. points.Select((p, i) =>
            {
                var move = moves[l][i];
                if (here is null) return p + move;
                // the difference at a joint fades out along the way
                float weights = 0, most = 0;
                var sum = Vector2.Zero;
                foreach (var (at, difference) in here)
                {
                    float fade = 1 - MathF.Abs(along[i] - along[at]) / Reach;
                    if (at == i) return p + move + difference;
                    if (fade <= 0) continue;
                    float w = fade * fade / MathF.Max(MathF.Abs(along[i] - along[at]), 0.1f);
                    sum += difference * fade * w;
                    weights += w;
                    most = MathF.Max(most, fade);
                }
                return p + move + (weights > 0 ? sum / weights : Vector2.Zero);
            })]);
        }
        return moved;
    }

    /// <summary>The sideways moves along one way, chosen for the whole way at once so that it does not jump about.</summary>
    private static Vector2[] Search(Line line, Func<Vector2, float> ground, Dictionary<(int, int), List<Vector2[]>> houses)
    {
        var points = line.Points;
        int n = points.Length;
        var across = new Vector2[n];
        var cost = new float[n, States];
        float half = line.Width / 2;
        int inner = Math.Max(2, (int)MathF.Round(half / Step)), outer = inner + 7, reach = (int)(Most / Step);
        var profile = new float[2 * (reach + outer) + 1];
        for (int i = 0; i < n; i++)
        {
            var way = points[Math.Min(n - 1, i + 1)] - points[Math.Max(0, i - 1)];
            var forward = way.LengthSquared() > 1e-6f ? Vector2.Normalize(way) : Vector2.UnitX;
            across[i] = new Vector2(forward.Y, -forward.X);
            // a little along the road as well, so that single bumps do not count
            for (int k = 0; k < profile.Length; k++)
            {
                var p = points[i] + across[i] * ((k - reach - outer) * Step);
                profile[k] = (ground(p - forward * 2) + ground(p) + ground(p + forward * 2)) / 3;
            }
            for (int s = 0; s < States; s++)
            {
                int c = outer + s;
                float slope = (profile[c + outer] - profile[c - outer]) / (2 * outer);
                float shoulders = 0, bed = 0, odd = 0;
                for (int d = 1; d <= outer; d++)
                {
                    float left = profile[c - d] - profile[c] + slope * d, right = profile[c + d] - profile[c] - slope * d;
                    // both sides alike: ditches, or an embankment falling off, or a cutting rising
                    if (d > inner) shoulders += MathF.Abs(left + right);
                    else bed += MathF.Abs(left + right);
                    odd += MathF.Abs(left - right);
                }
                float evidence = shoulders / (outer - inner) - 1.5f * bed / inner - 0.6f * odd / outer;
                float offset = s * Step - Most;
                cost[i, s] = -Math.Clamp(evidence, -0.6f, 0.6f) + 0.012f * MathF.Abs(offset);
                if (s * Step != Most && Blocked(houses, points[i] + across[i] * offset, half)) cost[i, s] += 100;
            }
        }

        // cheapest path through the offsets; a change between two points costs, a big one is not allowed
        const int Jump = 3;
        var from = new int[n, States];
        var total = new float[States];
        for (int s = 0; s < States; s++) total[s] = cost[0, s];
        for (int i = 1; i < n; i++)
        {
            var next = new float[States];
            for (int s = 0; s < States; s++)
            {
                float best = float.MaxValue;
                for (int t = Math.Max(0, s - Jump); t <= Math.Min(States - 1, s + Jump); t++)
                {
                    float value = total[t] + 0.06f * (s - t) * (s - t);
                    if (value < best) (best, from[i, s]) = (value, t);
                }
                next[s] = best + cost[i, s];
            }
            total = next;
        }
        var offsets = new float[n];
        for (int i = n - 1, s = Array.IndexOf(total, total.Min()); i >= 0; s = from[i, s], i--) offsets[i] = s * Step - Most;
        var moves = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            int first = Math.Max(0, i - 2), last = Math.Min(n - 1, i + 2);
            float smooth = 0;
            for (int k = first; k <= last; k++) smooth += offsets[k];
            moves[i] = across[i] * (smooth / (last - first + 1));
        }
        return moves;
    }

    private const float Bucket = 32;

    private static Dictionary<(int, int), List<Vector2[]>> Buckets(IReadOnlyList<Vector2[]> buildings)
    {
        var buckets = new Dictionary<(int, int), List<Vector2[]>>();
        foreach (var ring in buildings.Where(r => r.Length >= 3))
        {
            int left = (int)MathF.Floor((ring.Min(p => p.X) - Most) / Bucket), right = (int)MathF.Floor((ring.Max(p => p.X) + Most) / Bucket);
            int top = (int)MathF.Floor((ring.Min(p => p.Y) - Most) / Bucket), bottom = (int)MathF.Floor((ring.Max(p => p.Y) + Most) / Bucket);
            for (int x = left; x <= right; x++)
            for (int z = top; z <= bottom; z++)
                (buckets.TryGetValue((x, z), out var there) ? there : buckets[(x, z)] = []).Add(ring);
        }
        return buckets;
    }

    /// <summary>Whether a carriageway around this point would reach into a building.</summary>
    private static bool Blocked(Dictionary<(int, int), List<Vector2[]>> houses, Vector2 p, float half)
    {
        if (!houses.TryGetValue(((int)MathF.Floor(p.X / Bucket), (int)MathF.Floor(p.Y / Bucket)), out var near)) return false;
        foreach (var ring in near)
        {
            bool inside = false;
            for (int i = 0, k = ring.Length - 1; i < ring.Length; k = i++)
            {
                Vector2 a = ring[i], b = ring[k], ab = b - a;
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < ab.X * (p.Y - a.Y) / ab.Y + a.X) inside = !inside;
                float t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
                if (Vector2.Distance(p, a + ab * t) < half) return true;
            }
            if (inside) return true;
        }
        return false;
    }
}
