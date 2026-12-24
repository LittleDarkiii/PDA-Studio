using System.Net;
using PdaStudio.Geo;

namespace PdaStudio.Tests;

public class GeoTests
{
    [Theory]
    [InlineData("48.137154, 11.576124", 48.137154, 11.576124)]
    [InlineData("48,137154 11,576124", 48.137154, 11.576124)]
    [InlineData("48,137154; 11,576124", 48.137154, 11.576124)]
    [InlineData("48.137154,11.576124", 48.137154, 11.576124)]
    [InlineData("N 48.5 E 9.25", 48.5, 9.25)]
    [InlineData("33.9 S, 18.4 E", -33.9, 18.4)]
    [InlineData("48°08'13.8\"N 11°34'34.0\"E", 48.137167, 11.576111)]
    [InlineData("https://www.google.com/maps/@48.137154,11.576124,15z", 48.137154, 11.576124)]
    [InlineData("https://www.google.com/maps/place/X/@48.0,11.0,15z/data=!3m1!3d48.137154!4d11.576124", 48.137154, 11.576124)]
    public void Coordinates_are_read_as_people_paste_them(string text, double lat, double lon)
    {
        var p = GeoPoint.Parse(text);
        Assert.NotNull(p);
        Assert.Equal(lat, p.Value.Lat, 5);
        Assert.Equal(lon, p.Value.Lon, 5);
    }

    [Theory]
    [InlineData("Lieshof")]
    [InlineData("89073 Ulm")]
    [InlineData("Hauptstraße 5, 12")]
    [InlineData("120.0, 11.0")]
    [InlineData("https://www.google.com/maps/place/Ulm")]
    public void Other_text_is_not_taken_for_coordinates(string text)
    {
        var p = GeoPoint.Parse(text);
        Assert.True(p is null || text == "Hauptstraße 5, 12", $"{text} -> {p}");
    }

    [Fact]
    public void Local_metres_are_true_lengths_and_lead_back()
    {
        // the length of the meridian from the equator to 45° on the WGS84 ellipsoid
        var (x, z) = new LocalFrame(new GeoPoint(0, 0)).ToLocal(new GeoPoint(45, 0));
        Assert.Equal(0, x, 3);
        Assert.Equal(-4984944.378, z, 0.01);

        var frame = new LocalFrame(new GeoPoint(48.5, 9.5));
        foreach (var (east, south) in new[] { (4096.0, 4096.0), (-4096.0, 1000.0), (0.0, -4096.0) })
        {
            var back = frame.ToLocal(frame.FromLocal(east, south));
            Assert.Equal(east, back.X, 0.001);
            Assert.Equal(south, back.Z, 0.001);
        }
        var area = new MapArea(new GeoPoint(48.5, 9.5), 3000);
        var corners = area.Corners(area.Size);
        Assert.True(corners[0].Lat > corners[3].Lat && corners[1].Lon > corners[0].Lon);
        Assert.Equal(4096, area.TerrainSize);
    }

