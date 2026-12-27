using PdaStudio.Text;
using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>The planning data of a map as a documented, versioned file; see docs/BLUEPRINT.md.</summary>
public static class Blueprint
{
    public const string FormatName = "pdastudio-blueprint";
    public const int Version = 1;
    public const string Extension = ".blueprint.json";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public static string Write(MapData data, GeneratorSettings? settings)
    {
        static float R(float v) => MathF.Round(v, 2);
        static float[][] Points(Vector2[] points) => [.. points.Select(p => new[] { R(p.X), R(p.Y) })];
        static float[] Point(Vector2 p) => [R(p.X), R(p.Y)];
        static string Herkunft(Origin origin) => origin switch { Origin.Map => "map", Origin.Generator => "generator", _ => "hand" };

        object Area(MapArea a) => new { id = a.Id, nummer = a.Number, mitte = Point(a.Centre), quadratmeter = MathF.Round(a.SquareMetres), umriss = Points(a.Outline), herkunft = Herkunft(a.Origin) };
        object Line(MapLine l) => new
        {
            id = l.Id, art = l.Kind.ToString(), breite = R(l.Width), punkte = Points(l.Points),
            breiten = l.Widths?.Select(R), hoehen = l.Heights?.Select(R), herkunft = Herkunft(l.Origin),
        };
        IEnumerable<object> Areas(AreaKind kind) => data.Areas.Where(a => a.Kind == kind).Select(Area);
        IEnumerable<object> Spots(PointKind kind) => data.Points.Where(p => p.Kind == kind)
            .Select(p => new { id = p.Id, name = p.Name, art = p.Place?.ToString(), position = Point(p.Position), herkunft = Herkunft(p.Origin) });

        return JsonSerializer.Serialize(new
        {
            format = FormatName,
            version = Version,
            name = data.Name,
            groesse = data.Size,
            koordinaten = new { einheit = "m", ursprung = L.T("Kartenmitte"), x = L.T("Osten"), z = L.T("Süden") },
            generator = settings is null ? null : new
            {
                generatorversion = GeneratorSettings.Version, seed = settings.Seed, groesse = settings.Size,
                landschaft = settings.Landscape.ToString(), gewaesser = settings.Waters.ToString(), landwirtschaft = settings.Agriculture.ToString(),
                orte = settings.Settlements.ToString(), anzahlOrte = settings.Places, strassennetz = settings.Roads.ToString(),
                wald = settings.Woodland.ToString(), plaetze = settings.Yards.ToString(), hoefe = settings.Farms,
            },
            felder = Areas(AreaKind.Field),
            waelder = Areas(AreaKind.Wood),
            seen = Areas(AreaKind.Lake),
            gebaeude = Areas(AreaKind.Building),
            strassen = data.Lines.Where(l => l.Kind is LineKind.MainRoad or LineKind.Street or LineKind.Track).Select(Line),
            gewaesser = data.Lines.Where(l => l.Kind is LineKind.River or LineKind.Brook).Select(Line),
            standorte = Spots(PointKind.Place),
            orte = Spots(PointKind.Village),
            beschriftungen = Spots(PointKind.Label),
            unbekannt = data.Unknown,
        }, Json);
    }
}
