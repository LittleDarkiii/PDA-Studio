using PdaStudio.Text;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PdaStudio.Core;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>One line of the list in which the user says what a material shows.</summary>
public sealed class MaterialRow
{
    public static readonly string[] All = [L.T("Automatisch"), L.T("Straße"), L.T("Feldweg"), L.T("Wasser"), L.T("Normales Objekt")];
    public string[] Choices => All;
    public required string Name { get; init; }
    public required string Info { get; init; }
    public required string Choice { get; set; }

    public static SurfaceKind? KindOf(string choice) =>
        choice == L.T("Straße") ? SurfaceKind.Road : choice == L.T("Feldweg") ? SurfaceKind.Track
        : choice == L.T("Wasser") ? SurfaceKind.Water : choice == L.T("Normales Objekt") ? SurfaceKind.None : null;

    public static string ChoiceOf(SurfaceKind kind) => kind switch
    {
        SurfaceKind.Road => L.T("Straße"), SurfaceKind.Track => L.T("Feldweg"), SurfaceKind.Water => L.T("Wasser"), _ => L.T("Normales Objekt"),
    };
}

public partial class MainWindow : Window
{
    private const string Title_ = "PDA Studio";   // window title in the task bar
    private readonly Session _session;
    private readonly string _home;
    private bool _filling;          // true while the controls are set from the project
    private bool _busy;

    public MainWindow(string home)
    {
        InitializeComponent();
        VersionText.Text = L.F($"Version {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}");
        _home = home;
        _session = new Session(home);
        _ui = UiSettings.Load(home);
        // the captions above the parts of the sidebar
        PageHome.Uid = L.T("START");
        PageAnalysis.Uid = L.T("PROJEKT");
        PageCreator.Uid = L.T("NEUE MAP");
        LanguageGerman.IsChecked = !L.IsEnglish;
        LanguageEnglish.IsChecked = L.IsEnglish;
        BuildShell();
        BuildEditor();
        BuildGenerator();
        DrawHero();
        FillThemes();
        Fill();
    }

    // ---------------------------------------------------------------- opening

