using PdaStudio.Text;
using System.Numerics;
using System.Xml.Linq;

namespace PdaStudio.Core;

/// <summary>
/// Farms, sell points, productions and so on. Only what the placeable XML states itself is used: its type and the
/// types of its map hotspots. The file or object name is never used to guess a function.
/// </summary>
public sealed partial class MapAnalyzer
{
    private readonly Dictionary<string, Dictionary<string, string>> _texts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The functions of a placeable, the most important first; empty for scenery, fences, sheds.</summary>
    public static PlaceKind[] KindsOf(string type, IReadOnlyCollection<string> hotspots)
    {
        bool Is(string t) => type.Equals(t, StringComparison.OrdinalIgnoreCase);
        bool Has(params string[] any) => hotspots.Any(h => any.Contains(h, StringComparer.OrdinalIgnoreCase));
        bool Contains(string t) => type.Contains(t, StringComparison.OrdinalIgnoreCase);

        var kinds = new List<PlaceKind>();
        void Add(bool when, PlaceKind kind) { if (when) kinds.Add(kind); }

        Add(Is("farmhouse") || Has("FARM"), PlaceKind.Farm);
        Add(Is("sellingStation"), PlaceKind.SellPoint);
        Add(Is("productionPoint") || Is("greenhouse") || Has("PRODUCTION_POINT"), PlaceKind.Production);
        Add(Has("FUEL"), PlaceKind.Fuel);
        Add(Has("COW", "PIG", "SHEEP", "HORSE", "CHICKEN") || Contains("Husbandry"), PlaceKind.Animals);
        Add(Is("workshop") || Has("SHOP", "SHOP_ANIMAL"), PlaceKind.Dealer);
        Add(type.StartsWith("buyingStation", StringComparison.OrdinalIgnoreCase) && !Has("FUEL"), PlaceKind.Supply);
        Add(Has("ELECTRICITY"), PlaceKind.Charging);
        Add(Is("silo") || Is("objectStorage") || Is("bunkerSilo"), PlaceKind.Storage);
        return [.. kinds];
    }

    /// <summary>Nodes of the map that are a placeable, by uniqueId.</summary>
    private readonly Dictionary<string, (XElement Node, Matrix4x4 World, string XmlFile)> _preplaced = new(StringComparer.Ordinal);

    private void AddPlace(XElement entry, XElement placeable, string file, string? i3d)
    {
        if (Vector((string?)entry.Attribute("position")) is not { } at) return;
        var placement = Local(new XElement("at",
            new XAttribute("translation", (string)entry.Attribute("position")!),
            new XAttribute("rotation", (string?)entry.Attribute("rotation") ?? "0 0 0")));

        // the index path of a linked node starts at the scene of the placeable's own model
        XElement? Scene()
        {
            if (i3d is null || !source.Exists(i3d)) return null;
            if (!_referenced.TryGetValue(i3d, out var scene)) _referenced[i3d] = scene = LoadScene(i3d);
            return scene?.Root.Element("Scene");
        }
        AddPlaces(placeable, file, new Vector2(at.X, at.Z), link => NodePosition(Scene(), placement, link, skip: 0));
    }

    /// <summary>For an object built into the map; false if the map does not say what it is.</summary>
    private bool AddPreplacedPlace(string? uniqueId)
    {
        if (uniqueId is null || !_preplaced.TryGetValue(uniqueId, out var own)) return false;
        var file = GamePathOf(own.XmlFile);
        XElement? placeable = null;
        try { if (file is not null) placeable = Xml(file)?.Root; }
        catch (Exception e) { _model.Report.Warn(L.F($"{file}: nicht lesbar ({e.Message})")); }
        if (placeable is null) return false;

        // here the node itself is the root of the model, so the first index of a path is already used up
        AddPlaces(placeable, file!, new Vector2(own.World.M41, own.World.M43),
                  link => NodePosition(own.Node, own.World, link, skip: 1));
        return true;
    }

