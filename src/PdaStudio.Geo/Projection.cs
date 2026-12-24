namespace PdaStudio.Geo;

/// <summary>
/// Metres around the centre of a map: X to the east, Z to the south, as PDA Studio counts them.
/// A transverse Mercator projection on the WGS84 ellipsoid whose central meridian runs through the centre,
/// so lengths are true to a few millimetres per kilometre over a whole map.
/// </summary>
public sealed class LocalFrame
{
    private const double A = 6378137, F = 1 / 298.257223563;
    private static readonly double N = F / (2 - F);
    private static readonly double Radius = A / (1 + N) * (1 + N * N / 4 + N * N * N * N / 64);
    private static readonly double[] Forward = [N / 2 - 2 * N * N / 3 + 5 * N * N * N / 16, 13 * N * N / 48 - 3 * N * N * N / 5, 61 * N * N * N / 240];
    private static readonly double[] Backward = [N / 2 - 2 * N * N / 3 + 37 * N * N * N / 96, N * N / 48 + N * N * N / 15, 17 * N * N * N / 480];
    private static readonly double[] Latitude = [2 * N - 2 * N * N / 3 - 2 * N * N * N, 7 * N * N / 3 - 8 * N * N * N / 5, 56 * N * N * N / 15];

    public GeoPoint Centre { get; }
    private readonly double _north;

    public LocalFrame(GeoPoint centre)
    {
        Centre = centre;
        _north = Project(centre).North;
    }

    public (double X, double Z) ToLocal(GeoPoint p)
    {
        var (east, north) = Project(p);
        return (east, _north - north);
    }

    public GeoPoint FromLocal(double x, double z)
    {
        double xi = (_north - z) / Radius, eta = x / Radius, xi0 = xi, eta0 = eta;
        for (int j = 1; j <= 3; j++)
        {
            xi0 -= Backward[j - 1] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
            eta0 -= Backward[j - 1] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
        }
        double chi = Math.Asin(Math.Sin(xi0) / Math.Cosh(eta0)), lat = chi;
        for (int j = 1; j <= 3; j++) lat += Latitude[j - 1] * Math.Sin(2 * j * chi);
        double lon = Math.Atan2(Math.Sinh(eta0), Math.Cos(xi0));
        return new GeoPoint(lat * 180 / Math.PI, Centre.Lon + lon * 180 / Math.PI);
    }

    private (double East, double North) Project(GeoPoint p)
    {
        double lat = p.Lat * Math.PI / 180, lon = (p.Lon - Centre.Lon) * Math.PI / 180;
        double e = 2 * Math.Sqrt(N) / (1 + N);
        double t = Math.Sinh(Math.Atanh(Math.Sin(lat)) - e * Math.Atanh(e * Math.Sin(lat)));
        double xi = Math.Atan2(t, Math.Cos(lon)), eta = Math.Atanh(Math.Sin(lon) / Math.Sqrt(1 + t * t));
        double north = xi, east = eta;
        for (int j = 1; j <= 3; j++)
        {
            north += Forward[j - 1] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
            east += Forward[j - 1] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
        }
        return (Radius * east, Radius * north);
    }
}

/// <summary>Pixel coordinates of the usual web maps: tiles of 256 pixels, the world is 256·2^zoom wide.</summary>
public static class WebMercator
{
    public const int Tile = 256;

    public static (double X, double Y) Pixel(GeoPoint p, int zoom)
    {
        double size = Tile * Math.Pow(2, zoom), sin = Math.Sin(p.Lat * Math.PI / 180);
        return ((p.Lon + 180) / 360 * size, (0.5 - Math.Log((1 + sin) / (1 - sin)) / (4 * Math.PI)) * size);
    }

    public static GeoPoint Point(double x, double y, int zoom)
    {
        double size = Tile * Math.Pow(2, zoom);
        double lat = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / size))) * 180 / Math.PI;
        return new GeoPoint(lat, x / size * 360 - 180);
    }
}
