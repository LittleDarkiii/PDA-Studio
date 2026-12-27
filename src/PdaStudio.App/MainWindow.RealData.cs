using PdaStudio.Text;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Xml;
using Microsoft.Win32;
using PdaStudio.Geo;

namespace PdaStudio.App;

/// <summary>"Real World": the data of the chosen area, its layers and the single objects.</summary>
public partial class MainWindow
{
    private OsmDownload? _download;
    private CancellationTokenSource? _loading;

    private void ShowDataState()
    {
        if (_area is null || _download is null) return;
        var data = RealMap.Data;
        bool same = data is not null && data.Area.Centre == _area.Centre && data.Area.TerrainSize == _area.TerrainSize;
        RealStale.Visibility = data is not null && !same ? Visibility.Visible : Visibility.Collapsed;
        RealFresh.Visibility = _download.Has(_area) ? Visibility.Visible : Visibility.Collapsed;
        RealLoad.IsEnabled = !same;
        ShowTakeState();
    }

    private async void OnRealLoad(object sender, RoutedEventArgs e) => await LoadData(fresh: false);
    private async void OnRealFresh(object sender, RoutedEventArgs e) => await LoadData(fresh: true);
    private void OnRealCancel(object sender, RoutedEventArgs e) => _loading?.Cancel();

    private Task LoadData(bool fresh)
    {
        if (_area is not { } area || _download is null) return Task.CompletedTask;
        return Fetch((progress, cancel) => _download.Load(area, fresh, progress, cancel));
    }

    private async void OnRealFile(object sender, RoutedEventArgs e)
    {
        if (_area is not { } area) return;
        var dialog = new OpenFileDialog { Title = L.T("OpenStreetMap-Datei"), Filter = L.T("OpenStreetMap-Daten (*.osm)|*.osm") };
        if (dialog.ShowDialog(this) == true) await OpenOsmFile(area, dialog.FileName);
    }

    private Task OpenOsmFile(MapArea area, string file) => Fetch((progress, cancel) => Task.Run(() =>
    {
        progress.Report(L.T("Datei wird gelesen …"));
        var corners = area.Corners(area.TerrainSize);
        using var stream = File.OpenRead(file);
        var features = OsmData.FromOsmFile(stream, new GeoPoint(corners.Min(c => c.Lat), corners.Min(c => c.Lon)),
            new GeoPoint(corners.Max(c => c.Lat), corners.Max(c => c.Lon)), cancel);
        if (features.Count == 0) throw new InvalidDataException(L.T("In dieser Datei liegt nichts im gewählten Ausschnitt."));
        return GeoData.Build(area, features, L.F($"Datei {System.IO.Path.GetFileName(file)} vom {File.GetLastWriteTime(file):dd.MM.yyyy}"));
    }, cancel));

