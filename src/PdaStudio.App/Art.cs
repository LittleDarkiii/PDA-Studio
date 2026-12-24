using System.Windows;
using System.Windows.Media;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>The program's own drawings: the field mosaic of its mark and the little maps on the choice cards.</summary>
internal static class Art
{
    private static readonly Color Field = Rgb(0x9CCB6B), Teal = Rgb(0x3DD6A8), Sand = Rgb(0xE3B968), Water = Rgb(0x5CB4D6),
        Deep = Rgb(0x2C6B52), Ink = Rgb(0x141A18), Roof = Rgb(0xE07A62), Snow = Rgb(0xE8F0EC);

    private static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    private static SolidColorBrush Fill(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen Line(Color c, double width) => new(Fill(c), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    private static Geometry Path(string data) => Geometry.Parse(data);

    private static DrawingImage Picture(Action<DrawingContext> draw, double width = 100, double height = 60)
    {
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, width, height), 6, 6) };
        using (var c = group.Open())
        {
            c.DrawRectangle(Fill(Ink), null, new Rect(0, 0, width, height));
            draw(c);
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    /// <summary>The parcels of the mark, clockwise from the top left, on a square 40 wide.</summary>
    internal static (Geometry Shape, Color Colour)[] Parcels { get; } =
    [
        (Path("M2,4 Q2,2 4,2 L17,2 L14,17 L2,19 Z"), Teal),
        (Path("M20,2 L36,2 Q38,2 38,4 L38,14 L17,17 Z"), Field),
        (Path("M25,19 L38,17 L38,36 Q38,38 36,38 L22,38 Z"), Deep),
        (Path("M2,22 L22,20 L19,38 L4,38 Q2,38 2,36 Z"), Sand),
    ];

    /// <summary>Four parcels seen from above: the mark of PDA Studio.</summary>
    public static ImageSource Mark { get; } = MarkImage();

    private static DrawingImage MarkImage()
    {
        var group = new DrawingGroup();
        using (var c = group.Open())
            foreach (var (shape, colour) in Parcels) c.DrawGeometry(Fill(colour), null, shape);
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    /// <summary>The ground of a landscape type in cross section, built from the generator's own profile.</summary>
    public static ImageSource Terrain(Landscape landscape)
    {
        var p = Profile.Of(landscape);
        double high = 8 + 40 * Math.Sqrt(p.Relief / 200), waves = 700 / p.Hill * 1.7;
        return Picture(c =>
        {
            for (int layer = 0; layer < 3; layer++)
            {
                var shape = new StreamGeometry();
                using (var g = shape.Open())
                {
                    g.BeginFigure(new Point(0, 60), true, true);
                    for (int x = 0; x <= 100; x += 4)
                    {
                        double t = x / 100.0 * waves * Math.PI * 2 + layer * 2.1 + (int)landscape;
                        double round = (Math.Sin(t) + 0.45 * Math.Sin(t * 2.3 + 1)) / 1.45, sharp = 1 - 2 * Math.Abs(Math.Sin(t / 2));
                        double v = round * (1 - p.Ridges) + sharp * p.Ridges;
                        g.LineTo(new Point(x, 56 - (2 - layer) * 8 - (v + 1) / 2 * high * (1 - layer * 0.22)), true, true);
                    }
                    g.LineTo(new Point(100, 60), true, true);
                }
                c.DrawGeometry(Fill(layer == 0 ? Deep : layer == 1 ? Rgb(0x49915F) : Field), null, shape);
            }
            if (landscape == Landscape.Alpen) c.DrawEllipse(Fill(Snow), null, new Point(82, 10), 4, 4);
            if (landscape == Landscape.Skandinavien) c.DrawEllipse(Fill(Water), null, new Point(56, 55), 18, 4);
        });
    }

    public static ImageSource Waters_(Waters waters) => Picture(c =>
    {
        var river = Path("M-4,44 C18,40 22,16 46,22 S78,48 104,30");
        if (waters is Waters.Fluss or Waters.Flusssystem or Waters.FluesseUndSeen) c.DrawGeometry(null, Line(Water, 6), river);
        if (waters == Waters.Flusssystem) c.DrawGeometry(null, Line(Water, 2.5), Path("M20,-4 C22,10 30,14 34,20 M70,64 C66,52 70,46 66,39 M88,-4 C80,10 86,24 80,36"));
        if (waters == Waters.FluesseUndSeen) { c.DrawGeometry(null, Line(Water, 4), Path("M62,-4 C58,12 70,20 68,38")); c.DrawEllipse(Fill(Water), null, new Point(20, 16), 12, 8); }
        if (waters == Waters.EinSee) c.DrawGeometry(Fill(Water), null, Path("M30,30 C28,14 52,12 66,20 C82,28 76,48 56,46 C40,46 31,42 30,30 Z"));
        if (waters == Waters.Seen) foreach (var (x, y, r) in new[] { (26.0, 20.0, 11.0), (70.0, 38.0, 14.0), (78.0, 12.0, 6.0) }) c.DrawEllipse(Fill(Water), null, new Point(x, y), r, r * 0.65);
        if (waters == Waters.Keine) foreach (var x in new[] { 30, 50, 70 }) c.DrawEllipse(Fill(Rgb(0x37433F)), null, new Point(x, 30), 3, 3);
    });

    public static ImageSource Fields_(Agriculture agriculture) => Picture(c =>
    {
        var (columns, rows) = agriculture switch { Agriculture.Wenig => (6, 4), Agriculture.Normal => (4, 3), _ => (2, 2) };
        Color[] colours = [Field, Sand, Rgb(0x7FB35C), Rgb(0xC9A45F)];
        double w = 100.0 / columns, h = 60.0 / rows;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
            {
                bool wood = agriculture == Agriculture.Wenig && (x * 5 + y * 3) % 4 == 0;
                c.DrawRoundedRectangle(Fill(wood ? Deep : colours[(x + y * 2) % 4]), null, new Rect(x * w + 1.5, y * h + 1.5, w - 3, h - 3), 2, 2);
            }
    });

    private static void House(DrawingContext c, double x, double y, double s)
    {
        c.DrawRectangle(Fill(Snow), null, new Rect(x, y, s, s * 0.7));
        c.DrawGeometry(Fill(Roof), null, Path(FormattableString.Invariant($"M{x - 1.5},{y} L{x + s / 2},{y - s * 0.6} L{x + s + 1.5},{y} Z")));
    }

    public static ImageSource Places(Settlements settlements) => Picture(c =>
    {
        c.DrawGeometry(null, Line(Rgb(0x55625E), 3), Path("M-4,46 C30,40 60,50 104,38"));
        foreach (var (x, y) in new[] { (12.0, 30.0), (24.0, 26.0), (20.0, 52.0) }) House(c, x, y, 8);
        if (settlements == Settlements.Kleinstadt) foreach (var (x, y) in new[] { (52.0, 30.0), (64.0, 26.0), (76.0, 31.0), (58.0, 18.0), (72.0, 17.0) }) House(c, x, y, 9);
        if (settlements == Settlements.Stadt)
        {
            foreach (var (x, h) in new[] { (50.0, 26.0), (61.0, 36.0), (73.0, 22.0), (84.0, 30.0) }) c.DrawRectangle(Fill(Snow), null, new Rect(x, 44 - h, 9, h));
            foreach (var (x, y) in new[] { (44.0, 36.0), (92.0, 30.0) }) House(c, x, y, 7);
        }
    });

    public static ImageSource RoadNet_(RoadNet net) => Picture(c =>
    {
        var road = Line(Rgb(0xC9D3CF), 3);
        var track = Line(Sand, 1.4);
        c.DrawGeometry(null, road, Path("M-4,40 C28,34 58,44 104,28"));
        if (net != RoadNet.Sparsam)
        {
            c.DrawGeometry(null, road, Path("M46,39 C50,24 42,14 50,-4"));
            c.DrawGeometry(null, track, Path("M20,37 L16,58 M74,37 L80,8"));
        }
        if (net == RoadNet.Dicht)
        {
            c.DrawGeometry(null, road, Path("M-4,12 C20,16 34,12 46,19 M45,19 C66,14 84,54 104,52"));
            c.DrawGeometry(null, track, Path("M26,14 L22,37 M62,38 L56,62 M80,8 L104,6"));
        }
        foreach (var x in new[] { 40.0, 52.0 }) House(c, x, 30, 6);
    });

    public static ImageSource Wood(Woodland woodland) => Picture(c =>
    {
        int count = woodland switch { Woodland.Wenig => 4, Woodland.Normal => 10, _ => 22 };
        for (int i = 0; i < count; i++)
        {
            double x = 8 + i * 37 % 86, y = 12 + i * 23 % 40;
            c.DrawEllipse(Fill(i % 2 == 0 ? Deep : Rgb(0x49915F)), null, new Point(x, y), 6.5, 6.5);
        }
    });

    public static ImageSource Yard(Yards yards) => Picture(c =>
    {
        var (w, h) = yards switch { Yards.Kompakt => (40.0, 30.0), Yards.Gross => (58.0, 40.0), _ => (80.0, 52.0) };
        var plot = new Rect(50 - w / 2, 30 - h / 2, w, h);
        c.DrawRoundedRectangle(Fill(Rgb(0x2A3230)), Line(Teal, 1.2), plot, 3, 3);
        House(c, plot.Left + 6, plot.Top + 10, 9);
        c.DrawRectangle(Fill(Sand), null, new Rect(plot.Right - 17, plot.Bottom - 12, 12, 8));
    });

    public static ImageSource MapSize(int size) => Picture(c =>
    {
        double edge = size switch { 2048 => 22, 4096 => 36, _ => 52 };
        var at = new Rect(50 - edge / 2, 30 - edge / 2, edge, edge);
        c.DrawRoundedRectangle(Fill(Color.FromArgb(0x40, Teal.R, Teal.G, Teal.B)), Line(Teal, 1.5), at, 3, 3);
        c.DrawGeometry(null, Line(Color.FromArgb(0x90, Teal.R, Teal.G, Teal.B), 0.8), Path(FormattableString.Invariant($"M50,{at.Top} L50,{at.Bottom} M{at.Left},30 L{at.Right},30")));
    });
}
