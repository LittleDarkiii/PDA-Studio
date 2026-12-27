using PdaStudio.Text;
using System.Numerics;
using PdaStudio.Core;

namespace PdaStudio.Generator;

/// <summary>
/// What the user changed on one building, water or wood. One entry per element, holding how it differs from the
/// generated map; a value left empty is the original one.
/// </summary>
public sealed class AreaEdit
{
    public bool Removed { get; set; }
    /// <summary>Shift from where it was, in metres (X east, Z south).</summary>
    public float Dx { get; set; }
    public float Dz { get; set; }
    public float? Length { get; set; }
    public float? Depth { get; set; }
    public float? Height { get; set; }
    /// <summary>Turn of a building, in degrees.</summary>
    public float Turn { get; set; }
    /// <summary>Size of a lake or wood, 1 is the original.</summary>
    public float Scale { get; set; } = 1;
    /// <summary>Width of a water course.</summary>
    public float? Width { get; set; }
    /// <summary>Set for what the user drew: its kind. <see cref="Points"/> are x, z in metres: the spot of a building,
    /// the outline of a field, wood or lake, the course of a water course.</summary>
    public AreaItemKind? Add { get; set; }
    public List<float[]>? Points { get; set; }
    /// <summary>What a drawn yard is: a farm, a place to sell, a works.</summary>
    public SiteKind? Site { get; set; }
    /// <summary>The number of a drawn field.</summary>
    public int Number { get; set; }
    /// <summary>How many road changes there were when the user last set <see cref="Points"/>: only later ones move them.</summary>
    public int After { get; set; }

    /// <summary>A drawn field that was changed after a road had come: as it was drawn, and after how many road changes.
    /// The roads cut it in that shape; the change then goes to the part that kept its number.</summary>
    public List<float[]>? Drawn { get; set; }
    public int DrawnAfter { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Changes => Add is not null || Points is not null || Removed || Dx != 0 || Dz != 0 || Turn != 0 || Scale != 1 || Length is not null || Depth is not null || Height is not null || Width is not null;
}

public enum AreaItemKind { House, Lake, River, Wood, Field, Yard }

/// <summary>A building, water or wood as the user can pick it, with what it is like now.</summary>
/// <param name="Line">Its outline, or its course for a water course.</param>
public sealed record AreaInfo(string Key, AreaItemKind Kind, Vector2[] Line, Vector2 Centre)
{
    public House? House { get; init; }
    /// <summary>Width of a water course; area in square metres of a lake or wood.</summary>
    public float Size { get; init; }
}

/// <summary>
/// Applies the user's changes of buildings, water and woods to a generated map. Keys are the positions in the stored
/// map, which is never rewritten; the same changes always give the same map.
/// </summary>
public static class AreaDesigner
{
    /// <summary>Length (along the road) and depth of a yard the user places, and what it is called.</summary>
    public static (float Length, float Depth, string Name) YardOf(SiteKind kind) => kind switch
    {
        SiteKind.Farm => (145, 110, L.T("Hof")), SiteKind.GrainTrade => (110, 80, L.T("Getreidehandel")), SiteKind.Fuel => (56, 40, L.T("Tankstelle")),
        SiteKind.Dealer => (90, 68, L.T("Landmaschinenhändler")), SiteKind.Dairy => (90, 68, L.T("Molkerei")), SiteKind.Sawmill => (90, 68, L.T("Sägewerk")),
        SiteKind.Bakery => (46, 36, L.T("Bäckerei")), _ => (60, 50, L.T("Betrieb")),
    };

    /// <summary>A building as it can be picked.</summary>
    public static AreaInfo Info(string key, House house)
    {
        Vector2 a = house.Along * house.Length / 2, b = new Vector2(-house.Along.Y, house.Along.X) * house.Depth / 2;
        return new AreaInfo(key, AreaItemKind.House, [house.Centre - a - b, house.Centre + a - b, house.Centre + a + b, house.Centre - a + b], house.Centre)
            { House = house, Size = house.Length * house.Depth };
    }

