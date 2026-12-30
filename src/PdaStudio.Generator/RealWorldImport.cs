using PdaStudio.Text;
using System.Globalization;
using System.Numerics;
using PdaStudio.Geo;

namespace PdaStudio.Generator;

/// <summary>Which of the loaded layers go into the map.</summary>
public sealed record ImportChoice(bool Roads = true, bool Tracks = true, bool Footways = false, bool Buildings = true,
    bool Water = true, bool Fields = true, bool Meadows = false, bool Forests = true);

public sealed record ImportResult(WorldPlan Plan, IReadOnlyList<string> Notes);

/// <summary>
/// Turns the data of a real place into the same plan the Map Creator makes, so that editor, pictures and exports
/// work on it. Nothing is added that the data do not hold, apart from the single trees inside the woods.
/// </summary>
public static class RealWorldImport
{
    public const int MostFieldsAndWoods = 250;
    private const int MostTrees = 15000;      // the models add a young tree beside every third one

    public static ImportResult Build(GeoData data, ElevationModel heights, ImportChoice choice, Action<string>? progress = null)
    {
        var area = data.Area;
        if (heights.Area.Centre != area.Centre || heights.Area.TerrainSize != area.TerrainSize)
            throw new ArgumentException(L.T("Kartendaten und Höhen gehören nicht zum selben Ausschnitt."));
        int size = area.TerrainSize;
        float half = size / 2f;
        var notes = new List<string>();

        progress?.Invoke(L.T("Gelände"));
        float lowest = heights.Lowest, range = heights.Highest - lowest;
        // the game counts up to 255 m; higher country is pressed together
        float squeeze = range > 244 ? 244 / range : 1;
        if (squeeze < 1) notes.Add(L.F($"Der Höhenunterschied von {range:0} m passt nicht in das Spiel: Die Höhen sind auf {squeeze * 100:0} % gestaucht."));
        var ground = new Grid(size + 1, size);
        Parallel.For(0, size + 1, z =>
        {
            for (int x = 0; x <= size; x++) ground[x, z] = 5 + (heights.At(x - half, z - half) - lowest) * squeeze;
        });

        IEnumerable<LocalFeature> Of(params GeoLayer[] layers) => data.Features.Where(f => layers.Contains(f.Layer));
        static bool Tagged(LocalFeature f, string key) => f.Source.Tags.TryGetValue(key, out var v) && v != "no";
        static Vector2[] Vectors((double X, double Z)[] line) => [.. line.Select(p => new Vector2((float)p.X, (float)p.Z))];

        // water first: the roads go over it
        progress?.Invoke(L.T("Gewässer"));
        var rivers = new List<River>();
        var lakes = new List<Lake>();
        int cells = size / 2 + 1;
        var lakeOf = new int[cells * cells];
        if (choice.Water)
        {
            foreach (var way in Of(GeoLayer.River, GeoLayer.Stream).Where(f => !Tagged(f, "tunnel")))
                foreach (var part in way.Parts)
                    foreach (var piece in ClipLine(Vectors(part), half - 1))
                    {
                        var points = Dense(piece, 10);
                        float width = Number(way, "width") is { } w and > 0.3f and < 200 ? w : way.Layer == GeoLayer.River ? 8 : 2;
                        rivers.Add(new River(points, [.. points.Select(p => ground.At(p) + 0.15f)], [.. points.Select(_ => width)], way.Layer == GeoLayer.River)
                        {
                            End = RiverEnd.Edge,
                        });
                    }
            foreach (var water in Of(GeoLayer.WaterArea))
                foreach (var ring in water.Parts)
                    AddLake(Clip(Open(Vectors(ring)), half - 1), ground, lakes, lakeOf, cells);
        }

        progress?.Invoke(L.T("Straßen und Wege"));
        var roads = new List<Road>();
        var bridges = new List<Bridge>();
        var wanted = new List<GeoLayer>();
        if (choice.Roads) wanted.AddRange([GeoLayer.MainRoad, GeoLayer.SideRoad, GeoLayer.VillageRoad, GeoLayer.Driveway]);
        if (choice.Tracks) wanted.AddRange([GeoLayer.Track, GeoLayer.ForestTrack]);
        if (choice.Footways) wanted.Add(GeoLayer.Footway);
        int tunnels = 0;
        // pavements that are drawn as ways of their own belong to the road beside them
        var beside = Of(GeoLayer.Footway).Where(w => Is(w, "footway", "sidewalk")).SelectMany(w => w.Parts).Select(p => Dense(Vectors(p), 3)).ToList();
        var pieces = new List<(LocalFeature Way, RoadKind Kind, float? Width, Vector2[] Points)>();
        foreach (var way in Of([.. wanted]))
        {
            if (way.Layer == GeoLayer.Footway && (Is(way, "footway", "sidewalk") || Is(way, "footway", "crossing"))) continue;
            if (Tagged(way, "tunnel")) { tunnels++; continue; }
            var (kind, width) = way.Layer switch
            {
                GeoLayer.MainRoad => (RoadKind.Main, (float?)null),
                GeoLayer.SideRoad => (RoadKind.Street, 7f),
                GeoLayer.VillageRoad => (RoadKind.Street, null),
                GeoLayer.Driveway => (RoadKind.Street, 3.5f),
                GeoLayer.Footway => (RoadKind.Track, 2f),
                _ => (RoadKind.Track, null),
            };
            if (Number(way, "width") is { } given and >= 1.5f and <= 30) width = given;
            foreach (var part in way.Parts)
                foreach (var piece in ClipLine(Vectors(part), half - 1))
                    pieces.Add((way, kind, width, Dense(piece, 4)));
        }
        // a surveyed height model of about a metre shows where the roads really run
        var placed = pieces.Select(x => x.Points).ToList();
        if (heights.Resolution <= 2.5 && pieces.Count > 0)
        {
            progress?.Invoke(L.T("Straßen auf das Gelände ausrichten"));
            var lines = pieces.Select(x => new RoadSnap.Line(x.Points, x.Width ?? new Road(x.Kind, []).Width,
                Tagged(x.Way, "bridge") ? 9 : (int)x.Kind == (int)RoadKind.Main ? 0 : x.Kind == RoadKind.Street ? 1 : 2, Tagged(x.Way, "bridge") || x.Kind == RoadKind.Track)).ToList();   // a track shows too little: it would slip into ditches
            placed = RoadSnap.Apply(lines, ground.At, [.. Of(GeoLayer.Building).SelectMany(f => f.Parts).Select(Vectors)]);
            placed = [.. placed.Select(line => line.Select(p => Vector2.Clamp(p, new Vector2(1 - half), new Vector2(half - 1))).ToArray())];
            notes.Add(L.T("Straßen sind auf die im vermessenen Gelände sichtbare Fahrbahn gerückt."));
        }
        for (int n = 0; n < pieces.Count; n++)
        {
            var (way, kind, width, traced) = pieces[n];
            var points = placed[n];
            float[] level;
            if (Tagged(way, "bridge"))
            {
                // the height model has no bridges: the deck runs straight from end to end
                float from = ground.At(points[0]), to = ground.At(points[^1]), total = Length(points), done = 0;
                level = [.. points.Select((p, i) =>
                {
                    if (i > 0) done += Vector2.Distance(points[i - 1], p);
                    return from + (to - from) * (total > 0 ? done / total : 0);
                })];
                for (int i = 0; i + 1 < points.Length; i++)
                    bridges.Add(new Bridge(points[i], points[i + 1], level[i], level[i + 1], width ?? new Road(kind, []).Width));
            }
            else level = [.. points.Select(ground.At)];
            var road = new Road(kind, points) { CustomWidth = width, Heights = level };
            roads.Add(kind != RoadKind.Track ? road with { Sidewalk = Walks(way) | Alongside(road with { Points = traced }, beside) }
                : road with { Gravel = way.Layer == GeoLayer.ForestTrack || Is(way, "surface", "gravel") || Is(way, "surface", "fine_gravel")
                    || Is(way, "surface", "compacted") || Is(way, "surface", "pebblestone") });
        }
        if (choice.Roads && roads.Any(r => r.Kind != RoadKind.Track))
        {
            int with = roads.Count(r => r.Sidewalk != Sidewalk.None);
            notes.Add(with > 0 ? L.F($"Gehwege an {with} Straßenabschnitten, so wie sie in den Kartendaten eingetragen sind.")
                : L.T("In den Kartendaten sind hier keine Gehwege eingetragen."));
        }
        if (tunnels > 0) notes.Add(L.F($"{tunnels} Tunnelstrecken sind ausgelassen."));

        progress?.Invoke(L.T("Gebäude"));
        var houses = new List<House>();
        if (choice.Buildings)
        {
            foreach (var building in Of(GeoLayer.Building))
                foreach (var ring in building.Parts)
                {
                    var outline = Open(Vectors(ring));
                    if (outline.Length < 3 || Math.Abs(SignedArea(outline)) < 20) continue;
                    var (centre, along, length, depth) = Box(outline);
                    if (Math.Abs(centre.X) > half - 2 || Math.Abs(centre.Y) > half - 2) continue;
                    float height = Number(building, "height") ?? (Number(building, "building:levels") is { } floors ? floors * 3 + 2.5f : 7);
                    houses.Add(new House(centre, along, length, depth, Math.Clamp(height, 3, 60)));
                }
            if (houses.Count > 0) notes.Add(L.T("Gebäude sind Rechtecke mit Satteldach in Größe und Richtung der echten Grundrisse."));
        }

        progress?.Invoke(L.T("Felder und Wälder"));
        var woods = new List<(Vector2[] Outline, float Area)>();
        var forestRings = new List<Vector2[]>();
        if (choice.Forests)
            foreach (var forest in Of(GeoLayer.Forest))
                foreach (var ring in forest.Parts)
                {
                    var outline = Clip(Open(Vectors(ring)), half - 1);
                    forestRings.Add(outline);
                    float a = outline.Length < 3 ? 0 : Math.Abs(SignedArea(outline));
                    if (a >= 500) woods.Add((outline, a));
                }

        var candidates = new List<(Vector2[] Outline, float Area)>();
        var fieldLayers = new List<GeoLayer>();
        if (choice.Fields) fieldLayers.Add(GeoLayer.Farmland);
        if (choice.Meadows) fieldLayers.Add(GeoLayer.Meadow);
        int small = 0;
        foreach (var field in Of([.. fieldLayers]))
        {
            var rings = field.Parts.Select(r => Open(Vectors(r))).Where(r => r.Length >= 3).ToList();
            foreach (var ring in rings)
            {
                // an inner ring is a hole, not a field
                if (rings.Any(o => o != ring && Inside(o, ring[0]) && Math.Abs(SignedArea(o)) > Math.Abs(SignedArea(ring)))) continue;
                var outline = Clip(ring, half - 1);
                float a = outline.Length < 3 ? 0 : Math.Abs(SignedArea(outline));
                if (a >= 3000) candidates.Add((outline, a)); else if (a > 0) small++;
            }
        }
        if (small > 0) notes.Add(L.F($"{small} Flächen unter 0,3 ha sind keine Felder geworden."));

        // the game has room for a limited number: the smallest ones are left out first
        woods = [.. woods.OrderByDescending(w => w.Area).Take(MostFieldsAndWoods / 2)];
        int room = MostFieldsAndWoods - woods.Count;
        if (candidates.Count > room) notes.Add(L.F($"Von {candidates.Count} Feldern sind nur die {room} größten übernommen (Grenze {MostFieldsAndWoods} Felder und Wälder)."));
        var fields = candidates.OrderByDescending(c => c.Area).Take(room)
            // numbered row by row from the north-west, as one reads a map
            .Select(c => (c.Outline, c.Area, Label: LabelSpot(c.Outline)))
            .OrderBy(c => (int)((c.Label.Y + half) / 250)).ThenBy(c => c.Label.X)
            .Select((c, i) => new Parcel(i + 1, c.Outline, c.Label, c.Area)).ToList();

        var trees = Trees(forestRings, roads, houses, size, out bool thinned);
        if (thinned) notes.Add(L.T("Die Wälder sind sehr groß: Die Bäume stehen weiter auseinander."));

        var villages = new List<Village>();
        var name = area.Name?.Split(',')[0].Trim() ?? "";
        if (houses.Count >= 10 && name.Length > 0 && name != L.T("Eigene Auswahl"))
        {
            var middle = houses.Aggregate(Vector2.Zero, (sum, h) => sum + h.Centre) / houses.Count;
            villages.Add(new Village(name, middle, 120, houses.Count > 500 ? PlaceType.Kleinstadt : PlaceType.Dorf));
        }

        string title = name.Length > 0 && name != L.T("Eigene Auswahl") ? name
            : L.I($"Ort {area.Centre.Lat:0.000} {area.Centre.Lon:0.000}");
        var settings = new GeneratorSettings
        {
            Seed = (ulong)Math.Abs(Math.Round(area.Centre.Lat * 1e5) * 1000003 + Math.Round(area.Centre.Lon * 1e5)),
            Size = size,
            Landscape = range * squeeze < 20 ? Landscape.Flachland : range * squeeze < 40 ? Landscape.Norddeutschland
                : range * squeeze < 90 ? Landscape.Huegel : Landscape.Bergland,
            Waters = Waters.Keine,
            RealPlace = title,
            Credit = L.I($"Kartendaten: © OpenStreetMap-Mitwirkende, Lizenz ODbL (https://www.openstreetmap.org/copyright).\n{heights.Credit}\nEchte Höhe = Höhe im Spiel{(squeeze < 1 ? $" / {squeeze:0.000}" : "")} + {lowest - 5 / squeeze:0.0} m."),
        };
        var plan = new WorldPlan
        {
            Settings = settings, Heights = ground, Rivers = rivers, Lakes = lakes, LakeOf = lakeOf, LakeGrid = cells,
            Villages = villages, Roads = roads, Bridges = bridges, Houses = houses, Fields = fields, Trees = trees,
            Woods = [.. woods.Select(w => new Wood(LabelSpot(w.Outline), w.Area) { Outline = w.Outline })],
        };
        return new ImportResult(plan, notes);
    }

