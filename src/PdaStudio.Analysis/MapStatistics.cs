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
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private const string Unknown = "unbekannt";

    public static List<Statistic> Of(MapData data)
    {
        bool made = data.Generated;
        var list = new List<Statistic>();
        string source = made ? "Generator" : "Map-Dateien";
        void Add(string group, string name, string value, string from, Accuracy accuracy = Accuracy.Exact) =>
            list.Add(new Statistic(group, name, value, from, accuracy));
        void Missing(string group, string name, string why) => list.Add(new Statistic(group, name, Unknown, why, Accuracy.Unknown));
        string Share(double squareMetres) => (squareMetres / ((double)data.Size * data.Size)).ToString("P1", German);
        static string Hectares(double squareMetres) => (squareMetres / 10_000).ToString("N1", German) + " ha";
        static string Number(int n) => n.ToString("N0", German);
        static string Way(double metres) => metres >= 1000 ? (metres / 1000).ToString("N1", German) + " km" : metres.ToString("N0", German) + " m";

        Add("Karte", "Kantenlänge", $"{data.Size.ToString("N0", German)} m", made ? "Einstellung" : "map.xml");
        Add("Karte", "Fläche", Hectares((double)data.Size * data.Size), "aus der Kantenlänge berechnet");
        if (data.Terrain is { } t)
        {
            float low = t.Heights.Min(), high = t.Heights.Max();
            Add("Karte", "Höhen", $"{low.ToString("N0", German)} bis {high.ToString("N0", German)} m", made ? "Höhenmodell des Generators" : "Höhenmodell der Map (dem.png)");
            Add("Karte", "Höhenunterschied", $"{(high - low).ToString("N0", German)} m", "aus dem Höhenmodell");
        }
        else Missing("Karte", "Höhen", "kein lesbares Höhenmodell");

        var fields = data.Areas.Where(a => a.Kind == AreaKind.Field).ToList();
        string outlines = made ? "Feldumrisse des Generators" : "Feldumrisse aus der map.i3d";
        Add("Felder", "Anzahl", Number(fields.Count), outlines);
        if (fields.Count > 0)
        {
            double sum = fields.Sum(f => (double)f.SquareMetres);
            Add("Felder", "Gesamtfläche", Hectares(sum), outlines);
            Add("Felder", "Anteil an der Karte", Share(sum), "Gesamtfläche geteilt durch Kartenfläche");
            Add("Felder", "Durchschnitt", Hectares(sum / fields.Count), outlines);
            Add("Felder", "Kleinstes", Hectares(fields.Min(f => f.SquareMetres)), outlines);
            Add("Felder", "Größtes", Hectares(fields.Max(f => f.SquareMetres)), outlines);
        }
        if (data.Farmlands is { } farmlands)
            Add("Felder", "Farmlands", $"{Number(farmlands)} von höchstens 254",
                made ? "Felder und größere Wälder" : "Farmland-Ebene der Map", made ? Accuracy.Estimated : Accuracy.Exact);
        else Missing("Felder", "Farmlands", "keine Farmland-Ebene gefunden");

        if (made)
        {
            foreach (var (kind, name) in new[] { (LineKind.MainRoad, "Landstraßen"), (LineKind.Street, "Ortsstraßen"), (LineKind.Track, "Feldwege") })
            {
                var lines = data.Lines.Where(l => l.Kind == kind).ToList();
                Add("Straßen und Wege", name, $"{Way(lines.Sum(l => l.Length))} in {Number(lines.Count)} Abschnitten", "Linien des Generators");
            }
        }
        else
            foreach (var name in new[] { "Länge der Straßen", "Länge der Wege" })
                Missing("Straßen und Wege", name, "die Map enthält sie nur als Flächen, nicht als Linien");

        if (made)
        {
            var rivers = data.Lines.Where(l => l.Kind == LineKind.River).ToList();
            var brooks = data.Lines.Where(l => l.Kind == LineKind.Brook).ToList();
            var lakes = data.Areas.Where(a => a.Kind == AreaKind.Lake).ToList();
            Add("Gewässer", "Flüsse", $"{Number(rivers.Count)} mit {Way(rivers.Sum(l => l.Length))}", "Linien des Generators");
            Add("Gewässer", "Bäche", $"{Number(brooks.Count)} mit {Way(brooks.Sum(l => l.Length))}", "Linien des Generators");
            Add("Gewässer", "Seen", lakes.Count == 0 ? "0" : $"{Number(lakes.Count)} mit {Hectares(lakes.Sum(a => (double)a.SquareMetres))}", "Flächen des Generators");

            var woods = data.Areas.Where(a => a.Kind == AreaKind.Wood).ToList();
            double wood = woods.Sum(a => (double)a.SquareMetres);
            string large = "nur Wälder ab 1 ha, höchstens 90; einzelne Bäume und kleine Gehölze fehlen";
            Add("Wald und Grünland", "Größere Wälder", $"{Number(woods.Count)} mit {Hectares(wood)}", large, Accuracy.Estimated);
            Add("Wald und Grünland", "Waldanteil", "mindestens " + Share(wood), large, Accuracy.Estimated);
        }
        else
        {
            Missing("Gewässer", "Anzahl und Länge", "die Map enthält Wasser nur als Flächen");
            Missing("Wald und Grünland", "Waldfläche", "die Map enthält Wald als einzelne Bäume, nicht als Flächen");
        }
        Add("Wald und Grünland", "Bäume", Number(data.Trees), made ? "Generator" : "Baum-Objekte der map.i3d, nach Namen erkannt",
            made ? Accuracy.Exact : Accuracy.Estimated);
        Missing("Wald und Grünland", "Grünland", "wird weder gelesen noch erzeugt");

        foreach (var group in data.Points.Where(p => p.Kind == PointKind.Place).GroupBy(p => p.Place!.Value).OrderBy(g => g.Key))
            Add("Höfe und Standorte", PlaceName(group.Key), Number(group.Count()), made ? "Generator und eigene Änderungen" : "platzierte Objekte der Map und eigene Änderungen");
        if (!data.Points.Any(p => p.Kind == PointKind.Place)) Add("Höfe und Standorte", "Standorte", "0", source);
        if (made)
        {
            Add("Höfe und Standorte", "Orte", Number(data.Points.Count(p => p.Kind == PointKind.Village)), "Generator");
            Add("Höfe und Standorte", "Gebäude", Number(data.Areas.Count(a => a.Kind == AreaKind.Building)), "Grundrisse des Generators");
        }
        else Missing("Höfe und Standorte", "Gebäude", "Gebäude werden nur gezeichnet, nicht gezählt");
        return list;
    }

    private static string PlaceName(PlaceKind kind) => MapAnalyzer.NameOf(kind);
}
