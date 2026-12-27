using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>
/// Divides the open land: forest on steep and leftover ground, the rest into fields that follow the roads.
/// Every field gets a way to it, preferably along the field boundaries.
/// </summary>
internal sealed class LandStage
{
    private const float Cell = 4;
    private const int Open = 0, Blocked = 1, Forest = 2, Way = 3;     // values >= 10 are field numbers

    private readonly GeneratorSettings _settings;
    private readonly Planner _plan;
    private readonly Grid _ground;
    private readonly int _n;
    private readonly int[] _use;
    private readonly float[] _slope;
    private readonly Rng _rng;
    /// <summary>Buildings and yards: no way leads through them.</summary>
    private readonly bool[] _solid;
    private readonly int[] _within, _seen;
    private int _stamp;
    public readonly List<Parcel> Fields = [];
    public readonly List<Vector2> Trees = [];
    /// <summary>Woods large enough to be a farmland of their own.</summary>
    public readonly List<Wood> Woods = [];
    /// <summary>Tracks laid to fields that had no way yet.</summary>
    public readonly List<Road> Access = [];

    public LandStage(GeneratorSettings settings, Planner plan, Grid ground)
    {
        (_settings, _plan, _ground) = (settings, plan, ground);
        _n = (int)(plan.Size / Cell);
        _use = new int[_n * _n];
        _slope = new float[_n * _n];
        _solid = new bool[_n * _n];
        (_within, _seen) = (new int[_n * _n], new int[_n * _n]);
        _rng = new Rng(settings.Seed, "land");
        Parallel.For(0, _n * _n, i =>
        {
            var p = At(i);
            float dx = (ground.At(p + new Vector2(8, 0)) - ground.At(p - new Vector2(8, 0))) / 16;
            float dz = (ground.At(p + new Vector2(0, 8)) - ground.At(p - new Vector2(0, 8))) / 16;
            _slope[i] = MathF.Sqrt(dx * dx + dz * dz);
        });
    }

    private Vector2 At(int i) => new((i % _n + 0.5f) * Cell - _plan.Size / 2, (i / _n + 0.5f) * Cell - _plan.Size / 2);

    private void Fill(Vector2 min, Vector2 max, Func<Vector2, bool> inside, int value)
    {
        int Index(float m) => Math.Clamp((int)((m + _plan.Size / 2) / Cell), 0, _n - 1);
        for (int z = Index(min.Y); z <= Index(max.Y); z++)
        for (int x = Index(min.X); x <= Index(max.X); x++)
            if (inside(At(z * _n + x))) _use[z * _n + x] = value;
    }

    private Noise _bend = null!;

    public void Run(NetworkStage network)
    {
        var profile = Profile.Of(_settings.Landscape);
        _bend = new Noise(new Rng(_settings.Seed, "feldraender"));
        float wooded = Math.Clamp(profile.MaxSlope * 0.55f, 0.11f, 0.145f);    // above this the woods take the slopes
        // where much farming is wanted, gentle slopes are ploughed as well
        float arable = Math.Clamp(profile.MaxSlope * 0.55f, 0.11f, _settings.Agriculture switch { Agriculture.Viel => 0.19f, Agriculture.Wenig => 0.145f, _ => 0.16f });

        Forests(wooded);
        // what is built on or wet is neither field nor forest
        for (int i = 0; i < _use.Length; i++)
        {
            int c = _plan.CellOf(At(i));
            if (_plan.Lake[c] || _plan.WaterDistance[c] < 10 || i % _n < 3 || i % _n >= _n - 3 || i / _n < 3 || i / _n >= _n - 3)
                _use[i] = Blocked;
        }
        foreach (var house in network.Houses)
        {
            float r = house.Length / 2 + 16;
            Fill(house.Centre - new Vector2(r), house.Centre + new Vector2(r), p => Vector2.Distance(p, house.Centre) < r, Blocked);
            Solid(house.Centre, house.Length / 2 + 13, p => Vector2.Distance(p, house.Centre) < house.Length / 2 + 13);
        }
        foreach (var site in network.Sites)
        {
            var r = new Vector2(site.Length + site.Depth);
            Fill(site.Centre - r, site.Centre + r, p => site.Distance(p) < 8, Blocked);
            Solid(site.Centre, r.X, p => site.Distance(p) < 8);
        }
        foreach (var road in network.Roads) Mark(road, road.Width / 2 + 3, Way);
        _ways = network.Roads;
        ForestWays();

        // the game knows 254 farmlands: where there would be more fields, they are made larger
        var open = (int[])_use.Clone();
        float largest = Largest();
        while (true)
        {
            Divide(arable, largest);
            Connect();
            Renumber();         // a new track may have cut a field in two
            Connect();
            Outlines();
            CountWoods();
            int room = MaxFarmlands - Woods.Count;
            if (Fields.Count <= room || largest > 4_000_000) break;
            largest *= Math.Max(1.25f, 1.1f * Fields.Count / room);
            open.CopyTo(_use, 0);
            Fields.Clear();
            Access.Clear();
        }
        // should larger fields not be enough, the smallest become meadow
        if (Fields.Count > MaxFarmlands - Woods.Count)
        {
            var kept = Fields.OrderByDescending(f => f.Area).Take(MaxFarmlands - Woods.Count).Select(f => f.Number).ToHashSet();
            Fields.RemoveAll(f => !kept.Contains(f.Number));
            for (int i = 0; i < Fields.Count; i++) Fields[i] = Fields[i] with { Number = i + 1 };
        }
        Access.AddRange(_forestWays);
        Plant(network.Roads);
        Hedges(network);
    }

