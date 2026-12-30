using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using System.Xml.Schema;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class HallTests
{
    private static readonly HallSpec[] All =
    [
        new HallSpec(),
        new HallSpec { Width = 8, Length = 8, Eaves = 3, FrontGates = 0 },
        new HallSpec { Width = 30, Length = 50, Eaves = 8, Pitch = 30, Roof = HallRoof.Mono, FrontGates = 3, SideGates = 5, GateWidth = 8, GateHeight = 9 },
        new HallSpec { Width = 8, Length = 50, FrontGates = 3, SideGates = 5, GateWidth = 8, Name = "Müller's <Halle> & Co" },
        new HallSpec { Use = HallUse.Chickens, Width = 10, Length = 14, FrontGates = 0 },
        new HallSpec { Use = HallUse.Chickens, Width = 8, Length = 8, Eaves = 3 },
        new HallSpec { Use = HallUse.Chickens, Width = 10, Length = 14, Run = false },
        new HallSpec { Use = HallUse.Sheep },
        new HallSpec { Use = HallUse.Pigs },
        new HallSpec { Use = HallUse.Cows },
        new HallSpec { Use = HallUse.Cows, Width = 8, Length = 8, Eaves = 3, Annex = 3 },
        new HallSpec { Use = HallUse.Pigs, Width = 8, Length = 8, Eaves = 3, Annex = 3 },
        new HallSpec { Use = HallUse.Sheep, Width = 8, Length = 8, Eaves = 3, Annex = 3 },
        new HallSpec { Use = HallUse.House, Deco = true, Width = 9, Length = 11, Pitch = 38, FrontWindows = 2, BackWindows = 2, LeftWindows = 2, RightWindows = 2, Sill = 0.9f },
        new HallSpec { Use = HallUse.House, Deco = true, Width = 9, Length = 11, Pitch = 38, FrontWindows = 2, BackWindows = 2, LeftWindows = 2, RightWindows = 2, Sill = 0.9f,
            Storeys = 2, Shutters = true, Canopy = true, Dormers = 2, Garage = true },
        new HallSpec { Use = HallUse.House, Roof = HallRoof.Hip, Width = 12, Length = 8, Pitch = 45, FrontWindows = 2, RightWindows = 3, Sill = 0.9f, Shutters = true, Canopy = true, Dormers = 3, Garage = true },
        new HallSpec { Use = HallUse.House, Deco = true, Roof = HallRoof.Hip, Width = 6, Length = 6, Pitch = 20, Dormers = 3 },
        new HallSpec { Use = HallUse.House, Deco = true, SideDoor = true, Width = 9, Length = 13, Pitch = 38, FrontWindows = 2, BackWindows = 2, LeftWindows = 4, RightWindows = 3, Sill = 0.9f,
            Shutters = true, Canopy = true, Dormers = 2, Garage = true },
        new HallSpec { Use = HallUse.House, SideDoor = true, Roof = HallRoof.Hip, Width = 9, Length = 12, Pitch = 45, FrontWindows = 2, LeftWindows = 4, Sill = 0.9f, Canopy = true, Garage = true },
    ];

    public static IEnumerable<object[]> Specs => All.Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(Specs))]
    public void TrianglesHaveAreaAndLookWhereTheirNormalPoints(HallSpec spec)
    {
        var model = HallModel.Build(spec);
        foreach (var mesh in new[] { model.Paint, model.Concrete, model.Inside, model.RoofSolid, model.Marking, model.Straw, model.Facade, model.Tiles, model.Wood })
            for (int i = 0; i < mesh.Indices.Count; i += 3)
            {
                var (a, b, c) = (mesh.Vertices[mesh.Indices[i]], mesh.Vertices[mesh.Indices[i + 1]], mesh.Vertices[mesh.Indices[i + 2]]);
                var cross = Vector3.Cross(b.P - a.P, c.P - a.P);
                Assert.True(cross.Length() > 1e-6f);
                Assert.True(Vector3.Dot(cross, a.Normal) > 0);
            }
    }

    [Theory]
    [MemberData(nameof(Specs))]
    public void NothingSolidStandsInAGate(HallSpec spec)
    {
        var model = HallModel.Build(spec);
        // a closed house has nothing that opens
        Assert.Equal(model.Spec.Closed ? 0 : model.FrontGates + model.SideGates + model.Spec.Doors + (model.Spec.Stable || model.Spec.House && model.Spec.Garage ? 1 : 0), model.Openings.Count);
        foreach (var gate in model.Openings)
        foreach (var box in model.Solids)
            Assert.False(gate.Min.X < box.Max.X && box.Min.X < gate.Max.X && gate.Min.Y < box.Max.Y && box.Min.Y < gate.Max.Y
                         && gate.Min.Z < box.Max.Z && box.Min.Z < gate.Max.Z, $"{box} in {gate}");
    }

    [Theory]
    [MemberData(nameof(Specs))]
    public void TheModHoldsWhatItNamesAndEveryMappingFindsItsNode(HallSpec spec)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        try
        {
            HallMod.Write(spec, path);
            using var zip = ZipFile.OpenRead(path);
            XDocument Xml(string name)
            {
                using var stream = zip.GetEntry(name)!.Open();
                return XDocument.Load(stream);
            }
            var placeable = Xml("hall.xml").Root!;
            var i3d = Xml("hall.i3d").Root!;
            var desc = Xml("modDesc.xml").Root!;
            foreach (var named in new[] { "iconFilename" }.Select(n => desc.Element(n)!.Value)
                         .Append(desc.Element("storeItems")!.Element("storeItem")!.Attribute("xmlFilename")!.Value)
                         .Append(placeable.Element("base")!.Element("filename")!.Value)
                         .Append(placeable.Element("storeData")!.Element("image")!.Value)
                         .Concat(i3d.Element("Files")!.Elements("File").Select(f => f.Attribute("filename")!.Value).Where(f => !f.StartsWith('$'))))
                Assert.NotNull(zip.GetEntry(named));

            var scene = i3d.Element("Scene")!.Elements().Single();
            // the game builds collision only from shapes marked for it
            foreach (var shape in scene.Descendants("Shape"))
            {
                var set = i3d.Element("Shapes")!.Elements().Single(s => s.Attribute("shapeId")!.Value == shape.Attribute("shapeId")!.Value);
                // the ground of a coop is no collision, but the game has to read it to work out the chickens' ways
                Assert.Equal(shape.Attribute("collisionFilterGroup") is not null || shape.Attribute("name")!.Value == "navigationMeshShape",
                    set.Attribute("meshUsage")?.Value == "256");
                Assert.Equal(shape.Attribute("collisionFilterGroup") is not null, (shape.Attribute("static") ?? shape.Attribute("kinematic")) is not null);
            }
            var mapped = new HashSet<string>();
            foreach (var mapping in placeable.Element("i3dMappings")!.Elements())
            {
                var parts = mapping.Attribute("node")!.Value.Split('>');
                var node = parts[1].Split('|').Aggregate(scene, (at, i) => at.Elements().ElementAt(int.Parse(i)));
                Assert.Equal(mapping.Attribute("id")!.Value, node.Attribute("name")!.Value);
                mapped.Add(node.Attribute("name")!.Value);
            }
            foreach (var used in placeable.Descendants().Attributes().Where(a => a.Name.LocalName.EndsWith("Node")
                         || a.Name.LocalName == "shape" && a.Parent!.Name.LocalName == "navigation"
                         || a.Name.LocalName == "node" && a.Parent!.Name.LocalName is "part" or "light" or "foodPlace" or "triggerMarker" or "palletTrigger" or "loadingTrigger" or "node" or "foodPlane" or "waterPlace" or "baleTrigger" or "strawPlane" or "loadTrigger"))
                Assert.Contains(used.Value, mapped);
            foreach (var link in placeable.Descendants("dynamicallyLoadedPart"))
                Assert.Contains(link.Attribute("linkNode")!.Value, mapped);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [MemberData(nameof(Specs))]
    public void EveryGateOpensFullyAndStaysOnItsWall(HallSpec spec)
    {
        var model = HallModel.Build(spec);
        float x = model.Spec.Width / 2 + 0.3f, z = model.Spec.Length / 2 + 0.3f;
        foreach (var gate in model.Movers.Where(m => !m.Door))
        foreach (var leaf in gate.Leaves)
        {
            var open = new[] { gate.World(leaf, leaf.Solid.Min, true), gate.World(leaf, leaf.Solid.Max, true) };
            Assert.All(open, p => Assert.True(MathF.Abs(p.X) <= x && MathF.Abs(p.Z) <= z, $"{p} past the corner"));
            var box = new HallBox(Vector3.Min(open[0], open[1]), Vector3.Max(open[0], open[1]));
            foreach (var hole in model.Openings)
            {
                // leaves run in front of the wall: compare along it and in height, and reach outward for the depth
                var deeper = new HallBox(hole.Min - Grow(hole), hole.Max + Grow(hole));
                Assert.False(deeper.Min.X < box.Max.X && box.Min.X < deeper.Max.X && deeper.Min.Z < box.Max.Z && box.Min.Z < deeper.Max.Z
                             && hole.Min.Y < box.Max.Y && box.Min.Y < hole.Max.Y, $"leaf {box} still in {hole}");
            }
        }
    }

    /// <summary>Half a metre more through the wall, nothing along it.</summary>
    private static Vector3 Grow(HallBox hole) =>
        hole.Max.X - hole.Min.X < hole.Max.Z - hole.Min.Z ? new(0.5f, 0, 0) : new(0, 0, 0.5f);

    [Theory]
    [MemberData(nameof(Specs))]
    public void PaintStaysInsideItsColourStripe(HallSpec spec)
    {
        var model = HallModel.Build(spec);
        var meshes = model.Movers.SelectMany(m => m.Leaves).Select(l => l.Mesh).Append(model.Paint);
        Assert.All(meshes.SelectMany(m => m.Vertices), v => Assert.InRange(v.Uv.X * 4 - MathF.Floor(v.Uv.X * 4), 0.03f, 0.97f));
    }

    [Fact]
    public void TheHatchesIntoTheRunAreOpen()
    {
        var spec = new HallSpec { Use = HallUse.Chickens, Width = 10, Length = 14, FrontGates = 0 };
        var model = HallModel.Build(spec);
        Assert.Equal(2, model.HatchPlaces.Count);
        foreach (float z in model.HatchPlaces)
        {
            var through = new Vector3(5 + model.Spec.Annex - 0.07f, 0.3f, z);
            Assert.DoesNotContain(model.Solids, s => s.Min.X < through.X && through.X < s.Max.X && s.Min.Y < through.Y && through.Y < s.Max.Y && s.Min.Z < z && z < s.Max.Z);
        }
        Assert.Empty(HallModel.Build(spec with { Run = false }).HatchPlaces);
    }

    [Theory]
    [MemberData(nameof(Specs))]
    public void TheRoofsCanBeBumpedInto(HallSpec spec)
    {
        var model = HallModel.Build(spec);
        var s = model.Spec;
        // something to stand on above every place of the hall and of the stable beside it
        float right = s.Width / 2 + (s.Stable ? s.Annex : 0);
        for (float x = -s.Width / 2 + 0.1f; x < right; x += 0.7f)
            for (float z = -s.Length / 2 + 0.1f; z < s.Length / 2; z += 1.3f)
                Assert.True(Below(model.RoofSolid, x, z), $"no roof collision at {x} {z}");
    }

    /// <summary>Whether an upright line meets a triangle of the mesh that looks up.</summary>
    private static bool Below(HallMesh mesh, float x, float z)
    {
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            var (a, b, c) = (mesh.Vertices[mesh.Indices[i]], mesh.Vertices[mesh.Indices[i + 1]], mesh.Vertices[mesh.Indices[i + 2]]);
            if (a.Normal.Y < 0.3f) continue;
            float Side(Vector3 p, Vector3 q) => (q.X - p.X) * (z - p.Z) - (q.Z - p.Z) * (x - p.X);
            float d = Side(a.P, b.P), e = Side(b.P, c.P), f = Side(c.P, a.P);
            if ((d >= -1e-4f && e >= -1e-4f && f >= -1e-4f) || (d <= 1e-4f && e <= 1e-4f && f <= 1e-4f)) return true;
        }
        return false;
    }

    [Fact]
    public void ACollectionHoldsEveryBuildingWithItsOwnFiles()
    {
        HallSpec[] specs = [new() { Name = "Stall" }, new() { Name = "Stall", Use = HallUse.Cows, WallColour = 0x7A2F28 }, new() { Name = "Hühner", Use = HallUse.Chickens }];
        var files = HallMod.Files("Mein Hof", specs);
        var desc = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(files["modDesc.xml"]).TrimStart('\uFEFF'));
        var items = desc.Descendants("storeItem").Select(i => i.Attribute("xmlFilename")!.Value).ToList();
        Assert.Equal(["hall_Stall.xml", "hall_Stall_2.xml", "hall_Huehner.xml"], items);
        var names = desc.Descendants("text").Select(t => t.Attribute("name")!.Value).ToList();
        foreach (var item in items)
        {
            var placeable = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(files[item]));
            Assert.Contains(placeable.Root!.Element("storeData")!.Element("name")!.Value["$l10n_".Length..], names);
            Assert.True(files.ContainsKey(placeable.Root.Element("storeData")!.Element("image")!.Value));
            var i3d = placeable.Root.Element("base")!.Element("filename")!.Value;
            var model = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.Latin1.GetString(files[i3d]));
            foreach (var file in model.Descendants("File").Where(f => f.Attribute("relativePath") is not null))
                Assert.True(files.ContainsKey(file.Attribute("filename")!.Value), file.Attribute("filename")!.Value);
        }
        Assert.True(files.ContainsKey(desc.Root!.Element("iconFilename")!.Value));
        // another colour, another texture: the second building does not take the first one's
        Assert.NotEqual(files["textures/paint_Stall_diffuse.dds"], files["textures/paint_Stall_2_diffuse.dds"]);
    }

    [Fact]
    public void WindowsKeepClearOfGatesAndDoorsAndStaySolid()
    {
        var spec = new HallSpec { FrontWindows = 2, BackWindows = 3, LeftWindows = 4, RightWindows = 4 };
        var model = HallModel.Build(spec);
        Assert.Equal(13, model.Windows);
        Assert.Equal(13 * 2 * 2, model.Glass.Indices.Count / 3);      // two faces of two triangles each
        foreach (var pane in model.Glass.Vertices)
        {
            Assert.DoesNotContain(model.Openings, o => Inside(o, pane.P));
            Assert.Contains(model.Solids, o => Inside(o, pane.P));
        }
        // no steel post stands behind a pane of the side walls
        var posts = model.Solids.Where(b => Math.Abs(b.Max.X - b.Min.X - 0.15f) < 0.001f && Math.Abs(b.Max.Z - b.Min.Z - 0.15f) < 0.001f).ToList();
        Assert.NotEmpty(posts);
        for (int i = 0; i < model.Glass.Vertices.Count; i += 6)
        {
            var pane = model.Glass.Vertices.Skip(i).Take(6).Select(v => v.P).ToList();
            if (Math.Abs(pane[0].X - pane[2].X) > 0.001f) continue;
            Assert.DoesNotContain(posts, b => Math.Abs(b.Min.X - pane[0].X) < 0.4f && b.Max.Z > pane.Min(p => p.Z) && b.Min.Z < pane.Max(p => p.Z));
        }
        // a wall without room takes what fits, and no window stands higher than it
        var narrow = HallModel.Build(new HallSpec { Width = 8, FrontWindows = 8, Sill = 4, WindowHeight = 2.5f, Eaves = 3 });
        Assert.InRange(narrow.Windows, 0, 2);
        Assert.All(narrow.Glass.Vertices, v => Assert.True(v.P.Y < 3.9f));
        foreach (HallUse use in Enum.GetValues<HallUse>())
            Assert.True(HallModel.Build(spec with { Use = use }).Windows > 0, use.ToString());

        static bool Inside(HallBox box, System.Numerics.Vector3 p) =>
            p.X > box.Min.X - 0.001f && p.X < box.Max.X + 0.001f && p.Y > box.Min.Y - 0.001f && p.Y < box.Max.Y + 0.001f && p.Z > box.Min.Z - 0.001f && p.Z < box.Max.Z + 0.001f;
    }

    [Fact]
    public void AHouseHasADoorWindowsOnEveryStoreyAndItsOwnSkin()
    {
        var spec = new HallSpec { Name = "Haus", Use = HallUse.House, Storeys = 2, Width = 9, Length = 11, FrontWindows = 2, LeftWindows = 2, Sill = 0.9f };
        var model = HallModel.Build(spec);
        Assert.False(model.Spec.Stable);
        Assert.Single(model.Movers);
        Assert.True(model.Movers[0].Door);
        Assert.Equal(0, model.FrontGates);
        Assert.Equal(4 * 2 * 2 * 2, model.Glass.Indices.Count / 3);      // four places, two storeys, two faces of two triangles
        Assert.NotEmpty(model.Facade.Indices);
        Assert.NotEmpty(model.Tiles.Indices);
        Assert.Equal(2, model.CeilingLamps.Count);
        var files = HallMod.Files(spec);
        var i3d = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.Latin1.GetString(files["hall.i3d"]));
        foreach (var file in i3d.Descendants("File").Where(f => f.Attribute("relativePath") is not null))
            Assert.True(files.ContainsKey(file.Attribute("filename")!.Value), file.Attribute("filename")!.Value);
        var materials = i3d.Descendants("Material").Select(m => m.Attribute("materialId")!.Value).ToHashSet();
        Assert.All(i3d.Descendants("Shape"), s => Assert.Contains(s.Attribute("materialIds")!.Value, materials));
        Assert.Contains("<category>farmhouses</category>", System.Text.Encoding.UTF8.GetString(files["hall.xml"]));
    }

    [Fact]
    public void ADecorativeHouseIsShutAndShowsRoomsAndCurtainsBehindItsWindows()
    {
        var spec = new HallSpec { Name = "Deko", Use = HallUse.House, Deco = true, Storeys = 2, Width = 9, Length = 11, FrontWindows = 2, LeftWindows = 2, Sill = 0.9f };
        var model = HallModel.Build(spec);
        Assert.Empty(model.Movers);
        Assert.Empty(model.Openings);
        Assert.Empty(model.CeilingLamps);
        Assert.Equal(model.Windows * 2 * 2, model.Rooms.Indices.Count / 3);      // one room to a window and storey
        Assert.Equal(model.Windows * 2 * 2 * 2, model.Curtains.Indices.Count / 3);
        var files = HallMod.Files(spec);
        var xml = System.Text.Encoding.UTF8.GetString(files["hall.xml"]);
        Assert.Contains("<category>decoration</category>", xml);
        Assert.DoesNotContain("lightSwitch", xml);
        var i3d = XDocument.Parse(System.Text.Encoding.Latin1.GetString(files["hall.i3d"]));
        // the game's own pictures, only pointed at
        foreach (var file in i3d.Descendants("File").Select(f => f.Attribute("filename")!.Value).Where(f => f.Contains("windows")))
        {
            Assert.StartsWith("$data/", file);
            var installed = Path.Combine(@"C:\Farming Simulator 2025\data", file[6..].Replace(".png", ".dds"));
            if (Directory.Exists(@"C:\Farming Simulator 2025\data")) Assert.True(File.Exists(installed), installed);
        }
    }

    [Fact]
    public void AHousesExtrasStandWhereTheyBelong()
    {
        var plain = new HallSpec { Name = "Haus", Use = HallUse.House, Storeys = 2, Width = 9, Length = 11, Pitch = 38, FrontWindows = 2, RightWindows = 4, Sill = 0.9f };
        var full = plain with { Shutters = true, Canopy = true, Dormers = 2, Garage = true, Deco = true };
        var (bare, built) = (HallModel.Build(plain), HallModel.Build(full));
        Assert.Equal(4, built.Dormers);
        // every dormer window is a picture, so even a house that can be entered brings the game's sheets along
        var walkIn = HallMod.Files(plain with { Dormers = 1 });
        Assert.Contains("windowsRoomInteriorsDay", System.Text.Encoding.Latin1.GetString(walkIn["hall.i3d"]));
        // the garage's ground floor has no window: nothing glazed stands inside it
        var s = built.Spec;
        Assert.DoesNotContain(built.Glass.Vertices, v => v.P.X > s.Width / 2 - 0.2f && v.P.Y < 2.5f && v.P.Z > s.Length / 2 - HallModel.GarageLong(s));
        Assert.True(built.Spec.Price > bare.Spec.Price);
        // a flat or narrow roof takes no dormers
        Assert.Equal(0, HallModel.Build(plain with { Dormers = 2, Width = 6, Pitch = 20 }).Dormers);
        // no dormer floats: whatever the roof, each one stands below the ridge and starts on the slope
        foreach (var roof in new[] { HallRoof.Gable, HallRoof.Hip })
        {
            var with = HallModel.Build(plain with { Roof = roof, Dormers = 2 });
            Assert.Equal(4, with.Dormers);
            Assert.All(with.Tiles.Vertices, v => Assert.True(v.P.Y < with.Top + 0.2f, $"{roof}: {v.P}"));
            float onSlope = with.Spec.Eaves + MathF.Tan(38 * MathF.PI / 180) * 0.8f;
            Assert.Contains(with.Facade.Vertices, v => MathF.Abs(v.P.Y - onSlope) < 0.01f && MathF.Abs(MathF.Abs(v.P.X) - 3.7f) < 0.01f);
        }
        // beside a shut door there is room for a window with its shutters on either side
        var narrow = plain with { Deco = true, Shutters = true, Width = 8, Length = 10, Storeys = 1, RightWindows = 0 };
        Assert.Equal(2, HallModel.Build(narrow).Windows);
        // a low hipped roof stays clear of the canopy
        var low = HallModel.Build(plain with { Storeys = 1, Roof = HallRoof.Hip, Pitch = 45, Canopy = true });
        Assert.True(low.Spec.Eaves - MathF.Tan(45 * MathF.PI / 180) * 0.4f - 0.08f > 2.95f);
        // a hipped roof keeps to its height, and a hall keeps its own forms
        var hip = HallModel.Build(plain with { Roof = HallRoof.Hip });
        float ridge = hip.Spec.Eaves + MathF.Tan(38 * MathF.PI / 180) * 4.5f;
        Assert.Equal(ridge, hip.Tiles.Vertices.Max(v => v.P.Y) - 0.08f, 0.01f);
        Assert.Equal(HallRoof.Gable, new HallSpec { Roof = HallRoof.Hip }.Clamped().Roof);
    }

    [Fact]
    public void TheDoorInTheLongSideTakesCanopyAndGarageWithIt()
    {
        var spec = new HallSpec { Use = HallUse.House, SideDoor = true, Width = 9, Length = 13, Pitch = 38, FrontWindows = 2, LeftWindows = 4, Sill = 0.9f, Canopy = true, Garage = true };
        var model = HallModel.Build(spec);
        float x = model.Spec.Width / 2, z = model.Spec.Length / 2;
        // the front door swings out of the left wall
        var door = model.Movers[0];
        Assert.True(door.World(door.Leaves[0], new(1, 1, 0), true).X < -x - 0.5f);
        // the garage stands before the front gable, its doors looking the same way as the front door
        var garage = model.Movers[1];
        Assert.All(garage.Leaves, leaf => Assert.True(garage.World(leaf, leaf.Solid.Max, true).Z > z));
        Assert.All(garage.Leaves, leaf => Assert.True(garage.World(leaf, leaf.Solid.Min, true).X < -x + 0.2f || garage.World(leaf, leaf.Solid.Max, true).X < -x + 0.2f));
        Assert.Contains(model.Tiles.Vertices, v => v.P.X < -x - 0.8f && v.P.Y < 3);        // the canopy
        Assert.DoesNotContain(model.Glass.Vertices, v => v.P.Z > z - 0.2f && v.P.Y < 2.5f && v.P.X < -x + HallModel.GarageLong(model.Spec));
        // the switch is inside, beside the door
        Assert.True(model.Switch.X < -x + 0.3f && model.Switch.X > -x);
        Assert.Equal(90, model.SwitchTurn);
    }

    [Fact]
    public void WindowsThatFitAreSpreadEvenlyAroundTheDoor()
    {
        // four asked for, two fit: one on each side of the door, the same way from it
        var model = HallModel.Build(new HallSpec { Use = HallUse.House, Deco = true, SideDoor = true, Width = 9, Length = 13, Pitch = 38, LeftWindows = 4, Sill = 0.9f, Shutters = true });
        Assert.Equal(2, model.Windows);
        var along = model.Glass.Vertices.Select(v => v.P.Z).ToList();
        Assert.Equal(-along.Min(), along.Max(), 0.06f);
    }

    [Fact]
    public void ADoorSwingsOutOfTheHall()
    {
        var model = HallModel.Build(new HallSpec { Doors = 2 });
        var doors = model.Movers.Where(m => m.Door).ToList();
        Assert.Equal(2, doors.Count);
        foreach (var door in doors)
            Assert.True(door.World(door.Leaves[0], new(1, 1, 0), true).X < -model.Spec.Width / 2 - 0.5f);
    }

    [Fact]
    public void ThePlaceableFitsTheGamesSchema()
    {
        const string schema = @"C:\Farming Simulator 2025\shared\xml\schema\placeable.xsd";
        if (!File.Exists(schema)) return;
        var set = new XmlSchemaSet();
        set.Add(null, schema);
        var files = HallMod.Files(new HallSpec());
        var document = XDocument.Load(new MemoryStream(files["hall.xml"]));
        var faults = new List<string>();
        document.Validate(set, (_, e) => faults.Add(e.Message));
        Assert.Empty(faults);
    }

    [Theory]
    [InlineData("Halle 1", "FS25_Halle_1.zip")]
    [InlineData("Große Scheune (neu)", "FS25_Grosse_Scheune_neu.zip")]
    [InlineData("  ", "FS25_Halle.zip")]
    public void TheFileNameIsOneTheGameAccepts(string name, string expected) => Assert.Equal(expected, HallMod.FileName(name));

    [Fact]
    public void Pictures()
    {
        var folder = Environment.GetEnvironmentVariable("HALL_OUT");
        if (folder is null) return;
        int n = 0;
        foreach (var spec in All)
        {
            using var picture = HallMod.Picture(HallModel.Build(spec), 800);
            using var png = picture.Encode(SKEncodedImageFormat.Png, 90);
            File.WriteAllBytes(Path.Combine(folder, $"hall{n++}.png"), png.ToArray());
        }
        HallMod.Write(new HallSpec { Name = "PDA Testhalle", SideGates = 2 }, Path.Combine(folder, "FS25_PDA_Testhalle.zip"));
        HallMod.Write(new HallSpec { Name = "PDA Huehnerstall", Use = HallUse.Chickens },
            Path.Combine(folder, "FS25_PDA_Huehnerstall.zip"));
        HallMod.Write(new HallSpec { Name = "PDA Schafstall", Use = HallUse.Sheep }, Path.Combine(folder, "FS25_PDA_Schafstall.zip"));
        HallMod.Write(new HallSpec { Name = "PDA Schweinestall", Use = HallUse.Pigs }, Path.Combine(folder, "FS25_PDA_Schweinestall.zip"));
        HallMod.Write(new HallSpec { Name = "PDA Kuhstall", Use = HallUse.Cows }, Path.Combine(folder, "FS25_PDA_Kuhstall.zip"));
        HallMod.Write("PDA Sammlung", [new HallSpec { Name = "PDA Sammel-Halle", WallColour = 0x7A2F28 }, new HallSpec { Name = "PDA Sammel-Schafstall", Use = HallUse.Sheep, WallColour = 0x2E4C6E }],
            Path.Combine(folder, "FS25_PDA_Sammlung.zip"));
        HallMod.Write(new HallSpec { Name = "PDA Fensterhalle", FrontWindows = 2, BackWindows = 3, LeftWindows = 4, RightWindows = 4 }, Path.Combine(folder, "FS25_PDA_Fensterhalle.zip"));
        var house = new HallSpec { Name = "PDA Haus Putz", Use = HallUse.House, Width = 9, Length = 11, Pitch = 38, FrontWindows = 2, BackWindows = 2, LeftWindows = 2, RightWindows = 2,
            Sill = 0.9f, WindowHeight = 1.2f, WallColour = 0xE4E2DA, RoofColour = 0x7A2F28, TrimColour = 0x6B4A34, InsideColour = 0xE4E2DA };
        HallMod.Write("PDA Haeuser", [house, house with { Name = "PDA Haus Ziegel", Storeys = 2, Brick = true, WallColour = 0x7A2F28, RoofColour = 0x3B3F45, TrimColour = 0xE4E2DA }],
            Path.Combine(folder, "FS25_PDA_Haeuser.zip"));
        var deco = house with { Name = "PDA Deko Putz", Deco = true, WallColour = 0xEDE3C8 };
        var tall = deco with { Name = "PDA Deko Gelb", Storeys = 2, Length = 13, FrontWindows = 4, BackWindows = 4, WallColour = 0xD9B45B, PlinthColour = 0x6B4A34 };
        var brick = tall with { Name = "PDA Deko Ziegel", Brick = true, Width = 8, Length = 10, FrontWindows = 2, BackWindows = 2, WallColour = 0x8C4A36, RoofColour = 0x3B3F45, TrimColour = 0xE4E2DA, PlinthColour = 0x3B3F45 };
        var shutters = deco with { Name = "PDA Deko Laeden", Shutters = true, Canopy = true, Dormers = 2 };
        var hip = tall with { Name = "PDA Deko Walmdach", Roof = HallRoof.Hip, Pitch = 35, Shutters = true, ShutterColour = 0x2E4C6E, Canopy = true, Dormers = 1, WallColour = 0xEDE3C8 };
        var garage = brick with { Name = "PDA Deko Garage", Garage = true, Canopy = true, RightWindows = 3, Shutters = true, ShutterColour = 0x6B4A34 };
        var along = deco with { Name = "PDA Deko Traufe", SideDoor = true, Length = 13, LeftWindows = 4, RightWindows = 3, Canopy = true, Shutters = true, Dormers = 2 };
        var alongGarage = tall with { Name = "PDA Deko Traufe Garage", SideDoor = true, LeftWindows = 4, Canopy = true, Garage = true, WallColour = 0xA7B59A };
        HallSpec[] village = [deco, tall, brick, shutters, hip, garage, along, alongGarage];
        HallMod.Write("PDA Dekohaeuser", village, Path.Combine(folder, "FS25_PDA_Dekohaeuser.zip"));
        foreach (var (spec, i) in village.Select((s, i) => (s, i)))
        {
            using var picture = HallMod.Picture(HallModel.Build(spec), 800);
            using var png = picture.Encode(SKEncodedImageFormat.Png, 90);
            File.WriteAllBytes(Path.Combine(folder, $"deco{i}.png"), png.ToArray());
        }
        HallMod.Write(new HallSpec { Name = "PDA Stall ohne Auslauf", Use = HallUse.Chickens, Run = false }, Path.Combine(folder, "FS25_PDA_Stall_ohne_Auslauf.zip"));
    }
}
