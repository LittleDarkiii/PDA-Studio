using PdaStudio.Text;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PdaStudio.Generator;

/// <summary>
/// The finished map in a file (.pdaplan), complete and exact. A project keeps this and not only the seed, so that
/// its map stays as it is when the generator gets better. A ZIP with plan.json and the two large rasters.
/// </summary>
public static class PlanStore
{
    public const string Extension = ".pdaplan";
    public const int Format = 1;

    private sealed record Head(int Format, int Generator, int HeightCells, float Size, int LakeGrid, GeneratorSettings Settings,
        List<River> Rivers, List<Lake> Lakes, List<Village> Villages, List<Road> Roads, List<Bridge> Bridges, List<House> Houses,
        List<Site> Sites, List<Parcel> Fields, List<Vector2> Trees, List<Wood> Woods);

    // Vector2 has its values in fields, not in properties
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, Converters = { new JsonStringEnumConverter() } };

    public static void Save(string path, WorldPlan plan)
    {
        var partial = path + ".teil";
        using (var zip = new ZipArchive(File.Create(partial), ZipArchiveMode.Create))
        {
            var head = new Head(Format, GeneratorSettings.Version, plan.Heights.N, plan.Heights.Size, plan.LakeGrid, plan.Settings,
                plan.Rivers, plan.Lakes, plan.Villages, plan.Roads, plan.Bridges, plan.Houses, plan.Sites, plan.Fields, plan.Trees, plan.Woods);
            using (var stream = zip.CreateEntry("plan.json").Open()) JsonSerializer.Serialize(stream, head, Json);
            Write(zip, "hoehen.bin", MemoryMarshal.AsBytes(plan.Heights.H.AsSpan()));
            Write(zip, "seen.bin", MemoryMarshal.AsBytes(plan.LakeOf.AsSpan()));
        }
        File.Move(partial, path, overwrite: true);
    }

    public static WorldPlan Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        Head head;
        using (var stream = Entry(zip, "plan.json").Open())
            head = JsonSerializer.Deserialize<Head>(stream, Json) ?? throw new InvalidDataException(L.T("Die Kartendatei ist leer."));
        if (head.Format > Format) throw new InvalidDataException(L.T("Diese Karte wurde mit einer neueren Version von PDA Studio gespeichert."));
        if (head.HeightCells is < 2 or > 8193 || head.LakeGrid < 0 || head.LakeGrid > 8193) throw new InvalidDataException(L.T("Die Kartendatei ist beschädigt."));

        var heights = new Grid(head.HeightCells, head.Size);
        Read(zip, "hoehen.bin", MemoryMarshal.AsBytes(heights.H.AsSpan()));
        var lakeOf = new int[head.LakeGrid * head.LakeGrid];
        Read(zip, "seen.bin", MemoryMarshal.AsBytes(lakeOf.AsSpan()));
        return new WorldPlan
        {
            Settings = head.Settings, Heights = heights, Rivers = head.Rivers, Lakes = head.Lakes, LakeOf = lakeOf, LakeGrid = head.LakeGrid,
            Villages = head.Villages, Roads = head.Roads, Bridges = head.Bridges, Houses = head.Houses, Sites = head.Sites,
            Fields = head.Fields, Trees = head.Trees, Woods = head.Woods,
        };
    }

    private static ZipArchiveEntry Entry(ZipArchive zip, string name) =>
        zip.GetEntry(name) ?? throw new InvalidDataException(L.T("Die Kartendatei ist unvollständig."));

    private static void Write(ZipArchive zip, string name, ReadOnlySpan<byte> data)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        stream.Write(data);
    }

    private static void Read(ZipArchive zip, string name, Span<byte> into)
    {
        var entry = Entry(zip, name);
        if (entry.Length != into.Length) throw new InvalidDataException(L.T("Die Kartendatei ist beschädigt."));
        using var stream = entry.Open();
        stream.ReadExactly(into);
    }
}
