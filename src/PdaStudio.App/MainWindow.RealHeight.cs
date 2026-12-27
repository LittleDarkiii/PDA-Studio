using PdaStudio.Text;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Geo;
using PdaStudio.Render;
using MapArea = PdaStudio.Geo.MapArea;
using Grid2 = PdaStudio.Generator.Grid;

namespace PdaStudio.App;

/// <summary>"Real World": the height model, its pictures, profiles and the file for the editor.</summary>
public partial class MainWindow
{
    private CopernicusDem? _dem;
    private Dgm1? _dgm;
    private ElevationModel? _heights;
    private CancellationTokenSource? _loadingHeights;
    private readonly List<GeoPoint> _profile = [];
    private int _reliefWish;

    private static readonly CultureInfo German = L.Culture;

    private bool SameGround(MapArea? a) => _heights is not null && a is not null && _heights.Area.Centre == a.Centre && _heights.Area.TerrainSize == a.TerrainSize;

    private void ShowHeightState()
    {
        RealHeightStale.Visibility = _heights is not null && !SameGround(_area) ? Visibility.Visible : Visibility.Collapsed;
        ShowTakeState();
        RealHeightLoad.IsEnabled = !SameGround(_area) || _heights!.Resolution < 30;
        if (_area is null || _dgm is null) return;
        int missing = _dgm.Missing(_area);
        RealDgmLoad.Visibility = Dgm1.Offered(_area) ? Visibility.Visible : Visibility.Collapsed;
        RealDgmLoad.IsEnabled = !SameGround(_area) || _heights!.Resolution >= 30;
        RealDgmLoad.Content = missing == 0 ? L.T("DGM1 laden") : L.F($"DGM1 laden ({(missing * Dgm1.MegabytesPerTile).ToString("N0", German)} MB)");
    }

    private async void OnRealHeights(object sender, RoutedEventArgs e) => await LoadHeights();
    private void OnRealHeightCancel(object sender, RoutedEventArgs e) => _loadingHeights?.Cancel();

    private async void OnRealDgm(object sender, RoutedEventArgs e) => await LoadDgm();

    private string KeptDetail(MapArea area) => System.IO.Path.Combine(_home, "Geodaten", "Hoehen", "Karten",
        string.Create(CultureInfo.InvariantCulture, $"{area.Centre.Lat:0.00000}_{area.Centre.Lon:0.00000}_{area.TerrainSize}.dgm"));

    /// <summary>What was used last for this area: the detailed model if there is one.</summary>
    private Task ReopenHeights(MapArea area)
    {
        if (File.Exists(KeptDetail(area)))
            return Heights((_, cancel) => Task.Run(() => ElevationModel.Open(KeptDetail(area), area), cancel), keep: false);
        return _dem!.Has(area) ? LoadHeights() : Task.CompletedTask;
    }

    private Task LoadHeights()
    {
        if (_area is not { } area || _dem is null) return Task.CompletedTask;
        return Heights(async (progress, cancel) =>
        {
            var model = await _dem.Load(area, progress, cancel);
            // asked for on purpose: from now on this one opens again
            File.Delete(KeptDetail(area));
            return model;
        }, keep: false);
    }

    private Task LoadDgm()
    {
        if (_area is not { } area || _dgm is null) return Task.CompletedTask;
        return Heights((progress, cancel) => _dgm.Load(area, progress, cancel), keep: true);
    }

