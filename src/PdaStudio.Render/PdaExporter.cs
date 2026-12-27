using PdaStudio.Text;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using PdaStudio.Core;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>Writes the generated map as the game's PDA image. The source mod is only ever read.</summary>
public static partial class PdaExporter
{
    public const string TitleSuffix = " (PDA-Test)";

    /// <summary>
    /// The full PDA image. The game shows the playable area in the central half; the ring around it is
    /// only scenery, filled here with a dimmed, soft copy of the map itself.
    /// </summary>
    public static SKBitmap Compose(MapModel model, int size, RenderOptions options)
    {
        using var map = MapRenderer.Render(model, options with { Pixels = size / 2 });
        var full = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(full);
        using var image = SKImage.FromBitmap(map);
        var linear = new SKSamplingOptions(SKFilterMode.Linear);

        using (var soft = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(size / 200f, size / 200f, SKShaderTileMode.Clamp) })
            canvas.DrawImage(image, new SKRect(0, 0, size, size), linear, soft);
        using (var dim = new SKPaint { Color = new SKColor(20, 22, 18, 170) })
            canvas.DrawRect(0, 0, size, size, dim);
        canvas.DrawImage(image, new SKRect(size / 4, size / 4, size * 3 / 4, size * 3 / 4), linear);
        canvas.Flush();
        return full;
    }

    /// <summary>The DDS bytes in the dimensions of the mod's own PDA image.</summary>
    public static byte[] CreateDds(MapSource source, MapModel model, RenderOptions options)
    {
        var target = model.PdaImagePath ?? throw new InvalidDataException(L.T("Diese Map bringt keine eigene PDA-Datei mit, die ersetzt werden kann."));
        var (width, height) = Dds.ReadDxt1Header(source.Read(target));
        if (width != height) throw new InvalidDataException(L.F($"Unerwartetes PDA-Format {width}x{height}."));
        using var image = Compose(model, width, options);
        return Dds.EncodeDxt1(image);
    }

    /// <summary>
    /// Writes a copy of the mod that differs in exactly two files: the PDA image and the title in modDesc.xml.
    /// Returns the path of the new ZIP. Existing files are never overwritten.
    /// </summary>
    public static string WriteTestMod(MapSource source, MapModel model, byte[] dds, string folder, bool overwrite = false)
    {
        folder = CheckTarget(source.Location, folder);
        var origin = Path.GetFullPath(source.Location).TrimEnd('\\', '/');
        var name = TestModName(source.Location);
        // some maps point at their own files by mod name; a renamed copy would not find them
        var self = Encoding.Latin1.GetBytes("$moddir$" + Path.GetFileNameWithoutExtension(origin) + "/");
        var broken = source.Paths.FirstOrDefault(p => p.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                                                      && source.Read(p).AsSpan().IndexOf(self) >= 0);
        if (broken is not null)
            throw new InvalidOperationException(L.F($"Diese Map verweist in {broken} auf ihren eigenen Mod-Namen. Eine umbenannte Testkopie würde nicht funktionieren."));

        var path = Path.Combine(folder, name + ".zip");
        if (!overwrite && File.Exists(path)) throw new IOException(L.F($"{path} gibt es schon. Bitte löschen oder einen anderen Zielordner wählen."));
        Directory.CreateDirectory(folder);

        long needed = source.Paths.Sum(source.Length);
        if (new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace < needed)
            throw new IOException(L.F($"Zu wenig Speicherplatz, es werden bis zu {needed / (1 << 20)} MB gebraucht."));

        var partial = path + ".teil";
        using (var zip = new ZipArchive(File.Create(partial), ZipArchiveMode.Create))
        {
            foreach (var file in source.Paths.Order(StringComparer.Ordinal))
            {
                using var target = zip.CreateEntry(file, CompressionLevel.Fastest).Open();
                if (file.Equals(model.PdaImagePath, StringComparison.OrdinalIgnoreCase)) target.Write(dds);
                else if (file.Equals("modDesc.xml", StringComparison.OrdinalIgnoreCase)) target.Write(MarkTitle(source.Read(file)));
                else
                {
                    using var input = source.Open(file);
                    input.CopyTo(target);
                }
            }
        }
        File.Move(partial, path, overwrite);
        return path;
    }

    public static string TestModName(string map) =>
        NotAllowedInModName().Replace(Path.GetFileNameWithoutExtension(map.TrimEnd('\\', '/')), "_") + "_PDATest";

    /// <summary>Refuses a target folder inside or next to the original map, so that nothing there is ever touched.</summary>
    public static string CheckTarget(string map, string folder)
    {
        folder = Path.GetFullPath(folder);
        var origin = Path.GetFullPath(map).TrimEnd('\\', '/');
        if (string.Equals(folder.TrimEnd('\\', '/'), Path.GetDirectoryName(origin), StringComparison.OrdinalIgnoreCase)
            || (folder + Path.DirectorySeparatorChar).StartsWith(origin + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException(L.T("Der Zielordner darf nicht bei der Original-Map liegen. Bitte einen anderen Ordner wählen."));
        return folder;
    }

    /// <summary>Appends a marker to the titles. Latin-1 maps bytes 1:1, so everything else stays byte-identical.</summary>
    public static byte[] MarkTitle(byte[] modDesc)
    {
        var text = Encoding.Latin1.GetString(modDesc);
        text = TitleBlock().Replace(text, block => TitleText().Replace(block.Value,
            t => t.Value.StartsWith('$') ? t.Value : t.Value.TrimEnd() + TitleSuffix));
        return Encoding.Latin1.GetBytes(text);
    }

    [GeneratedRegex("[^A-Za-z0-9_]")]
    private static partial Regex NotAllowedInModName();

    [GeneratedRegex("<title>.*?</title>", RegexOptions.Singleline)]
    private static partial Regex TitleBlock();

    // the text directly in front of a closing tag, also inside CDATA
    [GeneratedRegex(@"(?<=>|<!\[CDATA\[)[^<>\[\]]*[^<>\[\]\s][^<>\[\]]*(?=</|\]\]>)")]
    private static partial Regex TitleText();
}
