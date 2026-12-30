using PdaStudio.Text;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using PdaStudio.Core;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

public enum AssetKind { Road, Track, Bridge, Trees, Lamps, Shrines, Sidewalks, Houses }

/// <summary>
/// Test pieces of road and field way as i3D files, to be looked at in the GIANTS Editor before whole networks
/// are written. The meshes are built like the game's own: 4 m wide, one texture repeat every 16 m, a terrain
/// decal without collision; bridges are solid. Materials are read from the installed game, textures are only referenced.
/// </summary>
public static class I3dAssets
{
    private const float Width = 4, Repeat = 16;

    private sealed record Vertex(Vector3 P, Vector2 Uv, string? Colour, Vector3? Normal = null);

    // as the game's own drivable roads have it (mapEU)
    private const string Solid = "static=\"true\" collisionFilterGroup=\"0x601c\" collisionFilterMask=\"0xfffffbff\" ";
    private const string Decal = "clipDistance=\"800\" castsShadows=\"false\" receiveShadows=\"true\" terrainDecal=\"true\" decalLayer=\"1\"";

    /// <summary>What a road network export needs: the roads of the map and the ground they lie on.</summary>
    public sealed record Network(IReadOnlyList<Road> Roads, IReadOnlyList<Bridge> Bridges, Terrain Terrain)
    {
        public IReadOnlyList<Vector2> Trees { get; init; } = [];
        public IReadOnlyList<Village> Villages { get; init; } = [];
        public IReadOnlyList<House> Houses { get; init; } = [];
        /// <summary>Lamps wherever houses stand beside a street, instead of inside the village areas.</summary>
        public bool LampsAtHouses { get; init; }
        /// <summary>Pavements also where houses stand beside a street and the map data names none.</summary>
        public bool SidewalksAtHouses { get; init; }
        /// <summary>Decorative houses in place of the placeholders: the user's own designs, the standard ones beside them. Null for placeholders.</summary>
        public IReadOnlyList<HallSpec>? Designs { get; init; }
    }

    public static string FileName(AssetKind kind, bool network = false) => (kind, network) switch
    {
        (AssetKind.Road, false) => "strasse_teststueck.i3d",
        (AssetKind.Track, false) => "feldweg_teststueck.i3d",
        (AssetKind.Road, true) => "strassennetz_asphalt.i3d",
        (AssetKind.Bridge, _) => "bruecken.i3d",
        (AssetKind.Trees, _) => "baeume.i3d",
        (AssetKind.Lamps, _) => "laternen.i3d",
        (AssetKind.Shrines, _) => "bildstoecke.i3d",
        (AssetKind.Sidewalks, _) => "gehwege.i3d",
        (AssetKind.Houses, _) => "haeuser.i3d",
        _ => "strassennetz_feldwege.i3d",
    };

    private static OwnTexture? Own(AssetKind kind, MapEdits edits) => kind switch
    {
        AssetKind.Road => edits.RoadTexture,
        AssetKind.Track => edits.TrackTexture,
        _ => null,
    };

    /// <summary>Bridges only exist as part of a network; there is no test piece of them.</summary>
    private static IEnumerable<AssetKind> Possible(IEnumerable<AssetKind> kinds, bool network) =>
        kinds.Where(k => network || k is AssetKind.Road or AssetKind.Track);

    /// <summary>Every file an export would write, so that the user can be asked before one is replaced.</summary>
    public static List<string> Targets(string folder, IEnumerable<AssetKind> kinds, MapEdits edits, bool network = false) =>
        Possible(kinds, network).SelectMany(kind => kind == AssetKind.Bridge
            ? new[] { Path.Combine(folder, FileName(kind, network)) }.Concat(
                new[] { AssetKind.Road, AssetKind.Track }.Where(k => Own(k, edits) is not null)
                    .Select(k => Path.Combine(folder, "textures", TextureName(k, Own(k, edits)!))))
            : kind == AssetKind.Houses
                ? new[] { Path.Combine(folder, FileName(kind, network)), Path.Combine(folder, "textures", HouseModels.Texture) }
            : Own(kind, edits) is { } own
                ? new[] { Path.Combine(folder, FileName(kind, network)), Path.Combine(folder, "textures", TextureName(kind, own)) }
                : [Path.Combine(folder, FileName(kind, network))])
            .Distinct().ToList();

