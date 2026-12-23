using System.Numerics;
using System.Buffers.Binary;
using System.IO.Compression;
using PdaStudio.Generator;
using Xunit;

public class GeneratorTests
{
    private static GeneratorSettings Small(ulong seed, Landscape landscape, Waters waters) =>
        new() { Seed = seed, Size = 1024, Landscape = landscape, Waters = waters };

    [Fact]
    public void Same_seed_same_map_other_seed_other_map()
    {
        var a = MapGenerator.Generate(Small(7, Landscape.Huegel, Waters.FluesseUndSeen));
        var b = MapGenerator.Generate(Small(7, Landscape.Huegel, Waters.FluesseUndSeen));
        var c = MapGenerator.Generate(Small(8, Landscape.Huegel, Waters.FluesseUndSeen));
        Assert.Equal(a.Heights.H, b.Heights.H);
        Assert.NotEqual(a.Heights.H, c.Heights.H);
    }

    [Fact]
    public void Every_landscape_and_water_type_makes_sense_over_several_seeds()
    {
        var faults = new List<string>();
        foreach (var landscape in Enum.GetValues<Landscape>())
            foreach (var waters in Enum.GetValues<Waters>())
                for (ulong seed = 1; seed <= 3; seed++)
                {
                    var plan = MapGenerator.Generate(Small(seed, landscape, waters));
                    faults.AddRange(TerrainChecks.Run(plan).Problems.Select(p => $"{landscape}/{waters}/{seed}: {p}"));
                    if (waters == Waters.Keine && (plan.Rivers.Count > 0 || plan.Lakes.Count > 0)) faults.Add($"{landscape}/{seed}: Wasser trotz 'Keine'");
                    if (waters is Waters.Fluss or Waters.Flusssystem or Waters.FluesseUndSeen && !plan.Rivers.Any(r => r.Main)) faults.Add($"{landscape}/{waters}/{seed}: kein Fluss");
                    if (waters is Waters.EinSee or Waters.Seen && plan.Lakes.Count == 0) faults.Add($"{landscape}/{waters}/{seed}: kein See");
                }
        Assert.True(faults.Count == 0, $"{faults.Count} Fehler:\n" + string.Join("\n", faults.Take(30)));
    }

    [Fact]
    public void A_normal_map_has_villages_streets_tracks_and_houses()
    {
        foreach (ulong seed in new ulong[] { 1, 2, 3 })
        {
            var plan = MapGenerator.Generate(new GeneratorSettings { Seed = seed });
            Assert.Empty(TerrainChecks.Run(plan).Problems);
            Assert.InRange(plan.Villages.Count, 2, 4);
            Assert.True(plan.Roads.Count(r => r.Kind == RoadKind.Track) >= 3, $"Seed {seed}: zu wenige Feldwege");
            Assert.Contains(plan.Roads, r => r.Kind == RoadKind.Street);
            Assert.True(plan.Houses.Count >= 20, $"Seed {seed}: nur {plan.Houses.Count} Häuser");
        }
    }

    [Fact]
    public void No_map_has_more_fields_than_the_game_knows()
    {
        // small fields on a large flat map give the most fields
        var plan = MapGenerator.Generate(new GeneratorSettings
        {
            Seed = 1, Size = 4096, Landscape = Landscape.Norddeutschland, Agriculture = Agriculture.Wenig,
        });
        Assert.InRange(plan.Fields.Count + plan.Woods.Count, 150, 250);
        Assert.Equal(Enumerable.Range(1, plan.Fields.Count), plan.Fields.Select(f => f.Number));
        Assert.Empty(TerrainChecks.Run(plan).Problems);
    }

    [Fact]
    public void Towns_have_streets_buildings_and_a_square()
    {
        foreach (var (settlements, seed) in new[] { (Settlements.Kleinstadt, 1ul), (Settlements.Stadt, 1ul), (Settlements.Stadt, 2ul) })
        {
            var plan = MapGenerator.Generate(new GeneratorSettings { Seed = seed, Settlements = settlements, Landscape = Landscape.Norddeutschland });
            Assert.Empty(TerrainChecks.Run(plan).Problems);
            var town = plan.Villages[0];
            Assert.NotEqual(PlaceType.Dorf, town.Type);
            int houses = plan.Houses.Count(h => Vector2.Distance(h.Centre, town.Centre) < town.Radius);
            Assert.True(houses >= (settlements == Settlements.Stadt ? 250 : 90), $"{settlements} {seed}: nur {houses} Häuser");
            Assert.Contains(plan.Sites, s => s.Kind == SiteKind.Square);
            Assert.Contains(plan.Sites, s => s.Kind == SiteKind.Church);
        }
    }

    [Fact]
    public void A_denser_road_net_has_more_road_and_stays_sound()
    {
        var faults = new List<string>();
        foreach (var (size, landscape) in new[] { (2048, Landscape.Norddeutschland), (2048, Landscape.Huegel), (2048, Landscape.Alpen) })
            foreach (ulong seed in new ulong[] { 1, 2, 3 })
            {
                var lengths = new Dictionary<RoadNet, float>();
                foreach (var net in new[] { RoadNet.Sparsam, RoadNet.Normal, RoadNet.Dicht })
                {
                    var plan = MapGenerator.Generate(new GeneratorSettings { Seed = seed, Size = size, Landscape = landscape, Roads = net });
                    faults.AddRange(TerrainChecks.Run(plan).Problems.Select(p => $"{size}/{landscape}/{seed}/{net}: {p}"));
                    lengths[net] = plan.Roads.Where(r => r.Kind == RoadKind.Main).Sum(r => Enumerable.Range(1, r.Points.Length - 1).Sum(i => Vector2.Distance(r.Points[i - 1], r.Points[i])));
                }
                if (!(lengths[RoadNet.Sparsam] < lengths[RoadNet.Normal] && lengths[RoadNet.Normal] < lengths[RoadNet.Dicht]))
                    faults.Add($"{size}/{landscape}/{seed}: {lengths[RoadNet.Sparsam]:0} / {lengths[RoadNet.Normal]:0} / {lengths[RoadNet.Dicht]:0} m");
            }
        Assert.True(faults.Count == 0, $"{faults.Count} Fehler:\n" + string.Join("\n", faults.Take(40)));
    }

