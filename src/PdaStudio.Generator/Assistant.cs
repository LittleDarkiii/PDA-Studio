using PdaStudio.Text;
using System.Text.RegularExpressions;

namespace PdaStudio.Generator;

/// <summary>What a description was turned into. Nothing is generated: the user sees this first.</summary>
/// <param name="Settings">The current settings with everything the text asked for.</param>
/// <param name="Understood">One line for every setting taken from the text.</param>
/// <param name="Notes">Wishes the generator can only meet in part, or not at all.</param>
/// <param name="Unknown">Parts of the text that meant nothing to the assistant.</param>
public sealed record Proposal(GeneratorSettings Settings, string? Style, List<string> Understood, List<string> Notes, List<string> Unknown);

/// <summary>
/// Turns a German description into generator settings by looking for known words. It works on this computer alone
/// and is no AI: what it does not know, it says.
/// </summary>
public static partial class Assistant
{
    private static readonly string[] Numbers = ["null", "ein", "zwei", "drei", "vier", "fünf", "sechs", "sieben", "acht", "neun", "zehn", "elf", "zwölf"];
    private const string Number = @"(\d+|ein(?:e[nmrs]?)?|zwei|drei|vier|fünf|sechs|sieben|acht|neun|zehn|elf|zwölf)";

    // things people ask for that the generator does not make
    private static readonly (string Pattern, string Name)[] NotPossible =
    [
        (@"\bbahn(?!hofstra)\w*|\bzug\b|\bzüge\b|\bgleis\w*|\beisenbahn\w*", "Eisenbahn und Bahnhof"),
        (@"\bmeer\w*|\bküste\w*|\bstrand\w*|\binsel\w*", "Meer, Küste und Inseln"),
        (@"\bhafen\w*|\bschiff\w*|\bkanal\w*", "Häfen und Kanäle"),
        (@"\bautobahn\w*", "Autobahnen"),
        (@"\bflughafen\w*|\bflugplatz\w*", "Flugplätze"),
        (@"\bburg\w*|\bschloss\w*|\bschlösser\w*", "Burgen und Schlösser"),
        (@"\bwein\w*|\bobst\w*|\bplantage\w*", "Wein- und Obstbau"),
        (@"\bwiese\w*|\bweide\w*|\bgrünland\w*", "eigene Wiesen und Weiden"),
        (@"\btunnel\w*", "Tunnel"),
    ];

    private static readonly HashSet<string> Filler =
    [
        "erstelle", "erstell", "erzeuge", "erzeug", "mach", "mache", "baue", "bau", "bitte", "ich", "möchte", "will", "hätte", "gern", "gerne", "mir", "eine", "ein", "einen",
        "einem", "einer", "die", "der", "das", "den", "dem", "karte", "karten", "map", "maps", "kartenlayout", "layout", "landschaft", "gebiet", "gegend", "im", "in",
        "stil", "überwiegend", "meist", "viel", "viele", "vielen", "mehrere", "mehreren", "paar", "soll", "sollen", "sein", "haben", "hat", "gibt", "es", "auch", "noch",
        "dazu", "davon", "darin", "bitte", "so", "etwas", "eher", "sehr", "ganz", "ungefähr", "etwa", "ca", "km", "mal", "x", "neue", "neuen", "neues", "schöne", "schönen",
    ];

    /// <summary>In the language of the program.</summary>
    public static Proposal Read(string text, GeneratorSettings current) => L.IsEnglish ? ReadEnglish(text, current) : ReadGerman(text, current);

