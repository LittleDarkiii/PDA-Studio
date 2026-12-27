using PdaStudio.Text;
using System.Security.Cryptography;
using System.Text.Json;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>A symbol of the user's own: a small picture and how it is shown on the map.</summary>
public sealed record CustomIcon
{
    public const int Pixels = 128;      // longest side of the stored picture

    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = L.T("Allgemein");
    public byte[] Png { get; init; } = [];
    /// <summary>"#RRGGBB" of the round badge behind the picture; null shows the picture alone.</summary>
    public string? Color { get; init; }
    public float Scale { get; init; } = 1;
    /// <summary>The picture's shape filled white, for a dark badge.</summary>
    public bool White { get; init; }

    /// <summary>Reads a picture file into an icon. Large pictures are scaled down, transparency is kept.</summary>
    public static CustomIcon FromImage(byte[] file, string name)
    {
        var png = Normalise(file) ?? throw new InvalidDataException(L.T("Das ist kein Bild, das gelesen werden kann (PNG, JPG, BMP oder WEBP)."));
        return new CustomIcon { Id = Convert.ToHexString(SHA256.HashData(png), 0, 8).ToLowerInvariant(), Name = name, Png = png };
    }

    /// <summary>The picture as a PNG of at most <see cref="Pixels"/>; null if it is none or absurdly large.</summary>
    internal static byte[]? Normalise(byte[] file)
    {
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width > 8192 || codec.Info.Height > 8192) return null;
        using var source = SKBitmap.Decode(codec);
        if (source is null) return null;
        float scale = Math.Min(1f, (float)Pixels / Math.Max(source.Width, source.Height));
        var size = new SKImageInfo(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var small = source.Resize(size, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        if (small is null) return null;
        using var png = small.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}

/// <summary>The user's collection of symbols, one small file each.</summary>
public sealed class IconLibrary(string home)
{
    private string Folder => Path.Combine(home, "symbole");

    private string FileOf(string id) =>
        id.Length is > 0 and <= 64 && id.All(char.IsAsciiLetterOrDigit) ? Path.Combine(Folder, id + ".json") : throw new ArgumentException(L.T("Ungültige Kennung."));

    public List<CustomIcon> List()
    {
        var icons = new List<CustomIcon>();
        if (!Directory.Exists(Folder)) return icons;
        foreach (var file in Directory.GetFiles(Folder, "*.json"))
            try
            {
                if (JsonSerializer.Deserialize<CustomIcon>(File.ReadAllText(file), ProjectFile.Json) is { Id.Length: > 0, Png.Length: > 0 } icon) icons.Add(icon);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return [.. icons.OrderBy(i => i.Category, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public void Save(CustomIcon icon)
    {
        var file = FileOf(icon.Id);
        Directory.CreateDirectory(Folder);
        File.WriteAllText(file, JsonSerializer.Serialize(icon, ProjectFile.Json));
    }

    public void Delete(string id) => File.Delete(FileOf(id));
}