    public static (WorldPlan Plan, List<AreaInfo> Items) Build(WorldPlan map, IReadOnlyDictionary<string, AreaEdit> edits)
    {
        float size = map.Heights.Size, half = size / 2;
        var heights = map.Heights;
        var lakeOf = map.LakeOf;
        var trees = map.Trees;
        var items = new List<AreaInfo>();
        // a lake with a new outline is the old one filled in and one drawn anew under its name
        bool Reshaped(string key) => key[0] == 's' && edits.TryGetValue(key, out var e) && e is { Points: not null, Removed: false };
        AreaEdit? Of(string key) => Reshaped(key) ? new AreaEdit { Removed = true } : edits.TryGetValue(key, out var e) && e.Changes ? e : null;
        Vector2 Inside(Vector2 p) => Vector2.Clamp(p, new(1 - half), new(half - 1));

        // lakes first: they change the ground the others stand on
        var lakes = map.Lakes;
        if (Enumerable.Range(0, map.Lakes.Count).Any(i => Of($"s{i}") is not null))
            (heights, lakeOf, lakes) = Lakes(map, Of);

        static Vector2[] Shape(AreaEdit e) => [.. e.Points!.Select(p => new Vector2(p[0], p[1]))];
        var rivers = new List<River>();
        var reshaped = new List<River>();                               // courses that need a new bed
        for (int i = 0; i < map.Rivers.Count; i++)
        {
            var river = map.Rivers[i];
            var key = $"f{i}";
            if (Of(key) is { } edit)
            {
                if (edit.Removed) continue;
                var shift = new Vector2(edit.Dx, edit.Dz);
                if (edit.Points is { Count: > 1 })
                {
                    var course = NetworkStage.Resample([.. Shape(edit).Select(p => Inside(p + shift))], 10).ToArray();
                    var widths = course.Select(_ => river.Widths.Average()).ToArray();
                    river = river with { Points = course, Levels = [.. course.Select(p => heights.At(p) - 0.3f)], Widths = widths };
                    reshaped.Add(river);
                }
                else if (shift != Vector2.Zero)
                {
                    var points = river.Points.Select(p => Inside(p + shift)).ToArray();
                    river = river with { Points = points, Levels = [.. points.Select(p => heights.At(p) + 0.15f)] };
                }
                if (edit.Width is { } width)
                {
                    var next = river with { Widths = [.. river.Widths.Select(_ => Math.Clamp(width, 0.5f, 100))] };
                    int was = reshaped.IndexOf(river);
                    if (was >= 0) reshaped[was] = next;
                    river = next;
                }
            }
            rivers.Add(river);
            items.Add(new AreaInfo(key, AreaItemKind.River, river.Points, river.Points[river.Points.Length / 2]) { Size = river.Widths.Average() });
        }

        // what the user drew, in the order it was drawn
        var drawn = edits.Where(e => (e.Value.Add is not null || Reshaped(e.Key)) && e.Value.Points is { Count: > 0 } && !e.Value.Removed).ToList();
        IEnumerable<(string Key, AreaEdit Edit)> Drawn(AreaItemKind kind) => drawn.Where(e => (e.Value.Add ?? AreaItemKind.Lake) == kind).Select(e => (e.Key, e.Value));
        Vector2[] Placed(AreaEdit e)
        {
            var shape = Shape(e);
            var middle = shape.Aggregate(Vector2.Zero, (sum, p) => sum + p) / shape.Length;
            float scale = Math.Clamp(e.Scale, 0.2f, 3);
            return [.. shape.Select(p => Inside(middle + new Vector2(e.Dx, e.Dz) + (p - middle) * scale))];
        }

        var own = new List<River>();
        foreach (var (key, edit) in Drawn(AreaItemKind.River))
        {
            var course = NetworkStage.Resample([.. Shape(edit).Select(p => Inside(p + new Vector2(edit.Dx, edit.Dz)))], 10).ToArray();
            if (course.Length < 2) continue;
            // water runs from the higher end down and never up again
            if (heights.At(course[0]) < heights.At(course[^1])) Array.Reverse(course);
            var levels = new float[course.Length];
            for (int i = 0; i < course.Length; i++) levels[i] = Math.Max(1.5f, Math.Min(i > 0 ? levels[i - 1] : float.MaxValue, heights.At(course[i]) - 0.3f));
            float width = Math.Clamp(edit.Width ?? 6, 0.5f, 100);
            var river = new River(course, levels, [.. course.Select(_ => width)], width > 8) { End = RiverEnd.Edge };
            own.Add(river);
            items.Add(new AreaInfo(key, AreaItemKind.River, course, course[course.Length / 2]) { Size = width });
        }
        rivers.AddRange(own);
        if (own.Count + reshaped.Count > 0)
        {
            var carved = new Grid(heights.N, heights.Size);
            heights.H.CopyTo(carved.H, 0);
            WaterStage.CarveChannels(carved, [.. own, .. reshaped], 45, 0.45f);
            heights = carved;
        }

        var houses = new List<House>();
        var buildings = map.Houses.Select((h, i) => (Key: $"h{i}", House: h))
            .Concat(Drawn(AreaItemKind.House).Select(d => (d.Key, House: new House(Shape(d.Edit)[0], Vector2.UnitX, 12, 9, 7))));
        foreach (var (key, original) in buildings)
        {
            var house = original;
            if (Of(key) is { } edit)
            {
                if (edit.Removed) continue;
                var (sin, cos) = MathF.SinCos(edit.Turn * MathF.PI / 180);
                var centre = house.Centre + new Vector2(edit.Dx, edit.Dz);
                house = house with
                {
                    Centre = centre,
                    Along = new Vector2(house.Along.X * cos - house.Along.Y * sin, house.Along.X * sin + house.Along.Y * cos),
                    Length = Math.Clamp(edit.Length ?? house.Length, 2, 200),
                    Depth = Math.Clamp(edit.Depth ?? house.Depth, 2, 100),
                    Height = Math.Clamp(edit.Height ?? house.Height, 2, 60),
                };
                if (edit.Dx != 0 || edit.Dz != 0 || edit.Add is not null)
                {
                    if (Math.Max(Math.Abs(centre.X), Math.Abs(centre.Y)) > half - 2) throw new InvalidOperationException(L.T("Das Gebäude läge außerhalb der Karte."));
                    if (map.Roads.Any(r => Near(r.Points, centre) < r.Width / 2)) throw new InvalidOperationException(L.T("Dort läuft eine Straße."));
                    if (LakeAt(lakeOf, map.LakeGrid, size, centre) > 0) throw new InvalidOperationException(L.T("Dort ist Wasser."));
                }
            }
            houses.Add(house);
            items.Add(Info(key, house));
        }

        // yards the user has placed: the plot with its buildings, on level ground
        var sites = map.Sites.ToList();
        var placed = new List<Site>();
        foreach (var (key, edit) in Drawn(AreaItemKind.Yard))
        {
            var kind = edit.Site ?? SiteKind.Farm;
            var (length, depth, name) = YardOf(kind);
            var (sin, cos) = MathF.SinCos(edit.Turn * MathF.PI / 180);
            var centre = Shape(edit)[0] + new Vector2(edit.Dx, edit.Dz);
            int same = sites.Count(s => s.Kind == kind);
            var site = new Site(kind, kind == SiteKind.Farm || same > 0 ? $"{name} {same + 1}" : name, centre, new Vector2(cos, sin), length, depth);
            Vector2[] ring = [.. new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(c => centre + site.Along * (c.Item1 * length / 2) + site.Across * (c.Item2 * depth / 2))];
            if (ring.Any(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) > half - 2)) throw new InvalidOperationException(L.T("Der Platz läge außerhalb der Karte."));
            if (ring.Append(centre).Any(p => LakeAt(lakeOf, map.LakeGrid, size, p) > 0)) throw new InvalidOperationException(L.T("Dort ist Wasser."));
            if (sites.Any(s => s.Distance(centre) < Math.Min(length, depth) / 2)) throw new InvalidOperationException(L.T("Dort liegt schon ein Hof oder Betrieb."));
            sites.Add(site);
            placed.Add(site);
            trees = [.. trees.Where(t => site.Distance(t) > 2)];
            // the back of the plot is the side it was turned to
            houses.AddRange(NetworkStage.Buildings(new Rng(7, key), site, site.Across));
            items.Add(new AreaInfo(key, AreaItemKind.Yard, ring, centre) { Size = length * depth });
        }
        if (placed.Count > 0)
        {
            var levelled = new Grid(heights.N, heights.Size);
            heights.H.CopyTo(levelled.H, 0);
            Grading.Sites(levelled, new Planner(levelled, map.Rivers, map.Lakes, lakeOf, map.LakeGrid), placed, map.Roads, 0.2f);
            heights = levelled;
        }

