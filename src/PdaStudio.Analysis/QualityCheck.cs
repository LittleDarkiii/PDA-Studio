using PdaStudio.Text;
using System.Numerics;
using PdaStudio.Core;

namespace PdaStudio.Analysis;

public enum Severity { Error, Warning, Note }

/// <param name="Why">What was found and why it matters.</param>
/// <param name="At">World position, if the finding belongs to a spot.</param>
public sealed record Finding(Severity Severity, string Title, string Why, Vector2? At = null);

/// <summary>What the checks are told besides the map itself.</summary>
public sealed record CheckInput
{
    /// <summary>Messages of the analysis of an existing map.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
    /// <summary>Placed objects whose model could not be read, with their number.</summary>
    public IReadOnlyDictionary<string, int> MissingObjects { get; init; } = new Dictionary<string, int>();
    /// <summary>Materials with much ground area that were not classified, with square metres.</summary>
    public IReadOnlyDictionary<string, float> UnclassifiedMaterials { get; init; } = new Dictionary<string, float>();
    /// <summary>What the terrain checks of the generator found.</summary>
    public IReadOnlyList<string> TerrainProblems { get; init; } = [];
    /// <summary>False if an existing map ships no PDA image that could be replaced.</summary>
    public bool HasPdaImage { get; init; } = true;
    public bool ExportsNumbers { get; init; }
    public bool ExportsSymbols { get; init; }
}

/// <summary>Looks for faults in a map. Every finding says why it is one.</summary>
public static class QualityCheck
{
    private const int MaxFarmlands = 254;

