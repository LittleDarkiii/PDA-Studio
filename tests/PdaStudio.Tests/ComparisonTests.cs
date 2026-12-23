using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using PdaStudio.Generator;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

/// <summary>
/// Guards against changes nobody asked for: fixed maps must come out exactly as recorded in vergleich.json.
/// After a change that is meant to alter the result, run the tests once with PDA_VERGLEICH_NEU=1 and check the
/// pictures; the file then holds the new state. The values hold for this computer (fonts, processor).
/// </summary>
public class ComparisonTests
{
    private static readonly bool Record = Environment.GetEnvironmentVariable("PDA_VERGLEICH_NEU") == "1";
    private static readonly object Gate = new();

    private static string FileOf([CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "vergleich.json");

    private static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data))[..16];

    /// <summary>The pixels, not the file: how a PNG is packed may change without the picture changing.</summary>
    private static string Picture(byte[] png)
    {
        using var image = SKBitmap.Decode(png);
        return Hash(image.GetPixelSpan());
    }

    private static void Compare(string name, Dictionary<string, string> now)
    {
        lock (Gate)
        {
            var file = FileOf();
            var all = File.Exists(file)
                ? JsonSerializer.Deserialize<SortedDictionary<string, Dictionary<string, string>>>(File.ReadAllText(file))!
                : [];
            if (Record)
            {
                all[name] = now;
                File.WriteAllText(file, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
                return;
            }
            Assert.True(all.TryGetValue(name, out var before), $"Für {name} ist noch nichts festgehalten (PDA_VERGLEICH_NEU=1).");
            var changed = now.Keys.Where(k => before!.GetValueOrDefault(k) != now[k]).ToList();
            Assert.True(changed.Count == 0, $"{name}: geändert hat sich {string.Join(", ", changed)}");
        }
    }

    [Theory]
    [InlineData("huegel", 1ul, 2048, Landscape.Huegel, Waters.Flusssystem, Settlements.Doerfer)]
    [InlineData("nord", 2ul, 2048, Landscape.Norddeutschland, Waters.FluesseUndSeen, Settlements.Kleinstadt)]
    [InlineData("alpen", 3ul, 1024, Landscape.Alpen, Waters.Fluss, Settlements.Doerfer)]
    public void A_generated_map_and_its_backdrop_stay_the_same(string name, ulong seed, int size, Landscape landscape, Waters waters, Settlements settlements)
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Seed = seed, Size = size, Landscape = landscape, Waters = waters, Settlements = settlements });
        var folder = Directory.CreateTempSubdirectory("pdavergleich").FullName;
        try
        {
            Backdrop.Write(plan, folder);
            Compare(name, new()
            {
                ["Hintergrund (i3d)"] = Hash(File.ReadAllBytes(Path.Combine(folder, "hintergrund.i3d"))),
                ["Hintergrund (Bild)"] = Picture(File.ReadAllBytes(Path.Combine(folder, "hintergrund.png"))),
                ["Höhenmodell"] = Hash(MemoryMarshal.AsBytes(plan.Heights.H.AsSpan())),
                ["Plandaten"] = Hash(System.Text.Encoding.UTF8.GetBytes(HeightModel.PlanJson(plan))),
                ["Kartenbild"] = Picture(GeneratedMap.Picture(plan, "agrar", 1024)),
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Only where the test maps are (PDA_TEST_MAPS); a map file that was updated is left out.</summary>
    [Fact]
    public void The_picture_of_an_existing_map_stays_the_same()
    {
        var mods = Environment.GetEnvironmentVariable("PDA_TEST_MAPS");
        if (mods is null) return;
        var map = Path.Combine(mods, "FS25_Rheinlaender.zip");
        var session = new Session(Directory.CreateTempSubdirectory("pdavergleich").FullName);
        session.OpenMap(map);
        session.Analyze();
        // drawn without the preview's cache, as exports are
        var p = session.Project;
        using var image = MapRenderer.Render(session.Model!, new RenderOptions(1024, p.FieldNumbers, p.FarmlandBorders, p.Symbols, MapStyle.Load(p.Style), p.Edits));
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        Compare($"Rheinlaender ({new FileInfo(map).Length} Bytes)", new() { ["Kartenbild"] = Picture(png.ToArray()) });
    }
}