    private async Task Fetch(Func<IProgress<string>, CancellationToken, Task<GeoData>> load)
    {
        if (_loading is not null) return;
        using var cancel = _loading = new CancellationTokenSource();
        RealLoadButtons.Visibility = Visibility.Collapsed;
        RealCancel.Visibility = Visibility.Visible;
        bool done = false;
        var progress = new Progress<string>(text => { if (!done) RealProgress.Text = text; });
        try
        {
            var data = await load(progress, cancel.Token);
            ShowData(data);
            done = true;
            RealProgress.Text = data.Features.Count == 0 ? L.T("Für diesen Ausschnitt gibt es keine Daten.") : "";
        }
        catch (OperationCanceledException)
        {
            done = true;
            RealProgress.Text = cancel.IsCancellationRequested ? L.T("Abgebrochen.") : L.T("Der Server hat zu lange nicht geantwortet.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException or XmlException
                                      or UnauthorizedAccessException or FormatException or KeyNotFoundException or OutOfMemoryException)
        {
            done = true;
            RealProgress.Text = L.T("Nicht geladen: ") + (error is HttpRequestException { StatusCode: null }
                ? L.T("Der Server ist nicht erreichbar. Besteht eine Internetverbindung?")
                : error is OutOfMemoryException ? L.T("Der Arbeitsspeicher reicht für diesen Ausschnitt nicht. Wähle ihn kleiner.") : error.Message);
        }
        finally
        {
            _loading = null;
            RealLoadButtons.Visibility = Visibility.Visible;
            RealCancel.Visibility = Visibility.Collapsed;
            ShowDataState();
        }
    }

    private void ShowData(GeoData data)
    {
        RealMap.Data = data;
        ShowFindings(data);
        ShowTakeState();
        RealObject.Visibility = Visibility.Collapsed;
        var german = L.Culture;
        var counts = data.Features.GroupBy(f => f.Layer).ToDictionary(g => g.Key, g => g.Count());
        RealLayers.Children.Clear();
        // the list from roads down to the areas, the other way round than they are drawn
        foreach (var layer in Enum.GetValues<GeoLayer>().Reverse().Where(counts.ContainsKey))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Rectangle { Width = 12, Height = 12, RadiusX = 3, RadiusY = 3, Margin = new Thickness(0, 0, 8, 0), Fill = new SolidColorBrush(MapView.Look(layer).Colour) });
            row.Children.Add(new TextBlock { Text = $"{layer.Name()} ({counts[layer].ToString("N0", german)})" });
            var box = new CheckBox { Content = row, IsChecked = RealMap.IsVisible(layer), Tag = layer };
            System.Windows.Automation.AutomationProperties.SetName(box, layer.Name());
            box.Click += (_, _) => RealMap.SetVisible(layer, box.IsChecked == true);
            RealLayers.Children.Add(box);
        }
        var missing = Enum.GetValues<GeoLayer>().Where(l => !counts.ContainsKey(l)).Select(l => l.Name()).ToList();
        RealMissing.Text = missing.Count == 0 ? "" : L.T("Nichts gefunden für: ") + string.Join(", ", missing) + ".";
        RealSource.Text = L.F($"{data.Source}. {data.Features.Count.ToString("N0", german)} Objekte.");
        RealLayerCard.Visibility = Visibility.Visible;
        RealModeBox.Visibility = Visibility.Visible;
        RealModeLook.IsChecked = true;
        RealMap.Mode = ClickMode.Look;
    }

    private void OnRealMode(object sender, RoutedEventArgs e)
    {
        RealMap.Mode = RealModeLook.IsChecked == true ? ClickMode.Look : RealModeProfile.IsChecked == true ? ClickMode.Profile : ClickMode.Move;
        if (RealMap.Mode == ClickMode.Look) return;
        RealMap.Selected = null;
        RealObject.Visibility = Visibility.Collapsed;
    }

    private void ShowObject(GeoPoint point, double reach)
    {
        LocalFeature? found = null;
        if (RealMap.Data is { } data)
        {
            var (x, z) = new LocalFrame(data.Area.Centre).ToLocal(point);
            found = data.At(x, z, reach, RealMap.IsVisible);
        }
        RealMap.Selected = found;
        var height = HeightAt(point);
        RealObject.Visibility = found is null && height is null ? Visibility.Collapsed : Visibility.Visible;
        if (found is null)
        {
            if (height is null) return;
            RealObjectName.Text = L.T("Höhenpunkt");
            RealObjectFacts.Text = L.F($"Höhe       {height:0.0} m\nOrt        {point}");
            return;
        }
        var german = L.Culture;
        var f = found.Source;
        RealObjectName.Text = f.Name.Length > 0 ? f.Name : found.Layer.Name();
        var lines = new List<string> { L.F($"Ebene      {found.Layer.Name()}") };
        lines.Add(found.Layer.IsArea() ? L.F($"Fläche     {found.Area().ToString("N0", german)} m²") : L.F($"Länge      {found.Length().ToString("N0", german)} m"));
        if (height is not null) lines.Add(L.F($"Höhe hier  {height.Value.ToString("0.0", german)} m"));
        lines.AddRange(f.Tags.Where(t => t.Key != "name").OrderBy(t => t.Key, StringComparer.Ordinal).Take(20).Select(t => $"{t.Key} = {t.Value}"));
        lines.Add($"OSM        {f.Id}");
        RealObjectFacts.Text = string.Join("\n", lines);
    }
}
