using PdaStudio.Text;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PdaStudio.Core.Shapes;

namespace PdaStudio.Core;

/// <summary>Turns a map mod into a <see cref="MapModel"/>. Never writes to the source.</summary>
public sealed partial class MapAnalyzer(MapSource source, IReadOnlyDictionary<string, SurfaceKind>? assigned = null)
{
    private sealed class Scene
    {
        public required XElement Root;
        public required string Dir;
        public required Dictionary<string, string> Files;
        public required Dictionary<string, Material> Materials;
        public ShapesFile? Shapes;
    }

    private sealed record Job(ShapesFile Shapes, uint ShapeId, Matrix4x4 World, Material[] Materials, SurfaceKind[] Kinds, string NodeName, string SourceName, bool ObjectsOnly, bool Renderable, Repaint? Repaint)
    {
        /// <summary>Where the parts of a merged model stand; null for a part that is hidden.</summary>
        public Matrix4x4?[]? Parts { get; init; }
    }

    private readonly Dictionary<string, Dictionary<string, string>> _noAttributes = [];

    private readonly List<Job> _jobs = [];
    private readonly Dictionary<string, Scene?> _referenced = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(int, int)> _trees = [];
    private readonly List<(XElement Node, Matrix4x4 World)> _fieldNodes = [];
    private readonly Dictionary<string, float> _unclassified = new();
    private int _referenceTrees, _meshTrees;
    private MapModel _model = null!;

    /// <summary>Referenced i3d files worth following: they can contain road, bridge or water geometry.</summary>
    [GeneratedRegex("creek|road|street|strasse|water|river|bridge|bruecke|kreuzung|junction|fluss|bach|teich|pond|lake", RegexOptions.IgnoreCase)]
    private static partial Regex GeometryReference();

    [GeneratedRegex("tree|spruce|pine|oak|beech|birch|maple|aspen|poplar|willow|tilia|betula|fir|larch|cherry|serviceberry|boxelder|hickory|sequoia|apple|plum|elm|ash_|cypress|cedar", RegexOptions.IgnoreCase)]
    private static partial Regex TreeName();

    /// <summary>map.xml usually names a .png while the mod ships the compiled .dds of the same name.</summary>
    private string? FindPdaImage(string? reference)
    {
        if (reference is null || reference.StartsWith('$')) return null;
        var dds = Path.ChangeExtension(reference, ".dds").Replace('\\', '/');
        return source.Exists(dds) ? dds : null;
    }

