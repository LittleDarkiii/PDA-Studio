using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdaStudio.Core;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>"--bild": pictures of every page, then a run through the editor with the same calls the mouse makes.</summary>
public partial class MainWindow
{
    internal async Task TakePictures(string map, string folder)
    {
        Directory.CreateDirectory(folder);
        var log = new List<string>();
        void Check(string what, bool ok)
        {
            log.Add($"{(ok ? "ok    " : "FEHLER")} {what}");
            File.WriteAllLines(Path.Combine(folder, "pruefung.txt"), log);
        }
        async Task Idle()
        {
            await Task.Delay(300);
            while (_busy || _again) await Task.Delay(200);
            await Task.Delay(600);
        }
        async Task Picture(string file, FrameworkElement? part = null)
        {
            await Idle();
            var target = part ?? Root;
            var bitmap = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(target);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(folder, file));
            png.Save(stream);
        }
        Point ViewOf(double fx, double fy) => Map.TranslatePoint(new Point(fx * Map.ActualWidth, fy * Map.ActualHeight), View);
        async Task Click(double fx, double fy)
        {
            await Down(ViewOf(fx, fy));
            await Up(ViewOf(fx, fy));
            await Idle();
        }

        try
        {
            await Open(map);
            for (int i = 0; i < Tabs.Items.Count; i++)
            {
                Tabs.SelectedIndex = i;
                await Picture($"seite{i + 1}.png");
            }
            Tabs.SelectedItem = PageEditor;
            await Idle();
            var edits = () => _session.Project.Edits;
            var model = _session.Model!;

            // a map that is just being built may have no symbol, field or unknown material yet
            var first = _session.SymbolHits().FirstOrDefault(h => h.Places.Count == 1);
            if (first is not null)
            {
                await Click(first.X, first.Y);
                Check("Symbol angeklickt", _selected?.Places.Contains(first.Places[0]) == true);

                var before = edits().PlacesOf(model).First(p => p.Key == first.Places[0]).Place.Position;
                await Down(ViewOf(first.X, first.Y));
                Moved(ViewOf(first.X + 0.05, first.Y + 0.03));
                await Up(ViewOf(first.X + 0.05, first.Y + 0.03));
                await Idle();
                var after = edits().PlacesOf(model).First(p => p.Key == first.Places[0]).Place.Position;
                Check($"Symbol verschoben um {after.X - before.X:0} / {after.Y - before.Y:0} m",
                      Math.Abs(after.X - before.X - 0.05f * model.Size) < 2 && Math.Abs(after.Y - before.Y - 0.03f * model.Size) < 2);
                Check($"Neuzeichnen dauerte {_lastDraw.TotalSeconds:0.0} s", _lastDraw.TotalSeconds < 15);

                Kind.SelectedIndex = (int)PlaceKind.Fuel;
                await Idle();
                Check("Art geändert", edits().PlacesOf(model).First(p => p.Key == first.Places[0]).Place.Kinds[0] == PlaceKind.Fuel);
                await Picture("editor_symbol.png");
                await Delete();
                await Idle();
                Check("Symbol gelöscht", edits().PlacesOf(model).All(p => p.Key != first.Places[0]));
                await Undo();
                await Idle();
                Check("Löschen rückgängig", edits().PlacesOf(model).Any(p => p.Key == first.Places[0]));
            }

            ToolSymbol.IsChecked = true;
            NewKind.SelectedIndex = (int)PlaceKind.SellPoint;
            await Click(0.25, 0.30);
            Check("Symbol hinzugefügt", edits().AddedPlaces.Count == 1 && _selected is not null);

            ToolLabel.IsChecked = true;
            await Click(0.55, 0.20);
            LabelText.Text = "Niederrhein";
            OnLabelText(LabelText, new RoutedEventArgs());
            await Idle();
            LabelSize.Value = 2;
            await Task.Delay(700);
            await Idle();
            Check("Beschriftung gesetzt", edits().Labels is [{ Text: "Niederrhein", Size: 2 }]);

            if (model.Fields.Count > 0)
            {
                ToolField.IsChecked = true;
                await Idle();
                var field = model.Fields.OrderByDescending(f => f.Outline.Length).First();
                await Click(0.5 + field.LabelPosition.X / model.Size, 0.5 + field.LabelPosition.Y / model.Size);
                Check($"Feld {field.Number} angeklickt", _field?.Number == field.Number);
                FieldNumber.Text = "999";
                OnFieldNumber(FieldNumber, new RoutedEventArgs());
                await Idle();
                Check("Feldnummer geändert", edits().FieldsOf(model).Any(f => f.Number == 999));
                await Picture("editor_feld.png");
            }
            ToolSelect.IsChecked = true;

            _layers[MapLayer.Forest].IsChecked = false;
            _layers[MapLayer.Forest].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Idle();
            await Apply(x => x.Colors["wasser"] = "#1D3A52");
            await Idle();
            Check("Ebene aus und Farbe geändert", !edits().Shows(MapLayer.Forest) && edits().Colors.Count == 1);
            await Picture("editor_alles.png");
            PickColor((System.Windows.Controls.Button)_colorBoxes["land"].Parent, "land");
            SegStyle.IsChecked = true;
            ColorSection.IsExpanded = SizeSection.IsExpanded = true;
            await Picture("farbwahl.png", (FrameworkElement)_colorPopup!.Child);
            _colorPopup.IsOpen = false;
            Side.ScrollToEnd();
            await Picture("editor_unten.png");
            var sample = Path.Combine(folder, "textur.png");
            using (var bitmap = new SkiaSharp.SKBitmap(64, 64))
            {
                bitmap.Erase(new SkiaSharp.SKColor(200, 60, 40));
                using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(sample, data.ToArray());
            }
            var mine = OwnTexture.FromFile(sample);
            await Apply(x => (x.RoadTexture, x.TrackTexture) = (mine, mine));
            ColorSection.IsExpanded = SizeSection.IsExpanded = false;
            TextureSection.IsExpanded = true;
            Side.ScrollToTop();
            await Picture("eigene_textur.png");
            await Apply(x => (x.RoadTexture, x.TrackTexture) = (null, null));
            TextureSection.IsExpanded = false;
            SegLayers.IsChecked = true;
            await Picture("editor_ebenen.png");
            _ = OpenMapMenu(new Point(0.5, 0.5));
            await Task.Delay(700);
            if (_menu is not null) { await Picture("kontextmenue.png", _menu); _menu.IsOpen = false; }
            (Width, Height) = (MinWidth, MinHeight);
            await Picture("klein.png");
            SegStyle.IsChecked = true;
            _ = Ask("Datei ersetzen?", "Diese Datei gibt es schon:\nC:\\Beispiel\\Karte.png", "Ersetzen", warning: true);
            await Picture("dialog.png");
            Answer(false);
            Busy.Visibility = Visibility.Visible;
            StartBars();
            BusyText.Text = "Map wird gelesen (etwa 10 bis 20 Sekunden) …";
            await Task.Delay(900);
            await Picture("laden.png");
            Busy.Visibility = Visibility.Collapsed;
            _clock.Stop();
            Styles.IsDropDownOpen = true;
            await Task.Delay(800);
            if (Styles.Template.FindName("PART_Popup", Styles) is Popup { Child: FrameworkElement list }) await Picture("auswahlliste.png", list);
            Styles.IsDropDownOpen = false;
            (Width, Height) = (1320, 860);
            await Idle();

            Tabs.SelectedItem = PageAnalysis;
            await Idle();
            var rows = (List<MaterialRow>)Materials.ItemsSource;
            var row = rows.FirstOrDefault(r => r.Info.StartsWith("nicht erkannt"));
            if (row is not null)
            {
                var name = row.Name;
                row.Choice = "Straße";
                OnApplyMaterials(this, new RoutedEventArgs());
                await Idle();
                Check($"Material '{name}' als Straße", _session.Model!.Report.RoadMaterials.ContainsKey(name));
                await Picture("analyse_material.png");
                Tabs.SelectedItem = PageEditor;
                await Undo();
                await Idle();
                Check("Zuordnung rückgängig", !_session.Model!.Report.RoadMaterials.ContainsKey(name) && edits().Materials.Count == 0);
            }

            Tabs.SelectedItem = PageExport;
            await Picture("export.png");
            var p3d = _session.Project;
            Check("3D-Assets sind zuerst aus", !p3d.Assets3D && AssetSettings.Visibility == Visibility.Collapsed);
            Assets3D.IsChecked = true;
            OnAssetOption(Assets3D, new RoutedEventArgs());
            p3d.AssetFolder = Path.Combine(folder, "assets");
            _session.Save();
            ShowAssets();
            await Picture("export_3d.png");
            OnAssetExport(this, new RoutedEventArgs());
            await Idle();
            Check("Teststücke exportiert", _session.AssetsThere().Count == 2);
            if (_session.AssetNetwork() is null) Check("Ohne eigene Straßen kein Netz-Export", !AssetNet.IsEnabled);
            Assets3D.IsChecked = false;
            OnAssetOption(Assets3D, new RoutedEventArgs());
            Tabs.SelectedItem = PageVersions;
            VersionName.Text = "Vor dem Test";
            OnCreateVersion(this, new RoutedEventArgs());
            var kept = _session.Versions().First(v => v.Info.Name == "Vor dem Test");
            var drawn = _session.Preview!;
            _session.Edit(x => x.AddedPlaces.Add(new() { Kind = Core.PlaceKind.Fuel, Name = "Versionstest", X = 50, Z = 50 }));
            _session.Project.Style = "minimal";
            Fill();
            await Redraw();
            await Idle();
            ShowVersions();
            Compare(kept);
            Check($"Versionen verglichen: {CompareChanges.Items.Count} Änderungen", CompareChanges.Items.Count >= 2);
            await Picture("versionen.png");
            await Restore(kept);
            await Idle();
            Check("Version zurückgeholt, gleiches Bild", _session.Preview!.SequenceEqual(drawn) && _session.ChangesSince(kept).Count == 0);
            await Picture("versionen_zurueck.png");

            Tabs.SelectedItem = PageTerrain;
            for (int i = 0; i < 3; i++)
            {
                TerrainModes.SelectedIndex = i;
                await Task.Delay(400);
                while (TerrainWait.Visibility == Visibility.Visible) await Task.Delay(200);
                if (i == 0)
                {
                    float quarter = _terrainShown!.Size / 4;
                    (_profileFrom, _profileTo) = (new(-quarter, -quarter), new(quarter, quarter));
                    DrawProfile();
                }
                await Picture($"gelaende{i}.png");
            }
            Check("Gelände mit Profil gezeigt", _terrainView is not null && ProfileBox.Visibility == Visibility.Visible);
            TerrainOverlay.IsChecked = true;
            OnTerrainUnder(this, new RoutedEventArgs());
            TerrainModes.SelectedIndex = 0;
            await Task.Delay(1500);
            await Picture("gelaende_karte.png");
            var profileText = ProfileFacts.Text;
            TerrainModes.SelectedIndex = 0;
            await Task.Delay(400);
            while (TerrainWait.Visibility == Visibility.Visible) await Task.Delay(200);
            OnSaveTerrain(this, new RoutedEventArgs());
            await Idle();
            Check(Status.Text, Status.Text.EndsWith("_Gelaende_Hoehen.png"));
            Tabs.SelectedItem = PageStatistics;
            await Idle();
            Check("Statistik gezeigt", StatisticCards.Items.Count > 3);
            await Picture("statistik.png");
            Tabs.SelectedItem = PageQuality;
            await Idle();
            Check($"Qualität geprüft: {CheckSummary.Text}", CheckSummary.Text.Length > 0);
            await Picture("qualitaet.png");
            // a finding with a spot leads into the editor, with the marker on it
            var spot = _session.Model!.Fields.FirstOrDefault()?.LabelPosition ?? default;
            OnShowFinding(new FrameworkElement { DataContext = new FindingRow("Prüfung", "", "Hinweis", System.Windows.Media.Brushes.Gray, spot) }, new RoutedEventArgs());
            await Picture("fundstelle.png");
            Check("Fundstelle auf der Karte gezeigt", Tabs.SelectedItem == PageEditor && Marker.Visibility == Visibility.Visible);
            Tabs.SelectedItem = PageExport;
            BlueprintButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Idle();
            Check(Status.Text, Status.Text.EndsWith(".blueprint.json"));
            Png2048.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Idle();
            Check(Status.Text, Status.Text.StartsWith("Exportiert"));

            var path = _session.ProjectPath!;
            await Open(path);
            await Idle();
            Check("Nach dem Öffnen noch da", edits().Labels.Count == 1 && edits().AddedPlaces.Count == 1 && edits().Fields.Count == (model.Fields.Count > 0 ? 1 : 0)
                                              && edits().Colors.Count == 1 && !edits().Shows(MapLayer.Forest));
            await Picture("editor_wieder_offen.png");
            await CheckPlanning(Check, Picture);
            await CheckLibrary(Check, Picture, folder);
        }
        catch (Exception e) { Check(e.ToString(), false); }
        Close();
    }
}
