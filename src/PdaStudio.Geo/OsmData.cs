using PdaStudio.Text;
using System.Globalization;
using System.Text.Json;
using System.Xml;

namespace PdaStudio.Geo;

/// <summary>The layers, in the order they are drawn: areas first, lines over them, buildings on top.</summary>
public enum GeoLayer
{
    Residential, Industrial, Commercial, Farmland, Meadow, OtherLand, Forest, WaterArea, Boundary,
    Stream, River, Footway, ForestTrack, Track, Driveway, VillageRoad, SideRoad, MainRoad, Building,
}

public static class GeoLayers
{
    public static string Name(this GeoLayer layer) => layer switch
    {
        GeoLayer.Residential => L.T("Wohngebiete"), GeoLayer.Industrial => L.T("Industriegebiete"), GeoLayer.Commercial => L.T("Gewerbegebiete"),
        GeoLayer.Farmland => L.T("Äcker"), GeoLayer.Meadow => "Wiesen", GeoLayer.OtherLand => L.T("Sonstige Flächen"), GeoLayer.Forest => L.T("Wälder"),
        GeoLayer.WaterArea => L.T("Seen und Wasserflächen"), GeoLayer.Boundary => L.T("Ortsgrenzen"), GeoLayer.Stream => L.T("Bäche und Gräben"),
        GeoLayer.River => L.T("Flüsse"), GeoLayer.Footway => L.T("Fußwege"), GeoLayer.ForestTrack => L.T("Waldwege"), GeoLayer.Track => L.T("Feld- und Wirtschaftswege"),
        GeoLayer.Driveway => L.T("Zufahrten"), GeoLayer.VillageRoad => L.T("Dorfstraßen"), GeoLayer.SideRoad => L.T("Nebenstraßen"),
        GeoLayer.MainRoad => L.T("Hauptstraßen"), _ => L.T("Gebäude"),
    };

    public static bool IsArea(this GeoLayer layer) => layer is <= GeoLayer.WaterArea or GeoLayer.Building;
}

/// <summary>
/// One object of OpenStreetMap. An area has closed rings (outer and inner alike: what lies inside an odd number of
/// them belongs to it), a way has one or more lines.
/// </summary>
public sealed record GeoFeature(string Id, GeoLayer Layer, string Name, IReadOnlyDictionary<string, string> Tags, IReadOnlyList<GeoPoint[]> Parts);

public static class OsmData
{
    /// <summary>Which layer an object belongs to; null for what a map does not need.</summary>
    public static GeoLayer? Classify(IReadOnlyDictionary<string, string> tags, bool closed)
    {
        string Tag(string key) => tags.TryGetValue(key, out var v) ? v : "";
        if (Tag("boundary") == "administrative") return Tag("admin_level") is "8" or "9" or "10" ? GeoLayer.Boundary : null;
        if (Tag("building") is { Length: > 0 } and not "no") return closed ? GeoLayer.Building : null;
        switch (Tag("highway"))
        {
            case "motorway" or "trunk" or "primary" or "secondary" or "motorway_link" or "trunk_link" or "primary_link" or "secondary_link": return GeoLayer.MainRoad;
            case "tertiary" or "tertiary_link" or "unclassified": return GeoLayer.SideRoad;
            case "residential" or "living_street" or "pedestrian" or "road": return GeoLayer.VillageRoad;
            case "service": return GeoLayer.Driveway;
            case "track": return GeoLayer.Track;
            case "path" or "footway" or "cycleway" or "bridleway" or "steps": return GeoLayer.Footway;
            case { Length: > 0 }: return null;          // planned, under construction and the like
        }
        switch (Tag("waterway"))
        {
            case "river" or "canal": return GeoLayer.River;
            case "stream" or "ditch" or "drain": return GeoLayer.Stream;
        }
        if (!closed) return null;
        if (Tag("natural") == "water" || Tag("waterway") == "riverbank" || Tag("landuse") is "reservoir" or "basin") return GeoLayer.WaterArea;
        if (Tag("landuse") == "forest" || Tag("natural") == "wood") return GeoLayer.Forest;
        return Tag("landuse") switch
        {
            "residential" => GeoLayer.Residential,
            "industrial" => GeoLayer.Industrial,
            "commercial" or "retail" => GeoLayer.Commercial,
            "farmland" or "orchard" or "vineyard" => GeoLayer.Farmland,
            "meadow" or "grass" => GeoLayer.Meadow,
            { Length: > 0 } => GeoLayer.OtherLand,
            _ => Tag("natural") is "scrub" or "heath" or "wetland" ? GeoLayer.OtherLand : Tag("natural") == "grassland" ? GeoLayer.Meadow : null,
        };
    }