    /// <summary>The files of an export, built but not yet written.</summary>
    public sealed record Prepared(List<(string Path, byte[] Content)> Files, List<string> Notes)
    {
        /// <summary>Files that exist and would get other content: only these need the user's consent.</summary>
        public List<string> Replaced => [.. Files.Where(f => File.Exists(f.Path) && !Same(f.Path, f.Content)).Select(f => f.Path)];

        /// <summary>Writes what is new or different; a file that already holds exactly this is kept. Returns how many were kept.</summary>
        public int Write()
        {
            int kept = 0;
            foreach (var (path, content) in Files)
            {
                if (File.Exists(path) && Same(path, content)) { kept++; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, content);
            }
            return kept;
        }

        private static bool Same(string path, byte[] content) =>
            new FileInfo(path).Length == content.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(content);
    }

    /// <summary>
    /// Writes test pieces, or with <paramref name="network"/> all roads of the map.
    /// Returns remarks for the user (empty if there are none).
    /// </summary>
    public static List<string> Export(string folder, IReadOnlyList<AssetKind> kinds, string? gameFolder, MapEdits edits, bool overwrite,
                                      Network? network = null)
    {
        if (kinds.Count == 0) throw new InvalidOperationException(L.T("Es ist keine Kategorie ausgewählt."));
        if (!overwrite && Targets(folder, kinds, edits, network is not null).FirstOrDefault(File.Exists) is { } there)
            throw new IOException(L.F($"Diese Datei gibt es schon: {there}"));
        var prepared = Prepare(folder, kinds, gameFolder, edits, network);
        prepared.Write();
        return prepared.Notes;
    }

