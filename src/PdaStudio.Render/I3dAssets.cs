using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using PdaStudio.Core;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

public enum AssetKind { Road, Track }

/// <summary>
/// Test pieces of road and field way as i3D files, to be looked at in the GIANTS Editor before whole networks
/// are written. The meshes are built like the game's own: 4 m wide, one texture repeat every 16 m, a terrain
/// decal without collision. Materials are read from the installed game, textures are only referenced.
/// </summary>
public static class I3dAssets
{
    private const float Width = 4, Repeat = 16;

    private sealed record Vertex(Vector3 P, Vector2 Uv, string? Colour);

    /// <summary>What a road network export needs: the roads of the map and the ground they lie on.</summary>
    public sealed record Network(IReadOnlyList<Road> Roads, IReadOnlyList<Bridge> Bridges, Terrain Terrain);

    public static string FileName(AssetKind kind, bool network = false) => (kind, network) switch
    {
        (AssetKind.Road, false) => "strasse_teststueck.i3d",
        (AssetKind.Track, false) => "feldweg_teststueck.i3d",
        (AssetKind.Road, true) => "strassennetz_asphalt.i3d",
        _ => "strassennetz_feldwege.i3d",
    };

    private static OwnTexture? Own(AssetKind kind, MapEdits edits) => kind == AssetKind.Road ? edits.RoadTexture : edits.TrackTexture;

    /// <summary>Every file an export would write, so that the user can be asked before one is replaced.</summary>
    public static List<string> Targets(string folder, IEnumerable<AssetKind> kinds, MapEdits edits, bool network = false) =>
        kinds.SelectMany(kind => Own(kind, edits) is { } own
                ? new[] { Path.Combine(folder, FileName(kind, network)), Path.Combine(folder, "textures", TextureName(kind, own)) }
                : [Path.Combine(folder, FileName(kind, network))])
            .ToList();

