using PdaStudio.Text;
using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>Villages first, then the roads between them and to the map edge, streets, field tracks and houses.</summary>
internal sealed partial class NetworkStage(GeneratorSettings settings, Planner plan, List<River> rivers)
{
    public readonly List<Village> Villages = [];
    public readonly List<Road> Roads = [];
    public readonly List<House> Houses = [];
    private readonly Rng _rng = new(settings.Seed, "orte");
    private float Half => plan.Size / 2;

    /// <summary>The same villages over a new look at the ground.</summary>
    public NetworkStage Over(Planner ground)
    {
        var next = new NetworkStage(settings, ground, rivers);
        next.Villages.AddRange(Villages);
        return next;
    }

    public void PlaceVillages()
    {
        int wanted = settings.Places > 0 ? Math.Min(settings.Places, 10) : Math.Clamp((int)MathF.Round(plan.Size / 850f), 1, 10);
        if (settings.Settlements != Settlements.Doerfer) PlaceTown();
        var candidates = new List<(float Score, Vector2 At)>();
        float margin = Math.Min(220, plan.Size * 0.18f);
        for (float z = -Half + margin; z <= Half - margin; z += 40)
        for (float x = -Half + margin; x <= Half - margin; x += 40)
        {
            var at = new Vector2(x + _rng.Range(-12, 12), z + _rng.Range(-12, 12));
            int c = plan.CellOf(at);
            if (plan.River[c] || plan.Lake[c] || plan.WaterDistance[c] < 70) continue;
            var around = Ring(at, 90).Concat(Ring(at, 45)).Append(c).ToList();
            if (around.Any(i => plan.Lake[i])) continue;
            float rough = around.Max(i => plan.Height[i]) - around.Min(i => plan.Height[i]);
            float water = plan.WaterDistance[c] < 300 ? -2 : 0;      // villages like to be near water
            candidates.Add((rough + water + _rng.Range(0, 2), at));
        }
        // many places asked for on a small map stand closer together
        for (float apart = plan.Size / (MathF.Sqrt(wanted) + 1.2f); Villages.Count < wanted && apart > 260; apart *= 0.85f)
            foreach (var (_, at) in candidates.OrderBy(c => c.Score))
            {
                if (Villages.Count >= wanted) break;
                if (Villages.Any(v => Vector2.Distance(v.Centre, at) < Math.Max(apart, v.Radius + 260))) continue;
                Villages.Add(new Village(Name(), at, _rng.Range(120, 165)));
            }
    }

    /// <summary>A town needs a wide, fairly level place; water through it is welcome.</summary>
    private void PlaceTown()
    {
        var type = settings.Settlements == Settlements.Stadt ? PlaceType.Stadt : PlaceType.Kleinstadt;
        float radius = type == PlaceType.Stadt ? Math.Min(430, plan.Size * 0.2f) : Math.Min(260, plan.Size * 0.14f);
        (float Score, Vector2 At)? best = null;
        float margin = radius + 60;
        for (float z = -Half + margin; z <= Half - margin; z += 48)
        for (float x = -Half + margin; x <= Half - margin; x += 48)
        {
            var at = new Vector2(x, z);
            int c = plan.CellOf(at);
            if (plan.River[c] || plan.Lake[c] || plan.WaterDistance[c] < 50) continue;
            var around = Ring(at, radius * 0.8f).Concat(Ring(at, radius * 0.4f)).Append(c).ToList();
            float rough = around.Max(i => plan.Height[i]) - around.Min(i => plan.Height[i]);
            float score = rough * 2 + around.Count(i => plan.Lake[i]) * 30 + around.Count(i => plan.River[i] || plan.WaterDistance[i] < 30) * 9 + at.Length() * 0.01f + _rng.Range(0, 3);
            if (best is null || score < best.Value.Score) best = (score, at);
        }
        if (best is { } found) Villages.Add(new Village(Name(), found.At, radius, type));
    }

    private IEnumerable<int> Ring(Vector2 at, float radius) =>
        Enumerable.Range(0, 12).Select(i => plan.CellOf(at + radius * new Vector2(MathF.Cos(i * MathF.PI / 6), MathF.Sin(i * MathF.PI / 6))));

