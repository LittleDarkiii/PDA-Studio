using PdaStudio.Core;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>Round badges with a simple white pictogram, drawn here so that no foreign icon files are needed.</summary>
public static class PlaceSymbols
{
    private static SKColor ColorOf(PlaceKind kind) => kind switch
    {
        PlaceKind.Farm => new(176, 72, 52),
        PlaceKind.SellPoint => new(214, 143, 20),
        PlaceKind.Production => new(92, 84, 150),
        PlaceKind.Fuel => new(40, 40, 44),
        PlaceKind.Animals => new(128, 88, 50),
        PlaceKind.Dealer => new(40, 110, 160),
        PlaceKind.Supply => new(52, 128, 72),
        PlaceKind.Charging => new(0, 140, 140),
        _ => new(108, 112, 118),
    };

    // pictograms in a square from -10 to 10
    private static string PathOf(PlaceKind kind) => kind switch
    {
        PlaceKind.Farm => "M-8,0 L0,-8 L8,0 L5.5,0 L5.5,7 L1.8,7 L1.8,2 L-1.8,2 L-1.8,7 L-5.5,7 L-5.5,0 Z",
        PlaceKind.SellPoint => "M5.5,-6.5 C-3,-10 -6,-4 -5.6,-2 L-8,-2 L-8,0 L-6,0 L-6,1 L-8,1 L-8,3 L-5.4,3 C-4,8 1,9 5.5,6.5 L4.3,4 C1,6 -1.5,5.5 -2.6,3 L2,3 L2,1 L-3,1 L-3,0 L2,0 L2,-2 L-2.6,-2 C-1.5,-5 1.5,-5.5 4.3,-4 Z",
        PlaceKind.Production => "M-8,7 L-8,-1 L-3,2 L-3,-1 L2,2 L2,-7 L6,-7 L7,7 Z",
        PlaceKind.Fuel => "M-7,7 L-7,-7 L2,-7 L2,7 Z M-5,-5 L-5,-1 L0,-1 L0,-5 Z M3.5,-1 L5,-1 L5,4 L6,4 L6,-3 L3.5,-5.5 L4.8,-6.8 L8,-3.5 L8,6 L3,6 L3,4 L3.5,4 Z",
        PlaceKind.Animals => "M-4.5,3 C-4.5,0 -2,-1 0,-1 C2,-1 4.5,0 4.5,3 C5.5,8 1.5,7 0,6 C-1.5,7 -5.5,8 -4.5,3 Z M-8,-1 A2,2.4 0 1 1 -4,-1 A2,2.4 0 1 1 -8,-1 Z M4,-1 A2,2.4 0 1 1 8,-1 A2,2.4 0 1 1 4,-1 Z M-4.8,-5.5 A2,2.4 0 1 1 -0.8,-5.5 A2,2.4 0 1 1 -4.8,-5.5 Z M0.8,-5.5 A2,2.4 0 1 1 4.8,-5.5 A2,2.4 0 1 1 0.8,-5.5 Z",
        PlaceKind.Dealer => "M-8,5 L-1,-2 C-2,-6 2,-9 6,-7.5 L3,-4.5 L4.5,-3 L7.5,-6 C9,-2 6,2 2,1 L-5,8 Z",
        PlaceKind.Supply => "M-2.5,-8 L2.5,-8 L2.5,-1 L6.5,-1 L0,5 L-6.5,-1 L-2.5,-1 Z M-8,5.5 L-5.5,5.5 L-5.5,6 L5.5,6 L5.5,5.5 L8,5.5 L8,8.5 L-8,8.5 Z",
        PlaceKind.Charging => "M1,-9 L-6,2 L-1,2 L-2,9 L6,-2 L1,-2 Z",
        _ => "M-6,-5 C-6,-9 6,-9 6,-5 L6,6 C6,9 -6,9 -6,6 Z",
    };

    /// <summary>A badge to draw: <paramref name="At"/> may be moved off <paramref name="True"/> to stay readable.</summary>
    public sealed record Badge(PlaceKind Kind, SKPoint True, SKPoint At, Place Place)
    {
        /// <summary>All places shown by this badge; more than one only for storage sharing it.</summary>
        public List<Place> All { get; } = [Place];
    }

