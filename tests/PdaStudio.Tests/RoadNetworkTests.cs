using System.Numerics;
using System.Xml.Linq;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

public class RoadNetworkTests
{
    /// <summary>Ground that rises to the east.</summary>
    private static Terrain Slope()
    {
        const int n = 513;
        var heights = new float[n * n];
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++) heights[z * n + x] = x * 0.05f;
        return new Terrain { Width = n, Height = n, Heights = heights, Size = 1024 };
    }

    private static Road Line(RoadKind kind, params Vector2[] points) => new(kind, points);

    [Fact]
    public void Roads_lie_on_the_ground_in_tiles_and_the_lower_rank_ends_at_the_edge()
    {
        var terrain = Slope();
        var street = Line(RoadKind.Street, new(-300, 0), new(300, 0));
        var track = Line(RoadKind.Track, new(-60, -100), new(60, 100));      // crosses at a slant
        List<Road> roads = [street, track];

        var tracks = RoadNetworkMesh.Build(roads, [], terrain, r => r.Kind == RoadKind.Track);
        var points = tracks.SelectMany(t => t.Vertices).Select(v => v.Position).ToList();
        Assert.All(points, p => Assert.True(MathF.Abs(p.Z) > 2.9f, $"Feldweg liegt auf der Straße: {p}"));
        Assert.Contains(points, p => p.Z is > 0 and < 3.1f);      // and reaches its edge, both sides
        Assert.Contains(points, p => p.Z is < 0 and > -3.1f);
        Assert.All(points, p => Assert.Equal(terrain.At(p.X, p.Z), p.Y, 0.001f));

        var streets = RoadNetworkMesh.Build(roads, [], terrain, r => r.Kind != RoadKind.Track);
        Assert.True(streets.Count >= 2);      // 600 m need more than one tile of 256 m
        double area = 0;
        foreach (var tile in streets)
            for (int i = 0; i < tile.Indices.Count; i += 3)
            {
                var (a, b, c) = (tile.Vertices[tile.Indices[i]].Position, tile.Vertices[tile.Indices[i + 1]].Position, tile.Vertices[tile.Indices[i + 2]].Position);
                var normal = Vector3.Cross(b - a, c - a);
                Assert.True(normal.Y > 0);
                area += normal.Y / 2;
            }
        Assert.Equal(600 * 6, area, 1.0);      // the higher rank stays whole
    }

    [Fact]
    public void Roads_ending_in_one_spot_leave_no_notch_at_the_outer_corner()
    {
        List<Road> roads = [Line(RoadKind.Street, new(0, 0), new(100, 0)), Line(RoadKind.Track, new(0, 0), new(0, 100))];
        var tiles = RoadNetworkMesh.Build(roads, [], Slope(), _ => true);
        // the outer corner of the bend, just inside both edges
        var corner = new Vector2(-1.5f, -2.5f);
        Assert.Contains(tiles.SelectMany(t => Enumerable.Range(0, t.Indices.Count / 3).Select(i => (
            A: t.Vertices[t.Indices[i * 3]].Position, B: t.Vertices[t.Indices[i * 3 + 1]].Position, C: t.Vertices[t.Indices[i * 3 + 2]].Position))),
            t => Inside(corner, t.A, t.B, t.C));

        static bool Inside(Vector2 p, Vector3 a, Vector3 b, Vector3 c)
        {
            float Side(Vector3 from, Vector3 to) => (to.X - from.X) * (p.Y - from.Z) - (to.Z - from.Z) * (p.X - from.X);
            float x = Side(a, b), y = Side(b, c), z = Side(c, a);
            return x >= 0 && y >= 0 && z >= 0 || x <= 0 && y <= 0 && z <= 0;
        }
    }

    [Fact]
    public void Two_pieces_that_meet_at_a_gentle_angle_become_one_road()
    {
        List<Road> roads = [Line(RoadKind.Main, new(0, 0), new(20, 0), new(40, 0)), Line(RoadKind.Main, new(0, 0), new(-14, 14), new(-28, 28))];
        var tiles = RoadNetworkMesh.Build(roads, [], Slope(), _ => true);
        var along = tiles.SelectMany(t => t.Vertices).Select(v => v.Along).ToList();
        Assert.True(along.Max() > 58, "Die Strecke läuft durch: 40 m und 39,6 m in einem Stück");
    }

    private static IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> Triangles(List<RoadNetworkMesh.Tile> tiles) =>
        tiles.SelectMany(t => Enumerable.Range(0, t.Indices.Count / 3).Select(i =>
            (t.Vertices[t.Indices[i * 3]].Position, t.Vertices[t.Indices[i * 3 + 1]].Position, t.Vertices[t.Indices[i * 3 + 2]].Position)));

    [Fact]
    public void A_side_road_joins_in_one_surface_with_rounded_corners_and_without_a_stub()
    {
        // the side road runs 4 m past the through road
        List<Road> roads = [Line(RoadKind.Street, new(-60, 0), new(0, 0), new(60, 0)), Line(RoadKind.Street, new(0, 60), new(0, 20), new(0, -4))];
        var tiles = RoadNetworkMesh.Build(roads, [], Slope(), _ => true);
        var points = tiles.SelectMany(t => t.Vertices).ToList();
        Assert.DoesNotContain(points, p => p.Position.Z < -3.05f);

        // the corner between the two edges is filled
        double filled = Triangles(tiles).Sum(t => Vector3.Cross(t.B - t.A, t.C - t.A).Y / 2);
        Assert.InRange(filled, 120 * 6 + 57 * 6 + 3, 120 * 6 + 57 * 6 + 30);
        // and the edge of the through road does not run across the mouth: there the surface is inside
        Assert.All(points.Where(p => Vector2.Distance(new(p.Position.X, p.Position.Z), new(0, 3)) < 1.2f),
            p => Assert.True(MathF.Abs(p.Across) < 2.5f, $"Rand quer über der Einmündung: {p}"));
    }

    [Fact]
    public void No_surface_is_laid_under_a_bridge()
    {
        var road = Line(RoadKind.Main, new(-100, 0), new(100, 0));
        var tiles = RoadNetworkMesh.Build([road], [new Bridge(new(-20, 0), new(20, 0), 0, 0, 8)], Slope(), _ => true);
        var points = tiles.SelectMany(t => t.Vertices).Select(v => v.Position).ToList();
        Assert.DoesNotContain(points, p => MathF.Abs(p.X) < 19.9f);
        Assert.Contains(points, p => MathF.Abs(p.X) < 20.2f);
    }

    [Fact]
    public void A_generated_map_gives_a_network_file_with_sound_tiles()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 11 });
        var model = MapGenerator.ToModel(plan);
        var network = new I3dAssets.Network(plan.Roads, plan.Bridges, model.Terrain!);
        const string game = @"C:\Farming Simulator 2025";
        if (!Directory.Exists(Path.Combine(game, "data"))) return;      // needs the game
        var folder = Directory.CreateTempSubdirectory("pdanet").FullName;
        try
        {
            I3dAssets.Export(folder, [AssetKind.Road, AssetKind.Track], game, new MapEdits(), overwrite: false, network);
            foreach (var kind in new[] { AssetKind.Road, AssetKind.Track })
            {
                var root = XDocument.Load(Path.Combine(folder, I3dAssets.FileName(kind, network: true))).Root!;
                var sets = root.Element("Shapes")!.Elements("IndexedTriangleSet").ToList();
                var shapes = root.Element("Scene")!.Descendants("Shape").ToList();
                Assert.True(sets.Count > 4);
                Assert.Equal(sets.Select(s => (string)s.Attribute("shapeId")!), shapes.Select(s => (string)s.Attribute("shapeId")!));
                Assert.Equal(shapes.Count, shapes.Select(s => (string)s.Attribute("name")!).Distinct().Count());
                foreach (var set in sets)
                {
                    int count = (int)set.Element("Vertices")!.Attribute("count")!;
                    Assert.All(set.Element("Triangles")!.Elements("t").SelectMany(t => ((string)t.Attribute("vi")!).Split(' ')), i => Assert.InRange(int.Parse(i), 0, count - 1));
                }
            }
            Assert.Throws<IOException>(() => I3dAssets.Export(folder, [AssetKind.Road], game, new MapEdits(), overwrite: false, network));
        }
        finally { Directory.Delete(folder, true); }
    }
}
