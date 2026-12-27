using PdaStudio.Text;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PdaStudio.Core.Shapes;

namespace PdaStudio.Core;

/// <summary>Buildings and other objects: placeables from modDesc.xml and the top view of all solid meshes.</summary>
public sealed partial class MapAnalyzer
{
    /// <summary>Things that are flat, natural, temporary or scenery and therefore no object on a map.</summary>
    [GeneratedRegex("decal|snow|(?<!s)tree|leaf|leaves|foliage|grass|bush|hedge|plants|flower|vegetation|weed|wire|cable|powerline|" +
                    "sky|background|cliff|rock|terrain|watersim|collision|interior|smoke|particle|mountain|distant|cloud|puddle|trigger",
        RegexOptions.IgnoreCase)]
    private static partial Regex NotAnObject();

    /// <summary>
    /// Ambient ships sailing the rivers have no fixed place on a map. Deliberately narrow: words like "vehicle",
    /// "boat" or "train" also name the vehicle trader, grain terminals and train storages.
    /// </summary>
    [GeneratedRegex("^vehicleBarge", RegexOptions.IgnoreCase)]
    private static partial Regex Moving();

    [GeneratedRegex("bridge|bruecke|brücke", RegexOptions.IgnoreCase)]
    private static partial Regex Bridge();

    private readonly Dictionary<string, Swatch?> _swatches = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Material, SurfaceColor> _colors = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _unreadTextures = new(StringComparer.OrdinalIgnoreCase);

