using System.Numerics;
using System.Text.Json;
using PdaStudio.Analysis;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

/// <summary>Statistics, quality checks and the blueprint.</summary>
public class AnalysisTests
{
    private static readonly Lazy<WorldPlan> Sample = new(() => MapGenerator.Generate(
        new GeneratorSettings { Seed = 5, Size = 1024, Waters = Waters.FluesseUndSeen }));

    private static MapData Data(WorldPlan plan) => MapDataBuilder.Build(MapGenerator.ToModel(plan), plan, new MapEdits());

    private static MapArea Field(int number, float x, float z, float size) => new($"feld:{number}{x}", AreaKind.Field,
        [new(x, z), new(x + size, z), new(x + size, z + size), new(x, z + size)], new(x + size / 2, z + size / 2), size * size, number, Origin.Map);

    [Fact]
    public void The_outline_of_cells_is_their_outer_boundary()
    {
        // an L of three cells, and a ring with a hole
        var l = CellOutline.Trace([0, 10, 11], 10, (x, z) => new Vector2(x, z));
        Assert.Equal(6, l.Length);
        Assert.Equal(3, MapData.AreaOf(l));
        var ring = CellOutline.Trace([0, 1, 2, 10, 12, 20, 21, 22], 10, (x, z) => new Vector2(x, z));
        Assert.Equal(4, ring.Length);
        Assert.Equal(9, MapData.AreaOf(ring));
    }

    [Fact]
    public void A_field_of_two_parts_has_the_area_of_both()
    {
        // two squares joined the wrong way round: the corner formula would give zero
        Vector2[] outline = [new(0, 0), new(10, 0), new(10, 10), new(20, 20), new(30, 20), new(30, 10), new(20, 10), new(20, 20), new(10, 10), new(0, 10)];
        Assert.InRange(MapData.AreaOf(outline), 199, 201);
        var data = new MapData { Name = "t", Size = 1000 };
        data.Areas.Add(new MapArea("x", AreaKind.Field, [new(0, 0), new(100, 100), new(100, 0), new(0, 100)], new(50, 50), 5000, 1, Origin.Map));
        var found = QualityCheck.Run(data, new CheckInput());
        Assert.DoesNotContain(found, f => f.Title.Contains("überschneidet"));
        Assert.Equal(Severity.Note, Assert.Single(found, f => f.Title.Contains("kreuzt")).Severity);
    }

    [Fact]
    public void Outlines_of_woods_and_lakes_match_their_size()
    {
        var data = Data(Sample.Value);
        var areas = data.Areas.Where(a => a.Kind is AreaKind.Wood or AreaKind.Lake).ToList();
        Assert.NotEmpty(areas);
        // holes are left out, so the outline may enclose more, never much less
        Assert.All(areas, a => Assert.True(MapData.AreaOf(a.Outline) >= a.SquareMetres * 0.8f, $"{a.Id}: {MapData.AreaOf(a.Outline)} / {a.SquareMetres}"));
    }

    [Fact]
    public void Faults_are_found_and_sound_fields_are_not_reported()
    {
        var data = new MapData { Name = "t", Size = 1000, Generated = true };
        data.Areas.AddRange([Field(1, 0, 0, 100), Field(2, 100, 0, 100), Field(3, -300, -300, 100), Field(3, -100, -300, 100)]);
        var sound = QualityCheck.Run(data, new CheckInput());
        Assert.DoesNotContain(sound, f => f.Title.Contains("überlappen"));
        Assert.Contains(sound, f => f.Title.StartsWith("Feldnummer 3"));

        data.Areas.Add(Field(4, 40, 40, 100));
        data.Areas.Add(Field(5, 480, 0, 100));
        data.Areas.Add(new MapArea("x", AreaKind.Field, [new(200, 200), new(300, 300), new(300, 200), new(200, 300)], new(250, 250), 5000, 6, Origin.Map));
        data.Points.Add(new MapPoint("p", PointKind.Place, "weit weg", new(900, 0), PlaceKind.Farm, Origin.User));
        var found = QualityCheck.Run(data, new CheckInput());
        Assert.Contains(found, f => f.Title.Contains("Feld 1 und Feld 4 überlappen") || f.Title.Contains("Feld 4 und Feld 1 überlappen"));
        Assert.Contains(found, f => f.Severity == Severity.Error && f.Title.StartsWith("Feld 5 liegt außerhalb"));
        Assert.Contains(found, f => f.Title.StartsWith("Feld 6: Umriss"));
        Assert.Contains(found, f => f.Severity == Severity.Error && f.Title.Contains("weit weg"));
        Assert.All(found, f => Assert.False(string.IsNullOrWhiteSpace(f.Why)));
    }

    [Fact]
    public void A_fresh_generated_map_has_no_errors()
    {
        var plan = Sample.Value;
        var found = QualityCheck.Run(Data(plan), new CheckInput { TerrainProblems = TerrainChecks.Run(plan).Problems });
        Assert.True(found.All(f => f.Severity != Severity.Error), string.Join("; ", found.Select(f => f.Title)));
        var bad = found.Where(f => f.Severity != Severity.Note && (f.Title.Contains("überlappen") || f.Title.Contains("überschneidet"))).ToList();
        Assert.True(bad.Count == 0, $"{bad.Count} von {plan.Fields.Count}: " + string.Join("; ", bad.Take(12).Select(f => f.Title + " " + f.Why + " " + f.At)));
    }

    [Fact]
    public void Statistics_of_a_generated_map_are_complete_and_an_existing_map_says_unknown()
    {
        var plan = Sample.Value;
        var made = MapStatistics.Of(Data(plan));
        Assert.Equal(plan.Fields.Count.ToString(), made.Single(s => s.Group == "Felder" && s.Name == "Anzahl").Value);
        Assert.Contains(made, s => s.Name == "Landstraßen" && s.Accuracy == Accuracy.Exact);

        var model = new MapModel { Name = "t", Size = 1000 };
        var read = MapStatistics.Of(MapDataBuilder.Build(model, null, new MapEdits()));
        Assert.Equal(Accuracy.Unknown, read.Single(s => s.Name == "Länge der Straßen").Accuracy);
        Assert.All(read.Where(s => s.Accuracy == Accuracy.Unknown), s => Assert.Equal("unbekannt", s.Value));
        Assert.All(read, s => Assert.False(string.IsNullOrWhiteSpace(s.Source)));
    }

    [Fact]
    public void The_blueprint_names_its_version_and_holds_the_map()
    {
        var plan = Sample.Value;
        using var json = JsonDocument.Parse(Blueprint.Write(Data(plan), plan.Settings));
        var root = json.RootElement;
        Assert.Equal(Blueprint.FormatName, root.GetProperty("format").GetString());
        Assert.Equal(Blueprint.Version, root.GetProperty("version").GetInt32());
        Assert.Equal(5ul, root.GetProperty("generator").GetProperty("seed").GetUInt64());
        Assert.Equal(plan.Fields.Count, root.GetProperty("felder").GetArrayLength());
        Assert.Equal(plan.Roads.Count, root.GetProperty("strassen").GetArrayLength());
        Assert.True(root.GetProperty("felder")[0].GetProperty("umriss").GetArrayLength() >= 3);
    }
}