    public static List<Finding> Run(MapData data, CheckInput input)
    {
        var found = new List<Finding>();
        void Add(Severity severity, string title, string why, Vector2? at = null) => found.Add(new Finding(severity, title, why, at));
        float half = data.Size / 2;
        bool Outside(Vector2 p) => Math.Abs(p.X) > half + 0.5f || Math.Abs(p.Y) > half + 0.5f;
        var fields = data.Areas.Where(a => a.Kind == AreaKind.Field).ToList();

        // ---- fields
        if (fields.Count == 0) Add(Severity.Warning, L.T("Keine Felder"), L.T("In den Kartendaten ist kein Feld. Ohne Felder bleibt die PDA-Karte leer an den wichtigsten Stellen."));
        var crossed = new List<MapArea>();
        foreach (var field in fields)
        {
            string name = L.F($"Feld {field.Number}");
            if (field.Outline.Length < 3) { Add(Severity.Error, L.F($"{name}: kein Umriss"), L.T("Ein Feld braucht mindestens drei Eckpunkte."), field.Centre); continue; }
            if (field.Outline.Any(Outside)) Add(Severity.Error, L.F($"{name} liegt außerhalb der Karte"), L.T("Mindestens ein Eckpunkt liegt jenseits des Kartenrands."), field.Centre);
            if (field.SquareMetres < 500) Add(Severity.Warning, L.F($"{name} ist sehr klein"), L.F($"Nur {field.SquareMetres:0} m². Das ist meist ein Rest oder ein Zeichenfehler."), field.Centre);
            if (CrossingLoop(field.Outline) is { } loop && data.Generated)
                Add(loop < SmallLoop ? Severity.Note : Severity.Warning, L.F($"{name}: Umriss überschneidet sich"),
                    loop < SmallLoop ? L.F($"Die Feldgrenze bildet eine kleine Schleife von etwa {Math.Ceiling(loop):0} m². Auf der PDA fällt das kaum auf.")
                        : L.F($"Die Feldgrenze kreuzt sich selbst (Schleife von etwa {loop:0} m²). Fläche und Darstellung stimmen dann nicht."), field.Centre);
            // maps join several parts or cut out holes within one polygon: that crosses on purpose, so it is only noted
            else if (!data.Generated && CrossingLoop(field.Outline) is >= SmallLoop) crossed.Add(field);
            if (field.Number is null or <= 0) Add(Severity.Warning, L.T("Feld ohne Nummer"), L.T("Unter diesem Feld wurde kein Farmland gefunden."), field.Centre);
        }
        if (crossed.Count > 0)
            Add(Severity.Note, $"{crossed.Count} {(crossed.Count == 1 ? L.T("Feld hat einen Umriss, der sich kreuzt") : L.T("Felder haben Umrisse, die sich kreuzen"))}",
                L.F($"Feld {string.Join(", ", crossed.Take(20).Select(f => f.Number))}{(crossed.Count > 20 ? L.T(" und weitere") : "")}. Das ist oft Absicht (mehrere Teilflächen oder Aussparungen in einem Feld). ")
                + L.T("Schau nur nach, wenn ein Feld auf der Karte falsch aussieht."), crossed[0].Centre);
        foreach (var group in fields.Where(f => f.Number > 0).GroupBy(f => f.Number).Where(g => g.Count() > 1))
            Add(Severity.Warning, L.F($"Feldnummer {group.Key} kommt {group.Count()}-mal vor"),
                L.T("Das Spiel ordnet Felder über das Farmland zu. Doppelte Nummern sind auf der Karte nicht zu unterscheiden."), group.First().Centre);
        foreach (var (a, b, shared) in Overlaps(fields))
            Add(Severity.Warning, L.F($"Feld {a.Number} und Feld {b.Number} überlappen"), L.F($"Etwa {shared:0} m² gehören zu beiden Feldern."), (a.Centre + b.Centre) / 2);
        if (data.Farmlands > MaxFarmlands)
            Add(Severity.Error, L.F($"{data.Farmlands} Farmlands"), L.F($"Spiel und GIANTS Editor kennen höchstens {MaxFarmlands}."));

        // ---- places and labels
        var places = data.Points.Where(p => p.Kind == PointKind.Place).ToList();
        foreach (var point in data.Points.Where(p => Outside(p.Position)))
            Add(Severity.Error, L.F($"„{point.Name}“ liegt außerhalb der Karte"), L.T("Die Koordinaten liegen jenseits des Kartenrands. Auf der PDA ist das nicht zu sehen."));
        foreach (var point in data.Points.Where(p => string.IsNullOrWhiteSpace(p.Name)))
            Add(Severity.Note, point.Kind == PointKind.Label ? L.T("Leere Beschriftung") : L.T("Standort ohne Namen"), L.T("Hier fehlt ein Text."), point.Position);
        for (int i = 0; i < places.Count; i++)
            for (int k = i + 1; k < places.Count; k++)
                if (places[i].Place == places[k].Place && places[i].Name == places[k].Name && Vector2.Distance(places[i].Position, places[k].Position) < 3)
                    Add(Severity.Note, L.F($"„{places[i].Name}“ ist doppelt"), L.T("Zwei gleiche Standorte liegen fast aufeinander."), places[i].Position);
        if (places.All(p => p.Place != PlaceKind.Farm)) Add(Severity.Note, L.T("Kein Hof"), L.T("Es ist kein Hof eingetragen."));
        if (places.All(p => p.Place != PlaceKind.SellPoint)) Add(Severity.Note, L.T("Keine Verkaufsstelle"), L.T("Es ist keine Verkaufsstelle eingetragen."));

        // ---- data and resources
        if (data.Terrain is null) Add(Severity.Warning, L.T("Kein Höhenmodell"), L.T("Gelände-Schattierung und Höhenwerte fehlen."));
        if (!input.HasPdaImage) Add(Severity.Warning, L.T("Keine eigene PDA-Datei"), L.T("Die Map bringt keine overview.dds mit, die ersetzt werden kann."));
        // the unreadable models have their own finding below
        foreach (var text in input.Warnings.Where(w => !(input.MissingObjects.Count > 0 && w.Contains(L.T("ohne lesbares Modell"))))) Add(Severity.Note, L.T("Hinweis der Analyse"), text);
        if (input.MissingObjects.Count > 0)
        {
            var missing = input.MissingObjects.OrderByDescending(p => p.Value).ToList();
            Add(Severity.Warning, L.F($"{missing.Sum(p => p.Value)} platzierte Objekte sind nicht lesbar"),
                L.F($"Sie fehlen auf der Karte, meist weil ein anderer Mod nicht installiert ist. {missing.Count} {(missing.Count == 1 ? L.T("Modell") : L.T("Modelle, am häufigsten"))}: ")
                + string.Join(", ", missing.Take(3).Select(p => $"{p.Key} ({p.Value}×)")) + L.T(". Die ganze Liste steht auf der Seite „Bestehende Map“."));
        }
        foreach (var (material, area) in input.UnclassifiedMaterials.OrderByDescending(p => p.Value).Take(5))
            if (area >= 2000)
                Add(Severity.Note, L.F($"Material „{material}“ nicht zugeordnet"), L.F($"{area:N0} m² Bodenfläche. Falls das eine Straße ist, kann man sie auf der Seite „Bestehende Map“ zuordnen."));
        foreach (var problem in input.TerrainProblems) Add(Severity.Warning, L.T("Geländeprüfung"), problem);
        if (input.ExportsNumbers || input.ExportsSymbols)
            Add(Severity.Note, L.T("Nummern oder Symbole werden mit exportiert"), L.T("Das Spiel zeichnet eigene. Für die PDA im Spiel können sie doppelt erscheinen."));

        return [.. found.OrderBy(f => f.Severity)];
    }