    private static float? Number(LocalFeature f, string key) =>
        f.Source.Tags.TryGetValue(key, out var v)
        && float.TryParse(v.Replace("m", "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) ? n : null;

    private static float Length(Vector2[] line)
    {
        float sum = 0;
        for (int i = 1; i < line.Length; i++) sum += Vector2.Distance(line[i - 1], line[i]);
        return sum;
    }

    /// <summary>The same line with no two points further apart than asked; the given points stay.</summary>
    private static Vector2[] Dense(Vector2[] line, float every)
    {
        var points = new List<Vector2> { line[0] };
        for (int i = 1; i < line.Length; i++)
        {
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(line[i - 1], line[i]) / every));
            for (int k = 1; k <= steps; k++) points.Add(Vector2.Lerp(line[i - 1], line[i], k / (float)steps));
        }
        return [.. points];
    }

    /// <summary>The pieces of a line inside the square from -half to half.</summary>
    public static List<Vector2[]> ClipLine(Vector2[] line, float half)
    {
        var pieces = new List<Vector2[]>();
        var current = new List<Vector2>();
        void Finish()
        {
            if (current.Count > 1 && Length([.. current]) > 1) pieces.Add([.. current]);
            current.Clear();
        }
        for (int i = 1; i < line.Length; i++)
        {
            Vector2 a = line[i - 1], d = line[i] - a;
            float from = 0, to = 1;
            bool Cut(float p, float q)
            {
                if (p == 0) return q >= 0;
                float t = q / p;
                if (p < 0) from = Math.Max(from, t); else to = Math.Min(to, t);
                return from <= to;
            }
            if (!(Cut(-d.X, a.X + half) && Cut(d.X, half - a.X) && Cut(-d.Y, a.Y + half) && Cut(d.Y, half - a.Y))) { Finish(); continue; }
            var start = a + d * from;
            if (current.Count == 0 || Vector2.Distance(current[^1], start) > 0.01f) { Finish(); current.Add(start); }
            current.Add(a + d * to);
            if (to < 1) Finish();
        }
        Finish();
        return pieces;
    }