    private string Name()
    {
        string[] first = ["Alten", "Neu", "Ober", "Unter", "Eichen", "Linden", "Birken", "Stein", "Rosen", "Mühl", "Wiesen", "Kirch", "Erlen", "Hohen"];
        string[] last = ["dorf", "hausen", "bach", "feld", "heim", "au", "berg", "rode", "stedt", "hof"];
        while (true)
        {
            var name = first[_rng.Below(first.Length)] + last[_rng.Below(last.Length)];
            // no two villages with the same first part
            if (Villages.All(v => v.Name != name && !name.StartsWith(v.Name[..3], StringComparison.Ordinal))) return name;
        }
    }

    public void MainRoads()
    {
        if (Villages.Count == 0) return;
        // connect the villages: shortest tree first, one extra way so that there is a round trip
        var joined = new List<int> { 0 };
        var edges = new List<(Vector2 From, Vector2 To)>();
        while (joined.Count < Villages.Count)
        {
            var (a, b) = joined.SelectMany(i => Enumerable.Range(0, Villages.Count).Where(j => !joined.Contains(j)).Select(j => (i, j)))
                .MinBy(e => Vector2.Distance(Villages[e.i].Centre, Villages[e.j].Centre));
            joined.Add(b);
            edges.Add((Villages[a].Centre, Villages[b].Centre));
        }
        foreach (var (from, to) in edges) Connect(from, to, RoadKind.Main, 0.08f);

        // out of the map on different sides
        var sides = new List<int> { 0, 1, 2, 3 };
        for (int i = 3; i > 0; i--) { int j = _rng.Below(i + 1); (sides[i], sides[j]) = (sides[j], sides[i]); }
        int exits = 0;
        int wantedExits = settings.Roads switch { RoadNet.Sparsam => 1, RoadNet.Dicht => 4, _ => plan.Size > 3000 ? 3 : 2 };
        foreach (var side in sides)
        {
            if (exits >= wantedExits) break;
            var spots = new List<(float Score, Vector2 At, Vector2 Village)>();
            for (float along = -Half * 0.75f; along <= Half * 0.75f; along += 48)
            {
                var at = side switch { 0 => new Vector2(-Half, along), 1 => new(Half, along), 2 => new(along, -Half), _ => new(along, Half) };
                int c = plan.CellOf(at);
                if (plan.River[c] || plan.Lake[c] || plan.WaterDistance[c] < 40) continue;
                var village = Villages.MinBy(v => Vector2.Distance(v.Centre, at))!.Centre;
                float climb = Math.Abs(plan.Height[c] - plan.Height[plan.CellOf(village)]);
                spots.Add((Vector2.Distance(village, at) + climb * 20 + _rng.Range(0, 120), at, village));
            }
            if (spots.Count == 0) continue;
            var best = spots.MinBy(s => s.Score);
            if (Connect(best.Village, best.At, RoadKind.Main, 0.08f)) exits++;
        }
        if (settings.Roads == RoadNet.Dicht) CountryRoads();
    }

    /// <summary>
    /// A dense net also crosses the open land: from the road net to a place far from any road and on to another part
    /// of the net, so that it becomes a way through and not a dead end.
    /// </summary>
    private void CountryRoads()
    {
        var rng = new Rng(settings.Seed, "landstrassen");
        int wanted = (int)Math.Clamp(MathF.Round(plan.Size * plan.Size / (2048f * 2048f) * 2), 1, 12);
        var spots = new List<Vector2>();
        for (float z = -Half + 150; z <= Half - 150; z += 96)
        for (float x = -Half + 150; x <= Half - 150; x += 96)
        {
            var at = new Vector2(x + rng.Range(-30, 30), z + rng.Range(-30, 30));
            int c = plan.CellOf(at);
            if (!plan.River[c] && !plan.Lake[c] && plan.WaterDistance[c] > 50 && plan.Slope(c) < 0.08f) spots.Add(at);
        }
        for (int made = 0; made < wanted && spots.Count > 0;)
        {
            var goal = spots.MaxBy(s => RoadDistance(s) + rng.Range(0, 60));
            spots.Remove(goal);
            if (RoadDistance(goal) < 220) continue;
            var net = Enumerable.Range(0, plan.Road.Length).Where(i => plan.Road[i] && !plan.River[i]).ToList();
            var there = Country(net, goal);
            if (there is null) continue;
            var from = plan.At(there[0]);
            // the way back starts somewhere else, so that both legs open different directions
            var back = Country(net.Where(i => Vector2.Distance(plan.At(i), from) > 450), goal);
            if (back is null) continue;
            // both legs end where they first meet: the way they would share up to the goal would be a dead end
            var meet = back.Select((c, i) => (Back: i, There: there.FindIndex(o => Vector2.Distance(plan.At(o), plan.At(c)) < 30)))
                .First(m => m.There >= 0);      // at the latest at the goal
            if (meet.There < 2 || meet.Back < 2) continue;
            there = there.GetRange(0, meet.There + 1);
            back = [.. back.GetRange(0, meet.Back), there[^1]];
            Lay(there, RoadKind.Main);
            Lay(back, RoadKind.Main);
            made++;
        }

        List<int>? Country(IEnumerable<int> starts, Vector2 goal)
        {
            var path = plan.Route(starts, plan.CellOf(goal), 0.08f);
            if (path is null || path.Count < 2 || path.Count(c => plan.River[c]) > 8) return null;
            return Digging(path, 0.08f) > 5 ? null : path;
        }
    }

