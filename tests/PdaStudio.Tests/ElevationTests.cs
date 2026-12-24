using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using PdaStudio.Geo;

namespace PdaStudio.Tests;

public class ElevationTests
{
    /// <summary>A small height file of the same build as Copernicus: tiled, deflate, floating point predictor.</summary>
    private static byte[] Tiff(int size, int tile, double west, double north, Func<double, double, float> height)
    {
        double step = 1.0 / size;
        var tiles = new List<byte[]>();
        for (int ty = 0; ty < size / tile; ty++)
            for (int tx = 0; tx < size / tile; tx++)
            {
                var raw = new byte[tile * tile * 4];
                for (int y = 0; y < tile; y++)
                {
                    var row = raw.AsSpan(y * tile * 4, tile * 4);
                    for (int x = 0; x < tile; x++)
                    {
                        int bits = BitConverter.SingleToInt32Bits(height(north - (ty * tile + y) * step, west + (tx * tile + x) * step));
                        for (int b = 0; b < 4; b++) row[b * tile + x] = (byte)(bits >> (24 - 8 * b));
                    }
                    for (int i = row.Length - 1; i > 0; i--) row[i] -= row[i - 1];
                }
                var packed = new MemoryStream();
                using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) z.Write(raw);
                tiles.Add(packed.ToArray());
            }

        var file = new MemoryStream();
        var w = new BinaryWriter(file);
        w.Write("II"u8); w.Write((ushort)42); w.Write(8);
        var entries = new List<(int Tag, int Type, double[] Values)>
        {
            (256, 4, [size]), (257, 4, [size]), (258, 3, [32]), (259, 3, [8]), (317, 3, [3]), (322, 3, [tile]), (323, 3, [tile]),
            (324, 4, new double[tiles.Count]), (325, 4, [.. tiles.Select(t => (double)t.Length)]), (339, 3, [3]),
            (33550, 12, [step, step, 0]), (33922, 12, [0, 0, 0, west, north, 0]), (34735, 3, [1, 1, 0, 1, 1025, 0, 1, 2]),
        };
        static int Size(int type) => type switch { 3 => 2, 4 => 4, _ => 8 };
        long data = 8 + 2 + entries.Count * 12 + 4;
        long tileAt = data + entries.Where(e => Size(e.Type) * e.Values.Length > 4).Sum(e => Size(e.Type) * e.Values.Length);
        for (int i = 0; i < tiles.Count; i++) { entries[7].Values[i] = tileAt; tileAt += tiles[i].Length; }
        var later = new MemoryStream();
        var l = new BinaryWriter(later);
        void Put(BinaryWriter to, int type, double v) { if (type == 3) to.Write((ushort)v); else if (type == 4) to.Write((uint)v); else to.Write(v); }
        w.Write((ushort)entries.Count);
        foreach (var (tag, type, values) in entries)
        {
            w.Write((ushort)tag); w.Write((ushort)type); w.Write(values.Length);
            if (Size(type) * values.Length <= 4)
            {
                foreach (var v in values) Put(w, type, v);
                for (int i = Size(type) * values.Length; i < 4; i++) w.Write((byte)0);
            }
            else
            {
                w.Write((uint)(data + later.Length));
                foreach (var v in values) Put(l, type, v);
            }
        }
        w.Write(0);
        w.Write(later.ToArray());
        foreach (var t in tiles) w.Write(t);
        return file.ToArray();
    }

    private sealed class Server(Func<string, byte[]?> file) : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Interlocked.Increment(ref Asked);
            if (file(request.RequestUri!.AbsolutePath.Split('/')[1]) is not { } data) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var range = request.Headers.Range!.Ranges.Single();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(data.AsSpan((int)range.From!.Value, (int)(range.To!.Value - range.From.Value + 1)).ToArray()),
            });
        }
    }

    // rises 1000 m per degree to the north and 500 m per degree to the east
    private static float Plane(double lat, double lon) => (float)(400 + (lat - 48) * 1000 + (lon - 9) * 500);

    [Fact]
    public async Task Heights_lie_where_they_belong_even_across_two_files_and_are_kept()
    {
        var folder = Directory.CreateTempSubdirectory("pdadem").FullName;
        try
        {
            var files = new Dictionary<string, byte[]>
            {
                [CopernicusDem.TileName(48, 9)] = Tiff(1024, 256, 9, 49, Plane),
                [CopernicusDem.TileName(48, 8)] = Tiff(1024, 256, 8, 49, Plane),
            };
            var server = new Server(n => files.GetValueOrDefault(n));
            using var dem = new CopernicusDem(folder, "1.0", server);
            var area = new MapArea(new GeoPoint(48.5, 9.001), 2048);          // reaches over 9° east
            var model = await dem.Load(area);
            var frame = new LocalFrame(area.Centre);
            foreach (var (x, z) in new[] { (0.0, 0.0), (-1000.0, -1000.0), (1000.0, 900.0), (-75.0, 3.0) })
            {
                var p = frame.FromLocal(x, z);
                Assert.Equal(Plane(p.Lat, p.Lon), model.At(x, z), 0.3f);
            }
            int asked = server.Asked;
            Assert.True(dem.Has(area));
            Assert.Equal(model.Heights, (await dem.Load(area)).Heights);
            Assert.Equal(asked, server.Asked);

            var error = await Assert.ThrowsAsync<InvalidDataException>(() => dem.Load(new MapArea(new GeoPoint(10, 10), 2048)));
            Assert.Contains("keine freien Copernicus-Höhen", error.Message);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_game_gets_the_height_above_an_offset_and_a_larger_scale_only_when_needed()
    {
        ElevationModel Model(float low, float high) => new()
        {
            Area = new MapArea(new GeoPoint(48, 9), 2048), Heights = [low, high], Source = "", Resolution = 30, Recorded = "", Loaded = default,
        };
        Assert.Equal((465f, 255f), Model(470.6f, 600).ForGame());
        var (offset, scale) = Model(500, 1100).ForGame();
        Assert.Equal(495, offset);
        Assert.True(scale >= 1100 - offset && scale % 5 == 0);
        Assert.Equal("Copernicus_DSM_COG_10_S34_00_W059_00_DEM", CopernicusDem.TileName(-34, -59));
    }
}
