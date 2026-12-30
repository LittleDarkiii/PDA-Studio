using System.Numerics;
using System.Xml.Linq;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

public class TownHouseTests
{
    private static Terrain Flat() => MapGenerator.ToModel(MapGenerator.Generate(new GeneratorSettings { Seed = 1, Blank = true })).Terrain!;

    // a street along x, houses with their long side to it on both sides, a barn behind one and a plot too small for any house
    private static readonly Road[] Street = [new(RoadKind.Street, [new(-200, 0), new(200, 0)])];
    private static readonly House[] Plots =
    [
        new(new(-40, 10), Vector2.UnitX, 12, 9, 7),
        new(new(0, -10), Vector2.UnitX, 15, 10, 8),
        new(new(40, 10), -Vector2.UnitX, 11, 8.5f, 6),
        new(new(0, 30), Vector2.UnitX, 12, 8, 5, 0x6E5A48),
        new(new(80, 10), Vector2.UnitX, 6, 5, 4),
        new(new(120, 10), Vector2.UnitX, 20, 12, 22),
    ];

    [Fact]
    public void DwellingsBecomeHousesWithTheirDoorsToTheRoad()
    {
        var stood = HallMod.Settle(Plots, Street, Flat(), []);
        Assert.Equal([0, 1, 2], stood.Keys.Order());
        foreach (var (n, house) in stood)
        {
            var model = HallModel.Build(house.Spec);
            var door = house.Spec.SideDoor ? new Vector3(-model.Spec.Width / 2, 0, 0) : new Vector3(0, 0, model.Spec.Length / 2);
            var world = house.At + HallModel.Turned(door, house.Turn);
            // nearer to the street than the middle of the plot is, and inside the plot
            Assert.True(MathF.Abs(world.Z) < MathF.Abs(Plots[n].Centre.Y), $"plot {n}: door at {world}");
            foreach (var box in model.Solids)
                foreach (var corner in new[] { box.Min, box.Max })
                {
                    var p = house.At + HallModel.Turned(corner, house.Turn) - new Vector3(Plots[n].Centre.X, 0, Plots[n].Centre.Y);
                    Assert.True(MathF.Abs(p.X) <= Plots[n].Length / 2 + 0.8f && MathF.Abs(p.Z) <= Plots[n].Depth / 2 + 1, $"plot {n}: {p}");
                }
        }
    }

    [Fact]
    public void AnOwnHouseComesFirstAndItsShapesAreWrittenOnce()
    {
        var mine = new HallSpec { Name = "Meins", Use = HallUse.House, Deco = true, SideDoor = true, Width = 8, Length = 11, Pitch = 40 };
        var town = HallMod.Village(Plots, Street, Flat(), [mine, mine with { Name = "Begehbar", Deco = false }]);
        Assert.Equal((3, 0, 3), (town.Own, town.Standard, town.Plain));
        var root = XDocument.Parse(System.Text.Encoding.Latin1.GetString(town.I3d)).Root!;
        var shapes = root.Element("Shapes")!.Elements().Select(s => s.Attribute("shapeId")!.Value).ToList();
        var used = root.Element("Scene")!.Descendants("Shape").Select(s => s.Attribute("shapeId")!.Value).ToList();
        Assert.Equal(shapes.Order(), used.Distinct().Order());
        Assert.True(used.Count > shapes.Count);          // three houses of one design
        Assert.Equal(3, root.Element("Scene")!.Descendants("TransformGroup").Count(g => g.Attribute("name")!.Value.StartsWith("haus_")));
        var files = root.Element("Files")!.Elements().ToDictionary(f => f.Attribute("fileId")!.Value);
        foreach (var file in files.Values.Where(f => f.Attribute("relativePath") is not null))
            Assert.Contains(town.Textures, t => "textures/" + t.Name == file.Attribute("filename")!.Value);
        var materials = root.Element("Materials")!.Elements().ToDictionary(m => m.Attribute("materialId")!.Value);
        Assert.All(root.Descendants("Shape"), s => Assert.Contains(s.Attribute("materialIds")!.Value, materials.Keys));
        Assert.All(root.Element("Materials")!.Descendants().Attributes("fileId"), a => Assert.Contains(a.Value, files.Keys));
    }

    [Fact]
    public void TheExportWritesEveryFileTheHousesName()
    {
        const string game = @"C:\Farming Simulator 2025";
        var folder = Path.Combine(Path.GetTempPath(), "pdastudio-houses-" + Guid.NewGuid().ToString("N"));
        var network = new I3dAssets.Network(Street, [], Flat()) { Houses = Plots, Designs = [] };
        try
        {
            var notes = I3dAssets.Export(folder, [AssetKind.Houses], game, new MapEdits(), overwrite: false, network);
            Assert.Single(notes);
            var root = XDocument.Load(Path.Combine(folder, "haeuser.i3d")).Root!;
            foreach (var file in root.Element("Files")!.Elements("File"))
            {
                var path = file.Attribute("filename")!.Value;
                if (file.Attribute("relativePath") is not null) Assert.True(File.Exists(Path.Combine(folder, path)), path);
                else if (Directory.Exists(game))
                    Assert.True(File.Exists(Path.Combine(game, path[1..])) || File.Exists(Path.ChangeExtension(Path.Combine(game, path[1..]), ".dds")), path);
            }
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void ASlopingPlotKeepsItsDoorAboveTheGround()
    {
        // the ground rises one metre from south to north over every 10 m
        var slope = new Terrain { Width = 2, Height = 2, Size = 1000, Heights = [0, 0, 100, 100] };
        var stood = HallMod.Settle(Plots, Street, slope, []);
        Assert.All(stood, s => Assert.True(s.Value.At.Y >= slope.At(Plots[s.Key].Centre.X, Plots[s.Key].Centre.Y)));
        var cliff = new Terrain { Width = 2, Height = 2, Size = 1000, Heights = [0, 0, 400, 400] };
        Assert.Empty(HallMod.Settle(Plots, Street, cliff, []));
    }

    [Fact]
    public void EveryStandardHouseIsBuiltAsItIsMeant()
    {
        foreach (var spec in HallMod.StandardHouses)
        {
            var model = HallModel.Build(spec);
            Assert.True(spec.Width == model.Spec.Width && spec.Length == model.Spec.Length, spec.Name);
            Assert.True(model.Windows >= 4, spec.Name);
        }
    }
}