    private bool Connect(Vector2 from, Vector2 to, RoadKind kind, float maxSlope)
    {
        var path = plan.Route([plan.CellOf(from)], plan.CellOf(to), maxSlope);
        if (path is null) return false;
        Lay(path, kind);
        return true;
    }

    /// <summary>How deep or high the ground would have to be moved to keep a way below the given slope.</summary>
    private float Digging(List<int> path, float slope)
    {
        // the middle between the highest line under the ground and the lowest line over it
        var under = path.Select(c => plan.Height[c]).ToArray();
        var over = (float[])under.Clone();
        for (int pass = 0; pass < 2; pass++)
            for (int k = 1; k < path.Count; k++)
            {
                int i = pass == 0 ? k : path.Count - 1 - k, from = pass == 0 ? i - 1 : i + 1;
                float step = slope * Vector2.Distance(plan.At(path[i]), plan.At(path[from]));
                under[i] = Math.Min(under[i], under[from] + step);
                over[i] = Math.Max(over[i], over[from] - step);
            }
        return Enumerable.Range(0, path.Count).Max(i => over[i] - under[i]) / 2;
    }

    /// <summary>Turns the new parts of a route into roads; parts that already are road are not laid twice.</summary>
    private void Lay(List<int> path, RoadKind kind)
    {
        int i = 0;
        while (i + 1 < path.Count)
        {
            if (plan.Road[path[i]] && plan.Road[path[i + 1]]) { i++; continue; }
            int j = i + 1;
            while (j + 1 < path.Count && !plan.Road[path[j]]) j++;
            var cells = path.GetRange(i, j - i + 1);
            i = j;

            var points = cells.Where((_, k) => k % 3 == 0 || k == cells.Count - 1).Select(plan.At).ToList();
            if (cells.Count >= 2)
            {
                if (plan.Road[cells[0]] && Nearest(points[0]) is { } start) points[0] = start;
                if (plan.Road[cells[^1]] && Nearest(points[^1]) is { } end) points[^1] = end;
                points = Calm(Resample(WaterStage.Smooth(points, 3), 6), kind == RoadKind.Main ? 30 : 10);
                Roads.Add(new Road(kind, [.. points]));
            }
            foreach (var c in cells) plan.Road[c] = true;
        }
    }

    /// <summary>Takes the small zigzags of the raster out of a line; both ends and the water crossings stay.</summary>
    private List<Vector2> Calm(List<Vector2> line, int rounds)
    {
        var fixedPoint = line.Select(p => plan.River[plan.CellOf(p)] || plan.WaterDistance[plan.CellOf(p)] < 14).ToArray();
        var now = line.ToArray();
        for (int round = 0; round < rounds; round++)
        {
            var before = (Vector2[])now.Clone();
            for (int i = 1; i + 1 < now.Length; i++)
                if (!fixedPoint[i]) now[i] = (before[i - 1] + 2 * before[i] + before[i + 1]) / 4;
        }
        return Resample([.. now], 6);
    }