    /// <summary>Everything is built before anything is written, so that a failure leaves nothing half done.</summary>
    public static Prepared Prepare(string folder, IReadOnlyList<AssetKind> kinds, string? gameFolder, MapEdits edits, Network? network = null)
    {
        if (kinds.Count == 0) throw new InvalidOperationException(L.T("Es ist keine Kategorie ausgewählt."));
        var files = new List<(string Path, byte[] Content)>();
        var notes = new List<string>();
        XElement? game = null;
        // a material of the game, or one with the user's own texture, which is then written beside the file
        (XElement, List<XElement>) Surface(AssetKind of, string name)
        {
            if (Own(of, edits) is not { } own) return GameMaterial(game ??= GameMap(gameFolder), of == AssetKind.Road ? "sideRoads_mat" : "dirtRoad02_mat");
            var texture = TextureName(of, own);
            var target = Path.Combine(folder, "textures", texture);
            if (files.All(f => f.Path != target)) files.Add((target, TextureBytes(own, texture, notes)));
            return PlainMaterial(name, "textures/" + texture);
        }
        (XElement, List<XElement>) Concrete() => GameMaterial(game ??= GameMap(gameFolder), "concreteGenericEroded_mat");

        foreach (var kind in Possible(kinds, network is not null))
        {
            var name = Path.GetFileNameWithoutExtension(FileName(kind, network is not null));
            if (kind is AssetKind.Trees or AssetKind.Lamps or AssetKind.Shrines)
            {
                var placed = kind switch
                {
                    AssetKind.Trees => Scenery.Vegetation(network!), AssetKind.Lamps => Scenery.Lamps(network!), _ => Scenery.Shrines(network!),
                };
                var what = kind switch { AssetKind.Trees => L.T("Bäume"), AssetKind.Lamps => L.T("Laternen"), _ => L.T("Bildstöcke") };
                if (placed.Count == 0) { notes.Add(L.F($"Keine {what} zu setzen.")); continue; }
                if (gameFolder is null) throw new InvalidOperationException(L.T("Für die Modelle wird der Spielordner gebraucht. Wähle ihn auf der Startseite."));
                files.Add((Path.Combine(folder, FileName(kind, true)), Encoding.Latin1.GetBytes(Scenery.Xml(name, placed, gameFolder))));
                notes.Add($"{placed.Count} {what}");
                continue;
            }
            var materials = new List<(XElement, List<XElement>)>();
            List<Part> parts;
            if (kind == AssetKind.Sidewalks)
            {
                var shapes = Sidewalks.Build(network!.Roads, network.Bridges, network.Terrain, network.Houses, network.SidewalksAtHouses);
                if (shapes.Count == 0) { notes.Add(L.T("Keine Gehwege zu bauen: Keine Straße hat einen eingetragen.")); continue; }
                // the game's paving is a ground texture and renders black on a model; its concrete does not
                materials.Add(Concrete());
                parts = [.. shapes.Select(s => Part3D($"{(s.Kerb ? "randstein" : "gehweg")}_{s.X}_{s.Z}".Replace('-', 'm'), s.Vertices, s.Indices, 1))];
            }
            else if (kind == AssetKind.Houses)
            {
                if (network!.Houses.Count == 0) { notes.Add(L.T("Keine Häuser zu setzen.")); continue; }
                if (network.Designs is { } designs)
                {
                    var town = HallMod.Village(network.Houses, network.Roads, network.Terrain, designs);
                    files.AddRange(town.Textures.Select(t => (Path.Combine(folder, "textures", t.Name), t.Content)));
                    files.Add((Path.Combine(folder, FileName(kind, true)), town.I3d));
                    notes.Add(L.F($"Häuser: {town.Own} aus deiner Sammlung, {town.Standard} aus der Standardauswahl, {town.Plain} Platzhalter"));
                    continue;
                }
                files.Add((Path.Combine(folder, "textures", HouseModels.Texture), HouseModels.Colours()));
                materials.Add(PlainMaterial("haus", "textures/" + HouseModels.Texture));
                parts = [.. HouseModels.Build(network.Houses, network.Terrain).Select((h, i) => Part3D($"haus_{i + 1}", h.Vertices, h.Indices, 1))];
                notes.Add(L.F($"{parts.Count} Häuser"));
            }
            else if (kind == AssetKind.Bridge)
            {
                parts = [];
                var index = new Dictionary<AssetKind, int>();
                int Material(AssetKind of, Func<(XElement, List<XElement>)> make)
                {
                    if (!index.TryGetValue(of, out var at)) { materials.Add(make()); index[of] = at = materials.Count; }
                    return at;
                }
                foreach (var (span, number) in RoadStructures.Bridges(network!.Roads, network.Bridges, network.Terrain).Select((s, i) => (s, i + 1)))
                {
                    var surface = span.Track ? AssetKind.Track : AssetKind.Road;
                    var own = Own(surface, edits);
                    parts.Add(Solids($"bruecke_{number}_beton", span.Concrete, Material(AssetKind.Bridge, Concrete)));
                    var centre = Middle(span.Deck.Select(v => v.Position));
                    parts.Add(new Part($"bruecke_{number}_belag", centre,
                        [.. span.Deck.Select(v => Point(surface, own, v.Position - centre, v.Along, v.Across, v.Width))], span.DeckIndices)
                    {
                        Material = Material(surface, () => Surface(surface, "belag_" + (span.Track ? "feldweg" : "asphalt"))),
                        Look = "clipDistance=\"600\" castsShadows=\"false\" receiveShadows=\"true\"",
                    });
                }
            }
            else
            {
                var own = Own(kind, edits);
                bool gravelled = kind == AssetKind.Track && own is null && network is not null && network.Roads.Any(x => x.Kind == RoadKind.Track && x.Gravel);
                parts = network is null ? [new Part(name, Vector3.Zero, Vertices(kind, own, out var indices), indices)] : Parts(network, kind, own, gravelled ? false : null);
                if (parts.Count > 0) materials.Add(Surface(kind, name));
                if (gravelled)
                {
                    int at = materials.Count + 1;
                    var stones = Parts(network!, kind, null, true);
                    if (stones.Count > 0) materials.Add(GameMaterial(game ??= GameMap(gameFolder), "dirtRoad01_mat"));   // a ground texture shows holes on a decal
                    parts.AddRange(stones.Select(x => x with { Name = "kies" + x.Name, Material = at }));
                }
            }
            if (parts.Count == 0)
            {
                notes.Add(kind switch
                {
                    AssetKind.Road => L.T("Keine Asphaltstraßen vorhanden."), AssetKind.Track => L.T("Keine Feldwege vorhanden."),
                    _ => L.T("Keine Brücken vorhanden."),
                });
                continue;
            }
            files.Add((Path.Combine(folder, FileName(kind, network is not null)), Encoding.Latin1.GetBytes(Xml(name, parts, Merged(materials)))));
        }
        if (files.Count == 0) throw new InvalidOperationException(string.Join(" ", notes));
        return new Prepared(files, notes);
    }