    /// <summary>The answer of the Overpass server to a query with "out geom".</summary>
    public static List<GeoFeature> FromOverpass(Stream json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("remark", out var remark) && remark.GetString() is { } r && r.Contains("error", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(L.T("Der Server hat die Daten nicht vollständig geliefert: ") + r);
        var features = new List<GeoFeature>();
        static GeoPoint[] Line(JsonElement geometry) =>
            [.. geometry.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object)
                .Select(p => new GeoPoint(p.GetProperty("lat").GetDouble(), p.GetProperty("lon").GetDouble()))];

        foreach (var e in document.RootElement.GetProperty("elements").EnumerateArray())
        {
            if (!e.TryGetProperty("tags", out var t)) continue;
            var tags = t.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString());
            var type = e.GetProperty("type").GetString();
            var id = $"{type}/{e.GetProperty("id").GetInt64()}";
            var lines = new List<GeoPoint[]>();
            if (type == "way" && e.TryGetProperty("geometry", out var g)) lines.Add(Line(g));
            else if (type == "relation" && e.TryGetProperty("members", out var members))
                foreach (var m in members.EnumerateArray())
                    if (m.TryGetProperty("geometry", out var part) && m.TryGetProperty("type", out var kind) && kind.GetString() == "way") lines.Add(Line(part));
            Add(features, id, tags, lines, type == "relation");
        }
        return features;
    }

    /// <summary>An .osm file (XML), as the OpenStreetMap website or an extract service delivers it. Only what touches the box.</summary>
    public static List<GeoFeature> FromOsmFile(Stream xml, GeoPoint southWest, GeoPoint northEast, CancellationToken cancel = default)
    {
        var nodes = new Dictionary<long, GeoPoint>();
        var ways = new Dictionary<long, (long[] Nodes, Dictionary<string, string> Tags)>();
        var relations = new List<(long Id, List<long> Ways, Dictionary<string, string> Tags)>();
        using var reader = XmlReader.Create(xml, new XmlReaderSettings { IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Prohibit });
        reader.MoveToContent();
        if (reader.Name != "osm") throw new InvalidDataException(L.T("Das ist keine .osm-Datei."));
        reader.Read();
        int count = 0;
        while (!reader.EOF)
        {
            if (++count % 10000 == 0) cancel.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
            var name = reader.Name;
            if (name is not ("node" or "way" or "relation")) { reader.Skip(); continue; }
            long id = long.Parse(reader.GetAttribute("id")!, CultureInfo.InvariantCulture);
            if (name == "node")
            {
                if (reader.GetAttribute("lat") is { } lat && reader.GetAttribute("lon") is { } lon)
                    nodes[id] = new GeoPoint(double.Parse(lat, CultureInfo.InvariantCulture), double.Parse(lon, CultureInfo.InvariantCulture));
                reader.Skip();
                continue;
            }
            var tags = new Dictionary<string, string>();
            var refs = new List<long>();
            using (var inner = reader.ReadSubtree())
                while (inner.Read())
                {
                    if (inner.NodeType != XmlNodeType.Element) continue;
                    if (inner.Name == "tag") tags[inner.GetAttribute("k")!] = inner.GetAttribute("v") ?? "";
                    else if (inner.Name == "nd" || inner.Name == "member" && inner.GetAttribute("type") == "way")
                        refs.Add(long.Parse(inner.GetAttribute("ref")!, CultureInfo.InvariantCulture));
                }
            reader.Read();
            if (name == "way") ways[id] = ([.. refs], tags);
            else if (tags.Count > 0) relations.Add((id, refs, tags));
        }

        GeoPoint[] Line(long way) => ways.TryGetValue(way, out var w) ? [.. w.Nodes.Where(nodes.ContainsKey).Select(n => nodes[n])] : [];
        bool Touches(List<GeoPoint[]> lines)
        {
            var all = lines.SelectMany(l => l).ToList();
            return all.Count > 0 && all.Max(p => p.Lat) >= southWest.Lat && all.Min(p => p.Lat) <= northEast.Lat
                   && all.Max(p => p.Lon) >= southWest.Lon && all.Min(p => p.Lon) <= northEast.Lon;
        }
        var features = new List<GeoFeature>();
        foreach (var (id, way) in ways)
        {
            if (way.Tags.Count == 0) continue;
            List<GeoPoint[]> lines = [Line(id)];
            if (Touches(lines)) Add(features, $"way/{id}", way.Tags, lines, false);
        }
        foreach (var (id, members, tags) in relations)
        {
            var lines = members.Select(Line).Where(l => l.Length > 1).ToList();
            if (Touches(lines)) Add(features, $"relation/{id}", tags, lines, true);
        }
        return features;
    }

    private static void Add(List<GeoFeature> to, string id, Dictionary<string, string> tags, List<GeoPoint[]> lines, bool relation)
    {
        lines.RemoveAll(l => l.Length < 2);
        if (lines.Count == 0) return;
        var rings = relation || lines.Any(Closed) ? Stitch(lines) : lines;
        bool closed = rings.All(r => r.Length > 3 && Closed(r));
        // of relations only areas and boundaries: routes and the like would double the roads
        var layer = Classify(tags, closed);
        if (layer is null || relation && !(layer.Value.IsArea() || layer == GeoLayer.Boundary)) return;
        // a boundary stays a line: the server cuts it off at the edge
        var parts = layer.Value.IsArea() ? rings : lines;
        to.Add(new GeoFeature(id, layer.Value, tags.GetValueOrDefault("name", ""), tags, parts));
    }

    private static bool Closed(GeoPoint[] line) => line[0] == line[^1];

    /// <summary>Puts the pieces of an outline together end to end.</summary>
    public static List<GeoPoint[]> Stitch(IEnumerable<GeoPoint[]> pieces)
    {
        var open = pieces.ToList();
        var done = new List<GeoPoint[]>();
        var ends = new Dictionary<GeoPoint, List<int>>();
        var used = new bool[open.Count];
        for (int i = 0; i < open.Count; i++)
            foreach (var p in new[] { open[i][0], open[i][^1] })
            {
                if (!ends.TryGetValue(p, out var list)) ends[p] = list = [];
                list.Add(i);
            }
        for (int i = 0; i < open.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            var line = new List<GeoPoint>(open[i]);
            while (line[0] != line[^1])
            {
                int next = ends.TryGetValue(line[^1], out var list) ? list.FindIndex(k => !used[k]) : -1;
                if (next < 0) break;
                var piece = open[list![next]];
                used[list[next]] = true;
                line.AddRange(piece[0] == line[^1] ? piece.Skip(1) : piece.Reverse().Skip(1));
            }
            done.Add([.. line]);
        }
        return done;
    }
}
