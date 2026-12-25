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

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Changes => Removed || Dx != 0 || Dz != 0 || Turn != 0 || Scale != 1 || Length is not null || Depth is not null || Height is not null || Width is not null;
}

public enum AreaItemKind { House, Lake, River, Wood }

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
    public static (WorldPlan Plan, List<AreaInfo> Items) Build(WorldPlan map, IReadOnlyDictionary<string, AreaEdit> edits)
    {
        float size = map.Heights.Size, half = size / 2;
        var heights = map.Heights;
        var lakeOf = map.LakeOf;
        var trees = map.Trees;
        var items = new List<AreaInfo>();
        AreaEdit? Of(string key) => edits.TryGetValue(key, out var e) && e.Changes ? e : null;
        Vector2 Inside(Vector2 p) => Vector2.Clamp(p, new(1 - half), new(half - 1));

        // lakes first: they change the ground the others stand on
        var lakes = map.Lakes;
        if (Enumerable.Range(0, map.Lakes.Count).Any(i => Of($"s{i}") is not null))
            (heights, lakeOf, lakes) = Lakes(map, Of);

        var rivers = new List<River>();
        for (int i = 0; i < map.Rivers.Count; i++)
        {
            var river = map.Rivers[i];
            var key = $"f{i}";
            if (Of(key) is { } edit)
            {
                if (edit.Removed) continue;
                var shift = new Vector2(edit.Dx, edit.Dz);
                if (shift != Vector2.Zero)
                {
                    var points = river.Points.Select(p => Inside(p + shift)).ToArray();
                    river = river with { Points = points, Levels = [.. points.Select(p => heights.At(p) + 0.15f)] };
                }
                if (edit.Width is { } width) river = river with { Widths = [.. river.Widths.Select(_ => Math.Clamp(width, 0.5f, 100))] };
            }
            rivers.Add(river);
            items.Add(new AreaInfo(key, AreaItemKind.River, river.Points, river.Points[river.Points.Length / 2]) { Size = river.Widths.Average() });
        }

        var houses = new List<House>();
        for (int i = 0; i < map.Houses.Count; i++)
        {
            var house = map.Houses[i];
            var key = $"h{i}";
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
                if (edit.Dx != 0 || edit.Dz != 0)
                {
                    if (Math.Max(Math.Abs(centre.X), Math.Abs(centre.Y)) > half - 2) throw new InvalidOperationException("Das Gebäude läge außerhalb der Karte.");
                    if (map.Roads.Any(r => Near(r.Points, centre) < r.Width / 2)) throw new InvalidOperationException("Dort läuft eine Straße.");
                    if (LakeAt(lakeOf, map.LakeGrid, size, centre) > 0) throw new InvalidOperationException("Dort ist Wasser.");
                }
            }
            houses.Add(house);
            Vector2 a = house.Along * house.Length / 2, b = new Vector2(-house.Along.Y, house.Along.X) * house.Depth / 2;
            items.Add(new AreaInfo(key, AreaItemKind.House, [house.Centre - a - b, house.Centre + a - b, house.Centre + a + b, house.Centre - a + b], house.Centre)
                { House = house, Size = house.Length * house.Depth });
        }

        var woods = new List<Wood>();
        for (int i = 0; i < map.Woods.Count; i++)
        {
            var wood = map.Woods[i];
            var key = $"w{i}";
            if (wood.Outline.Length < 3) { woods.Add(wood); continue; }         // older maps kept no outline
            if (Of(key) is { } edit)
            {
                var old = wood.Outline;
                trees = [.. trees.Where(t => !Contains(old, t))];
                if (edit.Removed) continue;
                float scale = Math.Clamp(edit.Scale, 0.2f, 3);
                var centre = wood.Centre + new Vector2(edit.Dx, edit.Dz);
                var outline = RealWorldImport.Clip([.. old.Select(p => centre + (p - wood.Centre) * scale)], half - 1);
                if (outline.Length < 3) throw new InvalidOperationException("Der Wald läge außerhalb der Karte.");
                wood = new Wood(Inside(centre), MapData.AreaOf(outline)) { Outline = outline };
                trees = [.. trees, .. RealWorldImport.Trees([outline], map.Roads, houses, (int)size, out _)];
            }
            woods.Add(wood);
            items.Add(new AreaInfo(key, AreaItemKind.Wood, wood.Outline, wood.Centre) { Size = wood.Area });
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
            items.Add(new AreaInfo($"s{kept[n]}", AreaItemKind.Lake, CellOutline.Trace(cells[n], map.LakeGrid, Corner), lakes[n].Centre) { Size = lakes[n].Area });

        if (!edits.Values.Any(e => e.Changes)) return (map, items);
        return (new WorldPlan
        {
            Settings = map.Settings, Heights = heights, Rivers = rivers, Lakes = lakes, LakeOf = lakeOf, LakeGrid = map.LakeGrid,
            Villages = map.Villages, Roads = map.Roads, Bridges = map.Bridges, Houses = houses, Sites = map.Sites,
            Fields = map.Fields, Trees = trees, Woods = woods,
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
                if (now[c] > 0) throw new InvalidOperationException("Dort liegt schon ein anderes Gewässer.");
                mask.Add(c);
            }
            if (mask.Count == 0) throw new InvalidOperationException("Das Gewässer läge außerhalb der Karte.");
            foreach (var c in mask) now[c] = numbers[i];
            if (map.Roads.Any(r => r.Points.Any(p => LakeAt(now, cells, size, p) == numbers[i])))
                throw new InvalidOperationException("Dort läuft eine Straße. Bitte das Gewässer daneben setzen.");
            if (map.Houses.Where((_, n) => of($"h{n}")?.Removed != true).Any(h => LakeAt(now, cells, size, h.Centre) == numbers[i]))
                throw new InvalidOperationException("Dort steht ein Gebäude. Bitte das Gewässer daneben setzen.");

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