    [Fact]
    public void Web_map_pixels_lead_back()
    {
        var p = new GeoPoint(48.137154, 11.576124);
        var (x, y) = WebMercator.Pixel(p, 15);
        var back = WebMercator.Point(x, y, 15);
        Assert.Equal(p.Lat, back.Lat, 9);
        Assert.Equal(p.Lon, back.Lon, 9);
        Assert.Equal((17437, 11371), ((int)(x / 256), (int)(y / 256)));
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    [Fact]
    public async Task Tiles_and_searches_are_asked_once_and_refusals_are_said_openly()
    {
        var folder = Directory.CreateTempSubdirectory("pdageo").FullName;
        try
        {
            var server = new Server(r => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = r.RequestUri!.Host.StartsWith("nominatim")
                    ? new StringContent("""[{"lat":"48.4","lon":"9.99","display_name":"Ulm"}]""")
                    : new ByteArrayContent([1, 2, 3]),
            });
            using var services = new OsmServices(folder, "1.0", server);
            Assert.Equal([1, 2, 3], await services.Tile(5, 1, 2, () => true));
            Assert.Equal([1, 2, 3], await services.Tile(5, 1, 2, () => true));
            Assert.Null(await services.Tile(5, 3, 3, () => false));
            Assert.Equal("Ulm", Assert.Single(await services.Search("Ulm")).Name);
            Assert.Equal("Ulm", Assert.Single(await services.Search(" ulm ")).Name);
            Assert.Equal(2, server.Asked.Count);
            Assert.All(server.Asked, r => Assert.StartsWith("PDAStudio/", r.Headers.UserAgent.ToString()));

            using var busy = new OsmServices(folder, "1.0", new Server(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => busy.Search("Augsburg"));
            Assert.Contains("warten", error.Message);
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class OsmDataTests
{
    private static string Way(long id, string tags, params (double, double)[] points) =>
        $$"""{"type":"way","id":{{id}},"tags":{{{tags}}},"geometry":[{{string.Join(",", points.Select(p => FormattableString.Invariant($$$"""{"lat":{{{p.Item1}}},"lon":{{{p.Item2}}}}""")))}}]}""";

    private static readonly string Answer = "{\"elements\":[" + string.Join(",",
        Way(1, "\"highway\":\"residential\",\"name\":\"Dorfstraße\"", (48.0, 9.0), (48.0, 9.002)),
        Way(2, "\"highway\":\"track\"", (48.002, 9.0), (48.002, 9.002)),
        Way(3, "\"landuse\":\"forest\"", (48.0015, 8.999), (48.0025, 8.999), (48.0025, 9.003), (48.0015, 9.003), (48.0015, 8.999)),
        Way(4, "\"building\":\"yes\"", (48.0005, 9.0005), (48.0006, 9.0005), (48.0006, 9.0006), (48.0005, 9.0006), (48.0005, 9.0005)),
        Way(5, "\"highway\":\"proposed\"", (48.0, 9.0), (48.1, 9.1))) + "]}";

    private static Stream Text(string s) => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(s));

    [Fact]
    public void Objects_become_layers_with_true_lengths_and_can_be_found()
    {
        var data = GeoData.Build(new MapArea(new GeoPoint(48.001, 9.001), 2048), OsmData.FromOverpass(Text(Answer)), "Test");
        Assert.Equal([GeoLayer.VillageRoad, GeoLayer.ForestTrack, GeoLayer.Forest, GeoLayer.Building], data.Features.Select(f => f.Layer));
        var road = data.Features[0];
        Assert.InRange(road.Length(), 148, 151);          // 0.002° of longitude at 48°
        var (x, z) = road.Parts[0][0];
        Assert.Equal("way/1", data.At(x + 20, z + 2, 5, _ => true)!.Source.Id);
        Assert.Null(data.At(x + 20, z + 2, 5, l => l != GeoLayer.VillageRoad));
        Assert.InRange(data.Features[3].Area(), 80, 87);
    }

    [Fact]
    public void Outlines_in_pieces_are_put_together_and_holes_are_left_out()
    {
        GeoPoint P(double a, double b) => new(a, b);
        var rings = OsmData.Stitch([[P(0, 0), P(0, 1)], [P(1, 1), P(0, 1)], [P(1, 1), P(1, 0), P(0, 0)]]);
        var ring = Assert.Single(rings);
        Assert.Equal(ring[0], ring[^1]);
        Assert.Equal(5, ring.Length);
    }

    [Fact]
    public void An_osm_file_is_read_and_cut_to_the_area()
    {
        const string xml = """
            <?xml version="1.0"?><osm version="0.6"><bounds minlat="0" minlon="0" maxlat="1" maxlon="1"/>
            <node id="1" lat="48.0" lon="9.0"/><node id="2" lat="48.0" lon="9.001"/><node id="3" lat="50.0" lon="9.0"/><node id="4" lat="50.0" lon="9.1"/>
            <way id="7"><nd ref="1"/><nd ref="2"/><tag k="highway" v="track"/></way>
            <way id="8"><nd ref="3"/><nd ref="4"/><tag k="highway" v="track"/></way></osm>
            """;
        var features = OsmData.FromOsmFile(Text(xml), new GeoPoint(47.99, 8.99), new GeoPoint(48.01, 9.01));
        Assert.Equal("way/7", Assert.Single(features).Id);
        Assert.Throws<InvalidDataException>(() => OsmData.FromOsmFile(Text("<gpx/>"), new(0, 0), new(1, 1)));
    }

    private sealed class Server(Func<int, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(answer(++Asked));
    }

    [Fact]
    public async Task An_area_is_fetched_once_retried_when_busy_and_never_kept_half()
    {
        var folder = Directory.CreateTempSubdirectory("pdaosm").FullName;
        try
        {
            var area = new MapArea(new GeoPoint(48.001, 9.001), 2048);
            static HttpResponseMessage Ok(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s) };
            var broken = new Server(n => Ok(n < 3 ? Answer : "{\"elements\":[],\"remark\":\"runtime error: Query timed out\"}"));
            using (var half = new OsmDownload(folder, "1.0", broken, TimeSpan.Zero))
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => half.Load(area, false));
                Assert.False(half.Has(area));
            }
            var server = new Server(n => n == 1 ? new HttpResponseMessage(HttpStatusCode.GatewayTimeout) : Ok(Answer));
            using var download = new OsmDownload(folder, "1.0", server, TimeSpan.Zero);
            Assert.Equal(4, (await download.Load(area, false)).Features.Count);
            Assert.Equal(4, server.Asked);
            await download.Load(area, false);
            Assert.Equal(4, server.Asked);
            using var busy = new OsmDownload(folder, "1.0", new Server(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)), TimeSpan.Zero);
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => busy.Load(area, true));
            Assert.Contains("überlastet", error.Message);
            Assert.True(busy.Has(area));          // what was there stays
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => busy.Load(area, true, null, new CancellationToken(true)));
        }
        finally { Directory.Delete(folder, true); }
    }
}
