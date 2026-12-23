using System.Text.Json;
using System.Text.Json.Serialization;

namespace PdaStudio.Generator;

/// <summary>A remembered map: the settings are enough to build it again; picture and figures are for the list.</summary>
public sealed record SavedMap(string Id, DateTime Saved, int Version, GeneratorSettings Settings, string Style, string Figures)
{
    [JsonIgnore]
    public string Folder { get; init; } = "";
}

/// <summary>The maps the user keeps, one folder each.</summary>
public sealed class MapLibrary(string root)
{
    private const string File_ = "karte.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public SavedMap Save(GeneratorSettings settings, string style, string figures, byte[] picture)
    {
        // the same settings give the same folder
        var mark = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, Options))))[..8];
        var id = $"{settings.Landscape}_{settings.Size}_{settings.Seed}_{mark}";
        var map = new SavedMap(id, DateTime.Now, GeneratorSettings.Version, settings, style, figures) { Folder = Path.Combine(root, id) };
        Directory.CreateDirectory(map.Folder);
        File.WriteAllBytes(Path.Combine(map.Folder, "karte.png"), picture);
        File.WriteAllText(Path.Combine(map.Folder, File_), JsonSerializer.Serialize(map, Options));
        return map;
    }

    public List<SavedMap> List()
    {
        var found = new List<SavedMap>();
        if (!Directory.Exists(root)) return found;
        foreach (var folder in Directory.GetDirectories(root))
            try
            {
                var file = Path.Combine(folder, File_);
                if (File.Exists(file) && JsonSerializer.Deserialize<SavedMap>(File.ReadAllText(file), Options) is { Settings: not null } map)
                    found.Add(map with { Folder = folder });
            }
            catch (Exception e) when (e is JsonException or IOException) { }     // a damaged entry is left out
        return [.. found.OrderByDescending(m => m.Saved)];
    }

    /// <summary>Removes the two files of an entry, and its folder if nothing else lies in it.</summary>
    public void Remove(SavedMap map)
    {
        File.Delete(Path.Combine(map.Folder, "karte.png"));
        File.Delete(Path.Combine(map.Folder, File_));
        if (Directory.Exists(map.Folder) && !Directory.EnumerateFileSystemEntries(map.Folder).Any()) Directory.Delete(map.Folder);
    }
}
