using PdaStudio.Text;
using System.Numerics;
using PdaStudio.Core;

namespace PdaStudio.Generator;

/// <summary>A generated map: the settings it came from and everything in it, in real metres.</summary>
public sealed class WorldPlan
{
    public required GeneratorSettings Settings { get; init; }
    /// <summary>Heights with one value per metre, edge included (size + 1), as the height model of a map has them.</summary>
    public required Grid Heights { get; init; }
    public required List<River> Rivers { get; init; }
    public required List<Lake> Lakes { get; init; }
    /// <summary>Lake number + 1 per cell of a coarser grid of <see cref="LakeGrid"/> cells per side.</summary>
    public required int[] LakeOf { get; init; }
    public required int LakeGrid { get; init; }
    public List<Village> Villages { get; init; } = [];
    public List<Road> Roads { get; init; } = [];
    public List<Bridge> Bridges { get; init; } = [];
    public List<House> Houses { get; init; } = [];
    public List<Site> Sites { get; init; } = [];
    public List<Parcel> Fields { get; init; } = [];
    public List<Vector2> Trees { get; init; } = [];
    public List<Wood> Woods { get; init; } = [];
}

public static class MapGenerator
{
    /// <summary>Terrain first, then water; each stage builds on the one before.</summary>
    public static WorldPlan Generate(GeneratorSettings settings, Action<string>? progress = null)
    {
        settings.Check();
        var profile = Profile.Of(settings.Landscape);
        progress?.Invoke(L.T("Gelände"));
        var work = TerrainStage.Build(settings, profile);
        progress?.Invoke(L.T("Gewässer"));
        var water = WaterStage.Build(settings.Blank ? settings with { Waters = Waters.Keine } : settings, profile, work);
        progress?.Invoke(L.T("Höhenmodell"));
        float cliff = Math.Clamp(profile.MaxSlope, 0.18f, 0.5f);
        RaiseShores(work, water);
        // brooks get a valley on the coarse grid, the exact beds and banks follow on the fine one
        work.SlopeDownTo(water.Rivers.Where(r => !r.Main).SelectMany(r => Cells(work, r)), cliff * 0.6f);
        work.Blur(2);       // softens the creases where slopes from different sides meet
        // where two valleys meet at different heights a step can remain
        work.LimitSlope(cliff * 1.2f);
        var fine = work.Refine(settings.Size + 1);
        var lakes = FineLakes(fine, work, water);
        WaterStage.CarveChannels(fine, water.Rivers, 45, cliff);
        fine.LimitSlope(0.68f);     // no walls, whatever happened before
        if (settings.Blank)
        {
            for (int i = 0; i < fine.H.Length; i++) fine.H[i] = Math.Clamp(fine.H[i], 1, 254);
            return new WorldPlan
            {
                Settings = settings, Heights = fine, Rivers = water.Rivers, Lakes = water.Lakes, LakeOf = lakes.Of, LakeGrid = lakes.N,
            };
        }
        progress?.Invoke(L.T("Dörfer und Straßen"));
        var planner = new Planner(fine, water.Rivers, water.Lakes, lakes.Of, lakes.N);
        var network = new NetworkStage(settings, planner, water.Rivers);
        network.PlaceVillages();
        Grading.Villages(fine, planner, network.Villages);
        // the edges of the village areas and the road embankments stay as gentle as the landscape
        float gentle = Math.Clamp(profile.MaxSlope + 0.06f, 0.18f, 0.4f);
        fine.LimitSlope(Math.Max(gentle, profile.MaxSlope));
        planner = new Planner(fine, water.Rivers, water.Lakes, lakes.Of, lakes.N);
        network = network.Over(planner);
        network.MainRoads();
        network.Streets();
        network.Tracks();
        // round before anything is built along the ways; yards and houses follow the rounded lines
        Rounding.Run(network.Roads, planner, _ => true);
        network.Civic();
        network.PlaceSites();
        network.Driveways();
        network.Build();
        progress?.Invoke(L.T("Felder und Wälder"));
        var land = new LandStage(settings, planner, fine);
        land.Directions(network.Roads);
        land.Run(network);
        network.Roads.AddRange(land.Access);
        bool Clear(Vector2 p) => !network.Houses.Any(h => Vector2.Distance(h.Centre, p) < h.Length / 2 + 5)
                                 && !network.Sites.Any(s => s.Distance(p) < 4);
        WayTidy.Run(new WorldPlan
        {
            Settings = settings, Heights = fine, Rivers = water.Rivers, Lakes = water.Lakes, LakeOf = lakes.Of, LakeGrid = lakes.N,
            Villages = network.Villages, Roads = network.Roads, Houses = network.Houses, Sites = network.Sites,
            Fields = land.Fields, Woods = land.Woods,
        });
        // what was mended has corners again; then the tracks turn in with a curve
        Rounding.Run(network.Roads, planner, Clear);
        Rounding.TurnIns(network.Roads, planner, Clear);
        var fields = FieldShapes.Tidy(land.Fields, network.Roads, network.Houses, network.Sites, land.Trees, planner, fine,
            settings.Agriculture, LandStage.MaxFarmlands - land.Woods.Count);
        land.Fields.Clear();
        land.Fields.AddRange(fields);
        // where a field gave way, the track to it may now lead nowhere
        WayTidy.Run(new WorldPlan
        {
            Settings = settings, Heights = fine, Rivers = water.Rivers, Lakes = water.Lakes, LakeOf = lakes.Of, LakeGrid = lakes.N,
            Villages = network.Villages, Roads = network.Roads, Houses = network.Houses, Sites = network.Sites,
            Fields = land.Fields, Woods = land.Woods,
        }, WayProblem.DeadEnd);
        var bridges = Grading.Roads(fine, planner, network.Roads, water.Rivers, gentle);
        Grading.Sites(fine, planner, network.Sites, network.Roads, gentle);
        fine.LimitSlope(0.68f);     // no walls, whatever happened before
        Grading.Soften(fine, planner, network.Roads, bridges);
        Grading.Even(fine, planner, network.Roads, network.Sites, bridges);
        fine.LimitSlope(0.68f);
        land.DropSteep();
        for (int i = 0; i < fine.H.Length; i++) fine.H[i] = Math.Clamp(fine.H[i], 1, 254);
        return new WorldPlan
        {
            Settings = settings, Heights = fine, Rivers = water.Rivers, Lakes = water.Lakes, LakeOf = lakes.Of, LakeGrid = lakes.N,
            Villages = network.Villages, Roads = network.Roads, Bridges = bridges, Houses = network.Houses,
            Sites = network.Sites, Fields = land.Fields, Trees = land.Trees, Woods = land.Woods,
        };
    }

