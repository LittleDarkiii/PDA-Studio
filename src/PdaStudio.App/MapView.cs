using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdaStudio.Geo;

namespace PdaStudio.App;

public enum ClickMode { Move, Look, Profile }

/// <summary>A web map to drag and zoom, with the frame of the chosen area on it. A click puts the frame there.</summary>
public sealed class MapView : FrameworkElement
{
    private const int MinZoom = 3, MaxZoom = 19, Kept = 300;
    private readonly Dictionary<(int Z, int X, int Y), BitmapSource> _tiles = [];
    private readonly Queue<(int, int, int)> _order = new();
    private readonly HashSet<(int, int, int)> _loading = [], _failed = [];
    private HashSet<(int, int, int)> _visible = [];
    private Point? _down, _last;
    private bool _dragged;

    // the loaded data is drawn once in pixels of zoom 16 around the area, then only moved and scaled
    private const int Base = 16;
    private readonly Dictionary<GeoLayer, Geometry> _shapes = [];
    private readonly HashSet<GeoLayer> _hidden = [];
    private GeoData? _data;
    private GeoPoint _origin;
    private LocalFeature? _selected;
    private Geometry? _selectedShape;

    public GeoData? Data
    {
        get => _data;
        set
        {
            _data = value;
            _shapes.Clear();
            Selected = null;
            if (value is not null)
            {
                _origin = value.Area.Centre;
                foreach (var layer in value.Features.GroupBy(f => f.Layer))
                    _shapes[layer.Key] = Shape(layer, layer.Key.IsArea());
            }
            InvalidateVisual();
        }
    }