    /// <summary>Loops below this many square metres are only worth a note.</summary>
    private const float SmallLoop = 50;

    /// <summary>The size of the largest loop an outline ties, or null if it never crosses itself.</summary>
    private static float? CrossingLoop(Vector2[] o)
    {
        int n = o.Length;
        float? largest = null;
        for (int i = 0; i < n; i++)
            for (int k = i + 2; k < n; k++)
            {
                Vector2 a = o[i], b = o[(i + 1) % n], c = o[k], d = o[(k + 1) % n];
                if (i == 0 && k == n - 1 || !Cross(a, b, c, d)) continue;
                // the crossing cuts the outline in two parts; the smaller one is the loop
                float along = ((c.X - a.X) * (d.Y - c.Y) - (c.Y - a.Y) * (d.X - c.X)) / ((b.X - a.X) * (d.Y - c.Y) - (b.Y - a.Y) * (d.X - c.X));
                var meet = Vector2.Lerp(a, b, along);
                float one = MapData.AreaOf([meet, .. o[(i + 1)..(k + 1)]]);
                float other = MapData.AreaOf([meet, .. o[(k + 1)..], .. o[..(i + 1)]]);
                largest = Math.Max(largest ?? 0, Math.Min(one, other));
            }
        return largest;
    }

    /// <summary>True if the two stretches pass through each other; touching does not count.</summary>
    private static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float Side(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        float c1 = Side(a, b, c), c2 = Side(a, b, d), c3 = Side(c, d, a), c4 = Side(c, d, b);
        return c1 * c2 < 0 && c3 * c4 < 0;
    }

    /// <summary>Pairs of fields that share more than a strip along their border, sampled where their boxes meet.</summary>
    private static IEnumerable<(MapArea A, MapArea B, float SquareMetres)> Overlaps(List<MapArea> fields)
    {
        var boxes = fields.Where(f => f.Outline.Length >= 3)
            .Select(f => (Field: f, Min: f.Outline.Aggregate(Vector2.Min), Max: f.Outline.Aggregate(Vector2.Max)))
            .OrderBy(b => b.Min.X).ToList();
        for (int i = 0; i < boxes.Count; i++)
            for (int k = i + 1; k < boxes.Count && boxes[k].Min.X < boxes[i].Max.X; k++)
            {
                var min = Vector2.Max(boxes[i].Min, boxes[k].Min);
                var max = Vector2.Min(boxes[i].Max, boxes[k].Max);
                if (min.X >= max.X || min.Y >= max.Y) continue;
                const int steps = 24;
                int both = 0;
                for (int x = 0; x < steps; x++)
                    for (int z = 0; z < steps; z++)
                    {
                        var p = min + (max - min) * new Vector2((x + 0.5f) / steps, (z + 0.5f) / steps);
                        if (Inside(boxes[i].Field.Outline, p) && Inside(boxes[k].Field.Outline, p)) both++;
                    }
                float shared = both * (max.X - min.X) * (max.Y - min.Y) / (steps * steps);
                if (shared > Math.Max(200, 0.02f * Math.Min(boxes[i].Field.SquareMetres, boxes[k].Field.SquareMetres)))
                    yield return (boxes[i].Field, boxes[k].Field, shared);
            }
    }

    private static bool Inside(Vector2[] polygon, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            if (polygon[i].Y > p.Y != polygon[j].Y > p.Y && p.X < (polygon[j].X - polygon[i].X) * (p.Y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y) + polygon[i].X)
                inside = !inside;
        return inside;
    }
}