    public MapModel Analyze()
    {
        var total = Stopwatch.StartNew();
        var modDesc = Xml("modDesc.xml") ?? throw new InvalidDataException(L.T("Keine modDesc.xml gefunden. Ist das ein Map-Mod?"));
        var mapEntry = modDesc.Root!.Element("maps")?.Element("map")
                       ?? throw new InvalidDataException(L.T("Die modDesc.xml enthält keine Map."));
        var configPath = source.Resolve("", (string?)mapEntry.Attribute("configFilename") ?? "")!;
        var config = (Xml(configPath) ?? throw new InvalidDataException(L.F($"Map-Datei fehlt: {configPath}"))).Root!;

        float size = Number(config.Attribute("width")?.Value, 2048);
        _model = new MapModel { Name = Path.GetFileNameWithoutExtension(source.Location.TrimEnd('/', '\\')), Size = size };
        _model.PdaImagePath = FindPdaImage(source.Resolve("", (string?)config.Attribute("imageFilename") ?? ""));
        var report = _model.Report;

        // References in map.xml are relative to the mod root.
        var i3dPath = source.Resolve("", config.Element("filename")?.Value ?? "")!;
        var scene = LoadScene(i3dPath) ?? throw new InvalidDataException(L.F($"i3d fehlt: {i3dPath}"));

        ReadTerrain(scene, i3dPath);

        var sceneNode = scene.Root.Element("Scene")!;
        var userAttributes = scene.Root.Element("UserAttributes")?.Elements("UserAttribute")
            .ToDictionary(u => (string)u.Attribute("nodeId")!, u => u.Elements("Attribute")
                .ToDictionary(a => (string)a.Attribute("name")!, a => (string?)a.Attribute("value") ?? ""))
            ?? [];
        foreach (var child in sceneNode.Elements())
            Walk(scene, child, Matrix4x4.Identity, userAttributes, Path.GetFileName(i3dPath), 0, false);
        ReadPlaceables(mapEntry);

        report.Facts[L.T("Szene gelesen nach")] = $"{total.Elapsed.TotalSeconds:0.0} s";
        BuildSurfaces();
        BuildObjects();
        ReadFarmlands(scene, i3dPath, config);
        BuildFields(userAttributes);

        _model.Trees = _trees.Select(t => new Vector2(t.Item1, t.Item2)).ToList();
        foreach (var (name, area) in _unclassified.Where(p => assigned?.ContainsKey(p.Key) != true).OrderByDescending(p => p.Value).Take(15))
            report.UnclassifiedMaterials[name] = MathF.Round(area);

        report.Facts[L.T("Mapgröße")] = $"{_model.Size:0} m";
        if (scene.Shapes is { } s)
            report.Facts["Shapes"] = L.F($"Version {s.Version}, {s.EntityCount} Einträge, Typen: ") +
                                     string.Join(", ", s.TypeCounts.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
        report.Facts[L.T("Felder")] = _model.Fields.Count.ToString();
        report.Facts[L.T("Straßen-Modelle")] = _model.Roads.Count.ToString();
        report.Facts[L.T("Weg-Modelle")] = _model.Tracks.Count.ToString();
        report.Facts[L.T("Wasser-Modelle")] = _model.Water.Count.ToString();
        report.Facts[L.T("Bäume")] = L.F($"{_model.Trees.Count} (Verweise: {_referenceTrees}, Modelle: {_meshTrees})");
        report.Facts[L.T("Analysezeit")] = $"{total.Elapsed.TotalSeconds:0.0} s";
        return _model;
    }

    // ---------------------------------------------------------------- loading

    private XDocument? Xml(string path)
    {
        if (!source.Exists(path)) return null;
        using var stream = new MemoryStream(source.Read(path));
        return XDocument.Load(stream);
    }

    private Scene? LoadScene(string path)
    {
        XDocument? doc;
        try { doc = Xml(path); }
        catch (Exception e) { _model.Report.Warn(L.F($"{path}: nicht lesbar ({e.Message})")); return null; }
        if (doc?.Root is not { } root) return null;

        var dir = MapSource.DirectoryOf(path);
        var files = root.Element("Files")?.Elements("File")
            .ToDictionary(f => (string)f.Attribute("fileId")!, f => (string)f.Attribute("filename")!) ?? [];

        var materials = new Dictionary<string, Material>();
        foreach (var m in root.Element("Materials")?.Elements("Material") ?? [])
        {
            var texture = (string?)m.Element("Texture")?.Attribute("fileId");
            var shader = (string?)m.Attribute("customShaderId");
            materials[(string)m.Attribute("materialId")!] = new Material(
                (string?)m.Attribute("name") ?? "",
                shader is not null && files.TryGetValue(shader, out var sh) ? Path.GetFileName(sh) : "",
                texture is not null && files.TryGetValue(texture, out var tx) ? Path.GetFileName(tx) : "")
            {
                TexturePath = texture is not null && files.TryGetValue(texture, out var full) ? source.Resolve(dir, full) : null,
                Tints = TintsOf(m),
                Plain = DiffuseColor(m),
            };
        }

        ShapesFile? shapes = null;
        var external = (string?)root.Element("Shapes")?.Attribute("externalShapesFile");
        if (external is not null)
        {
            var shapesPath = source.Resolve(dir, external);
            if (!source.Exists(shapesPath)) _model.Report.Warn(L.F($"Geometrie fehlt: {shapesPath}"));
            else
            {
                try { shapes = new ShapesFile(source.Read(shapesPath!)); }
                catch (Exception e) { _model.Report.Warn($"{shapesPath}: {e.Message}"); }
            }
        }
        return new Scene { Root = root, Dir = dir, Files = files, Materials = materials, Shapes = shapes };
    }

    // ---------------------------------------------------------------- scene graph

    private static float Number(string? text, float fallback) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static Vector3 Triple(XElement e, string attribute, Vector3 fallback)
    {
        var text = (string?)e.Attribute(attribute);
        if (text is null) return fallback;
        var p = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return p.Length == 3 ? new Vector3(Number(p[0], 0), Number(p[1], 0), Number(p[2], 0)) : fallback;
    }

    private static Matrix4x4 Local(XElement e)
    {
        var t = Triple(e, "translation", Vector3.Zero);
        var r = Triple(e, "rotation", Vector3.Zero) * (MathF.PI / 180);
        var s = Triple(e, "scale", Vector3.One);
        return Matrix4x4.CreateScale(s) * Matrix4x4.CreateRotationX(r.X) * Matrix4x4.CreateRotationY(r.Y)
               * Matrix4x4.CreateRotationZ(r.Z) * Matrix4x4.CreateTranslation(t);
    }

    private void AddTree(Matrix4x4 world, ref int counter)
    {
        var p = world.Translation;
        if (Math.Abs(p.X) > _model.Size / 2 || Math.Abs(p.Z) > _model.Size / 2) return;
        if (_trees.Add(((int)MathF.Round(p.X), (int)MathF.Round(p.Z)))) counter++;
    }

    private void Walk(Scene scene, XElement node, Matrix4x4 parent,
        Dictionary<string, Dictionary<string, string>> userAttributes, string sourceName, int depth, bool objectsOnly)
    {
        if ((string?)node.Attribute("visibility") == "false" && !HasFields(node, userAttributes)) return;
        var world = Local(node) * parent;
        var nodeName = (string?)node.Attribute("name") ?? "";

        if (depth == 0 && (string?)node.Attribute("nodeId") is { } id &&
            userAttributes.TryGetValue(id, out var ua) && ua.ContainsKey("polygonIndex"))
            _fieldNodes.Add((node, world));

        // buildings that are part of the map carry their placeable XML on the node itself
        if (depth == 0 && (string?)node.Attribute("nodeId") is { } nodeId && userAttributes.TryGetValue(nodeId, out var own) &&
            own.TryGetValue("uniqueId", out var unique) && own.TryGetValue("xmlFilename", out var xmlFile))
            _preplaced[unique] = (node, world, xmlFile);

        if (node.Name.LocalName == "ReferenceNode")
        {
            var refId = (string?)node.Attribute("referenceId");
            if (refId is not null && scene.Files.TryGetValue(refId, out var file))
                FollowReference(scene, file, world, userAttributes, depth, objectsOnly);
        }
        else if (node.Name.LocalName == "Shape" && scene.Shapes is { } shapes &&
                 uint.TryParse((string?)node.Attribute("shapeId"), out var shapeId))
        {
            var materials = ((string?)node.Attribute("materialIds") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(i => scene.Materials.GetValueOrDefault(i.Trim()) ?? new Material("?", "", "")).ToArray();
            if (materials.Any(m => m.Shader.StartsWith("tree", StringComparison.OrdinalIgnoreCase)))
            {
                if (!objectsOnly) AddTree(world, ref _meshTrees);
            }
            else if (materials.Length > 0 && shapes.Contains(shapeId))
                _jobs.Add(new Job(shapes, shapeId, world, materials, materials.Select(m => assigned is not null && assigned.TryGetValue(m.Label, out var chosen) ? chosen : Classifier.Classify(m)).ToArray(), nodeName, sourceName,
                    objectsOnly, (string?)node.Attribute("nonRenderable") != "true", _repaint) { Parts = PartsOf(node, world) });
        }

        // Below a level-of-detail group the children are the same object again, coarser each time. Only the first
        // one counts for roads, water and trees. The others still go into the top view (the highest surface wins,
        // so doubles do no harm): for merged "skinned" buildings the coarse version is the only readable one.
        bool lod = node.Attribute("lodDistance") is not null;
        bool first = true;
        foreach (var child in node.Elements())
        {
            Walk(scene, child, world, userAttributes, sourceName, depth, objectsOnly || (lod && !first));
            first = false;
        }
    }

    private readonly Dictionary<XElement, Dictionary<string, XElement>> _nodesById = [];

    /// <summary>A merged model names the nodes its parts hang on; their places lie in the same file as the shape.</summary>
    private Matrix4x4?[]? PartsOf(XElement shape, Matrix4x4 world)
    {
        var ids = ((string?)shape.Attribute("skinBindNodeIds"))?.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        var scene = shape.Ancestors("Scene").FirstOrDefault();
        if (ids is null || scene is null) return null;
        if (!_nodesById.TryGetValue(scene, out var nodes))
            _nodesById[scene] = nodes = scene.Descendants().Where(n => n.Attribute("nodeId") is not null)
                .GroupBy(n => (string)n.Attribute("nodeId")!).ToDictionary(g => g.Key, g => g.First());

        Matrix4x4 InFile(XElement node) => node.AncestorsAndSelf().TakeWhile(n => n != scene)
            .Aggregate(Matrix4x4.Identity, (sum, n) => sum * Local(n));
        if (!Matrix4x4.Invert(InFile(shape), out var back)) return null;
        var placed = back * world;       // where this copy of the file stands
        return [.. ids.Select(id => nodes.TryGetValue(id, out var bone) && (string?)bone.Attribute("visibility") != "false"
            ? InFile(bone) * placed : (Matrix4x4?)null)];
    }

    /// <summary>
    /// The vertices of a mesh in map coordinates; NaN for vertices of hidden parts. False if the mesh is merged in a
    /// way that cannot be read.
    /// </summary>
    private static bool Place(Mesh mesh, Job job, Vector3[] world)
    {
        if (mesh.Skinned && (mesh.Bones is null || job.Parts is null)) return false;
        for (int v = 0; v < world.Length; v++)
        {
            var at = new Vector3(mesh.Positions[v * 3], mesh.Positions[v * 3 + 1], mesh.Positions[v * 3 + 2]);
            var matrix = job.World;
            if (mesh.Skinned)
            {
                int part = mesh.Bones![v];
                if (part >= job.Parts!.Length || job.Parts[part] is not { } own) { world[v] = new Vector3(float.NaN); continue; }
                matrix = own;
            }
            world[v] = Vector3.Transform(at, matrix);
        }
        return true;
    }

    /// <summary>Field definitions are sometimes hidden in the editor; they must still be read.</summary>
    private static bool HasFields(XElement node, Dictionary<string, Dictionary<string, string>> userAttributes) =>
        node.DescendantsAndSelf().Any(n => (string?)n.Attribute("nodeId") is { } id &&
                                            userAttributes.TryGetValue(id, out var ua) && ua.ContainsKey("polygonIndex"));

    private void FollowReference(Scene scene, string file, Matrix4x4 world,
        Dictionary<string, Dictionary<string, string>> userAttributes, int depth, bool objectsOnly)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        if (file.Contains("/trees/", StringComparison.OrdinalIgnoreCase) || (TreeName().IsMatch(name) && !GeometryReference().IsMatch(name)))
        {
            if (!objectsOnly) AddTree(world, ref _referenceTrees);
            return;
        }
        if (depth >= 4) return;
        // anything that is not named like a road or water part only contributes to the top view of objects
        objectsOnly |= depth >= 3 || !GeometryReference().IsMatch(name);

        var path = source.Resolve(scene.Dir, file);
        if (path is null || !source.Exists(path))
        {
            _model.Report.Warn(path?.StartsWith("$data") == true && source.GameDirectory is null
                ? L.T("Spielordner unbekannt: Teile aus dem Spiel (z. B. Bäche) fehlen. Bitte --game angeben.")
                : L.F($"Verwiesene Datei nicht gefunden: {file}"));
            return;
        }
        WalkFile(path, world, depth + 1, objectsOnly);
    }

    // ---------------------------------------------------------------- geometry

    private void BuildSurfaces()
    {
        var watch = Stopwatch.StartNew();
        var wanted = _jobs.Where(j => !j.ObjectsOnly && j.Kinds.Any(k => k != SurfaceKind.None)).ToList();

        var meshes = new Dictionary<(ShapesFile, uint), Mesh?>();
        var keys = wanted.Select(j => (j.Shapes, j.ShapeId)).Distinct().ToArray();
        var decoded = new Mesh?[keys.Length];
        Parallel.For(0, keys.Length, i =>
        {
            try { decoded[i] = keys[i].Shapes.ReadMesh(keys[i].ShapeId); }
            catch (Exception e) { _model.Report.Warn(L.F($"Modell {keys[i].ShapeId} nicht lesbar: {e.Message}")); }
        });
        for (int i = 0; i < keys.Length; i++) meshes[keys[i]] = decoded[i];

        int skinned = 0;
        foreach (var job in wanted)
        {
            if (meshes[(job.Shapes, job.ShapeId)] is not { } mesh) continue;
            var placed = new Vector3[mesh.Positions.Length / 3];
            if (!Place(mesh, job, placed)) { skinned++; continue; }
            for (int s = 0; s < mesh.Subsets.Length; s++)
            {
                int m = Math.Min(s, job.Materials.Length - 1);
                var kind = job.Kinds[m];
                if (kind == SurfaceKind.None) continue;
                var (first, count) = mesh.Subsets[s];
                var corners = new List<Vector3>(count);
                var uvs = mesh.Uv is null ? null : new List<Vector2>(count);
                for (int k = first; k + 2 < first + count; k += 3)
                {
                    var (a, b, c) = (placed[mesh.Indices[k]], placed[mesh.Indices[k + 1]], placed[mesh.Indices[k + 2]]);
                    if (float.IsNaN(a.X) || float.IsNaN(b.X) || float.IsNaN(c.X)) continue;
                    corners.AddRange([a, b, c]);
                    if (uvs is null) continue;
                    for (int n = 0; n < 3; n++) uvs.Add(new Vector2(mesh.Uv![mesh.Indices[k + n] * 2], mesh.Uv[mesh.Indices[k + n] * 2 + 1]));
                }
                var triangles = corners.ToArray();
                var texture = kind == SurfaceKind.Water || uvs is null ? null : TextureOf(job.Materials[m].TexturePath);
                var surface = new Surface(job.Materials[m].Label, $"{job.SourceName}: {job.NodeName}", triangles)
                {
                    Texture = texture, Uv = texture is null ? null : uvs!.ToArray(),
                };
                var (list, stats) = kind switch
                {
                    SurfaceKind.Road => (_model.Roads, _model.Report.RoadMaterials),
                    SurfaceKind.Track => (_model.Tracks, _model.Report.TrackMaterials),
                    _ => (_model.Water, _model.Report.WaterMaterials),
                };
                list.Add(surface);
                stats[surface.Material] = MathF.Round(stats.GetValueOrDefault(surface.Material) + surface.GroundArea());
            }
        }
        if (skinned > 0) _model.Report.Warn(L.F($"{skinned} gebündelte Straßen-/Wasser-Modelle übersprungen (noch nicht unterstützt)."));
        _model.Report.Facts[L.T("Geometrie entschlüsselt in")] = L.F($"{watch.Elapsed.TotalSeconds:0.0} s ({keys.Length} Modelle)");

        CollectUnclassified();
    }

    /// <summary>Reads a texture once for drawing; returns the key it is kept under, or null if it cannot be read.</summary>
    private string? TextureOf(string? path)
    {
        if (path is null) return null;
        if (_model.Textures.ContainsKey(path)) return path;
        // i3d files name the .png; the game and most mods ship the compiled .dds
        var dds = Path.ChangeExtension(path, ".dds").Replace('\\', '/');
        var file = source.Exists(dds) ? dds : source.Exists(path) ? path : null;
        if (file is null) return null;
        try
        {
            if (Swatch.Load(source.Read(file), 128) is not { } swatch) return null;
            var (width, height, rgba) = swatch.Picture();
            _model.Textures[path] = new Texture(width, height, rgba);
            return path;
        }
        catch (Exception) { return null; }      // drawn in the colour of the style then
    }

    /// <summary>Samples large flat meshes that no rule matched, so that the user can assign them.</summary>
    private void CollectUnclassified()
    {
        var candidates = _jobs.Where(j => !j.ObjectsOnly && j.Kinds.All(k => k == SurfaceKind.None) && j.Materials.Length == 1
                                          && !j.Materials[0].Shader.StartsWith("building", StringComparison.OrdinalIgnoreCase))
            .GroupBy(j => j.Materials[0].Label)
            .Where(g => g.Count() < 400)
            .SelectMany(g => g.Take(60).Select(j => (Label: g.Key, Job: j)))
            .Take(4000).ToList();
        var sync = new object();
        Parallel.ForEach(candidates, c =>
        {
            try
            {
                var mesh = c.Job.Shapes.ReadMesh(c.Job.ShapeId);
                if (mesh.Indices.Length > 60000) return;
                var t = mesh.Indices.Select(i => Vector3.Transform(
                    new Vector3(mesh.Positions[i * 3], mesh.Positions[i * 3 + 1], mesh.Positions[i * 3 + 2]), c.Job.World)).ToArray();
                float area = new Surface("", "", t).GroundArea();
                lock (sync) _unclassified[c.Label] = _unclassified.GetValueOrDefault(c.Label) + area;
            }
            catch (Exception) { /* only a hint list */ }
        });
    }

    // ---------------------------------------------------------------- terrain

    private static readonly string[] TrackLayers = ["dirt", "gravel", "sandgravel", "mud", "farmgravel", "roadgravel", "dirtpath"];
    private static readonly string[] YardLayers = ["concrete", "paving", "beton", "herringbone", "hexagon", "lawnpavers", "sidewalk", "hconcrete", "gravelpebblesmoss"];
    private static readonly string[] NatureLayers = ["forest", "leaves"];   // forest floor, not built
    private static readonly string[] AsphaltLayers = ["asphalt", "tarmac", "sideroad"];
    private static readonly string[] CobbleLayers = ["cobblestone", "pflaster", "kopfstein", "rockfloortiles"];   // streets laid with stones

    private void ReadTerrain(Scene scene, string i3dPath)
    {
        var terrain = scene.Root.Descendants("TerrainTransformGroup").FirstOrDefault();
        if (terrain is null) { _model.Report.Warn(L.T("Kein Terrain in der i3d gefunden.")); return; }
        float heightScale = Number((string?)terrain.Attribute("heightScale"), 255);
        var dir = scene.Dir;

        string? File(string? fileId) => fileId is not null && scene.Files.TryGetValue(fileId, out var f) ? source.Resolve(dir, f) : null;

        var demPath = File((string?)terrain.Attribute("heightMapId"));
        if (!source.Exists(demPath))
            demPath = source.Paths.FirstOrDefault(p => p.EndsWith("/dem.png", StringComparison.OrdinalIgnoreCase));
        if (source.Exists(demPath))
        {
            var (w, h, depth, data) = Png.DecodeGray(source.Read(demPath!));
            var heights = new float[w * h];
            for (int i = 0; i < heights.Length; i++)
                heights[i] = depth == 16 ? ((data[i * 2] << 8) | data[i * 2 + 1]) / 65535f * heightScale : data[i] / 255f * heightScale;
            float size = (w - 1) * Number((string?)terrain.Attribute("unitsPerPixel"), 1);
            if (Math.Abs(size - _model.Size) > 4)
            {
                _model.Report.Warn(L.F($"Mapgröße laut map.xml {_model.Size:0} m, laut Höhenmodell {size:0} m. Höhenmodell wird verwendet."));
                _model.Size = size;
            }
            _model.Terrain = new Terrain { Width = w, Height = h, Heights = heights, Size = size };
        }
        else _model.Report.Warn(L.T("Höhenmodell (dem.png) nicht gefunden."));

        const int paintSize = 2048;
        var paint = new GroundPaint { Size = paintSize, Tracks = new byte[paintSize * paintSize], Yards = new byte[paintSize * paintSize], Asphalt = new byte[paintSize * paintSize], Cobble = new byte[paintSize * paintSize] };
        var layers = terrain.Element("Layers")?.Elements("Layer") ?? [];
        var work = new List<(string Name, string Path, byte[]? Target)>();
        var looks = new Dictionary<string, GroundTexture>();
        var best = new Dictionary<byte[], (long Covered, GroundTexture Look)>();
        foreach (var layer in layers)
        {
            var name = ((string?)layer.Attribute("name") ?? "").ToLowerInvariant();
            if (NatureLayers.Any(name.Contains)) continue;
            byte[]? target = CobbleLayers.Any(name.Contains) ? paint.Cobble
                : AsphaltLayers.Any(name.Contains) ? paint.Asphalt
                : YardLayers.Any(name.Contains) ? paint.Yards
                : TrackLayers.Any(name.StartsWith) ? paint.Tracks : null;
            var path = File((string?)layer.Attribute("weightMapId"));
            if (File((string?)layer.Attribute("detailMapId")) is { } detail)
                looks[name] = new GroundTexture(detail, Math.Max(0.5f, Number((string?)layer.Attribute("unitSize"), 2)));
            if (!source.Exists(path) && demPath is not null)
                path = source.Resolve(MapSource.DirectoryOf(demPath), name + "_weight.png");
            if (source.Exists(path)) work.Add((name, path!, target));
        }

        var sync = new object();
        Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = 4 }, item =>
        {
            try
            {
                var (w, h, depth, data) = Png.DecodeGray(source.Read(item.Path));
                if (depth != 8) return;
                var small = new byte[paintSize * paintSize];
                long covered = 0;
                for (int y = 0; y < paintSize; y++)
                for (int x = 0; x < paintSize; x++)
                {
                    byte v = data[(long)y * h / paintSize * w + (long)x * w / paintSize];
                    small[y * paintSize + x] = v;
                    if (v > 64) covered++;
                }
                if (covered == 0) return;
                lock (sync)
                {
                    if (item.Target is null)     // no rule: listed so that gaps in the word lists show up
                    {
                        float percent = MathF.Round(covered * 100f / small.Length, 2);
                        if (percent >= 0.05f) _model.Report.UnusedLayers[item.Name] = percent;
                        return;
                    }
                    _model.Report.PaintLayers[item.Name] = MathF.Round(covered * 100f / small.Length, 2);
                    for (int i = 0; i < small.Length; i++)
                        item.Target[i] = (byte)Math.Min(255, item.Target[i] + small[i]);
                    // equal coverage: the name decides, so that the same map always looks the same
                    if (looks.TryGetValue(item.Name, out var look) && (!best.TryGetValue(item.Target, out var known) ||
                        covered > known.Covered || covered == known.Covered && string.CompareOrdinal(look.Path, known.Look.Path) < 0))
                        best[item.Target] = (covered, look);
                }
            }
            catch (Exception e) { _model.Report.Warn(L.F($"Bodenebene {item.Name} nicht lesbar: {e.Message}")); }
        });
        GroundTexture? Look(byte[] kind) =>
            best.TryGetValue(kind, out var found) && TextureOf(found.Look.Path) is not null ? found.Look : null;
        (paint.TrackTexture, paint.YardTexture, paint.AsphaltTexture, paint.CobbleTexture) =
            (Look(paint.Tracks), Look(paint.Yards), Look(paint.Asphalt), Look(paint.Cobble));
        _model.Paint = paint;
    }

    // ---------------------------------------------------------------- farmlands and fields

    private void ReadFarmlands(Scene scene, string i3dPath, XElement config)
    {
        string? path = null;
        var info = scene.Root.Descendants("InfoLayer").FirstOrDefault(e => (string?)e.Attribute("name") == "farmlands");
        if ((string?)info?.Attribute("fileId") is { } id && scene.Files.TryGetValue(id, out var file))
        {
            var declared = source.Resolve(scene.Dir, file);
            path = declared is null ? null : Path.ChangeExtension(declared, ".grle").Replace('\\', '/');
        }
        if (!source.Exists(path))
            path = source.Paths.FirstOrDefault(p => p.EndsWith("infoLayer_farmlands.grle", StringComparison.OrdinalIgnoreCase));
        if (!source.Exists(path)) { _model.Report.Warn(L.T("Farmland-Ebene nicht gefunden: keine Grundstücksgrenzen und Feldnummern.")); return; }
        _model.Farmlands = Grle.Decode(source.Read(path!));
    }

    private void BuildFields(Dictionary<string, Dictionary<string, string>> userAttributes)
    {
        foreach (var (node, world) in _fieldNodes)
        {
            var ua = userAttributes[(string)node.Attribute("nodeId")!];
            var name = (string?)node.Attribute("name") ?? "?";

            (XElement? Node, Matrix4x4 World) Child(string attribute)
            {
                if (!ua.TryGetValue(attribute, out var index) || index.Length == 0) return (null, world);
                XElement current = node;
                var matrix = world;
                foreach (var part in index.Split('|', '>'))
                {
                    if (!int.TryParse(part, out var i)) return (null, world);
                    var next = current.Elements().ElementAtOrDefault(i);
                    if (next is null) return (null, world);
                    matrix = Local(next) * matrix;
                    current = next;
                }
                return (current, matrix);
            }

            var (polygon, polygonWorld) = Child("polygonIndex");
            var outline = polygon?.Elements().Select(p =>
            {
                var at = (Local(p) * polygonWorld).Translation;
                return new Vector2(at.X, at.Z);
            }).ToArray() ?? [];
            if (outline.Length < 3) { _model.Report.Warn(L.F($"{name}: Feld ohne gültiges Polygon.")); continue; }

            var (label, labelWorld) = Child("nameIndicatorIndex");
            var center = outline.Aggregate(Vector2.Zero, (a, b) => a + b) / outline.Length;
            var labelAt = label is null ? center : new Vector2(labelWorld.Translation.X, labelWorld.Translation.Z);

            int number = FarmlandUnder(outline);
            if (number <= 0)
            {
                number = int.TryParse(new string(name.Where(char.IsDigit).ToArray()), out var n) ? n : 0;
                _model.Report.Warn(L.F($"{name}: kein Farmland unter dem Feld, Nummer aus dem Namen."));
            }
            _model.Fields.Add(new Field(number, outline, labelAt, name));
        }
        foreach (var g in _model.Fields.GroupBy(f => f.Number).Where(g => g.Count() > 1))
            _model.Report.Warn(L.F($"Feldnummer {g.Key} kommt {g.Count()}-mal vor."));
    }

    private int FarmlandUnder(Vector2[] outline)
    {
        if (_model.Farmlands is not { } f) return 0;
        var min = outline.Aggregate(Vector2.Min);
        var max = outline.Aggregate(Vector2.Max);
        var counts = new int[256];
        for (int i = 1; i < 24; i++)
        for (int j = 1; j < 24; j++)
        {
            var p = min + (max - min) * new Vector2(i / 24f, j / 24f);
            if (!Inside(outline, p)) continue;
            int x = (int)((p.X + _model.Size / 2) / _model.Size * f.Width);
            int z = (int)((p.Y + _model.Size / 2) / _model.Size * f.Height);
            if (x >= 0 && z >= 0 && x < f.Width && z < f.Height) counts[f.Data[z * f.Width + x]]++;
        }
        int best = 0;
        for (int i = 1; i < 255; i++)
            if (counts[i] > counts[best]) best = i;
        return counts[best] > 0 ? best : 0;
    }

    private static bool Inside(Vector2[] polygon, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var (a, b) = (polygon[i], polygon[j]);
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
}
