using PdaStudio.Text;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace PdaStudio.Render;

/// <summary>Everything the user chose for one map. Analysis results are not stored; they are read again from the map.</summary>
public sealed record ProjectData
{
    public string MapPath { get; set; } = "";
    /// <summary>For a generated map: the file with the finished map, beside the project. Null for an existing map.</summary>
    public string? PlanFile { get; set; }
    [JsonIgnore]
    public bool Generated => PlanFile is not null;
    public string? GameFolder { get; set; }
    /// <summary>A preset name or the path of an own style file.</summary>
    public string Style { get; set; } = "agrar";
    public bool FieldNumbers { get; set; }
    public bool FarmlandBorders { get; set; }
    public bool Symbols { get; set; } = true;
    // the game draws its own numbers and icons, so both are off in exports unless asked for
    public bool ExportFieldNumbers { get; set; }
    public bool ExportSymbols { get; set; }
    public string? ExportFolder { get; set; }
    // 3D assets are optional: off unless the user switches them on
    public bool Assets3D { get; set; }
    public bool AssetRoad { get; set; } = true;
    public bool AssetTrack { get; set; } = true;
    public bool AssetBridge { get; set; } = true;
    public bool AssetTrees { get; set; } = true;
    public bool AssetLamps { get; set; } = true;
    public bool AssetShrines { get; set; } = true;
    public bool AssetSidewalks { get; set; } = true;
    public bool SidewalksAtHouses { get; set; }
    public bool AssetHouses { get; set; } = true;
    public bool DecoHouses { get; set; } = true;
    public string? AssetFolder { get; set; }
    /// <summary>The i3d of a map made elsewhere whose ground the network is laid onto; null for our own ground.</summary>
    public string? FitMap { get; set; }
    /// <summary>Faults of the road net whose suggestion the user turned down; they are not shown again.</summary>
    public List<string> IgnoredWays { get; set; } = [];
    public MapEdits Edits { get; set; } = new();
    /// <summary>Figures of the last analysis, for the dashboard.</summary>
    public ProjectStats? Stats { get; set; }
}

public sealed record ProjectStats(int Fields, int Places, double FieldHectares, float SizeMetres);

/// <summary>A .pdaproj file: a ZIP with project.json and, if there is one, the last preview.</summary>
public static class ProjectFile
{
    public const string Extension = ".pdaproj";

    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
                                                              Converters = { new JsonStringEnumConverter() } };

    public static void Save(string path, ProjectData data, byte[]? previewPng)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        // written beside the target first, so that a crash never leaves a half written project
        var partial = path + ".teil";
        using (var zip = new ZipArchive(File.Create(partial), ZipArchiveMode.Create))
        {
            using (var stream = zip.CreateEntry("project.json").Open()) JsonSerializer.Serialize(stream, data, Json);
            if (previewPng is not null)
            {
                using var stream = zip.CreateEntry("preview.png", CompressionLevel.NoCompression).Open();
                stream.Write(previewPng);
            }
        }
        File.Move(partial, path, overwrite: true);
    }

    public static (ProjectData Data, byte[]? Preview) Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("project.json") ?? throw new InvalidDataException(L.T("Keine PDA-Studio-Projektdatei."));
        ProjectData data;
        using (var stream = entry.Open()) data = JsonSerializer.Deserialize<ProjectData>(stream, Json) ?? throw new InvalidDataException(L.T("Projektdatei ist leer."));
        byte[]? preview = null;
        if (zip.GetEntry("preview.png") is { } image)
        {
            using var stream = image.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            preview = copy.ToArray();
        }
        return (data, preview);
    }
}