    // ---------------------------------------------------------------- shape

    /// <summary>20 m straight, a curve of 60 degrees with 40 m radius, 10 m straight; a point every 2 m at most.</summary>
    private static List<(Vector2 Point, Vector2 Direction, float Distance)> CentreLine()
    {
        const float straight = 20, radius = 40, angle = MathF.PI / 3, end = 10;
        var line = new List<(Vector2, Vector2, float)>();
        for (int i = 0; i <= 10; i++) line.Add((new Vector2(0, straight * i / 10), new Vector2(0, 1), straight * i / 10));
        const int steps = 24;
        for (int i = 1; i <= steps; i++)
        {
            float a = angle * i / steps;
            line.Add((new Vector2(radius * (1 - MathF.Cos(a)), straight + radius * MathF.Sin(a)), new Vector2(MathF.Sin(a), MathF.Cos(a)), straight + radius * a));
        }
        var (last, direction, distance) = line[^1];
        for (int i = 1; i <= 5; i++) line.Add((last + direction * (end * i / 5), direction, distance + end * i / 5));
        return line;
    }

    /// <summary>
    /// Texture coordinates and vertex colour of a point of a road. The game's texture spans the width once and repeats
    /// every four widths; an own texture repeats in both directions alike.
    /// </summary>
    private static Vertex Point(AssetKind kind, OwnTexture? own, Vector3 position, float along, float across, float width)
    {
        if (own is not null) return new Vertex(position, new Vector2(along / own.Metres, (across + width / 2) / own.Metres), null);
        // as in the game: its side roads mix a second texture into the middle
        bool middle = kind == AssetKind.Road && MathF.Abs(across) < width / 2 - 0.01f;
        return new Vertex(position, new Vector2(along / (width * Repeat / Width), (across + width / 2) / width), middle ? "1 0 0 1" : "0 1 0 1");
    }

    /// <summary>The test piece: three vertices across.</summary>
    private static List<Vertex> Vertices(AssetKind kind, OwnTexture? own, out List<int> indices)
    {
        var vertices = new List<Vertex>();
        foreach (var (point, direction, distance) in CentreLine())
        {
            var side = new Vector2(direction.Y, -direction.X);
            for (int i = -1; i <= 1; i++)
            {
                var p = point + side * (Width / 2 * i);
                vertices.Add(Point(kind, own, new Vector3(p.X, 0, p.Y), distance, Width / 2 * i, Width));
            }
        }
        indices = [];
        for (int row = 0; row + 1 < vertices.Count / 3; row++)
        for (int i = 0; i < 2; i++)
        {
            int a = row * 3 + i, b = a + 1, c = a + 3, d = c + 1;
            foreach (var (x, y, z) in new[] { (a, b, c), (b, d, c) })
            {
                // all faces look up
                bool up = Vector3.Cross(vertices[y].P - vertices[x].P, vertices[z].P - vertices[x].P).Y >= 0;
                indices.AddRange([x, up ? y : z, up ? z : y]);
            }
        }
        return vertices;
    }