    private static Vector2[] Open(Vector2[] ring) => ring.Length > 1 && ring[0] == ring[^1] ? ring[..^1] : ring;

    /// <summary>A polygon cut to the square from -half to half.</summary>
    public static Vector2[] Clip(Vector2[] polygon, float half)
    {
        var points = polygon.ToList();
        foreach (var (axis, sign) in new[] { (0, 1f), (0, -1f), (1, 1f), (1, -1f) })
        {
            float Over(Vector2 p) => (axis == 0 ? p.X : p.Y) * sign - half;
            var next = new List<Vector2>();
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % points.Count];
                float oa = Over(a), ob = Over(b);
                if (oa <= 0) next.Add(a);
                if (oa <= 0 != ob <= 0) next.Add(Vector2.Lerp(a, b, oa / (oa - ob)));
            }
            points = next;
        }
        return [.. points];
    }

    private static float SignedArea(Vector2[] p)
    {
        double sum = 0;
        for (int i = 0; i < p.Length; i++)
        {
            Vector2 a = p[i] - p[0], b = p[(i + 1) % p.Length] - p[0];
            sum += (double)a.X * b.Y - (double)b.X * a.Y;
        }
        return (float)(sum / 2);
    }

    private static bool Inside(Vector2[] ring, Vector2 at)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if (ring[i].Y > at.Y != ring[j].Y > at.Y && at.X < (ring[j].X - ring[i].X) * (at.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }

    /// <summary>A spot inside the outline: the middle of the widest stretch of a line across it.</summary>
    private static Vector2 LabelSpot(Vector2[] ring)
    {
        var centre = ring.Aggregate(Vector2.Zero, (a, p) => a + p) / ring.Length;
        if (Inside(ring, centre)) return centre;
        var cuts = new List<float>();
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if (ring[i].Y > centre.Y != ring[j].Y > centre.Y)
                cuts.Add((ring[j].X - ring[i].X) * (centre.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X);
        cuts.Sort();
        float best = 0, x = ring[0].X;
        for (int i = 0; i + 1 < cuts.Count; i += 2)
            if (cuts[i + 1] - cuts[i] > best) (best, x) = (cuts[i + 1] - cuts[i], (cuts[i] + cuts[i + 1]) / 2);
        return new Vector2(x, centre.Y);
    }

    /// <summary>The smallest rectangle around an outline: centre, direction of the long side, length and depth.</summary>
    public static (Vector2 Centre, Vector2 Along, float Length, float Depth) Box(Vector2[] outline)
    {
        var best = (Centre: outline[0], Along: Vector2.UnitX, Length: 0f, Depth: 0f);
        float least = float.MaxValue;
        for (int i = 0; i < outline.Length; i++)
        {
            var edge = outline[(i + 1) % outline.Length] - outline[i];
            if (edge.LengthSquared() < 0.04f) continue;
            var u = Vector2.Normalize(edge);
            var v = new Vector2(-u.Y, u.X);
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (var p in outline)
            {
                float a = Vector2.Dot(p, u), b = Vector2.Dot(p, v);
                (u0, u1, v0, v1) = (Math.Min(u0, a), Math.Max(u1, a), Math.Min(v0, b), Math.Max(v1, b));
            }
            float area = (u1 - u0) * (v1 - v0);
            if (area >= least) continue;
            least = area;
            var centre = u * (u0 + u1) / 2 + v * (v0 + v1) / 2;
            best = u1 - u0 >= v1 - v0 ? (centre, u, u1 - u0, v1 - v0) : (centre, v, v1 - v0, u1 - u0);
        }
        return best;
    }

    /// <summary>A lake lies flat at the low side of its shore; the ground under it is lowered so that it holds water.</summary>
    private static void AddLake(Vector2[] ring, Grid ground, List<Lake> lakes, int[] lakeOf, int cells)
    {
        if (ring.Length < 3) return;
        float size = ground.Size, half = size / 2, a = Math.Abs(SignedArea(ring));
        if (a < 30) return;
        var shore = ring.Select(ground.At).Order().ToList();
        float level = shore[shore.Count / 5];
        float cell = size / (cells - 1);
        int number = lakes.Count + 1, marked = 0;
        float minX = ring.Min(p => p.X), maxX = ring.Max(p => p.X), minZ = ring.Min(p => p.Y), maxZ = ring.Max(p => p.Y);
        int Index(float m, float c, int n) => Math.Clamp((int)MathF.Round((m + half) / c), 0, n - 1);
        for (int z = Index(minZ, cell, cells); z <= Index(maxZ, cell, cells); z++)
        for (int x = Index(minX, cell, cells); x <= Index(maxX, cell, cells); x++)
            if (Inside(ring, new Vector2(x * cell - half, z * cell - half))) { lakeOf[z * cells + x] = number; marked++; }
        if (marked == 0) return;
        for (int z = Index(minZ, ground.Cell, ground.N); z <= Index(maxZ, ground.Cell, ground.N); z++)
        for (int x = Index(minX, ground.Cell, ground.N); x <= Index(maxX, ground.Cell, ground.N); x++)
            if (Inside(ring, ground.WorldOf(x, z))) ground[x, z] = Math.Max(1, Math.Min(ground[x, z], level - 0.8f));
        lakes.Add(new Lake(level, a, LabelSpot(ring)));
    }

    /// <summary>Trees in loose rows inside the woods, clear of roads and houses; always the same for the same data.</summary>
    internal static List<Vector2> Trees(List<Vector2[]> rings, List<Road> roads, List<House> houses, int size, out bool thinned)
    {
        float total = rings.Where(r => r.Length >= 3).Sum(r => Math.Abs(SignedArea(r)));
        float spacing = Math.Max(9, MathF.Sqrt(total / MostTrees));
        thinned = spacing > 14;
        var trees = new List<Vector2>();
        if (total <= 0) return trees;

        int n = size / 2 + 1;
        float cell = size / (n - 1f), half = size / 2f;
        var taken = new bool[n * n];
        void Block(Vector2 at, float radius)
        {
            for (int z = (int)((at.Y - radius + half) / cell); z <= (int)((at.Y + radius + half) / cell) + 1; z++)
            for (int x = (int)((at.X - radius + half) / cell); x <= (int)((at.X + radius + half) / cell) + 1; x++)
                if (x >= 0 && z >= 0 && x < n && z < n) taken[z * n + x] = true;
        }
        foreach (var road in roads)
            foreach (var p in road.Points) Block(p, road.Width / 2 + 2);
        foreach (var house in houses) Block(house.Centre, house.Length / 2 + 2);

        var random = new Random(1);
        for (float z = -half + spacing / 2; z < half; z += spacing)
        {
            // where this row of trees crosses the woods; an inner ring leaves a clearing
            var cuts = new List<float>();
            foreach (var ring in rings)
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                    if (ring[i].Y > z != ring[j].Y > z)
                        cuts.Add((ring[j].X - ring[i].X) * (z - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X);
            cuts.Sort();
            for (int c = 0; c + 1 < cuts.Count; c += 2)
                for (float x = cuts[c] + spacing / 3; x < cuts[c + 1] && trees.Count < MostTrees; x += spacing)
                {
                    var at = new Vector2(x + (random.NextSingle() - 0.5f) * spacing * 0.6f, z + (random.NextSingle() - 0.5f) * spacing * 0.6f);
                    int gx = Math.Clamp((int)MathF.Round((at.X + half) / cell), 0, n - 1), gz = Math.Clamp((int)MathF.Round((at.Y + half) / cell), 0, n - 1);
                    if (!taken[gz * n + gx] && Math.Abs(at.X) < half - 1 && Math.Abs(at.Y) < half - 1) trees.Add(at);
                }
        }
        return trees;
    }

    private static bool Is(LocalFeature way, string key, string value) => way.Source.Tags.TryGetValue(key, out var v) && v == value;

    /// <summary>The sides the map data names a pavement for, seen in the direction of the way.</summary>
    private static Sidewalk Walks(LocalFeature way)
    {
        string Tag(string key) => way.Source.Tags.TryGetValue(key, out var v) ? v : "";
        var sides = Tag("sidewalk") switch { "both" or "yes" => Sidewalk.Both, "left" => Sidewalk.Left, "right" => Sidewalk.Right, _ => Sidewalk.None };
        if (Tag("sidewalk:both") == "yes") sides = Sidewalk.Both;
        if (Tag("sidewalk:left") == "yes") sides |= Sidewalk.Left;
        if (Tag("sidewalk:right") == "yes") sides |= Sidewalk.Right;
        return sides;
    }

    /// <summary>The sides along which a way drawn as a pavement runs for at least half of the road.</summary>
    private static Sidewalk Alongside(Road road, List<Vector2[]> pavements)
    {
        if (pavements.Count == 0) return Sidewalk.None;
        int left = 0, right = 0, all = 0;
        var points = road.Points;
        for (int i = 0; i + 1 < points.Length; i++)
        {
            var middle = (points[i] + points[i + 1]) / 2;
            var way = points[i + 1] - points[i];
            if (way.LengthSquared() < 1e-4f) continue;
            way = Vector2.Normalize(way);
            var toLeft = new Vector2(way.Y, -way.X);
            bool l = false, r = false;
            foreach (var line in pavements)
                for (int k = 0; k < line.Length; k++)
                {
                    var off = line[k] - middle;
                    float across = Vector2.Dot(off, toLeft);
                    if (MathF.Abs(Vector2.Dot(off, way)) > 3 || MathF.Abs(across) > road.Width / 2 + 6 || MathF.Abs(across) < 1) continue;
                    if (across > 0) l = true; else r = true;
                }
            all++;
            if (l) left++;
            if (r) right++;
        }
        return (left * 2 >= all && left > 0 ? Sidewalk.Left : 0) | (right * 2 >= all && right > 0 ? Sidewalk.Right : 0);
    }
}