    private void AddPlaces(XElement placeable, string file, Vector2 placedAt, Func<string, Vector2?> nodePosition)
    {
        var type = (string?)placeable.Attribute("type") ?? "";
        var hotspots = placeable.Descendants("hotspot").ToList();
        var kinds = KindsOf(type, hotspots.Select(h => (string?)h.Attribute("type") ?? "").ToList());
        if (kinds.Length == 0) return;

        var given = placeable.Descendants("sellingStation").Attributes("stationName").FirstOrDefault()?.Value
                    ?? placeable.Element("storeData")?.Element("name")?.Value;
        var name = Translate(given?.Trim(), RootOf(file)) ?? Path.GetFileNameWithoutExtension(file);

        // Where the game shows the map icon: fixed positions (there can be several, e.g. two train stations),
        // else the linked node of the model, else where the object stands.
        var positions = new List<Vector2>();
        foreach (var hotspot in hotspots)
        {
            var fix = ((string?)hotspot.Attribute("worldPosition"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fix is { Length: 2 }) positions.Add(new Vector2(Number(fix[0], 0), Number(fix[1], 0)));
        }
        foreach (var link in hotspots.Select(h => (string?)h.Attribute("linkNode")))
        {
            if (positions.Count > 0) break;
            if (link is null) continue;
            var path = (string?)placeable.Element("i3dMappings")?.Elements("i3dMapping")
                           .FirstOrDefault(m => (string?)m.Attribute("id") == link)?.Attribute("node") ?? link;
            if (nodePosition(path) is { } found) positions.Add(found);
        }
        if (positions.Count == 0 && placedAt != Vector2.Zero) positions.Add(placedAt);
        if (positions.Count == 0)     // parked at the origin: the real location is unknown
        {
            _model.Report.Warn(L.F($"{name}: Ort nicht bestimmbar, daher ohne Symbol."));
            return;
        }

        foreach (var position in positions.Distinct())
        {
            if (Math.Abs(position.X) > _model.Size / 2 || Math.Abs(position.Y) > _model.Size / 2)
                _model.Report.Warn(L.F($"{name}: liegt außerhalb der Map, daher ohne Symbol."));
            else _model.Places.Add(new Place(kinds, name, position, file));
        }
    }

    /// <summary>World position of an index path like "0&gt;1|2" (child 0 of the start, then child 1, then child 2).</summary>
    private static Vector2? NodePosition(XElement? start, Matrix4x4 world, string indexPath, int skip)
    {
        var node = start;
        foreach (var part in indexPath.Split(['>', '|'], StringSplitOptions.RemoveEmptyEntries).Skip(skip))
        {
            if (node is null || !int.TryParse(part, out var index)) return null;
            node = node.Elements().ElementAtOrDefault(index);
            if (node is not null) world = Local(node) * world;
        }
        return node is null ? null : new Vector2(world.M41, world.M43);
    }

    /// <summary>Resolves "$l10n_key" with the mod's own texts; null if the text is only known to the game.</summary>
    private string? Translate(string? text, string root)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (!text.StartsWith("$l10n_", StringComparison.Ordinal)) return text;
        if (!_texts.TryGetValue(root, out var texts)) _texts[root] = texts = LoadTexts(root);
        return texts.GetValueOrDefault(text[6..]);
    }

    private Dictionary<string, string> LoadTexts(string root)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        string At(string path) => root.Length == 0 ? path : root + "/" + path;
        void Read(IEnumerable<XElement> entries)
        {
            foreach (var t in entries)
            {
                var key = (string?)t.Attribute("name") ?? (string?)t.Attribute("k");
                var value = (string?)t.Attribute("text") ?? (string?)t.Attribute("v")
                            ?? t.Element("de")?.Value ?? t.Element("en")?.Value;
                if (key is not null && value is not null) texts.TryAdd(key, value.Trim());
            }
        }
        try
        {
            var l10n = Xml(At("modDesc.xml"))?.Root?.Element("l10n");
            if (l10n is null) return texts;
            Read(l10n.Elements("text"));
            if ((string?)l10n.Attribute("filenamePrefix") is { } prefix)
                foreach (var language in new[] { "de", "en" })
                {
                    var file = At($"{prefix}_{language}.xml");
                    if (source.Exists(file)) Read(Xml(file)!.Root!.Descendants().Where(e => e.Name.LocalName is "text" or "e"));
                }
        }
        catch (Exception e) { _model.Report.Warn(L.F($"Texte von {(root.Length == 0 ? L.T("der Map") : root)} nicht lesbar ({e.Message})")); }
        return texts;
    }

    public static string NameOf(PlaceKind kind) => kind switch
    {
        PlaceKind.Farm => L.T("Hof"),
        PlaceKind.SellPoint => L.T("Verkaufsstelle"),
        PlaceKind.Production => L.T("Produktion"),
        PlaceKind.Fuel => L.T("Tankstelle"),
        PlaceKind.Animals => L.T("Tierhaltung"),
        PlaceKind.Dealer => L.T("Händler/Werkstatt"),
        PlaceKind.Supply => L.T("Einkauf"),
        PlaceKind.Charging => L.T("Ladestation"),
        _ => L.T("Lager"),
    };

    private void ReportPlaces()
    {
        foreach (var p in _model.Places.OrderBy(p => p.Kinds[0]).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            _model.Report.Places.Add($"{string.Join(" + ", p.Kinds.Select(NameOf))}: {p.Name} ({p.Position.X:0}, {p.Position.Y:0})");
        _model.Report.Facts[L.T("Orte")] = _model.Places.Count == 0 ? L.T("keine erkannt") :
            string.Join(", ", _model.Places.SelectMany(p => p.Kinds).GroupBy(k => k).OrderBy(g => g.Key).Select(g => $"{NameOf(g.Key)} {g.Count()}"));
    }
}