    /// <summary>
    /// Every place gets a badge; only storage buildings standing close together share one. A badge that would cover
    /// another moves aside by at most one badge width, and stays put if there is no room.
    /// </summary>
    public static List<Badge> Layout(IReadOnlyList<Place> places, float radius, Func<float, float, SKPoint> p)
    {
        var badges = new List<Badge>();
        // important kinds first, so that they keep their exact position
        foreach (var place in places.OrderBy(x => x.Kinds[0]))
        {
            var kind = place.Kinds[0];
            var true_ = p(place.Position.X, place.Position.Y);
            if (kind == PlaceKind.Storage && badges.FirstOrDefault(b => b.Kind == kind && SKPoint.Distance(b.True, true_) < radius * 3) is { } shared)
            {
                shared.All.Add(place);
                continue;
            }

            var at = true_;
            bool Free(SKPoint c) => badges.All(b => SKPoint.Distance(b.At, c) >= radius * 1.8f);
            if (!Free(at))
                for (int i = 0; i < 8; i++)
                {
                    float angle = i * MathF.PI / 4;
                    var c = new SKPoint(true_.X + MathF.Cos(angle) * radius * 2, true_.Y + MathF.Sin(angle) * radius * 2);
                    if (Free(c)) { at = c; break; }
                }
            badges.Add(new Badge(kind, true_, at, place));
        }
        return badges;
    }

    /// <summary>One symbol on its own, as it looks on the map.</summary>
    public static byte[] Preview(CustomIcon icon, int pixels)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(pixels, pixels, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            float radius = pixels / 2.6f / Math.Max(1, icon.Scale);
            using var fill = new SKPaint { IsAntialias = true };
            using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = radius / 6, Color = SKColors.White };
            DrawOwn(canvas, icon, new SKPoint(pixels / 2f, pixels / 2f), radius, fill, rim);
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static void DrawOwn(SKCanvas canvas, CustomIcon custom, SKPoint at, float radius, SKPaint fill, SKPaint rim)
    {
        using var image = SKImage.FromEncodedData(custom.Png);
        if (image is null) return;
        float r = radius * custom.Scale;
        if (custom.Color is { } color)
        {
            fill.Color = new SKColor(0, 0, 0, 80);
            canvas.DrawCircle(at.X + r * 0.12f, at.Y + r * 0.18f, r * 1.05f, fill);
            fill.Color = MapStyle.Color(color);
            canvas.DrawCircle(at, r, fill);
            canvas.DrawCircle(at, r, rim);
        }
        // inside a badge the picture's corners stay within the circle; alone it takes the badge's place
        float box = custom.Color is null ? r * 2.3f : r * 1.35f;
        float scale = box / Math.Max(image.Width, image.Height);
        float w = image.Width * scale, h = image.Height * scale;
        using var paint = new SKPaint { IsAntialias = true };
        using var white = custom.White ? SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) : null;
        paint.ColorFilter = white;
        canvas.DrawImage(image, new SKRect(at.X - w / 2, at.Y - h / 2, at.X + w / 2, at.Y + h / 2),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    public static float Radius(int px, float size) => Math.Max(7, px / 140f) * size;

    public static void Draw(SKCanvas canvas, IReadOnlyList<Place> places, int px, Func<float, float, SKPoint> p, float size = 1,
        Func<Place, CustomIcon?>? own = null)
    {
        float radius = Radius(px, size);
        using var fill = new SKPaint { IsAntialias = true };
        using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = radius / 6, Color = SKColors.White };
        using var icon = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var leader = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = radius / 5, Color = new SKColor(40, 40, 40) };
        var badges = Layout(places, radius, p);

        foreach (var badge in badges.Where(b => b.At != b.True))
        {
            canvas.DrawLine(badge.True, badge.At, leader);
            fill.Color = leader.Color;
            canvas.DrawCircle(badge.True, radius / 4, fill);
        }

        foreach (var badge in Enumerable.Reverse(badges))     // important ones on top
        {
            var at = badge.At;
            if (own?.Invoke(badge.Place) is { } custom)
            {
                DrawOwn(canvas, custom, at, radius, fill, rim);
                continue;
            }
            fill.Color = new SKColor(0, 0, 0, 80);
            canvas.DrawCircle(at.X + radius * 0.12f, at.Y + radius * 0.18f, radius * 1.05f, fill);
            fill.Color = ColorOf(badge.Kind);
            canvas.DrawCircle(at, radius, fill);
            canvas.DrawCircle(at, radius, rim);

            using var path = SKPath.ParseSvgPathData(PathOf(badge.Kind));
            path.FillType = SKPathFillType.EvenOdd;
            canvas.Save();
            canvas.Translate(at.X, at.Y);
            canvas.Scale(radius * 0.068f);
            canvas.DrawPath(path, icon);
            canvas.Restore();
        }
    }
}