    public static Proposal ReadGerman(string text, GeneratorSettings current)
    {
        var s = current;
        string? style = null;
        var understood = new List<string>();
        var notes = new List<string>();
        var unknown = new List<string>();
        var clean = Regex.Replace(text.ToLowerInvariant(), @"(\d)\s*(?:x|×|\*|mal)\s*(\d)", "$1x$2");
        var parts = Regex.Split(clean, @"[,;!?\n]|\.(?!\d)|\bund\b|\bmit\b|\bsowie\b|\baber\b|\bdazu\b|(?=\bohne\b|\bkein)")
            .Select(p => p.Trim(' ', '-')).Where(p => p.Length > 0).ToList();

        int? rivers = null, brooks = null, lakes = null;
        bool manyLakes = false, noWater = false;
        int towns = 0, villages = 0, unnamedPlaces = 0;
        Settlements? town = null;

        foreach (var part in parts)
        {
            bool hit = false;
            bool no = Regex.IsMatch(part, @"\b(kein\w*|ohne|nicht|null)\b");
            bool Has(string pattern)
            {
                if (!Regex.IsMatch(part, pattern)) return false;
                hit = true;
                return true;
            }
            int? CountBefore(string noun)
            {
                var m = Regex.Match(part, $@"\b{Number}\s+(?:[\wäöü]+(?:e|en|er|es)\s+){{0,3}}(?:{noun})");
                if (!m.Success) return null;
                var word = m.Groups[1].Value;
                if (int.TryParse(word, out var n)) return n;
                return word.StartsWith("ein") ? 1 : Array.IndexOf(Numbers, word);
            }

            foreach (var (pattern, name) in NotPossible)
                if (Has(pattern) && !no) notes.Add($"{name} kann der Generator nicht erzeugen.");

            // size
            var km = Regex.Match(part, @"\b(\d+)x(\d+)\b|\b(\d+)\s*-?\s*(?:km|kilometer)\b(?!²)");
            if (km.Success)
            {
                hit = true;
                int edge = int.Parse(km.Groups[1].Success ? km.Groups[1].Value : km.Groups[3].Value);
                int size = edge <= 2 ? 2048 : edge <= 5 ? 4096 : 8192;
                if (size / 1024 != edge) notes.Add($"{edge} km gibt es nicht; möglich sind 2, 4 und 8 km. Vorschlag: {size / 1024} km.");
                s = s with { Size = size };
                understood.Add($"Kartengröße {size / 1024} × {size / 1024} km");
            }
            else if (Has(@"\b(kleine|kleinen|kleines)\s+(karte|map)")) { s = s with { Size = 2048 }; understood.Add("Kartengröße 2 × 2 km"); }
            else if (Has(@"\b(große|großen|großes|riesige\w*)\s+(karte|map)")) { s = s with { Size = 4096 }; understood.Add("Kartengröße 4 × 4 km"); }
            if (Has(@"\bseed\s*:?\s*(\d+)") && ulong.TryParse(Regex.Match(part, @"\bseed\s*:?\s*(\d+)").Groups[1].Value, out var seed))
            {
                s = s with { Seed = seed };
                understood.Add($"Seed {seed}");
            }

            // landscape
            Landscape? land =
                Has(@"\balpen\b|\balpin\w*|\bhochgebirg\w*") ? Landscape.Alpen :
                Has(@"\bskandinav\w*|\bschwed\w*|\bnorweg\w*|\bfinn\w*") ? Landscape.Skandinavien :
                Has(@"\bsüddeutsch\w*|\bbayer\w*|\bbayr\w*|\bschwäb\w*|\ballgäu\w*") ? Landscape.Sueddeutschland :
                Has(@"\bnorddeutsch\w*|\bfriesl?\w*|\bniederrhein\w*") ? Landscape.Norddeutschland :
                Has(@"\bbergland\w*|\bbergig\w*|\bberge?n?\b|\bgebirg\w*") ? Landscape.Bergland :
                Has(@"\bhügel\w*|\bhuegel\w*") ? Landscape.Huegel :
                Has(@"\bflach\w*|\beben\w*") ? Landscape.Flachland : null;
            if (land is { } l)
            {
                if (no && l is not Landscape.Flachland) l = Landscape.Flachland;
                s = s with { Landscape = l };
                understood.Add($"Landschaft {NameOf(l)}");
            }

            // water
            if (Has(@"\b(wasser|gewässer\w*)\b") && no) noWater = true;
            if (Has(@"\b(fluss\w*|flüsse\w*|flusssystem\w*)")) { rivers = no ? 0 : CountBefore(@"fluss|flüsse") ?? (Regex.IsMatch(part, "flüsse") ? 2 : 1); if (part.Contains("flusssystem")) brooks = 1; }
            if (Has(@"\b(bach\w*|bäche\w*)")) brooks = no ? 0 : 1;
            if (Has(@"\b(see|seen|teich\w*|weiher\w*)\b"))
            {
                lakes = no ? 0 : CountBefore(@"see\b|seen|teich|weiher") ?? (Regex.IsMatch(part, @"\b(seen|teiche|weiher)\b") ? 2 : 1);
                manyLakes |= lakes > 1;
                if (!no && Regex.IsMatch(part, @"\b(klein|groß|groß)\w*")) notes.Add("Die Größe der Seen lässt sich nicht vorgeben.");
                if (lakes > 2) notes.Add("Die Zahl der Seen lässt sich nicht genau vorgeben, nur „ein See“ oder „mehrere Seen“.");
            }

            // fields and wood
            if (Has(@"\b(feld\w*|acker\w*|äcker\w*|landwirtschaft\w*|ackerbau|schläge\w*)"))
            {
                Agriculture? farming = no || Has(@"\bwenig\w*|\bkaum\b|\bklein\w*") ? Agriculture.Wenig : Has(@"\bgroß\w*|\bviel\w*|\briesig\w*|\bweite\w*") ? Agriculture.Viel : Has(@"\bnormal\w*|\bmittel\w*") ? Agriculture.Normal : null;
                if (farming is { } f) { s = s with { Agriculture = f }; understood.Add(f == Agriculture.Viel ? "Viel Landwirtschaft, große Felder" : f == Agriculture.Wenig ? "Wenig Landwirtschaft, kleine Felder" : "Normale Felder"); }
            }
            if (Has(@"wald|wälder|bewaldet\w*|forst\w*"))
            {
                var wood = no || Has(@"\bwenig\w*|\bkaum\b") ? Woodland.Wenig : Has(@"\bviel\w*|waldreich\w*|\bgroße\w*|\bdicht\w*|bewaldet") ? Woodland.Viel : Woodland.Normal;
                if (no) notes.Add("Ganz ohne Wald geht nicht; Vorschlag: wenig Wald.");
                s = s with { Woodland = wood };
                understood.Add($"Wald: {wood switch { Woodland.Viel => "viel", Woodland.Wenig => "wenig", _ => "normal" }}");
            }

            // places
            if (Has(@"\b(dorf\w*|dörf\w*)"))
            {
                if (no) notes.Add("Ohne Ortschaft geht nicht: eine Karte hat mindestens einen Ort.");
                else villages += CountBefore("dorf|dörf") ?? 0;
                if (Regex.IsMatch(part, @"\bnur\b")) town ??= Settlements.Doerfer;
            }
            if (Has(@"\bkleinst[aä]dt\w*"))
            {
                if (!no) { town = town == Settlements.Stadt ? town : Settlements.Kleinstadt; towns += CountBefore("kleinst[aä]dt") ?? 1; }
            }
            else if (Has(@"\b(stadt\w*|städte\w*)"))
            {
                if (no) town = Settlements.Doerfer;
                else { town = Settlements.Stadt; towns += CountBefore("stadt|städte") ?? 1; }
            }
            if (Has(@"\b(ort|orte|orten|ortschaft\w*)\b") && !no) unnamedPlaces += CountBefore("ort") ?? 0;

            // farms and yards
            if (Has(@"höfe?n?\b|\bbauernhof\w*|\bbauernhöf\w*|\bbetriebe?n?\b"))
            {
                if (no) notes.Add("Ohne Hof geht nicht.");
                else
                {
                    if (CountBefore("höf|hof|bauern|betrieb") is { } farms and > 0)
                    {
                        if (farms > 12) notes.Add($"Höchstens 12 Höfe; Vorschlag: 12 statt {farms}.");
                        s = s with { Farms = Math.Min(12, farms) };
                        understood.Add($"{s.Farms} {(s.Farms == 1 ? "Hof" : "Höfe")}");
                    }
                    Yards? yards = Has(@"sehr\s+groß\w*|riesig\w*") ? Yards.SehrGross : Has(@"\bgroß\w*") ? Yards.Gross : Has(@"\bklein\w*|\bkompakt\w*") ? Yards.Kompakt : null;
                    if (yards is { } y) { s = s with { Yards = y }; understood.Add($"Hofflächen {y switch { Yards.SehrGross => "sehr groß", Yards.Gross => "groß", _ => "kompakt" }}"); }
                }
            }

            // roads
            if (Has(@"straße\w*|strasse\w*|\bwege\w*|\bfeldweg\w*|verkehr\w*") || Has(@"\babgelegen\w*|\bruhig\w*|\bländlich\w*"))
            {
                RoadNet? net = no || Has(@"\bwenig\w*|\bkaum\b|\bsparsam\w*|abgelegen|ruhig") ? RoadNet.Sparsam : Has(@"\bviel\w*|\bdicht\w*|\bgut\w*\s+(erschlossen|vernetzt)") ? RoadNet.Dicht : null;
                if (net is { } n) { s = s with { Roads = n }; understood.Add($"Straßennetz {(n == RoadNet.Dicht ? "dicht" : "sparsam")}"); }
            }

            // look of the picture
            foreach (var (pattern, name) in new[] { (@"\bsatellit\w*", "satellit"), (@"\bminimal\w*", "minimal"), (@"\bklassisch\w*|\bklassik\w*", "klassik"), (@"\bagrar\w*", "agrar") })
                if (Has(pattern)) { style = name; understood.Add($"Kartenstil {name}"); }

            if (!hit && Regex.Matches(part, @"[a-zäöüß]{3,}").Any(m => !Filler.Contains(m.Value))) unknown.Add(part);
        }

        // water, from everything said about it
        Waters? waters = WatersOf(rivers, brooks, lakes, manyLakes, noWater, current);
        if (waters is { } w)
        {
            s = s with { Waters = w };
            understood.Add($"Gewässer: {w switch { Waters.Keine => "keine", Waters.EinSee => "ein See", Waters.Seen => "mehrere Seen", Waters.Fluss => "ein Fluss", Waters.Flusssystem => "Fluss mit Bächen", _ => "Flüsse und Seen" }}");
            if (rivers > 1) notes.Add("Die Zahl der Flüsse lässt sich nicht genau vorgeben.");
        }

        if (town is { } t)
        {
            s = s with { Settlements = t };
            understood.Add(t switch { Settlements.Stadt => "Eine Stadt und Dörfer", Settlements.Kleinstadt => "Eine Kleinstadt und Dörfer", _ => "Nur Dörfer" });
            if (towns > 1) notes.Add("Es gibt höchstens eine Stadt oder Kleinstadt je Karte; die übrigen Orte sind Dörfer.");
        }
        int places = unnamedPlaces > 0 ? unnamedPlaces : villages > 0 ? villages + towns : 0;
        if (places > 0)
        {
            if (places > 8) notes.Add($"Höchstens 8 Orte; Vorschlag: 8 statt {places}.");
            s = s with { Places = Math.Min(8, places) };
            if (town is null) s = s with { Settlements = Settlements.Doerfer };
            understood.Add($"{s.Places} {(s.Places == 1 ? "Ort" : "Orte")} insgesamt");
        }
        return new Proposal(s, style, [.. understood.Distinct()], [.. notes.Distinct()], unknown);
    }

