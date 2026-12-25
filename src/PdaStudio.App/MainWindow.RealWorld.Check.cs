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

            RealTakeCard.BringIntoView();
            await Picture("real_uebernahme.png");
            Check("Übernahme möglich", CanTake);
            if (CanTake)
            {
                heightClock.Restart();
                await TakeReal();
                while (_busy) await Task.Delay(200);
                log.Add($"      Übernahme: {heightClock.Elapsed.TotalSeconds:0.0} s. {RealTakeProgress.Text.Replace("\n", " | ")}");
                Check("Projekt im Editor geöffnet: " + Status.Text, _session.Project.Generated && _session.Model is not null && Tabs.SelectedItem == PageEditor);
                await Picture("real_projekt.png");
                await CheckAreas(Check, Picture);
                heightClock.Restart();
                var view = await Build3D(_session.Plan!);
                Check($"3D-Ansicht gebaut ({heightClock.Elapsed.TotalSeconds:0.0} s, {view?.Triangles:N0} Dreiecke)", view is { Triangles: > 100_000 });
                if (view is not null)
                {
                    view.Show();
                    async Task Shot(string file)
                    {
                        await Task.Delay(1500);
                        var content = (FrameworkElement)view.Content;
                        var shot = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                        shot.Render(content);
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(shot));
                        using var stream = File.Create(Path.Combine(folder, file));
                        png.Save(stream);
                    }
                    await Shot("real_3d.png");
                    view.Zoom(0.2);
                    view.Orbit(35, -12);
                    await Shot("real_3d_nah.png");
                    view.Close();
                }
                Tabs.SelectedItem = PageExport;
                await Task.Delay(400);
                Check("Quellenangabe gezeigt", SourcesCard.Visibility == Visibility.Visible && SourcesText.Text.Contains("OpenStreetMap"));
                await Picture("real_export.png");
                Tabs.SelectedItem = PageEditor;

                // import check and update: a changed building survives new data
                var projects = _session.ProjectPath;
                var key = _session.Areas().First(a => a.Kind == PdaStudio.Generator.AreaItemKind.House).Key;
                _session.ChangeArea(key, a => a.Height = 14);
                Tabs.SelectedItem = PageRealWorld;
                await Task.Delay(300);
                Check($"Importprüfung zeigt {RealFindings.Children.Count} Punkte, {_fixes.Count} korrigierbar", RealCheckCard.Visibility == Visibility.Visible);
                RealCheckCard.BringIntoView();
                await Picture("real_pruefung.png");
                foreach (var finding in PdaStudio.Generator.ImportCheck.Run(RealMap.Data!))
                    log.Add($"      {finding.Title}: {finding.Cases.Count}");
                if (RealFindings.Children.Count > 0)
                {
                    var found = PdaStudio.Generator.ImportCheck.Run(RealMap.Data!)[0];
                    ShowCase(RealMap.Data!, found.Cases[0]);
                    await Picture("real_fund.png");
                }
                Check("Aktualisieren wird angeboten", RealUpdateCard.Visibility == Visibility.Visible && RealUpdate.IsEnabled);
                RealUpdateCard.BringIntoView();
                await Picture("real_update.png");
                heightClock.Restart();
                await UpdateProject(ask: false);
                while (_busy) await Task.Delay(200);
                Check($"Aktualisierte Kopie geöffnet ({heightClock.Elapsed.TotalSeconds:0.0} s): {Path.GetFileName(_session.ProjectPath)}",
                    _session.ProjectPath != projects && _session.ProjectPath!.Contains("aktualisiert") && File.Exists(projects));
                Check("Geändertes Gebäude ist mitgekommen", _session.Project.Edits.Areas.Values.Any(a => a.Height == 14));
                await Export(_session.BlueprintTarget, _session.ExportBlueprint);
                Check(Status.Text, Status.Text.EndsWith(".blueprint.json"));
                Check("Quellen neben dem Export", File.Exists(Path.Combine(_session.Project.ExportFolder!, PdaStudio.Render.Session.SourcesFile)));
                _session.Project.Assets3D = true;
                _session.Project.AssetFolder = Path.Combine(folder, "assets");
                Tabs.SelectedItem = PageExport;
                ShowAssets();
                heightClock.Restart();
                OnAssetExport(AssetNet, new RoutedEventArgs());
                await Task.Delay(300);
                while (_busy) await Task.Delay(200);
                Check($"3D-Straßennetz ({heightClock.Elapsed.TotalSeconds:0.0} s): {Status.Text}", _session.AssetsThere(network: true).Count >= 3);
                Tabs.SelectedItem = PageQuality;
                await Task.Delay(400);
                while (_busy) await Task.Delay(200);
                Check($"Qualitätsprüfung: {CheckSummary.Text}", CheckSummary.Text.Length > 0);
                await Picture("real_qualitaet.png");
                var target = Path.Combine(folder, "karte");
                Directory.CreateDirectory(target);
                PdaStudio.Render.GeneratedMap.Write(_session.Plan!, target, PdaStudio.Render.GeneratedMap.Picture(_session.Plan!, "agrar"));
                Check("Kartendateien geschrieben", File.Exists(Path.Combine(target, "dem.png")) && File.ReadAllText(Path.Combine(target, "hinweise.txt")).Contains("OpenStreetMap"));
            }
        }
        catch (Exception error)
        {
            Check(error.ToString(), false);
        }
        Close();
    }
}
