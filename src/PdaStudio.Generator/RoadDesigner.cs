using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>
/// One road the user drew, changed or removed. <see cref="Points"/> are control points (x, z in metres); for a
/// roundabout there is one, its centre. Kept in the project; the generated map file itself is never rewritten.
/// </summary>
public sealed class RoadEdit
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Removed { get; set; }
    public RoadKind Kind { get; set; } = RoadKind.Street;
    public float? Width { get; set; }
    public float Radius { get; set; }
    public List<float[]> Points { get; set; } = [];
}

/// <summary>A road that cannot be built, with the stretches of its course where it fails, so that they can be shown.</summary>
public sealed class RoadProblem(string message, IReadOnlyList<Vector2[]> spots) : InvalidOperationException(message + " Die Stelle ist auf der Karte rot markiert.")
{
    public IReadOnlyList<Vector2[]> Spots { get; } = spots;

    /// <summary>The stretches of a line whose points are bad.</summary>
    internal static List<Vector2[]> Where(Vector2[] line, Func<int, bool> bad)
    {
        var spots = new List<Vector2[]>();
        for (int i = 0; i < line.Length; i++)
        {
            if (!bad(i)) continue;
            int end = i;
            while (end + 1 < line.Length && bad(end + 1)) end++;
            spots.Add(line[i..(end + 1)]);
            i = end;
        }
        return spots;
    }
}

/// <summary>A road of the map as the user can pick it: its key, its line and, if changed before, its control points.</summary>
public sealed record RoadLineInfo(string Key, RoadKind Kind, float Width, float Radius, Vector2[] Line, Vector2[] Controls);

public static class RoadDesigner
{
    public const float Step = 10;
    /// <summary>Deepest cut or highest embankment a drawn road may need.</summary>
    public const float MaxDig = 10;

    private static Vector2 V(float[] p) => new(p[0], p[1]);

    /// <summary>The course of a road: a smooth curve through the control points, or the circle of a roundabout.</summary>
    public static Vector2[] Line(RoadEdit edit)
    {
        if (edit.Points.Count == 0) return [];
        if (edit.Radius > 0)
        {
            var centre = V(edit.Points[0]);
            int n = Math.Max(16, (int)(MathF.Tau * edit.Radius / 5));
            var ring = Enumerable.Range(0, n).Select(i => centre + edit.Radius * new Vector2(MathF.Cos(i * MathF.Tau / n), MathF.Sin(i * MathF.Tau / n))).ToList();
            ring.Add(ring[0]);
            return [.. ring];
        }
        var controls = edit.Points.Select(V).ToList();
        if (controls.Count < 2) return [.. controls];
        var dense = new List<Vector2> { controls[0] };
        for (int i = 0; i + 1 < controls.Count; i++)
        {
            Vector2 p1 = controls[i], p2 = controls[i + 1];
            var p0 = i > 0 ? controls[i - 1] : 2 * p1 - p2;
            var p3 = i + 2 < controls.Count ? controls[i + 2] : 2 * p2 - p1;
            int steps = Math.Max(1, (int)(Vector2.Distance(p1, p2) / 2));
            for (int k = 1; k <= steps; k++) dense.Add(CatmullRom(p0, p1, p2, p3, k / (float)steps));
        }
        return [.. NetworkStage.Resample(dense, Step)];
    }

