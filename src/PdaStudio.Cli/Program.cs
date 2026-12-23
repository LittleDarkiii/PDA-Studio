using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using PdaStudio.Analysis;
using PdaStudio.Core;
using PdaStudio.Render;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// pdastudio <map.zip|folder> [more maps...] [--out <folder>] [--game <FS25 folder>] [--numbers] [--farmlands] [--symbols] [--check] [--export] [--testmod]
//           [--stil agrar|minimal|klassik|satellit|datei.json] [--stil-vorlage datei.json]
// pdastudio neu [--seed 1] [--groesse 2048] [--landschaft Huegel] [--gewaesser Flusssystem] [--out <folder>] [--stil agrar]
if (args.Length > 0 && args[0] == "neu") return NewMap.Run(args[1..]);

var maps = new List<string>();
string output = "output";
string? game = null;
string styleName = "agrar";
string? template = null;
bool numbers = false, farmlands = false, symbols = false, check = false, export = false, testmod = false, quality = false;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--out" when i + 1 < args.Length: output = args[++i]; break;
        case "--game" when i + 1 < args.Length: game = args[++i]; break;
        case "--numbers": numbers = true; break;
        case "--farmlands": farmlands = true; break;
        case "--symbols": symbols = true; break;
        case "--stil" when i + 1 < args.Length: styleName = args[++i]; break;
        case "--stil-vorlage" when i + 1 < args.Length: template = args[++i]; break;
        case "--check": check = true; break;
        case "--export": export = true; break;
        case "--testmod": testmod = true; break;
        case "--pruefen": quality = true; break;
        default: maps.Add(args[i]); break;
    }
}
MapStyle style;
try
{
    style = MapStyle.Load(styleName);
    if (template is not null)
    {
        // never overwrite a style the user may already have edited
        using var file = new StreamWriter(new FileStream(template, FileMode.CreateNew));
        file.Write(MapStyle.Template(MapStyle.Presets.ContainsKey(styleName) ? styleName : "agrar"));
        Console.WriteLine($"Stil-Vorlage geschrieben: {Path.GetFullPath(template)}");
        if (maps.Count == 0) return 0;
    }
}
catch (Exception e) when (e is ArgumentException or IOException or System.Text.Json.JsonException)
{
    Console.WriteLine(e.Message);
    return 1;
}
if (maps.Count == 0)
{
    Console.WriteLine("Aufruf: pdastudio <Map.zip oder Ordner> [--out Ordner] [--game LS25-Ordner] [--numbers] [--farmlands] [--symbols] [--check] [--export] [--testmod] [--stil Name|Datei.json] [--stil-vorlage Datei.json]");
    return 1;
}

game ??= new[] { @"C:\Farming Simulator 2025", @"H:\Farming Simulator 2025", @"C:\Program Files (x86)\Farming Simulator 2025" }
    .FirstOrDefault(d => Directory.Exists(Path.Combine(d, "data")));

var json = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
int failed = 0;
foreach (var map in maps)
{
    var watch = Stopwatch.StartNew();
    try
    {
        Directory.CreateDirectory(output);
        using var source = new MapSource(map, game);
        var model = new MapAnalyzer(source).Analyze();
        var name = model.Name;

        using (var image = MapRenderer.Render(model, new RenderOptions(2048, numbers, farmlands, symbols, style)))
            MapRenderer.Save(image, Path.Combine(output, name + ".png"));
        if (check)
        {
            using var overlay = Verification.Overlay(source, model);
            if (overlay is null) model.Report.Warn("Keine lesbare Original-PDA zum Vergleichen.");
            else MapRenderer.Save(overlay, Path.Combine(output, name + "_vergleich.png"));
        }
        if (export || testmod)
        {
            var dds = PdaExporter.CreateDds(source, model, new RenderOptions(FieldNumbers: numbers, FarmlandBorders: farmlands, Symbols: symbols, Style: style));
            if (export)
            {
                var file = Path.Combine(output, name, model.PdaImagePath!);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, dds);
                model.Report.Facts["PDA-Datei"] = Path.GetFullPath(file);
            }
            if (testmod) model.Report.Facts["Testmod"] = PdaExporter.WriteTestMod(source, model, dds, output);
        }
        model.Report.Facts["Gesamtzeit mit Bild"] = $"{watch.Elapsed.TotalSeconds:0.0} s";
        File.WriteAllText(Path.Combine(output, name + "_bericht.json"), JsonSerializer.Serialize(model.Report, json));

        Console.WriteLine($"== {name}");
        foreach (var (key, value) in model.Report.Facts) Console.WriteLine($"   {key}: {value}");
        if (quality)
        {
            var data = MapDataBuilder.Build(model, null, new MapEdits());
            foreach (var s in MapStatistics.Of(data)) Console.WriteLine($"   # {s.Group} / {s.Name}: {s.Value}  [{s.Source}]");
            var findings = QualityCheck.Run(data, new CheckInput
            {
                Warnings = [.. model.Report.Warnings], MissingObjects = model.Report.MissingObjects,
                UnclassifiedMaterials = model.Report.UnclassifiedMaterials, HasPdaImage = model.PdaImagePath is not null,
            });
            Console.WriteLine($"   Prüfung: {findings.Count(f => f.Severity == Severity.Error)} Fehler, {findings.Count(f => f.Severity == Severity.Warning)} Warnungen, {findings.Count(f => f.Severity == Severity.Note)} Hinweise");
            foreach (var f in findings.Where(f => f.Severity != Severity.Note).Take(14)) Console.WriteLine($"   - {f.Severity}: {f.Title} | {f.Why}");
        }
        foreach (var warning in model.Report.Warnings.Take(8)) Console.WriteLine($"   ! {warning}");
        if (model.Report.Warnings.Count > 8) Console.WriteLine($"   ! ... und {model.Report.Warnings.Count - 8} weitere (siehe Bericht)");
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"== {Path.GetFileName(map)}: FEHLER: {e.Message}");
        Console.WriteLine(e.StackTrace);
    }
}
return failed == 0 ? 0 : 2;
