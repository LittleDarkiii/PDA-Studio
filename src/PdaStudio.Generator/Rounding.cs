using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>
/// Takes the corners out of a generated net: no way turns sharper than a tractor with a trailer can drive, two pieces
/// of one way become one line, and a track leaves a road in a curve instead of at a right angle.
/// </summary>
internal static class Rounding
{
    private const float Step = 4;

    /// <param name="free">May a way lie on this spot? Buildings and yards say no.</param>
    public static void Run(List<Road> roads, Planner plan, Func<Vector2, bool> free)
    {
        Join(roads);
        var held = Attachments(roads);
        for (int i = 0; i < roads.Count; i++)
            if (!roads[i].Drive && roads[i].Points.Length > 2)
                roads[i] = roads[i] with { Points = Round(roads[i], plan, free) };
        Reattach(roads, held);
    }

    private static float Radius(RoadKind kind) => kind switch { RoadKind.Main => 40, RoadKind.Street => 18, _ => 24 };

    private static bool Wet(Planner plan, Vector2 p)
    {
        int c = plan.CellOf(p);
        return plan.River[c] || plan.Lake[c] || plan.WaterDistance[c] < 14;
    }

    private static Vector2[] Round(Road road, Planner plan, Func<Vector2, bool> free)
    {
        var p = NetworkStage.Resample([.. road.Points], Step).ToArray();
        // bridges stay as they are, and nothing moves towards water
        var held = p.Select(q => Wet(plan, q)).ToArray();
        float most = Step / Radius(road.Kind);
        for (int pass = 0; pass < 600; pass++)
        {
            bool moved = false;
            for (int i = 1; i + 1 < p.Length; i++)
            {
                if (held[i]) continue;
                Vector2 a = p[i] - p[i - 1], b = p[i + 1] - p[i];
                float turn = Math.Abs(MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)));
                // a few rounds everywhere against small wiggles, after that only where it is still too sharp
                if (pass >= 6 && turn <= most) continue;
                var next = Vector2.Lerp(p[i], (p[i - 1] + p[i + 1]) / 2, 0.6f);
                if (Vector2.DistanceSquared(next, p[i]) < 0.0004f || Wet(plan, next) || !free(next)) continue;
                p[i] = next;
                moved = true;
            }
            if (!moved) break;
        }
        return [.. NetworkStage.Resample([.. p], 6)];
    }

    /// <summary>Two ways of a kind that meet end to end, and nothing else there, are one way.</summary>
    private static void Join(List<Road> roads)
    {
        for (bool again = true; again;)
        {
            again = false;
            for (int i = 0; i < roads.Count && !again; i++)
            for (int j = i + 1; j < roads.Count && !again; j++)
            {
                Road a = roads[i], b = roads[j];
                if (a.Kind != b.Kind || a.Width != b.Width || a.Drive || b.Drive) continue;
                foreach (var (first, second) in new[]
                {
                    (a.Points, b.Points), (a.Points, b.Points.Reverse().ToArray()),
                    (a.Points.Reverse().ToArray(), b.Points), (a.Points.Reverse().ToArray(), b.Points.Reverse().ToArray()),
                })
                {
                    var at = first[^1];
                    if (Vector2.Distance(at, second[0]) > 2) continue;
                    if (roads.Where((_, k) => k != i && k != j).Any(r => Nearest(r.Points, at).Distance < 3)) continue;
                    // not a way back along itself
                    if (Vector2.Dot(at - first[^2], second[1] - second[0]) < 0) continue;
                    roads[i] = a with { Points = [.. first, .. second.Skip(1)] };
                    roads.RemoveAt(j);
                    again = true;
                    break;
                }
            }
        }
    }

    private static (float Distance, int Segment, Vector2 On) Nearest(Vector2[] line, Vector2 p)
    {
        (float Distance, int Segment, Vector2 On) best = (float.MaxValue, 0, p);
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var (distance, t) = WaterStage.Nearest(p, line[i], line[i + 1]);
            if (distance < best.Distance) best = (distance, i, Vector2.Lerp(line[i], line[i + 1], t));
        }
        return best;
    }

    /// <summary>Which end of which way lies on which other way.</summary>
    private static List<(int Road, bool Start, int Host)> Attachments(List<Road> roads)
    {
        var found = new List<(int, bool, int)>();
        for (int j = 0; j < roads.Count; j++)
            foreach (bool start in new[] { true, false })
            {
                var end = start ? roads[j].Points[0] : roads[j].Points[^1];
                (float Distance, int Host) best = (float.MaxValue, -1);
                for (int i = 0; i < roads.Count; i++)
                {
                    if (i == j) continue;
                    var near = Nearest(roads[i].Points, end);
                    // two ends on each other stay where they are by themselves
                    if (near.Distance < best.Distance && near.Distance <= roads[i].Width / 2 + 2.5f && Vector2.Distance(end, roads[i].Points[0]) > 2 && Vector2.Distance(end, roads[i].Points[^1]) > 2)
                        best = (near.Distance, i);
                }
                if (best.Host >= 0) found.Add((j, start, best.Host));
            }
        return found;
    }

    private static void Reattach(List<Road> roads, List<(int Road, bool Start, int Host)> held)
    {
        // twice: a way may hang on one that has itself just been moved
        foreach (var (j, start, i) in held.Concat(held))
        {
            var points = roads[j].Points.ToArray();
            if (!start) Array.Reverse(points);
            var shift = Nearest(roads[i].Points, points[0]).On - points[0];
            float way = 0;
            const float fade = 40;
            var last = points[0];
            for (int k = 0; k < points.Length && way < fade; k++)
            {
                way += Vector2.Distance(last, points[k]);
                last = points[k];
                if (k + 1 < points.Length || k == 0) points[k] += shift * Math.Max(0, 1 - way / fade);
            }
            if (!start) Array.Reverse(points);
            roads[j] = roads[j] with { Points = points };
        }
    }

    /// <summary>
    /// Where a track meets another way at something like a right angle, its last stretch is bent into the direction of
    /// that way, so that one can turn in with a trailer.
    /// </summary>
    public static void TurnIns(List<Road> roads, Planner plan, Func<Vector2, bool> free)
    {
        const float reach = 18;
        foreach (var (j, start, i) in Attachments(roads))
        {
            var track = roads[j];
            var host = roads[i];
            if (track.Kind != RoadKind.Track || track.Drive) continue;
            var line = NetworkStage.Resample([.. track.Points], 3);
            if (start) line.Reverse();          // the junction is at the end
            var junction = line[^1];
            int back = line.Count - 1 - (int)(reach / 3);
            if (back < 2) continue;
            // nothing may hang on the piece that is replaced
            var removed = line.Skip(back).ToArray();
            if (roads.Where((_, k) => k != i && k != j).Any(r => Nearest(removed, r.Points[0]).Distance < 4 || Nearest(removed, r.Points[^1]).Distance < 4)) continue;

            var along = NetworkStage.Resample([.. host.Points], 3).ToArray();
            int at = Enumerable.Range(0, along.Length).MinBy(k => Vector2.DistanceSquared(along[k], junction));
            var from = line[back];
            var incoming = Vector2.Normalize(junction - from);
            var tangent = along[Math.Min(along.Length - 1, at + 1)] - along[Math.Max(0, at - 1)];
            if (tangent.LengthSquared() < 0.01f) continue;
            tangent = Vector2.Normalize(tangent);
            float dot = Vector2.Dot(incoming, tangent);
            if (Math.Abs(dot) > 0.57f) continue;        // already leaves at a flat angle
            int steps = (int)(reach / 3);
            int to = at + (dot >= 0 ? steps : -steps);
            if (to < 0 || to >= along.Length) to = at - (dot >= 0 ? steps : -steps);
            if (to < 0 || to >= along.Length) continue;
            var end = along[to];
            var curve = Enumerable.Range(1, 8).Select(k => k / 8f)
                .Select(t => Vector2.Lerp(Vector2.Lerp(from, junction, t), Vector2.Lerp(junction, end, t), t)).ToList();
            if (curve.Any(q => Wet(plan, q) || !free(q))) continue;
            var result = line.Take(back + 1).Concat(curve).ToList();
            if (start) result.Reverse();
            roads[j] = track with { Points = [.. NetworkStage.Resample(result, 6)] };
        }
    }
}
