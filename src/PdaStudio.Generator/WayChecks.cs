using PdaStudio.Text;
using System.Numerics;

namespace PdaStudio.Generator;

public enum WayProblem { Unconnected, DeadEnd, Gap, Duplicate, SharpTurn, SelfCrossing, NoAccess }

/// <summary>A fault in the net of ways, where it is and, if there is one, the change that would mend it.</summary>
public sealed record WayFinding(WayProblem Problem, string Title, string Why, Vector2 At)
{
    /// <summary>The road it is about, by its key in <see cref="RoadDesigner"/>; null for places without a way.</summary>
    public string? Road { get; init; }
    public RoadEdit? Fix { get; init; }
    public string? FixText { get; init; }
    /// <summary>The road's new line if the change is taken; empty means the road goes.</summary>
    internal Vector2[]? Line { get; init; }
}

/// <summary>
/// Does every way of a generated map serve a purpose and hang together with the rest? Works on the lines the road
/// editor shows, so that a suggested change is an ordinary road edit the user can take or leave.
/// </summary>
public static class WayChecks
{
    public static List<WayFinding> Run(WorldPlan plan, IReadOnlyList<RoadLineInfo> roads) => new Net(plan, roads).Run();

    public static List<WayFinding> Run(WorldPlan plan) => Run(plan, RoadDesigner.Build(plan, []).Roads);

    private static string NameOf(RoadKind kind) => kind switch { RoadKind.Main => L.T("Landstraße"), RoadKind.Street => L.T("Straße"), _ => L.T("Feldweg") };

    private sealed class Net
    {
        private const float Cell = 32;
        private readonly WorldPlan _plan;
        private readonly IReadOnlyList<RoadLineInfo> _roads;
        private readonly Dictionary<(int, int), List<(int Road, int Index)>> _cells = [];
        private readonly List<WayFinding> _found = [];
        private readonly HashSet<int>[] _links;

        public Net(WorldPlan plan, IReadOnlyList<RoadLineInfo> roads)
        {
            (_plan, _roads) = (plan, roads);
            _links = [.. roads.Select(_ => new HashSet<int>())];
            for (int r = 0; r < roads.Count; r++)
            {
                var line = roads[r].Line;
                for (int i = 0; i + 1 < line.Length; i++)
                    for (int x = Index(Math.Min(line[i].X, line[i + 1].X)); x <= Index(Math.Max(line[i].X, line[i + 1].X)); x++)
                    for (int z = Index(Math.Min(line[i].Y, line[i + 1].Y)); z <= Index(Math.Max(line[i].Y, line[i + 1].Y)); z++)
                    {
                        if (!_cells.TryGetValue((x, z), out var list)) _cells[(x, z)] = list = [];
                        list.Add((r, i));
                    }
            }
        }

        private static int Index(float m) => (int)MathF.Floor(m / Cell);

        private IEnumerable<(int Road, int Index, float Distance, Vector2 On)> Near(Vector2 p, float reach)
        {
            var seen = new HashSet<(int, int)>();
            for (int x = Index(p.X - reach); x <= Index(p.X + reach); x++)
            for (int z = Index(p.Y - reach); z <= Index(p.Y + reach); z++)
                if (_cells.TryGetValue((x, z), out var list))
                    foreach (var (r, i) in list)
                    {
                        if (!seen.Add((r, i))) continue;
                        Vector2 a = _roads[r].Line[i], b = _roads[r].Line[i + 1];
                        var (distance, t) = WaterStage.Nearest(p, a, b);
                        if (distance <= reach) yield return (r, i, distance, Vector2.Lerp(a, b, t));
                    }
        }

        private bool AtEdge(Vector2 p) => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) > _plan.Heights.Size / 2 - 12;

        private static bool Ring(RoadLineInfo road) => road.Line.Length > 3 && Vector2.Distance(road.Line[0], road.Line[^1]) < 1;

        private static float ToOutline(Vector2[] outline, Vector2 p) =>
            TerrainChecks.Inside(outline, p) ? 0 : Enumerable.Range(0, outline.Length)
                .Min(i => WaterStage.Nearest(p, outline[i], outline[(i + 1) % outline.Length]).Distance);

        /// <summary>Is there something at this spot a way can be there for?</summary>
        private bool Leads(Vector2 p, RoadKind kind) =>
            AtEdge(p)
            || _plan.Sites.Any(s => s.Distance(p) < 16)
            || _plan.Houses.Any(h => Vector2.Distance(h.Centre, p) < h.Length / 2 + 22)
            || kind != RoadKind.Main && _plan.Fields.Any(f => ToOutline(f.Outline, p) < 16)
            || kind == RoadKind.Track && _plan.Woods.Any(w => w.Outline.Length > 2 && ToOutline(w.Outline, p) < 16);