        var woods = new List<Wood>();
        var forests = map.Woods.Select((w, i) => (Key: $"w{i}", Wood: w)).Concat(Drawn(AreaItemKind.Wood).Select(d =>
        {
            var ring = Shape(d.Edit);
            var middle = ring.Aggregate(Vector2.Zero, (sum, p) => sum + p) / ring.Length;
            return (d.Key, Wood: new Wood(middle, MapData.AreaOf(ring)) { Outline = ring });
        }));
        foreach (var (key, original) in forests)
        {
            var wood = original;
            if (wood.Outline.Length < 3) { woods.Add(wood); continue; }         // older maps kept no outline
            if (Of(key) is { } edit)
            {
                var old = wood.Outline;
                trees = [.. trees.Where(t => !Contains(old, t))];
                if (edit.Removed) continue;
                if (edit is { Add: null, Points.Count: > 2 })
                {
                    var ring = Shape(edit);
                    wood = new Wood(ring.Aggregate(Vector2.Zero, (sum, p) => sum + p) / ring.Length, MapData.AreaOf(ring)) { Outline = ring };
                }
                float scale = Math.Clamp(edit.Scale, 0.2f, 3);
                var centre = wood.Centre + new Vector2(edit.Dx, edit.Dz);
                var outline = RealWorldImport.Clip([.. wood.Outline.Select(p => centre + (p - wood.Centre) * scale)], half - 1);
                if (outline.Length < 3) throw new InvalidOperationException(L.T("Der Wald läge außerhalb der Karte."));
                wood = new Wood(Inside(centre), MapData.AreaOf(outline)) { Outline = outline };
                trees = [.. trees, .. RealWorldImport.Trees([outline], map.Roads, houses, (int)size, out _)];
            }
            woods.Add(wood);
            items.Add(new AreaInfo(key, AreaItemKind.Wood, wood.Outline, wood.Centre) { Size = wood.Area });
        }