    /// <summary>One shape per tile, placed at the tile's middle, so that the game draws only what is near.</summary>
    private static List<Part> Parts(Network network, AssetKind kind, OwnTexture? own, bool? gravel = null) =>
        RoadNetworkMesh.Build(network.Roads, network.Bridges, road => road.Kind == RoadKind.Track == (kind == AssetKind.Track), gravel)
            .Select(tile => new Part(
                $"{(kind == AssetKind.Road ? "asphalt" : "feldweg")}_{tile.X}_{tile.Z}".Replace('-', 'm'), tile.Centre,
                [.. tile.Vertices.Select(v => Point(kind, own, v.Position - tile.Centre, v.Along, v.Across, v.Width))], tile.Indices))
            .ToList();

    private static Vector3 Middle(IEnumerable<Vector3> points)
    {
        var all = points.ToList();
        return (all.Aggregate(new Vector3(float.MaxValue), Vector3.Min) + all.Aggregate(new Vector3(float.MinValue), Vector3.Max)) / 2;
    }

    /// <summary>A solid shape of its own, placed at its middle.</summary>
    private static Part Part3D(string name, IReadOnlyList<(Vector3 P, Vector2 Uv, Vector3 Normal)> vertices, List<int> indices, int material)
    {
        var centre = Middle(vertices.Select(v => v.P));
        return new Part(name, centre, [.. vertices.Select(v => new Vertex(v.P - centre, v.Uv, null, v.Normal))], indices)
        {
            Material = material,
            Look = Solid + "clipDistance=\"600\" castsShadows=\"true\" receiveShadows=\"true\"",
        };
    }

    /// <summary>A part made of concrete that vehicles collide with.</summary>
    private static Part Solids(string name, RoadStructures.Solid solid, int material)
    {
        var centre = Middle(solid.Vertices.Select(v => v.Position));
        return new Part(name, centre, [.. solid.Vertices.Select(v => new Vertex(v.Position - centre, v.Uv, null, v.Normal))], solid.Indices)
        {
            Material = material,
            Look = Solid + "clipDistance=\"600\" castsShadows=\"true\" receiveShadows=\"true\"",
        };
    }

    // ---------------------------------------------------------------- material

