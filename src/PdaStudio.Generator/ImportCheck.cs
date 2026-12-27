using PdaStudio.Text;
using PdaStudio.Geo;

namespace PdaStudio.Generator;

/// <summary>One object a problem was found at, with the spot in metres of the map.</summary>
public sealed record ImportCase(LocalFeature Feature, double X, double Z);

/// <param name="Fix">What correcting it does; empty if it can only be reported.</param>
/// <param name="Suggested">Whether the correction is on to begin with.</param>
public sealed record ImportFinding(string Id, string Title, string Explanation, string Fix, bool Suggested, IReadOnlyList<ImportCase> Cases);

/// <summary>
/// Looks through loaded map data before it becomes a map: what is broken, twice, unconnected or in the way.
/// Corrections work on a copy; the loaded data stay as they are.
/// </summary>
public static class ImportCheck
{
    public const string Broken = "kaputt", Double = "doppelt", Gap = "luecke", OnRoad = "aufstrasse", Outside = "ausserhalb";
    /// <summary>A road ending this close to another one, without touching it, is taken as a gap.</summary>
    public const double GapReach = 4;

    private static bool IsRoad(GeoLayer l) => l is GeoLayer.MainRoad or GeoLayer.SideRoad or GeoLayer.VillageRoad or GeoLayer.Driveway or GeoLayer.Track or GeoLayer.ForestTrack;
    private static double WidthOf(GeoLayer l) => l switch { GeoLayer.MainRoad => 8, GeoLayer.SideRoad => 7, GeoLayer.VillageRoad => 6, GeoLayer.Driveway => 3.5, _ => 4 };
    private static bool Tagged(LocalFeature f, string key) => f.Source.Tags.TryGetValue(key, out var v) && v != "no";
    private static bool Apart(LocalFeature f) => Tagged(f, "bridge") || Tagged(f, "tunnel");
    private static (double X, double Z) Middle(LocalFeature f) => ((f.MinX + f.MaxX) / 2, (f.MinZ + f.MaxZ) / 2);
    private static ImportCase Case(LocalFeature f) => new(f, Middle(f).X, Middle(f).Z);

    public static List<ImportFinding> Run(GeoData data)
    {
        var result = new List<ImportFinding>();
        double half = data.Area.TerrainSize / 2.0;
        void Add(string id, string title, string explanation, string fix, bool suggested, List<ImportCase> cases)
        {
            if (cases.Count > 0) result.Add(new ImportFinding(id, title, explanation, fix, suggested, cases));
        }

        Add(Broken, L.T("Unbrauchbare Objekte"), L.T("Gebäude ohne Fläche oder Wege ohne Länge."), "weglassen", true, [.. BrokenOnes(data).Select(Case)]);
        Add(Double, L.T("Doppelte Objekte"), L.T("Dasselbe Gebäude oder derselbe Weg ist zweimal eingetragen."), L.T("nur einmal übernehmen"), true, [.. Doubles(data).Select(Case)]);
        Add(Gap, L.T("Lücken im Straßennetz"), L.F($"Eine Straße endet höchstens {GapReach:0} m vor einer anderen, ohne sie zu berühren."), "verbinden", true,
            [.. Gaps(data).Select(g => new ImportCase(g.Way, g.From.X, g.From.Z))]);
        Add(OnRoad, L.T("Gebäude auf der Straße"), L.T("Die Mitte liegt auf einer Fahrbahn. Das kann eine echte Durchfahrt sein."), L.T("Gebäude weglassen"), false,
            [.. HousesOnRoads(data).Select(Case)]);
        Add(Outside, L.T("Außerhalb des Ausschnitts"), L.T("Der Server liefert auch Objekte, die ganz außerhalb liegen. Sie kommen nicht in die Karte."), "", false,
            [.. data.Features.Where(f => f.Layer != GeoLayer.Boundary && (f.MinX > half || f.MaxX < -half || f.MinZ > half || f.MaxZ < -half)).Select(Case)]);
        return result;
    }

    /// <summary>The data with the chosen corrections made.</summary>
    public static GeoData Fix(GeoData data, IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return data;
        var drop = new HashSet<LocalFeature>();
        if (ids.Contains(Broken)) drop.UnionWith(BrokenOnes(data));
        if (ids.Contains(Double)) drop.UnionWith(Doubles(data));
        if (ids.Contains(OnRoad)) drop.UnionWith(HousesOnRoads(data));
        var joined = new Dictionary<LocalFeature, (double X, double Z)[][]>();
        if (ids.Contains(Gap))
            foreach (var gap in Gaps(data))
            {
                if (!joined.TryGetValue(gap.Way, out var parts)) parts = joined[gap.Way] = [.. gap.Way.Parts.Select(p => p.ToArray())];
                parts[gap.Part] = gap.AtStart ? [gap.To, .. parts[gap.Part]] : [.. parts[gap.Part], gap.To];
            }
        var features = data.Features.Where(f => !drop.Contains(f))
            .Select(f => joined.TryGetValue(f, out var parts) ? With(f, parts) : f).ToList();
        return new GeoData { Area = data.Area, Features = features, Source = data.Source };
    }