    /// <summary>Trees along the back and the sides of every farm, just outside the plot.</summary>
    private void Hedges(NetworkStage network)
    {
        var rng = new Rng(_settings.Seed, "hofbaeume");
        // gardens: trees behind the houses that are not packed into the middle of a town
        foreach (var house in network.Houses)
        {
            var across = new Vector2(-house.Along.Y, house.Along.X);
            for (int i = 0; i < 2; i++)
            {
                var p = house.Centre + across * (rng.Value() < 0.5f ? 1 : -1) * (house.Depth / 2 + rng.Range(6, 14)) + house.Along * rng.Range(-8, 8);
                if (rng.Value() > 0.45f || Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) > _plan.Size / 2 - 4) continue;
                if (_plan.Road[_plan.CellOf(p)] || _plan.WaterDistance[_plan.CellOf(p)] < 8) continue;
                if (network.Houses.Any(h => Vector2.DistanceSquared(h.Centre, p) < h.Length * h.Length / 3)) continue;
                if (network.Sites.Any(s => s.Distance(p) < 2) || network.Nearest(p) is { } road && Vector2.Distance(road, p) < 8) continue;
                Trees.Add(p);
            }
        }
        foreach (var site in network.Sites.Where(s => !s.Civic))
        {
            var back = site.Across;
            if (Vector2.Dot(back, site.Centre - (network.Nearest(site.Centre) ?? site.Centre - back)) < 0) back = -back;
            void Row(Vector2 from, Vector2 to)
            {
                int count = (int)(Vector2.Distance(from, to) / 8);
                for (int i = 0; i <= count; i++)
                {
                    var p = Vector2.Lerp(from, to, i / (float)Math.Max(1, count)) + new Vector2(rng.Range(-1.5f, 1.5f), rng.Range(-1.5f, 1.5f));
                    if (rng.Value() < 0.8f && Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) < _plan.Size / 2 - 4 && _plan.WaterDistance[_plan.CellOf(p)] > 8) Trees.Add(p);
                }
            }
            Vector2 u = site.Along * (site.Length / 2 + 4), v = back * (site.Depth / 2 + 4);
            Row(site.Centre + v - u, site.Centre + v + u);
            if (site.Kind != SiteKind.Farm) continue;
            Row(site.Centre - u - v * 0.3f, site.Centre - u + v);
            Row(site.Centre + u - v * 0.3f, site.Centre + u + v);
        }
    }

    private void Solid(Vector2 centre, float reach, Func<Vector2, bool> inside)
    {
        for (float z = -reach; z <= reach; z += Cell)
        for (float x = -reach; x <= reach; x += Cell)
        {
            var p = centre + new Vector2(x, z);
            if (Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) < _plan.Size / 2 && inside(p))
                _solid[(int)((p.Y + _plan.Size / 2) / Cell) * _n + (int)((p.X + _plan.Size / 2) / Cell)] = true;
        }
    }

    private void Renumber()
    {
        int number = 10;
        foreach (var group in Enumerable.Range(0, _use.Length).Where(i => _use[i] >= 10).GroupBy(i => _use[i]).ToList())
            foreach (var part in Parts(_ => true, group))
            {
                int value = part.Count * Cell * Cell >= 8000 ? number++ : Open;
                foreach (var i in part) _use[i] = value;
            }
    }

    private void Mark(Road road, float half, int value)
    {
        for (int i = 0; i + 1 < road.Points.Length; i++)
        {
            Vector2 a = road.Points[i], b = road.Points[i + 1];
            Fill(Vector2.Min(a, b) - new Vector2(half), Vector2.Max(a, b) + new Vector2(half), p => WaterStage.Nearest(p, a, b).Distance <= half, value);
        }
    }

    private void Forests(float arable)
    {
        var noise = new Noise(new Rng(_settings.Seed, "wald"));
        float threshold = _settings.Agriculture switch { Agriculture.Viel => 0.52f, Agriculture.Wenig => 0.12f, _ => 0.32f };
        float steep = 1.15f;
        if (_settings.Woodland == Woodland.Viel) (threshold, steep) = (threshold - 0.3f, 0.9f);
        else if (_settings.Woodland == Woodland.Wenig) (threshold, steep) = (threshold + 0.3f, 1.6f);
        for (int i = 0; i < _use.Length; i++)
        {
            var p = At(i) / 260;
            float n = noise.At(p.X, p.Y) + 0.4f * noise.At(p.X * 2.7f, p.Y * 2.7f);
            if (_slope[i] > arable * steep && n > -0.45f || n > threshold + 0.25f) _use[i] = Forest;
        }
        // no specks and no ragged edges
        for (int round = 0; round < 3; round++)
        {
            var before = (int[])_use.Clone();
            for (int z = 2; z < _n - 2; z++)
            for (int x = 2; x < _n - 2; x++)
            {
                int wood = 0;
                for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                    if (before[(z + dz) * _n + x + dx] == Forest) wood++;
                _use[z * _n + x] = wood >= 13 ? Forest : Open;
            }
        }
        foreach (var part in Parts(i => _use[i] == Forest))
            if (part.Count * Cell * Cell < 4000)
                foreach (var i in part) _use[i] = Open;
    }

    /// <summary>Connected areas (over edges, not corners) of the cells that match.</summary>
    private List<List<int>> Parts(Func<int, bool> match, IEnumerable<int>? within = null)
    {
        var parts = new List<List<int>>();
        int stamp = ++_stamp;
        if (within is not null)
            foreach (var i in within) _within[i] = stamp;
        foreach (var start in within ?? Enumerable.Range(0, _n * _n))
        {
            if (_seen[start] == stamp || !match(start)) continue;
            _seen[start] = stamp;
            var part = new List<int> { start };
            for (int k = 0; k < part.Count; k++)
                foreach (var next in Next(part[k]))
                    if ((within is null || _within[next] == stamp) && _seen[next] != stamp && match(next))
                    {
                        _seen[next] = stamp;
                        part.Add(next);
                    }
            parts.Add(part);
        }
        return parts;
    }

    private IEnumerable<int> Next(int i)
    {
        int x = i % _n, z = i / _n;
        if (x > 0) yield return i - 1;
        if (x < _n - 1) yield return i + 1;
        if (z > 0) yield return i - _n;
        if (z < _n - 1) yield return i + _n;
    }

    /// <summary>Most farmlands for fields and woods together.</summary>
    public const int MaxFarmlands = 250;
    /// <summary>Most woods with a farmland of their own; the rest belongs to the land beside it.</summary>
    private const int MaxWoods = 90;

    private void CountWoods()
    {
        Woods.Clear();
        Woods.AddRange(Parts(i => _use[i] == Forest)
            .Where(p => p.Count * Cell * Cell >= 10_000)
            .OrderByDescending(p => p.Count).Take(MaxWoods)
            .Select(p => new Wood(At(p[p.Count / 2]), p.Count * Cell * Cell)
            {
                Outline = PdaStudio.Core.CellOutline.Trace(p, _n, (x, z) => At(z * _n + x) - new Vector2(Cell / 2)),
            }));
    }

    /// <summary>The size above which a piece of land is cut again; large maps get large fields.</summary>
    private float Largest() => Math.Clamp(_plan.Size / 4096f, 1, 2) *
        _settings.Agriculture switch { Agriculture.Viel => 160_000, Agriculture.Wenig => 60_000, _ => 100_000 };

    /// <summary>Cuts the open land into fields, each part across its longer side, aligned with the nearest road.</summary>
    private void Divide(float arable, float largest)
    {
        int number = 10;
        var waiting = new Queue<List<int>>(Parts(i => _use[i] == Open && _slope[i] <= arable));
        while (waiting.TryDequeue(out var part))
        {
            float area = part.Count * Cell * Cell;
            if (area < 8000) continue;      // stays meadow
            var centre = part.Aggregate(Vector2.Zero, (s, i) => s + At(i)) / part.Count;
            var u = Direction(centre);
            var v = new Vector2(-u.Y, u.X);
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            foreach (var i in part)
            {
                var d = At(i) - centre;
                float a = Vector2.Dot(d, u), b = Vector2.Dot(d, v);
                (minU, maxU, minV, maxV) = (Math.Min(minU, a), Math.Max(maxU, a), Math.Min(minV, b), Math.Max(maxV, b));
            }
            var hole = Hole(part);
            float limit = largest * _rng.Range(0.6f, 1.25f);
            float ragged = area / Math.Max(1, (maxU - minU) * (maxV - minV));
            if (hole is null && (area <= limit && (ragged > 0.55f || area < 30_000)))
            {
                foreach (var i in part) _use[i] = number;
                number++;
                continue;
            }
            bool alongU = maxU - minU > maxV - minV;
            var axis = alongU ? u : v;
            // field boundaries are rarely square: the cut leans a little and swings with the ground
            float lean = _rng.Range(-0.3f, 0.3f);
            var across = Vector2.Normalize(axis + new Vector2(-axis.Y, axis.X) * (hole is null ? lean : 0));
            float low = alongU ? minU : minV, high = alongU ? maxU : maxV;
            float cut = hole is { } h ? Vector2.Dot(h - centre, axis) : low + (high - low) * _rng.Range(0.42f, 0.58f);
            var rest = part.Where(i =>
            {
                var p = At(i);
                return Math.Abs(Vector2.Dot(p - centre, across) + 15 * _bend.At(p.X / 110, p.Y / 110) - cut) > 3.2f;
            }).ToList();
            if (rest.Count == part.Count) continue;
            foreach (var piece in Parts(_ => true, rest)) waiting.Enqueue(piece);
        }
    }

    /// <summary>A point inside something the part surrounds (a house, a pond, a wood); a field has no holes.</summary>
    private Vector2? Hole(List<int> part)
    {
        var cells = part.ToHashSet();
        int x0 = part.Min(i => i % _n) - 1, x1 = part.Max(i => i % _n) + 1, z0 = part.Min(i => i / _n) - 1, z1 = part.Max(i => i / _n) + 1;
        var outside = new HashSet<int>();
        var queue = new Queue<(int X, int Z)>();
        queue.Enqueue((x0, z0));
        var seen = new HashSet<(int, int)> { (x0, z0) };
        while (queue.TryDequeue(out var c))
        {
            if (c.X >= 0 && c.Z >= 0 && c.X < _n && c.Z < _n) outside.Add(c.Z * _n + c.X);
            foreach (var (x, z) in new[] { (c.X + 1, c.Z), (c.X - 1, c.Z), (c.X, c.Z + 1), (c.X, c.Z - 1) })
                if (x >= x0 && x <= x1 && z >= z0 && z <= z1 && !(x >= 0 && z >= 0 && x < _n && z < _n && cells.Contains(z * _n + x)) && seen.Add((x, z)))
                    queue.Enqueue((x, z));
        }
        var inner = new List<int>();
        for (int z = Math.Max(0, z0); z <= Math.Min(_n - 1, z1); z++)
        for (int x = Math.Max(0, x0); x <= Math.Min(_n - 1, x1); x++)
            if (!cells.Contains(z * _n + x) && !outside.Contains(z * _n + x)) inner.Add(z * _n + x);
        return inner.Count < 3 ? null : At(inner[inner.Count / 2]);
    }

    private readonly List<(Vector2 At, Vector2 Along)> _directions = [];

    private Vector2 Direction(Vector2 at)
    {
        float best = float.MaxValue;
        var along = Vector2.UnitX;
        foreach (var (p, a) in _directions)
            if (Vector2.DistanceSquared(p, at) < best) (best, along) = (Vector2.DistanceSquared(p, at), a);
        return along;
    }

    public void Directions(IEnumerable<Road> roads)
    {
        foreach (var road in roads)
            for (int i = 8; i + 8 < road.Points.Length; i += 16)
                _directions.Add((road.Points[i], Vector2.Normalize(road.Points[i + 8] - road.Points[i - 8])));
    }

    /// <summary>Fields without a road get a track: the cheapest way runs along the boundaries between the fields.</summary>
    private void Connect()
    {
        var reached = new HashSet<int>();
        for (int i = 0; i < _use.Length; i++)
            if (_use[i] == Way)
                foreach (var next in Around(i, 2))
                    if (_use[next] >= 10) reached.Add(_use[next]);

        var cost = new float[_n * _n];
        var from = new int[_n * _n];
        Array.Fill(cost, float.MaxValue);
        var queue = new PriorityQueue<int, float>();
        void Start(int i) { cost[i] = 0; from[i] = -1; queue.Enqueue(i, 0); }
        for (int i = 0; i < _use.Length; i++)
            if (_use[i] == Way && !_plan.River[_plan.CellOf(At(i))]) Start(i);

        while (queue.TryDequeue(out int c, out float so))
        {
            if (so > cost[c]) continue;
            int field = _use[c];
            if (field >= 10 && !reached.Contains(field))
            {
                Lay(c, from, reached);
                // the new way is a starting point for the fields behind it
                for (int k = from[c]; k >= 0 && cost[k] > 0; k = from[k]) Start(k);
                continue;
            }
            foreach (var next in Around(c, 1))
            {
                int p = _plan.CellOf(At(next));
                if (_plan.Lake[p] || _plan.River[p] || _plan.WaterDistance[p] < 10 || _solid[next]) continue;     // a way on the shore cannot lie level
                float step = Vector2.Distance(At(c), At(next));
                float factor = _use[next] >= 10 ? (reached.Contains(_use[next]) ? 6 : 4) : _use[next] == Forest ? 3 : _use[next] == Blocked ? 5 : 1;
                float climb = Math.Max(0, _slope[next] - 0.11f) * 60;
                float total = so + step * (factor + climb);
                if (total >= cost[next]) continue;
                (cost[next], from[next]) = (total, c);
                queue.Enqueue(next, total);
            }
        }
        // a field nobody can reach stays meadow
        for (int i = 0; i < _use.Length; i++)
            if (_use[i] >= 10 && !reached.Contains(_use[i])) _use[i] = Open;
    }

    private IEnumerable<int> Around(int i, int radius)
    {
        int x = i % _n, z = i / _n;
        for (int dz = -radius; dz <= radius; dz++)
        for (int dx = -radius; dx <= radius; dx++)
            if ((dx | dz) != 0 && x + dx >= 0 && z + dz >= 0 && x + dx < _n && z + dz < _n) yield return (z + dz) * _n + x + dx;
    }

    private void Lay(int goal, int[] from, HashSet<int> reached)
    {
        reached.Add(_use[goal]);
        var cells = new List<int> { goal };
        for (int k = from[goal]; k >= 0; k = from[k])
        {
            cells.Add(k);
            if (_use[k] == Way) break;
        }
        if (cells.Count < 3) return;
        cells.Reverse();
        if ((cells.Count - 1) * Cell < 40)
        {
            int number = _use[goal];
            foreach (var cell in cells)
                foreach (var next in Around(cell, 3).Append(cell))
                    if (_use[next] is Open or Way && !_solid[next] && !OnRoad(At(next))) _use[next] = number;
            return;
        }
        Access.Add(Track(cells));
    }

    private bool OnRoad(Vector2 p) => _ways.Concat(_forestWays).Concat(Access).Any(road =>
        Enumerable.Range(0, road.Points.Length - 1).Any(i => WaterStage.Nearest(p, road.Points[i], road.Points[i + 1]).Distance < road.Width / 2 + 2));

    private List<Road> _ways = [];
    private readonly List<Road> _forestWays = [];

    /// <summary>A track along the cells; where it starts it is carried onto the middle of the way it leaves.</summary>
    private Road Track(List<int> cells)
    {
        var points = cells.Where((_, k) => k % 3 == 0 || k == cells.Count - 1).Select(At).ToList();
        (float Distance, Vector2 On) nearest = (30, default);
        foreach (var road in _ways.Concat(_forestWays).Concat(Access))
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                var (distance, t) = WaterStage.Nearest(points[0], road.Points[i], road.Points[i + 1]);
                if (distance < nearest.Distance) nearest = (distance, Vector2.Lerp(road.Points[i], road.Points[i + 1], t));
            }
        if (nearest.Distance < 30)
        {
            points.Insert(0, nearest.On);
            // no hook back where the way joins: the first points behind the junction go
            while (points.Count > 2 && Vector2.Dot(Vector2.Normalize(points[1] - points[0]), Vector2.Normalize(points[2] - points[1])) < 0.2f)
                points.RemoveAt(1);
        }
        var track = new Road(RoadKind.Track, [.. NetworkStage.Resample(WaterStage.Smooth(points, 2), 6)]);
        Mark(track, track.Width / 2 + 2, Way);
        return track;
    }

    /// <summary>
    /// Every wood of two hectares and more gets a way up to it and a little way in. The fields are laid out afterwards
    /// around these ways.
    /// </summary>
    private void ForestWays()
    {
        _forestWays.Clear();
        var woodOf = new int[_n * _n];
        var woods = Parts(i => _use[i] == Forest).Where(p => p.Count * Cell * Cell > 20_000).ToList();
        for (int w = 0; w < woods.Count; w++)
            foreach (var i in woods[w]) woodOf[i] = w + 1;
        // a wood that a way already touches needs no other
        var reached = woods.Select(p => p.Any(i => Around(i, 3).Any(k => _use[k] == Way))).ToArray();

        // one search from all ways at once; each new way is a starting point for the woods behind it
        var cost = new float[_n * _n];
        var from = new int[_n * _n];
        Array.Fill(cost, float.MaxValue);
        var queue = new PriorityQueue<int, float>();
        void Start(int i) { cost[i] = 0; from[i] = -1; queue.Enqueue(i, 0); }
        for (int i = 0; i < _use.Length; i++)
            if (_use[i] == Way && !_plan.River[_plan.CellOf(At(i))]) Start(i);
        while (queue.TryDequeue(out int c, out float so))
        {
            if (so > cost[c]) continue;
            if (so > 900) break;        // no forest way runs half across the map
            if (woodOf[c] > 0 && !reached[woodOf[c] - 1])
            {
                reached[woodOf[c] - 1] = true;
                var cells = new List<int> { c };
                for (int k = from[c]; k >= 0; k = from[k]) cells.Add(k);
                cells.Reverse();
                if (cells.Count >= 3) _forestWays.Add(Track(cells));
                foreach (var k in cells) Start(k);
                continue;
            }
            foreach (var next in Around(c, 1))
            {
                int p = _plan.CellOf(At(next));
                if (_plan.Lake[p] || _plan.River[p] || _plan.WaterDistance[p] < 10 || _solid[next]) continue;
                float climb = Math.Max(0, _slope[next] - 0.11f) * 60;
                float total = so + Vector2.Distance(At(c), At(next)) * (1 + climb);
                if (total >= cost[next]) continue;
                (cost[next], from[next]) = (total, c);
                queue.Enqueue(next, total);
            }
        }
    }

    /// <summary>Traces the border of every field and drops what has become too small.</summary>
    private void Outlines()
    {
        var parts = new List<List<int>>();
        foreach (var group in Enumerable.Range(0, _use.Length).Where(i => _use[i] >= 10).GroupBy(i => _use[i]).ToList())
        {
            // a track may have cut a field in two
            foreach (var part in Parts(_ => true, group))
                // what still has no way stays meadow
                if (part.Count * Cell * Cell >= 8000 && part.Any(i => Around(i, 2).Any(k => _use[k] == Way))) parts.Add(part);
                else foreach (var i in part) _use[i] = Open;
        }
        var found = new List<(Vector2[] Outline, Vector2 Label, float Area)>();
        foreach (var part in parts)
        {
            var outline = Simplify(Natural(Simplify(Trace(part), 6.5f)), 1.6f);
            if (outline.Length >= 3) found.Add((outline, Deepest(part), part.Count * Cell * Cell));
        }
        foreach (var f in found.OrderBy(f => (int)((f.Label.Y + _plan.Size / 2) / 250)).ThenBy(f => f.Label.X))
            Fields.Add(new Parcel(Fields.Count + 1, f.Outline, f.Label, f.Area));
    }

    /// <summary>
    /// A field edge as a farmer ploughs it: corners rounded off and long edges gently bowed. Beside ways, water and
    /// buildings the edge stays where it is. The bowing depends only on the place, so neighbours bow alike.
    /// </summary>
    private Vector2[] Natural(Vector2[] line)
    {
        if (line.Length < 3) return line;
        var points = new List<Vector2>();
        for (int i = 0; i < line.Length; i++)
        {
            Vector2 a = line[i], b = line[(i + 1) % line.Length];
            int steps = Math.Max(1, (int)(Vector2.Distance(a, b) / 9));
            for (int k = 0; k < steps; k++) points.Add(Vector2.Lerp(a, b, k / (float)steps));
        }
        var at = points.ToArray();
        bool Free(Vector2 p)
        {
            int x = (int)((p.X + _plan.Size / 2) / Cell), z = (int)((p.Y + _plan.Size / 2) / Cell);
            if (x < 0 || z < 0 || x >= _n || z >= _n) return false;
            return _use[z * _n + x] is not (Way or Blocked);
        }
        // an edge along a way stays on it, or the field would lose its access
        var held = at.Select(p =>
        {
            int x = (int)((p.X + _plan.Size / 2) / Cell), z = (int)((p.Y + _plan.Size / 2) / Cell);
            for (int dz = -3; dz <= 3; dz++)
            for (int dx = -3; dx <= 3; dx++)
                if (x + dx >= 0 && z + dz >= 0 && x + dx < _n && z + dz < _n && _use[(z + dz) * _n + x + dx] == Way) return true;
            return false;
        }).ToArray();
        var round = (Vector2[])at.Clone();
        for (int pass = 0; pass < 7; pass++)
        {
            var next = (Vector2[])round.Clone();
            for (int i = 0; i < round.Length; i++)
            {
                var p = (round[(i + round.Length - 1) % round.Length] + round[i] * 2 + round[(i + 1) % round.Length]) / 4;
                if (!held[i] && (Free(p) || Vector2.DistanceSquared(p, at[i]) < 4)) next[i] = p;
            }
            round = next;
        }
        for (int i = 0; i < round.Length; i++)
        {
            var p = round[i];
            var moved = p + 7 * new Vector2(_bend.At(p.X / 75 + 40, p.Y / 75), _bend.At(p.X / 75, p.Y / 75 + 40));
            // room on every side, or the edge belongs to a way or a shore
            if (!held[i] && Free(moved) && Free(p + new Vector2(9, 0)) && Free(p - new Vector2(9, 0)) && Free(p + new Vector2(0, 9)) && Free(p - new Vector2(0, 9)))
                round[i] = moved;
        }
        return round;
    }

    /// <summary>Road cuttings are dug after the fields are laid out: a field that got a bank in it is meadow.</summary>
    public void DropSteep()
    {
        Fields.RemoveAll(field =>
        {
            float minX = field.Outline.Min(p => p.X), maxX = field.Outline.Max(p => p.X), minZ = field.Outline.Min(p => p.Y), maxZ = field.Outline.Max(p => p.Y);
            int inside = 0, steep = 0;
            for (float z = minZ; z <= maxZ; z += 6)
            for (float x = minX; x <= maxX; x += 6)
            {
                var p = new Vector2(x, z);
                if (!TerrainChecks.Inside(field.Outline, p)) continue;
                inside++;
                var slope = new Vector2(_ground.At(p + new Vector2(6, 0)) - _ground.At(p - new Vector2(6, 0)),
                    _ground.At(p + new Vector2(0, 6)) - _ground.At(p - new Vector2(0, 6))) / 12;
                if (slope.Length() > 0.22f) steep++;
            }
            return steep > inside * 0.04f;
        });
        for (int i = 0; i < Fields.Count; i++) Fields[i] = Fields[i] with { Number = i + 1 };
    }

    /// <summary>The longest closed line along the outer edges of the cells.</summary>
    private Vector2[] Trace(List<int> part)
    {
        var cells = part.ToHashSet();
        var edges = new Dictionary<(int, int), List<(int, int)>>();
        void Edge((int, int) a, (int, int) b) { if (!edges.TryGetValue(a, out var list)) edges[a] = list = []; list.Add(b); }
        foreach (var i in part)
        {
            int x = i % _n, z = i / _n;
            if (z == 0 || !cells.Contains(i - _n)) Edge((x, z), (x + 1, z));
            if (x == _n - 1 || !cells.Contains(i + 1)) Edge((x + 1, z), (x + 1, z + 1));
            if (z == _n - 1 || !cells.Contains(i + _n)) Edge((x + 1, z + 1), (x, z + 1));
            if (x == 0 || !cells.Contains(i - 1)) Edge((x, z + 1), (x, z));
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
        return longest.Select(c => new Vector2(c.Item1 * Cell - _plan.Size / 2, c.Item2 * Cell - _plan.Size / 2)).ToArray();
    }

    /// <summary>Douglas-Peucker on a closed line.</summary>
    private static Vector2[] Simplify(Vector2[] line, float tolerance)
    {
        if (line.Length < 8) return line;
        int far = Enumerable.Range(0, line.Length).MaxBy(i => Vector2.DistanceSquared(line[i], line[0]));
        var keep = new bool[line.Length + 1];
        keep[0] = keep[far] = keep[line.Length] = true;
        var work = new Stack<(int, int)>();
        work.Push((0, far));
        work.Push((far, line.Length));
        while (work.TryPop(out var span))
        {
            var (a, b) = span;
            float worst = tolerance;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                float d = WaterStage.Nearest(line[i], line[a], line[b % line.Length]).Distance;
                if (d > worst) (worst, at) = (d, i);
            }
            if (at < 0) continue;
            keep[at] = true;
            work.Push((a, at));
            work.Push((at, b));
        }
        return line.Where((_, i) => keep[i]).ToArray();
    }

    /// <summary>The point of a field farthest from its border, for the number.</summary>
    private Vector2 Deepest(List<int> part)
    {
        var left = part.ToHashSet();
        var last = part;
        while (left.Count > 0)
        {
            var border = left.Where(i => Next(i).Count(left.Contains) < 4).ToList();
            if (border.Count == 0) break;
            last = border;
            left.ExceptWith(border);
        }
        return At(last[last.Count / 2]);
    }

    private void Plant(List<Road> roads)
    {
        var rng = new Rng(_settings.Seed, "baeume");
        foreach (var road in Access) Mark(road, road.Width / 2 + 3, Way);
        // large maps are seen from farther away: fewer, the woods look the same
        float spacing = _plan.Size > 4500 ? 11 : 7;
        for (float z = -_plan.Size / 2 + 3; z < _plan.Size / 2; z += spacing)
        for (float x = -_plan.Size / 2 + 3; x < _plan.Size / 2; x += spacing)
        {
            var p = new Vector2(x + rng.Range(-2.5f, 2.5f), z + rng.Range(-2.5f, 2.5f));
            int i = Math.Clamp((int)((p.Y + _plan.Size / 2) / Cell), 0, _n - 1) * _n + Math.Clamp((int)((p.X + _plan.Size / 2) / Cell), 0, _n - 1);
            if (_use[i] == Forest) Trees.Add(p);
        }
    }
}