    /// <summary>Several materials in one file: their files numbered through, each material by its place.</summary>
    private static (List<XElement> Materials, List<XElement> Files) Merged(List<(XElement Material, List<XElement> Files)> all)
    {
        var materials = new List<XElement>();
        var files = new List<XElement>();
        foreach (var (material, own) in all)
        {
            var copy = new XElement(material);
            var ids = new Dictionary<string, string>();
            foreach (var file in own)
            {
                var path = (string)file.Attribute("filename")!;
                var id = files.FirstOrDefault(f => (string)f.Attribute("filename")! == path)?.Attribute("fileId")!.Value;
                if (id is null)
                {
                    var added = new XElement(file);
                    added.SetAttributeValue("fileId", id = (files.Count + 1).ToString());
                    files.Add(added);
                }
                ids[(string)file.Attribute("fileId")!] = id;
            }
            foreach (var attribute in copy.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName is "fileId" or "customShaderId").ToList())
                attribute.Value = ids[attribute.Value];
            copy.SetAttributeValue("materialId", materials.Count + 1);
            materials.Add(copy);
        }
        return (materials, files);
    }

    private static XElement GameMap(string? gameFolder)
    {
        var file = gameFolder is null ? null : Path.Combine(gameFolder, "data", "maps", "mapEU", "mapEU.i3d");
        if (file is null || !File.Exists(file))
            throw new InvalidOperationException(L.T("Für die Straßenmaterialien wird der Spielordner gebraucht. Wähle ihn auf der Startseite."));
        return XDocument.Load(file).Root!;
    }

    /// <summary>The game's material with its files, numbered anew.</summary>
    private static (XElement Material, List<XElement> Files) GameMaterial(XElement game, string name)
    {
        var source = game.Element("Materials")!.Elements("Material").FirstOrDefault(m =>
                         (string?)m.Attribute("name") == name
                         && (name.StartsWith("concrete", StringComparison.Ordinal) || m.Attribute("customShaderId") is not null))
                     ?? throw new InvalidDataException(L.F($"Das Spielmaterial {name} wurde in der mapEU nicht gefunden."));
        var all = game.Element("Files")!.Elements("File").ToDictionary(f => (string)f.Attribute("fileId")!);
        var material = new XElement(source);
        var ids = new Dictionary<string, string>();
        var files = new List<XElement>();
        foreach (var attribute in material.DescendantsAndSelf().Attributes()
                     .Where(a => a.Name.LocalName is "fileId" or "customShaderId").ToList())
        {
            if (!ids.TryGetValue(attribute.Value, out var id))
            {
                ids[attribute.Value] = id = (ids.Count + 1).ToString();
                var file = new XElement(all[attribute.Value]);
                file.SetAttributeValue("fileId", id);
                files.Add(file);
            }
            attribute.Value = id;
        }
        material.SetAttributeValue("materialId", "1");
        return (material, files);
    }

    private static (XElement Material, List<XElement> Files) PlainMaterial(string name, string texture)
    {
        XElement File(int id, string path, bool relative) => new("File", new XAttribute("fileId", id), new XAttribute("filename", path),
            relative ? new XAttribute("relativePath", "true") : null);
        var material = new XElement("Material", new XAttribute("name", name + "_mat"), new XAttribute("materialId", 1),
            new XElement("Texture", new XAttribute("fileId", 1)),
            new XElement("Normalmap", new XAttribute("fileId", 2)),
            new XElement("Glossmap", new XAttribute("fileId", 3)));
        return (material, [File(1, texture, true), File(2, "$data/shared/default_normal.png", false), File(3, "$data/shared/default_specular.png", false)]);
    }

    // ---------------------------------------------------------------- textures

    private static string TextureName(AssetKind kind, OwnTexture own)
    {
        var stem = new string(Path.GetFileNameWithoutExtension(own.Name).Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').ToArray());
        var extension = File.Exists(own.File) && own.File.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ? ".dds" : ".png";
        return (kind == AssetKind.Road ? "strasse_" : "feldweg_") + (stem.Length > 0 ? stem : "textur") + extension;
    }

    /// <summary>The original file where it still is (other formats as PNG), else the small copy of the project.</summary>
    private static byte[] TextureBytes(OwnTexture own, string name, List<string> notes)
    {
        byte[] bytes;
        if (!File.Exists(own.File))
        {
            bytes = own.Png;
            notes.Add(L.F($"{own.Name}: Die Originaldatei fehlt. Exportiert wurde die kleine Kopie aus dem Projekt."));
        }
        else if (name.EndsWith(".dds", StringComparison.Ordinal) || own.File.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            bytes = File.ReadAllBytes(own.File);
        else
        {
            using var bitmap = SKBitmap.Decode(own.File) ?? throw new InvalidDataException(L.F($"{own.Name} kann nicht gelesen werden."));
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            bytes = png.ToArray();
        }
        int width, height;
        if (name.EndsWith(".dds", StringComparison.Ordinal))
            (height, width) = (BitConverter.ToInt32(bytes, 12), BitConverter.ToInt32(bytes, 16));
        else
        {
            using var stream = new SKMemoryStream(bytes);
            using var codec = SKCodec.Create(stream);
            (width, height) = (codec.Info.Width, codec.Info.Height);
        }
        if (!BitOperations.IsPow2(width) || !BitOperations.IsPow2(height))
            notes.Add(L.F($"{own.Name}: {width} × {height} Pixel. Das Spiel braucht Zweierpotenzen (z. B. 1024 × 1024)."));
        return bytes;
    }

    // ---------------------------------------------------------------- i3d

    private sealed record Part(string Name, Vector3 Position, List<Vertex> Vertices, List<int> Indices)
    {
        /// <summary>Which of the file's materials, counted from 1.</summary>
        public int Material { get; init; } = 1;
        /// <summary>The attributes of the shape in the scene.</summary>
        public string Look { get; init; } = Decal;
    }

    private static string Xml(string name, List<Part> parts, (List<XElement> Materials, List<XElement> Files) material)
    {
        var c = CultureInfo.InvariantCulture;
        string N(float v) => v.ToString("0.#####", c);

        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>\n");
        text.Append($"<i3D name=\"{name}\" version=\"1.6\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"http://i3d.giants.ch/schema/i3d-1.6.xsd\">\n");
        text.Append("  <Asset>\n    <Export program=\"PDA Studio\" version=\"1\"/>\n  </Asset>\n");
        text.Append("  <Files>\n");
        foreach (var file in material.Files) text.Append("    ").Append(file.ToString(SaveOptions.DisableFormatting)).Append('\n');
        text.Append("  </Files>\n  <Materials>\n");
        foreach (var one in material.Materials) text.Append("    ").Append(one).Append('\n');
        text.Append("  </Materials>\n");
        text.Append("  <Shapes>\n");
        for (int n = 0; n < parts.Count; n++)
        {
            var (part, _, vertices, indices) = parts[n];
            bool withColour = vertices[0].Colour is not null;
            var min = vertices.Aggregate(new Vector3(float.MaxValue), (a, v) => Vector3.Min(a, v.P));
            var max = vertices.Aggregate(new Vector3(float.MinValue), (a, v) => Vector3.Max(a, v.P));
            var centre = (min + max) / 2;
            text.Append(c, $"    <IndexedTriangleSet name=\"{part}\" shapeId=\"{n + 1}\" bvCenter=\"{N(centre.X)} {N(centre.Y)} {N(centre.Z)}\" bvRadius=\"{N(Vector3.Distance(centre, max))}\">\n");
            text.Append(c, $"      <Vertices count=\"{vertices.Count}\" normal=\"true\" uv0=\"true\"{(withColour ? " color=\"true\"" : "")} tangent=\"true\">\n");
            foreach (var v in vertices)
                text.Append($"        <v p=\"{N(v.P.X)} {N(v.P.Y)} {N(v.P.Z)}\" n=\"{(v.Normal is { } up ? $"{N(up.X)} {N(up.Y)} {N(up.Z)}" : "0 1 0")}\" t0=\"{N(v.Uv.X)} {N(v.Uv.Y)}\"{(withColour ? $" c=\"{v.Colour}\"" : "")}/>\n");
            text.Append(c, $"      </Vertices>\n      <Triangles count=\"{indices.Count / 3}\">\n");
            for (int i = 0; i < indices.Count; i += 3) text.Append(c, $"        <t vi=\"{indices[i]} {indices[i + 1]} {indices[i + 2]}\"/>\n");
            text.Append(c, $"      </Triangles>\n      <Subsets count=\"1\">\n        <Subset firstVertex=\"0\" numVertices=\"{vertices.Count}\" firstIndex=\"0\" numIndices=\"{indices.Count}\"/>\n      </Subsets>\n");
            text.Append("    </IndexedTriangleSet>\n");
        }
        text.Append("  </Shapes>\n  <Scene>\n");
        // one piece stands alone; several are kept together in a group
        if (parts.Count > 1) text.Append($"    <TransformGroup name=\"{name}\" nodeId=\"1\">\n");
        for (int n = 0; n < parts.Count; n++)
        {
            var at = parts[n].Position;
            var moved = at == Vector3.Zero ? "" : $" translation=\"{N(at.X)} {N(at.Y)} {N(at.Z)}\"";
            text.Append(c, $"    <Shape name=\"{parts[n].Name}\" shapeId=\"{n + 1}\" nodeId=\"{(parts.Count > 1 ? n + 2 : 1)}\"{moved} {parts[n].Look} materialIds=\"{parts[n].Material}\"/>\n");
        }
        if (parts.Count > 1) text.Append("    </TransformGroup>\n");
        text.Append("  </Scene>\n</i3D>\n");
        return text.ToString();
    }
}
