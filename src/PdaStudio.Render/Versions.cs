using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <param name="Automatic">Made by the program, not by the user; only the newest of these are kept.</param>
public sealed record VersionInfo(string Name, DateTime Created, bool Automatic);

/// <param name="OwnStyle">What the own style file held then; null for a built-in style.</param>
public sealed record MapVersion(string File, VersionInfo Info, ProjectData Data, byte[]? Preview, string? OwnStyle);

/// <summary>
/// Saved states of a project: one small file each in the folder "name.versionen" beside the project. A version
/// holds the user's choices and the picture, not the map itself.
/// </summary>
public static class VersionStore
{
    public const string Extension = ".pdaversion";
    public const int AutomaticKept = 20;

    public static string Folder(string projectPath) => Path.ChangeExtension(Path.GetFullPath(projectPath), ".versionen");

    /// <summary>The part of a project a version is about, as text. Equal texts give equal pictures.</summary>
    public static string Fingerprint(ProjectData p) => JsonSerializer.Serialize(new
    {
        p.Style, p.FieldNumbers, p.FarmlandBorders, p.Symbols, p.ExportFieldNumbers, p.ExportSymbols, p.Edits,
    }, ProjectFile.Json);

    public static ProjectData Copy(ProjectData p) =>
        JsonSerializer.Deserialize<ProjectData>(JsonSerializer.Serialize(p, ProjectFile.Json), ProjectFile.Json)!;

    public static string? OwnStyleOf(ProjectData p) =>
        !MapStyle.Presets.ContainsKey(p.Style) && System.IO.File.Exists(p.Style) ? System.IO.File.ReadAllText(p.Style) : null;

    public static string Add(string projectPath, ProjectData data, byte[]? preview, string? ownStyle, VersionInfo info)
    {
        var folder = Folder(projectPath);
        Directory.CreateDirectory(folder);
        var stamp = info.Created.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var file = Path.Combine(folder, stamp + Extension);
        for (int i = 2; System.IO.File.Exists(file); i++) file = Path.Combine(folder, $"{stamp}-{i}{Extension}");
        Write(file, new MapVersion(file, info, data, preview, ownStyle));
        if (info.Automatic)
            foreach (var old in List(projectPath).Where(v => v.Info.Automatic).Skip(AutomaticKept)) System.IO.File.Delete(old.File);
        return file;
    }

    /// <summary>Newest first. Files that cannot be read are left out.</summary>
    public static List<MapVersion> List(string projectPath)
    {
        var folder = Folder(projectPath);
        var result = new List<MapVersion>();
        if (!Directory.Exists(folder)) return result;
        foreach (var file in Directory.GetFiles(folder, "*" + Extension))
        {
            try { result.Add(Read(file)); }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { }
        }
        return [.. result.OrderByDescending(v => v.Info.Created).ThenByDescending(v => v.File, StringComparer.Ordinal)];
    }

    public static MapVersion Read(string file)
    {
        var (data, preview) = ProjectFile.Load(file);
        using var zip = ZipFile.OpenRead(file);
        VersionInfo info;
        using (var stream = (zip.GetEntry("version.json") ?? throw new InvalidDataException("Keine Versionsdatei.")).Open())
            info = JsonSerializer.Deserialize<VersionInfo>(stream, ProjectFile.Json) ?? throw new InvalidDataException("Versionsdatei ist leer.");
        string? style = null;
        if (zip.GetEntry("stil.json") is { } entry)
        {
            using var reader = new StreamReader(entry.Open());
            style = reader.ReadToEnd();
        }
        return new MapVersion(file, info, data, preview, style);
    }

    public static void Rename(string file, string name)
    {
        var version = Read(file);
        // a version the user has named is one they want to keep
        Write(file, version with { Info = version.Info with { Name = name, Automatic = false } });
    }