    private static Waters? WatersOf(int? rivers, int? brooks, int? lakes, bool manyLakes, bool noWater, GeneratorSettings current)
    {
        Waters? waters = null;
        if (noWater || (rivers == 0 && lakes is null or 0 && brooks is null or 0) || (lakes == 0 && rivers is null or 0 && brooks is null or 0)) waters = Waters.Keine;
        else if (rivers > 0 && lakes > 0) waters = Waters.FluesseUndSeen;
        else if (brooks > 0 && rivers != 0) waters = Waters.Flusssystem;
        else if (rivers > 0) waters = rivers > 1 ? Waters.Flusssystem : Waters.Fluss;
        else if (lakes > 0) waters = manyLakes ? Waters.Seen : Waters.EinSee;
        if (waters is null && (rivers, lakes, brooks) != (null, null, null))
        {
            // only something was ruled out: take that part away from what is set
            bool river = rivers != 0 && current.Waters is Waters.Fluss or Waters.Flusssystem or Waters.FluesseUndSeen;
            bool lake = lakes != 0 && current.Waters is Waters.EinSee or Waters.Seen or Waters.FluesseUndSeen;
            waters = river && lake ? Waters.FluesseUndSeen : river ? Waters.Fluss : lake ? Waters.Seen : Waters.Keine;
        }
        return waters;
    }

