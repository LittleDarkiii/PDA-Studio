using System.Text.RegularExpressions;

namespace PdaStudio.Generator;

/// <summary>The same assistant for English descriptions: the same settings, found by English words.</summary>
public static partial class Assistant
{
    private static readonly string[] EnglishNumbers = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];
    private const string EnglishNumber = @"(\d+|an?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)";

    private static readonly (string Pattern, string Name)[] EnglishNotPossible =
    [
        (@"\brail\w*|\btrains?\b|\btrain station\b", "Railways and stations"),
        (@"\bseas?\b|\bocean\w*|\bcoast\w*|\bbeach\w*|\bislands?\b", "Sea, coast and islands"),
        (@"\bharbou?rs?\b|\bports?\b|\bships?\b|\bcanals?\b", "Harbours and canals"),
        (@"\bmotorways?\b|\bhighways?\b|\bfreeways?\b|\bautobahn\w*", "Motorways"),
        (@"\bairports?\b|\bairfields?\b", "Airfields"),
        (@"\bcastles?\b|\bpalaces?\b", "Castles and palaces"),
        (@"\bvineyards?\b|\borchards?\b|\bplantations?\b", "Vineyards and orchards"),
        (@"\bmeadows?\b|\bpastures?\b|\bgrassland\w*", "Meadows and pastures of their own"),
        (@"\btunnels?\b", "Tunnels"),
    ];

    private static readonly HashSet<string> EnglishFiller =
    [
        "create", "make", "build", "generate", "please", "i", "would", "like", "want", "need", "me", "a", "an", "the", "map", "maps", "layout", "landscape",
        "area", "region", "in", "on", "of", "to", "for", "style", "mostly", "mainly", "many", "much", "lot", "lots", "several", "some", "few", "should", "be",
        "have", "has", "there", "is", "are", "it", "also", "too", "so", "rather", "very", "quite", "about", "around", "km", "by", "x", "new", "nice", "beautiful", "size",
    ];

    public static Proposal ReadEnglish(string text, GeneratorSettings current)
    {
        var s = current;
        string? style = null;
        var understood = new List<string>();
        var notes = new List<string>();
        var unknown = new List<string>();
        var clean = Regex.Replace(text.ToLowerInvariant(), @"(\d)\s*(?:x|×|\*|by)\s*(\d)", "$1x$2");
        var parts = Regex.Split(clean, @"[,;!?\n]|\.(?!\d)|\band\b|\bwith\b|\bbut\b|\bplus\b|(?=\bwithout\b|\bno\b)")
            .Select(p => p.Trim(' ', '-')).Where(p => p.Length > 0).ToList();

        int? rivers = null, brooks = null, lakes = null;
        bool manyLakes = false, noWater = false;
        int towns = 0, villages = 0, unnamedPlaces = 0;
        Settlements? town = null;

        foreach (var part in parts)
        {
            bool hit = false;
            bool no = Regex.IsMatch(part, @"\b(no|none|without|not|zero)\b");
            bool Has(string pattern)
            {
                if (!Regex.IsMatch(part, pattern)) return false;
                hit = true;
                return true;
            }
            int? CountBefore(string noun)
            {
                var m = Regex.Match(part, $@"\b{EnglishNumber}\s+(?:[a-z]+\s+){{0,3}}?(?:{noun})");
                if (!m.Success) return null;
                var word = m.Groups[1].Value;
                if (int.TryParse(word, out var n)) return n;
                return word is "a" or "an" ? 1 : Array.IndexOf(EnglishNumbers, word);
            }

            foreach (var (pattern, name) in EnglishNotPossible)
                if (Has(pattern) && !no) notes.Add($"The generator cannot make this: {name}.");

            // size
            var km = Regex.Match(part, @"\b(\d+)x(\d+)\b|\b(\d+)\s*-?\s*(?:km|kilomet(?:er|re)s?)\b(?!²)");
            if (km.Success)
            {
                hit = true;
                int edge = int.Parse(km.Groups[1].Success ? km.Groups[1].Value : km.Groups[3].Value);
                int size = edge <= 2 ? 2048 : edge <= 5 ? 4096 : 8192;
                if (size / 1024 != edge) notes.Add($"There is no {edge} km size; possible are 2, 4 and 8 km. Suggestion: {size / 1024} km.");
                s = s with { Size = size };
                understood.Add($"Map size {size / 1024} × {size / 1024} km");
            }
            else if (Has(@"\bsmall\s+map")) { s = s with { Size = 2048 }; understood.Add("Map size 2 × 2 km"); }
            else if (Has(@"\b(large|big|huge)\s+map")) { s = s with { Size = 4096 }; understood.Add("Map size 4 × 4 km"); }
            if (Has(@"\bseed\s*:?\s*(\d+)") && ulong.TryParse(Regex.Match(part, @"\bseed\s*:?\s*(\d+)").Groups[1].Value, out var seed))
            {
                s = s with { Seed = seed };
                understood.Add($"Seed {seed}");
            }

            // landscape
            Landscape? land =
                Has(@"\balps\b|\balpine\b|\bhigh mountain\w*") ? Landscape.Alpen :
                Has(@"\bscandinavia\w*|\bswed\w*|\bnorw\w*|\bfinn\w*|\bfinland\b") ? Landscape.Skandinavien :
                Has(@"\bsouth(?:ern)?[ -]german\w*|\bbavaria\w*|\bswabia\w*") ? Landscape.Sueddeutschland :
                Has(@"\bnorth(?:ern)?[ -]german\w*|\bfrisia\w*|\blower rhine\b") ? Landscape.Norddeutschland :
                Has(@"\bupland\w*|\bmountain\w*") ? Landscape.Bergland :
                Has(@"\bhill\w*") ? Landscape.Huegel :
                Has(@"\bflat\w*|\blowland\w*|\bplains?\b") ? Landscape.Flachland : null;
            if (land is { } l)
            {
                if (no && l is not Landscape.Flachland) l = Landscape.Flachland;
                s = s with { Landscape = l };
                understood.Add($"Landscape {EnglishNameOf(l)}");
            }

            // water
            if (Has(@"\bwaters?\b") && no) noWater = true;
            if (Has(@"\brivers?\b|\briver system\b")) { rivers = no ? 0 : CountBefore("rivers?") ?? (Regex.IsMatch(part, @"\brivers\b") ? 2 : 1); if (part.Contains("river system")) brooks = 1; }
            if (Has(@"\b(streams?|brooks?|creeks?)\b")) brooks = no ? 0 : 1;
            if (Has(@"\b(lakes?|ponds?)\b"))
            {
                lakes = no ? 0 : CountBefore("lakes?|ponds?") ?? (Regex.IsMatch(part, @"\b(lakes|ponds)\b") ? 2 : 1);
                manyLakes |= lakes > 1;
                if (!no && Regex.IsMatch(part, @"\b(small|large|big)\b")) notes.Add("The size of the lakes cannot be set.");
                if (lakes > 2) notes.Add("The number of lakes cannot be set exactly, only “one lake” or “several lakes”.");
            }

            // fields and wood
            if (Has(@"\b(fields?|farmland|farming|agriculture|arable)\b"))
            {
                Agriculture? farming = no || Has(@"\bfew\b|\blittle\b|\bhardly\b|\bsmall\w*") ? Agriculture.Wenig : Has(@"\blarge\w*|\bbig\w*|\blots?\b|\bmany\b|\bhuge\b|\bwide\b") ? Agriculture.Viel : Has(@"\bnormal\w*|\bmedium\b") ? Agriculture.Normal : null;
                if (farming is { } f) { s = s with { Agriculture = f }; understood.Add(f == Agriculture.Viel ? "Lots of farming, large fields" : f == Agriculture.Wenig ? "Little farming, small fields" : "Normal fields"); }
            }
            if (Has(@"\bforest\w*|\bwood(s|ed|land)?\b"))
            {
                var wood = no || Has(@"\bfew\b|\blittle\b|\bhardly\b") ? Woodland.Wenig : Has(@"\blots?\b|\bmany\b|\bmuch\b|\blarge\b|\bdense\w*|\bheavily\b|\bwooded\b") ? Woodland.Viel : Woodland.Normal;
                if (no) notes.Add("No forest at all is not possible; suggestion: little forest.");
                s = s with { Woodland = wood };
                understood.Add($"Forest: {wood switch { Woodland.Viel => "lots", Woodland.Wenig => "little", _ => "normal" }}");
            }

            // places
            if (Has(@"\bvillages?\b"))
            {
                if (no) notes.Add("A map without any place is not possible: it has at least one.");
                else villages += CountBefore("villages?") ?? 0;
                if (Regex.IsMatch(part, @"\bonly\b")) town ??= Settlements.Doerfer;
            }
            if (Has(@"\bsmall[ -]towns?\b"))
            {
                if (!no) { town = town == Settlements.Stadt ? town : Settlements.Kleinstadt; towns += CountBefore("small[ -]towns?") ?? 1; }
            }
            else if (Has(@"\b(towns?|city|cities)\b"))
            {
                if (no) town = Settlements.Doerfer;
                else { town = Settlements.Stadt; towns += CountBefore("towns?|city|cities") ?? 1; }
            }
            if (Has(@"\b(places?|settlements?)\b") && !no) unnamedPlaces += CountBefore("places?|settlements?") ?? 0;

            // farms and yards
            if (Has(@"\b(farms|farm|farmsteads?|farmyards?)\b"))
            {
                if (no) notes.Add("Without a farm is not possible.");
                else
                {
                    if (CountBefore("farms?|farmsteads?|farmyards?") is { } farms and > 0)
                    {
                        if (farms > 12) notes.Add($"At most 12 farms; suggestion: 12 instead of {farms}.");
                        s = s with { Farms = Math.Min(12, farms) };
                        understood.Add($"{s.Farms} {(s.Farms == 1 ? "farm" : "farms")}");
                    }
                    Yards? yards = Has(@"very\s+(large|big)|\bhuge\b") ? Yards.SehrGross : Has(@"\b(large|big)\b") ? Yards.Gross : Has(@"\bsmall\b|\bcompact\b") ? Yards.Kompakt : null;
                    if (yards is { } y) { s = s with { Yards = y }; understood.Add($"Farm yards {y switch { Yards.SehrGross => "very large", Yards.Gross => "large", _ => "compact" }}"); }
                }
            }

            // roads
            if (Has(@"\broads?\b|\btracks?\b|\btraffic\b") || Has(@"\bremote\b|\bquiet\b|\brural\b"))
            {
                RoadNet? net = no || Has(@"\bfew\b|\blittle\b|\bhardly\b|\bsparse\w*|\bremote\b|\bquiet\b") ? RoadNet.Sparsam : Has(@"\bmany\b|\blots?\b|\bdense\w*|\bwell[ -]connected\b") ? RoadNet.Dicht : null;
                if (net is { } n) { s = s with { Roads = n }; understood.Add($"Road network {(n == RoadNet.Dicht ? "dense" : "sparse")}"); }
            }

            // look of the picture
            foreach (var (pattern, name) in new[] { (@"\bsatellite\b", "satellit"), (@"\bminimal\w*", "minimal"), (@"\bclassic\w*", "klassik"), (@"\bagricultural style\b|\bagrar\w*", "agrar") })
                if (Has(pattern)) { style = name; understood.Add($"Map style {name}"); }

            if (!hit && Regex.Matches(part, @"[a-z]{3,}").Any(m => !EnglishFiller.Contains(m.Value))) unknown.Add(part);
        }

        // water, from everything said about it
        Waters? waters = WatersOf(rivers, brooks, lakes, manyLakes, noWater, current);
        if (waters is { } w)
        {
            s = s with { Waters = w };
            understood.Add($"Water: {w switch { Waters.Keine => "none", Waters.EinSee => "one lake", Waters.Seen => "several lakes", Waters.Fluss => "one river", Waters.Flusssystem => "river with streams", _ => "rivers and lakes" }}");
            if (rivers > 1) notes.Add("The number of rivers cannot be set exactly.");
        }

        if (town is { } t)
        {
            s = s with { Settlements = t };
            understood.Add(t switch { Settlements.Stadt => "One town and villages", Settlements.Kleinstadt => "One small town and villages", _ => "Villages only" });
            if (towns > 1) notes.Add("There is at most one town or small town per map; the other places are villages.");
        }
        int places = unnamedPlaces > 0 ? unnamedPlaces : villages > 0 ? villages + towns : 0;
        if (places > 0)
        {
            if (places > 8) notes.Add($"At most 8 places; suggestion: 8 instead of {places}.");
            s = s with { Places = Math.Min(8, places) };
            if (town is null) s = s with { Settlements = Settlements.Doerfer };
            understood.Add($"{s.Places} {(s.Places == 1 ? "place" : "places")} in total");
        }
        return new Proposal(s, style, [.. understood.Distinct()], [.. notes.Distinct()], unknown);
    }

    private static string EnglishNameOf(Landscape l) => l switch
    {
        Landscape.Huegel => "hill country", Landscape.Sueddeutschland => "southern Germany", Landscape.Norddeutschland => "northern Germany",
        Landscape.Skandinavien => "Scandinavia", Landscape.Bergland => "uplands", Landscape.Alpen => "Alps", _ => "lowland",
    };
}
