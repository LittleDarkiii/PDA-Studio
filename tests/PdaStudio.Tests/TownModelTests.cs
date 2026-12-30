using System.Numerics;
using System.Xml.Linq;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

public class TownModelTests
{
    private static Terrain Flat() => MapGenerator.ToModel(MapGenerator.Generate(new GeneratorSettings { Seed = 1, Blank = true })).Terrain!;

    private static Road Street(Sidewalk walk, params Vector2[] points) => new(RoadKind.Street, points) { Sidewalk = walk };

    [Fact]
    public void A_pavement_lies_on_the_named_side_only_and_stays_off_the_road()
    {
        var shapes = Sidewalks.Build([Street(Sidewalk.Left, new(-50, 0), new(50, 0))], [], Flat());
        var tops = shapes.SelectMany(s => s.Vertices).Where(v => v.Normal == Vector3.UnitY).Select(v => v.P).ToList();
        Assert.Contains(shapes, s => s.Kerb);
        Assert.Contains(shapes, s => !s.Kerb);
        // heading east, left is north, which is towards negative Z
        Assert.All(tops, p => Assert.InRange(p.Z, -5.05f, -2.85f));
        Assert.All(tops, p => Assert.InRange(p.X, -50.6f, 50.6f));
    }

    [Fact]
    public void A_road_coming_in_leaves_a_gap_and_the_corners_are_filled()
    {
        var roads = new[] { Street(Sidewalk.Both, new(-50, 0), new(50, 0)), Street(Sidewalk.Both, new(0, 0), new(0, 50)) };
        var tops = Sidewalks.Build(roads, [], Flat()).SelectMany(s => s.Vertices).Where(v => v.Normal == Vector3.UnitY).Select(v => v.P).ToList();
        // nothing across the mouth of the side road or on either carriageway
        Assert.DoesNotContain(tops, p => MathF.Abs(p.X) < 2.9f && p.Z is > -2.9f and < 45);
        Assert.DoesNotContain(tops, p => MathF.Abs(p.Z) < 2.9f);
        // and the corner between them is there
        Assert.Contains(tops, p => p.X is > 3 and < 8 && p.Z is > 3 and < 8);
    }

    [Fact]
    public void Houses_stand_closed_on_the_ground_with_faces_outwards()
    {
        var house = new House(new(10, 20), Vector2.Normalize(new(2, 1)), 12, 8, 7);
        var model = HouseModels.Build([house], Flat()).Single();
        var middle = model.Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + v.P) / model.Vertices.Count;
        for (int i = 0; i < model.Indices.Count; i += 3)
        {
            var (a, b, c) = (model.Vertices[model.Indices[i]], model.Vertices[model.Indices[i + 1]], model.Vertices[model.Indices[i + 2]]);
            var face = Vector3.Cross(b.P - a.P, c.P - a.P);
            Assert.True(Vector3.Dot(face, a.Normal) > 0);
            Assert.True(Vector3.Dot(a.Normal, (a.P + b.P + c.P) / 3 - middle) > 0);
        }
        Assert.True(model.Indices.Count / 3 >= 14);
    }

    [Fact]
    public void Gravelled_tracks_get_stones_and_the_export_holds_pavements_and_houses()
    {
        var game = @"C:\Farming Simulator 2025";
        if (!File.Exists(Path.Combine(game, "data", "maps", "mapEU", "mapEU.i3d"))) return;
        var roads = new[]
        {
            Street(Sidewalk.Both, new(-80, 0), new(80, 0)),
            new Road(RoadKind.Track, [new(-80, 60), new(80, 60)]) { Gravel = true },
            new Road(RoadKind.Track, [new(-80, -60), new(80, -60)]),
        };
        var network = new I3dAssets.Network(roads, [], Flat()) { Houses = [new House(new(0, 20), Vector2.UnitX, 10, 8, 7)] };
        var folder = Path.Combine(Path.GetTempPath(), "pdastudio-town-" + Guid.NewGuid().ToString("N"));
        try
        {
            I3dAssets.Export(folder, [AssetKind.Track, AssetKind.Sidewalks, AssetKind.Houses], game, new MapEdits(), overwrite: false, network);
            var tracks = XDocument.Load(Path.Combine(folder, "strassennetz_feldwege.i3d")).Root!;
            var names = tracks.Descendants("Shape").Select(s => (string)s.Attribute("name")!).ToList();
            Assert.Contains(names, n => n.StartsWith("kies"));
            Assert.Contains(names, n => !n.StartsWith("kies"));
            foreach (var file in Directory.GetFiles(folder, "*.i3d"))
            {
                var root = XDocument.Load(file).Root!;
                // every texture of the game that is named is there, as .png or as the .dds beside it
                foreach (var path in root.Element("Files")!.Elements("File").Select(f => (string)f.Attribute("filename")!).Where(p => p.StartsWith("$data") && p.EndsWith(".png")))
                    Assert.True(File.Exists(Path.Combine(game, path[1..])) || File.Exists(Path.ChangeExtension(Path.Combine(game, path[1..]), ".dds")), path);
                Assert.Equal(root.Element("Shapes")!.Elements().Count(), root.Element("Scene")!.Descendants("Shape").Count());
            }
            Assert.True(File.Exists(Path.Combine(folder, "textures", HouseModels.Texture)));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void Every_tree_that_can_be_placed_is_a_model_of_the_game()
    {
        var game = @"C:\Farming Simulator 2025";
        if (!Directory.Exists(Path.Combine(game, "data", "maps", "trees"))) return;
        var spots = Enumerable.Range(0, 4000).Select(i => new Vector2(i % 80 * 9 - 360, i / 80 * 9 - 220)).ToList();
        var placed = Scenery.Vegetation(new I3dAssets.Network([], [], Flat()) { Trees = spots });
        Assert.All(placed.Select(p => p.Model).Distinct(), m => Assert.True(File.Exists(Path.Combine(game, m)), m));
        Assert.True(placed.Select(p => p.Model).Distinct().Count() >= 20);
        Assert.Contains(placed, p => p.Model.Contains("pinus"));
    }
}
