using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PdaStudio.App;

/// <summary>"--realworld &lt;folder&gt;": one real search and one real map view, with pictures, then closes. Needs the internet.</summary>
public partial class MainWindow
{
    internal async Task CheckRealWorld(string folder)
    {
        Directory.CreateDirectory(folder);
        var log = new List<string>();
        void Check(string what, bool ok)
        {
            log.Add($"{(ok ? "ok    " : "FEHLER")} {what}");
            File.WriteAllLines(Path.Combine(folder, "pruefung.txt"), log);
        }
        async Task Picture(string file)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(1500);
            while (RealMap.Pending > 0 && clock.Elapsed.TotalSeconds < 60) await Task.Delay(300);
            log.Add($"      {file}: Kacheln nach {clock.Elapsed.TotalSeconds:0.0} s, noch offen {RealMap.Pending}");
            await Task.Delay(500);
            var bitmap = new RenderTargetBitmap((int)Root.ActualWidth, (int)Root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(Root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(folder, file));
            png.Save(stream);
        }
        try
        {
            Tabs.SelectedItem = PageRealWorld;
            await Picture("real_start.png");
            RealQuery.Text = "Ulmer Münster";
            OnRealSearch(this, new RoutedEventArgs());
            await Task.Delay(500);
            while (_realBusy) await Task.Delay(200);
            Check("Suche liefert Treffer: " + RealMessage.Text, RealResults.Items.Count > 0);
            RealResults.SelectedIndex = 0;
            Check("Treffer gewählt", _area is { Size: 2048 } && RealInfo.Visibility == Visibility.Visible);
            await Picture("real_ulm.png");
            RealQuery.Text = "48.398, 9.992";
            OnRealSearch(this, new RoutedEventArgs());
            RealSizeFree.IsChecked = true;
            RealFree.Text = "3,5";
            Check("Freie Größe mit Geländegröße", _area is { Size: 3500, TerrainSize: 4096 });
            RealMap.FitArea();
            await Picture("real_frei.png");
            Check($"Kacheln im Ausschnitt geladen (Zoom {RealMap.Zoom})", Directory.Exists(Path.Combine(_home, "Geodaten", "Kacheln", $"{RealMap.Zoom}")));
            Check("Karte ohne Störung: " + RealTrouble.Text, RealTroubleBox.Visibility == Visibility.Collapsed);
            Check("Auswahl gemerkt", PdaStudio.Geo.MapArea.Load(AreaFile) is { Size: 3500 });

            // the test town, with its data
            RealQuery.Text = "Kröpelin";
            OnRealSearch(this, new RoutedEventArgs());
            await Task.Delay(500);
            while (_realBusy) await Task.Delay(200);
            Check("Teststadt gefunden: " + RealMessage.Text, RealResults.Items.Count > 0);
            RealResults.SelectedIndex = 0;
            RealSize2.IsChecked = true;
            RealMap.FitArea();
            var loadClock = System.Diagnostics.Stopwatch.StartNew();
            await LoadData(fresh: false);
            log.Add($"      Laden: {loadClock.Elapsed.TotalSeconds:0.0} s. {RealSource.Text} {RealProgress.Text}");
            Check("Daten geladen", RealMap.Data is { Features.Count: > 100 } && RealLayers.Children.Count > 4);
            if (RealMap.Data is { } data)
            {
                log.Add("      " + string.Join(", ", data.Features.GroupBy(f => f.Layer).Select(g => $"{g.Key} {g.Count()}")));
                RealMap.ZoomBy(1);
                var road = data.Features.Where(f => f.Layer == PdaStudio.Geo.GeoLayer.VillageRoad)
                    .MinBy(f => Math.Abs(f.MinX) + Math.Abs(f.MinZ))!;
                var on = road.Parts[0][0];
                ShowObject(new PdaStudio.Geo.LocalFrame(data.Area.Centre).FromLocal(on.X, on.Z), 3);
                Check("Objekt angeklickt: " + RealObjectName.Text, RealObject.Visibility == Visibility.Visible);
                await Picture("real_daten.png");
                loadClock.Restart();
                RealMap.Data = null;
                await LoadData(fresh: false);
                Check($"Wieder geöffnet aus dem Speicher ({loadClock.Elapsed.TotalSeconds:0.0} s)", RealMap.Data is not null);
            }

            var heightClock = System.Diagnostics.Stopwatch.StartNew();
            await LoadHeights();
            log.Add($"      Höhen: {heightClock.Elapsed.TotalSeconds:0.0} s. {RealHeightProgress.Text}");
            Check("Höhen geladen", _heights is not null && RealLegend.Children.Count > 2);
            if (_heights is { } model)
            {
                log.Add("      " + RealHeightFacts.Text.Replace("\n", " | "));
                RealMap.FitArea();
                var frame = new PdaStudio.Geo.LocalFrame(model.Area.Centre);
                RealModeProfile.IsChecked = true;
                AddProfilePoint(frame.FromLocal(-900, 800));
                AddProfilePoint(frame.FromLocal(0, -100));
                AddProfilePoint(frame.FromLocal(850, -850));
                Check("Profil: " + RealProfileFacts.Text, RealProfile.Visibility == Visibility.Visible && RealProfileChart.Children.Count == 1);
                await Picture("real_hoehen.png");
                RealHeightView.BringIntoView();
                await Picture("real_hoehen_werte.png");
                var saved = await SaveDem(Path.Combine(folder, "dem"));
                Check("dem.png gespeichert", saved is not null && new FileInfo(Path.Combine(saved, "dem.png")).Length > 10000);
                var again = await SaveDem(Path.Combine(folder, "dem"));
                Check("Nichts überschrieben", again is not null && again != saved);
            }

            heightClock.Restart();
            await LoadDgm();
            log.Add($"      DGM1: {heightClock.Elapsed.TotalSeconds:0.0} s. {RealHeightProgress.Text}");
            Check("DGM1 geladen", _heights is { Resolution: 1 });
            if (_heights is { Resolution: 1 } fine)
            {
                log.Add("      " + RealHeightFacts.Text.Replace("\n", " | "));
                RealMap.FitArea();
                var frame = new PdaStudio.Geo.LocalFrame(fine.Area.Centre);
                RealModeProfile.IsChecked = true;
                AddProfilePoint(frame.FromLocal(-900, 800));
                AddProfilePoint(frame.FromLocal(0, -100));
                AddProfilePoint(frame.FromLocal(850, -850));
                log.Add("      " + RealProfileFacts.Text);
                RealHeightView.BringIntoView();
                await Picture("real_dgm.png");
                var saved = await SaveDem(Path.Combine(folder, "dgm"));
                Check("dem.png aus DGM1", saved is not null);
                heightClock.Restart();
                var area = _area!;
                _heights = null;
                await ReopenHeights(area);
                Check($"DGM1 öffnet wieder ({heightClock.Elapsed.TotalSeconds:0.0} s)", _heights is { Resolution: 1 });
            }
        }
        catch (Exception error)
        {
            Check(error.ToString(), false);
        }
        Close();
    }
}