    private static void Write(string file, MapVersion v)
    {
        var partial = file + ".teil";
        using (var zip = new ZipArchive(System.IO.File.Create(partial), ZipArchiveMode.Create))
        {
            using (var stream = zip.CreateEntry("project.json").Open()) JsonSerializer.Serialize(stream, v.Data, ProjectFile.Json);
            using (var stream = zip.CreateEntry("version.json").Open()) JsonSerializer.Serialize(stream, v.Info, ProjectFile.Json);
            if (v.Preview is not null)
            {
                using var stream = zip.CreateEntry("preview.png", CompressionLevel.NoCompression).Open();
                stream.Write(v.Preview);
            }
            if (v.OwnStyle is not null)
            {
                using var writer = new StreamWriter(zip.CreateEntry("stil.json").Open());
                writer.Write(v.OwnStyle);
            }
        }
        System.IO.File.Move(partial, file, overwrite: true);
    }

    private static readonly Dictionary<MapLayer, string> Layers = new()
    {
        [MapLayer.Relief] = "Gelände-Schattierung", [MapLayer.Forest] = "Wald", [MapLayer.Paths] = "Wege", [MapLayer.Fields] = "Felder",
        [MapLayer.Water] = "Wasser", [MapLayer.Roads] = "Straßen", [MapLayer.Buildings] = "Gebäude", [MapLayer.Labels] = "Beschriftungen",
    };

    /// <summary>What is different between an earlier state and a later one, one change per line.</summary>
    /// <param name="model">Gives places and fields their names; may be null.</param>
    public static List<string> Changes(ProjectData before, ProjectData after, MapModel? model)
    {
        var lines = new List<string>();
        static string OnOff(bool on) => on ? "an" : "aus";
        void Toggle(string name, bool a, bool b) { if (a != b) lines.Add($"{name}: {OnOff(a)} → {OnOff(b)}"); }
        static string Name(string style) => MapStyle.Presets.ContainsKey(style) ? style : Path.GetFileName(style);

        if (before.Style != after.Style) lines.Add($"Kartenstil: {Name(before.Style)} → {Name(after.Style)}");
        Toggle("Feldnummern", before.FieldNumbers, after.FieldNumbers);
        Toggle("Farmland-Grenzen", before.FarmlandBorders, after.FarmlandBorders);
        Toggle("Symbole", before.Symbols, after.Symbols);
        Toggle("Feldnummern im Export", before.ExportFieldNumbers, after.ExportFieldNumbers);
        Toggle("Symbole im Export", before.ExportSymbols, after.ExportSymbols);

        MapEdits a = before.Edits, b = after.Edits;
        foreach (var layer in Enum.GetValues<MapLayer>())
            if (a.Shows(layer) != b.Shows(layer)) lines.Add($"Ebene {Layers[layer]} {(b.Shows(layer) ? "eingeblendet" : "ausgeblendet")}");
        foreach (var key in a.Colors.Keys.Union(b.Colors.Keys).Order())
            if (a.Colors.GetValueOrDefault(key) != b.Colors.GetValueOrDefault(key))
                lines.Add($"Farbe „{key}“: {a.Colors.GetValueOrDefault(key) ?? "aus dem Stil"} → {b.Colors.GetValueOrDefault(key) ?? "aus dem Stil"}");
        void Factor(string name, float x, float y) { if (x != y) lines.Add($"{name}: {x:P0} → {y:P0}"); }
        Factor("Größe der Symbole", a.SymbolSize, b.SymbolSize);
        Factor("Größe der Feldnummern", a.NumberSize, b.NumberSize);
        Factor("Straßenrand", a.RoadLine, b.RoadLine);
        Factor("Feldrand", a.FieldLine, b.FieldLine);
        if (a.Font != b.Font) lines.Add($"Schriftart: {a.Font ?? "aus dem Stil"} → {b.Font ?? "aus dem Stil"}");

        static string Symbols(MapEdits e) => JsonSerializer.Serialize(new
        {
            K = e.KindIcons.OrderBy(x => x.Key), P = e.PlaceIcons.OrderBy(x => x.Key), I = e.Icons.Values.OrderBy(i => i.Id),
        }, ProjectFile.Json);
        if (Symbols(a) != Symbols(b)) lines.Add("Eigene Symbole geändert");

        static Dictionary<string, RoadEdit> Latest(MapEdits e) => e.Roads.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Last());
        var (ra, rb) = (Latest(a), Latest(b));
        static string Of(RoadEdit r) => JsonSerializer.Serialize(r, ProjectFile.Json);
        int added = 0, altered = 0, removed = 0;
        foreach (var key in ra.Keys.Union(rb.Keys))
        {
            RoadEdit? old = ra.GetValueOrDefault(key), now = rb.GetValueOrDefault(key);
            if (old is not null && now is not null && Of(old) == Of(now)) continue;
            bool was = old is { Removed: false } || old is null && key.StartsWith('g');
            bool is_ = now is { Removed: false } || now is null && key.StartsWith('g');
            if (!was && is_) added++;
            else if (was && !is_) removed++;
            else if (was) altered++;
        }
        if (added > 0) lines.Add($"Straßen: {added} neu");
        if (altered > 0) lines.Add($"Straßen: {altered} geändert");
        if (removed > 0) lines.Add($"Straßen: {removed} entfernt");