    private static LocalFeature With(LocalFeature f, (double X, double Z)[][] parts) => new()
    {
        Source = f.Source, Parts = parts, Layer = f.Layer,
        MinX = parts.Min(p => p.Min(q => q.X)), MaxX = parts.Max(p => p.Max(q => q.X)),
        MinZ = parts.Min(p => p.Min(q => q.Z)), MaxZ = parts.Max(p => p.Max(q => q.Z)),
    };

    private static IEnumerable<LocalFeature> BrokenOnes(GeoData data) => data.Features.Where(f =>
        f.Layer == GeoLayer.Building ? f.Parts.All(p => p.Length < 4) || Math.Abs(f.Area()) < 5
        : !f.Layer.IsArea() && f.Layer != GeoLayer.Boundary && f.Length() < 0.5);

    /// <summary>All but the first of each group of the same thing.</summary>
    private static List<LocalFeature> Doubles(GeoData data)
    {
        var result = new List<LocalFeature>();
        var houses = new Dictionary<(long, long), List<(LocalFeature F, double Area)>>();
        var ways = new HashSet<string>();
        foreach (var f in data.Features)
        {
            if (f.Layer == GeoLayer.Building)
            {
                var (x, z) = Middle(f);
                double area = Math.Abs(f.Area());
                if (area < 5) continue;
                long cx = (long)Math.Floor(x / 4), cz = (long)Math.Floor(z / 4);
                bool twice = false;
                for (long i = cx - 1; i <= cx + 1 && !twice; i++)
                for (long k = cz - 1; k <= cz + 1 && !twice; k++)
                    twice = houses.TryGetValue((i, k), out var near) && near.Any(o =>
                        Math.Abs(Middle(o.F).X - x) < 1 && Math.Abs(Middle(o.F).Z - z) < 1 && Math.Abs(o.Area - area) < area * 0.1);
                if (twice) { result.Add(f); continue; }
                if (!houses.TryGetValue((cx, cz), out var list)) houses[(cx, cz)] = list = [];
                list.Add((f, area));
            }
            else if (!f.Layer.IsArea() && f.Layer != GeoLayer.Boundary && f.Length() >= 0.5)
            {
                // the same points, in either direction
                string Text(IEnumerable<(double X, double Z)> line) => string.Join(";", line.Select(p => FormattableString.Invariant($"{p.X:0.0},{p.Z:0.0}")));
                var key = string.Join("|", f.Parts.Select(p => { string a = Text(p), b = Text(p.Reverse()); return string.CompareOrdinal(a, b) < 0 ? a : b; }));
                if (!ways.Add($"{f.Layer}:{Tagged(f, "bridge")}:{key}")) result.Add(f);
            }
        }
        return result;
    }

    private sealed record GapAt(LocalFeature Way, int Part, bool AtStart, (double X, double Z) From, (double X, double Z) To);

    private static List<GapAt> Gaps(GeoData data)
    {
        var roads = data.Features.Where(f => IsRoad(f.Layer) && !Apart(f) && f.Length() >= 0.5).ToList();
        double half = data.Area.TerrainSize / 2.0;
        var result = new List<GapAt>();
        foreach (var way in roads)
            for (int part = 0; part < way.Parts.Length; part++)
            {
                var line = way.Parts[part];
                if (line.Length < 2 || line[0] == line[^1]) continue;
                foreach (bool start in new[] { true, false })
                {
                    var end = start ? line[0] : line[^1];
                    if (Math.Max(Math.Abs(end.X), Math.Abs(end.Z)) > half) continue;
                    double best = GapReach;
                    (double X, double Z)? to = null;
                    bool touches = false;
                    foreach (var other in roads)
                    {
                        if (other == way || end.X < other.MinX - GapReach || end.X > other.MaxX + GapReach || end.Z < other.MinZ - GapReach || end.Z > other.MaxZ + GapReach) continue;
                        foreach (var o in other.Parts)
                            for (int i = 0; i + 1 < o.Length; i++)
                            {
                                double dx = o[i + 1].X - o[i].X, dz = o[i + 1].Z - o[i].Z;
                                double t = Math.Clamp(((end.X - o[i].X) * dx + (end.Z - o[i].Z) * dz) / Math.Max(dx * dx + dz * dz, 1e-9), 0, 1);
                                var on = (X: o[i].X + dx * t, Z: o[i].Z + dz * t);
                                double d = Math.Sqrt((end.X - on.X) * (end.X - on.X) + (end.Z - on.Z) * (end.Z - on.Z));
                                if (d < 0.3) touches = true;
                                else if (d <= best) (best, to) = (d, on);
                            }
                        if (touches) break;
                    }
                    if (!touches && to is { } target) result.Add(new GapAt(way, part, start, end, target));
                }
            }
        return result;
    }

    private static IEnumerable<LocalFeature> HousesOnRoads(GeoData data)
    {
        var roads = data.Features.Where(f => IsRoad(f.Layer) && !Apart(f)).ToList();
        foreach (var house in data.Features.Where(f => f.Layer == GeoLayer.Building))
        {
            var (x, z) = Middle(house);
            if (roads.Any(r => x >= r.MinX - 5 && x <= r.MaxX + 5 && z >= r.MinZ - 5 && z <= r.MaxZ + 5 && r.Distance(x, z) < WidthOf(r.Layer) / 2))
                yield return house;
        }
    }
}
