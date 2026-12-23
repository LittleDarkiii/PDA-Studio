using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

/// <summary>Generated maps as projects, and the common map description.</summary>
public class ProjectTests
{
    private static string Temp() => Directory.CreateTempSubdirectory("pdaprojekt").FullName;

    private static readonly Lazy<WorldPlan> Sample = new(() => MapGenerator.Generate(
        new GeneratorSettings { Seed = 5, Size = 1024, Waters = Waters.FluesseUndSeen }));

    [Fact]
    public void A_stored_map_comes_back_exactly()
    {
        var plan = Sample.Value;
        var file = Path.Combine(Temp(), "karte" + PlanStore.Extension);
        PlanStore.Save(file, plan);
        var back = PlanStore.Load(file);

        Assert.Equal(plan.Settings, back.Settings);
        Assert.True(MemoryMarshal.AsBytes(plan.Heights.H.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(back.Heights.H.AsSpan())));
        Assert.Equal(plan.LakeOf, back.LakeOf);
        Assert.Equal(HeightModel.PlanJson(plan), HeightModel.PlanJson(back));
        Assert.Equal(GeneratedMap.Picture(plan, "agrar", 1024), GeneratedMap.Picture(back, "agrar", 1024));

        // the backdrop from the stored map is the one from the fresh map
        string a = Temp(), b = Temp();
        Backdrop.Write(plan, a);
        Backdrop.Write(back, b);
        Assert.Equal(File.ReadAllBytes(Path.Combine(a, "hintergrund.i3d")), File.ReadAllBytes(Path.Combine(b, "hintergrund.i3d")));
    }

    [Fact]
    public void A_damaged_map_file_is_refused()
    {
        var file = Path.Combine(Temp(), "karte" + PlanStore.Extension);
        using (var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create)) zip.CreateEntry("anderes.txt");
        Assert.Throws<InvalidDataException>(() => PlanStore.Load(file));
    }

    [Fact]
    public void A_generated_map_is_edited_saved_opened_again_and_exported()
    {
        var home = Temp();
        var session = new Session(home);
        session.CreateGenerated(Sample.Value, "agrar", "Hügel 5");
        var first = session.ProjectPath!;
        session.Analyze();
        Assert.Equal(Sample.Value.Fields.Count, session.Model!.Fields.Count);
        session.Edit(e => e.AddedPlaces.Add(new() { Kind = PlaceKind.Fuel, Name = "neu", X = 1, Z = 2 }));

        var again = new Session(home);
        again.OpenProject(first);
        again.Analyze();
        Assert.True(again.Project.Generated);
        Assert.Contains(again.Data().Points, p => p.Name == "neu" && p.Origin == Origin.User);

        again.Project.ExportFolder = Temp();
        var dds = File.ReadAllBytes(again.ExportDds());
        Assert.Equal((Session.GeneratedDdsSize, Session.GeneratedDdsSize), Dds.ReadDxt1Header(dds));
        var folder = again.ExportMapData();
        foreach (var name in new[] { "dem.png", "karte.png", "plan.json", "hintergrund.i3d" }) Assert.True(File.Exists(Path.Combine(folder, name)), name);
        Assert.Throws<InvalidOperationException>(() => again.TestModTarget());

        // the same name again never overwrites, and a copy stands on its own
        session.CreateGenerated(Sample.Value, "agrar", "Hügel 5");
        Assert.NotEqual(first, session.ProjectPath);
        var copy = Path.Combine(Temp(), "Kopie" + ProjectFile.Extension);
        again.SaveAs(copy);
        Assert.True(File.Exists(Path.ChangeExtension(copy, PlanStore.Extension)));
        Assert.True(File.Exists(Path.ChangeExtension(first, PlanStore.Extension)));
    }

    [Fact]
    public void A_project_from_before_is_an_existing_map()
    {
        var file = Path.Combine(Temp(), "alt" + ProjectFile.Extension);
        using (var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("project.json").Open()))
            writer.Write("""{ "MapPath": "C:\\Maps\\Alt.zip", "Style": "minimal" }""");
        var (data, _) = ProjectFile.Load(file);
        Assert.False(data.Generated);
        Assert.Equal("minimal", data.Style);
    }

    [Fact]
    public void The_description_of_a_generated_map_has_lines_areas_and_points()
    {
        var plan = Sample.Value;
        var data = MapDataBuilder.Build(MapGenerator.ToModel(plan), plan, new MapEdits());
        Assert.Equal(plan.Roads.Count + plan.Rivers.Count, data.Lines.Count);
        Assert.Equal(plan.Fields.Count, data.Areas.Count(a => a.Kind == AreaKind.Field));
        Assert.Equal(plan.Woods.Count, data.Areas.Count(a => a.Kind == AreaKind.Wood));
        Assert.Empty(data.Unknown);
        Assert.All(data.Lines, l => Assert.True(l.Length > 0 && l.Width > 0));
        Assert.Equal(data.Areas.Count + data.Lines.Count + data.Points.Count,
            data.Areas.Select(a => a.Id).Concat(data.Lines.Select(l => l.Id)).Concat(data.Points.Select(p => p.Id)).Distinct().Count());
    }

    [Fact]
    public void The_description_of_an_existing_map_says_what_it_does_not_know_and_follows_the_corrections()
    {
        var model = new MapModel { Name = "t", Size = 1000 };
        model.Fields.Add(new(7, [new(0, 0), new(100, 0), new(100, 100), new(0, 100)], new(50, 50), "field7"));
        model.Fields.Add(new(8, [new(200, 0), new(300, 0), new(300, 100)], new(260, 30), "field8"));
        model.Roads.Add(new Surface("Asphalt", "x", [Vector3.Zero, Vector3.UnitX, Vector3.UnitZ]));
        var edits = new MapEdits();
        edits.Fields[MapEdits.KeyOf(model.Fields[0])] = new FieldEdit { Number = 70 };
        edits.Fields[MapEdits.KeyOf(model.Fields[1])] = new FieldEdit { Hidden = true };

        var data = MapDataBuilder.Build(model, null, edits);

        var field = Assert.Single(data.Areas);
        Assert.Equal((70, 10_000f, Origin.User), (field.Number, field.SquareMetres, field.Origin));
        Assert.Empty(data.Lines);
        Assert.Contains(data.Unknown, u => u.Contains("Längen"));
    }
}