    private static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t) =>
        0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t);

    /// <summary>Takes a change into the list: the list is played back in order, so a later entry wins.</summary>
    public static void Set(List<RoadEdit> edits, RoadEdit edit)
    {
        // dragging the same road again and again does not make the list longer
        if (edits.Count > 0 && edits[^1].Id == edit.Id) edits[^1] = edit;
        else edits.Add(edit);
    }

    public static void Remove(List<RoadEdit> edits, string key)
    {
        // without its entry a roundabout leaves no cuts behind
        if (edits.Any(e => e.Id == key && e.Radius > 0)) edits.RemoveAll(e => e.Id == key);
        else if (edits.Count > 0 && edits[^1].Id == key && edits.Count(e => e.Id == key) == 1 && !key.StartsWith('g')) edits.RemoveAt(edits.Count - 1);
        else Set(edits, new RoadEdit { Id = key, Removed = true });
    }

    /// <summary>Few points that describe a line to within a tolerance, as handles for changing it.</summary>
    public static Vector2[] Controls(Vector2[] line, float tolerance = 4)
    {
        if (line.Length <= 2) return [.. line];
        var keep = new bool[line.Length];
        keep[0] = keep[^1] = true;
        var spans = new Stack<(int, int)>();
        spans.Push((0, line.Length - 1));
        while (spans.TryPop(out var span))
        {
            var (a, b) = span;
            float worst = tolerance;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                float d = WaterStage.Nearest(line[i], line[a], line[b]).Distance;
                if (d > worst) (worst, at) = (d, i);
            }
            // long stretches keep a handle even where they are straight
            if (at < 0 && b - a > 20) at = (a + b) / 2;
            if (at < 0) continue;
            keep[at] = true;
            spans.Push((a, at));
            spans.Push((at, b));
        }
        return [.. line.Where((_, i) => keep[i])];
    }

    private sealed record Item(string Key, Road Road, float Radius, Vector2[]? Controls);

    private static List<Item> Start(WorldPlan plan) =>
        [.. plan.Roads.Select((r, i) => new Item($"g{i}", r, 0, null))];

    /// <summary>The map with the user's roads and its roads as they can be picked.</summary>
    /// <param name="moved">Filled with the houses that have gone along with a road: as they were, and as they are.</param>
    /// <param name="own">Houses the user placed, with the number of road changes they were placed after: they only go if a
    /// road really runs into them, and only later changes take them along.</param>
    public static (WorldPlan Plan, List<RoadLineInfo> Roads) Build(WorldPlan basePlan, IReadOnlyList<RoadEdit> edits,
        Dictionary<House, House>? moved = null, IReadOnlyDictionary<House, int>? own = null, IReadOnlyDictionary<int, int>? shaped = null,
        IReadOnlyDictionary<string, int>? yardsPlaced = null)
    {
        var (plan, items) = Run(basePlan, edits, moved, own, shaped, yardsPlaced);
        return (plan, [.. items.Select(i => new RoadLineInfo(i.Key, i.Road.Kind, i.Road.Width, i.Radius, i.Road.Points, i.Controls ?? Controls(i.Road.Points)))]);
    }

    /// <summary>
    /// The map with the user's roads: the terrain is moved to each new road, bridges are built over water. Where a road
    /// has been moved, houses, yards, trees and field edges beside it go with it; what is still in the way goes. Without edits it is the map itself. The same edits always give the same map.
    /// </summary>
    public static WorldPlan Apply(WorldPlan basePlan, IReadOnlyList<RoadEdit> edits) => Run(basePlan, edits).Plan;

    private static (WorldPlan Plan, List<Item> Roads) Run(WorldPlan basePlan, IReadOnlyList<RoadEdit> edits,
        Dictionary<House, House>? moved = null, IReadOnlyDictionary<House, int>? own = null, IReadOnlyDictionary<int, int>? shaped = null,
        IReadOnlyDictionary<string, int>? yardsPlaced = null)
    {
        var items = Start(basePlan);
        if (edits.Count == 0) return (basePlan, items);

        var heights = new Grid(basePlan.Heights.N, basePlan.Heights.Size);
        basePlan.Heights.H.CopyTo(heights.H, 0);
        var bridges = basePlan.Bridges.ToList();
        var houses = basePlan.Houses.ToList();
        var trees = basePlan.Trees.ToList();
        var sites = basePlan.Sites.ToList();
        var fields = basePlan.Fields.ToList();
        // the house of the file behind each one that has moved
        var origin = new Dictionary<House, House>(ReferenceEqualityComparer.Instance);
        var planner = new Planner(heights, basePlan.Rivers, basePlan.Lakes, basePlan.LakeOf, basePlan.LakeGrid);
        float side = Math.Clamp(Profile.Of(basePlan.Settings.Landscape).MaxSlope + 0.06f, 0.18f, 0.4f);

        void Drop(Road road)
        {
            bool On(Vector2 p) => road.Points.Any(q => Vector2.DistanceSquared(p, q) < 0.25f);
            bridges.RemoveAll(b => On(b.From) && On(b.To));
        }

        int step = 0;
        void Follow(RoadFollow follow)
        {
            float half = heights.Size / 2;
            bool Dry(Vector2 p) => Math.Abs(p.X) < half && Math.Abs(p.Y) < half && !planner.Lake[planner.CellOf(p)];
            static bool Within(Site s, Vector2 p) => Math.Abs(Vector2.Dot(p - s.Centre, s.Along)) <= s.Length / 2
                                                     && Math.Abs(Vector2.Dot(p - s.Centre, s.Across)) <= s.Depth / 2;
            // a yard moves as one, with its buildings
            // a yard the user placed after this change stays where it was put (yards are known by their name)
            var yards = sites.Select(s => (Site: s, Shift: yardsPlaced?.GetValueOrDefault(s.Name, 0) > step ? default : follow.At(s.Centre).Shift)).ToList();
            sites = [.. yards.Select(y => Dry(y.Site.Centre + y.Shift) ? y.Site with { Centre = y.Site.Centre + y.Shift } : y.Site)];

            var next = new List<House>(houses.Count);
            var shifted = new List<House>();
            foreach (var house in houses)
            {
                var yard = yards.FirstOrDefault(y => Within(y.Site, house.Centre));
                // what the user placed after this change stands where it was put
                if (own?.GetValueOrDefault(origin.GetValueOrDefault(house, house), 0) > step) { next.Add(house); continue; }
                var (shift, turn) = yard.Site is not null ? (yard.Shift, 0f) : follow.At(house.Centre);
                if (shift.LengthSquared() < 0.25f || !Dry(house.Centre + shift)) { next.Add(house); continue; }
                var (sin, cos) = MathF.SinCos(turn);
                var there = house with
                {
                    Centre = house.Centre + shift,
                    Along = new Vector2(house.Along.X * cos - house.Along.Y * sin, house.Along.X * sin + house.Along.Y * cos),
                };
                origin[there] = origin.GetValueOrDefault(house, house);
                next.Add(there);
                shifted.Add(there);
            }
            // inside a bend the houses get less room: of two that now stand in each other one goes
            var gone = new HashSet<House>(ReferenceEqualityComparer.Instance);
            bool OnRoad(Vector2 p, float extra) => items.Any(i => Enumerable.Range(0, i.Road.Points.Length - 1)
                .Any(k => WaterStage.Nearest(p, i.Road.Points[k], i.Road.Points[k + 1]).Distance < i.Road.Width / 2 + extra));
            foreach (var house in shifted)
                if (OnRoad(house.Centre, (house.Length + house.Depth) / 4) || next.Any(o => !ReferenceEquals(o, house) && !gone.Contains(o)
                        && Vector2.Distance(o.Centre, house.Centre) < (Math.Min(o.Length, o.Depth) + Math.Min(house.Length, house.Depth)) / 2 * 0.8f))
                    gone.Add(house);
            houses = [.. next.Where(h => !gone.Contains(h))];
            // nor does a tree end up on a road it was beside
            trees = [.. trees.Select(t => (Was: t, Now: follow.Move(t))).Where(t => t.Was == t.Now || !OnRoad(t.Now, 1)).Select(t => t.Now)];
            // a field the user has shaped after this road change stays as shaped
            fields = [.. fields.Select(f => shaped?.GetValueOrDefault(f.Number, 0) > step ? f : follow.Move(f, half))];
        }

        for (step = 0; step < edits.Count; step++)
        {
            var edit = edits[step];
            int at = items.FindIndex(i => i.Key == edit.Id);
            var old = at >= 0 ? items[at].Road : null;
            if (at >= 0) { Drop(items[at].Road); items.RemoveAt(at); }
            if (edit.Removed) continue;
            var line = Line(edit);
            if (line.Length < 2) continue;
            float half = heights.Size / 2;
            var outside = RoadProblem.Where(line, i => Math.Abs(line[i].X) > half + 0.5f || Math.Abs(line[i].Y) > half + 0.5f);
            if (outside.Count > 0) throw new RoadProblem("Die Straße läuft über den Kartenrand hinaus.", outside);
            var wet = RoadProblem.Where(line, i => planner.Lake[planner.CellOf(line[i])]);
            if (wet.Count > 0) throw new RoadProblem("Die Straße führt durch einen See. Bitte außen herum zeichnen.", wet);

            var changed = new List<Road>();
            var road = new Road(edit.Kind, line) { CustomWidth = edit.Width };
            if (edit.Radius > 0)
            {
                changed.AddRange(Cut(items, edit, road, heights, out float level, Drop));
                road.Heights = [.. Enumerable.Repeat(level, line.Length)];
                Grading.Shape(heights, planner, [.. items.Select(i => i.Road), road], bridges, side, only: [road, .. changed]);
                Grading.Soften(heights, planner, [.. items.Select(i => i.Road), road], bridges, only: [road, .. changed]);
            }
            else
            {
                var before = (float[])heights.H.Clone();
                var others = items.Select(i => i.Road).ToList();
                var built = Grading.Roads(heights, planner, [road], basePlan.Rivers, side, beside: others);
                // how far the ground would have to be raised (positive) or cut, at every point of the road
                var dig = road.Points.Select((p, i) => built.Any(b => WaterStage.Nearest(p, b.From, b.To).Distance < 1) ? 0 : road.Heights[i] - At(before, heights, p)).ToArray();
                var deep = RoadProblem.Where(road.Points, i => Math.Abs(dig[i]) > MaxDig);
                if (deep.Count > 0)
                {
                    float worst = dig.MaxBy(Math.Abs);
                    throw new RoadProblem($"Hier müsste das Gelände um bis zu {MathF.Ceiling(Math.Abs(worst)):0} m {(worst > 0 ? "aufgeschüttet" : "abgetragen")} werden, " +
                        $"möglich sind {MaxDig:0} m. Bitte die Straße dort anders legen.", deep);
                }
                bridges.AddRange(built);
                Grading.Soften(heights, planner, [.. others, road], bridges, only: [road]);
            }
            items.Insert(at >= 0 && at <= items.Count ? at : items.Count,
                new Item(edit.Id, road, edit.Radius, edit.Radius > 0 ? [V(edit.Points[0])] : [.. edit.Points.Select(V)]));

            if (old is not null && edit.Radius <= 0 && RoadFollow.Between(old, road, [.. items.Where(i => i.Road != road).Select(i => i.Road)]) is { } follow)
                Follow(follow);

            float clear = road.Width / 2 + 3;
            bool InWay(Vector2 p, float extra) => Enumerable.Range(0, road.Points.Length - 1)
                .Any(i => WaterStage.Nearest(p, road.Points[i], road.Points[i + 1]).Distance < clear + extra);
            trees.RemoveAll(t => InWay(t, 0));
            houses.RemoveAll(h => InWay(h.Centre, Math.Min(h.Length, h.Depth) / 2 - (own?.ContainsKey(origin.GetValueOrDefault(h, h)) == true ? 3 : 0)));
        }

        if (moved is not null)
            foreach (var house in houses)
                if (origin.TryGetValue(house, out var was)) moved[was] = house;

        var plan = new WorldPlan
        {
            Settings = basePlan.Settings, Heights = heights, Rivers = basePlan.Rivers, Lakes = basePlan.Lakes, LakeOf = basePlan.LakeOf,
            LakeGrid = basePlan.LakeGrid, Villages = basePlan.Villages, Roads = [.. items.Select(i => i.Road)], Bridges = bridges,
            Houses = houses, Sites = sites, Fields = fields, Trees = trees, Woods = basePlan.Woods,
        };
        return (plan, items);
    }

    private static float At(float[] values, Grid like, Vector2 p)
    {
        int x = Math.Clamp((int)MathF.Round((p.X + like.Size / 2) / like.Cell), 0, like.N - 1);
        int z = Math.Clamp((int)MathF.Round((p.Y + like.Size / 2) / like.Cell), 0, like.N - 1);
        return values[z * like.N + x];
    }

    /// <summary>
    /// Opens the circle of a roundabout: roads are cut off at its edge and their ends brought to its height,
    /// which is the mean of the heights they have there.
    /// </summary>
    private static List<Road> Cut(List<Item> items, RoadEdit edit, Road ring, Grid heights, out float level, Action<Road> drop)
    {
        var centre = V(edit.Points[0]);
        float radius = edit.Radius;
        var pieces = new List<(int Item, List<(Vector2 P, float H)> Points, bool Start, bool End)>();
        var meet = new List<float>();
        var cut = new HashSet<int>();

        for (int k = 0; k < items.Count; k++)
        {
            var road = items[k].Road;
            var current = new List<(Vector2, float)>();
            bool startCut = false, hit = false;
            for (int i = 0; i < road.Points.Length; i++)
            {
                var (p, h) = (road.Points[i], road.Heights[i]);
                bool inside = Vector2.Distance(p, centre) < radius;
                if (i > 0)
                {
                    var (a, ha) = (road.Points[i - 1], road.Heights[i - 1]);
                    bool was = Vector2.Distance(a, centre) < radius;
                    if (was != inside)
                    {
                        // where the road crosses the circle, found by halving
                        float lo = 0, hi = 1;
                        for (int n = 0; n < 20; n++)
                        {
                            float mid = (lo + hi) / 2;
                            if (Vector2.Distance(Vector2.Lerp(a, p, mid), centre) < radius == was) lo = mid; else hi = mid;
                        }
                        var on = (Vector2.Lerp(a, p, lo), ha + (h - ha) * lo);
                        meet.Add(on.Item2);
                        hit = true;
                        if (inside) { current.Add(on); pieces.Add((k, current, startCut, true)); current = []; }
                        else { current = [on]; startCut = true; }
                    }
                }
                if (!inside) current.Add((p, h));
                else hit = true;
            }
            if (!hit) continue;
            cut.Add(k);
            if (current.Count > 0) pieces.Add((k, current, startCut, false));
        }

        level = meet.Count > 0 ? meet.Average() : ring.Points.Average(p => heights.At(p));
        var changed = new List<Road>();
        var replaced = new List<Item>();
        for (int k = 0; k < items.Count; k++)
        {
            if (!cut.Contains(k)) { replaced.Add(items[k]); continue; }
            drop(items[k].Road);
            int part = 0;
            foreach (var piece in pieces.Where(p => p.Item == k && p.Points.Count >= 2))
            {
                var points = piece.Points.Select(p => p.P).ToArray();
                var high = piece.Points.Select(p => p.H).ToArray();
                // over the last 60 m the road comes up or down to the roundabout
                foreach (bool start in new[] { true, false })
                {
                    if (start ? !piece.Start : !piece.End) continue;
                    float along = 0;
                    for (int n = 0; n < points.Length; n++)
                    {
                        int i = start ? n : points.Length - 1 - n;
                        if (n > 0) along += Vector2.Distance(points[i], points[start ? i - 1 : i + 1]);
                        if (along >= 60) break;
                        high[i] += (level - high[i]) * (1 - along / 60);
                    }
                }
                var road = new Road(items[k].Road.Kind, points) { CustomWidth = items[k].Road.CustomWidth, Heights = high };
                changed.Add(road);
                replaced.Add(new Item(part == 0 ? items[k].Key : $"{items[k].Key}.{part}", road, 0, null));
                part++;
            }
        }
        items.Clear();
        items.AddRange(replaced);
        return changed;
    }
}
