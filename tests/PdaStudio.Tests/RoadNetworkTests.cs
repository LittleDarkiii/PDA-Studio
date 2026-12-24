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
    public void Roads_are_flat_in_tiles_and_the_lower_rank_ends_at_the_edge()
    {
        var street = Line(RoadKind.Street, new(-300, 0), new(300, 0));
        var track = Line(RoadKind.Track, new(-60, -100), new(60, 100));      // crosses at a slant
        List<Road> roads = [street, track];

        var tracks = RoadNetworkMesh.Build(roads, [], r => r.Kind == RoadKind.Track);
        var points = tracks.SelectMany(t => t.Vertices).Select(v => v.Position).ToList();
        Assert.All(points, p => Assert.True(MathF.Abs(p.Z) > 2.9f, $"Feldweg liegt auf der Straße: {p}"));
        Assert.Contains(points, p => p.Z is > 0 and < 3.1f);      // and reaches its edge, both sides
        Assert.Contains(points, p => p.Z is < 0 and > -3.1f);
        Assert.All(points, p => Assert.Equal(0, p.Y));       // one flat plane

        var streets = RoadNetworkMesh.Build(roads, [], r => r.Kind != RoadKind.Track);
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
        var tiles = RoadNetworkMesh.Build(roads, [], _ => true);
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
        var tiles = RoadNetworkMesh.Build(roads, [], _ => true);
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
        var tiles = RoadNetworkMesh.Build(roads, [], _ => true);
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
        var tiles = RoadNetworkMesh.Build([road], [new Bridge(new(-20, 0), new(20, 0), 0, 0, 8)], _ => true);
        var points = tiles.SelectMany(t => t.Vertices).Select(v => v.Position).ToList();
        Assert.DoesNotContain(points, p => MathF.Abs(p.X) < 19.9f);
        Assert.Contains(points, p => MathF.Abs(p.X) < 20.2f);
    }

    [Fact]
    public void A_bridge_is_flush_with_the_road_closed_and_has_parapets()
    {
        var road = Line(RoadKind.Main, new(-100, 0), new(-30, 0), new(30, 0), new(100, 0));
        var bridge = new Bridge(new(-30, 0), new(30, 0), 0, 0, 8);
        var span = Assert.Single(RoadStructures.Bridges([road], [bridge], Slope()));
        Assert.False(span.Track);
        foreach (var end in new[] { -30f, 30f })
            Assert.All(span.Deck.Where(v => MathF.Abs(v.Position.X - end) < 0.01f), v => Assert.InRange(v.Position.Y - Slope().At(end, 0), 0, 0.25f));
        Assert.All(span.Deck, v => Assert.True(v.Position.Y >= Slope().At(v.Position.X, v.Position.Z) + 0.079f));   // no grass through the deck
        var body = span.Concrete.Vertices;
        Assert.Equal(4.4f, body.Max(v => v.Position.Z), 0.001f);          // the parapet stands outside the road
        Assert.True(body.Max(v => v.Position.Y - Slope().At(Math.Clamp(v.Position.X, -30, 30), 0)) > 0.85f);
        Assert.True(body.Min(v => v.Position.Y) < Slope().At(-30, 0) - 0.5f);
        for (int i = 0; i < span.Concrete.Indices.Count; i += 3)
        {
            var (a, b, c) = (body[span.Concrete.Indices[i]], body[span.Concrete.Indices[i + 1]], body[span.Concrete.Indices[i + 2]]);
            Assert.True(Vector3.Dot(Vector3.Cross(b.Position - a.Position, c.Position - a.Position), a.Normal) >= 0);
        }
    }

    [Fact]
    public void A_field_track_that_folds_back_gives_no_twisted_shard()
    {
        var road = Line(RoadKind.Track, new(0, 0), new(40, 0), new(46, 1), new(42, 0));
        var points = RoadNetworkMesh.Build([road], [], _ => true).SelectMany(t => t.Vertices).Select(v => v.Position).ToList();
        Assert.All(points, p => Assert.InRange(p.X, -0.1f, 42.5f));
        Assert.All(points, p => Assert.InRange(MathF.Abs(p.Z), 0, road.Width / 2 + 0.3f));
    }

    [Fact]
    public void Wheel_ruts_run_straight_through_a_crossing_of_field_tracks_in_one_layer()
    {
        List<Road> roads =
        [
            Line(RoadKind.Track, new(-60, 0), new(-30, 0), new(0, 0), new(30, 0), new(60, 0)),
            Line(RoadKind.Track, new(0, -60), new(0, -30), new(0, 0), new(0, 30), new(0, 60)),
        ];
        var tiles = RoadNetworkMesh.Build(roads, [], _ => true);

        // the area equals the union: nothing lies on anything else
        double area = 0;
        var at = new List<(Vector2 P, float Across)>();
        foreach (var t in tiles)
            for (int i = 0; i < t.Indices.Count; i += 3)
            {
                var v = new[] { t.Vertices[t.Indices[i]], t.Vertices[t.Indices[i + 1]], t.Vertices[t.Indices[i + 2]] };
                area += Vector3.Cross(v[1].Position - v[0].Position, v[2].Position - v[0].Position).Length() / 2;
                at.Add((new Vector2(v.Average(c => c.Position.X), v.Average(c => c.Position.Z)), v.Average(c => c.Across)));
            }
        Assert.InRange(area, 930, 1010);        // two strips of 120 x 4 m, the crossing once, four corners

        // in both wheel tracks of both roads, in the middle of the crossing, the rut continues
        float rut = roads[0].Width * 0.3f;
        foreach (var spot in new Vector2[] { new(0, rut), new(0, -rut), new(rut, 0), new(-rut, 0) })
            Assert.Contains(at, a => Vector2.Distance(a.P, spot) < 0.7f && MathF.Abs(MathF.Abs(a.Across) - rut) < 0.6f);
    }

    [Fact]
    public void A_branch_leaves_no_bump_on_the_far_side_of_the_road_it_ends_on()
    {
        List<Road> roads =
        [
            Line(RoadKind.Track, new(-60, 0), new(-30, 0), new(0, 0), new(30, 0), new(60, 0)),
            Line(RoadKind.Track, new(0, 0), new(20, 20), new(40, 40)),
        ];
        var points = RoadNetworkMesh.Build(roads, [], _ => true).SelectMany(t => t.Vertices).Select(v => v.Position).ToList();
        Assert.All(points, p => Assert.True(p.Z >= -roads[0].Width / 2 - 0.15f, $"bump {p.X} {p.Z}"));
    }

    [Fact]
    public void Bridges_are_a_file_of_their_own_with_the_collision_of_the_games_roads()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 11 });
        var network = new I3dAssets.Network(plan.Roads, plan.Bridges, MapGenerator.ToModel(plan).Terrain!);
        const string game = @"C:\Farming Simulator 2025";
        if (!Directory.Exists(Path.Combine(game, "data"))) return;      // needs the game
        var folder = Directory.CreateTempSubdirectory("pdabridge").FullName;
        try
        {
            I3dAssets.Export(folder, [AssetKind.Bridge], game, new MapEdits(), overwrite: false, network);
            foreach (var kind in new[] { AssetKind.Bridge })
            {
                var root = XDocument.Load(Path.Combine(folder, I3dAssets.FileName(kind, network: true))).Root!;
                var files = root.Element("Files")!.Elements("File").Select(f => (string)f.Attribute("fileId")!).ToList();
                Assert.Equal(files.Count, files.Distinct().Count());
                Assert.All(root.Element("Materials")!.Descendants().Attributes().Where(a => a.Name.LocalName is "fileId" or "customShaderId"),
                    a => Assert.Contains(a.Value, files));
                var solid = root.Element("Scene")!.Descendants("Shape").Where(s => !((string)s.Attribute("name")!).EndsWith("_belag")).ToList();
                Assert.NotEmpty(solid);
                Assert.All(solid, s => Assert.Equal(("true", "0x601c", "0xfffffbff"),
                    ((string)s.Attribute("static")!, (string)s.Attribute("collisionFilterGroup")!, (string)s.Attribute("collisionFilterMask")!)));
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Trees_lamps_and_shrines_are_references_to_models_of_the_game_beside_the_roads()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 11 });
        var network = new I3dAssets.Network(plan.Roads, plan.Bridges, MapGenerator.ToModel(plan).Terrain!)
            { Trees = plan.Trees, Villages = plan.Villages, Houses = plan.Houses };
        const string game = @"C:\Farming Simulator 2025";
        if (!Directory.Exists(Path.Combine(game, "data"))) return;      // needs the game
        var folder = Directory.CreateTempSubdirectory("pdascenery").FullName;
        try
        {
            AssetKind[] kinds = [AssetKind.Trees, AssetKind.Lamps, AssetKind.Shrines];
            var notes = I3dAssets.Export(folder, kinds, game, new MapEdits(), overwrite: false, network);
            Assert.Equal(3, notes.Count);
            foreach (var kind in kinds)
            {
                var root = XDocument.Load(Path.Combine(folder, I3dAssets.FileName(kind, network: true))).Root!;
                var files = root.Element("Files")!.Elements("File").ToDictionary(f => (string)f.Attribute("fileId")!, f => (string)f.Attribute("filename")!);
                Assert.All(files.Values, f => Assert.True(f.StartsWith("$data/") && File.Exists(Path.Combine(game, f[1..])), f));
                var nodes = root.Descendants("ReferenceNode").ToList();
                Assert.NotEmpty(nodes);
                Assert.All(nodes, n => Assert.Contains((string)n.Attribute("referenceId")!, files.Keys));
                var ids = root.Element("Scene")!.Descendants().Select(n => (string)n.Attribute("nodeId")!).ToList();
                Assert.Equal(ids.Count, ids.Distinct().Count());
                foreach (var n in nodes)
                {
                    var at = ((string)n.Attribute("translation")!).Split(' ').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    var p = new Vector2(at[0], at[2]);
                    Assert.Equal(network.Terrain.At(p.X, p.Y), at[1], 0.01f);
                    Assert.DoesNotContain(plan.Roads, r => r.Points.Zip(r.Points.Skip(1)).Any(s =>
                        Vector2.Distance(p, s.First + (s.Second - s.First) * Math.Clamp(Vector2.Dot(p - s.First, s.Second - s.First)
                            / MathF.Max((s.Second - s.First).LengthSquared(), 1e-6f), 0, 1)) < r.Width / 2 - 0.01f));
                }
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_preview_counts_each_kind_and_an_export_keeps_what_did_not_change()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 11 });
        var network = new I3dAssets.Network(plan.Roads, plan.Bridges, MapGenerator.ToModel(plan).Terrain!)
            { Trees = plan.Trees, Villages = plan.Villages, Houses = plan.Houses };
        var result = AssetPreview.Draw(network, [AssetKind.Track, AssetKind.Trees], 256);
        Assert.Equal([AssetKind.Track, AssetKind.Trees], result.Lines.Select(l => l.Kind));
        Assert.All(result.Lines, l => Assert.True(l.Any));
        Assert.NotEmpty(result.Png);

        var folder = Directory.CreateTempSubdirectory("pdakeep").FullName;
        try
        {
            string file = Path.Combine(folder, "a.i3d"), other = Path.Combine(folder, "b.i3d");
            var first = new I3dAssets.Prepared([(file, [1, 2]), (other, [3])], []);
            Assert.Empty(first.Replaced);
            Assert.Equal(0, first.Write());
            var second = new I3dAssets.Prepared([(file, [1, 2]), (other, [4])], []);
            Assert.Equal([other], second.Replaced);
            Assert.Equal(1, second.Write());
            Assert.Equal([4], File.ReadAllBytes(other));
        }
        finally { Directory.Delete(folder, true); }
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