    [Fact]
    public void The_chosen_numbers_of_places_and_farms_are_kept()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Seed = 1, Places = 4, Farms = 5 });
        Assert.Equal(4, plan.Villages.Count);
        Assert.Equal(5, plan.Sites.Count(s => s.Kind == SiteKind.Farm));
    }

    [Fact]
    public void A_kept_map_comes_back_with_its_settings_and_can_be_removed()
    {
        var root = Path.Combine(Path.GetTempPath(), "pda-bibliothek-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new MapLibrary(root);
            var settings = new GeneratorSettings { Seed = 77, Size = 4096, Landscape = Landscape.Alpen, Agriculture = Agriculture.Viel };
            var saved = library.Save(settings, "agrar", "2 Dörfer", [1, 2, 3]);
            library.Save(settings, "agrar", "2 Dörfer", [1, 2, 3]);     // the same map again is one entry
            var found = Assert.Single(library.List());
            Assert.Equal(settings, found.Settings);
            Assert.Equal(saved.Folder, found.Folder);

            // a file of the user in that folder stays
            File.WriteAllText(Path.Combine(found.Folder, "notiz.txt"), "meins");
            library.Remove(found);
            Assert.Empty(library.List());
            Assert.True(File.Exists(Path.Combine(found.Folder, "notiz.txt")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Height_model_is_a_16_bit_png_of_size_plus_one()
    {
        var plan = MapGenerator.Generate(Small(3, Landscape.Alpen, Waters.Keine));
        var png = HeightModel.Png(plan.Heights);
        Assert.Equal(1025, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal((16, 0), (png[24], png[25]));
        int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        using var zlib = new ZLibStream(new MemoryStream(png, 41, length), CompressionMode.Decompress);
        var row = new byte[1 + 1025 * 2];
        zlib.ReadExactly(row);
        Assert.Equal(plan.Heights[10, 0], BinaryPrimitives.ReadUInt16BigEndian(row.AsSpan(1 + 20)) / 65535f * 255, 0.01f);
    }

    [Fact]
    public void The_backdrop_surrounds_the_map_and_meets_its_edge()
    {
        var plan = MapGenerator.Generate(Small(1, Landscape.Huegel, Waters.Fluss));
        var folder = Directory.CreateTempSubdirectory("pda").FullName;
        try
        {
            PdaStudio.Render.Backdrop.Write(plan, folder);
            var xml = System.Xml.Linq.XDocument.Load(Path.Combine(folder, "hintergrund.i3d"));
            var shapes = xml.Root!.Element("Shapes")!.Elements("IndexedTriangleSet").ToList();
            Assert.Equal(shapes.Count, xml.Descendants("Shape").Count());
            // scenery must stay cheap for the game
            Assert.InRange(xml.Descendants("t").Count(), 1, 35_000);
            float half = plan.Settings.Size / 2f;
            foreach (var shape in shapes)
            {
                int count = (int)shape.Element("Vertices")!.Attribute("count")!;
                Assert.Equal(count, shape.Element("Vertices")!.Elements("v").Count());
                Assert.All(shape.Descendants("t"), t => Assert.All(t.Attribute("vi")!.Value.Split(' '), i => Assert.InRange(int.Parse(i), 0, count - 1)));
            }
            var ground = shapes[0].Element("Vertices")!.Elements("v")
                .Select(v => v.Attribute("p")!.Value.Split(' ').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
            // nothing inside the map, and along its edge the heights of the map (or the skirt below)
            Assert.DoesNotContain(ground, p => Math.Max(Math.Abs(p[0]), Math.Abs(p[2])) < half - 0.1f);
            var edge = ground.Where(p => Math.Abs(Math.Max(Math.Abs(p[0]), Math.Abs(p[2])) - half) < 0.1f).ToList();
            Assert.NotEmpty(edge);
            // the ground faces up, or the game would not draw it from above (the skirt has no area seen from above)
            Assert.All(shapes[0].Descendants("t"), t =>
            {
                var c = t.Attribute("vi")!.Value.Split(' ').Select(i => ground[int.Parse(i)]).ToArray();
                float up = (c[1][2] - c[0][2]) * (c[2][0] - c[0][0]) - (c[1][0] - c[0][0]) * (c[2][2] - c[0][2]);
                Assert.True(up >= -0.01f);
            });
            Assert.All(edge, p =>
            {
                float height = plan.Heights.At(new Vector2(p[0], p[2]));
                Assert.True(Math.Abs(p[1] - height) < 0.05f || Math.Abs(p[1] - (height - 12)) < 0.05f);
            });
            Assert.True(File.Exists(Path.Combine(folder, "hintergrund.png")));
        }
        finally { Directory.Delete(folder, true); }
    }
}

