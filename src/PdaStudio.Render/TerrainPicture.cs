using PdaStudio.Text;
using System.Numerics;
using PdaStudio.Analysis;
using PdaStudio.Core;
using SkiaSharp;

namespace PdaStudio.Render;

public enum TerrainMode { Height, Slope, Position }
public enum TerrainScale { Landscape, Grey, BlueRed }

/// <param name="Contour">Metres between contour lines; 0 for none, null to choose one.</param>
public sealed record TerrainOptions(TerrainMode Mode = TerrainMode.Height, TerrainScale Scale = TerrainScale.Landscape,
    float? Contour = null, bool Shade = true, int Size = 1024);

public sealed record LegendEntry(SKColor Color, string Text);

/// <param name="Legend">From the top of the scale downwards.</param>
/// <param name="ContourStep">0 if no lines were drawn.</param>
public sealed record TerrainView(byte[] Png, IReadOnlyList<LegendEntry> Legend, float ContourStep);

/// <summary>Pictures of a height model: heights, slopes, valleys and ridges, with contour lines.</summary>
public static class TerrainPicture
{
    /// <summary>Upper limits of the slope classes in percent; the last class is everything steeper.</summary>
    public static readonly float[] SlopeLimits = [3, 8, 15, 25];
    private static readonly SKColor[] SlopeColors = [new(0x4E, 0x8F, 0x5A), new(0xA9, 0xBE, 0x5C), new(0xE3, 0xC2, 0x55), new(0xDD, 0x85, 0x41), new(0xB4, 0x43, 0x3B)];
    private const float Neighbourhood = 100;    // metres, for valleys and ridges

    private static SKColor[] Stops(TerrainScale scale) => scale switch
    {
        TerrainScale.Grey => [new(0x20, 0x20, 0x20), new(0xF0, 0xF0, 0xF0)],
        TerrainScale.BlueRed => [new(0x2C, 0x5A, 0xA0), new(0x6F, 0xB7, 0xC9), new(0xE8, 0xE4, 0xC0), new(0xE0, 0x8E, 0x48), new(0xA8, 0x32, 0x32)],
        _ => [new(0x3F, 0x7D, 0x55), new(0x8C, 0xAE, 0x5E), new(0xD9, 0xC9, 0x7A), new(0xA9, 0x7B, 0x4F), new(0xF2, 0xEF, 0xEA)],
    };

    private static SKColor Blend(SKColor[] stops, float t)
    {
        t = Math.Clamp(t, 0, 1) * (stops.Length - 1);
        int i = Math.Min((int)t, stops.Length - 2);
        float f = t - i;
        SKColor a = stops[i], b = stops[i + 1];
        return new SKColor((byte)(a.Red + (b.Red - a.Red) * f), (byte)(a.Green + (b.Green - a.Green) * f), (byte)(a.Blue + (b.Blue - a.Blue) * f));
    }

