using PdaStudio.Text;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PdaStudio.Geo;

namespace PdaStudio.App;

/// <summary>"Real World": finding a place on the earth and choosing the piece of it a map is to show.</summary>
public partial class MainWindow
{
    private OsmServices? _osm;
    private MapArea? _area;
    private bool _realBusy;

    private string AreaFile => Path.Combine(_home, "realworld.json");

    /// <summary>Set up when the page is first opened: nothing goes out to the net before that.</summary>
    private void ShowRealWorld()
    {
        if (_osm is not null) return;
        _osm = new OsmServices(Path.Combine(_home, "Geodaten"),
            typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1");
        RealMap.Services = _osm;
        _download = new OsmDownload(Path.Combine(_home, "Geodaten"),
            typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1");
        RealMap.Picked += point => UseArea(point, null);
        RealMap.Looked += OnRealLooked;
        _dem = new CopernicusDem(Path.Combine(_home, "Geodaten"),
            typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1");
        _dgm = new Dgm1(Path.Combine(_home, "Geodaten"),
            typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1");
        RealMap.Trouble += text =>
        {
            RealTrouble.Text = text;
            RealTroubleBox.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        };
        if (MapArea.Load(AreaFile) is not { } kept) return;
        _area = kept;
        if (kept.Size is 2048) RealSize2.IsChecked = true;
        else if (kept.Size is 4096) RealSize4.IsChecked = true;
        else if (kept.Size is 8192) RealSize8.IsChecked = true;
        else
        {
            RealSizeFree.IsChecked = true;
            RealFree.Text = (kept.Size / 1000.0).ToString("0.###", L.Culture);
        }
        ShowArea();
        Dispatcher.BeginInvoke(RealMap.FitArea, System.Windows.Threading.DispatcherPriority.Loaded);
        // what was loaded before is shown again without asking any server
        if (_download.Has(kept)) _ = LoadData(fresh: false);
        _ = ReopenHeights(kept);
    }

    private int? ChosenSize()
    {
        if (RealSize2.IsChecked == true) return 2048;
        if (RealSize4.IsChecked == true) return 4096;
        if (RealSize8.IsChecked == true) return 8192;
        return double.TryParse(RealFree.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var km)
               && km * 1000 is >= MapArea.Smallest - 0.5 and <= MapArea.Largest + 0.5
            ? (int)Math.Round(km * 1000) : null;
    }

    private void UseArea(GeoPoint centre, string? name)
    {
        _area = new MapArea(centre, ChosenSize() ?? _area?.Size ?? 2048, name);
        ShowArea();
        SaveArea();
    }

    private void SaveArea()
    {
        try { _area?.Save(AreaFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status.Text = L.T("Die Auswahl ließ sich nicht merken: ") + e.Message; }
    }

    private void ShowArea()
    {
        RealMap.SetArea(_area);
        RealInfo.Visibility = RealDataCard.Visibility = _area is null ? Visibility.Collapsed : Visibility.Visible;
        RealHeightCard.Visibility = RealInfo.Visibility;
        if (_area is not null) { ShowDataState(); ShowHeightState(); }
        if (_area is not { } a) return;
        var german = L.Culture;
        string Km(int metres) => (metres / 1000.0).ToString("0.###", german);
        var corners = a.Corners(a.Size);
        RealName.Text = a.Name ?? L.T("Eigene Auswahl");
        RealFacts.Text = L.F($"Mitte        {a.Centre}\nKante        {Km(a.Size)} km ({a.Size.ToString("N0", german)} m)\n")
                         + L.F($"Fläche       {(a.Size / 1000.0 * a.Size / 1000.0).ToString("0.##", german)} km²\n")
                         + L.F($"Nordwest     {corners[0]}\nSüdost       {corners[2]}");
        RealTerrain.Text = a.TerrainSize == a.Size
            ? L.F($"Das Höhenmodell der Map hat genau diese Größe.")
            : L.F($"Das Höhenmodell einer Map braucht {Km(a.TerrainSize)} km Kantenlänge. Gestrichelt siehst du, was rundherum dazukommt, in echten Maßen.");
    }

    private void OnRealSize(object sender, RoutedEventArgs e)
    {
        if (_session is null || RealFree is null) return;
        RealFree.IsEnabled = RealSizeFree.IsChecked == true;
        var size = ChosenSize();
        RealFreeHint.Text = size is null ? L.T("Bitte eine Kantenlänge zwischen 0,512 und 8,192 km.") : "";
        if (size is null || _area is null) return;
        _area = _area with { Size = size.Value };
        ShowArea();
        SaveArea();
    }

    private void OnRealFree(object sender, TextChangedEventArgs e) => OnRealSize(sender, e);

    private void OnRealKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OnRealSearch(sender, e);
    }

    /// <summary>Coordinates are taken as they are; only a name is sent to the search of OpenStreetMap.</summary>
    private async void OnRealSearch(object sender, RoutedEventArgs e)
    {
        if (_realBusy || _osm is null) return;
        var text = RealQuery.Text.Trim();
        if (text.Length == 0) return;
        RealResults.ItemsSource = null;
        if (GeoPoint.Parse(text) is { } point)
        {
            RealMessage.Text = "";
            UseArea(point, null);
            RealMap.FitArea();
            return;
        }
        if (text.Contains("://"))
        {
            RealMessage.Text = L.T("In diesem Link stehen keine Koordinaten.");
            return;
        }
        _realBusy = true;
        RealFind.IsEnabled = false;
        RealMessage.Text = L.T("Suche läuft …");
        try
        {
            var places = await _osm.Search(text);
            RealMessage.Text = places.Count == 0 ? L.T("Nichts gefunden. Versuche es mit Ort und Landkreis oder mit Koordinaten.") : "";
            RealResults.ItemsSource = places;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            RealMessage.Text = error is HttpRequestException { StatusCode: not null } ? error.Message
                : L.T("Die Suche ist nicht erreichbar. Besteht eine Internetverbindung?");
        }
        finally
        {
            _realBusy = false;
            RealFind.IsEnabled = true;
        }
    }

    private void OnRealResult(object sender, SelectionChangedEventArgs e)
    {
        if (RealResults.SelectedItem is not FoundPlace place) return;
        UseArea(place.Point, place.Name);
        RealMap.FitArea();
    }

    private void OnRealZoomIn(object sender, RoutedEventArgs e) => RealMap.ZoomBy(1);
    private void OnRealZoomOut(object sender, RoutedEventArgs e) => RealMap.ZoomBy(-1);
    private void OnRealFit(object sender, RoutedEventArgs e) => RealMap.FitArea();

    private void OnOsmCredit(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.openstreetmap.org/copyright") { UseShellExecute = true });
}
