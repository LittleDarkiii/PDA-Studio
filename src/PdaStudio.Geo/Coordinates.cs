using System.Globalization;
using System.Text.RegularExpressions;

namespace PdaStudio.Geo;

/// <summary>A place on the earth, WGS84, in degrees.</summary>
public readonly record struct GeoPoint(double Lat, double Lon)
{
    public bool Valid => Lat is >= -85 and <= 85 && Lon is >= -180 and <= 180;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Lat:0.000000}, {Lon:0.000000}");

    private const string Number = @"-?\d{1,3}(?:[.,]\d+)?";

    /// <summary>
    /// Coordinates as people paste them: decimal degrees, degrees-minutes-seconds, or a Google Maps link
    /// (only the numbers in the text are read, nothing is fetched). Null if the text is something else.
    /// </summary>
    public static GeoPoint? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();

        if (text.Contains("://"))
        {
            var link = Regex.Match(text, @"!3d(-?\d+\.\d+)!4d(-?\d+\.\d+)");          // the marked place first
            if (!link.Success) link = Regex.Match(text, @"(?:@|[?&](?:q|query|ll)=)(-?\d+\.\d+)(?:,|%2C)(-?\d+\.\d+)");
            return link.Success ? Checked(Value(link.Groups[1].Value), Value(link.Groups[2].Value)) : null;
        }

        // 48°08'13.8"N 11°34'34.0"E
        var parts = Regex.Matches(text, @"(\d{1,3})\s*°\s*(\d{1,2})\s*['′]\s*(\d{1,2}(?:[.,]\d+)?)\s*(?:""|″|'')\s*([NSEOW])", RegexOptions.IgnoreCase);
        if (parts.Count == 2)
        {
            double Degrees(Match m) => (Value(m.Groups[1].Value) + Value(m.Groups[2].Value) / 60 + Value(m.Groups[3].Value) / 3600)
                                       * (m.Groups[4].Value.ToUpperInvariant() is "S" or "W" ? -1 : 1);
            bool latFirst = parts[0].Groups[4].Value.ToUpperInvariant() is "N" or "S";
            return Checked(Degrees(parts[latFirst ? 0 : 1]), Degrees(parts[latFirst ? 1 : 0]));
        }

        // "48.1, 11.5", "48,1 11,5", "48,1; 11,5", with or without N/E
        var pair = Regex.Match(text, $@"^\s*(?:([NS])\s*)?({Number})\s*°?\s*([NS])?\s*(?:[,;/]\s+|[;/]|\s+|(?<=\.\d+),)\s*(?:([EOW])\s*)?({Number})\s*°?\s*([EOW])?\s*$",
            RegexOptions.IgnoreCase);
        if (!pair.Success) return null;
        double lat = Value(pair.Groups[2].Value), lon = Value(pair.Groups[5].Value);
        if ($"{pair.Groups[1].Value}{pair.Groups[3].Value}".Equals("S", StringComparison.OrdinalIgnoreCase)) lat = -lat;
        if ($"{pair.Groups[4].Value}{pair.Groups[6].Value}".Equals("W", StringComparison.OrdinalIgnoreCase)) lon = -lon;
        return Checked(lat, lon);
    }

    private static double Value(string s) => double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);

    private static GeoPoint? Checked(double lat, double lon) => new GeoPoint(lat, lon) is { Valid: true } p ? p : null;
}
