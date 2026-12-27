using PdaStudio.Text;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>An entry of the list of kept maps.</summary>
public sealed class SavedCard
{
    public required SavedMap Map { get; init; }
    public required string Title { get; init; }
    public required string Line { get; init; }
    public Brush? Picture { get; init; }
}

/// <summary>A choice with its German name.</summary>
public sealed record Choice<T>(T Value, string Name)
{
    /// <summary>The drawing on the choice card.</summary>
    public ImageSource? Art { get; init; }
    /// <summary>The name without the explanation in brackets, which the tooltip shows.</summary>
    public string Title => Name == L.T("Automatisch") ? "Auto" : Name.Split(" (")[0];
    public override string ToString() => Name;
}

/// <summary>The page "Neue Karte": settings, preview, kept maps and export of generated maps.</summary>
public partial class MainWindow
{
    private sealed record Generated(WorldPlan Plan, string Style, byte[] Picture, string Figures);

    private MapLibrary _library = null!;
    private Generated? _generated;
    private readonly ScaleTransform _genScale = new(1, 1);
    private readonly TranslateTransform _genShift = new();
    private Point? _genGrab;

    private void BuildGenerator()
    {
        _library = new MapLibrary(Path.Combine(_home, "Karten"));
        static void Fill<T>(Selector box, T selected, Func<T, ImageSource>? art, params (T Value, string Name)[] items)
        {
            foreach (var (value, name) in items) box.Items.Add(new Choice<T>(value, name) { Art = art?.Invoke(value) });
            box.SelectedItem = box.Items.Cast<Choice<T>>().First(c => Equals(c.Value, selected));
        }
        Fill(GenSize, 2048, Art.MapSize, (2048, L.T("2 × 2 km (Standard)")), (4096, L.T("4 × 4 km (mittel)")), (8192, L.T("8 × 8 km (dauert Minuten)")));
        Fill(GenLandscape, Landscape.Huegel, Art.Terrain,
            (Landscape.Flachland, L.T("Flachland")), (Landscape.Norddeutschland, L.T("Norddeutschland")), (Landscape.Huegel, L.T("Hügelland")),
            (Landscape.Sueddeutschland, L.T("Süddeutschland")), (Landscape.Skandinavien, L.T("Skandinavien")), (Landscape.Bergland, L.T("Bergland")), (Landscape.Alpen, L.T("Alpen")));
        Fill(GenWaters, Waters.Flusssystem, Art.Waters_,
            (Waters.Keine, L.T("Keine")), (Waters.EinSee, L.T("Ein See")), (Waters.Seen, L.T("Mehrere Seen")), (Waters.Fluss, L.T("Ein Fluss")),
            (Waters.Flusssystem, L.T("Fluss mit Bächen")), (Waters.FluesseUndSeen, L.T("Flüsse und Seen")));
        Fill(GenFarming, Agriculture.Normal, Art.Fields_, (Agriculture.Wenig, L.T("Wenig (kleine Felder, viel Wald)")), (Agriculture.Normal, L.T("Normal")), (Agriculture.Viel, L.T("Viel (große Felder)")));
        Fill(GenPlaces, Settlements.Doerfer, Art.Places, (Settlements.Doerfer, L.T("Nur Dörfer")), (Settlements.Kleinstadt, L.T("Kleinstadt und Dörfer")), (Settlements.Stadt, L.T("Stadt und Dörfer")));
        Fill(GenPlaceCount, 0, null, [(0, L.T("Automatisch")), .. Enumerable.Range(1, 8).Select(i => (i, i.ToString()))]);
        Fill(GenRoads, RoadNet.Normal, Art.RoadNet_, (RoadNet.Sparsam, L.T("Sparsam (eine Straße aus der Karte, wenige Feldwege)")), (RoadNet.Normal, L.T("Normal")), (RoadNet.Dicht, L.T("Dicht (Querverbindungen, Ausfahrten nach allen Seiten, viele Feldwege)")));
        Fill(GenFarms, 0, null, [(0, L.T("Automatisch")), .. Enumerable.Range(1, 12).Select(i => (i, i.ToString()))]);
        Fill(GenWood, Woodland.Normal, Art.Wood, (Woodland.Wenig, L.T("Wenig")), (Woodland.Normal, L.T("Normal")), (Woodland.Viel, L.T("Viel")));
        Fill(GenYards, Yards.Gross, Art.Yard, (Yards.Kompakt, L.T("Kompakt (Hof ca. 100 × 80 m)")), (Yards.Gross, L.T("Groß (Hof ca. 145 × 110 m)")), (Yards.SehrGross, L.T("Sehr groß (Hof ca. 190 × 145 m)")));
        foreach (var name in MapStyle.Presets.Keys) GenStyle.Items.Add(name);
        GenStyle.SelectedItem = GenStyle.Items.Cast<string>().First(s => s.Equals("agrar", StringComparison.OrdinalIgnoreCase));

        // both pictures move together, so that the same spot is compared
        var move = new TransformGroup { Children = { _genScale, _genShift } };
        foreach (var image in new[] { GenImage, CompareImage })
        {
            image.RenderTransform = move;
            image.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        FillSaved();
    }

    private string NameOf(Landscape landscape) => GenLandscape.Items.Cast<Choice<Landscape>>().First(c => c.Value == landscape).Name;

    private static T Value<T>(Selector box) => ((Choice<T>)box.SelectedItem).Value;
    private static void Select<T>(Selector box, T value) => box.SelectedItem = box.Items.Cast<Choice<T>>().FirstOrDefault(c => Equals(c.Value, value)) ?? box.SelectedItem;

    private GeneratorSettings ReadSettings()
    {
        if (!ulong.TryParse(GenSeed.Text.Trim(), out var seed)) throw new ArgumentException(L.T("Der Seed muss eine ganze Zahl ohne Vorzeichen sein, zum Beispiel 4711."));
        return new GeneratorSettings
        {
            Seed = seed, Size = Value<int>(GenSize), Landscape = Value<Landscape>(GenLandscape),
            Waters = Value<Waters>(GenWaters), Agriculture = Value<Agriculture>(GenFarming),
            Settlements = Value<Settlements>(GenPlaces), Places = Value<int>(GenPlaceCount), Roads = Value<RoadNet>(GenRoads), Farms = Value<int>(GenFarms), Woodland = Value<Woodland>(GenWood), Yards = Value<Yards>(GenYards),
            Blank = GenBlank.IsChecked == true,
        };
    }

    private void OnBlank(object sender, RoutedEventArgs e) => GenContent.Visibility = GenBlank.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;

    private async void OnGenerate(object sender, RoutedEventArgs e) => await Generate();

    private async void OnRoll(object sender, RoutedEventArgs e)
    {
        GenSeed.Text = Random.Shared.Next(1, 1_000_000).ToString();
        await Generate();
    }

    private Task Generate() => Run(L.T("Karte wird erzeugt …"), async () =>
    {
        var settings = ReadSettings();
        var style = (string)GenStyle.SelectedItem;
        _step = null;
        var made = await Task.Run(() =>
        {
            var plan = MapGenerator.Generate(settings, step => Dispatcher.BeginInvoke(() => Step(step)));
            var report = TerrainChecks.Run(plan);
            var figures = L.F($"{plan.Villages.Count} Orte · {plan.Fields.Count} Felder · {plan.Woods.Count} Wälder · {plan.Sites.Count(t => !t.Civic)} Höfe und Betriebe · ") +
                          L.F($"Höhen {report.Lowest:0}–{report.Highest:0} m") + (report.Problems.Count == 0 ? "" : L.T("\nBitte prüfen: ") + string.Join(" ", report.Problems));
            if (settings.Blank) figures = L.F($"Leere Vorlage · Höhen {report.Lowest:0}–{report.Highest:0} m\nZum Zeichnen auf „Im Editor bearbeiten“ klicken.");
            else if (Assistant.Shortfalls(plan) is { Count: > 0 } missing) figures += L.T("\nAnders als gewünscht: ") + string.Join(" ", missing);
            Dispatcher.BeginInvoke(() => Step(L.T("Karte zeichnen")));
            return new Generated(plan, style, GeneratedMap.Picture(plan, style), figures);
        });
        ShowGenerated(made);
        Status.Text = L.T("Karte erzeugt. Mit „Karte merken“ bleibt sie erhalten.");
    });

    /// <summary>The steps of a new map and how long each takes for a map of 2 km, in seconds.</summary>
    private static readonly (string Name, double Seconds)[] GenSteps =
        [(L.T("Gelände"), 0.25), (L.T("Gewässer"), 0.55), (L.T("Höhenmodell"), 0.8), (L.T("Dörfer und Straßen"), 1.1), (L.T("Felder und Wälder"), 3.1), (L.T("Karte zeichnen"), 3.0)];

    /// <summary>The loading sign lists what the generator has done already and shows how far it is.</summary>
    private void Step(string step)
    {
        var done = (BusySteps.ItemsSource as List<string>)?.ToList() ?? [];
        if (_step is not null) done.Add(_step);
        _step = step;
        BusySteps.ItemsSource = done;
        BusyText.Text = $"{char.ToUpper(step[0])}{step[1..]} …";

        int at = Array.FindIndex(GenSteps, s => s.Name == step);
        if (at < 0) return;
        double all = GenSteps.Sum(s => s.Seconds), before = GenSteps.Take(at).Sum(s => s.Seconds);
        double scale = Math.Pow(Value<int>(GenSize) / 2048.0, 2);      // larger maps take longer
        BusyStage.Text = L.F($"Schritt {at + 1} von {GenSteps.Length}");
        foreach (var bar in new[] { BusyBar, Progress })
            bar.Advance(before / all, (before + GenSteps[at].Seconds) / all, Math.Max(0.3, GenSteps[at].Seconds * scale));
    }

    private string? _step;

    private void ShowGenerated(Generated made)
    {
        _generated = made;
        GenImage.Source = Load(made.Picture);
        NoGenerated.Visibility = Visibility.Collapsed;
        GenCaption.Text = L.F($"Seed {made.Plan.Settings.Seed} · {made.Plan.Settings.Size / 1024} km");
        GenFigures.Text = made.Figures;
        KeepButton.IsEnabled = GenExportButton.IsEnabled = GenEditButton.IsEnabled = true;
        ResetGenView();
    }

    // ---------------------------------------------------------------- kept maps

    private void FillSaved()
    {
        var cards = _library.List().Select(m => new SavedCard
        {
            Map = m,
            Title = $"{NameOf(m.Settings.Landscape)} · Seed {m.Settings.Seed}",
            Line = L.F($"{m.Settings.Size / 1024} km · {m.Figures.Split('\n')[0]}"),
            Picture = File.Exists(Path.Combine(m.Folder, "karte.png"))
                ? new ImageBrush(Load(File.ReadAllBytes(Path.Combine(m.Folder, "karte.png")), 400)) { Stretch = Stretch.UniformToFill } : null,
        }).ToList();
        SavedList.ItemsSource = cards;
        NoSaved.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OnSavedSelected(this, null);
    }

    private void OnSavedSelected(object sender, SelectionChangedEventArgs? e)
    {
        if (e is not null) e.Handled = true;        // not a change of page
        OpenSaved.IsEnabled = CompareSaved.IsEnabled = RemoveSaved.IsEnabled = SavedList.SelectedItem is SavedCard;
    }

    private void OnKeep(object sender, RoutedEventArgs e)
    {
        if (_generated is not { } made) return;
        _library.Save(made.Plan.Settings, made.Style, made.Figures, made.Picture);
        FillSaved();
        Say(L.T("Karte gemerkt."));
    }

    private async void OnOpenSaved(object sender, RoutedEventArgs e)
    {
        if (SavedList.SelectedItem is not SavedCard { Map: var map }) return;
        GenSeed.Text = map.Settings.Seed.ToString();
        Select(GenSize, map.Settings.Size);
        Select(GenLandscape, map.Settings.Landscape);
        Select(GenWaters, map.Settings.Waters);
        Select(GenFarming, map.Settings.Agriculture);
        Select(GenPlaces, map.Settings.Settlements);
        Select(GenPlaceCount, map.Settings.Places);
        Select(GenFarms, map.Settings.Farms);
        Select(GenRoads, map.Settings.Roads);
        Select(GenWood, map.Settings.Woodland);
        Select(GenYards, map.Settings.Yards);
        if (GenStyle.Items.Contains(map.Style)) GenStyle.SelectedItem = map.Style;
        await Generate();
        if (map.Version != GeneratorSettings.Version)
            await Ask(L.T("Neuere Version"), L.T("Diese Karte wurde mit einer älteren Version des Generators gemerkt. Sie kann jetzt anders aussehen als das gemerkte Bild."), L.T("Verstanden"), canCancel: false);
    }

    private void OnCompare(object sender, RoutedEventArgs e)
    {
        if (SavedList.SelectedItem is not SavedCard card) return;
        CompareImage.Source = Load(File.ReadAllBytes(Path.Combine(card.Map.Folder, "karte.png")));
        CompareCaption.Text = L.F($"Gemerkt: {card.Title}");
        CompareColumn.Width = new GridLength(1, GridUnitType.Star);
        ComparePane.Visibility = Visibility.Visible;
        ResetGenView();
    }

    private void OnEndCompare(object sender, RoutedEventArgs e)
    {
        CompareColumn.Width = new GridLength(0);
        ComparePane.Visibility = Visibility.Collapsed;
        CompareImage.Source = null;
        ResetGenView();
    }

    private async void OnRemoveSaved(object sender, RoutedEventArgs e)
    {
        if (SavedList.SelectedItem is not SavedCard card) return;
        if (!await Ask(L.T("Gemerkte Karte entfernen?"), L.F($"{card.Title}\nBild und Einstellungen werden aus der Liste gelöscht. Exportierte Dateien bleiben."), L.T("Entfernen"), warning: true)) return;
        _library.Remove(card.Map);
        FillSaved();
    }

    // ---------------------------------------------------------------- into the editor

    private async void OnEditGenerated(object sender, RoutedEventArgs e) => await EditGenerated();

    private async Task EditGenerated()
    {
        if (_generated is not { } made) return;
        var s = made.Plan.Settings;
        string? project = null;
        await Run(L.T("Projekt wird angelegt …"), async () =>
        {
            var name = $"{NameOf(s.Landscape)} {s.Seed}";
            await Task.Run(() => _session.CreateGenerated(made.Plan, made.Style, name));
            project = _session.ProjectPath;
        });
        if (project is not null) await Open(project);
    }

    // ---------------------------------------------------------------- export

    private async void OnExportGenerated(object sender, RoutedEventArgs e)
    {
        if (_generated is not { } made) return;
        var dialog = new OpenFolderDialog { Title = L.T("Zielordner: darin entsteht ein neuer Ordner für die Karte") };
        if (dialog.ShowDialog(this) != true) return;
        await ExportGenerated(made, dialog.FolderName);
    }

    private Task ExportGenerated(Generated made, string target) => Run(L.T("Karte wird exportiert …"), async () =>
    {
        var s = made.Plan.Settings;
        var name = $"{s.Landscape}_{s.Waters}_{s.Size}_{s.Seed}";
        var folder = Path.Combine(target, name);
        // never over an existing export
        for (int i = 2; Directory.Exists(folder) || File.Exists(folder); i++) folder = Path.Combine(target, $"{name}_{i}");
        await Task.Run(() => GeneratedMap.Write(made.Plan, folder, made.Picture));
        Status.Text = L.F($"Exportiert: {folder}");
        Say(L.F($"Fertig exportiert: {System.IO.Path.GetFileName(folder)}"));
    });

    // ---------------------------------------------------------------- looking around

    private void ResetGenView()
    {
        _genScale.ScaleX = _genScale.ScaleY = 1;
        _genShift.X = _genShift.Y = 0;
    }

    private void OnGenZoom(object sender, MouseWheelEventArgs e)
    {
        double before = _genScale.ScaleX, after = Math.Clamp(before * (e.Delta > 0 ? 1.25 : 0.8), 1, 12);
        // the point under the mouse stays where it is
        var pane = ComparePane.Visibility == Visibility.Visible && e.GetPosition(ComparePane).X >= 0 ? ComparePane : (FrameworkElement)GenImage.Parent;
        var from = e.GetPosition(pane) - new Point(pane.ActualWidth / 2, pane.ActualHeight / 2);
        _genShift.X = from.X - (from.X - _genShift.X) * after / before;
        _genShift.Y = from.Y - (from.Y - _genShift.Y) * after / before;
        _genScale.ScaleX = _genScale.ScaleY = after;
        if (after == 1) ResetGenView();
    }

    private void OnGenDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not (Image or System.Windows.Controls.Grid or Border)) return;
        _genGrab = e.GetPosition(GenView);
        GenView.CaptureMouse();
    }

    private void OnGenMove(object sender, MouseEventArgs e)
    {
        if (_genGrab is not { } from) return;
        var at = e.GetPosition(GenView);
        _genShift.X += at.X - from.X;
        _genShift.Y += at.Y - from.Y;
        _genGrab = at;
    }

    private void OnGenUp(object sender, MouseButtonEventArgs e)
    {
        _genGrab = null;
        GenView.ReleaseMouseCapture();
    }

    // ---------------------------------------------------------------- check

    /// <summary>"--generator &lt;folder&gt;": generates, keeps, compares and exports into the folder, with pictures, then closes.</summary>
    internal async Task CheckGenerator(string folder)
    {
        Directory.CreateDirectory(folder);
        var log = new List<string>();
        void Check(string what, bool ok)
        {
            log.Add($"{(ok ? "ok    " : L.T("FEHLER"))} {what}");
            File.WriteAllLines(Path.Combine(folder, "pruefung.txt"), log);
        }
        async Task Picture(string file)
        {
            await Task.Delay(900);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Root.ActualWidth, (int)Root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(Root);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(folder, file));
            png.Save(stream);
        }
        try
        {
            await Picture("start_leer.png");
            Tabs.SelectedItem = PageAnalysis;
            await Picture("analyse_leer.png");
            Tabs.SelectedItem = PageCreator;
            await Picture("leer.png");

            // the lower cards of the settings panel
            GenYards.BringIntoView();
            await Picture("strassen.png");
            GenSeed.BringIntoView();
            var running = Generate();
            await Picture("erzeugen.png");
            await Task.Delay(2500);
            await Picture("erzeugen_spaeter.png");
            await running;
            Check("Karte erzeugt: " + GenFigures.Text, _generated is not null);
            await Picture("erzeugt.png");
            OnKeep(this, new RoutedEventArgs());
            Check("Gemerkt", SavedList.Items.Count == 1);
            GenSeed.Text = "2";
            Select(GenLandscape, Landscape.Norddeutschland);
            await Generate();
            SavedList.SelectedIndex = 0;
            OnCompare(this, new RoutedEventArgs());
            await Picture("vergleich.png");
            OnEndCompare(this, new RoutedEventArgs());
            await ExportGenerated(_generated!, Path.Combine(folder, "export"));
            Check(Status.Text, Status.Text.StartsWith("Exportiert"));
            OnOpenSaved(this, new RoutedEventArgs());
            await Task.Delay(500);
            while (_busy) await Task.Delay(200);
            Check("Gemerkte Karte wieder geöffnet", _generated!.Plan.Settings is { Seed: 1, Landscape: Landscape.Huegel });
            SavedToggle.IsChecked = true;
            await Picture("gemerkt.png");
            SavedToggle.IsChecked = false;
            // the generated map as a project: editor, a correction, the export page
            await EditGenerated();
            while (_busy) await Task.Delay(200);
            Check("Erzeugte Karte im Editor geöffnet", _session.Project.Generated && _session.Model is not null && Tabs.SelectedItem == PageEditor);
            await Picture("projekt_editor.png");
            _session.Edit(x => x.AddedPlaces.Add(new() { Kind = Core.PlaceKind.Fuel, Name = L.T("Prüfung"), X = 100, Z = 100 }));
            await Redraw();
            Check("Symbol gesetzt", _session.Data().Points.Any(p => p.Name == L.T("Prüfung")));
            _session.Project.ExportFolder = Path.Combine(folder, "projekt-export");
            Fill();
            Tabs.SelectedItem = PageExport;
            await Picture("projekt_export.png");
            await Export(_session.DdsTarget, _session.ExportDds);
            Check(Status.Text, Status.Text.EndsWith("overview.dds"));
            foreach (var (page, file) in new[] { (PageTerrain, "projekt_gelaende.png"), (PageStatistics, "projekt_statistik.png"), (PageQuality, "projekt_qualitaet.png") })
            {
                Tabs.SelectedItem = page;
                await Task.Delay(300);
                while (_busy) await Task.Delay(200);
                await Picture(file);
            }
            Check($"Statistik und Qualität: {CheckSummary.Text}", StatisticCards.Items.Count > 3 && CheckSummary.Text.Length > 0);
            if (Findings.Items.Count > 0 && Findings.Items[0] is FindingRow { At: not null })
            {
                Findings.UpdateLayout();
                OnShowFinding(new FrameworkElement { DataContext = Findings.Items[0] }, new RoutedEventArgs());
                await Task.Delay(500);
                await Picture("projekt_fundstelle.png");
                Check("Fundstelle auf der Karte", Marker.Visibility == Visibility.Visible);
            }
            await CheckRoads(Check, Picture);
            await CheckAreas(Check, Picture);
            // a road that leads nowhere is found, shown with a suggestion, and the suggestion mends it
            var spot = Enumerable.Range(-4, 9).SelectMany(x => Enumerable.Range(-4, 9).Select(z => new System.Numerics.Vector2(x, z) * 180))
                .FirstOrDefault(at => TryRoad(at));
            var way = _session.CheckWays().FirstOrDefault(f => f.Fix is not null);
            Check($"Wegenetz-Fund mit Vorschlag: {way?.Title}", way is not null);
            if (way is not null)
            {
                await Redraw();
                Tabs.SelectedItem = PageQuality;
                await Task.Delay(400);
                while (_busy) await Task.Delay(200);
                await Picture("projekt_wegenetz.png");
                int before = _session.CheckWays().Count;
                _session.MendWay(way);
                Check("Vorschlag übernommen", _session.CheckWays().Count < before);
                await Redraw();
            }

            bool TryRoad(System.Numerics.Vector2 at)
            {
                try
                {
                    _session.SetRoad(new() { Kind = Generator.RoadKind.Track, Points = [[at.X, at.Y], [at.X + 70, at.Y + 20]] });
                    if (_session.CheckWays().Any(f => f.Fix is not null)) return true;
                    _session.Undo();
                }
                catch (InvalidOperationException) { }      // ground that does not take a road: the next spot
                return false;
            }
            Tabs.SelectedItem = PageExport;
            _session.Project.Assets3D = true;
            _session.Project.AssetFolder = Path.Combine(folder, "projekt-assets");
            ShowAssets();
            Check(AssetNetworkHint.Text, AssetNet.IsEnabled);
            OnAssetExport(AssetNet, new RoutedEventArgs());
            await Task.Delay(300);
            while (_busy) await Task.Delay(200);
            Check("Straßennetz exportiert", _session.AssetsThere(network: true).Count >= 3);
            OnAssetPreview(this, new RoutedEventArgs());
            await Task.Delay(300);
            while (_busy) await Task.Delay(200);
            Check("3D-Vorschau gezeigt", AssetPreviewPanel.Visibility == Visibility.Visible && AssetRows.Children.Count >= 3);
            await ExportAssets(true, AssetKind.Track);
            Check("Einzelexport lässt Unverändertes stehen", Status.Text.Contains("unverändert"));
            AssetRows.BringIntoView();
            await Task.Delay(300);
            await Picture("export_vorschau.png");
            await Export(_session.BlueprintTarget, _session.ExportBlueprint);
            Check(Status.Text, Status.Text.EndsWith(".blueprint.json"));
            Tabs.SelectedItem = PageAnalysis;
            await Picture("projekt_analyse.png");
            Tabs.SelectedItem = PageHome;
            await Picture("projekt_dashboard.png");
            Tabs.SelectedItem = PageCreator;
            AskText.BringIntoView();
            AskText.Text = L.T("Erstelle ein norddeutsches 4x4-km-Kartenlayout mit zwei Dörfern, einem Fluss, mehreren kleinen Seen, überwiegend großen Feldern und einem Bahnhof. Seed 77");
            var last = _generated;
            OnPropose(this, new RoutedEventArgs());
            Check("Vorschlag gezeigt, noch nichts erzeugt", ProposalBox.Visibility == Visibility.Visible && ReferenceEquals(last, _generated) && GenSeed.Text != "77");
            await Picture("assistent.png");
            OnMakeProposal(this, new RoutedEventArgs());
            await Task.Delay(500);
            while (_busy) await Task.Delay(200);
            Check("Nach dem Vorschlag erzeugt: " + GenFigures.Text, _generated!.Plan.Settings is { Seed: 77, Size: 4096, Places: 2, Waters: Waters.FluesseUndSeen } && ProposalBox.Visibility == Visibility.Collapsed);
            await Picture("assistent_karte.png");
            Tabs.SelectedItem = PageCreator;
            (Width, Height) = (MinWidth, MinHeight);
            await Picture("klein.png");
            (Width, Height) = (1500, 950);
            await CheckTemplate(Check, Picture, folder);
        }
        catch (Exception e) { Check(e.ToString(), false); }
        Close();
    }
}