    private static string NameOf(Landscape l) => l switch { Landscape.Huegel => "Hügelland", Landscape.Sueddeutschland => "Süddeutschland", _ => l.ToString() };

    /// <summary>Where the generated map has less than was asked for: the land does not always have room for all.</summary>
    public static List<string> Shortfalls(WorldPlan plan)
    {
        var s = plan.Settings;
        var lines = new List<string>();
        if (s.Places > 0 && plan.Villages.Count != s.Places) lines.Add(L.F($"Orte: {s.Places} gewünscht, {plan.Villages.Count} erzeugt."));
        int farms = plan.Sites.Count(x => x.Kind == SiteKind.Farm);
        if (s.Farms > 0 && farms != s.Farms) lines.Add(L.F($"Höfe: {s.Farms} gewünscht, {farms} erzeugt."));
        if (s.Settlements != Settlements.Doerfer && !plan.Villages.Any(v => v.Type == (s.Settlements == Settlements.Stadt ? PlaceType.Stadt : PlaceType.Kleinstadt)))
            lines.Add(L.T("Für die Stadt war kein Platz."));
        if (s.Waters is Waters.Fluss or Waters.Flusssystem or Waters.FluesseUndSeen && plan.Rivers.Count == 0) lines.Add(L.T("Es ist kein Fluss entstanden."));
        if (s.Waters is Waters.EinSee or Waters.Seen or Waters.FluesseUndSeen && plan.Lakes.Count == 0) lines.Add(L.T("Es ist kein See entstanden."));
        if (s.Woodland != Woodland.Wenig && plan.Woods.Count == 0) lines.Add(L.T("Es ist kein größerer Wald entstanden. Mehr Wald gibt es mit „Wald: viel“ oder weniger Landwirtschaft."));
        return lines;
    }
}