    private async void OnRealDgmFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = L.T("DGM1-Dateien (alle Kacheln des Ausschnitts)"), Filter = "GeoTIFF (*.tif;*.tiff)|*.tif;*.tiff", Multiselect = true };
        if (dialog.ShowDialog(this) == true) await OpenDgmFiles(dialog.FileNames);
    }

    private Task OpenDgmFiles(string[] files)
    {
        if (_area is not { } area) return Task.CompletedTask;
        return Heights((progress, cancel) => Dgm1.Build(area, files, L.T("DGM1 aus eigenen Dateien"), L.F($"{files.Length} Datei(en)"),
            L.T("Höhen: Quellenangabe der Stelle, von der deine DGM1-Dateien stammen (siehe deren Lizenz)."), progress, cancel), keep: true);
    }

    private async Task Heights(Func<IProgress<string>, CancellationToken, Task<ElevationModel>> load, bool keep)
    {
        if (_area is not { } area || _loadingHeights is not null) return;
        using var cancel = _loadingHeights = new CancellationTokenSource();
        RealHeightButtons.Visibility = Visibility.Collapsed;
        RealHeightCancel.Visibility = Visibility.Visible;
        bool done = false;
        var progress = new Progress<string>(text => { if (!done) RealHeightProgress.Text = text; });
        try
        {
            var model = await load(progress, cancel.Token);
            if (keep) await Task.Run(() => model.Save(KeptDetail(area)));
            done = true;
            RealHeightProgress.Text = "";
            await ShowHeights(model);
        }
        catch (OperationCanceledException)
        {
            done = true;
            RealHeightProgress.Text = cancel.IsCancellationRequested ? L.T("Abgebrochen.") : L.T("Der Server hat zu lange nicht geantwortet.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                      or ArgumentException or OverflowException or KeyNotFoundException or OutOfMemoryException)
        {
            done = true;
            RealHeightProgress.Text = L.T("Nicht geladen: ") + (error is HttpRequestException { StatusCode: null }
                ? L.T("Der Server ist nicht erreichbar. Besteht eine Internetverbindung?") : error.Message);
        }
        finally
        {
            _loadingHeights = null;
            RealHeightButtons.Visibility = Visibility.Visible;
            RealHeightCancel.Visibility = Visibility.Collapsed;
            ShowHeightState();
        }
    }

    private async Task ShowHeights(ElevationModel model)
    {
        _heights = model;
        OnRealProfileClear(this, new RoutedEventArgs());
        var (offset, scale) = model.ForGame();
        RealHeightFacts.Text = L.F($"Quelle       {model.Source}\nRaster       {model.Resolution:0.#} m, gerechnet alle {model.Spacing.ToString("0.#", German)} m\nStand        {model.Recorded}\n")
            + L.F($"Geladen      {model.Loaded:dd.MM.yyyy}\nTiefste      {model.Lowest.ToString("N1", German)} m\nHöchste      {model.Highest.ToString("N1", German)} m\n")
            + L.F($"Mittel       {model.Mean.ToString("N1", German)} m\nUnterschied  {(model.Highest - model.Lowest).ToString("N1", German)} m\n")
            + L.F($"Für die Map  heightScale {scale:0}, Höhe − {offset:0} m");
        RealHeightView.Visibility = Visibility.Visible;
        RealModeBox.Visibility = Visibility.Visible;
        RealModeProfile.IsEnabled = true;
        if (RealMap.Data is null) { RealModeLook.IsChecked = true; RealMap.Mode = ClickMode.Look; }
        await DrawRelief();
    }

    private static Terrain AsTerrain(ElevationModel m) =>
        new() { Width = m.Side, Height = m.Side, Heights = m.Heights, Size = m.Area.TerrainSize };

    private async void OnRealRelief(object sender, RoutedEventArgs e) => await DrawRelief();
    private async void OnRealReliefChanged(object sender, SelectionChangedEventArgs e) => await DrawRelief();

    /// <summary>The same pictures as on the page "Gelände", laid over the web map.</summary>
    private async Task DrawRelief()
    {
        if (_heights is not { } model || RealLegend is null) return;
        int wish = ++_reliefWish;
        var corners = model.Area.Corners(model.Area.TerrainSize);
        if (RealRelief.IsChecked != true)
        {
            RealMap.SetRelief(null, corners, []);
            RealLegend.Children.Clear();
            return;
        }
        var options = new TerrainOptions((TerrainMode)Math.Max(0, RealReliefMode.SelectedIndex),
            Contour: RealContours.IsChecked == true ? null : 0, Shade: RealShade.IsChecked == true);
        var view = await Task.Run(() => TerrainPicture.Draw(AsTerrain(model), options));
        if (wish != _reliefWish) return;          // asked for something else meanwhile

        var frame = new LocalFrame(model.Area.Centre);
        (GeoPoint, string) Mark(int index, string sign)
        {
            double x = index % model.Side * model.Spacing - model.Area.TerrainSize / 2.0;
            double z = index / model.Side * model.Spacing - model.Area.TerrainSize / 2.0;
            return (frame.FromLocal(x, z), $"{sign} {model.Heights[index].ToString("N0", German)} m");
        }
        RealMap.SetRelief(Load(view.Png), corners,
            [Mark(Array.IndexOf(model.Heights, model.Highest), L.T("höchste Stelle")), Mark(Array.IndexOf(model.Heights, model.Lowest), L.T("tiefste Stelle"))]);
        RealLegend.Children.Clear();
        foreach (var entry in view.Legend)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            row.Children.Add(new Rectangle { Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0),
                Fill = new SolidColorBrush(Color.FromRgb(entry.Color.Red, entry.Color.Green, entry.Color.Blue)) });
            row.Children.Add(new TextBlock { Text = entry.Text, FontSize = 12 });
            RealLegend.Children.Add(row);
        }
        if (view.ContourStep > 0) RealLegend.Children.Add(new TextBlock { Text = L.F($"Höhenlinien alle {view.ContourStep.ToString("0.#", German)} m"), FontSize = 12 });
    }

    private float? HeightAt(GeoPoint point)
    {
        if (_heights is null) return null;
        var (x, z) = new LocalFrame(_heights.Area.Centre).ToLocal(point);
        double half = _heights.Area.TerrainSize / 2.0;
        return Math.Abs(x) <= half && Math.Abs(z) <= half ? _heights.At(x, z) : null;
    }

    private void OnRealLooked(GeoPoint point, double reach)
    {
        if (RealMap.Mode == ClickMode.Look) ShowObject(point, reach);
        else if (HeightAt(point) is not null) AddProfilePoint(point);
    }

    private void OnRealProfileClear(object sender, RoutedEventArgs e)
    {
        _profile.Clear();
        RealMap.Profile = [];
        RealProfile.Visibility = Visibility.Collapsed;
    }

    private void AddProfilePoint(GeoPoint point)
    {
        if (_heights is not { } model) return;
        _profile.Add(point);
        RealMap.Profile = [.. _profile];
        RealProfile.Visibility = Visibility.Visible;
        RealObject.Visibility = Visibility.Collapsed;
        RealProfileChart.Children.Clear();
        if (_profile.Count < 2)
        {
            RealProfileFacts.Text = L.T("Klicke den nächsten Punkt der Linie.");
            return;
        }
        var frame = new LocalFrame(model.Area.Centre);
        var line = _profile.Select(frame.ToLocal).ToList();
        double total = line.Zip(line.Skip(1)).Sum(s => Math.Sqrt(Math.Pow(s.Second.X - s.First.X, 2) + Math.Pow(s.Second.Z - s.First.Z, 2)));
        double every = Math.Max(2, total / 500);
        var samples = new List<(double At, double Height)>();
        double done = 0;
        foreach (var (a, b) in line.Zip(line.Skip(1)))
        {
            double length = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Z - a.Z, 2));
            int steps = Math.Max(1, (int)Math.Ceiling(length / every));
            for (int i = samples.Count == 0 ? 0 : 1; i <= steps; i++)
                samples.Add((done + length * i / steps, model.At(a.X + (b.X - a.X) * i / steps, a.Z + (b.Z - a.Z) * i / steps)));
            done += length;
        }
        double up = 0, down = 0, steepest = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            double rise = samples[i].Height - samples[i - 1].Height;
            if (rise > 0) up += rise; else down -= rise;
        }
        // the steepest stretch of about 30 m, the fineness of the source
        for (int i = 0, j = 0; i < samples.Count; i++)
        {
            while (j < samples.Count - 1 && samples[j].At - samples[i].At < 30) j++;
            double length = samples[j].At - samples[i].At;
            if (length >= 25) steepest = Math.Max(steepest, Math.Abs(samples[j].Height - samples[i].Height) / length * 100);
        }
        double low = samples.Min(s => s.Height), high = samples.Max(s => s.Height), range = Math.Max(high - low, 2);
        RealProfileFacts.Text = L.F($"Länge {total.ToString("N0", German)} m · {low.ToString("N0", German)} bis {high.ToString("N0", German)} m · ")
            + L.F($"hinauf {up.ToString("N0", German)} m, hinab {down.ToString("N0", German)} m · steilste Stelle {steepest.ToString("N0", German)} %");
        var shape = new Polyline { Stroke = (Brush)FindResource("Accent"), StrokeThickness = 2 };
        foreach (var (at, height) in samples)
            shape.Points.Add(new Point(at / total * RealProfileChart.Width, RealProfileChart.Height - 6 - (height - low) / range * (RealProfileChart.Height - 12)));
        RealProfileChart.Children.Add(shape);
    }

    private void OnRealDem(object sender, RoutedEventArgs e)
    {
        if (_heights is null) return;
        var dialog = new OpenFolderDialog { Title = L.T("Ordner für dem.png") };
        if (dialog.ShowDialog(this) == true) _ = SaveDem(dialog.FolderName);
    }

    /// <summary>dem.png with a note on how to enter it, in a folder named after the place; nothing is overwritten.</summary>
    private async Task<string?> SaveDem(string chosen)
    {
        if (_heights is not { } model) return null;
        try
        {
            var folder = System.IO.Path.Combine(chosen, string.Create(CultureInfo.InvariantCulture, $"Gelaende {model.Area.Centre.Lat:0.0000} {model.Area.Centre.Lon:0.0000} {model.Area.TerrainSize}"));
            for (int i = 2; Directory.Exists(folder); i++) folder = System.Text.RegularExpressions.Regex.Replace(folder, @"( \(\d+\))?$", $" ({i})");
            RealHeightProgress.Text = L.T("dem.png wird geschrieben …");
            var (offset, scale) = model.ForGame();
            await Task.Run(() =>
            {
                var grid = new Grid2(model.Area.TerrainSize + 1, model.Area.TerrainSize);
                double half = model.Area.TerrainSize / 2.0;
                Parallel.For(0, grid.N, z =>
                {
                    for (int x = 0; x < grid.N; x++) grid[x, z] = model.At(x - half, z - half) - offset;
                });
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(System.IO.Path.Combine(folder, "dem.png"), HeightModel.Png(grid, scale));
                File.WriteAllText(System.IO.Path.Combine(folder, "hinweise.txt"), L.F($"""
                    Höhenmodell eines echten Ortes

                    Mitte:          {model.Area.Centre}
                    Datei:          dem.png (16 Bit Graustufen, {grid.N} x {grid.N} Pixel), Norden ist oben
                    Kartengröße:    {model.Area.TerrainSize} m
                    unitsPerPixel:  1
                    heightScale:    {scale:0}
                    Versatz:        Höhe im Spiel = echte Höhe - {offset:0} m
                    Echte Höhen:    {model.Lowest:0.0} bis {model.Highest:0.0} m
                    Quelle:         {model.Source}, Raster {model.Resolution:0} m, {model.Recorded}

                    Im GIANTS Editor:
                    1. In einer KOPIE einer Map oder Vorlage mit {model.Area.TerrainSize} m Kantenlänge data/dem.png ersetzen.
                    2. Beim Terrain heightScale auf {scale:0} stellen.

                    Wer die Map weitergibt, nennt die Quelle:
                    {model.Credit}
                    """));
            });
            RealHeightProgress.Text = L.T("Gespeichert in ") + folder;
            return folder;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            RealHeightProgress.Text = L.T("Nicht gespeichert: ") + error.Message;
            return null;
        }
    }
}