    public Vector2? Nearest(Vector2 at)
    {
        Vector2? best = null;
        float closest = 40;
        foreach (var road in Roads)
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                var (distance, t) = WaterStage.Nearest(at, road.Points[i], road.Points[i + 1]);
                if (distance < closest) (closest, best) = (distance, Vector2.Lerp(road.Points[i], road.Points[i + 1], t));
            }
        return best;
    }

    private float RoadDistance(Vector2 at, Road? except = null)
    {
        float closest = float.MaxValue;
        foreach (var road in Roads)
        {
            if (road == except) continue;
            for (int i = 0; i + 1 < road.Points.Length; i++)
                closest = Math.Min(closest, WaterStage.Nearest(at, road.Points[i], road.Points[i + 1]).Distance);
        }
        return closest;
    }

    internal static List<Vector2> Resample(List<Vector2> line, float step)
    {
        var result = new List<Vector2> { line[0] };
        float rest = step;
        for (int i = 1; i < line.Count; i++)
        {
            var a = line[i - 1];
            float length = Vector2.Distance(a, line[i]);
            while (length >= rest)
            {
                a = Vector2.Lerp(a, line[i], rest / length);
                result.Add(a);
                length -= rest;
                rest = step;
            }
            rest -= length;
        }
        if (Vector2.Distance(result[^1], line[^1]) > step * 0.4f || result.Count == 1) result.Add(line[^1]);
        else result[^1] = line[^1];
        return result;
    }

    /// <summary>A grid of streets for towns, side streets for villages.</summary>
    public void Streets()
    {
        foreach (var village in Villages.OrderByDescending(v => v.Radius))
        {
            if (village.Type == PlaceType.Dorf)
            {
                if (Lanes(village, 3, streets: false) == 0) Spurs(village);
                continue;
            }
            // first off the through road, then ring by ring off the lanes already there
            int wanted = village.Type == PlaceType.Stadt ? 40 : 12, made = Lanes(village, 6, streets: false);
            for (int ring = 0; ring < 7 && made < wanted; ring++) made += Lanes(village, wanted - made, streets: true);
            if (made == 0) Spurs(village);
            CrossStreets(village);
        }
    }

    private readonly List<Vector2> _apexes = [];

    /// <summary>
    /// Ties the lanes of a town together: from points along them a street runs sideways until it meets another one,
    /// so that there are many ways through and hardly a loop that only leads back to where it started.
    /// </summary>
    private void CrossStreets(Village town)
    {
        var bend = new Noise(new Rng(settings.Seed, "querstrassen"));
        var spots = Roads.Where(r => r.Kind != RoadKind.Track)
            .SelectMany(r => Enumerable.Range(1, Math.Max(0, r.Points.Length - 2)).Where(i => i % 3 == 0).Select(i => (Road: r, Index: i)))
            .Where(s => Vector2.Distance(s.Road.Points[s.Index], town.Centre) < town.Radius)
            .OrderBy(_ => _rng.NextULong()).ToList();
        var middles = new List<(Vector2 At, Vector2 Way)>();
        var junctions = new List<Vector2>();
        foreach (var (road, i) in spots)
        {
            Vector2 from = road.Points[i], along = Vector2.Normalize(road.Points[i + 1] - road.Points[i - 1]);
            if (junctions.Any(j => Vector2.Distance(j, from) < 46)) continue;
            foreach (var side in new[] { 1f, -1f })
            {
                float turn = _rng.Range(-0.35f, 0.35f);
                var way = Vector2.Normalize(new Vector2(-along.Y, along.X) * side + along * turn);
                Vector2? end = null;
                for (float d = 4; d <= 125 && end is null; d += 4)
                {
                    var p = from + way * d;
                    foreach (var other in Roads)
                    {
                        if (other.Kind == RoadKind.Track) continue;
                        for (int k = 0; k + 1 < other.Points.Length && end is null; k++)
                        {
                            var (distance, t) = WaterStage.Nearest(p, other.Points[k], other.Points[k + 1]);
                            if (distance < 4.5f && (other != road || d > 30)) end = Vector2.Lerp(other.Points[k], other.Points[k + 1], t);
                        }
                        if (end is not null) break;
                    }
                }
                if (end is not { } to) continue;
                float length = Vector2.Distance(from, to);
                if (length < 22 || junctions.Any(j => Vector2.Distance(j, to) < 22)) continue;
                var middle = (from + to) / 2;
                // not beside a street that already does the same
                if (middles.Any(m => Vector2.Distance(m.At, middle) < 82 && Math.Abs(Vector2.Dot(m.Way, way)) > 0.7f)) continue;
                var points = new List<Vector2>();
                var normal = new Vector2(-way.Y, way.X);
                float swing = 9 * bend.At(middle.X / 40, middle.Y / 40) * Math.Min(1, length / 60);
                for (int k = 0; k <= 20; k++) points.Add(Vector2.Lerp(from, to, k / 20f) + normal * swing * MathF.Sin(MathF.PI * k / 20));
                points = Resample(points, 6);
                bool ok = points.Count > 2;
                for (int k = 0; k < points.Count && ok; k++)
                {
                    var p = points[k];
                    int c = plan.CellOf(p);
                    ok = !plan.River[c] && !plan.Lake[c] && plan.WaterDistance[c] > 20 && (k == 0 || Level(points[k - 1], p))
                         && (k == 0 || Math.Abs(plan.Height[c] - plan.Height[plan.CellOf(points[k - 1])]) <= 1.4f)
                         && (Vector2.Distance(p, from) < 14 || Vector2.Distance(p, to) < 14 || RoadDistance(p) > 14);
                }
                if (!ok) continue;
                Roads.Add(new Road(RoadKind.Street, [.. points]));
                foreach (var p in points) plan.Road[plan.CellOf(p)] = true;
                middles.Add((middle, way));
                junctions.Add(from);
                junctions.Add(to);
                break;
            }
        }
    }

    private bool Level(Vector2 from, Vector2 to)
    {
        var d = to - from;
        if (d.LengthSquared() < 1) return true;
        var across = Vector2.Normalize(new Vector2(-d.Y, d.X)) * 8;
        return Math.Abs(plan.Height[plan.CellOf(to + across)] - plan.Height[plan.CellOf(to - across)]) <= 2.2f;
    }

    private int Lanes(Village village, int most, bool streets)
    {
        var spots = Roads.Where(r => r.Kind == RoadKind.Main || streets && r.Kind == RoadKind.Street)
            .SelectMany(r => Enumerable.Range(1, Math.Max(0, r.Points.Length - 2)).Select(i => (Road: r, Index: i)))
            .Where(s => Vector2.Distance(s.Road.Points[s.Index], village.Centre) < village.Radius * 0.9f)
            .OrderBy(_ => _rng.NextULong()).ToList();
        var bend = new Noise(new Rng(settings.Seed, "dorfgassen"));
        int made = 0;
        foreach (var (road, i) in spots)
        {
            if (made >= most) break;
            int j = i + 12 + _rng.Below(12);      // 70 to 140 m further along
            if (j >= road.Points.Length - 1) continue;
            Vector2 a = road.Points[i], b = road.Points[j];
            if (Vector2.Distance(b, village.Centre) > village.Radius) continue;
            var along = Vector2.Normalize(b - a);
            var across = new Vector2(-along.Y, along.X);
            float side = _rng.Value() < 0.5f ? 1 : -1;
            var middle = (a + b) / 2;
                        foreach (var depth in new[] { _rng.Range(65, 95), 52f, 40f })
            {
                var points = new List<Vector2>();
                const int steps = 40;
                for (int k = 0; k <= steps; k++)
                {
                    float t = k / (float)steps, arc = MathF.Pow(MathF.Max(0, MathF.Sin(MathF.PI * t)), 0.6f);
                    var p = Vector2.Lerp(a, b, t) + across * side * depth * arc;
                    points.Add(p + arc * 11 * new Vector2(bend.At(p.X / 60, p.Y / 60), bend.At(p.X / 60 + 19, p.Y / 60 + 5)));
                }
                points = Resample(points, 6);
                bool ok = true;
                for (int k = 0; k < points.Count && ok; k++)
                {
                    var p = points[k];
                    int c = plan.CellOf(p);
                    ok = Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) < Half - 40 && !plan.River[c] && !plan.Lake[c] && plan.WaterDistance[c] > 20
                         && (k == 0 || Math.Abs(plan.Height[c] - plan.Height[plan.CellOf(points[k - 1])]) <= 1.4f)
                         && (k == 0 || Level(points[k - 1], p))
                         && (k < 6 || k > points.Count - 7 || RoadDistance(p) > 22);
                }
                if (!ok) continue;
                // room for two rows of houses between this lane and the next
                var apex = points[points.Count / 2];
                if (_apexes.Any(o => Vector2.Distance(o, apex) < (village.Type == PlaceType.Stadt ? 56 : 62))) continue;
                _apexes.Add(apex);
                Roads.Add(new Road(RoadKind.Street, [.. points]));
                foreach (var p in points) plan.Road[plan.CellOf(p)] = true;
                made++;
                break;
            }
        }
        return made;
    }

    /// <summary>Where no lane fits, one or two short dead ends.</summary>
    private void Spurs(Village village)
    {
            var through = Roads.Where(r => r.Kind == RoadKind.Main)
                .SelectMany(r => r.Points.Select((p, i) => (Road: r, At: p, Index: i)))
                .Where(s => Vector2.Distance(s.At, village.Centre) < village.Radius * 0.85f && s.Index > 0 && s.Index < s.Road.Points.Length - 1)
                .OrderBy(_ => _rng.NextULong()).ToList();
            var origins = new List<Vector2>();
            foreach (var spot in through)
            {
                if (origins.Count >= 2) break;
                if (origins.Any(o => Vector2.Distance(o, spot.At) < 55)) continue;
                var along = Vector2.Normalize(spot.Road.Points[spot.Index + 1] - spot.Road.Points[spot.Index - 1]);
                var direction = new Vector2(-along.Y, along.X) * (_rng.Value() < 0.5f ? 1 : -1);
                float wanted = _rng.Range(60, 130), bend = _rng.Range(-0.04f, 0.04f);
                var points = new List<Vector2> { spot.At };
                var at = spot.At;
                for (float way = 6; way <= wanted; way += 6)
                {
                    direction = Vector2.Transform(direction, Matrix3x2.CreateRotation(bend));
                    at += direction * 6;
                    int c = plan.CellOf(at);
                    if (Math.Max(Math.Abs(at.X), Math.Abs(at.Y)) > Half - 40 || plan.River[c] || plan.Lake[c] || plan.WaterDistance[c] < 24) break;
                    if (way > 24 && RoadDistance(at) < 26) break;
                    if (Math.Abs(plan.Height[c] - plan.Height[plan.CellOf(points[^1])]) > 1.4f) break;
                    points.Add(at);
                }
                if (points.Count < 7) continue;
                origins.Add(spot.At);
                Roads.Add(new Road(RoadKind.Street, [.. points]));
                foreach (var p in points) plan.Road[plan.CellOf(p)] = true;
            }
    }

    /// <summary>Field tracks reach into the parts of the land that are still far from any way.</summary>
    public void Tracks()
    {
        if (Roads.Count == 0) return;
        var rng = new Rng(settings.Seed, "feldwege");
        int wanted = (int)Math.Clamp(plan.Size * plan.Size / (2048f * 2048f) * 7, 3, 60);
        // the chosen density: how many tracks, and how far from a way land has to be to get one
        var (share, reach) = settings.Roads switch { RoadNet.Sparsam => (0.45f, 220), RoadNet.Dicht => (1.7f, 120), _ => (1f, 160) };
        wanted = Math.Max(2, (int)(wanted * share));
        var spots = new List<Vector2>();
        for (float z = -Half + 90; z <= Half - 90; z += 64)
        for (float x = -Half + 90; x <= Half - 90; x += 64)
        {
            var at = new Vector2(x + rng.Range(-20, 20), z + rng.Range(-20, 20));
            int c = plan.CellOf(at);
            if (!plan.River[c] && !plan.Lake[c] && plan.WaterDistance[c] > 40 && plan.Slope(c) < 0.10f) spots.Add(at);
        }
        var distance = spots.Select(s => RoadDistance(s)).ToList();
        for (int made = 0, tries = 0; made < wanted && tries < wanted * 8 && spots.Count > 0; tries++)
        {
            // somewhere without a way, but not so far that the track would cross half the map
            var open = Enumerable.Range(0, spots.Count).Where(i => distance[i] > reach && distance[i] < 700).ToList();
            if (open.Count == 0) break;
            int far = open[rng.Below(open.Count)];
            for (int k = 0; k < 3; k++)
                if (open[rng.Below(open.Count)] is var other && distance[other] > distance[far]) far = other;
            var goal = spots[far];
            distance[far] = 0;
            var starts = Enumerable.Range(0, plan.Road.Length).Where(i => plan.Road[i] && !plan.River[i] && Vector2.Distance(plan.At(i), goal) < 800);
            var path = plan.Route(starts, plan.CellOf(goal), 0.12f);
            // a brook may be crossed, a river not
            if (path is null || path.Count < 12 || path.Count * Planner.Cell > 1200 || path.Count(c => plan.River[c]) > 3) continue;
            if (Digging(path, 0.11f) > 2.5f) continue;      // no field track is worth a deep cutting
            int before = Roads.Count;
            Lay(path, RoadKind.Track);
            if (Roads.Count == before) continue;
            made++;
            foreach (var road in Roads.Skip(before))
                for (int i = 0; i < spots.Count; i++)
                    foreach (var p in road.Points)
                        distance[i] = Math.Min(distance[i], Vector2.Distance(spots[i], p));
        }
    }

    /// <summary>The road through a town gives the direction of its grid.</summary>
    private (Vector2 Origin, Vector2 Along) Axis(Village village)
    {
        var main = Roads.Where(r => r.Kind == RoadKind.Main && r.Points.Length > 2)
            .SelectMany(r => Enumerable.Range(0, r.Points.Length).Select(i => (Road: r, Index: i)))
            .ToList();
        if (main.Count == 0) return (village.Centre, Vector2.UnitX);
        var (road, at) = main.MinBy(m => Vector2.DistanceSquared(m.Road.Points[m.Index], village.Centre));
        var along = road.Points[Math.Min(road.Points.Length - 1, at + 12)] - road.Points[Math.Max(0, at - 12)];
        var origin = Vector2.Distance(road.Points[at], village.Centre) < village.Radius * 0.5f ? road.Points[at] : village.Centre;
        return (origin, along.LengthSquared() < 1 ? Vector2.UnitX : Vector2.Normalize(along));
    }

    /// <summary>Church, market square, town hall and school in the middle of the places.</summary>
    public void Civic()
    {
        var rng = new Rng(settings.Seed, "kirchen");
        foreach (var village in Villages)
        {
            var (origin, u) = Axis(village);
            var wanted = new List<(SiteKind Kind, string Name, float Length, float Depth)> { (SiteKind.Church, L.T("Kirche"), 40, 30) };
            if (village.Type != PlaceType.Dorf)
            {
                wanted.Insert(0, (SiteKind.Square, L.T("Marktplatz"), village.Type == PlaceType.Stadt ? 60 : 46, village.Type == PlaceType.Stadt ? 52 : 40));
                wanted.Add((SiteKind.TownHall, L.T("Rathaus"), 40, 28));
                wanted.Add((SiteKind.School, L.T("Schule"), 56, 40));
            }
            foreach (var (kind, name, length, depth) in wanted)
            {
                var spots = new List<Vector2>();
                for (float z = -village.Radius * 0.7f; z <= village.Radius * 0.7f; z += 9)
                for (float x = -village.Radius * 0.7f; x <= village.Radius * 0.7f; x += 9)
                    spots.Add(origin + new Vector2(x, z));
                foreach (var at in spots.OrderBy(p => Vector2.DistanceSquared(p, origin)))
                {
                    var site = new Site(kind, $"{name} {village.Name}", at, u, length, depth);
                    if (!Free(site, 6, out _)) continue;
                    Sites.Add(site);
                    Furnish(rng, site);
                    break;
                }
            }
        }
    }

    /// <summary>Villages: loose rows with barns behind. Towns: closed rows, higher towards the middle, halls at one edge.</summary>
    public void Build()
    {
        foreach (var village in Villages)
        {
            bool town = village.Type != PlaceType.Dorf, city = village.Type == PlaceType.Stadt;
            float edge = _rng.Range(0, MathF.Tau);
            var works = new Vector2(MathF.Cos(edge), MathF.Sin(edge));
            foreach (var road in Roads.Where(r => r.Kind != RoadKind.Track).OrderBy(r => r.Kind == (town ? RoadKind.Main : RoadKind.Street) ? 0 : 1))
                foreach (var side in new[] { 1f, -1f })
                {
                    float next = _rng.Range(2, 10), way = 0;
                    for (int i = 1; i + 1 < road.Points.Length; i++)
                    {
                        way += Vector2.Distance(road.Points[i - 1], road.Points[i]);
                        float away = Vector2.Distance(road.Points[i], village.Centre);
                        if (way < next || away > village.Radius) continue;
                        var along = Vector2.Normalize(road.Points[i + 1] - road.Points[i - 1]);
                        var outwards = new Vector2(-along.Y, along.X) * side;
                        bool hall = town && away > village.Radius * 0.6f && Vector2.Dot(Vector2.Normalize(road.Points[i] - village.Centre), works) > 0.6f;
                        float inner = Math.Clamp(1 - away / (village.Radius * 0.75f), 0, 1);      // 1 in the middle
                        float length = hall ? _rng.Range(26, 42) : town ? _rng.Range(11, 22) : _rng.Range(10, 17);
                        float depth = hall ? _rng.Range(16, 22) : town ? _rng.Range(9.5f, 12.5f) : _rng.Range(7.5f, 10.5f);
                        float height = hall ? _rng.Range(6, 9) : city ? _rng.Range(10, 15) + 10 * Math.Max(0, 1 - away / (village.Radius * 0.6f))
                            : town ? _rng.Range(8, 12) : _rng.Range(5.5f, 9);
                        float setback = town ? _rng.Range(2, 3) + (1 - inner) * _rng.Range(0, 6) : _rng.Range(4, 8);
                        var centre = road.Points[i] + outwards * (road.Width / 2 + setback + depth / 2);
                        var house = new House(centre, along, length, depth, height, hall ? 0x8C8F8A : 0);
                        if (!Fits(house, town ? 0.4f : 2)) continue;
                        Houses.Add(house);
                        next = way + length / 2 + (town ? _rng.Range(6.5f, 8) + (1 - inner) * (1 - inner) * _rng.Range(0, city ? 14 : 18) : _rng.Range(12, 20));
                        if (town && (inner > 0.25f || hall) || _rng.Value() > 0.6f) continue;
                        // the barn or stable behind a village house
                        float barnDepth = _rng.Range(6, 9);
                        var barn = new House(centre + outwards * (depth / 2 + 6 + barnDepth / 2), along, _rng.Range(8, 15), barnDepth, _rng.Range(4, 6), 0x6E5A48);
                        if (Fits(barn, 1.5f)) Houses.Add(barn);
                    }
                }
        }
    }

    private bool Fits(House house, float gap)
    {
        if (Math.Max(Math.Abs(house.Centre.X), Math.Abs(house.Centre.Y)) > Half - 30) return false;
        var across = new Vector2(-house.Along.Y, house.Along.X);
        float reach = MathF.Sqrt(house.Length * house.Length + house.Depth * house.Depth) / 2;
        foreach (var other in Houses)
            if (Vector2.DistanceSquared(other.Centre, house.Centre) < 3600 && Overlap(house, other, gap)) return false;
        if (Sites.Any(s => s.Distance(house.Centre) < reach + 1)) return false;
        var near = new List<(Vector2 A, Vector2 B, float Half)>();
        foreach (var road in Roads)
            for (int i = 0; i + 1 < road.Points.Length; i++)
                if (Math.Abs(road.Points[i].X - house.Centre.X) < reach + 16 && Math.Abs(road.Points[i].Y - house.Centre.Y) < reach + 16)
                    near.Add((road.Points[i], road.Points[i + 1], road.Width / 2));
        // points at most 4 m apart: a narrow street must not slip through under a large hall
        int na = (int)MathF.Ceiling(house.Length / 8), nb = (int)MathF.Ceiling(house.Depth / 8);
        for (int a = -na; a <= na; a++)
        for (int b = -nb; b <= nb; b++)
        {
            var p = house.Centre + house.Along * (a / (2f * na) * house.Length) + across * (b / (2f * nb) * house.Depth);
            int c = plan.CellOf(p);
            if (plan.River[c] || plan.Lake[c] || plan.WaterDistance[c] < 16) return false;
            foreach (var (from, to, half) in near)
                if (WaterStage.Nearest(p, from, to).Distance < half + 1) return false;
        }
        return true;
    }

    /// <summary>Do two rectangles come closer than the gap?</summary>
    private static bool Overlap(House a, House b, float gap)
    {
        var d = b.Centre - a.Centre;
        Span<Vector2> axes = [a.Along, new(-a.Along.Y, a.Along.X), b.Along, new(-b.Along.Y, b.Along.X)];
        foreach (var axis in axes)
        {
            float Half(House h) => Math.Abs(Vector2.Dot(h.Along, axis)) * h.Length / 2 + Math.Abs(Vector2.Dot(new(-h.Along.Y, h.Along.X), axis)) * h.Depth / 2;
            if (Math.Abs(Vector2.Dot(d, axis)) >= Half(a) + Half(b) + gap) return false;
        }
        return true;
    }
}