        public List<WayFinding> Run()
        {
            Links();
            Ends();
            Components();
            Doubles();
            Courses();
            Targets();
            return _found;
        }

        /// <summary>Two ways are joined where one ends on the other or where they cross.</summary>
        private void Links()
        {
            for (int r = 0; r < _roads.Count; r++)
            {
                var line = _roads[r].Line;
                foreach (var end in new[] { line[0], line[^1] })
                    foreach (var near in Near(end, 12))
                        if (near.Road != r && near.Distance <= _roads[near.Road].Width / 2 + 2) Join(r, near.Road);
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    var middle = (line[i] + line[i + 1]) / 2;
                    foreach (var near in Near(middle, Vector2.Distance(line[i], line[i + 1]) / 2 + 1))
                        if (near.Road > r && Crosses(line[i], line[i + 1], _roads[near.Road].Line[near.Index], _roads[near.Road].Line[near.Index + 1]))
                            Join(r, near.Road);
                }
            }

            void Join(int a, int b) { _links[a].Add(b); _links[b].Add(a); }
        }

        private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            static float Side(Vector2 from, Vector2 to, Vector2 p) => (to.X - from.X) * (p.Y - from.Y) - (to.Y - from.Y) * (p.X - from.X);
            return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
        }

        private static float Length(IReadOnlyList<Vector2> line) => Enumerable.Range(1, line.Count - 1).Sum(i => Vector2.Distance(line[i - 1], line[i]));

        /// <summary>The road cut back from one end to the last spot where it joins a way or serves something.</summary>
        private Vector2[] Trim(int r, bool start)
        {
            var road = _roads[r];
            var line = NetworkStage.Resample([.. road.Line], 4);
            if (!start) line.Reverse();
            for (int i = 1; i < line.Count; i++)
                if (Leads(line[i], road.Kind) || Near(line[i], 12).Any(n => n.Road != r && n.Distance <= _roads[n.Road].Width / 2 + 2))
                {
                    var rest = line.Skip(i).ToList();
                    if (rest.Count < 2 || Length(rest) < 20) return [];
                    if (!start) rest.Reverse();
                    return [.. NetworkStage.Resample(rest, 6)];
                }
            return [];
        }

        private static RoadEdit Replace(RoadLineInfo road, Vector2[] line) => line.Length < 2
            ? new RoadEdit { Id = road.Key, Removed = true }
            : new RoadEdit { Id = road.Key, Kind = road.Kind, Width = road.Width, Points = [.. RoadDesigner.Controls(line, 2).Select(p => new[] { p.X, p.Y })] };

        /// <summary>The line carried on from one of its ends to a spot, as a road edit that replaces the road.</summary>
        private RoadEdit Carry(int r, bool start, Vector2 to)
        {
            var road = _roads[r];
            var points = road.Controls.ToList();
            points.Insert(start ? 0 : points.Count, to);
            return new RoadEdit { Id = road.Key, Kind = road.Kind, Width = road.Width, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        }

        private Vector2[] Carried(int r, bool start, Vector2 to)
        {
            var line = _roads[r].Line.ToList();
            var from = start ? line[0] : line[^1];
            int steps = (int)(Vector2.Distance(from, to) / 6) + 1;
            for (int k = 1; k <= steps; k++) line.Insert(start ? 0 : line.Count, Vector2.Lerp(from, to, k / (float)steps));
            return [.. line];
        }

        private void Ends()
        {
            for (int r = 0; r < _roads.Count; r++)
            {
                var road = _roads[r];
                if (Ring(road)) continue;
                foreach (bool start in new[] { true, false })
                {
                    var end = start ? road.Line[0] : road.Line[^1];
                    var others = Near(end, 30).Where(n => n.Road != r).ToList();
                    if (others.Any(n => n.Distance <= _roads[n.Road].Width / 2 + 2) || Leads(end, road.Kind)) continue;
                    if (others.Count > 0)
                    {
                        var next = others.MinBy(n => n.Distance);
                        _found.Add(new(WayProblem.Gap, L.F($"{NameOf(road.Kind)} endet kurz vor einem anderen Weg"),
                            L.F($"Es fehlen {next.Distance:0} m bis zum Anschluss."), end)
                            { Road = road.Key, Fix = Carry(r, start, next.On), FixText = L.T("Bis zum Weg verlängern"), Line = Carried(r, start, next.On) });
                    }
                    else
                    {
                        var rest = Trim(r, start);
                        _found.Add(new(WayProblem.DeadEnd, L.F($"{NameOf(road.Kind)} endet im Nirgendwo"),
                            L.T("Am Ende liegt kein Hof, Haus, Feld oder Wald und kein anderer Weg."), end)
                            { Road = road.Key, Fix = Replace(road, rest), FixText = rest.Length < 2 ? L.T("Weg entfernen") : L.T("Bis zur letzten Abzweigung kürzen"), Line = rest });
                    }
                }
            }
        }

        private void Components()
        {
            var seen = new bool[_roads.Count];
            var groups = new List<List<int>>();
            for (int r = 0; r < _roads.Count; r++)
            {
                if (seen[r]) continue;
                var group = new List<int> { r };
                seen[r] = true;
                for (int k = 0; k < group.Count; k++)
                    foreach (var other in _links[group[k]])
                        if (!seen[other]) { seen[other] = true; group.Add(other); }
                groups.Add(group);
            }
            if (groups.Count < 2) return;
            var main = groups.MaxBy(g => g.Sum(r => _roads[r].Line.Length))!.ToHashSet();
            foreach (var group in groups.Where(g => !main.Contains(g[0])))
            {
                // the shortest way over to the large net
                (float Distance, int Road, bool Start, Vector2 On) best = (float.MaxValue, 0, true, default);
                foreach (var r in group)
                    foreach (bool start in new[] { true, false })
                        foreach (var near in Near(start ? _roads[r].Line[0] : _roads[r].Line[^1], 250))
                            if (main.Contains(near.Road) && near.Distance < best.Distance) best = (near.Distance, r, start, near.On);
                var road = _roads[group[0]];
                var finding = new WayFinding(WayProblem.Unconnected, L.F($"{NameOf(road.Kind)} ohne Verbindung zum Netz"),
                    group.Count == 1 ? L.T("Dieser Weg hängt an keinem anderen.") : L.F($"{group.Count} Wege bilden eine eigene Insel."), road.Line[road.Line.Length / 2])
                    { Road = road.Key };
                if (best.Distance < float.MaxValue)
                    finding = finding with { Road = _roads[best.Road].Key, Fix = Carry(best.Road, best.Start, best.On), FixText = L.T("An das Netz anschließen"), Line = Carried(best.Road, best.Start, best.On) };
                _found.Add(finding);
            }
        }

        /// <summary>Stretches on which one way runs on top of or right beside another.</summary>
        private void Doubles()
        {
            var reported = new HashSet<(int, int)>();
            for (int r = 0; r < _roads.Count; r++)
            {
                var road = _roads[r];
                if (Ring(road)) continue;
                var samples = NetworkStage.Resample([.. road.Line], 6);
                var run = new Dictionary<int, int>();
                var covered = new Dictionary<int, int>();
                for (int i = 1; i + 1 < samples.Count; i++)
                {
                    var way = Vector2.Normalize(samples[i + 1] - samples[i - 1]);
                    var beside = new HashSet<int>();
                    foreach (var near in Near(samples[i], 12))
                    {
                        var other = _roads[near.Road];
                        if (near.Road == r || Ring(other) || near.Distance > (road.Width + other.Width) / 2 + 1) continue;
                        var along = Vector2.Normalize(other.Line[near.Index + 1] - other.Line[near.Index]);
                        if (Math.Abs(Vector2.Dot(way, along)) > 0.93f) beside.Add(near.Road);
                    }
                    foreach (var o in run.Keys.Except(beside).ToList()) run[o] = 0;
                    foreach (var o in beside)
                    {
                        run[o] = run.GetValueOrDefault(o) + 1;
                        covered[o] = covered.GetValueOrDefault(o) + 1;
                        // 36 m: longer than the narrow angle in which two ways part
                        if (run[o] < 7 || !reported.Add((Math.Min(r, o), Math.Max(r, o)))) continue;
                        _found.Add(new(WayProblem.Duplicate, L.T("Zwei Wege liegen nebeneinander"),
                            L.F($"{NameOf(road.Kind)} und {NameOf(_roads[o].Kind)} laufen auf derselben Strecke."), samples[i]) { Road = road.Key });
                    }
                }
                foreach (var (o, count) in covered)
                {
                    if (count < samples.Count * 0.8f || !reported.Contains((Math.Min(r, o), Math.Max(r, o)))) continue;
                    int at = _found.FindIndex(f => f.Problem == WayProblem.Duplicate && f.Road == road.Key);
                    if (at >= 0) _found[at] = _found[at] with { Fix = new RoadEdit { Id = road.Key, Removed = true }, FixText = L.T("Doppelten Weg entfernen"), Line = [] };
                }
            }
        }

        private void Courses()
        {
            for (int r = 0; r < _roads.Count; r++)
            {
                var road = _roads[r];
                if (Ring(road)) continue;
                var p = NetworkStage.Resample([.. road.Line], 6);
                for (int i = 4; i + 4 < p.Count; i++)
                {
                    var before = Vector2.Normalize(p[i] - p[i - 4]);
                    var after = Vector2.Normalize(p[i + 4] - p[i]);
                    if (Vector2.Dot(before, after) > -0.25f) continue;      // more than 105 degrees within 48 m
                    _found.Add(new(WayProblem.SharpTurn, L.F($"{NameOf(road.Kind)} knickt scharf ab"),
                        L.T("Die Richtung kehrt sich auf kurzer Strecke fast um."), p[i]) { Road = road.Key });
                    break;
                }
                for (int i = 0; i + 1 < p.Count; i++)
                {
                    bool looped = false;
                    for (int k = i + 3; k + 1 < p.Count && !looped; k++) looped = Crosses(p[i], p[i + 1], p[k], p[k + 1]);
                    if (!looped) continue;
                    _found.Add(new(WayProblem.SelfCrossing, L.F($"{NameOf(road.Kind)} kreuzt sich selbst"), L.T("Der Weg läuft eine unnötige Schleife."), p[i]) { Road = road.Key });
                    break;
                }
            }
        }

        /// <summary>Farms, works, fields, woods and villages that no way leads to.</summary>
        private void Targets()
        {
            foreach (var site in _plan.Sites.Where(s => !s.Civic))
            {
                float reach = MathF.Sqrt(site.Length * site.Length + site.Depth * site.Depth) / 2 + 60;
                var near = Near(site.Centre, reach).ToList();
                if (near.Any(n => site.Distance(n.On) < 2)) continue;
                var finding = new WayFinding(WayProblem.NoAccess, L.F($"{site.Name} hat keine Zufahrt"), L.T("Kein Weg führt bis auf das Grundstück."), site.Centre);
                if (near.Count > 0)
                {
                    var from = near.MinBy(n => site.Distance(n.On));
                    var kind = _roads[from.Road].Kind == RoadKind.Track ? RoadKind.Track : RoadKind.Street;
                    var inside = Vector2.Lerp(from.On, site.Centre, 0.9f);
                    var local = inside - site.Centre;
                    inside = site.Centre + site.Along * Math.Clamp(Vector2.Dot(local, site.Along), -site.Length * 0.4f, site.Length * 0.4f)
                                         + site.Across * Math.Clamp(Vector2.Dot(local, site.Across), -site.Depth * 0.4f, site.Depth * 0.4f);
                    finding = finding with
                    {
                        Fix = new RoadEdit { Kind = kind, Width = 4, Points = [[from.On.X, from.On.Y], [inside.X, inside.Y]] },
                        FixText = L.T("Zufahrt anlegen"),
                    };
                }
                _found.Add(finding);
            }
            foreach (var field in _plan.Fields)
                if (!Reached(field.Outline, 18))
                    _found.Add(new(WayProblem.NoAccess, L.F($"Feld {field.Number} hat keinen Weg"), L.T("Am Rand des Felds liegt kein Weg."), field.Label));
            foreach (var wood in _plan.Woods)
                if (wood.Area > 20_000 && wood.Outline.Length > 2 && !Reached(wood.Outline, 30))
                    _found.Add(new(WayProblem.NoAccess, L.T("Wald ohne Waldweg"), L.F($"{wood.Area / 10000:0.0} ha Wald, an die kein Weg heranführt."), wood.Centre));
            foreach (var village in _plan.Villages)
                if (!Near(village.Centre, 40).Any(n => _roads[n.Road].Kind != RoadKind.Track))
                    _found.Add(new(WayProblem.NoAccess, L.F($"{village.Name} hat keine Straße"), L.T("In der Ortsmitte liegt keine Straße."), village.Centre));
        }

        private bool Reached(Vector2[] outline, float reach) =>
            outline.Select((p, i) => (A: p, B: outline[(i + 1) % outline.Length])).Any(e =>
            {
                int steps = (int)(Vector2.Distance(e.A, e.B) / 12) + 1;
                return Enumerable.Range(0, steps).Any(k => Near(Vector2.Lerp(e.A, e.B, k / (float)steps), reach).Any());
            });
    }
}
