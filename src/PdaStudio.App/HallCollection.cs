using System.IO;
using System.Text.Json;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>The buildings gathered for one mod, kept until the next start.</summary>
public sealed class HallCollection
{
    public string Name { get; set; } = "";
    public List<HallSpec> Buildings { get; set; } = [];

    private static string File_(string home) => Path.Combine(home, "hall-collection.json");

    public static HallCollection Load(string home)
    {
        try { return JsonSerializer.Deserialize<HallCollection>(File.ReadAllText(File_(home))) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string home)
    {
        try
        {
            Directory.CreateDirectory(home);
            File.WriteAllText(File_(home), JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }     // gathered for this run only
    }
}
