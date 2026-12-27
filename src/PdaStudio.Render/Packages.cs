using PdaStudio.Text;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PdaStudio.Render;

/// <summary>Who made a package and what it is.</summary>
public sealed record PackageInfo(string Name, string Author = "", string Version = "1.0", string Description = "");

/// <summary>A style, symbols or both, to pass on. A ZIP with paket.json, stil.json, vorschau.png and the symbols.</summary>
public sealed record Package(PackageInfo Info)
{
    public const string Extension = ".pdapaket";
    public const int Format = 1;
    private const int MaxIcons = 200;
    private const int MaxEntry = 8 * 1024 * 1024;

    /// <summary>A complete style as a style file; null for a package of symbols only.</summary>
    public string? Style { get; init; }
    public float SymbolSize { get; init; } = 1;
    public float NumberSize { get; init; } = 1;
    public List<CustomIcon> Icons { get; init; } = [];
    /// <summary>Which symbol every place of a kind gets (kind name to icon id).</summary>
    public Dictionary<string, string> KindIcons { get; init; } = [];
    public byte[]? Preview { get; init; }

    private sealed record Head(int Format, PackageInfo Info, float SymbolSize, float NumberSize, List<CustomIcon> Icons, Dictionary<string, string> KindIcons);

    public void Write(string path)
    {
        var partial = path + ".teil";
        using (var zip = new ZipArchive(File.Create(partial), ZipArchiveMode.Create))
        {
            void Entry(string name, byte[] data)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(data);
            }
            // the pictures lie beside the description, not inside it
            var head = new Head(Format, Info, SymbolSize, NumberSize, [.. Icons.Select(i => i with { Png = [] })], KindIcons);
            Entry("paket.json", JsonSerializer.SerializeToUtf8Bytes(head, ProjectFile.Json));
            foreach (var icon in Icons) Entry($"symbole/{icon.Id}.png", icon.Png);
            if (Style is not null) Entry("stil.json", System.Text.Encoding.UTF8.GetBytes(Style));
            if (Preview is not null) Entry("vorschau.png", Preview);
        }
        File.Move(partial, path, overwrite: true);
    }

    /// <summary>
    /// Reads and checks a package from anyone. Only the expected entries are read, into memory: no name from the
    /// file ever becomes a path on this computer.
    /// </summary>
    public static Package Read(string path)
    {
        var broken = L.T("Die Datei ist kein gültiges PDA-Studio-Paket.");
        try
        {
            using var zip = ZipFile.OpenRead(path);
            byte[]? Entry(string name)
            {
                if (zip.GetEntry(name) is not { } entry) return null;
                if (entry.Length > MaxEntry) throw new InvalidDataException(broken);
                var data = new byte[entry.Length];
                using var stream = entry.Open();
                stream.ReadExactly(data);
                return data;
            }
            var head = JsonSerializer.Deserialize<Head>(Entry("paket.json") ?? throw new InvalidDataException(broken), ProjectFile.Json);
            if (head?.Info?.Name is not { Length: > 0 } || head.Icons is null || head.Icons.Count > MaxIcons) throw new InvalidDataException(broken);
            if (head.Format > Format) throw new InvalidDataException(L.T("Dieses Paket wurde mit einer neueren Version von PDA Studio gespeichert."));

            var icons = new List<CustomIcon>();
            foreach (var icon in head.Icons)
            {
                if (icon.Id is not { Length: > 0 and <= 64 } || !icon.Id.All(char.IsAsciiLetterOrDigit)) throw new InvalidDataException(broken);
                var png = CustomIcon.Normalise(Entry($"symbole/{icon.Id}.png") ?? throw new InvalidDataException(broken)) ?? throw new InvalidDataException(broken);
                if (icon.Color is not null) MapStyle.Color(icon.Color);
                icons.Add(icon with { Png = png, Scale = Math.Clamp(icon.Scale, 0.3f, 3) });
            }
            var style = Entry("stil.json") is { } text ? System.Text.Encoding.UTF8.GetString(text) : null;
            if (style is not null) CheckStyle(style);
            var preview = Entry("vorschau.png");
            return new Package(head.Info)
            {
                Style = style, Icons = icons, Preview = preview,
                SymbolSize = Math.Clamp(head.SymbolSize, 0.3f, 3), NumberSize = Math.Clamp(head.NumberSize, 0.3f, 3),
                KindIcons = (head.KindIcons ?? []).Where(k => icons.Any(i => i.Id == k.Value)).ToDictionary(),
            };
        }
        catch (Exception e) when (e is JsonException or ArgumentException or EndOfStreamException) { throw new InvalidDataException(broken + " " + e.Message); }
    }

    private static void CheckStyle(string text)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, text);
            MapStyle.Load(file);
        }
        finally { File.Delete(file); }
    }
}

/// <summary>The packages the user has taken in, kept as they are.</summary>
public sealed class TemplateStore(string home)
{
    private string Folder => Path.Combine(home, "vorlagen");

    public static string SafeName(string name)
    {
        var safe = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        return safe.Length == 0 ? L.T("Vorlage") : safe.Length > 60 ? safe[..60] : safe;
    }

    public List<(string File, Package Package)> List()
    {
        var result = new List<(string, Package)>();
        if (!Directory.Exists(Folder)) return result;
        foreach (var file in Directory.GetFiles(Folder, "*" + Package.Extension))
            try { result.Add((file, Package.Read(file))); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return [.. result.OrderBy(r => r.Item2.Info.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Takes a checked package into the collection, never over another one.</summary>
    public string Add(string source)
    {
        var package = Package.Read(source);
        Directory.CreateDirectory(Folder);
        var name = SafeName(package.Info.Name);
        var target = Path.Combine(Folder, name + Package.Extension);
        for (int i = 2; File.Exists(target); i++) target = Path.Combine(Folder, $"{name} ({i}){Package.Extension}");
        File.Copy(source, target);
        return target;
    }

    public void Delete(string file) => File.Delete(Path.Combine(Folder, Path.GetFileName(file)));

    /// <summary>The style of a package as a style file a project can point to.</summary>
    public string StyleFile(Package package)
    {
        var folder = Path.Combine(Folder, "stile");
        Directory.CreateDirectory(folder);
        var name = SafeName(package.Info.Name);
        var target = Path.Combine(folder, name + ".json");
        // a file another project may point to is never rewritten with other content
        for (int i = 2; File.Exists(target) && File.ReadAllText(target) != package.Style; i++) target = Path.Combine(folder, $"{name} ({i}).json");
        File.WriteAllText(target, package.Style);
        return target;
    }
}