        // drawn lakes: the cells inside the outline, with the water at the low side of the shore
        var ownLakes = new List<string>();
        foreach (var (key, edit) in Drawn(AreaItemKind.Lake))
        {
            int n = map.LakeGrid;
            float step = size / (n - 1f);
            var ring = Placed(edit);
            var mask = Enumerable.Range(0, lakeOf.Length).Where(c => Contains(ring, new Vector2(c % n * step - half, c / n * step - half))).ToList();
            if (mask.Count == 0) throw new InvalidOperationException(L.T("Das Gewässer ist zu klein. Bitte größer zeichnen."));
            if (mask.Any(c => lakeOf[c] > 0)) throw new InvalidOperationException(L.T("Dort liegt schon ein anderes Gewässer."));
            lakes = [.. lakes];
            lakeOf = (int[])lakeOf.Clone();
            int number = lakes.Count + 1;
            foreach (var c in mask) lakeOf[c] = number;
            if (map.Roads.Any(r => r.Points.Any(p => LakeAt(lakeOf, n, size, p) == number))) throw new InvalidOperationException(L.T("Dort läuft eine Straße."));
            if (houses.Any(h => LakeAt(lakeOf, n, size, h.Centre) == number)) throw new InvalidOperationException(L.T("Dort steht ein Gebäude."));
            var dug = new Grid(heights.N, size);
            heights.H.CopyTo(dug.H, 0);
            var around = ring.Select(p => heights.At(p)).Order().ToList();
            float level = Math.Max(2, around[around.Count / 5]);
            for (int z = 0; z < dug.N; z++)
            for (int x = 0; x < dug.N; x++)
                if (LakeAt(lakeOf, n, size, dug.WorldOf(x, z)) == number) dug[x, z] = Math.Max(1, Math.Min(dug[x, z], level - 0.8f));
            heights = dug;
            var centre = ring.Aggregate(Vector2.Zero, (sum, p) => sum + p) / ring.Length;
            lakes.Add(new Lake(level, mask.Count * step * step, centre));
            ownLakes.Add(key);
        }

