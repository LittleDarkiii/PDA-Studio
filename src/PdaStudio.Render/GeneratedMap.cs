using System.Numerics;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>Picture and files of a generated map; used by the command line and the window.</summary>
public static class GeneratedMap
{
    public static byte[] Picture(WorldPlan plan, string style, int size = 2048, bool marks = true)
    {
        using var image = MapRenderer.Render(MapGenerator.ToModel(plan), new RenderOptions(size, FieldNumbers: marks, Symbols: marks, Style: MapStyle.Load(style),
            Edits: new MapEdits { Labels = marks ? VillageLabels(plan) : [] }));
        var temp = Path.GetTempFileName();
        try
        {
            MapRenderer.Save(image, temp);
            return File.ReadAllBytes(temp);
        }
        finally { File.Delete(temp); }
    }

    /// <summary>The names of the villages, above their houses.</summary>
    public static List<LabelEdit> VillageLabels(WorldPlan plan) => [.. plan.Villages.Select(v =>
    {
        var own = plan.Houses.Where(h => Vector2.Distance(h.Centre, v.Centre) < v.Radius).Select(h => h.Centre).ToList();
        var middle = own.Count == 0 ? v.Centre : own.Aggregate(Vector2.Zero, (a, p) => a + p) / own.Count;
        float top = own.Count == 0 ? middle.Y : own.Min(p => p.Y);
        return new LabelEdit { Text = v.Name, X = middle.X, Z = top - 14 };
    })];

    /// <summary>karte.png, bauplan.png (nothing covers the yards), hintergrund.i3d, dem.png, hinweise.txt and plan.json.</summary>
    public static void Write(WorldPlan plan, string folder, byte[] picture)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "karte.png"), picture);
        File.WriteAllBytes(Path.Combine(folder, "bauplan.png"), Picture(plan, "agrar", 4096, marks: false));
        File.WriteAllBytes(Path.Combine(folder, "dem.png"), HeightModel.Png(plan.Heights));
        File.WriteAllText(Path.Combine(folder, "hinweise.txt"), HeightModel.Note(plan));
        File.WriteAllText(Path.Combine(folder, "plan.json"), HeightModel.PlanJson(plan));
        Backdrop.Write(plan, folder);
    }
}
