using System.IO;
using System.Text.Json;

namespace PdaStudio.App;

/// <summary>How the window looks and moves; kept beside the projects.</summary>
public sealed class UiSettings
{
    public bool CompactSidebar { get; set; }
    public bool Animations { get; set; } = true;
    public string Theme { get; set; } = "flurkarte";

    private static string File_(string home) => Path.Combine(home, "oberflaeche.json");

    public static UiSettings Load(string home)
    {
        try { return JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(File_(home))) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string home)
    {
        try
        {
            Directory.CreateDirectory(home);
            File.WriteAllText(File_(home), JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }     // only comfort is lost
    }
}
