using PdaStudio.Core;

namespace PdaStudio.Tests;

public class CoreTests
{
    [Fact]
    public void Grle_decodes_runs_and_single_values()
    {
        // 256 x 256: a run of 255 + 3 + 2 = 260 sevens, one nine, the rest a run of zeros
        var data = new List<byte> { (byte)'G', (byte)'R', (byte)'L', (byte)'E', 1, 0, 1, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 };
        data.AddRange([7, 7, 0xFF, 3, 9, 0, 0]);
        int rest = 65536 - 260 - 1 - 2;
        data.AddRange(Enumerable.Repeat((byte)0xFF, rest / 255));
        data.Add((byte)(rest % 255));

        var raster = Grle.Decode(data.ToArray());

        Assert.Equal((256, 256), (raster.Width, raster.Height));
        Assert.All(raster.Data.Take(260), v => Assert.Equal(7, v));
        Assert.Equal(9, raster.Data[260]);
        Assert.All(raster.Data.Skip(261), v => Assert.Equal(0, v));
    }

    [Theory]
    [InlineData("road_diffuse", "", "fahrbahn_73.dds", SurfaceKind.Road)]
    [InlineData("leitpfosten_mat", "", "Fahrbahn_C_Final.dds", SurfaceKind.Road)]
    [InlineData("smallRoad_mat", "", "Feldweg_Asphalt_albedo.dds", SurfaceKind.Road)]
    [InlineData("dirtWay", "", "dirtGravelRoad02_diffuse.dds", SurfaceKind.Track)]
    [InlineData("streetFlowerPot01_mat", "", "streetFlowerPot01_diffuse.png", SurfaceKind.None)]
    [InlineData("concreteRoadBlock01_mat", "", "concreteRoadBlock01_diffuse.png", SurfaceKind.None)]
    [InlineData("dirtRoadDecal_mat", "vertexPaintShader.xml", "dirtRoadDecal_diffuse.png", SurfaceKind.None)]
    [InlineData("waterSimPonds_mat", "oceanShader.xml", "water_normal.png", SurfaceKind.Water)]
    [InlineData("bridgeRiver_mat", "", "bridgeRiver_diffuse.png", SurfaceKind.None)]
    [InlineData("driver_mat", "", "driver_diffuse.png", SurfaceKind.None)]
    public void Classifier_recognises_materials(string name, string shader, string texture, SurfaceKind expected) =>
        Assert.Equal(expected, Classifier.Classify(new Material(name, shader, texture)));

    [Fact]
    public void Paths_resolve_relative_game_and_dead_references()
    {
        var folder = Directory.CreateTempSubdirectory("pdatest").FullName;
        try
        {
            using var source = new MapSource(folder, null);
            Assert.Equal("maps/data/dem.png", source.Resolve("maps/i3d", "../data/dem.png"));
            Assert.Equal("$data/maps/trees/oak.i3d", source.Resolve("maps", "$data/maps/trees/oak.i3d"));
            Assert.Null(source.Resolve("maps", "E:/Desktop/foam.png"));
        }
        finally { Directory.Delete(folder); }
    }

    /// <summary>Runs only where the map mods exist (set PDA_TEST_MAPS to the mods folder).</summary>
    [Theory]
    [InlineData("FS25_Ruhwinkel", 97)]
    [InlineData("FS25_Lieshof", 212)]
    [InlineData("FS25_Hohenwiek", 150)]
    [InlineData("FS25_Deutschland", 84)]
    public void Real_maps_have_expected_field_counts(string map, int fields)
    {
        var mods = Environment.GetEnvironmentVariable("PDA_TEST_MAPS");
        if (mods is null || !File.Exists(Path.Combine(mods, map + ".zip"))) return;

        using var source = new MapSource(Path.Combine(mods, map + ".zip"), null);
        var model = new MapAnalyzer(source).Analyze();

        Assert.Equal(fields, model.Fields.Count);
        Assert.Equal(fields, model.Fields.Select(f => f.Number).Distinct().Count());
        Assert.NotEmpty(model.Trees);
    }
}