    private static Vector4? Vector(string? text)
    {
        var p = text?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p is not { Length: >= 3 }) return null;
        return new Vector4(Number(p[0], 0), Number(p[1], 0), Number(p[2], 0), p.Length > 3 ? Number(p[3], 1) : 1);
    }

    private static Vector4[]? TintsOf(XElement material)
    {
        // the shader applies them only in the variations that include colour scaling (grey 0.5 if not given)
        if (((string?)material.Attribute("customShaderVariation"))?.Contains("colorScale", StringComparison.OrdinalIgnoreCase) != true) return null;
        var tints = Enumerable.Repeat(new Vector4(0.5f, 0.5f, 0.5f, 1), 8).ToArray();
        foreach (var parameter in material.Elements("CustomParameter"))
        {
            var name = (string?)parameter.Attribute("name") ?? "";
            if (name.Length != 11 || !name.StartsWith("colorScale") || name[10] is < '0' or > '7') continue;
            if (Vector((string?)parameter.Attribute("value")) is not { } value) continue;
            tints[name[10] - '0'] = value with { W = Math.Clamp(value.W, 0, 1) };
        }
        return tints;
    }

    private static Vector3? DiffuseColor(XElement material) =>
        Vector((string?)material.Attribute("diffuseColor")) is { } c
            ? new Vector3(MathF.Pow(c.X, 1 / 2.2f), MathF.Pow(c.Y, 1 / 2.2f), MathF.Pow(c.Z, 1 / 2.2f))
            : null;

    // ---------------------------------------------------------------- selected building colours

    /// <summary>The colour a placeable was given: it replaces the tint of the materials in these slots.</summary>
    private sealed record Repaint(string[] Slots, Vector3 Color);

    private Repaint? _repaint;                  // of the placeable being walked
    private Dictionary<string, Vector3>? _brandColors;
    private readonly Dictionary<(Material, Vector3), Material> _repainted = [];

    private Dictionary<string, Vector3> BrandColors()
    {
        if (_brandColors is not null) return _brandColors;
        _brandColors = new(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Xml("$data/shared/brandMaterialTemplates.xml")?.Root?.Elements("template") ?? [])
            if ((string?)t.Attribute("name") is { } name && Vector((string?)t.Attribute("colorScale")) is { } c)
                _brandColors[name] = new Vector3(c.X, c.Y, c.Z);
        return _brandColors;
    }

    /// <summary>
    /// Reads colorConfigurations of a placeable XML. <paramref name="selected"/> is the saved choice: a number
    /// (1 = first entry) or a colour name; without one, the default entry applies, as in the game.
    /// </summary>
    private Repaint? RepaintOf(XElement? placeable, string? selected)
    {
        var list = placeable?.Descendants("colorConfigurations").FirstOrDefault();
        if (list is null) return null;
        var slots = list.Elements("material")
            .Select(m => (string?)m.Attribute("slotName") ?? (string?)m.Attribute("materialSlotName") ?? "")
            .Where(n => n.Length > 0).ToArray();
        var entries = list.Elements("colorConfiguration").ToList();
        if (slots.Length == 0 || entries.Count == 0) return null;

        string? value = int.TryParse(selected, out var number)
            ? (string?)entries.ElementAtOrDefault(number - 1)?.Attribute("color")
            : selected ?? (string?)(entries.FirstOrDefault(e => (string?)e.Attribute("isDefault") == "true") ?? entries[0]).Attribute("color");
        if (value is null) return null;
        if (BrandColors().TryGetValue(value, out var brand)) return new Repaint(slots, brand);
        return Vector(value) is { } c ? new Repaint(slots, new Vector3(c.X, c.Y, c.Z)) : null;
    }

    private Material Painted(Material material, Repaint? repaint)
    {
        if (repaint is null || material.Tints is null ||
            !repaint.Slots.Any(s => material.Name.Contains(s, StringComparison.OrdinalIgnoreCase))) return material;
        if (!_repainted.TryGetValue((material, repaint.Color), out var painted))
            _repainted[(material, repaint.Color)] = painted = material with { Tints = Enumerable.Repeat(new Vector4(repaint.Color, 1), 8).ToArray() };
        return painted;
    }

    private SurfaceColor ColorOf(Material material)
    {
        if (_colors.TryGetValue(material, out var color)) return color;
        Swatch? swatch = null;
        if (material.TexturePath is { } path && !_swatches.TryGetValue(path, out swatch))
        {
            // i3d files name the .png; the game and most mods ship the compiled .dds
            var dds = Path.ChangeExtension(path, ".dds").Replace('\\', '/');
            var file = source.Exists(dds) ? dds : source.Exists(path) ? path : null;
            try { if (file is not null) swatch = Swatch.Load(source.Read(file)); }
            catch (Exception) { /* counted below */ }
            if (swatch is null) _unreadTextures.Add(path);
            _swatches[path] = swatch;
        }
        return _colors[material] = new SurfaceColor(swatch, material.Tints, material.TexturePath is null ? material.Plain : null);
    }

    private readonly SortedDictionary<string, int> _missingMods = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A path as the game writes it in modDesc.xml and placeable XML files. <paramref name="root"/> is the mod the
    /// referring file belongs to: "" for the map itself, "$mod/&lt;name&gt;" for a dependency.
    /// </summary>
    private string? GamePathOf(string? reference, string root = "")
    {
        if (string.IsNullOrEmpty(reference)) return null;
        reference = reference.Replace('\\', '/');
        if (reference.StartsWith("$mapdir$", StringComparison.OrdinalIgnoreCase))     // the map mod itself
        {
            reference = reference[8..].TrimStart('/');
            root = "";
        }
        if (reference.StartsWith("$moddir$", StringComparison.OrdinalIgnoreCase))
        {
            int slash = reference.IndexOf('/');          // "$moddir$<mod name>/path"
            if (slash < 0) return null;
            var mod = reference[8..slash];
            root = mod.Equals(source.Name, StringComparison.OrdinalIgnoreCase) ? "" : "$mod/" + mod;
            if (root.Length > 0 && source.Other(mod) is null) _missingMods[mod] = _missingMods.GetValueOrDefault(mod) + 1;
            reference = reference[(slash + 1)..];
        }
        var path = source.Resolve(root, reference);
        if (path is null || source.Exists(path)) return path;
        // the game's own files are written as "data/..." without "$"
        return reference.StartsWith("data/", StringComparison.OrdinalIgnoreCase) ? source.Resolve("", "$" + reference) : path;
    }

    private static string RootOf(string path)
    {
        var parts = path.Split('/', 3);
        return parts.Length == 3 && parts[0] == "$mod" ? "$mod/" + parts[1] : "";
    }

    private void ReadPlaceables(XElement mapEntry)
    {
        var list = GamePathOf((string?)mapEntry.Attribute("defaultPlaceablesXMLFilename"));
        if (list is null || !source.Exists(list)) return;

        var i3dOf = new Dictionary<string, (string? I3d, XElement? Xml)>(StringComparer.OrdinalIgnoreCase);
        int placed = 0, missing = 0, unknown = 0;
        foreach (var entry in Xml(list)!.Root!.Elements("placeable"))
        {
            // entries without a file name are "preplaced": their models are already part of the map i3d
            var file = GamePathOf((string?)entry.Attribute("filename"));
            if (file is null || entry.Attribute("position") is null)
            {
                if ((string?)entry.Attribute("isPreplaced") == "true" && !AddPreplacedPlace((string?)entry.Attribute("uniqueId"))) unknown++;
                continue;
            }
            if (!i3dOf.TryGetValue(file, out var model))
            {
                XDocument? xml = null;
                try { xml = Xml(file); }
                catch (Exception e) { _model.Report.Warn(L.F($"{file}: nicht lesbar ({e.Message})")); }
                i3dOf[file] = model = (GamePathOf(xml?.Root?.Element("base")?.Element("filename")?.Value.Trim(), RootOf(file)), xml?.Root);
            }
            if (model.Xml is not null) AddPlace(entry, model.Xml, file, model.I3d);
            if (model.I3d is not { } i3d || !source.Exists(i3d))
            {
                missing++;
                _model.Report.MissingObjects[file] = _model.Report.MissingObjects.GetValueOrDefault(file) + 1;
                continue;
            }

            var at = new XElement("at",
                new XAttribute("translation", (string)entry.Attribute("position")!),
                new XAttribute("rotation", (string?)entry.Attribute("rotation") ?? "0 0 0"));
            var choice = entry.Elements("configuration").FirstOrDefault(c => (string?)c.Attribute("name") == "color" && (string?)c.Attribute("isActive") != "false");
            _repaint = RepaintOf(model.Xml, (string?)choice?.Attribute("id"));
            WalkFile(i3d, Local(at), 1, objectsOnly: true);
            _repaint = null;
            placed++;
        }
        _model.Report.Facts[L.T("Platzierte Objekte")] = placed.ToString();
        ReportPlaces();
        if (unknown > 0) _model.Report.Warn(L.F($"{unknown} fest eingebaute Objekte: Funktion nicht bestimmbar (keine lesbare Beschreibung)."));
        if (missing > 0) _model.Report.Warn(L.F($"{missing} platzierte Objekte ohne lesbares Modell."));
        if (_missingMods.Count > 0)
            _model.Report.Warn(L.T("Nicht installierte Mods, deren Objekte auf der Karte fehlen: ") +
                               string.Join(", ", _missingMods.Select(p => $"{p.Key} ({p.Value})")));
    }

    private void WalkFile(string path, Matrix4x4 world, int depth, bool objectsOnly)
    {
        if (!_referenced.TryGetValue(path, out var scene)) _referenced[path] = scene = LoadScene(path);
        if (scene?.Root.Element("Scene") is not { } root) return;
        foreach (var child in root.Elements())
            Walk(scene, child, world, _noAttributes, Path.GetFileName(path), depth, objectsOnly);
    }

    private void BuildObjects()
    {
        if (_model.Terrain is not { } terrain) return;

        bool IsObject(Job job, int material) =>
            job.Kinds[material] == SurfaceKind.None &&
            !NotAnObject().IsMatch(job.Materials[material].Name) &&
            !NotAnObject().IsMatch(job.Materials[material].Texture) &&
            !NotAnObject().IsMatch(job.Materials[material].Shader);

        var groups = _jobs
            .Where(j => j.Renderable && !NotAnObject().IsMatch(j.NodeName) && !Moving().IsMatch(j.SourceName) &&
                        Enumerable.Range(0, j.Materials.Length).Any(m => IsObject(j, m)))
            .GroupBy(j => (j.Shapes, j.ShapeId))
            .ToList();

        var raster = new ObjectRaster(_model.Size);
        int skinned = 0, failed = 0;
        foreach (var batch in groups.Chunk(256))
        {
            var meshes = new Mesh?[batch.Length];
            Parallel.For(0, batch.Length, i =>
            {
                try { meshes[i] = batch[i].Key.Shapes.ReadMesh(batch[i].Key.ShapeId); }
                catch (Exception) { Interlocked.Increment(ref failed); }
            });

            for (int g = 0; g < batch.Length; g++)
            {
                if (meshes[g] is not { } mesh) continue;
                var world = new Vector3[mesh.Positions.Length / 3];
                foreach (var job in batch[g])
                {
                    if (!Place(mesh, job, world)) { skinned++; continue; }
                    var min = new Vector3(float.MaxValue);
                    var max = new Vector3(float.MinValue);
                    foreach (var point in world)
                    {
                        if (float.IsNaN(point.X)) continue;
                        min = Vector3.Min(min, point);
                        max = Vector3.Max(max, point);
                    }
                    if (max.X - min.X > 600 || max.Z - min.Z > 600) continue;     // backdrop of the map, not an object

                    bool bridge = Bridge().IsMatch(job.NodeName) || Bridge().IsMatch(job.SourceName) || Bridge().IsMatch(job.Materials[0].Name);
                    for (int s = 0; s < mesh.Subsets.Length; s++)
                    {
                        int m = Math.Min(s, job.Materials.Length - 1);
                        if (!IsObject(job, m)) continue;
                        var surface = ColorOf(Painted(job.Materials[m], job.Repaint));
                        Vector2 Uv(int v) => mesh.Uv is { } uv ? new Vector2(uv[v * 2], uv[v * 2 + 1]) : new Vector2(0.5f);
                        var (first, count) = mesh.Subsets[s];
                        for (int k = first; k + 2 < first + count; k += 3)
                        {
                            var (a, b, c) = (mesh.Indices[k], mesh.Indices[k + 1], mesh.Indices[k + 2]);
                            if (float.IsNaN(world[a].X) || float.IsNaN(world[b].X) || float.IsNaN(world[c].X)) continue;
                            raster.Add(world[a], world[b], world[c], terrain, bridge, surface.Of(Uv(a), Uv(b), Uv(c)));
                        }
                    }
                }
            }
        }

        _model.Report.Facts[L.T("Objekte von oben")] = L.F($"{raster.RemoveSpecks()} Flächen aus {groups.Count} Modellen");
        int standing = 0, plain = 0;
        for (int i = 0; i < raster.Shade.Length; i++)
            if (raster.Shade[i] != 0) { standing++; if (raster.Color[i] == 0) plain++; }
        if (standing > 0) _model.Report.Facts[L.T("Flächen ohne eigene Farbe")] = $"{plain * 100.0 / standing:0.0} %";
        if (skinned > 0) _model.Report.Warn(L.F($"{skinned} gebündelte Objekt-Modelle übersprungen (noch nicht unterstützt)."));
        if (failed > 0) _model.Report.Warn(L.F($"{failed} Objekt-Modelle nicht lesbar."));
        if (_unreadTextures.Count > 0)
            _model.Report.Warn(L.F($"{_unreadTextures.Count} Texturen nicht lesbar (Objekte damit in Standardfarbe): ") +
                               string.Join(", ", _unreadTextures.Take(4).Select(Path.GetFileName)));
        _model.Objects = raster;
    }
}
