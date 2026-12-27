using PdaStudio.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using PdaStudio.Core;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>
/// How a map looks. The JSON names are German because users edit these files. The defaults are the
/// cartographic style; every other style only states what it does differently.
/// </summary>
public sealed record MapStyle
{
    [JsonPropertyName("land")] public string Land { get; init; } = "#96A56C";
    [JsonPropertyName("feldfarben")] public string[] Fields { get; init; } = ["#CBB284"];
    [JsonPropertyName("feldrand")] public string FieldEdge { get; init; } = "#967A52";
    [JsonPropertyName("feldrandBreite")] public float FieldEdgeWidth { get; init; } = 1;
    [JsonPropertyName("furchen")] public float Furrows { get; init; }
    [JsonPropertyName("wald")] public string Forest { get; init; } = "#4E7046";
    [JsonPropertyName("baum")] public string Tree { get; init; } = "#375834";
    [JsonPropertyName("einzelbaeume")] public bool SingleTrees { get; init; } = true;
    [JsonPropertyName("feldweg")] public string Track { get; init; } = "#B8A07A";
    [JsonPropertyName("hofflaeche")] public string Yard { get; init; } = "#C5C2BA";
    [JsonPropertyName("wasser")] public string Water { get; init; } = "#5C9CCC";
    [JsonPropertyName("ufer")] public string Shore { get; init; } = "#376C9C";
    [JsonPropertyName("strasse")] public string Road { get; init; } = "#F5F2E8";
    [JsonPropertyName("strassenrand")] public string RoadEdge { get; init; } = "#69645C";
    [JsonPropertyName("strassenrandBreite")] public float RoadEdgeWidth { get; init; } = 1;
    [JsonPropertyName("asphaltflaeche")] public string Tarmac { get; init; } = "#D4D1C8";
    [JsonPropertyName("pflaster")] public string Cobble { get; init; } = "#E2DCCE";
    [JsonPropertyName("dach")] public string Roof { get; init; } = "#9E7062";
    [JsonPropertyName("echteDachfarben")] public bool RealRoofColors { get; init; } = true;
    [JsonPropertyName("schatten")] public bool Shadows { get; init; } = true;
    [JsonPropertyName("gelaendeRelief")] public float Relief { get; init; } = 1;
    [JsonPropertyName("koernung")] public float Grain { get; init; }
    [JsonPropertyName("schriftart")] public string Font { get; init; } = "Segoe UI";
    [JsonPropertyName("feldnummerGroesse")] public float NumberSize { get; init; } = 1;
    [JsonPropertyName("feldnummerFarbe")] public string NumberColor { get; init; } = "#463219";
    [JsonPropertyName("feldnummerKontur")] public string NumberHalo { get; init; } = "#FFFAEB";
    [JsonPropertyName("grundstuecksgrenze")] public string FarmlandBorder { get; init; } = "#782828";
    [JsonPropertyName("symbolGroesse")] public float SymbolSize { get; init; } = 1;
    [JsonPropertyName("symboleAusblenden")] public string[] HiddenSymbols { get; init; } = [];

    /// <summary>The same style with some colours replaced.</summary>
    public MapStyle With(IReadOnlyDictionary<string, string> colors)
    {
        if (colors.Count == 0) return this;
        var node = JsonSerializer.SerializeToNode(this, Json)!.AsObject();
        foreach (var (key, value) in colors)
        {
            Color(value);
            if (key == "feldfarben") node[key] = new JsonArray(value);
            else if (node.ContainsKey(key)) node[key] = value;
        }
        return node.Deserialize<MapStyle>(Json)!;
    }

    /// <summary>The same style with thicker or thinner edge lines and, if given, another font.</summary>
    public MapStyle With(float roadLine, float fieldLine, string? font)
    {
        if (roadLine == 1 && fieldLine == 1 && string.IsNullOrEmpty(font)) return this;
        var node = JsonSerializer.SerializeToNode(this, Json)!.AsObject();
        node["strassenrandBreite"] = (float)node["strassenrandBreite"]! * roadLine;
        node["feldrandBreite"] = (float)node["feldrandBreite"]! * fieldLine;
        if (!string.IsNullOrEmpty(font)) node["schriftart"] = font;
        return node.Deserialize<MapStyle>(Json)!;
    }

    /// <summary>The colour of a setting, as used by the editor.</summary>
    public string ColorOf(string key)
    {
        var node = JsonSerializer.SerializeToNode(this, Json)!.AsObject();
        return key == "feldfarben" ? Fields[0] : (string)node[key]!;
    }