        var fields = new List<Parcel>();
        for (int i = 0; i < map.Fields.Count; i++)
        {
            var field = map.Fields[i];
            var key = $"p{i}";
            if (Of(key) is { } edit)
            {
                if (edit.Removed) continue;
                var ring = edit.Points is { Count: > 2 } ? Placed(edit)
                    : Placed(new AreaEdit { Points = [.. field.Outline.Select(p => new[] { p.X, p.Y })], Dx = edit.Dx, Dz = edit.Dz, Scale = edit.Scale });
                var spot = Contains(ring, field.Label) ? field.Label : ring.Aggregate(Vector2.Zero, (sum, p) => sum + p) / ring.Length;
                field = field with { Outline = ring, Label = spot, Area = MapData.AreaOf(ring) };
            }
            fields.Add(field);
            items.Add(new AreaInfo(key, AreaItemKind.Field, field.Outline, field.Label) { Size = field.Area });
        }
        foreach (var (key, edit) in Drawn(AreaItemKind.Field))
        {
            var ring = Placed(edit);
            float area = MapData.AreaOf(ring);
            if (area < 200) throw new InvalidOperationException(L.T("Das Feld ist zu klein. Bitte größer zeichnen."));
            var label = ring.Aggregate(Vector2.Zero, (sum, p) => sum + p) / ring.Length;
            fields.Add(new Parcel(edit.Number, ring, label, area));
            items.Add(new AreaInfo(key, AreaItemKind.Field, ring, label) { Size = area });
        }

        // the lakes' outlines are traced from their cells
        var cells = new List<int>[lakes.Count];
        for (int i = 0; i < cells.Length; i++) cells[i] = [];
        for (int i = 0; i < lakeOf.Length; i++)
            if (lakeOf[i] > 0) cells[lakeOf[i] - 1].Add(i);
        float cell = map.LakeGrid > 1 ? size / (map.LakeGrid - 1f) : 0;
        Vector2 Corner(int x, int z) => Vector2.Clamp(new Vector2((x - 0.5f) * cell - half, (z - 0.5f) * cell - half), new(-half), new(half));
        // removed lakes are gone from the list, the keys of the others stay as in the stored map
        var kept = Enumerable.Range(0, map.Lakes.Count).Where(i => Of($"s{i}")?.Removed != true).ToList();
        for (int n = 0; n < lakes.Count; n++)
            items.Add(new AreaInfo(n < kept.Count ? $"s{kept[n]}" : ownLakes[n - kept.Count], AreaItemKind.Lake, CellOutline.Trace(cells[n], map.LakeGrid, Corner), lakes[n].Centre) { Size = lakes[n].Area });

        if (!edits.Values.Any(e => e.Changes)) return (map, items);
        // no tree stands in water the user has drawn
        if (own.Count > 0 || ownLakes.Count > 0)
            trees = [.. trees.Where(t => (ownLakes.Count == 0 || LakeAt(lakeOf, map.LakeGrid, size, t) == 0)
                && own.All(r => Near(r.Points, t) > r.Widths[0] / 2 + 3))];
        return (new WorldPlan
        {
            Settings = map.Settings, Heights = heights, Rivers = rivers, Lakes = lakes, LakeOf = lakeOf, LakeGrid = map.LakeGrid,
            Villages = map.Villages, Roads = map.Roads, Bridges = map.Bridges, Houses = houses, Sites = sites,
            Fields = fields, Trees = trees, Woods = woods,
        }, items);
    }

