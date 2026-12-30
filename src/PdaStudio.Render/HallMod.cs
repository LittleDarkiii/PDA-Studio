using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using PdaStudio.Text;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>
/// Writes a hall as a mod for the game's build menu: a simple placeable as the game's own sheds are, with its model,
/// collision, areas and store pictures. Structure after the base game's placeables; nothing of the game is copied.
/// </summary>
public static partial class HallMod
{
    private const string Concrete = "$data/maps/textures/shared/concreteGeneric_";

    /// <summary>"FS25_..." from the hall's name: the game accepts letters, digits and underscores only.</summary>
    public static string FileName(string name)
    {
        var text = new StringBuilder();
        foreach (char c in name)
            text.Append(c switch
            {
                'ä' => "ae", 'ö' => "oe", 'ü' => "ue", 'Ä' => "Ae", 'Ö' => "Oe", 'Ü' => "Ue", 'ß' => "ss",
                _ => char.IsAsciiLetterOrDigit(c) ? c.ToString() : "_",
            });
        var clean = string.Join('_', text.ToString().Split('_', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > 40) clean = clean[..40].TrimEnd('_');
        return "FS25_" + (clean.Length == 0 ? "Halle" : clean) + ".zip";
    }

    /// <summary>The files of the mod of one building, by their path in the archive.</summary>
    public static Dictionary<string, byte[]> Files(HallSpec spec)
    {
        var files = Building(spec, "");
        files["modDesc.xml"] = Utf8(ModDesc(spec.Name, [(spec.Clamped(), "")]));
        return files;
    }

    /// <summary>The files of one mod holding several buildings, each with its own entry in the build menu.</summary>
    public static Dictionary<string, byte[]> Files(string name, IReadOnlyList<HallSpec> specs)
    {
        if (specs.Count == 0) throw new ArgumentException("no buildings", nameof(specs));
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var buildings = new List<(HallSpec, string)>();
        foreach (var (spec, suffix) in specs.Zip(Suffixes(specs)))
        {
            var own = Building(spec, suffix);
            if (buildings.Count == 0) own["icon_hall.dds"] = own[$"store_hall{suffix}.dds"];      // the mod's picture
            foreach (var (path, content) in own) files[path] = content;
            buildings.Add((spec.Clamped(), suffix));
        }
        files["modDesc.xml"] = Utf8(ModDesc(name, buildings));
        return files;
    }

    /// <summary>
    /// What sets each building's files apart, from its name: a building already standing in a savegame is known by
    /// its file, so taking another one out of the collection must not rename it.
    /// </summary>
    private static List<string> Suffixes(IReadOnlyList<HallSpec> specs)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return specs.Select(spec =>
        {
            var plain = "_" + FileName(spec.Name)[5..^4];
            var suffix = plain;
            for (int n = 2; !used.Add(suffix); n++) suffix = $"{plain}_{n}";
            return suffix;
        }).ToList();
    }

    private static Dictionary<string, byte[]> Building(HallSpec spec, string suffix)
    {
        var model = HallModel.Build(spec);
        spec = model.Spec;
        var root = Scene(model);
        var files = new Dictionary<string, byte[]>
        {
            [$"hall{suffix}.xml"] = Utf8(Placeable(model, root, suffix)),
            [$"hall{suffix}.i3d"] = Encoding.Latin1.GetBytes(I3d(spec, root, suffix, model.Rooms.Indices.Count > 0)),
            [$"textures/paint{suffix}_diffuse.dds"] = PaintTexture(spec),
            [$"textures/inside{suffix}_diffuse.dds"] = InsideTexture(spec),
            ["textures/marking_diffuse.dds"] = MarkingTexture(),
        };
        if (spec.House)
        {
            files[$"textures/facade{suffix}_diffuse.dds"] = FacadeTexture(spec);
            files[$"textures/tiles{suffix}_diffuse.dds"] = TileTexture(spec);
            files["textures/wood_diffuse.dds"] = WoodTexture();
        }
        using var picture = Picture(model, 512);
        files[$"store_hall{suffix}.dds"] = DdsChain(picture, 4);
        if (suffix.Length == 0) files["icon_hall.dds"] = files["store_hall.dds"];
        return files;
    }

    public static void Write(HallSpec spec, string zipPath) => Pack(Files(spec), zipPath);

    public static void Write(string name, IReadOnlyList<HallSpec> specs, string zipPath) => Pack(Files(name, specs), zipPath);