        foreach (var label in b.Labels)
        {
            var old = a.Labels.FirstOrDefault(l => l.Id == label.Id);
            if (old is null) lines.Add($"Beschriftung „{label.Text}“ neu");
            else if (old.Text != label.Text) lines.Add($"Beschriftung „{old.Text}“ heißt jetzt „{label.Text}“");
            else if (old.X != label.X || old.Z != label.Z || old.Size != label.Size) lines.Add($"Beschriftung „{label.Text}“ verschoben oder in der Größe geändert");
        }
        foreach (var label in a.Labels.Where(l => b.Labels.All(x => x.Id != l.Id))) lines.Add($"Beschriftung „{label.Text}“ entfernt");

        foreach (var place in b.AddedPlaces)
        {
            var old = a.AddedPlaces.FirstOrDefault(p => p.Id == place.Id);
            if (old is null) lines.Add($"Standort „{place.Name}“ neu");
            else if (old.Kind != place.Kind || old.Name != place.Name) lines.Add($"Standort „{old.Name}“ ist jetzt „{place.Name}“");
            else if (old.X != place.X || old.Z != place.Z) lines.Add($"Standort „{place.Name}“ verschoben");
        }
        foreach (var place in a.AddedPlaces.Where(p => b.AddedPlaces.All(x => x.Id != p.Id))) lines.Add($"Standort „{place.Name}“ entfernt");

        var names = model?.Places.GroupBy(MapEdits.KeyOf).ToDictionary(g => g.Key, g => g.First().Name) ?? [];
        foreach (var key in a.Places.Keys.Union(b.Places.Keys))
        {
            var x = a.Places.GetValueOrDefault(key) ?? new PlaceEdit();
            var y = b.Places.GetValueOrDefault(key) ?? new PlaceEdit();
            var name = y.Name ?? x.Name ?? names.GetValueOrDefault(key) ?? "ohne Namen";
            if (x.Removed != y.Removed) lines.Add($"Standort „{name}“ {(y.Removed ? "entfernt" : "wieder da")}");
            else if (x.X != y.X || x.Z != y.Z) lines.Add($"Standort „{name}“ verschoben");
            else if (x.Kind != y.Kind || x.Name != y.Name) lines.Add($"Standort „{name}“: Art oder Name geändert");
        }

        var fields = model?.Fields.GroupBy(MapEdits.KeyOf).ToDictionary(g => g.Key, g => g.First().Number) ?? [];
        foreach (var key in a.Fields.Keys.Union(b.Fields.Keys))
        {
            var x = a.Fields.GetValueOrDefault(key) ?? new FieldEdit();
            var y = b.Fields.GetValueOrDefault(key) ?? new FieldEdit();
            var original = fields.TryGetValue(key, out var n) ? n.ToString() : "?";
            if (x.Hidden != y.Hidden) lines.Add($"Feld {original} {(y.Hidden ? "ausgeblendet" : "wieder eingeblendet")}");
            if (x.Number != y.Number) lines.Add($"Feldnummer {x.Number?.ToString() ?? original} → {y.Number?.ToString() ?? original}");
        }

        foreach (var key in a.Materials.Keys.Union(b.Materials.Keys).Order())
            if (!a.Materials.TryGetValue(key, out var x) | !b.Materials.TryGetValue(key, out var y) || x != y)
                lines.Add($"Zuordnung des Materials „{key}“ geändert");
        return lines;
    }
}