    /// <summary>The lakes with their changes: the old bed is filled up to the shore, the new one dug.</summary>
    private static (Grid, int[], List<Lake>) Lakes(WorldPlan map, Func<string, AreaEdit?> of)
    {
        int cells = map.LakeGrid;
        float size = map.Heights.Size, half = size / 2, cell = size / (cells - 1f);
        var heights = new Grid(map.Heights.N, size);
        map.Heights.H.CopyTo(heights.H, 0);
        Vector2 At(int i) => new(i % cells * cell - half, i / cells * cell - half);

        // unchanged lakes keep their cells; changed ones are taken out first
        var now = new int[cells * cells];
        var numbers = new int[map.Lakes.Count];
        var lakes = new List<Lake>();
        for (int i = 0; i < map.Lakes.Count; i++)
            if (of($"s{i}")?.Removed != true) { numbers[i] = lakes.Count + 1; lakes.Add(map.Lakes[i]); }
        for (int c = 0; c < now.Length; c++)
            if (map.LakeOf[c] > 0 && of($"s{map.LakeOf[c] - 1}") is null) now[c] = numbers[map.LakeOf[c] - 1];

        for (int z = 0; z < heights.N; z++)
        for (int x = 0; x < heights.N; x++)
        {
            int was = LakeAt(map.LakeOf, cells, size, heights.WorldOf(x, z));
            if (was > 0 && of($"s{was - 1}") is not null) heights[x, z] = Math.Max(heights[x, z], map.Lakes[was - 1].Level + 0.2f);
        }

        for (int i = 0; i < map.Lakes.Count; i++)
        {
            if (of($"s{i}") is not { Removed: false } edit) continue;
            var lake = map.Lakes[i];
            float scale = Math.Clamp(edit.Scale, 0.2f, 3);
            var centre = lake.Centre + new Vector2(edit.Dx, edit.Dz);
            var mask = new List<int>();
            for (int c = 0; c < now.Length; c++)
            {
                if (LakeAt(map.LakeOf, cells, size, lake.Centre + (At(c) - centre) / scale) != i + 1) continue;
                if (now[c] > 0) throw new InvalidOperationException(L.T("Dort liegt schon ein anderes Gewässer."));
                mask.Add(c);
            }
            if (mask.Count == 0) throw new InvalidOperationException(L.T("Das Gewässer läge außerhalb der Karte."));
            foreach (var c in mask) now[c] = numbers[i];
            if (map.Roads.Any(r => r.Points.Any(p => LakeAt(now, cells, size, p) == numbers[i])))
                throw new InvalidOperationException(L.T("Dort läuft eine Straße. Bitte das Gewässer daneben setzen."));
            if (map.Houses.Where((_, n) => of($"h{n}")?.Removed != true).Any(h => LakeAt(now, cells, size, h.Centre) == numbers[i]))
                throw new InvalidOperationException(L.T("Dort steht ein Gebäude. Bitte das Gewässer daneben setzen."));

            // the water lies at the low side of its new shore
            var shore = mask.Where(c => c < cells || c >= now.Length - cells || now[c - 1] != now[c] || now[c + 1] != now[c] || now[c - cells] != now[c] || now[c + cells] != now[c])
                .Select(c => heights.At(At(c))).Order().ToList();
            float level = shore[shore.Count / 5];
            for (int z = 0; z < heights.N; z++)
            for (int x = 0; x < heights.N; x++)
                if (LakeAt(now, cells, size, heights.WorldOf(x, z)) == numbers[i]) heights[x, z] = Math.Max(1, Math.Min(heights[x, z], level - 0.8f));
            lakes[numbers[i] - 1] = new Lake(level, mask.Count * cell * cell, centre);
        }
        return (heights, now, lakes);
    }

    /// <summary>Whether a spot lies in water or closer to it than asked.</summary>
    public static bool Wet(WorldPlan map, Vector2 at, float margin) =>
        map.Rivers.Any(r => Near(r.Points, at) < r.Widths.Average() / 2 + margin)
        || new[] { Vector2.Zero, new(margin, 0), new(-margin, 0), new(0, margin), new(0, -margin) }
            .Any(o => LakeAt(map.LakeOf, map.LakeGrid, map.Heights.Size, at + o) > 0);

    private static int LakeAt(int[] lakeOf, int cells, float size, Vector2 p)
    {
        if (cells < 2 || Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) > size / 2) return 0;
        float cell = size / (cells - 1f);
        int x = Math.Clamp((int)MathF.Round((p.X + size / 2) / cell), 0, cells - 1), z = Math.Clamp((int)MathF.Round((p.Y + size / 2) / cell), 0, cells - 1);
        return lakeOf[z * cells + x];
    }

    private static float Near(Vector2[] line, Vector2 p)
    {
        float least = float.MaxValue;
        for (int i = 0; i + 1 < line.Length; i++) least = Math.Min(least, WaterStage.Nearest(p, line[i], line[i + 1]).Distance);
        return least;
    }

    public static bool Contains(Vector2[] ring, Vector2 at)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if (ring[i].Y > at.Y != ring[j].Y > at.Y && at.X < (ring[j].X - ring[i].X) * (at.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }
}
