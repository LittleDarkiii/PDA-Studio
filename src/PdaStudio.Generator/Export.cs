using PdaStudio.Text;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace PdaStudio.Generator;

public static class HeightModel
{
    public const float Scale = 255;

    /// <summary>A height model as LS25 maps carry it (data/dem.png): 16 bit grey, size + 1 pixels, value = metres / 255 × 65535.</summary>
    public static byte[] Png(Grid heights, float scale = Scale)
    {
        int n = heights.N;
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            var row = new byte[1 + n * 2];          // first byte: no filter
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                    BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(1 + x * 2), (ushort)Math.Clamp(MathF.Round(heights[x, z] / scale * 65535), 0, 65535));
                zlib.Write(row);
            }
        }
        var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, n);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), n);
        header[8] = 16;                             // bits; colour type 0 = grey
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream to, string type, byte[] data)
    {
        var word = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        to.Write(word);
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        to.Write(body);
        uint crc = 0xFFFFFFFF;
        foreach (var b in body)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        to.Write(word);
    }

    public static string Note(WorldPlan plan) => (plan.Settings.Credit is not { } credit ? "" : L.F($"""
        Echter Ort: {plan.Settings.RealPlace}
        Wer die Map weitergibt, nennt die Quellen:
        {credit}
        Die Umgebung in hintergrund.i3d ist frei erfunden, ebenso der Standort der einzelnen Bäume in den Wäldern.


        """)) +
        L.F($"""
        Höhenmodell für den GIANTS Editor

        Datei:          dem.png (16 Bit Graustufen, {plan.Heights.N} x {plan.Heights.N} Pixel)
        Kartengröße:    {plan.Settings.Size} m
        unitsPerPixel:  1
        heightScale:    {Scale:0}
        Höhen:          {plan.Heights.H.Min():0.0} bis {plan.Heights.H.Max():0.0} m
        {(plan.Settings.Credit is null ? L.F($"Seed:           {plan.Settings.Seed}  ({plan.Settings.Landscape}, {plan.Settings.Waters}, Landwirtschaft {plan.Settings.Agriculture})") : L.T("Herkunft:       echte Höhen, siehe oben"))}

        Ausprobieren:
        1. Eine KOPIE einer Map oder Map-Vorlage mit {plan.Settings.Size} m Kantenlänge anlegen.
        2. In der Kopie die Datei data/dem.png durch diese dem.png ersetzen.
        3. Die Kopie im GIANTS Editor öffnen.
        Objekte, Texturen und Wasser der Vorlage passen nicht zum neuen Gelände. Wasserflächen, Straßen, Häuser, Felder und Wälder
        sind hier nicht als Objekte enthalten; das Gelände ist für sie aber schon vorbereitet. Straßen, Feldwege, Brücken, Bäume,
        Laternen und Bildstöcke gibt es als eigene I3D-Dateien: in PDA Studio unter Export > 3D-Assets > Straßennetz exportieren.

        Umgebung rund um die Karte (hintergrund.i3d):
        1. hintergrund.i3d und hintergrund.png zusammen in einen Ordner der Map kopieren, z. B. maps/background.
        2. Im GIANTS Editor File > Import und die hintergrund.i3d wählen. Sie bleibt auf Position 0 0 0.
        Sie ist reine Kulisse ohne Kollision; Flüsse sind dort nur aufgemalt.
        """);

    /// <summary>The vector data of the water courses and lakes, for later use.</summary>
    public static string PlanJson(WorldPlan plan) => JsonSerializer.Serialize(new
    {
        version = GeneratorSettings.Version,
        plan.Settings.Seed,
        plan.Settings.Size,
        Landschaft = plan.Settings.Landscape.ToString(),
        Gewaesser = plan.Settings.Waters.ToString(),
        Fluesse = plan.Rivers.Select(r => new { r.Main, Ende = r.End.ToString(), Punkte = r.Points.Select((p, i) => new[] { p.X, p.Y, r.Levels[i], r.Widths[i] }) }),
        Felder = plan.Fields.Select(f => new { f.Number, f.Area, Umriss = f.Outline.Select(p => new[] { p.X, p.Y }) }),
        Betriebe = plan.Sites.Select(t => new { Art = t.Kind.ToString(), t.Name, X = t.Centre.X, Z = t.Centre.Y, RichtungX = t.Along.X, RichtungZ = t.Along.Y, t.Length, t.Depth }),
        Waelder = plan.Woods.Select(o => new { X = o.Centre.X, Z = o.Centre.Y, o.Area }),
        Baeume = plan.Trees.Select(t => new[] { t.X, t.Y }),
        Doerfer = plan.Villages.Select(v => new { v.Name, X = v.Centre.X, Z = v.Centre.Y, v.Radius }),
        Strassen = plan.Roads.Select(r => new { Art = r.Kind.ToString(), r.Width, Punkte = r.Points.Select((p, i) => new[] { p.X, p.Y, r.Heights[i] }) }),
        Bruecken = plan.Bridges.Select(b => new { VonX = b.From.X, VonZ = b.From.Y, NachX = b.To.X, NachZ = b.To.Y, b.FromHeight, b.ToHeight, b.Width }),
        Gebaeude = plan.Houses.Select(h => new { X = h.Centre.X, Z = h.Centre.Y, RichtungX = h.Along.X, RichtungZ = h.Along.Y, h.Length, h.Depth, h.Height }),
        Seen = plan.Lakes.Select(l => new { l.Level, l.Area, X = l.Centre.X, Z = l.Centre.Y }),
    }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) });
}