    public static TerrainView Draw(Terrain terrain, TerrainOptions options)
    {
        int n = options.Size;
        float pixel = terrain.Size / n, half = terrain.Size / 2;
        float World(int i) => (i + 0.5f) * pixel - half;
        var height = new float[n * n];
        Parallel.For(0, n, y => { for (int x = 0; x < n; x++) height[y * n + x] = terrain.At(World(x), World(y)); });
        float low = terrain.Heights.Min(), high = terrain.Heights.Max(), range = Math.Max(high - low, 0.001f);
        float step = Math.Max(pixel, TerrainAnalysis.Spacing(terrain));

        var colors = new SKColor[n * n];
        var legend = new List<LegendEntry>();
        var stops = Stops(options.Scale);
        if (options.Mode == TerrainMode.Slope)
        {
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float slope = TerrainAnalysis.Slope(terrain, World(x), World(y), step);
                    int k = 0;
                    while (k < SlopeLimits.Length && slope >= SlopeLimits[k]) k++;
                    colors[y * n + x] = SlopeColors[k];
                }
            });
            legend.Add(new(SlopeColors[^1], L.F($"über {SlopeLimits[^1]:0} %")));
            for (int k = SlopeLimits.Length - 1; k >= 0; k--)
                legend.Add(new(SlopeColors[k], L.F($"{(k == 0 ? 0 : SlopeLimits[k - 1]):0} bis {SlopeLimits[k]:0} %")));
        }
        else if (options.Mode == TerrainMode.Position)
        {
            var above = AboveSurroundings(height, n, (int)Math.Max(1, Neighbourhood / pixel));
            float most = Math.Max(1, above.Select(Math.Abs).Order().ElementAt((int)(above.Length * 0.98)));
            var diverging = Stops(TerrainScale.BlueRed);
            for (int i = 0; i < colors.Length; i++) colors[i] = Blend(diverging, 0.5f + above[i] / most / 2);
            foreach (var (t, text) in new[] { (1f, L.T("Kuppe")), (0.75f, L.T("leicht erhöht")), (0.5f, L.T("wie die Umgebung")), (0.25f, L.T("leicht vertieft")), (0f, L.T("Senke oder Tal")) })
                legend.Add(new(Blend(diverging, t), t is 1 or 0 ? L.F($"{text} ({(t == 1 ? "+" : "−")}{most:0.0} m und mehr)") : text));
        }
        else
        {
            for (int i = 0; i < colors.Length; i++) colors[i] = Blend(stops, (height[i] - low) / range);
            for (int k = 4; k >= 0; k--) legend.Add(new(Blend(stops, k / 4f), $"{low + range * k / 4:0.0} m"));
        }

        if (options.Shade)
        {
            var light = Vector3.Normalize(new Vector3(-1, 1.4f, -1));    // from the north-west
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = height[y * n + Math.Min(x + 1, n - 1)] - height[y * n + Math.Max(x - 1, 0)];
                    float dz = height[Math.Min(y + 1, n - 1) * n + x] - height[Math.Max(y - 1, 0) * n + x];
                    var normal = Vector3.Normalize(new Vector3(-dx * 2.5f, 2 * pixel, -dz * 2.5f));
                    float f = 1 + (Vector3.Dot(normal, light) - light.Y) * 0.7f;
                    var c = colors[y * n + x];
                    colors[y * n + x] = new SKColor((byte)Math.Clamp(c.Red * f, 0, 255), (byte)Math.Clamp(c.Green * f, 0, 255), (byte)Math.Clamp(c.Blue * f, 0, 255));
                }
            });
        }

        using var bitmap = new SKBitmap(n, n, SKColorType.Bgra8888, SKAlphaType.Opaque);
        bitmap.Pixels = colors;
        float contour = options.Contour ?? TerrainAnalysis.ContourStep(high - low);
        using (var canvas = new SKCanvas(bitmap))
        {
            if (contour > 0 && high - low > contour / 10) DrawContours(canvas, height, n, contour, low, high);
            else contour = 0;
            foreach (var highest in new[] { true, false }) Mark(canvas, terrain, highest, n);
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        return new TerrainView(png.ToArray(), legend, contour);
    }

    /// <summary>How far every value lies above (or below) the mean of the square around it.</summary>
    private static float[] AboveSurroundings(float[] height, int n, int radius)
    {
        var sums = new double[(n + 1) * (n + 1)];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                sums[(y + 1) * (n + 1) + x + 1] = height[y * n + x] + sums[y * (n + 1) + x + 1] + sums[(y + 1) * (n + 1) + x] - sums[y * (n + 1) + x];
        var above = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int x0 = Math.Max(0, x - radius), x1 = Math.Min(n, x + radius + 1), y0 = Math.Max(0, y - radius), y1 = Math.Min(n, y + radius + 1);
                double sum = sums[y1 * (n + 1) + x1] - sums[y0 * (n + 1) + x1] - sums[y1 * (n + 1) + x0] + sums[y0 * (n + 1) + x0];
                above[y * n + x] = (float)(height[y * n + x] - sum / ((x1 - x0) * (y1 - y0)));
            }
        return above;
    }

    private static void DrawContours(SKCanvas canvas, float[] height, int n, float step, float low, float high)
    {
        using var thin = new SKPaint { Color = new SKColor(20, 20, 20, 110), StrokeWidth = 1, Style = SKPaintStyle.Stroke, IsAntialias = true };
        using var thick = new SKPaint { Color = new SKColor(20, 20, 20, 190), StrokeWidth = 1.8f, Style = SKPaintStyle.Stroke, IsAntialias = true };
        Span<SKPoint> cut = stackalloc SKPoint[4];     // outside the loops: stack memory is only freed on return
        for (int k = (int)MathF.Ceiling(low / step); k * step < high; k++)
        {
            float level = k * step;
            using var path = new SKPathBuilder();
            for (int y = 0; y < n - 1; y++)
                for (int x = 0; x < n - 1; x++)
                {
                    float a = height[y * n + x], b = height[y * n + x + 1], c = height[(y + 1) * n + x + 1], d = height[(y + 1) * n + x];
                    int cuts = 0;
                    if (a > level != b > level) cut[cuts++] = new(x + 0.5f + (level - a) / (b - a), y + 0.5f);
                    if (b > level != c > level) cut[cuts++] = new(x + 1.5f, y + 0.5f + (level - b) / (c - b));
                    if (d > level != c > level) cut[cuts++] = new(x + 0.5f + (level - d) / (c - d), y + 1.5f);
                    if (a > level != d > level) cut[cuts++] = new(x + 0.5f, y + 0.5f + (level - a) / (d - a));
                    for (int i = 0; i + 1 < cuts; i += 2) { path.MoveTo(cut[i]); path.LineTo(cut[i + 1]); }
                }
            using var lines = path.Detach();
            canvas.DrawPath(lines, k % 5 == 0 ? thick : thin);
        }
    }

    /// <summary>A small triangle with the height at the highest and lowest spot.</summary>
    private static void Mark(SKCanvas canvas, Terrain terrain, bool highest, int n)
    {
        var (at, height) = TerrainAnalysis.Extreme(terrain, highest);
        float s = n / 110f;
        float x = Math.Clamp((at.X / terrain.Size + 0.5f) * n, s, n - s), y = Math.Clamp((at.Y / terrain.Size + 0.5f) * n, s, n - s);
        float tip = highest ? -s : s;
        using var shape = new SKPathBuilder();
        shape.MoveTo(x, y + tip);
        shape.LineTo(x - s, y - tip);
        shape.LineTo(x + s, y - tip);
        shape.Close();
        using var triangle = shape.Detach();
        using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var edge = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f };
        canvas.DrawPath(triangle, edge);
        canvas.DrawPath(triangle, fill);
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), n / 55f);
        string text = $"{height:0.0} m";
        float width = font.MeasureText(text);
        float left = x + s * 1.5f + width > n ? x - s * 1.5f - width : x + s * 1.5f;
        float baseline = Math.Clamp(y + font.Size / 3, font.Size, n - 4);
        using var halo = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        canvas.DrawText(text, left, baseline, font, halo);
        canvas.DrawText(text, left, baseline, font, ink);
    }
}
