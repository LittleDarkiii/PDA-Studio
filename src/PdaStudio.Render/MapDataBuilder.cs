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
        var data = new MapData { Name = model.Name, Size = model.Size, Terrain = model.Terrain };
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
            data.Unknown.Add("Straßen und Wege liegen nur als Flächen vor, nicht als Linien. Längen sind nicht bekannt.");
        if (model.Water.Count > 0) data.Unknown.Add("Gewässer liegen nur als Flächen vor. Anzahl und Länge sind nicht bekannt.");
        if (model.Trees.Count > 0) data.Unknown.Add("Wald ist nur als einzelne Bäume bekannt, nicht als Flächen.");
    }

    private static void Generated(MapData data, WorldPlan plan)
    {
        for (int i = 0; i < plan.Roads.Count; i++)
        {
            var road = plan.Roads[i];
            var kind = road.Kind switch { RoadKind.Main => LineKind.MainRoad, RoadKind.Street => LineKind.Street, _ => LineKind.Track };
            data.Lines.Add(new MapLine($"weg:{i}", kind, road.Points, road.Width, Origin.Generator));
        }
        for (int i = 0; i < plan.Rivers.Count; i++)
        {
            var river = plan.Rivers[i];
            data.Lines.Add(new MapLine($"fluss:{i}", river.Main ? LineKind.River : LineKind.Brook, river.Points, river.Widths.Average(), Origin.Generator));
        }
        for (int i = 0; i < plan.Lakes.Count; i++)
            data.Areas.Add(new MapArea($"see:{i}", AreaKind.Lake, [], plan.Lakes[i].Centre, plan.Lakes[i].Area, null, Origin.Generator));
        for (int i = 0; i < plan.Woods.Count; i++)
            data.Areas.Add(new MapArea($"wald:{i}", AreaKind.Wood, [], plan.Woods[i].Centre, plan.Woods[i].Area, null, Origin.Generator));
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