    public static readonly IReadOnlyDictionary<string, MapStyle> Presets = new Dictionary<string, MapStyle>(StringComparer.OrdinalIgnoreCase)
    {
        ["agrar"] = new(),
        ["minimal"] = new()
        {
            Land = "#ECEBE6", Fields = ["#F7F5EF"], FieldEdge = "#B9B5A8", Forest = "#CBD8C2", Tree = "#B3C4AA", SingleTrees = false,
            Track = "#CFC9BB", Yard = "#BFBCB3", Water = "#AFCFE3", Shore = "#8FB5CE", Road = "#FFFFFF", RoadEdge = "#8E8B84",
            Tarmac = "#B9B6AE", Cobble = "#C6C2B8", Roof = "#A8A49C", RealRoofColors = false, Shadows = false, Relief = 0,
            NumberColor = "#4A4A46", NumberHalo = "#FFFFFF", FarmlandBorder = "#C0605A",
        },
        ["klassik"] = new()
        {
            Land = "#737860", Fields = ["#7E8066"], FieldEdge = "#A7A88E", Forest = "#454A2A", Tree = "#353A1F",
            Track = "#9A927C", Yard = "#8F8F8A", Water = "#27506E", Shore = "#1B3C55", Road = "#B4B4B0", RoadEdge = "#4C4C48",
            Tarmac = "#9C9C98", Cobble = "#A6A296", Roof = "#8A7A68", RealRoofColors = false, Relief = 0.6f,
            NumberColor = "#FFFFFF", NumberHalo = "#2E3024", FarmlandBorder = "#D8D8C0",
        },
        ["satellit"] = new()
        {
            Land = "#5F6B3D", Fields = ["#8A7350", "#7B6342", "#6E7A3C", "#93804F", "#5E6E34", "#A08C5C"], FieldEdge = "#56602F",
            FieldEdgeWidth = 1.4f, Furrows = 0.5f, Forest = "#2F4424", Tree = "#415A2E", Track = "#9C8865", Yard = "#9D9A92",
            Water = "#2F4F5C", Shore = "#3E5A52", Road = "#6E6D6A", RoadEdge = "#A19C8C", RoadEdgeWidth = 0.6f,
            Tarmac = "#74736F", Cobble = "#8C867A", Roof = "#8E6A5A", Relief = 1.3f, Grain = 0.16f,
            NumberColor = "#FFFFFF", NumberHalo = "#000000",
        },
    };

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>Every setting of a style as the text of a style file.</summary>
    public static string FileText(MapStyle style) => JsonSerializer.Serialize(style, Json);

    /// <summary>A preset name, or a JSON file that names its "basis" preset and the values it changes.</summary>
    public static MapStyle Load(string nameOrFile)
    {
        if (Presets.TryGetValue(nameOrFile, out var preset)) return preset;
        if (!File.Exists(nameOrFile))
            throw new ArgumentException(L.F($"Unbekannter Stil \"{nameOrFile}\". Vorhanden: {string.Join(", ", Presets.Keys)} oder eine .json-Datei."));

        var own = JsonNode.Parse(File.ReadAllText(nameOrFile), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                      as JsonObject ?? throw new ArgumentException(L.F($"{nameOrFile}: keine Stil-Datei."));
        var basis = (string?)own["basis"] ?? "agrar";
        own.Remove("basis");
        if (!Presets.TryGetValue(basis, out var start)) throw new ArgumentException(L.F($"{nameOrFile}: unbekannte basis \"{basis}\"."));

        var merged = JsonSerializer.SerializeToNode(start, Json)!.AsObject();
        foreach (var (key, value) in own)
        {
            if (!merged.ContainsKey(key)) throw new ArgumentException(L.F($"{nameOrFile}: unbekannte Einstellung \"{key}\"."));
            merged[key] = value?.DeepClone();
        }
        var style = merged.Deserialize<MapStyle>(Json)!;
        style.Check();
        return style;
    }

    /// <summary>
    /// A file to start from: the basis and every setting as a comment. Only lines without "//" take effect, so
    /// changing the basis really switches the style.
    /// </summary>
    public static string Template(string basis)
    {
        var text = new System.Text.StringBuilder()
            .AppendLine("{")
            .AppendLine(L.F($"  // Ausgangsstil: {string.Join(", ", Presets.Keys)}"))
            .AppendLine($"  \"basis\": \"{basis.ToLowerInvariant()}\",")
            .AppendLine()
            .AppendLine(L.T("  // Zum Ändern bei einer Zeile die beiden Schrägstriche entfernen und den Wert anpassen."))
            .AppendLine(L.F($"  // Die Werte zeigen den Stil \"{basis.ToLowerInvariant()}\"."))
            .AppendLine(L.F($"  // Symbole zum Ausblenden: {string.Join(", ", Enum.GetValues<PlaceKind>().Select(MapAnalyzer.NameOf))}"));
        var compact = new JsonSerializerOptions { Encoder = Json.Encoder };
        foreach (var (key, value) in JsonSerializer.SerializeToNode(Load(basis), Json)!.AsObject())
            text.AppendLine($"  // \"{key}\": {value?.ToJsonString(compact)},");
        return text.AppendLine("}").ToString();
    }

    /// <summary>Fails early with a readable message instead of drawing something wrong.</summary>
    private void Check()
    {
        foreach (var colour in Fields.Concat([Land, FieldEdge, Forest, Tree, Track, Yard, Water, Shore, Road, RoadEdge, Tarmac,
                                               Cobble, Roof, NumberColor, NumberHalo, FarmlandBorder]))
            Color(colour);
        if (Fields.Length == 0) throw new ArgumentException(L.T("feldfarben braucht mindestens eine Farbe."));
        var known = Enum.GetValues<PlaceKind>().Select(MapAnalyzer.NameOf).ToList();
        if (HiddenSymbols.FirstOrDefault(h => !known.Contains(h, StringComparer.OrdinalIgnoreCase)) is { } wrong)
            throw new ArgumentException(L.F($"symboleAusblenden: \"{wrong}\" gibt es nicht. Möglich: {string.Join(", ", known)}"));
    }

    public static SKColor Color(string? text) =>
        SKColor.TryParse(text, out var colour) ? colour : throw new ArgumentException(L.F($"Keine Farbe: \"{text}\" (erwartet z. B. #4E7046)."));
}