    public Task Open(string path) => Run(L.T("Map wird gelesen (etwa 10 bis 20 Sekunden) …"), async () =>
    {
        if (path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)) _session.OpenProject(path);
        else _session.OpenMap(path);
        ResetView();
        Fill();
        await AnalyzeAndDraw();
        Tabs.SelectedItem = PageEditor;
    });

    private async Task AnalyzeAndDraw()
    {
        ShowModel(null);
        await Task.Run(_session.Analyze);
        ShowModel(_session.Model);
        await Draw();
        if (!_session.Project.Generated && !_session.GameReadable)
            _ = ShowError(L.T("Der Spielordner ist nicht lesbar. Deshalb fehlen auf der Karte Gebäude und Orte aus dem Grundspiel.\n\n") +
                          L.T("Wähle auf der Startseite den Installationsordner von Farming Simulator 25 und lies die Map neu ein. ") +
                          L.T("Ist dein Spielordner nur eine Verknüpfung, wähle den echten Ordner."));
    }

    private async Task Draw()
    {
        if (_session.Model is null) return;
        do
        {
            _again = false;
            var work = _session.PreparePreview();
            var png = await Task.Run(work);
            _session.Save();
            ShowPicture(png);
        }
        while (_again);       // something was changed while drawing
        RefreshSelection();
    }

    /// <summary>One piece of work at a time, with progress bar; errors are shown instead of ending the program.</summary>
    private async Task Run(string status, Func<Task> work, bool blockAll = true)
    {
        if (_busy) return;
        _busy = true;
        // while only the picture is redrawn, the editor stays usable
        if (blockAll) Tabs.IsEnabled = false;
        StartBars();
        Progress.Visibility = Visibility.Visible;
        Status.Text = BusyText.Text = status;
        BusySteps.ItemsSource = null;
        if (blockAll) Busy.Visibility = Visibility.Visible;
        else Drawing.Visibility = Visibility.Visible;
        try
        {
            await work();
            if (Status.Text == status) Status.Text = L.T("Fertig. Das Projekt ist gespeichert.");
        }
        catch (Exception e)
        {
            Status.Text = L.T("Das hat nicht geklappt.");
            Fill();
            _ = ShowError(e.Message);
        }
        finally
        {
            _busy = false;
            _clock.Stop();
            Tabs.IsEnabled = true;
            Progress.Visibility = Visibility.Collapsed;
            Busy.Visibility = Drawing.Visibility = Visibility.Collapsed;
        }
    }

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Stopwatch _since = new();

    /// <summary>Both loading bars start anew; the loading sign counts the seconds.</summary>
    private void StartBars()
    {
        Progress.Unknown();
        BusyBar.Unknown();
        BusyStage.Text = BusyTime.Text = "";
        _since.Restart();
        if (!_clockWired) { _clock.Tick += (_, _) => ShowTime(); _clockWired = true; }
        _clock.Start();
    }

    private bool _clockWired;

    private void ShowTime()
    {
        string share = BusyBar.Share > 0 ? $"{BusyBar.Share:P0} · " : "";
        BusyTime.Text = _since.Elapsed.TotalSeconds < 1 ? share.TrimEnd(' ', '·') : $"{share}{(int)_since.Elapsed.TotalSeconds} s";
    }

    // ---------------------------------------------------------------- showing

    private void Fill()
    {
        _filling = true;
        var p = _session.Project;
        bool open = _session.ProjectPath is not null;
        Title = open ? $"{Title_} – {Path.GetFileNameWithoutExtension(_session.ProjectPath)}" : Title_;
        var source = p.Generated ? L.T("Erzeugte Karte (gespeichert neben dem Projekt)") : L.F($"Map: {p.MapPath}");
        ProjectInfo.Text = open ? L.F($"{source}\nProjekt (wird automatisch gespeichert): {_session.ProjectPath}") : L.T("Noch keine Map geöffnet.");
        AgainText.Text = p.Generated ? L.T("Karte neu laden") : L.T("Map neu einlesen");
        AnalysisTitle.Text = p.Generated ? L.T("Erzeugte Karte") : L.T("Bestehende Map");
        AnalysisLead.Text = p.Generated ? L.T("Das enthält deine erzeugte Karte.") : L.T("Das wurde in deiner Map gefunden. Prüfe die Hinweise, bevor du exportierst.");
        FigRoadsNote.Text = p.Generated ? L.T("Straßen und Feldwege") : L.T("Modelle gelesen");
        MaterialCard.Visibility = TargetHint.Visibility = p.Generated ? Visibility.Collapsed : Visibility.Visible;
        // a generated map has no original mod: no test mod, but its own terrain data
        TestModButton.Visibility = p.Generated ? Visibility.Collapsed : Visibility.Visible;
        MapDataButton.Visibility = p.Generated ? Visibility.Visible : Visibility.Collapsed;
        DdsText.Text = p.Generated ? L.T("PDA-Datei (overview.dds)") : L.T("Nur die PDA-Datei (DDS)");
        GameHint.Text = p.Generated
            ? L.T("Die PDA-Datei mit 4096 × 4096 Pixeln für deine neue Map. Dazu die Daten für den GIANTS Editor: Höhenmodell, Hintergrund, Bauplan und Plan.")
            : L.T("Der Test-Mod ist eine Kopie der Map mit deiner neuen PDA, als ZIP mit dem Zusatz _PDATest. Du kopierst sie selbst in deinen Mods-Ordner.");
        TitleProject.Text = open ? System.IO.Path.GetFileNameWithoutExtension(_session.ProjectPath) : "";
        TitleChip.Visibility = CurrentPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SaveAs.IsEnabled = Again.IsEnabled = open;
        GameInfo.Text = _session.GameFolder ?? L.T("Nicht gefunden. Ohne Spielordner fehlen Gebäude und Teile aus dem Grundspiel.");
        GameState.Text = _session.GameFolder is null ? L.T("nicht gefunden") : "verbunden";
        GameDot.Fill = (Brush)FindResource(_session.GameFolder is null ? "Sand" : "Accent");
        FillDashboard();

        Styles.Items.Clear();
        foreach (var name in MapStyle.Presets.Keys) Styles.Items.Add(name);
        if (!MapStyle.Presets.ContainsKey(p.Style)) Styles.Items.Add(p.Style);
        Styles.SelectedItem = Styles.Items.Cast<string>().First(s => s.Equals(p.Style, StringComparison.OrdinalIgnoreCase));

        Numbers.IsChecked = p.FieldNumbers;
        Borders.IsChecked = p.FarmlandBorders;
        Symbols.IsChecked = p.Symbols;
        ExportNumbers.IsChecked = p.ExportFieldNumbers;
        ExportSymbols.IsChecked = p.ExportSymbols;
        FillEditor();
        Target.Text = p.ExportFolder ?? L.T("Noch keiner gewählt.");
        ShowAssets();

        if (_session.Preview is { } png) ShowPicture(png);
        else { Map.Source = ExportPreview.Source = null; NoMap.Visibility = Visibility.Visible; }
        _filling = false;
    }

    private void ShowModel(MapModel? model)
    {
        Facts.ItemsSource = model?.Report.Facts.ToList();
        Warnings.ItemsSource = model?.Report.Warnings.ToList();
        Places.ItemsSource = model?.Report.Places.ToList();
        AnalysisEmpty.Visibility = _session.ProjectPath is null ? Visibility.Visible : Visibility.Collapsed;
        AnalysisContent.Visibility = _session.ProjectPath is null ? Visibility.Collapsed : Visibility.Visible;
        FigFields.Text = model?.Fields.Count.ToString("N0") ?? "–";
        FigPlaces.Text = model?.Places.Count.ToString("N0") ?? "–";
        FigRoads.Text = model is null ? "–" : $"{model.Report.Facts.GetValueOrDefault(L.T("Straßen-Modelle"), "0")} + {model.Report.Facts.GetValueOrDefault(L.T("Weg-Modelle"), "0")}";
        FigSize.Text = model?.Size.ToString("N0") ?? "–";
        Missing.ItemsSource = model?.Report.MissingObjects.Select(p => $"{p.Value}×  {p.Key}").ToList();
        FillMaterials(model);
    }

    private void ShowPicture(byte[] png)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        Map.Source = ExportPreview.Source = image;
        ShowAssets();           // drawn roads change what can be exported
        NoMap.Visibility = Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- dashboard

    private async void OnOpenZip(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = L.T("Map-Mod (*.zip)|*.zip"), Title = L.T("Map öffnen") };
        if (dialog.ShowDialog(this) == true) await Open(dialog.FileName);
    }

    private async void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Map-Ordner öffnen (mit modDesc.xml)") };
        if (dialog.ShowDialog(this) == true) await Open(dialog.FolderName);
    }

    private async void OnOpenProject(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = L.T("PDA-Studio-Projekt (*.pdaproj)|*.pdaproj"), InitialDirectory = Directory.Exists(_home) ? _home : "" };
        if (dialog.ShowDialog(this) == true) await Open(dialog.FileName);
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) await Open(files[0]);
    }

    private async void OnSaveAs(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = L.T("PDA-Studio-Projekt (*.pdaproj)|*.pdaproj"), FileName = Path.GetFileName(_session.ProjectPath) };
        if (dialog.ShowDialog(this) == true)
            await Run(L.T("Projekt wird gespeichert …"), () => { _session.SaveAs(dialog.FileName!); Fill(); Say(L.T("Projekt gespeichert.")); return Task.CompletedTask; });
    }

    private async void OnAnalyzeAgain(object sender, RoutedEventArgs e) => await Run(L.T("Map wird neu gelesen …"), AnalyzeAndDraw);

    private async void OnGameFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Installationsordner von Farming Simulator 25") };
        if (dialog.ShowDialog(this) != true) return;
        await Run(L.T("Spielordner wird übernommen …"), async () =>
        {
            _session.SetGameFolder(dialog.FolderName);
            Fill();
            if (_session.ProjectPath is not null) await AnalyzeAndDraw();
        });
    }

    // ---------------------------------------------------------------- export

    private void OnExportFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Zielordner für den Export") };
        if (dialog.ShowDialog(this) != true) return;
        _session.Project.ExportFolder = dialog.FolderName;
        _session.Save();
        Fill();
    }

    private void OnAssetOption(object sender, RoutedEventArgs e)
    {
        if (_filling || _session.ProjectPath is null) return;
        var p = _session.Project;
        (p.Assets3D, p.AssetRoad, p.AssetTrack) = (Assets3D.IsChecked == true, AssetRoad.IsChecked == true, AssetTrack.IsChecked == true);
        p.AssetBridge = AssetBridge.IsChecked == true;
        (p.AssetTrees, p.AssetLamps, p.AssetShrines) = (AssetTrees.IsChecked == true, AssetLamps.IsChecked == true, AssetShrines.IsChecked == true);
        (p.AssetSidewalks, p.AssetHouses) = (AssetSidewalks.IsChecked == true, AssetHouses.IsChecked == true);
        p.SidewalksAtHouses = SidewalksAtHouses.IsChecked == true;
        p.DecoHouses = DecoHouses.IsChecked == true;
        _session.Save();
        ShowAssets();
    }

    private void ShowAssets()
    {
        var p = _session.Project;
        View3DButton.Visibility = View3DTerrain.Visibility = p.Generated && _session.Plan is not null ? Visibility.Visible : Visibility.Collapsed;
        SourcesText.Text = _session.Sources ?? "";
        SourcesCard.Visibility = _session.Sources is null ? Visibility.Collapsed : Visibility.Visible;
        (Assets3D.IsChecked, AssetRoad.IsChecked, AssetTrack.IsChecked) = (p.Assets3D, p.AssetRoad, p.AssetTrack);
        AssetBridge.IsChecked = p.AssetBridge;
        (AssetTrees.IsChecked, AssetLamps.IsChecked, AssetShrines.IsChecked) = (p.AssetTrees, p.AssetLamps, p.AssetShrines);
        (AssetSidewalks.IsChecked, AssetHouses.IsChecked) = (p.AssetSidewalks, p.AssetHouses);
        SidewalksAtHouses.IsChecked = p.SidewalksAtHouses;
        DecoHouses.IsChecked = p.DecoHouses;
        AssetSettings.Visibility = p.Assets3D ? Visibility.Visible : Visibility.Collapsed;
        // offered only with the Real World tab, which is switched off; a project that has it set can still undo it
        FitPanel.Visibility = p.Generated && p.FitMap is not null ? Visibility.Visible : Visibility.Collapsed;
        FitClear.Visibility = p.FitMap is null ? Visibility.Collapsed : Visibility.Visible;
        FitText.Text = p.FitMap is null ? "" : L.F($"Das Straßennetz wird auf das Gelände dieser Map gelegt: {p.FitMap}");
        AssetTarget.Text = _session.AssetTargetFolder ?? L.T("Noch kein Ordner gewählt.");
        bool ready = p.AssetFolder is not null && (p.AssetRoad || p.AssetTrack);
        var network = _session.AssetNetwork();
        AssetExport.IsEnabled = ready;
        AssetPreviewPanel.Visibility = Visibility.Collapsed;          // it showed the state before
        AssetNet.IsEnabled = p.AssetFolder is not null && (p.AssetRoad || p.AssetTrack || p.AssetBridge || p.AssetTrees || p.AssetLamps || p.AssetShrines || p.AssetSidewalks || p.AssetHouses) && network is not null;
        AssetShow.IsEnabled = network is not null && (p.AssetRoad || p.AssetTrack || p.AssetBridge || p.AssetTrees || p.AssetLamps || p.AssetShrines || p.AssetSidewalks || p.AssetHouses);
        AssetNetworkHint.Text = network is null
            ? p.Generated ? L.T("Diese Karte ist noch nicht geladen.") : L.T("Auf vorhandenen Maps entstehen Modelle nur für selbst eingezeichnete Straßen. Noch ist keine eingezeichnet.")
            : p.Generated ? L.F($"{network.Roads.Count} Straßen und Wege der erzeugten Karte.") : L.F($"{network.Roads.Count} von dir eingezeichnete Straßen und Wege.");
    }

    private async void OnFitMap(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = L.T("Die i3d der Map wählen"), Filter = "i3d (*.i3d)|*.i3d" };
        if (_busy || _session.ProjectPath is null || dialog.ShowDialog(this) != true) return;
        TerrainFit.Fit? fit = null;
        await Run(L.T("Gelände wird verglichen …"), async () => fit = await Task.Run(() => _session.FitTo(dialog.FileName).Fit));
        if (fit is null) return;          // failed: Run has said why
        _session.Project.FitMap = dialog.FileName;
        _session.Save();
        ShowAssets();
        FitText.Text += "\n" + L.F($"Gedreht um {fit.Degrees:0.0}°, verschoben um {fit.Shift.Length():0} m, Übereinstimmung {100 * fit.Correlation:0.0} %. Die exportierten Dateien kommen ohne eigene Drehung auf Position 0 0 0.");
    }

    private void OnFitClear(object sender, RoutedEventArgs e)
    {
        _session.Project.FitMap = null;
        _session.Save();
        ShowAssets();
    }

    private void OnAssetFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Ordner für die 3D-Assets") };
        if (_session.ProjectPath is null || dialog.ShowDialog(this) != true) return;
        _session.Project.AssetFolder = dialog.FolderName;
        _session.Save();
        ShowAssets();
    }

    private async void OnAssetExport(object sender, RoutedEventArgs e) =>
        await ExportAssets((string?)((FrameworkElement)sender).Tag == "net", null);

    private async Task ExportAssets(bool net, AssetKind? only)
    {
        if (_busy || _session.ProjectPath is null) return;
        try
        {
            _session.HouseDesigns = HallCollection.Load(_home).Buildings;
            I3dAssets.Prepared? prepared = null;
            await Run(L.T("3D-Assets werden gebaut …"), async () => prepared = await Task.Run(() => _session.PrepareAssets(net, only)));
            if (prepared is null) return;          // failed: Run has said why
            // files that would stay the same are kept, so only changed ones are asked about
            var replaced = prepared.Replaced;
            if (replaced.Count > 0 && !await Ask(L.T("Dateien ersetzen?"), L.T("Diese Dateien gibt es schon mit anderem Inhalt:\n") + string.Join("\n", replaced), L.T("Ersetzen"), warning: true))
            {
                Status.Text = L.T("Nicht exportiert.");
                return;
            }
            int? kept = null;
            await Run(L.T("3D-Assets werden geschrieben …"), async () => kept = await Task.Run(prepared.Write));
            if (kept is null) return;
            _session.WriteSources(_session.AssetTargetFolder!);
            var notes = prepared.Notes.ToList();
            if (kept > 0) notes.Add(kept == 1 ? L.T("1 Datei war unverändert") : L.F($"{kept} Dateien waren unverändert"));
            Status.Text = L.F($"Gespeichert in {_session.AssetTargetFolder}") + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : "");
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            await ShowError(error.Message);
        }
    }

    private async void OnAssetPreview(object sender, RoutedEventArgs e)
    {
        if (_busy || _session.ProjectPath is null) return;
        AssetPreview.Result? result = null;
        await Run(L.T("Vorschau wird gezeichnet …"), async () => result = await Task.Run(_session.PreviewAssets));
        if (result is null) return;
        AssetPicture.Source = Load(result.Png);
        AssetRows.Children.Clear();
        foreach (var line in result.Lines)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var single = new Button { Content = L.T("Nur diese exportieren"), IsEnabled = line.Any && _session.Project.AssetFolder is not null };
            single.Click += async (_, _) => await ExportAssets(true, line.Kind);
            DockPanel.SetDock(single, Dock.Right);
            row.Children.Add(single);
            row.Children.Add(new TextBlock { Text = $"{line.Name}: {line.Amount}", VerticalAlignment = VerticalAlignment.Center });
            AssetRows.Children.Add(row);
        }
        AssetPreviewPanel.Visibility = Visibility.Visible;
    }

    private void OnShowFolder(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(_session.Project.ExportFolder))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetFullPath(_session.Project.ExportFolder!)}\""));
        else Status.Text = L.T("Den Ordner gibt es noch nicht. Er entsteht beim ersten Export.");
    }

    private async Task Export(Func<string> target, Func<string> write) => await Run(L.T("Export läuft …"), async () =>
    {
        var file = target();
        if (File.Exists(file))
        {
            Busy.Visibility = Visibility.Collapsed;
            if (!await Ask(L.T("Datei ersetzen?"), L.F($"Diese Datei gibt es schon:\n{file}"), L.T("Ersetzen"), warning: true))
            {
                Status.Text = L.T("Nicht exportiert.");
                return;
            }
            Busy.Visibility = Visibility.Visible;
        }
        var written = await Task.Run(write);
        _session.WriteSources(Path.GetDirectoryName(written)!);
        Status.Text = L.F($"Exportiert: {written}");
        Say(L.F($"Fertig exportiert: {System.IO.Path.GetFileName(written)}"));
    });

    private void OnCopySources(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(SourcesText.Text);
            Status.Text = L.T("Quellenangabe kopiert.");
        }
        catch (System.Runtime.InteropServices.ExternalException) { Status.Text = L.T("Die Zwischenablage ist gerade belegt. Bitte noch einmal."); }
    }

    private async void On3DView(object sender, RoutedEventArgs e)
    {
        if (_busy || _session.Plan is not { } plan) return;
        Preview3D? view = await Build3D(plan);
        view?.Show();
    }

    private async Task<Preview3D?> Build3D(PdaStudio.Generator.WorldPlan plan)
    {
        Preview3D? view = null;
        await Run(L.T("3D-Ansicht wird gebaut …"), async () =>
        {
            var picture = Load(await Task.Run(() => _session.RenderExport(4096)));
            view = new Preview3D(plan, picture, System.IO.Path.GetFileNameWithoutExtension(_session.ProjectPath!)) { Owner = this };
        });
        return view;
    }

    private async void OnMapData(object sender, RoutedEventArgs e) => await Run(L.T("Daten für den GIANTS Editor werden geschrieben …"), async () =>
    {
        var folder = await Task.Run(_session.ExportMapData);
        _session.WriteSources(folder);
        Status.Text = L.F($"Exportiert: {folder}");
        Say(L.F($"Fertig exportiert: {Path.GetFileName(folder)}"));
    });

    private async void OnTestMod(object sender, RoutedEventArgs e) => await Export(_session.TestModTarget, () => _session.ExportTestMod(overwrite: true));
    private async void OnDds(object sender, RoutedEventArgs e) => await Export(_session.DdsTarget, _session.ExportDds);
    private async void OnPng4096(object sender, RoutedEventArgs e) => await Export(() => _session.PngTarget(4096), () => _session.ExportPng(4096));
    private async void OnPng2048(object sender, RoutedEventArgs e) => await Export(() => _session.PngTarget(2048), () => _session.ExportPng(2048));
}
