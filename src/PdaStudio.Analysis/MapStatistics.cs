using PdaStudio.Text;
using System.Globalization;
using PdaStudio.Core;

namespace PdaStudio.Analysis;

/// <summary>How far a value can be trusted.</summary>
public enum Accuracy { Exact, Estimated, Unknown }

/// <param name="Source">Where the value comes from, in plain words.</param>
public sealed record Statistic(string Group, string Name, string Value, string Source, Accuracy Accuracy);

/// <summary>Figures about a map. What the data does not tell is listed as unknown, never guessed.</summary>
public static class MapStatistics
{
    private static readonly CultureInfo German = L.Culture;
    private const string Unknown = "unbekannt";

    public static List<Statistic> Of(MapData data)
    {
        bool made = data.Generated;
        var list = new List<Statistic>();
        string source = made ? "Generator" : L.T("Map-Dateien");
        void Add(string group, string name, string value, string from, Accuracy accuracy = Accuracy.Exact) =>
            list.Add(new Statistic(group, name, value, from, accuracy));
        void Missing(string group, string name, string why) => list.Add(new Statistic(group, name, Unknown, why, Accuracy.Unknown));
        string Share(double squareMetres) => (squareMetres / ((double)data.Size * data.Size)).ToString("P1", German);
        static string Hectares(double squareMetres) => (squareMetres / 10_000).ToString("N1", German) + " ha";
        static string Number(int n) => n.ToString("N0", German);
        static string Way(double metres) => metres >= 1000 ? (metres / 1000).ToString("N1", German) + " km" : metres.ToString("N0", German) + " m";

        Add(L.T("Karte"), L.T("Kantenlänge"), $"{data.Size.ToString("N0", German)} m", made ? L.T("Einstellung") : "map.xml");
        Add(L.T("Karte"), L.T("Fläche"), Hectares((double)data.Size * data.Size), L.T("aus der Kantenlänge berechnet"));
        if (data.Terrain is { } t)
        {
            float low = t.Heights.Min(), high = t.Heights.Max();
            Add(L.T("Karte"), L.T("Höhen"), L.F($"{low.ToString("N0", German)} bis {high.ToString("N0", German)} m"), made ? L.T("Höhenmodell des Generators") : L.T("Höhenmodell der Map (dem.png)"));
            Add(L.T("Karte"), L.T("Höhenunterschied"), $"{(high - low).ToString("N0", German)} m", L.T("aus dem Höhenmodell"));
        }
        else Missing(L.T("Karte"), L.T("Höhen"), L.T("kein lesbares Höhenmodell"));

        var fields = data.Areas.Where(a => a.Kind == AreaKind.Field).ToList();
        string outlines = made ? L.T("Feldumrisse des Generators") : L.T("Feldumrisse aus der map.i3d");
        Add(L.T("Felder"), L.T("Anzahl"), Number(fields.Count), outlines);
        if (fields.Count > 0)
        {
            double sum = fields.Sum(f => (double)f.SquareMetres);
            Add(L.T("Felder"), L.T("Gesamtfläche"), Hectares(sum), outlines);
            Add(L.T("Felder"), L.T("Anteil an der Karte"), Share(sum), L.T("Gesamtfläche geteilt durch Kartenfläche"));
            Add(L.T("Felder"), L.T("Durchschnitt"), Hectares(sum / fields.Count), outlines);
            Add(L.T("Felder"), L.T("Kleinstes"), Hectares(fields.Min(f => f.SquareMetres)), outlines);
            Add(L.T("Felder"), L.T("Größtes"), Hectares(fields.Max(f => f.SquareMetres)), outlines);
        }
        if (data.Farmlands is { } farmlands)
            Add(L.T("Felder"), "Farmlands", L.F($"{Number(farmlands)} von höchstens 254"),
                made ? L.T("Felder und größere Wälder") : L.T("Farmland-Ebene der Map"), made ? Accuracy.Estimated : Accuracy.Exact);
        else Missing(L.T("Felder"), "Farmlands", L.T("keine Farmland-Ebene gefunden"));

        if (made)
        {
            foreach (var (kind, name) in new[] { (LineKind.MainRoad, L.T("Landstraßen")), (LineKind.Street, L.T("Ortsstraßen")), (LineKind.Track, L.T("Feldwege")) })
            {
                var lines = data.Lines.Where(l => l.Kind == kind).ToList();
                Add(L.T("Straßen und Wege"), name, L.F($"{Way(lines.Sum(l => l.Length))} in {Number(lines.Count)} Abschnitten"), L.T("Linien des Generators"));
            }
        }
        else
            foreach (var name in new[] { L.T("Länge der Straßen"), L.T("Länge der Wege") })
                Missing(L.T("Straßen und Wege"), name, L.T("die Map enthält sie nur als Flächen, nicht als Linien"));

        if (made)
        {
            var rivers = data.Lines.Where(l => l.Kind == LineKind.River).ToList();
            var brooks = data.Lines.Where(l => l.Kind == LineKind.Brook).ToList();
            var lakes = data.Areas.Where(a => a.Kind == AreaKind.Lake).ToList();
            Add(L.T("Gewässer"), L.T("Flüsse"), L.F($"{Number(rivers.Count)} mit {Way(rivers.Sum(l => l.Length))}"), L.T("Linien des Generators"));
            Add(L.T("Gewässer"), L.T("Bäche"), L.F($"{Number(brooks.Count)} mit {Way(brooks.Sum(l => l.Length))}"), L.T("Linien des Generators"));
            Add(L.T("Gewässer"), L.T("Seen"), lakes.Count == 0 ? "0" : L.F($"{Number(lakes.Count)} mit {Hectares(lakes.Sum(a => (double)a.SquareMetres))}"), L.T("Flächen des Generators"));

            var woods = data.Areas.Where(a => a.Kind == AreaKind.Wood).ToList();
            double wood = woods.Sum(a => (double)a.SquareMetres);
            string large = L.T("nur Wälder ab 1 ha, höchstens 90; einzelne Bäume und kleine Gehölze fehlen");
            Add(L.T("Wald und Grünland"), L.T("Größere Wälder"), L.F($"{Number(woods.Count)} mit {Hectares(wood)}"), large, Accuracy.Estimated);
            Add(L.T("Wald und Grünland"), L.T("Waldanteil"), L.T("mindestens ") + Share(wood), large, Accuracy.Estimated);
        }
        else
        {
            Missing(L.T("Gewässer"), L.T("Anzahl und Länge"), L.T("die Map enthält Wasser nur als Flächen"));
            Missing(L.T("Wald und Grünland"), L.T("Waldfläche"), L.T("die Map enthält Wald als einzelne Bäume, nicht als Flächen"));
        }
        Add(L.T("Wald und Grünland"), L.T("Bäume"), Number(data.Trees), made ? "Generator" : L.T("Baum-Objekte der map.i3d, nach Namen erkannt"),
            made ? Accuracy.Exact : Accuracy.Estimated);
        Missing(L.T("Wald und Grünland"), L.T("Grünland"), L.T("wird weder gelesen noch erzeugt"));

        foreach (var group in data.Points.Where(p => p.Kind == PointKind.Place).GroupBy(p => p.Place!.Value).OrderBy(g => g.Key))
            Add(L.T("Höfe und Standorte"), PlaceName(group.Key), Number(group.Count()), made ? L.T("Generator und eigene Änderungen") : L.T("platzierte Objekte der Map und eigene Änderungen"));
        if (!data.Points.Any(p => p.Kind == PointKind.Place)) Add(L.T("Höfe und Standorte"), L.T("Standorte"), "0", source);
        if (made)
        {
            Add(L.T("Höfe und Standorte"), L.T("Orte"), Number(data.Points.Count(p => p.Kind == PointKind.Village)), "Generator");
            Add(L.T("Höfe und Standorte"), L.T("Gebäude"), Number(data.Areas.Count(a => a.Kind == AreaKind.Building)), L.T("Grundrisse des Generators"));
        }
        else Missing(L.T("Höfe und Standorte"), L.T("Gebäude"), L.T("Gebäude werden nur gezeichnet, nicht gezählt"));
        return list;
    }

    private static string PlaceName(PlaceKind kind) => MapAnalyzer.NameOf(kind);
}
