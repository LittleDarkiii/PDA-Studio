using PdaStudio.Text;
using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>
/// Puts the common description together: from the analysis of an existing map or from a generated plan, each with
/// the corrections made by hand. Nothing is guessed; what is not there is listed as unknown.
/// </summary>
public static class MapDataBuilder
{
    public static MapData Build(MapModel model, WorldPlan? plan, MapEdits edits)
    {
        var data = new MapData
        {
            Name = model.Name, Size = model.Size, Terrain = model.Terrain, Generated = plan is not null, Trees = model.Trees.Count,
            // 0 is no farmland, 255 the land that cannot be bought
            Farmlands = plan is not null ? plan.Fields.Count + plan.Woods.Count : model.Farmlands?.Data.Distinct().Count(v => v is > 0 and < 255),
        };
        var origin = plan is null ? Origin.Map : Origin.Generator;

        foreach (var field in model.Fields)
        {
            var key = MapEdits.KeyOf(field);
            var edit = edits.Fields.GetValueOrDefault(key);
            if (edit?.Hidden == true) continue;
            data.Areas.Add(new MapArea($"feld:{key}", AreaKind.Field, field.Outline, field.LabelPosition, MapData.AreaOf(field.Outline),
                edit?.Number ?? field.Number, edit?.Number is null ? origin : Origin.User));
        }

        foreach (var (key, place) in edits.PlacesOf(model))
        {
            var from = edits.Places.ContainsKey(key) || edits.AddedPlaces.Any(a => a.Id == key) ? Origin.User : origin;
            data.Points.Add(new MapPoint($"ort:{key}", PointKind.Place, place.Name, place.Position, place.Kinds[0], from));
        }
        foreach (var label in edits.Labels)
            data.Points.Add(new MapPoint($"text:{label.Id}", PointKind.Label, label.Text, new Vector2(label.X, label.Z), null, Origin.User));

        if (plan is null) Existing(data, model);
        else Generated(data, plan);
        return data;
    }

    private static void Existing(MapData data, MapModel model)
    {
        if (model.Roads.Count + model.Tracks.Count > 0)
            data.Unknown.Add(L.T("Straßen und Wege liegen nur als Flächen vor, nicht als Linien. Längen sind nicht bekannt."));
        if (model.Water.Count > 0) data.Unknown.Add(L.T("Gewässer liegen nur als Flächen vor. Anzahl und Länge sind nicht bekannt."));
        if (model.Trees.Count > 0) data.Unknown.Add(L.T("Wald ist nur als einzelne Bäume bekannt, nicht als Flächen."));
    }

    private static void Generated(MapData data, WorldPlan plan)
    {
        for (int i = 0; i < plan.Roads.Count; i++)
        {
            var road = plan.Roads[i];
            var kind = road.Kind switch { RoadKind.Main => LineKind.MainRoad, RoadKind.Street => LineKind.Street, _ => LineKind.Track };
            data.Lines.Add(new MapLine($"weg:{i}", kind, road.Points, road.Width, Origin.Generator) { Heights = road.Heights });
        }
        for (int i = 0; i < plan.Rivers.Count; i++)
        {
            var river = plan.Rivers[i];
            data.Lines.Add(new MapLine($"fluss:{i}", river.Main ? LineKind.River : LineKind.Brook, river.Points, river.Widths.Average(), Origin.Generator)
                { Widths = river.Widths, Heights = river.Levels });
        }
        var lakeCells = new List<int>[plan.Lakes.Count];
        for (int i = 0; i < lakeCells.Length; i++) lakeCells[i] = [];
        for (int i = 0; i < plan.LakeOf.Length; i++)
            if (plan.LakeOf[i] > 0) lakeCells[plan.LakeOf[i] - 1].Add(i);
        float cell = plan.LakeGrid > 1 ? plan.Settings.Size / (plan.LakeGrid - 1f) : 0, edge = plan.Settings.Size / 2f;
        Vector2 Corner(int x, int z) => Vector2.Clamp(new Vector2((x - 0.5f) * cell - edge, (z - 0.5f) * cell - edge), new(-edge), new(edge));
        for (int i = 0; i < plan.Lakes.Count; i++)
            data.Areas.Add(new MapArea($"see:{i}", AreaKind.Lake, CellOutline.Trace(lakeCells[i], plan.LakeGrid, Corner), plan.Lakes[i].Centre, plan.Lakes[i].Area, null, Origin.Generator));
        for (int i = 0; i < plan.Woods.Count; i++)
            data.Areas.Add(new MapArea($"wald:{i}", AreaKind.Wood, plan.Woods[i].Outline, plan.Woods[i].Centre, plan.Woods[i].Area, null, Origin.Generator));
        for (int i = 0; i < plan.Houses.Count; i++)
        {
            var house = plan.Houses[i];
            Vector2 along = house.Along * house.Length / 2, across = new Vector2(-house.Along.Y, house.Along.X) * house.Depth / 2;
            data.Areas.Add(new MapArea($"haus:{i}", AreaKind.Building,
                [house.Centre - along - across, house.Centre + along - across, house.Centre + along + across, house.Centre - along + across],
                house.Centre, house.Length * house.Depth, null, Origin.Generator));
        }
        for (int i = 0; i < plan.Villages.Count; i++)
            data.Points.Add(new MapPoint($"dorf:{i}", PointKind.Village, plan.Villages[i].Name, plan.Villages[i].Centre, null, Origin.Generator));
    }
}