    private static void Pack(Dictionary<string, byte[]> files, string zipPath)
    {
        var temporary = zipPath + ".tmp";
        using (var stream = File.Create(temporary))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                entry.Write(content);
            }
        File.Move(temporary, zipPath, true);
    }

    private static byte[] Utf8(XDocument xml) =>
        Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"no\"?>\n" + xml.Root + "\n");

    // ---------------------------------------------------------------- scene

    private sealed class Node(string name, Vector3 at = default)
    {
        public string Name { get; } = name;
        public Vector3 At { get; } = at;
        /// <summary>Degrees about the x and the y axis.</summary>
        public float Tilt { get; init; }
        public float Turn { get; init; }
        /// <summary>A light source: the attributes of its element.</summary>
        public string? Light { get; init; }
        public List<Node> Children { get; } = [];
        public HallMesh? Mesh { get; init; }
        public int Material { get; init; }
        public string Look { get; init; } = "";

        public Node Add(params Node[] children) { Children.AddRange(children); return this; }
    }

    /// <summary>An area as the game's placeables give it: a corner, one point along the length, one along the width.</summary>
    private static Node Area(string kind, Vector2 min, Vector2 max) =>
        new Node(kind + "Start01", new(min.X, 0, min.Y)).Add(new Node(kind + "Width01", new(0, 0, max.Y - min.Y)), new Node(kind + "Height01", new(max.X - min.X, 0, 0)));

    private static Node Span(string kind, Vector2 min, Vector2 max, float height) =>
        new Node(kind + "Start01", new(min.X, 0, min.Y)).Add(new Node(kind + "End01", new(max.X - min.X, height, max.Y - min.Y)));

    private const string Kinematic = "kinematic=\"true\" collisionFilterGroup=\"0x1034\" collisionFilterMask=\"0xfffffbff\" density=\"0.0001\" nonRenderable=\"true\"";
    private const string Shadows = "castsShadows=\"true\" receiveShadows=\"true\" clipDistance=\"600\"";

    private static string Trigger(string mask) =>
        $"static=\"true\" trigger=\"true\" collisionFilterGroup=\"0x20000000\" collisionFilterMask=\"{mask}\" nonRenderable=\"true\"";

    private static HallMesh Boxed(HallBox box)
    {
        var mesh = new HallMesh();
        HallModel.Faces(box, mesh, _ => Vector2.Zero);
        return mesh;
    }

    private static string GateName(int number) => "gate" + (number + 1).ToString("00", CultureInfo.InvariantCulture);

    private static Node Gates(HallModel model)
    {
        var all = new Node("gates");
        for (int n = 0; n < model.Movers.Count; n++)
        {
            var mover = model.Movers[n];
            var name = GateName(n);
            var gate = new Node(name, mover.Pivot) { Turn = mover.Turn };
            for (int i = 0; i < mover.Leaves.Count; i++)
            {
                var leaf = mover.Leaves[i];
                var part = name + "Part" + (i + 1);
                gate.Add(new Node(part, leaf.Closed).Add(
                    new Node(part + "Vis") { Mesh = leaf.Mesh, Material = 1, Look = Shadows },
                    new Node(part + "Col") { Mesh = Boxed(leaf.Solid), Material = 3, Look = Kinematic }));
            }
            gate.Add(new Node(name + "Trigger") { Mesh = Boxed(mover.Trigger), Material = 3, Look = Trigger("0x110000") });
            all.Add(gate);
        }
        return all;
    }

    private static Node Lighting(HallModel model)
    {
        static string Point(int range) => $"type=\"point\" color=\"0.44 0.4 0.4\" emitDiffuse=\"true\" emitSpecular=\"true\" range=\"{range}\" clipDistance=\"75\"";
        static string Spot(int range) => $"type=\"spot\" color=\"0.55 0.5 0.5\" emitDiffuse=\"true\" emitSpecular=\"true\" range=\"{range}\" coneAngle=\"110\" dropOff=\"4\" clipDistance=\"75\"";
        // as in the game's buildings: the lamps one by one, the light they give gathered in a group for each quality
        var lights = new Node("lights");
        Node insideLow = new("insideLow"), insideHigh = new("insideHigh"), outsideLow = new("outsideLow"), outsideHigh = new("outsideHigh");
        for (int i = 0; i < model.CeilingLamps.Count; i++)
        {
            var at = model.CeilingLamps[i];
            var below = at - Vector3.UnitY * 0.25f;
            lights.Add(new Node($"ceilingLamp{i + 1}", at));
            insideLow.Add(new Node($"ceilingLow{i + 1}", below) { Tilt = -90, Light = Point(12) });
            insideHigh.Add(new Node($"ceilingHigh{i + 1}", below) { Tilt = -90, Light = Spot(20) });
        }
        for (int i = 0; i < model.WallLamps.Count; i++)
        {
            var (at, turn) = model.WallLamps[i];
            var before = at + HallModel.Turned(new(0, -0.05f, 0.3f), turn);
            lights.Add(new Node($"wallLamp{i + 1}", at) { Turn = turn });
            outsideLow.Add(new Node($"wallLow{i + 1}", before) { Light = Point(12) });
            outsideHigh.Add(new Node($"wallHigh{i + 1}", before) { Tilt = -45, Turn = turn + 180, Light = Spot(20) });
        }
        if (model.CeilingLamps.Count > 0) lights.Add(insideLow, insideHigh);
        if (model.WallLamps.Count > 0) lights.Add(outsideLow, outsideHigh);
        var sw = model.Switch;
        if (model.CeilingLamps.Count == 0) return lights;       // nothing inside to switch
        return lights.Add(new Node("lightSwitch", sw) { Turn = model.SwitchTurn },
            new Node("lightTrigger", new Vector3(sw.X, 0, sw.Z) + HallModel.Turned(new(0, 0, 0.8f), model.SwitchTurn)) { Mesh = Boxed(new(new(-0.7f, 0, -0.7f), new(0.7f, 2, 0.7f))), Material = 3, Look = Trigger("0x100000") });
    }

    private static Node Scene(HallModel model)
    {
        var spec = model.Spec;
        float x = spec.Width / 2, z = spec.Length / 2, margin = 0.6f;
        var solid = new HallMesh();
        foreach (var box in model.Solids) HallModel.Faces(box, solid, _ => Vector2.Zero);
        foreach (int i in model.RoofSolid.Indices)
        {
            solid.Indices.Add(solid.Vertices.Count);
            solid.Vertices.Add(model.RoofSolid.Vertices[i]);
        }
        // the ground the building takes, with the yard of a coop behind and beside it
        bool coop = spec.Stable;
        // the garage stands on the right, or with the door in the long side before the front gable
        bool garage = spec.House && spec.Garage, ahead = garage && spec.SideDoor;
        float end = x + (coop ? spec.Annex : garage && !ahead ? HallModel.GarageWide : 0);
        Vector2 min = new(-x - margin, -z - margin - (spec.Use == HallUse.Cows ? 6f : spec.Use == HallUse.Sheep ? 4.2f : coop ? 3.2f : 0)), max = new(end + margin + (spec.HasRun ? Run : 0), z + margin + (coop ? 2.8f : ahead ? HallModel.GarageWide : 0));
        var inside = new Vector2(x - 0.2f, z - 0.2f);
        var root = new Node("hall").Add(
            new Node("clearAreas").Add(Area("clearArea", min, max)),
            // the ground under the run keeps no floor, so that the game can sow its meadow there
            spec.HasRun ? new Node("levelAreas").Add(Area("levelArea", min, new(end + 0.1f, max.Y)), Area("runArea", new(end + 0.1f, min.Y), max))
                : new Node("levelAreas").Add(Area("levelArea", min, max)),
            coop ? new Node("indoorAreas").Add(Area("indoorArea", -inside, inside), Area("stableArea", new(x, 0.2f - z), new(end - 0.2f, z - 0.2f)))
                : garage ? new Node("indoorAreas").Add(Area("indoorArea", -inside, inside), ahead
                    ? Area("garageArea", new(0.2f - x, z + 0.1f), new(HallModel.GarageLong(spec) - x - 0.2f, z + HallModel.GarageWide - 0.2f))
                    : Area("garageArea", new(x + 0.1f, z - HallModel.GarageLong(spec) + 0.2f), new(end - 0.2f, z - 0.2f)))
                : new Node("indoorAreas").Add(Area("indoorArea", -inside, inside)),
            new Node("testAreas").Add(Span("testArea", min, max, model.Top + 0.3f)),
            new Node("tipOcclusionUpdateAreas").Add(Span("tipOcclusionUpdateArea", min, max, 0)),
            new Node("visuals").Add(
                new Node("walls") { Mesh = model.Paint, Material = 1, Look = Shadows },
                new Node("floor") { Mesh = model.Concrete, Material = 2, Look = Shadows },
                new Node("lining") { Mesh = model.Inside, Material = 4, Look = Shadows })
                .Add(!spec.House ? [] : [new Node("facade") { Mesh = model.Facade, Material = 8, Look = Shadows },
                    new Node("tiles") { Mesh = model.Tiles, Material = 9, Look = Shadows }, new Node("wood") { Mesh = model.Wood, Material = 10, Look = Shadows }])
                .Add(model.Rooms.Indices.Count == 0 ? [] : [new Node("rooms") { Mesh = model.Rooms, Material = 11, Look = "receiveShadows=\"true\" clipDistance=\"600\"" },
                    new Node("curtains") { Mesh = model.Curtains, Material = 12, Look = "receiveShadows=\"true\" clipDistance=\"600\"" }])
                .Add(model.Glass.Indices.Count == 0 ? [] : [new Node("glass") { Mesh = model.Glass, Material = 7, Look = "receiveShadows=\"true\" clipDistance=\"600\"" }])
                .Add(model.Marking.Indices.Count == 0 ? [] : [new Node("marking") { Mesh = model.Marking, Material = 5, Look = "receiveShadows=\"true\"" }]),
            new Node("collisions").Add(
                new Node("collision") { Mesh = solid, Material = 3, Look = "static=\"true\" collisionFilterGroup=\"0x1034\" collisionFilterMask=\"0xfffffbff\" nonRenderable=\"true\"" },
                new Node("tipCollision") { Mesh = solid, Material = 3, Look = "static=\"true\" collisionFilterGroup=\"0x8\" collisionFilterMask=\"0x1\" nonRenderable=\"true\"" }),
            Gates(model),
            Lighting(model));
        return coop ? root.Add(Animals(model)) : root;
    }

    /// <summary>Every node below the root with its index path, as the placeable's mappings need it.</summary>
    private static IEnumerable<(string Name, string Path)> Paths(Node node, string path, bool root = true)
    {
        for (int i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            var at = path + (root ? "" : "|") + i;
            yield return (child.Name, at);
            foreach (var below in Paths(child, at, false)) yield return below;
        }
    }

    private static string I3d(HallSpec spec, Node root, string suffix, bool pictured)
    {
        var c = CultureInfo.InvariantCulture;
        string N(float v) => v.ToString("0.#####", c);
        string V(Vector3 v) => $"{N(v.X)} {N(v.Y)} {N(v.Z)}";

        var shapes = new StringBuilder();
        var scene = new StringBuilder();
        int node = 0, shape = 0;
        void Walk(Node n, string indent)
        {
            var at = (n.At == Vector3.Zero ? "" : $" translation=\"{V(n.At)}\"")
                     + (n.Tilt == 0 && n.Turn == 0 ? "" : $" rotation=\"{N(n.Tilt)} {N(n.Turn)} 0\"");
            if (n.Light is not null)
            {
                scene.Append(c, $"{indent}<Light name=\"{n.Name}\" nodeId=\"{++node}\"{at} {n.Light}/>\n");
                return;
            }
            if (n.Mesh is { } mesh)
            {
                AppendShape(shapes, n.Name, ++shape, mesh, n.Look.Contains("collisionFilterGroup") || n.Name == "navigationMeshShape");
                scene.Append(c, $"{indent}<Shape name=\"{n.Name}\" shapeId=\"{shape}\" nodeId=\"{++node}\"{at} {n.Look} materialIds=\"{n.Material}\"/>\n");
                return;
            }
            var far = node == 0 ? " clipDistance=\"800\"" : "";
            scene.Append(c, $"{indent}<TransformGroup name=\"{n.Name}\" nodeId=\"{++node}\"{at}{far}");
            if (n.Children.Count == 0) { scene.Append("/>\n"); return; }
            scene.Append(">\n");
            foreach (var child in n.Children) Walk(child, indent + "  ");
            scene.Append($"{indent}</TransformGroup>\n");
        }
        Walk(root, "    ");

        var files = new (int Id, string Path, bool Own)[]
        {
            (1, $"textures/paint{suffix}_diffuse.dds", true), (2, "$data/shared/default_normal.png", false), (3, "$data/shared/default_specular.png", false),
            (4, Concrete + "diffuse.png", false), (5, Concrete + "normal.png", false), (6, $"textures/inside{suffix}_diffuse.dds", true), (7, "textures/marking_diffuse.dds", true),
            (8, "$data/placeables/rudolfHormann/shared/strawBed_diffuse.png", false), (9, "$data/placeables/rudolfHormann/shared/strawBed_normal.png", false),
        };
        if (spec.House)
            files = [.. files, (11, $"textures/facade{suffix}_diffuse.dds", true), (12, $"textures/tiles{suffix}_diffuse.dds", true), (13, "textures/wood_diffuse.dds", true)];
        if (pictured)
            files = [.. files, (14, "$data/maps/mapEU/textures/windowsRoomInteriorsDay_diffuse.png", false),
                (15, "$data/maps/textures/shared/windowsCurtains01_diffuse.png", false)];
        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>\n");
        text.Append("<i3D name=\"hall\" version=\"1.6\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"http://i3d.giants.ch/schema/i3d-1.6.xsd\">\n");
        text.Append("  <Asset>\n    <Export program=\"PDA Studio\" version=\"1\"/>\n  </Asset>\n  <Files>\n");
        foreach (var (id, path, own) in files)
            text.Append(c, $"    <File fileId=\"{id}\" filename=\"{path}\"{(own ? " relativePath=\"true\"" : "")}/>\n");
        text.Append("  </Files>\n  <Materials>\n");
        foreach (var (id, name, diffuse, normal) in new[] { (1, "paint_mat", 1, 2), (2, "concrete_mat", 4, 5), (4, "inside_mat", 6, 2), (5, "marking_mat", 7, 2), (6, "straw_mat", 8, 9) })
            text.Append(c, $"    <Material name=\"{name}\" materialId=\"{id}\">\n      <Texture fileId=\"{diffuse}\"/>\n      <Normalmap fileId=\"{normal}\"/>\n      <Glossmap fileId=\"3\"/>\n    </Material>\n");
        // as the game's own window panes: a tinted colour with an opacity and no picture
        text.Append("    <Material name=\"glass_mat\" materialId=\"7\" diffuseColor=\"0.1 0.13 0.16 0.3\" specularColor=\"0.5 0.5 0.5\" alphaBlending=\"true\"/>\n");
        if (spec.House)
            foreach (var (id, name, diffuse) in new[] { (8, "facade_mat", 11), (9, "tiles_mat", 12), (10, "wood_mat", 13) })
                text.Append(c, $"    <Material name=\"{name}\" materialId=\"{id}\">\n      <Texture fileId=\"{diffuse}\"/>\n      <Normalmap fileId=\"2\"/>\n      <Glossmap fileId=\"3\"/>\n    </Material>\n");
        if (pictured)
        {
            text.Append("    <Material name=\"room_mat\" materialId=\"11\">\n      <Texture fileId=\"14\"/>\n      <Normalmap fileId=\"2\"/>\n      <Glossmap fileId=\"3\"/>\n    </Material>\n");
            text.Append("    <Material name=\"curtain_mat\" materialId=\"12\" alphaBlending=\"true\">\n      <Texture fileId=\"15\"/>\n      <Normalmap fileId=\"2\"/>\n      <Glossmap fileId=\"3\"/>\n    </Material>\n");
        }
        text.Append("    <Material name=\"collision_mat\" materialId=\"3\" diffuseColor=\"0.5 0.5 0.5 1\"/>\n");
        text.Append("  </Materials>\n  <Shapes>\n").Append(shapes).Append("  </Shapes>\n  <Scene>\n").Append(scene).Append("  </Scene>\n</i3D>\n");
        return text.ToString();
    }

    /// <summary>A shape's triangles; <paramref name="cooked"/> for those the game has to read, as collision.</summary>
    private static void AppendShape(StringBuilder shapes, string name, int id, HallMesh mesh, bool cooked)
    {
        var c = CultureInfo.InvariantCulture;
        string N(float v) => v.ToString("0.#####", c);
        string V(Vector3 v) => $"{N(v.X)} {N(v.Y)} {N(v.Z)}";
        var min = mesh.Vertices.Aggregate(new Vector3(float.MaxValue), (a, v) => Vector3.Min(a, v.P));
        var max = mesh.Vertices.Aggregate(new Vector3(float.MinValue), (a, v) => Vector3.Max(a, v.P));
        var centre = (min + max) / 2;
        shapes.Append(c, $"    <IndexedTriangleSet name=\"{name}\" shapeId=\"{id}\" {(cooked ? "meshUsage=\"256\" " : "")}bvCenter=\"{V(centre)}\" bvRadius=\"{N(Vector3.Distance(centre, max))}\">\n");
        shapes.Append(c, $"      <Vertices count=\"{mesh.Vertices.Count}\" normal=\"true\" uv0=\"true\" tangent=\"true\">\n");
        foreach (var v in mesh.Vertices)
            shapes.Append($"        <v p=\"{V(v.P)}\" n=\"{V(v.Normal)}\" t0=\"{N(v.Uv.X)} {N(v.Uv.Y)}\"/>\n");
        shapes.Append(c, $"      </Vertices>\n      <Triangles count=\"{mesh.Indices.Count / 3}\">\n");
        for (int i = 0; i < mesh.Indices.Count; i += 3) shapes.Append(c, $"        <t vi=\"{mesh.Indices[i]} {mesh.Indices[i + 1]} {mesh.Indices[i + 2]}\"/>\n");
        shapes.Append(c, $"      </Triangles>\n      <Subsets count=\"1\">\n        <Subset firstVertex=\"0\" numVertices=\"{mesh.Vertices.Count}\" firstIndex=\"0\" numIndices=\"{mesh.Indices.Count}\"/>\n      </Subsets>\n    </IndexedTriangleSet>\n");
    }

    // ---------------------------------------------------------------- xml

    private static XDocument ModDesc(string name, IReadOnlyList<(HallSpec Spec, string Suffix)> buildings)
    {
        XElement Both(string tag, string de, string en) => new(tag, new XElement("en", en), new XElement("de", de));
        string Size(HallSpec spec) => string.Create(CultureInfo.InvariantCulture, $"{spec.Width:0.#} x {spec.Length:0.#} m");
        var one = buildings[0].Spec;
        var list = string.Join(", ", buildings.Select(b => $"{b.Spec.Name} ({Size(b.Spec)})"));
        var description = buildings.Count > 1
            ? Both("description", $"{name}: {buildings.Count} Gebäude: {list}. Erstellt mit PDA Studio.",
                $"{name}: {buildings.Count} buildings: {list}. Made with PDA Studio.")
            : one.Stable ? Both("description", $"{one.Name}: Halle mit Stall, {Size(one)}. Erstellt mit PDA Studio. Im Baumenü unter Tiere.",
                $"{one.Name}: shed with stable, {Size(one)}. Made with PDA Studio. In the build menu under Animals.")
            : one.Closed ? Both("description", $"{one.Name}: Dekohaus, {Size(one)}. Erstellt mit PDA Studio. Im Baumenü unter Dekoration.",
                $"{one.Name}: decorative house, {Size(one)}. Made with PDA Studio. In the build menu under Decoration.")
            : one.House ? Both("description", $"{one.Name}: Wohnhaus, {Size(one)}. Erstellt mit PDA Studio. Im Baumenü unter Gebäude.",
                $"{one.Name}: house, {Size(one)}. Made with PDA Studio. In the build menu under Buildings.")
            : Both("description", $"{one.Name}: Halle, {Size(one)}. Erstellt mit PDA Studio. Im Baumenü unter Gebäude, Hallen.",
                $"{one.Name}: shed, {Size(one)}. Made with PDA Studio. In the build menu under Buildings, Sheds.");
        return new XDocument(new XElement("modDesc", new XAttribute("descVersion", "117"),
            new XElement("author", "PDA Studio"),
            new XElement("version", "1.0.0.0"),
            Both("title", name, name),
            description,
            new XElement("iconFilename", "icon_hall.dds"),
            new XElement("multiplayer", new XAttribute("supported", "true")),
            new XElement("storeItems", buildings.Select(b => new XElement("storeItem", new XAttribute("xmlFilename", $"hall{b.Suffix}.xml")))),
            new XElement("l10n", buildings.Select(b => new XElement("text", new XAttribute("name", $"hall_name{b.Suffix}"),
                new XElement("en", b.Spec.Name), new XElement("de", b.Spec.Name))))));
    }

    private static XDocument Placeable(HallModel model, Node root, string suffix)
    {
        var spec = model.Spec;
        XElement E(string name, params object[] content) => new(name, content);
        XAttribute A(string name, object value) => new(name, value);
        XElement Area(string tag, string kind) => E(tag, A("startNode", kind + "Start01"), A("widthNode", kind + "Width01"), A("heightNode", kind + "Height01"));
        XElement Span(string tag, string kind) => E(tag, A("startNode", kind + "Start01"), A("endNode", kind + "End01"));
        var levelled = Area("levelArea", "levelArea");
        levelled.Add(A("groundType", "asphalt"));

        bool coop = spec.Stable, sheep = spec.Use == HallUse.Sheep, pigs = spec.Use == HallUse.Pigs, cows = spec.Use == HallUse.Cows;

        var placeable = new XDocument(E("placeable", A("type", sheep ? "sheepHusbandry" : pigs ? "pigHusbandryPasture" : cows ? "cowHusbandryBarnMilk" : spec.HasRun ? "chickenHusbandryPasture" : coop ? "chickenHusbandry" : "simplePlaceable"),
            E("storeData",
                E("name", "$l10n_hall_name" + suffix),
                sheep ? E("functions", E("function", "$l10n_function_animalPenSheep"), E("function", "$l10n_function_adjustableMeadow"))
                    : pigs ? E("functions", E("function", "$l10n_function_animalPenPig"), E("function", "$l10n_function_adjustableMeadow"))
                    : cows ? E("functions", E("function", "$l10n_function_animalPenCow"), E("function", "$l10n_function_adjustableMeadow"))
                    : E("functions", E("function", coop ? "$l10n_function_animalPenChicken" : spec.House ? "$l10n_function_decoration" : "$l10n_function_garage")),
                E("image", $"store_hall{suffix}.dds"),
                E("price", spec.Price),
                E("dailyUpkeep", Math.Max(5, spec.Price / 4000)),
                E("lifetime", 1000),
                E("rotation", 0),
                E("brand", "NONE"),
                E("species", "PLACEABLE"),
                E("category", coop ? "animalpens" : spec.Closed ? "decoration" : spec.House ? "farmhouses" : "sheds"),
                coop ? E("brush", E("type", "husbandry"), E("category", "animals"), E("tab", sheep ? "sheeps" : pigs ? "pigs" : cows ? "cows" : "chickens"))
                    : spec.Closed ? E("brush", E("type", "placeable"), E("category", "decoration"), E("tab", "uncategorized"))
                    : E("brush", E("type", "placeable"), E("category", "buildings"), E("tab", spec.House ? "farmhouses" : "sheds")),
                E("canBeSold", "true"),
                E("showInStore", "true")),
            E("base", E("filename", $"hall{suffix}.i3d")),
            E("placement", A("useRandomYRotation", "false"), A("useManualYRotation", "true"),
                E("testAreas", Span("testArea", "testArea")),
                E("sounds", E("place", A("template", "medImp")))),
            E("clearAreas", Area("clearArea", "clearArea")),
            E("leveling", A("requireLeveling", "true"), A("maxSmoothDistance", 3), A("maxSlope", 75), A("maxEdgeAngle", 30),
                E("levelAreas", levelled, spec.HasRun ? Area("levelArea", "runArea") : null!)),
            E("indoorAreas", Area("indoorArea", "indoorArea"), coop ? Area("indoorArea", "stableArea") : spec.House && spec.Garage ? Area("indoorArea", "garageArea") : null!),
            E("tipOcclusionUpdateAreas", Span("tipOcclusionUpdateArea", "tipOcclusionUpdateArea")),
            E("ai", E("updateAreas", Span("updateArea", "tipOcclusionUpdateArea"))),
            model.CeilingLamps.Count == 0 ? null! : E("dynamicallyLoadedParts", E("dynamicallyLoadedPart", A("node", "0"), A("linkNode", "lightSwitch"),
                A("filename", "$data/shared/assets/lights/rudolfHormann/powerSwitch.i3d")),
                // the fill tower of the game's slurry buying station, once for the milk and once for the slurry
                !cows ? null! : new[] { "milkPipe", "liquidManurePipe" }.Select(link => E("dynamicallyLoadedPart", A("node", "0|0|1|5"), A("linkNode", link),
                    A("filename", "$data/placeables/shared/buyingStations/buyingStationLiquidManure/buyingStationLiquidManure.i3d"),
                    A("position", "0 0.242 0"), A("rotation", "0 0 0")))),
            Lamps(model),
            Animations(model),
            E("i3dMappings", Paths(root, "0>").Select(p => E("i3dMapping", A("id", p.Name), A("node", p.Path))))));
        if (coop) placeable.Root!.Element("i3dMappings")!.AddBeforeSelf(Husbandry(model));
        return placeable;
    }

    /// <summary>The game's own lamps: inside switched by hand, outside over the gates by night.</summary>
    private static XElement Lamps(HallModel model)
    {
        const string folder = "$data/shared/assets/lights/lizard/buildings/";
        XElement Shared(string file, string node, int group) =>
            new("sharedLight", new XAttribute("filename", folder + file), new XAttribute("linkNode", node), new XAttribute("groupIndex", group));
        bool inside = model.CeilingLamps.Count > 0;
        int outside = inside ? 2 : 1;
        IEnumerable<XElement> Real(string quality)
        {
            if (inside) yield return new("light", new XAttribute("node", "inside" + quality), new XAttribute("groupIndex", 1));
            if (model.WallLamps.Count > 0) yield return new("light", new XAttribute("node", "outside" + quality), new XAttribute("groupIndex", outside));
        }
        return new XElement("lights",
            model.CeilingLamps.Select((_, i) => Shared("garageCeilingLamp.xml", $"ceilingLamp{i + 1}", 1)),
            model.WallLamps.Select((_, i) => Shared("industrialLight04.xml", $"wallLamp{i + 1}", outside)),
            new XElement("realLights", new XElement("low", Real("Low")), new XElement("high", Real("High"))),
            !inside ? null : new XElement("group", new XAttribute("name", "$l10n_action_placeableLightShed"), new XAttribute("triggerNode", "lightTrigger"),
                new XElement("sounds", new XElement("toggle", new XAttribute("template", "lizardFloodLight"), new XAttribute("innerRadius", "20"),
                    new XAttribute("outerRadius", "50"), new XAttribute("volumeScale", "0.2")))),
            model.WallLamps.Count > 0 ? new XElement("group", new XAttribute("weatherRequiredFlags", "NIGHT")) : null);
    }

    private static XElement? Animations(HallModel model)
    {
        var c = CultureInfo.InvariantCulture;
        string V(Vector3 v) => string.Create(c, $"{v.X:0.#####} {v.Y:0.#####} {v.Z:0.#####}");
        XElement Frame(int time, Vector3 at, float turn) =>
            new("keyFrame", new XAttribute("time", time), new XAttribute("translation", V(at)), new XAttribute("rotation", string.Create(c, $"0 {turn:0.###} 0")));
        XElement Sound(string tag, string node, string template) => new(tag, new XAttribute("linkNode", node), new XAttribute("template", template));
        if (model.Movers.Count == 0) return null;
        return new XElement("animatedObjects", model.Movers.Select((mover, n) =>
        {
            var name = GateName(n);
            var what = mover.Door ? "Door" : "Gate";
            return new XElement("animatedObject", new XAttribute("saveId", name),
                new XElement("animation", new XAttribute("duration", mover.Door ? "1.2" : "3.5"),
                    mover.Leaves.Select((leaf, i) => new XElement("part", new XAttribute("node", name + "Part" + (i + 1)),
                        Frame(0, leaf.Closed, 0), Frame(1, leaf.Open, leaf.OpenTurn)))),
                new XElement("controls", new XAttribute("triggerNode", name + "Trigger"), new XAttribute("posAction", "ACTIVATE_HANDTOOL"),
                    new XAttribute("posText", "action_open" + what), new XAttribute("negText", "action_close" + what)),
                new XElement("sounds",
                    mover.Door ? null : Sound("moving", name, "slidingGateMetalLoop"),
                    Sound("posEnd", name, mover.Door ? "woodDoorOpen" : "slidingGateMetalOpen"),
                    Sound("negEnd", name, mover.Door ? "woodDoorClose" : "slidingGateMetalClose")));
        }));
    }

    // ---------------------------------------------------------------- pictures

    private static uint[] Colours(HallSpec spec) =>
        // a house's walls and roof have textures of their own, so two stripes are free: for its plinth and shutters
        [0xFF000000 | (uint)(spec.House ? spec.PlinthColour : spec.WallColour), 0xFF000000 | (uint)(spec.House ? spec.ShutterColour : spec.RoofColour), 0xFF000000 | (uint)spec.TrimColour, 0xFF3A3F44];

    /// <summary>
    /// Painted sheet metal, one upright stripe per colour. Down the picture run four metres along the surface, so it
    /// repeats: seams every metre, slightly uneven weathering, grain, and dirt near the ground.
    /// </summary>
    private static byte[] PaintTexture(HallSpec spec)
    {
        const int size = 1024, stripe = size / 4;
        var random = new Random(7);         // the same hall gives the same picture
        float[] Waves(int cells)
        {
            var at = Enumerable.Range(0, cells).Select(_ => random.NextSingle() * 2 - 1).ToArray();
            return [.. Enumerable.Range(0, size).Select(y =>
            {
                float p = (float)y * cells / size;
                int i = (int)p;
                float t = p - i;
                return at[i % cells] + (at[(i + 1) % cells] - at[i % cells]) * t * t * (3 - 2 * t);
            })];
        }
        float[] broad = Waves(9), narrow = Waves(97);
        var pixels = new SKColor[size * size];
        var colours = Colours(spec);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int colour = x / stripe;
                var paint = new SKColor(colours[colour]);
                // metres of height, as the coordinates of the model lay it out
                float height = ((x % stripe) / (float)stripe - 0.04f) / 0.92f * 18;
                float light = 1 + 0.012f * broad[y] + 0.006f * narrow[y] + 0.02f * (random.NextSingle() - 0.5f);
                float dirt = 0;
                if (colour != HallModel.Steel)
                {
                    int seam = y % (size / 4);
                    if (seam < 2) light *= 0.72f;
                    else if (seam < 4) light *= 1.1f;
                    if (colour != HallModel.RoofSheet) dirt = Math.Clamp(1 - height / 0.9f, 0, 1) * (0.3f + 0.1f * broad[y]);
                }
                byte Mix(byte value, byte earth) => (byte)Math.Clamp(value * light * (1 - dirt) + earth * dirt, 0, 255);
                pixels[y * size + x] = new SKColor(Mix(paint.Red, 0x6B), Mix(paint.Green, 0x5C), Mix(paint.Blue, 0x46));
            }
        using var bitmap = new SKBitmap(size, size) { Pixels = pixels };
        return DdsChain(bitmap, 16);
    }

    /// <summary>
    /// The lining, clean and sharp: fine grain, the overlap of the sheets every 1.2 m and a row of screws every
    /// 1.5 m, one on each rib. The picture repeats in both directions.
    /// </summary>
    private static byte[] InsideTexture(HallSpec spec)
    {
        const int size = 512;
        var random = new Random(11);
        var paint = new SKColor(0xFF000000 | (uint)spec.InsideColour);
        var pixels = new SKColor[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float light = 1 + 0.008f * MathF.Sin(x * MathF.Tau / size) * MathF.Sin(y * MathF.Tau / size) + 0.025f * (random.NextSingle() - 0.5f);
                if (!spec.House && x < 2) light *= 0.8f;
                else if (!spec.House && x < 5) light *= 1.06f;
                // across 1.2 m and down 1.5 m: a screw is round on the wall, not in the picture
                float dx = MathF.Abs(x % (size / 4) - 28), dy = y - 40;
                float from = MathF.Sqrt(dx * dx / (6f * 6) + dy * dy / (5f * 5));
                if (!spec.House && from < 0.55f) light *= 1.15f;
                else if (!spec.House && from < 1) light *= 0.6f;
                byte Lit(byte value) => (byte)Math.Clamp(value * light, 0, 255);
                pixels[y * size + x] = new SKColor(Lit(paint.Red), Lit(paint.Green), Lit(paint.Blue));
            }
        using var bitmap = new SKBitmap(size, size) { Pixels = pixels };
        return DdsChain(bitmap, 4);
    }

    /// <summary>Two metres of a house's wall: fine plaster, or bricks in courses with their mortar.</summary>
    private static byte[] FacadeTexture(HallSpec spec)
    {
        var random = new Random(23);
        var paint = new SKColor(0xFF000000 | (uint)spec.WallColour);
        var mortar = new SKColor(0xC8, 0xC2, 0xB6);
        var brick = new float[28 * 9];
        for (int i = 0; i < brick.Length; i++) brick[i] = 0.85f + 0.3f * random.NextSingle();
        return Painted(512, (x, y) =>
        {
            float grain = 0.05f * (random.NextSingle() - 0.5f);
            if (!spec.Brick) return Lit(paint, 1 + grain);
            // 28 courses in two metres, eight bricks along, every other course half a brick on
            int course = y * 28 / 512, moved = (x + course % 2 * 32) % 512;
            if (y * 28 % 512 < 70 || moved % 64 < 4) return Lit(mortar, 1 + 2 * grain);
            return Lit(paint, brick[course * 9 + moved / 64] + 2 * grain);
        });
    }

    /// <summary>Two metres of roof: rows of rounded tiles, each row shading the one below.</summary>
    private static byte[] TileTexture(HallSpec spec)
    {
        var random = new Random(29);
        var paint = new SKColor(0xFF000000 | (uint)spec.RoofColour);
        return Painted(512, (x, y) =>
        {
            float across = (x % 64) / 64f, down = (y % 64) / 64f;
            float light = 0.85f + 0.25f * MathF.Sin(across * MathF.PI) + 0.04f * (random.NextSingle() - 0.5f);
            if (down < 0.12f) light *= 0.6f;
            if (x % 64 < 3) light *= 0.75f;
            return Lit(paint, light);
        });
    }

    private static byte[] WoodTexture()
    {
        var random = new Random(31);
        var board = Enumerable.Range(0, 16).Select(_ => 0.85f + 0.3f * random.NextSingle()).ToArray();
        return Painted(512, (x, y) =>
        {
            int number = x / 32;
            float light = board[number] * (1 + 0.06f * MathF.Sin(y * MathF.Tau * 3 / 512 + number + 2 * MathF.Sin(x * 0.7f)) + 0.03f * (random.NextSingle() - 0.5f));
            if (x % 32 < 2 || (y + number * 171) % 512 < 2) light *= 0.6f;
            return Lit(new SKColor(0x9A, 0x70, 0x46), light);
        });
    }

    private static SKColor Lit(SKColor c, float light) =>
        new((byte)Math.Clamp(c.Red * light, 0, 255), (byte)Math.Clamp(c.Green * light, 0, 255), (byte)Math.Clamp(c.Blue * light, 0, 255));

    private static byte[] Painted(int size, Func<int, int, SKColor> at)
    {
        var pixels = new SKColor[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) pixels[y * size + x] = at(x, y);
        using var bitmap = new SKBitmap(size, size) { Pixels = pixels };
        return DdsChain(bitmap, 4);
    }

    /// <summary>The yellow of the lines on the ground.</summary>
    private static byte[] MarkingTexture()
    {
        using var bitmap = new SKBitmap(64, 64);
        bitmap.Erase(new SKColor(MarkingColour));
        return DdsChain(bitmap, 4);
    }

    private const uint MarkingColour = 0xFFE3B21C;

    /// <summary>DXT1 with its smaller levels down to the given size, as the game wants textures.</summary>
    private static byte[] DdsChain(SKBitmap top, int smallest)
    {
        var levels = new List<byte[]> { Dds.EncodeDxt1(top) };
        for (int size = top.Width / 2; size >= smallest; size /= 2)
        {
            using var level = top.Resize(new SKImageInfo(size, size, top.ColorType, top.AlphaType), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            levels.Add(Dds.EncodeDxt1(level));
        }
        var all = new byte[levels[0].Length + levels.Skip(1).Sum(l => l.Length - Dds.HeaderSize)];
        levels[0].CopyTo(all, 0);
        int at = levels[0].Length;
        foreach (var level in levels.Skip(1))
        {
            level.AsSpan(Dds.HeaderSize).CopyTo(all.AsSpan(at));
            at += level.Length - Dds.HeaderSize;
        }
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(8), BinaryPrimitives.ReadInt32LittleEndian(all.AsSpan(8)) | 0x20000);       // has levels
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(28), levels.Count);
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(108), 0x1000 | 0x400000 | 0x8);
        return all;
    }

    /// <summary>The hall seen from a corner above, each point of it from the face nearest to the eye.</summary>
    public static SKBitmap Picture(HallModel model, int size)
    {
        // from the corner that shows the front door
        var eye = Vector3.Normalize(new Vector3(model.Spec.House && model.Spec.SideDoor ? -1 : 0.75f, 0.55f, model.Spec.House && model.Spec.SideDoor ? 0.75f : 1));
        var right = Vector3.Normalize(Vector3.Cross(-eye, Vector3.UnitY));
        var up = Vector3.Cross(right, -eye);
        var light = Vector3.Normalize(new Vector3(0.3f, 1, 0.6f));
        var colours = Colours(model.Spec);
        var faces = new List<(float[] Depths, Vector2[] Points, SKColor Colour)>();
        // the gates and doors as they are when closed
        var closed = new HallMesh();
        foreach (var mover in model.Movers)
            foreach (var leaf in mover.Leaves)
                foreach (int i in leaf.Mesh.Indices)
                {
                    var (p, uv, normal) = leaf.Mesh.Vertices[i];
                    closed.Indices.Add(closed.Vertices.Count);
                    closed.Vertices.Add((mover.World(leaf, p, false), uv, HallModel.Turned(normal, mover.Turn)));
                }
        foreach (var (mesh, fixedColour) in new (HallMesh, uint?)[] { (model.Concrete, 0xFF9A9994), (model.Inside, 0xFF000000 | (uint)model.Spec.InsideColour), (model.Marking, MarkingColour), (model.Rooms, 0xFF5A5048), (model.Curtains, 0xFFC4BAA6), (model.Spec.Closed ? new HallMesh() : model.Glass, 0xFF4A5C6E), (model.Spec.Closed ? model.Wood : new HallMesh(), 0xFF7A5636), (model.Facade, 0xFF000000 | (uint)model.Spec.WallColour), (model.Tiles, 0xFF000000 | (uint)model.Spec.RoofColour), (model.Paint, null), (closed, null) })
            for (int i = 0; i < mesh.Indices.Count; i += 3)
            {
                var v = new[] { mesh.Vertices[mesh.Indices[i]], mesh.Vertices[mesh.Indices[i + 1]], mesh.Vertices[mesh.Indices[i + 2]] };
                if (Vector3.Dot(v[0].Normal, eye) <= 0) continue;
                var colour = new SKColor(fixedColour ?? colours[(int)(v[0].Uv.X * 4)]);
                float shade = 0.55f + 0.45f * MathF.Max(0, Vector3.Dot(v[0].Normal, light));
                if (model.Spec.House && mesh == model.Inside) continue;       // never seen from outside
                faces.Add(([.. v.Select(p => Vector3.Dot(p.P, eye))],
                    [.. v.Select(p => new Vector2(Vector3.Dot(p.P, right), -Vector3.Dot(p.P, up)))],
                    new SKColor((byte)(colour.Red * shade), (byte)(colour.Green * shade), (byte)(colour.Blue * shade))));
            }
        var min = faces.SelectMany(f => f.Points).Aggregate(Vector2.Min);
        var max = faces.SelectMany(f => f.Points).Aggregate(Vector2.Max);
        float scale = size * 0.92f / MathF.Max(max.X - min.X, max.Y - min.Y);
        var shift = new Vector2(size / 2f) - (min + max) / 2 * scale;

        // drawn twice as large and scaled down, which smooths the edges
        int wide = size * 2;
        var pixels = new SKColor[wide * wide];
        var nearest = new float[wide * wide];
        Array.Fill(pixels, new SKColor(0x26, 0x2B, 0x30));
        Array.Fill(nearest, float.MinValue);
        foreach (var (depths, points, colour) in faces)
        {
            var p = points.Select(q => (q * scale + shift) * 2).ToArray();
            float area = Cross(p[1] - p[0], p[2] - p[0]);
            if (MathF.Abs(area) < 1e-6f) continue;
            var low = Vector2.Max(Vector2.Min(p[0], Vector2.Min(p[1], p[2])), Vector2.Zero);
            var high = Vector2.Min(Vector2.Max(p[0], Vector2.Max(p[1], p[2])), new(wide - 1));
            for (int y = (int)low.Y; y <= (int)high.Y; y++)
                for (int x = (int)low.X; x <= (int)high.X; x++)
                {
                    var at = new Vector2(x + 0.5f, y + 0.5f);
                    float a = Cross(p[2] - p[1], at - p[1]) / area, b = Cross(p[0] - p[2], at - p[2]) / area, c = 1 - a - b;
                    if (a < -1e-4f || b < -1e-4f || c < -1e-4f) continue;
                    float depth = a * depths[0] + b * depths[1] + c * depths[2];
                    if (depth <= nearest[y * wide + x]) continue;
                    (nearest[y * wide + x], pixels[y * wide + x]) = (depth, colour);
                }
        }
        using var large = new SKBitmap(new SKImageInfo(wide, wide, SKColorType.Rgba8888, SKAlphaType.Premul)) { Pixels = pixels };
        return large.Resize(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear));

        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    }

    /// <summary>What the user is told after saving.</summary>
    public static string Summary(HallSpec spec) =>
        L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Gebäude → Hallen.");
}