    /// <summary>
    /// The land beside a lake lies a little above its water, so that the shore is clear and holds it. Further out the
    /// raised ground runs out gently: no wall around the lake.
    /// </summary>
    private static void RaiseShores(Grid g, WaterStage.Result water)
    {
        int n = g.N;
        EvenBeds(g, water);
        var queue = new PriorityQueue<(int Cell, int Steps), float>();
        var done = new bool[n * n];
        for (int i = 0; i < n * n; i++)
            if (water.LakeOf[i] > 0) { done[i] = true; queue.Enqueue((i, 0), -(water.Lakes[water.LakeOf[i] - 1].Level + 0.25f)); }
        while (queue.TryDequeue(out var item, out float negative))
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int x = item.Cell % n + dx, z = item.Cell / n + dz, i = z * n + x;
                if (x < 0 || z < 0 || x >= n || z >= n || done[i]) continue;
                done[i] = true;
                // flat over the first cells, then falling by 5 %
                float height = -negative - (item.Steps >= 2 ? 0.05f * g.Cell : 0);
                if (g.H[i] >= height) continue;
                g.H[i] = height;
                queue.Enqueue((i, item.Steps + 1), -height);
            }
    }

    /// <summary>The cells a water course runs through, with the height the ground has there.</summary>
    internal static IEnumerable<(int, float)> Cells(Grid g, River river)
    {
        for (int i = 0; i + 1 < river.Points.Length; i++)
        {
            int steps = (int)(Vector2.Distance(river.Points[i], river.Points[i + 1]) / g.Cell) + 1;
            for (int k = 0; k <= steps; k++)
            {
                var at = Vector2.Lerp(river.Points[i], river.Points[i + 1], k / (float)steps);
                int x = Math.Clamp((int)MathF.Round((at.X + g.Size / 2) / g.Cell), 0, g.N - 1);
                int z = Math.Clamp((int)MathF.Round((at.Y + g.Size / 2) / g.Cell), 0, g.N - 1);
                yield return (z * g.N + x, river.Levels[i] + (river.Levels[i + 1] - river.Levels[i]) * k / steps + 0.5f);
            }
        }
    }

    /// <summary>A lake gets deeper step by step from its shore, without drops under water.</summary>
    private static void EvenBeds(Grid g, WaterStage.Result water)
    {
        int n = g.N;
        var queue = new Queue<(int Cell, int Steps)>();
        var done = new bool[n * n];
        for (int i = 0; i < n * n; i++)
            if (water.LakeOf[i] == 0) { done[i] = true; queue.Enqueue((i, 0)); }
        while (queue.TryDequeue(out var item))
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int x = item.Cell % n + dx, z = item.Cell / n + dz, i = z * n + x;
                if (x < 0 || z < 0 || x >= n || z >= n || done[i]) continue;
                done[i] = true;
                float level = water.Lakes[water.LakeOf[i] - 1].Level;
                g.H[i] = Math.Clamp(g.H[i], level - Math.Min(4, 0.4f + 0.08f * g.Cell * item.Steps), level - 0.4f);
                queue.Enqueue((i, item.Steps + 1));
            }
    }

    /// <summary>The lake areas again on a 2 m grid from the finished heights, so that the shores are not blocky.</summary>
    private static (int[] Of, int N) FineLakes(Grid fine, Grid work, WaterStage.Result water)
    {
        int n = (int)(fine.Size / 2) + 1, w = work.N;
        var of = new int[n * n];
        float cell = fine.Size / (n - 1);
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            var at = new Vector2(x * cell - fine.Size / 2, z * cell - fine.Size / 2);
            int cx = (int)MathF.Round((at.X + fine.Size / 2) / work.Cell), cz = (int)MathF.Round((at.Y + fine.Size / 2) / work.Cell);
            float height = fine.At(at);
            for (int k = 0; k < 9 && of[z * n + x] == 0; k++)
            {
                int lake = water.LakeOf[Math.Clamp(cz + k / 3 - 1, 0, w - 1) * w + Math.Clamp(cx + k % 3 - 1, 0, w - 1)];
                if (lake > 0 && height < water.Lakes[lake - 1].Level) of[z * n + x] = lake;
            }
        }
        return (of, n);
    }

    private static Vector3[] Ribbon(Vector2[] points, float[] heights, float width)
    {
        var triangles = new List<Vector3>();
        for (int i = 0; i + 1 < points.Length; i++)
        {
            Vector2 a = points[i], b = points[i + 1];
            if (Vector2.DistanceSquared(a, b) < 0.01f) continue;
            var along = Vector2.Normalize(b - a);
            var side = new Vector2(-along.Y, along.X) * width / 2;
            var overlap = along * width * 0.25f;        // no notches in bends
            Vector3 P(Vector2 p, float y) => new(p.X, y, p.Y);
            var (al, ar) = (P(a + side - overlap, heights[i]), P(a - side - overlap, heights[i]));
            var (bl, br) = (P(b + side + overlap, heights[i + 1]), P(b - side + overlap, heights[i + 1]));
            triangles.AddRange([al, ar, bl, ar, br, bl]);
        }
        return [.. triangles];
    }

    /// <summary>The plan in the form the renderer draws, the same form an analysed map has.</summary>
    public static MapModel ToModel(WorldPlan plan)
    {
        var s = plan.Settings;
        var model = new MapModel { Name = L.F($"Karte_{s.Seed}"), Size = s.Size };
        model.Terrain = new Terrain { Width = plan.Heights.N, Height = plan.Heights.N, Heights = plan.Heights.H, Size = s.Size };

        foreach (var river in plan.Rivers)
        {
            var triangles = new List<Vector3>();
            for (int i = 0; i + 1 < river.Points.Length; i++)
            {
                Vector2 a = river.Points[i], b = river.Points[i + 1];
                if (Vector2.DistanceSquared(a, b) < 0.01f) continue;
                var along = Vector2.Normalize(b - a);
                var side = new Vector2(-along.Y, along.X);
                Vector3 P(Vector2 p, float level) => new(p.X, level, p.Y);
                var (al, ar) = (a + side * river.Widths[i] / 2, a - side * river.Widths[i] / 2);
                var (bl, br) = (b + side * river.Widths[i + 1] / 2 + along, b - side * river.Widths[i + 1] / 2 + along);
                triangles.AddRange([P(al, river.Levels[i]), P(ar, river.Levels[i]), P(bl, river.Levels[i + 1]),
                                    P(ar, river.Levels[i]), P(br, river.Levels[i + 1]), P(bl, river.Levels[i + 1])]);
            }
            model.Water.Add(new Surface(L.T("Wasser"), river.Main ? L.T("Fluss") : L.T("Bach"), [.. triangles]));
        }

        for (int number = 1; number <= plan.Lakes.Count; number++)
        {
            var triangles = new List<Vector3>();
            int n = plan.LakeGrid;
            float cell = s.Size / (n - 1f), level = plan.Lakes[number - 1].Level;
            for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                if (plan.LakeOf[z * n + x] != number) continue;
                float x0 = (x - 0.5f) * cell - s.Size / 2f, z0 = (z - 0.5f) * cell - s.Size / 2f;
                Vector3 a = new(x0, level, z0), b = new(x0 + cell, level, z0), c = new(x0, level, z0 + cell), d = new(x0 + cell, level, z0 + cell);
                triangles.AddRange([a, b, c, b, d, c]);
            }
            model.Water.Add(new Surface(L.T("Wasser"), L.T("See"), [.. triangles]));
        }
        foreach (var road in plan.Roads)
        {
            var surface = new Surface(road.Kind == RoadKind.Track ? L.T("Feldweg") : "Asphalt", road.Kind.ToString(),
                Ribbon(road.Points, road.Heights, road.Width));
            (road.Kind == RoadKind.Track ? model.Tracks : model.Roads).Add(surface);
        }

        var objects = new ObjectRaster(s.Size, Math.Min(4096, s.Size * 2));
        foreach (var bridge in plan.Bridges)
        {
            var deck = Ribbon([bridge.From, bridge.To], [bridge.FromHeight + 1.3f, bridge.ToHeight + 1.3f], bridge.Width);
            for (int i = 0; i + 2 < deck.Length; i += 3) objects.Add(deck[i], deck[i + 1], deck[i + 2], model.Terrain, bridge: true);
        }
        int[] roofs = [0x9C4A32, 0x8A3F2C, 0xA85A3C, 0x6E6A66, 0x7C4534];
        foreach (var (house, number) in plan.Houses.Select((h, i) => (h, i)))
        {
            // a gabled roof: two faces that fall away from the ridge
            Vector2 along = house.Along * house.Length / 2, across = new Vector2(-house.Along.Y, house.Along.X) * house.Depth / 2;
            float eaves = model.Terrain.At(house.Centre.X, house.Centre.Y) + house.Height * 0.65f, ridge = eaves + house.Height * 0.35f;
            Vector3 P(Vector2 p, float y) => new(p.X, y, p.Y);
            var (r0, r1) = (P(house.Centre - along, ridge), P(house.Centre + along, ridge));
            int colour = house.Roof != 0 ? house.Roof : roofs[number * 7 % roofs.Length];
            foreach (var side in new[] { across, -across })
            {
                var (e0, e1) = (P(house.Centre - along + side, eaves), P(house.Centre + along + side, eaves));
                objects.Add(r0, e0, r1, model.Terrain, color: colour);
                objects.Add(r1, e0, e1, model.Terrain, color: colour);
            }
        }
        model.Objects = objects;

        foreach (var field in plan.Fields)
            model.Fields.Add(new Field(field.Number, field.Outline, field.Label, $"feld{field.Number:00}"));
        model.Trees.AddRange(plan.Trees);
        foreach (var site in plan.Sites.Where(t => !t.Civic))
        {
            var kind = site.Kind switch
            {
                SiteKind.Farm => PlaceKind.Farm, SiteKind.GrainTrade => PlaceKind.SellPoint, SiteKind.Fuel => PlaceKind.Fuel,
                SiteKind.Dealer => PlaceKind.Dealer, _ => PlaceKind.Production,
            };
            model.Places.Add(new Place([kind], site.Name, site.Centre, ""));
        }

        // the yards, painted on the ground
        int size = Math.Min(4096, s.Size);
        var yards = new byte[size * size];
        float texel = s.Size / (float)size;
        foreach (var site in plan.Sites)
        {
            float r = (site.Length + site.Depth) / 2;
            int Index(float m) => Math.Clamp((int)((m + s.Size / 2f) / texel), 0, size - 1);
            for (int z = Index(site.Centre.Y - r); z <= Index(site.Centre.Y + r); z++)
            for (int x = Index(site.Centre.X - r); x <= Index(site.Centre.X + r); x++)
            {
                var d = new Vector2((x + 0.5f) * texel - s.Size / 2f, (z + 0.5f) * texel - s.Size / 2f) - site.Centre;
                float a = Math.Abs(Vector2.Dot(d, site.Along)) / site.Length, b = Math.Abs(Vector2.Dot(d, site.Across)) / site.Depth;
                if (a > 0.5f || b > 0.5f) continue;
                // the court in the middle is paved, the rest of the plot only trodden
                bool court = site.Civic || a < 0.3f && b < 0.24f;
                yards[z * size + x] = Math.Max(yards[z * size + x], court ? (byte)235 : (byte)95);
            }
            if (site.Civic) continue;
            // the drive from the road
            var road = plan.Roads.Where(o => o.Kind != RoadKind.Track || site.Kind == SiteKind.Farm)
                .SelectMany(o => o.Points).DefaultIfEmpty(site.Centre).MinBy(p => Vector2.DistanceSquared(p, site.Centre));
            for (float k = 0; k <= 1; k += 0.01f)
            for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
            {
                var p = Vector2.Lerp(road, site.Centre, k) + new Vector2(dx, dz) * 1.3f;
                int x = (int)((p.X + s.Size / 2f) / texel), z = (int)((p.Y + s.Size / 2f) / texel);
                if (x >= 0 && z >= 0 && x < size && z < size) yards[z * size + x] = Math.Max(yards[z * size + x], (byte)200);
            }
        }
        model.Paint = new GroundPaint { Size = size, Yards = yards, Tracks = new byte[size * size], Asphalt = new byte[size * size], Cobble = new byte[size * size] };
        return model;
    }
}