    /// <summary>
    /// Writes test pieces, or with <paramref name="network"/> all roads of the map.
    /// Returns remarks for the user (empty if there are none).
    /// </summary>
    public static List<string> Export(string folder, IReadOnlyList<AssetKind> kinds, string? gameFolder, MapEdits edits, bool overwrite,
                                      Network? network = null)
    {
        if (kinds.Count == 0) throw new InvalidOperationException("Es ist keine Kategorie ausgewählt.");
        if (!overwrite && Targets(folder, kinds, edits, network is not null).FirstOrDefault(File.Exists) is { } there)
            throw new IOException($"Diese Datei gibt es schon: {there}");

        // everything is built first, so that a failure leaves nothing half written
        var files = new List<(string Path, byte[] Content)>();
        var notes = new List<string>();
        XElement? game = null;
        foreach (var kind in kinds)
        {
            var name = Path.GetFileNameWithoutExtension(FileName(kind, network is not null));
            var own = Own(kind, edits);
            var parts = network is null ? [new Part(name, Vector3.Zero, Vertices(kind, own, out var indices), indices)] : Parts(network, kind, own);
            if (parts.Count == 0)
            {
                notes.Add(kind == AssetKind.Road ? "Keine Asphaltstraßen vorhanden." : "Keine Feldwege vorhanden.");
                continue;
            }
            (XElement, List<XElement>) material;
            if (own is not null)
            {
                var texture = TextureName(kind, own);
                files.Add((Path.Combine(folder, "textures", texture), TextureBytes(own, texture, notes)));
                material = PlainMaterial(name, "textures/" + texture);
            }
            else material = GameMaterial(game ??= GameMap(gameFolder), kind);
            files.Add((Path.Combine(folder, FileName(kind, network is not null)), Encoding.Latin1.GetBytes(Xml(name, parts, material, withColour: own is null))));
        }
        if (files.Count == 0) throw new InvalidOperationException(string.Join(" ", notes));
        foreach (var (path, content) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }
        return notes;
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
    private static List<Part> Parts(Network network, AssetKind kind, OwnTexture? own) =>
        RoadNetworkMesh.Build(network.Roads, network.Bridges, network.Terrain, road => road.Kind == RoadKind.Track == (kind == AssetKind.Track))
            .Select(tile => new Part(
                $"{(kind == AssetKind.Road ? "asphalt" : "feldweg")}_{tile.X}_{tile.Z}".Replace('-', 'm'), tile.Centre,
                [.. tile.Vertices.Select(v => Point(kind, own, v.Position - tile.Centre, v.Along, v.Across, v.Width))], tile.Indices))
            .ToList();

    // ---------------------------------------------------------------- material

    private static XElement GameMap(string? gameFolder)
    {
        var file = gameFolder is null ? null : Path.Combine(gameFolder, "data", "maps", "mapEU", "mapEU.i3d");
        if (file is null || !File.Exists(file))
            throw new InvalidOperationException("Für die Straßenmaterialien wird der Spielordner gebraucht. Wähle ihn auf der Startseite.");
        return XDocument.Load(file).Root!;
    }

    /// <summary>The game's material with its files, numbered anew.</summary>
    private static (XElement Material, List<XElement> Files) GameMaterial(XElement game, AssetKind kind)
    {
        var name = kind == AssetKind.Road ? "sideRoads_mat" : "dirtRoad02_mat";
        var source = game.Element("Materials")!.Elements("Material").FirstOrDefault(m =>
                         (string?)m.Attribute("name") == name && m.Attribute("customShaderId") is not null)
                     ?? throw new InvalidDataException($"Das Spielmaterial {name} wurde in der mapEU nicht gefunden.");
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
            notes.Add($"{own.Name}: Die Originaldatei fehlt. Exportiert wurde die kleine Kopie aus dem Projekt.");
        }
        else if (name.EndsWith(".dds", StringComparison.Ordinal) || own.File.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            bytes = File.ReadAllBytes(own.File);
        else
        {
            using var bitmap = SKBitmap.Decode(own.File) ?? throw new InvalidDataException($"{own.Name} kann nicht gelesen werden.");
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
            notes.Add($"{own.Name}: {width} × {height} Pixel. Das Spiel braucht Zweierpotenzen (z. B. 1024 × 1024).");
        return bytes;
    }

    // ---------------------------------------------------------------- i3d

    private sealed record Part(string Name, Vector3 Position, List<Vertex> Vertices, List<int> Indices);

    private static string Xml(string name, List<Part> parts, (XElement Material, List<XElement> Files) material, bool withColour)
    {
        var c = CultureInfo.InvariantCulture;
        string N(float v) => v.ToString("0.#####", c);

        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>\n");
        text.Append($"<i3D name=\"{name}\" version=\"1.6\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"http://i3d.giants.ch/schema/i3d-1.6.xsd\">\n");
        text.Append("  <Asset>\n    <Export program=\"PDA Studio\" version=\"1\"/>\n  </Asset>\n");
        text.Append("  <Files>\n");
        foreach (var file in material.Files) text.Append("    ").Append(file.ToString(SaveOptions.DisableFormatting)).Append('\n');
        text.Append("  </Files>\n  <Materials>\n    ").Append(material.Material).Append("\n  </Materials>\n");
        text.Append("  <Shapes>\n");
        for (int n = 0; n < parts.Count; n++)
        {
            var (part, _, vertices, indices) = parts[n];
            var min = vertices.Aggregate(new Vector3(float.MaxValue), (a, v) => Vector3.Min(a, v.P));
            var max = vertices.Aggregate(new Vector3(float.MinValue), (a, v) => Vector3.Max(a, v.P));
            var centre = (min + max) / 2;
            text.Append(c, $"    <IndexedTriangleSet name=\"{part}\" shapeId=\"{n + 1}\" bvCenter=\"{N(centre.X)} {N(centre.Y)} {N(centre.Z)}\" bvRadius=\"{N(Vector3.Distance(centre, max))}\">\n");
            text.Append(c, $"      <Vertices count=\"{vertices.Count}\" normal=\"true\" uv0=\"true\"{(withColour ? " color=\"true\"" : "")} tangent=\"true\">\n");
            foreach (var v in vertices)
                text.Append($"        <v p=\"{N(v.P.X)} {N(v.P.Y)} {N(v.P.Z)}\" n=\"0 1 0\" t0=\"{N(v.Uv.X)} {N(v.Uv.Y)}\"{(withColour ? $" c=\"{v.Colour}\"" : "")}/>\n");
            text.Append(c, $"      </Vertices>\n      <Triangles count=\"{indices.Count / 3}\">\n");
            for (int i = 0; i < indices.Count; i += 3) text.Append(c, $"        <t vi=\"{indices[i]} {indices[i + 1]} {indices[i + 2]}\"/>\n");
            text.Append(c, $"      </Triangles>\n      <Subsets count=\"1\">\n        <Subset firstVertex=\"0\" numVertices=\"{vertices.Count}\" firstIndex=\"0\" numIndices=\"{indices.Count}\"/>\n      </Subsets>\n");
            text.Append("    </IndexedTriangleSet>\n");
        }
        text.Append("  </Shapes>\n  <Scene>\n");
        const string look = "clipDistance=\"800\" castsShadows=\"false\" receiveShadows=\"true\" terrainDecal=\"true\" decalLayer=\"1\" materialIds=\"1\"";
        // one piece stands alone; several are kept together in a group
        if (parts.Count > 1) text.Append($"    <TransformGroup name=\"{name}\" nodeId=\"1\">\n");
        for (int n = 0; n < parts.Count; n++)
        {
            var at = parts[n].Position;
            var moved = at == Vector3.Zero ? "" : $" translation=\"{N(at.X)} {N(at.Y)} {N(at.Z)}\"";
            text.Append(c, $"    <Shape name=\"{parts[n].Name}\" shapeId=\"{n + 1}\" nodeId=\"{(parts.Count > 1 ? n + 2 : 1)}\"{moved} {look}/>\n");
        }
        if (parts.Count > 1) text.Append("    </TransformGroup>\n");
        text.Append("  </Scene>\n</i3D>\n");
        return text.ToString();
    }
}