    public LocalFeature? Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            _selectedShape = value is null ? null : Shape([value], value.Layer.IsArea());
            InvalidateVisual();
        }
    }

    public void SetVisible(GeoLayer layer, bool visible)
    {
        if (visible) _hidden.Remove(layer); else _hidden.Add(layer);
        InvalidateVisual();
    }

    public bool IsVisible(GeoLayer layer) => !_hidden.Contains(layer);

    /// <summary>What a click does once something is loaded.</summary>
    public ClickMode Mode { get; set; }

    private ImageSource? _relief;
    private GeoPoint[] _reliefCorners = [];
    private (GeoPoint Point, string Text)[] _marks = [];
    private IReadOnlyList<GeoPoint> _profile = [];

    /// <summary>A picture of the ground, laid over the square with these corners (NW, NE, SE, SW).</summary>
    public void SetRelief(ImageSource? picture, GeoPoint[] corners, (GeoPoint, string)[] marks)
    {
        (_relief, _reliefCorners, _marks) = (picture, corners, marks);
        InvalidateVisual();
    }

    public IReadOnlyList<GeoPoint> Profile
    {
        get => _profile;
        set { _profile = value; InvalidateVisual(); }
    }

    private void DrawRelief(DrawingContext dc)
    {
        if (_relief is null) return;
        Point nw = ScreenOf(_reliefCorners[0]), ne = ScreenOf(_reliefCorners[1]), sw = ScreenOf(_reliefCorners[3]);
        dc.PushTransform(new MatrixTransform(ne.X - nw.X, ne.Y - nw.Y, sw.X - nw.X, sw.Y - nw.Y, nw.X, nw.Y));
        dc.PushOpacity(0.72);
        dc.DrawImage(_relief, new Rect(0, 0, 1, 1));
        dc.Pop();
        dc.Pop();
    }

    private void DrawMarks(DrawingContext dc)
    {
        var white = new Pen(Brushes.White, 6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var dark = new Pen(new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)), 3) { LineJoin = PenLineJoin.Round };
        var spots = _profile.Select(ScreenOf).ToArray();
        for (int i = 1; i < spots.Length; i++) dc.DrawLine(white, spots[i - 1], spots[i]);
        for (int i = 1; i < spots.Length; i++) dc.DrawLine(dark, spots[i - 1], spots[i]);
        foreach (var spot in spots) dc.DrawEllipse(Brushes.White, dark, spot, 4, 4);
        if (_relief is null) return;
        foreach (var (point, text) in _marks)
        {
            var at = ScreenOf(point);
            var label = new FormattedText(text, CultureInfo.GetCultureInfo("de-DE"), FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0x10, 0x15, 0x14)), null, new Rect(at.X + 7, at.Y - 10, label.Width + 10, label.Height + 4), 4, 4);
            dc.DrawText(label, new Point(at.X + 12, at.Y - 8));
            dc.DrawEllipse(Brushes.White, dark, at, 4, 4);
        }
    }

    /// <summary>A click while inspecting: the spot and how far a way may be from it, in metres.</summary>
    public event Action<GeoPoint, double>? Looked;

    private Geometry Shape(IEnumerable<LocalFeature> features, bool area)
    {
        var (ox, oy) = WebMercator.Pixel(_origin, Base);
        Point At(GeoPoint p)
        {
            var (x, y) = WebMercator.Pixel(p, Base);
            return new Point(x - ox, y - oy);
        }
        var shape = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var g = shape.Open())
            foreach (var feature in features)
                foreach (var part in feature.Source.Parts)
                {
                    g.BeginFigure(At(part[0]), area, area);
                    g.PolyLineTo(part.Skip(1).Select(At).ToArray(), true, true);
                }
        shape.Freeze();
        return shape;
    }

    /// <summary>Colour and width in screen pixels of a layer.</summary>
    public static (Color Colour, double Width) Look(GeoLayer layer) => layer switch
    {
        GeoLayer.MainRoad => (Color.FromRgb(0xD9, 0x3A, 0x2B), 5), GeoLayer.SideRoad => (Color.FromRgb(0xE8, 0x7D, 0x1E), 4),
        GeoLayer.VillageRoad => (Color.FromRgb(0x2B, 0x2F, 0x38), 3), GeoLayer.Driveway => (Color.FromRgb(0x6B, 0x70, 0x7C), 1.5),
        GeoLayer.Track => (Color.FromRgb(0x8A, 0x4B, 0x14), 2.5), GeoLayer.ForestTrack => (Color.FromRgb(0x14, 0x5A, 0x32), 2.5),
        GeoLayer.Footway => (Color.FromRgb(0xB0, 0x2A, 0x8F), 1.2), GeoLayer.River => (Color.FromRgb(0x14, 0x5C, 0xC8), 4),
        GeoLayer.Stream => (Color.FromRgb(0x1E, 0x90, 0xD8), 2), GeoLayer.Boundary => (Color.FromRgb(0x7A, 0x1F, 0xA2), 2),
        GeoLayer.Building => (Color.FromRgb(0xC2, 0x18, 0x5B), 1), GeoLayer.WaterArea => (Color.FromRgb(0x1E, 0x88, 0xE5), 1),
        GeoLayer.Forest => (Color.FromRgb(0x1B, 0x7A, 0x3A), 1), GeoLayer.Meadow => (Color.FromRgb(0x7C, 0xB3, 0x42), 1),
        GeoLayer.Farmland => (Color.FromRgb(0xC9, 0xA2, 0x27), 1), GeoLayer.Residential => (Color.FromRgb(0x8D, 0x6E, 0x63), 1),
        GeoLayer.Industrial => (Color.FromRgb(0x7E, 0x57, 0xC2), 1), GeoLayer.Commercial => (Color.FromRgb(0xEC, 0x40, 0x7A), 1),
        _ => (Color.FromRgb(0x78, 0x90, 0x9C), 1),
    };

    private void DrawData(DrawingContext dc)
    {
        if (_data is null) return;
        double scale = Math.Pow(2, Zoom - Base);
        var at = ScreenOf(_origin);
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, at.X, at.Y));
        Pen Stroke(Color colour, double width) => new(new SolidColorBrush(colour), width / scale)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        foreach (var layer in Enum.GetValues<GeoLayer>())
        {
            // houses are dots from far away and cost much time
            if (_hidden.Contains(layer) || !_shapes.TryGetValue(layer, out var shape) || layer == GeoLayer.Building && Zoom < 14) continue;
            var (colour, width) = Look(layer);
            var pen = Stroke(colour, width);
            if (layer == GeoLayer.Boundary) pen.DashStyle = DashStyles.Dash;
            var fill = layer.IsArea() ? new SolidColorBrush(Color.FromArgb(layer == GeoLayer.Building ? (byte)0xB0 : (byte)0x55, colour.R, colour.G, colour.B)) : null;
            dc.DrawGeometry(fill, pen, shape);
        }
        if (_selected is not null && _selectedShape is not null)
        {
            dc.DrawGeometry(null, Stroke(Colors.White, 9), _selectedShape);
            dc.DrawGeometry(null, Stroke(Color.FromRgb(0xFF, 0x00, 0xC8), 4), _selectedShape);
        }
        dc.Pop();
    }

    public OsmServices? Services { get; set; }
    /// <summary>Tiles still on their way.</summary>
    public int Pending => _loading.Count;
    public GeoPoint Centre { get; private set; } = new(51.2, 10.4);      // Germany as a whole
    public int Zoom { get; private set; } = 6;
    public MapArea? Area { get; private set; }

    /// <summary>A click on the map, not a drag.</summary>
    public event Action<GeoPoint>? Picked;
    /// <summary>Empty when tiles arrive again.</summary>
    public event Action<string>? Trouble;

    public MapView() { ClipToBounds = true; Focusable = true; Cursor = Cursors.Hand; }

    public void Show(GeoPoint centre, int zoom)
    {
        (Centre, Zoom) = (centre, Math.Clamp(zoom, MinZoom, MaxZoom));
        _failed.Clear();
        InvalidateVisual();
    }

    public void SetArea(MapArea? area) { Area = area; InvalidateVisual(); }

    /// <summary>Puts the area in the middle, at the closest zoom that shows all of it.</summary>
    public void FitArea()
    {
        if (Area is not { } area) return;
        double room = Math.Max(200, Math.Min(ActualWidth, ActualHeight) * 0.8);
        int zoom = MaxZoom - 1;
        var corners = area.Corners(area.TerrainSize);
        while (zoom > MinZoom && WebMercator.Pixel(corners[1], zoom).X - WebMercator.Pixel(corners[0], zoom).X > room) zoom--;
        Show(area.Centre, zoom);
    }

    public void ZoomBy(int steps, Point? at = null)
    {
        int zoom = Math.Clamp(Zoom + steps, MinZoom, MaxZoom);
        if (zoom == Zoom) return;
        // what is under the pointer stays there
        var anchor = at ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var (x, y) = WebMercator.Pixel(PointAt(anchor), zoom);
        Show(WebMercator.Point(x - (anchor.X - ActualWidth / 2), y - (anchor.Y - ActualHeight / 2), zoom), zoom);
    }

    public GeoPoint PointAt(Point screen)
    {
        var (x, y) = WebMercator.Pixel(Centre, Zoom);
        return WebMercator.Point(x + screen.X - ActualWidth / 2, y + screen.Y - ActualHeight / 2, Zoom);
    }

    private Point ScreenOf(GeoPoint p)
    {
        var (cx, cy) = WebMercator.Pixel(Centre, Zoom);
        var (x, y) = WebMercator.Pixel(p, Zoom);
        return new Point(x - cx + ActualWidth / 2, y - cy + ActualHeight / 2);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x22, 0x20)), null, new Rect(RenderSize));
        var (cx, cy) = WebMercator.Pixel(Centre, Zoom);
        double left = Math.Round(cx - ActualWidth / 2), top = Math.Round(cy - ActualHeight / 2);
        int count = 1 << Zoom;
        var visible = new HashSet<(int, int, int)>();
        var missing = new List<(int, int, int)>();
        for (int y = (int)Math.Floor(top / 256); y * 256 < top + ActualHeight; y++)
            for (int x = (int)Math.Floor(left / 256); x * 256 < left + ActualWidth; x++)
            {
                if (y < 0 || y >= count) continue;
                var key = (Zoom, ((x % count) + count) % count, y);
                visible.Add(key);
                if (_tiles.TryGetValue(key, out var bitmap)) dc.DrawImage(bitmap, new Rect(x * 256 - left, y * 256 - top, 256, 256));
                else missing.Add(key);
            }
        _visible = visible;          // before anything is loaded: a tile asks whether it is still wanted
        foreach (var key in missing) _ = Load(key);

        DrawRelief(dc);
        DrawData(dc);
        DrawMarks(dc);
        if (Area is not { } area) return;
        void Frame(int size, Pen pen, Brush? fill)
        {
            var shape = new StreamGeometry();
            var corners = area.Corners(size).Select(ScreenOf).ToArray();
            using (var g = shape.Open())
            {
                g.BeginFigure(corners[0], true, true);
                g.PolyLineTo(corners[1..], true, true);
            }
            dc.DrawGeometry(fill, pen, shape);
        }
        var green = Color.FromRgb(0x0E, 0x9F, 0x6E);
        if (area.TerrainSize != area.Size)
            Frame(area.TerrainSize, new Pen(new SolidColorBrush(Color.FromRgb(0x33, 0x44, 0x40)), 1.5) { DashStyle = DashStyles.Dash }, null);
        Frame(area.Size, new Pen(new SolidColorBrush(green), 3), new SolidColorBrush(Color.FromArgb(0x26, green.R, green.G, green.B)));
        dc.DrawEllipse(new SolidColorBrush(green), new Pen(Brushes.White, 2), ScreenOf(area.Centre), 5, 5);
    }

    private async Task Load((int Z, int X, int Y) key)
    {
        if (Services is not { } services || _failed.Contains(key) || !_loading.Add(key)) return;
        try
        {
            if (await services.Tile(key.Z, key.X, key.Y, () => _visible.Contains(key)) is not { } data)
            {
                // skipped while out of sight; if it came back into view meanwhile, the next picture asks again
                if (_visible.Contains(key)) Dispatcher.BeginInvoke(InvalidateVisual);
                return;
            }
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(data);
            bitmap.EndInit();
            bitmap.Freeze();
            _tiles[key] = bitmap;
            _order.Enqueue(key);
            while (_order.Count > Kept) _tiles.Remove(_order.Dequeue());
            Trouble?.Invoke("");
            InvalidateVisual();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException or NotSupportedException or UnauthorizedAccessException)
        {
            // not asked again until the map is moved to another zoom or place by hand
            _failed.Add(key);
            Trouble?.Invoke(e is HttpRequestException { StatusCode: not null } ? e.Message
                : "Die Karte kann nicht geladen werden. Besteht eine Internetverbindung?");
        }
        finally { _loading.Remove(key); }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); InvalidateVisual(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomBy(Math.Sign(e.Delta), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _down = _last = e.GetPosition(this);
        _dragged = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_down is not { } down || _last is not { } last) return;
        var now = e.GetPosition(this);
        _dragged |= (now - down).Length > 4;
        if (!_dragged) return;
        var (x, y) = WebMercator.Pixel(Centre, Zoom);
        Centre = WebMercator.Point(x - (now.X - last.X), y - (now.Y - last.Y), Zoom);
        _last = now;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool click = _down is not null && !_dragged;
        _down = _last = null;
        ReleaseMouseCapture();
        if (!click || PointAt(e.GetPosition(this)) is not { Valid: true } p) return;
        if (Mode != ClickMode.Move) Looked?.Invoke(p, 7 * 156543.03 * Math.Cos(p.Lat * Math.PI / 180) / Math.Pow(2, Zoom));
        else Picked?.Invoke(p);
    }
}
