using PdaStudio.Text;
using System.Text.Json;
using System.Xml.Linq;
using PdaStudio.Analysis;
using PdaStudio.Core;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>
/// What the program window does, without the window: open a map or project, analyse, draw, export, and save the
/// project automatically. The map is opened only for the duration of an operation, so it is never kept locked.
/// </summary>
public sealed class Session
{
    private sealed record Settings(List<string> Recent, string? GameFolder);

    private readonly string _home;
    private byte[]? _preview;

    public ProjectData Project { get; private set; } = new();
    public string? ProjectPath { get; private set; }
    public MapModel? Model { get; private set; }
    /// <summary>The generated map of the open project; null for an existing map or before it is read.</summary>
    public WorldPlan? Plan { get; private set; }
    public byte[]? Preview => _preview;
    public List<string> Recent { get; }
    public string? GameFolder { get; private set; }

    /// <param name="home">Where projects and settings are kept.</param>
    public Session(string home)
    {
        _home = home;
        Settings? settings = null;
        try { settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile), ProjectFile.Json); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        Recent = settings?.Recent?.Where(File.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [];
        GameFolder = settings?.GameFolder ?? FindGame();
    }

    private string SettingsFile => Path.Combine(_home, "einstellungen.json");

    public static string? FindGame() =>
        new[] { @"C:\Program Files (x86)\Farming Simulator 2025", @"C:\Farming Simulator 2025", @"D:\Farming Simulator 2025", @"H:\Farming Simulator 2025",
                @"C:\Program Files (x86)\Steam\steamapps\common\Farming Simulator 25" }
            .FirstOrDefault(d => Directory.Exists(Path.Combine(d, "data")));

    public void SetGameFolder(string folder)
    {
        if (!Directory.Exists(Path.Combine(folder, "data")))
            throw new ArgumentException(L.T("In diesem Ordner gibt es keinen Unterordner \"data\". Bitte den Installationsordner des Spiels wählen."));
        GameFolder = Project.GameFolder = folder;
        SaveSettings();
        Save();
    }

    /// <summary>A map ZIP or folder. A project of the same map that exists already is continued.</summary>
    public void OpenMap(string map)
    {
        map = Path.GetFullPath(map);
        CheckIsMap(map);        // before anything of the current project is replaced or saved
        var name = Path.GetFileNameWithoutExtension(map.TrimEnd('\\', '/'));
        var path = Path.Combine(_home, name + ProjectFile.Extension);
        for (int i = 2; File.Exists(path); i++)
        {
            if (string.Equals(TryLoad(path)?.MapPath, map, StringComparison.OrdinalIgnoreCase)) { OpenProject(path); return; }
            path = Path.Combine(_home, $"{name} ({i}){ProjectFile.Extension}");
        }
        Project = new ProjectData { MapPath = map, GameFolder = GameFolder, ExportFolder = Path.Combine(_home, "Export", name) };
        ProjectPath = path;
        Model = null;
        Plan = null;
        _preview = null;
        _undo.Clear();
        Save();
        Remember(path);
        Watch();
    }

    /// <summary>A new project for a generated map. Its map is kept in a file of its own, beside the project.</summary>
    public void CreateGenerated(WorldPlan plan, string style, string name)
    {
        name = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim();
        Directory.CreateDirectory(_home);
        string path = Path.Combine(_home, name + ProjectFile.Extension);
        // never over a project that exists, nor over the map of one
        for (int i = 2; File.Exists(path) || File.Exists(Path.ChangeExtension(path, PlanStore.Extension)); i++)
            path = Path.Combine(_home, $"{name} ({i}){ProjectFile.Extension}");
        var planPath = Path.ChangeExtension(path, PlanStore.Extension);
        PlanStore.Save(planPath, plan);

        Project = new ProjectData
        {
            PlanFile = Path.GetFileName(planPath), Style = style, GameFolder = GameFolder, FieldNumbers = true,
            ExportFolder = Path.Combine(_home, "Export", Path.GetFileNameWithoutExtension(path)),
            Edits = new MapEdits { Labels = GeneratedMap.VillageLabels(plan) },
        };
        ProjectPath = path;
        Model = null;
        Plan = null;
        _preview = null;
        _undo.Clear();
        Save();
        Remember(path);
        Watch();
    }

    private string PlanPath => Path.Combine(Path.GetDirectoryName(ProjectPath)!, Path.GetFileName(Project.PlanFile)!);

    private static void CheckIsMap(string path)
    {
        var choose = L.T(" Bitte die ZIP-Datei oder den Ordner eines Map-Mods wählen.");
        try
        {
            using var source = new MapSource(path, null);
            if (!source.Exists("modDesc.xml")) throw new InvalidDataException(L.T("Hier gibt es keine modDesc.xml.") + choose);
            using var stream = new MemoryStream(source.Read("modDesc.xml"));
            if (XDocument.Load(stream).Root?.Element("maps")?.Element("map") is null)
                throw new InvalidDataException(L.T("Dieser Mod enthält keine Map.") + choose);
        }
        catch (InvalidDataException e) when (!e.Message.EndsWith(choose))
        {
            throw new InvalidDataException(L.T("Die Datei ist keine lesbare ZIP-Datei.") + choose);
        }
        catch (System.Xml.XmlException) { throw new InvalidDataException(L.T("Die modDesc.xml ist nicht lesbar.")); }
    }

    private static ProjectData? TryLoad(string path)
    {
        try { return ProjectFile.Load(path).Data; }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { return null; }
    }

    public void OpenProject(string path)
    {
        var (data, preview) = ProjectFile.Load(path);
        Project = data;
        ProjectPath = Path.GetFullPath(path);
        Model = null;
        Plan = null;
        _undo.Clear();
        _preview = preview;
        if (data.GameFolder is not null) GameFolder = data.GameFolder;
        Remember(ProjectPath);
        Watch();
    }

    /// <summary>Keeps a copy under another name and continues with that one.</summary>
    public void SaveAs(string path)
    {
        if (Project.Generated)
        {
            // the copy gets its own map file, so that both projects stand on their own
            var copy = Path.ChangeExtension(Path.GetFullPath(path), PlanStore.Extension);
            if (!copy.Equals(PlanPath, StringComparison.OrdinalIgnoreCase)) File.Copy(PlanPath, copy, overwrite: true);
            Project.PlanFile = Path.GetFileName(copy);
        }
        else PdaExporter.CheckTarget(Project.MapPath, Path.GetDirectoryName(Path.GetFullPath(path))!);
        var versions = VersionStore.List(ProjectPath ?? path);
        ProjectPath = Path.GetFullPath(path);
        if (versions.Count > 0 && !VersionStore.Folder(ProjectPath).Equals(Path.GetDirectoryName(versions[0].File), StringComparison.OrdinalIgnoreCase))
        {
            // the copy takes the history with it
            Directory.CreateDirectory(VersionStore.Folder(ProjectPath));
            foreach (var version in versions) File.Copy(version.File, Path.Combine(VersionStore.Folder(ProjectPath), Path.GetFileName(version.File)), overwrite: true);
        }
        Save();
        Remember(ProjectPath);
    }

    // ---------------------------------------------------------------- corrections

    private readonly Stack<string> _undo = new();

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Applies a correction, remembers how to take it back and saves the project.</summary>
    public void Edit(Action<MapEdits> change)
    {
        var before = JsonSerializer.Serialize(Project.Edits, ProjectFile.Json);
        change(Project.Edits);
        if (JsonSerializer.Serialize(Project.Edits, ProjectFile.Json) == before) return;
        _undo.Push(before);
        Save();
    }

    public void Undo()
    {
        if (!_undo.TryPop(out var before)) return;
        Project.Edits = JsonSerializer.Deserialize<MapEdits>(before, ProjectFile.Json)!;
        Save();
    }

    /// <summary>What the dashboard shows about one of the recent projects.</summary>
    public sealed record Summary(string Path, string Name, DateTime Changed, byte[]? Preview, ProjectStats? Stats, string Style);

    public List<Summary> Summaries()
    {
        var result = new List<Summary>();
        foreach (var path in Recent)
        {
            try
            {
                var (data, preview) = ProjectFile.Load(path);
                result.Add(new Summary(path, System.IO.Path.GetFileNameWithoutExtension(path), File.GetLastWriteTime(path), preview, data.Stats, data.Style));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { }
        }
        return result;
    }

    private static double Area(System.Numerics.Vector2[] o)
    {
        double sum = 0;
        for (int i = 0, j = o.Length - 1; i < o.Length; j = i++) sum += (double)o[j].X * o[i].Y - (double)o[i].X * o[j].Y;
        return Math.Abs(sum) / 2;
    }

    public float WorldOf(double fraction) => (float)((fraction - 0.5) * (Model?.Size ?? 0));

    /// <summary>What lies under a point of the preview. <see cref="Places"/> holds more than one key for shared storage.</summary>
    public sealed record Hit(IReadOnlyList<string> Places, string? Label, PlaceKind Kind, double X, double Y);

    /// <summary>The symbols as drawn, with their keys; positions are fractions 0..1 of the map.</summary>
    public List<Hit> SymbolHits(int pixels = 2048)
    {
        var result = new List<Hit>();
        if (Model is not { } model || !Project.Symbols) return result;
        float scale = pixels / model.Size;
        SKPoint P(float x, float z) => new((x + model.Size / 2) * scale, (z + model.Size / 2) * scale);
        var edits = Project.Edits;
        var style = edits.Apply(MapStyle.Load(Project.Style));
        // one list, so that the drawn places are the very objects whose keys we know
        var all = edits.PlacesOf(model);
        var visible = MapRenderer.Visible(all.Select(p => p.Place), style);
        float radius = PlaceSymbols.Radius(pixels, style.SymbolSize * edits.SymbolSize);
        foreach (var badge in PlaceSymbols.Layout(visible, radius, P))
            result.Add(new Hit(badge.All.Select(b => all.First(k => ReferenceEquals(k.Place, b)).Key).ToList(), null,
                               badge.Kind, badge.At.X / pixels, badge.At.Y / pixels));
        return result;
    }

    /// <summary>The symbol or label under a point of the preview, given as fractions 0..1 of its width and height.</summary>
    public Hit? HitTest(double fx, double fy, int pixels = 2048)
    {
        if (Model is not { } model) return null;
        var edits = Project.Edits;
        if (edits.Shows(MapLayer.Labels))
            foreach (var label in Enumerable.Reverse(edits.Labels))
            {
                double x = 0.5 + label.X / model.Size, y = 0.5 + label.Z / model.Size;
                float height = Math.Max(12, pixels / 75f) * label.Size;
                if (Math.Abs(fx - x) * pixels < height * 0.3f * label.Text.Length + 6 && Math.Abs(fy - y) * pixels < height * 0.7f)
                    return new Hit([], label.Id, default, x, y);
            }

        var symbols = SymbolHits(pixels);
        if (symbols.Count == 0) return null;
        var style = edits.Apply(MapStyle.Load(Project.Style));
        double radius = PlaceSymbols.Radius(pixels, style.SymbolSize * edits.SymbolSize) * 1.2 / pixels;
        // the symbol drawn last lies on top
        return Enumerable.Reverse(symbols).FirstOrDefault(h => Math.Sqrt(Math.Pow(h.X - fx, 2) + Math.Pow(h.Y - fy, 2)) <= radius);
    }

    /// <summary>The number of the field under a point of the preview, with the key under which it is edited.</summary>
    public (string Key, int Number)? FieldAt(double fx, double fy)
    {
        if (Model is not { } model) return null;
        var (x, z) = (WorldOf(fx), WorldOf(fy));
        foreach (var field in model.Fields)
        {
            bool inside = false;
            var o = field.Outline;
            for (int i = 0, j = o.Length - 1; i < o.Length; j = i++)
                if (o[i].Y > z != o[j].Y > z && x < (o[j].X - o[i].X) * (z - o[i].Y) / (o[j].Y - o[i].Y) + o[i].X) inside = !inside;
            if (!inside) continue;
            var key = MapEdits.KeyOf(field);
            return (key, Project.Edits.Fields.GetValueOrDefault(key)?.Number ?? field.Number);
        }
        return null;
    }

    public void Save()
    {
        if (ProjectPath is null) return;
        // before the first change since opening is written down, the state from before is kept as a version
        if (_opened is { } opened && VersionStore.Fingerprint(Project) != VersionStore.Fingerprint(opened.Data))
        {
            _opened = null;
            var newest = VersionStore.List(ProjectPath).FirstOrDefault();
            if (newest is null || VersionStore.Fingerprint(newest.Data) != VersionStore.Fingerprint(opened.Data))
                VersionStore.Add(ProjectPath, opened.Data, opened.Preview, opened.OwnStyle, new VersionInfo(L.T("Stand beim Öffnen"), DateTime.Now, Automatic: true));
        }
        // a new project has its first picture only after the map was read
        else if (_opened is { Preview: null } unseen && _preview is not null) _opened = (unseen.Data, _preview, unseen.OwnStyle);
        ProjectFile.Save(ProjectPath, Project, _preview);
    }

    // ---------------------------------------------------------------- versions

    private (ProjectData Data, byte[]? Preview, string? OwnStyle)? _opened;

    private void Watch() => _opened = (VersionStore.Copy(Project), _preview, VersionStore.OwnStyleOf(Project));

    private string Open => ProjectPath ?? throw new InvalidOperationException(L.T("Es ist kein Projekt geöffnet."));

    public List<MapVersion> Versions() => ProjectPath is null ? [] : VersionStore.List(ProjectPath);

    public void CreateVersion(string name)
    {
        name = name.Trim();
        if (name.Length == 0) name = L.F($"Stand vom {DateTime.Now:dd.MM.yyyy HH:mm}");
        VersionStore.Add(Open, VersionStore.Copy(Project), _preview, VersionStore.OwnStyleOf(Project), new VersionInfo(name, DateTime.Now, Automatic: false));
    }

    /// <summary>Takes over the choices of a version; the present state is kept as a version first.</summary>
    /// <returns>True if the map has to be read again because materials are assigned differently.</returns>
    public bool RestoreVersion(string file)
    {
        var version = VersionStore.Read(file);
        var old = version.Data;
        if (VersionStore.Fingerprint(old) == VersionStore.Fingerprint(Project)) return false;
        VersionStore.Add(Open, VersionStore.Copy(Project), _preview, VersionStore.OwnStyleOf(Project),
            new VersionInfo(L.F($"Vor dem Zurückholen von „{version.Info.Name}“"), DateTime.Now, Automatic: true));
        _opened = null;

        bool materials = !old.Edits.Materials.OrderBy(m => m.Key).SequenceEqual(Project.Edits.Materials.OrderBy(m => m.Key));
        var style = old.Style;
        if (version.OwnStyle is not null && (!File.Exists(style) || File.ReadAllText(style) != version.OwnStyle))
        {
            // the own style file has changed since: the old one is put beside the versions, the file stays as it is
            style = Path.ChangeExtension(version.File, ".stil.json");
            File.WriteAllText(style, version.OwnStyle);
        }
        Project.Style = style;
        (Project.FieldNumbers, Project.FarmlandBorders, Project.Symbols) = (old.FieldNumbers, old.FarmlandBorders, old.Symbols);
        (Project.ExportFieldNumbers, Project.ExportSymbols) = (old.ExportFieldNumbers, old.ExportSymbols);
        Project.Edits = old.Edits;
        _preview = version.Preview;
        _undo.Clear();
        Save();
        return materials;
    }

    public void RenameVersion(string file, string name)
    {
        if (name.Trim().Length > 0) VersionStore.Rename(file, name.Trim());
    }

    public void DeleteVersion(string file) => File.Delete(file);

    /// <summary>What has changed from a version to now.</summary>
    public List<string> ChangesSince(MapVersion version)
    {
        var lines = VersionStore.Changes(version.Data, Project, Model);
        if (version.OwnStyle is not null && version.Data.Style == Project.Style && VersionStore.OwnStyleOf(Project) != version.OwnStyle)
            lines.Add(L.T("Die eigene Stil-Datei wurde seither geändert"));
        return lines;
    }

    private void Remember(string path)
    {
        path = Path.GetFullPath(path);
        Recent.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, path);
        if (Recent.Count > 8) Recent.RemoveRange(8, Recent.Count - 8);
        SaveSettings();
    }

    private void SaveSettings()
    {
        Directory.CreateDirectory(_home);
        File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new Settings(Recent, GameFolder), ProjectFile.Json));
    }

    /// <summary>False if the game's files cannot be read: buildings and parts from the game are missing then.</summary>
    public bool GameReadable =>
        (Project.GameFolder ?? GameFolder) is { } folder && Directory.Exists(Path.Combine(folder, "data", "placeables"));

    private MapSource OpenSource()
    {
        if (!File.Exists(Project.MapPath) && !Directory.Exists(Project.MapPath))
            throw new FileNotFoundException(L.F($"Die Map wurde nicht gefunden: {Project.MapPath}"));
        return new MapSource(Project.MapPath, Project.GameFolder ?? GameFolder);
    }

    /// <summary>Takes some seconds; safe to run on a background thread.</summary>
    public MapModel Analyze()
    {
        var map = ProjectPath;
        MapModel model;
        WorldPlan? plan = null;
        if (Project.Generated)
        {
            var file = PlanPath;
            if (!File.Exists(file)) throw new FileNotFoundException(L.F($"Die Datei mit der erzeugten Karte fehlt: {file}"));
            var stored = PlanStore.Load(file);
            var built = Built(stored, Project.Edits.Roads);
            plan = built.Plan;
            model = ModelOf(plan, Path.GetFileNameWithoutExtension(ProjectPath!));
            if (map == ProjectPath) (_stored, _built) = (stored, built);
        }
        else
        {
            using var source = OpenSource();
            model = new MapAnalyzer(source, Project.Edits.Materials).Analyze();
        }
        if (map == ProjectPath)                          // not if another map was opened meanwhile
        {
            Model = model;
            Plan = plan;
            Project.Stats = new ProjectStats(model.Fields.Count, model.Places.Count,
                Math.Round(model.Fields.Sum(f => Area(f.Outline)) / 10000, 1), model.Size);
        }
        return model;
    }

    private static MapModel ModelOf(WorldPlan plan, string name)
    {
        var model = MapGenerator.ToModel(plan);
        model.Name = name;
        model.Report.Facts[L.T("Herkunft")] = plan.Settings.RealPlace is { } realPlace ? L.F($"echte Daten: {realPlace} (OpenStreetMap und Höhenmodell)") : L.F($"erzeugt, Seed {plan.Settings.Seed}");
        model.Report.Facts[L.T("Mapgröße")] = $"{model.Size:0} m";
        model.Report.Facts[L.T("Felder")] = model.Fields.Count.ToString();
        model.Report.Facts[L.T("Straßen-Modelle")] = model.Roads.Count.ToString();
        model.Report.Facts[L.T("Weg-Modelle")] = model.Tracks.Count.ToString();
        foreach (var place in model.Places) model.Report.Places.Add($"{MapAnalyzer.NameOf(place.Kinds[0])}: {place.Name}");
        return model;
    }

    /// <summary>The open map as the common description that statistics, checks and exports work with.</summary>
    public MapData Data() => MapDataBuilder.Build(
        Model ?? throw new InvalidOperationException(L.T("Die Map wurde noch nicht analysiert.")), Plan, Project.Edits);

    public List<Statistic> Statistics() => MapStatistics.Of(Data());

    /// <summary>The quality checks; for a large generated map this takes a few seconds.</summary>
    public List<Finding> Check()
    {
        var model = Model ?? throw new InvalidOperationException(L.T("Die Map wurde noch nicht analysiert."));
        var report = model.Report;
        return QualityCheck.Run(Data(), new CheckInput
        {
            Warnings = Plan is null ? [.. report.Warnings] : [],
            MissingObjects = report.MissingObjects,
            UnclassifiedMaterials = report.UnclassifiedMaterials,
            TerrainProblems = Plan is null || Plan.Settings.Blank ? [] : TerrainChecks.Run(Plan).Problems,
            HasPdaImage = Plan is not null || model.PdaImagePath is not null,
            ExportsNumbers = Project.ExportFieldNumbers, ExportsSymbols = Project.ExportSymbols,
        });
    }

    /// <summary>
    /// The faults of the road net of a generated map, without those turned down. An existing map has none: its roads
    /// are part of its models and are not judged.
    /// </summary>
    public List<WayFinding> CheckWays() => Plan is { } plan && Project.Generated
        ? [.. WayChecks.Run(plan, Roads()).Where(f => !Project.IgnoredWays.Contains(KeyOf(f)))]
        : [];

    public static string KeyOf(WayFinding finding) => FormattableString.Invariant($"{finding.Problem} {finding.At.X:0} {finding.At.Y:0}");

    /// <summary>Takes over the suggested change; it can be undone like any road edit.</summary>
    public void MendWay(WayFinding finding)
    {
        if (finding.Fix is not { } fix) return;
        if (fix.Removed) RemoveRoad(fix.Id);
        else SetRoad(fix);
    }

    public void IgnoreWay(WayFinding finding)
    {
        Project.IgnoredWays.Add(KeyOf(finding));
        Save();
    }

    public string TerrainTarget(TerrainMode mode)
    {
        var (model, folder) = ForExport();
        var name = mode switch { TerrainMode.Slope => L.T("Steigung"), TerrainMode.Position => "Taeler", _ => "Hoehen" };
        return Path.Combine(folder, $"{model.Name}_Gelaende_{name}.png");
    }

    public string ExportTerrain(TerrainMode mode, byte[] png)
    {
        var target = TerrainTarget(mode);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, png);
        return target;
    }

    /// <summary>The user's own decorative houses, set by the program before an export.</summary>
    public IReadOnlyList<HallSpec> HouseDesigns { get; set; } = [];

    private List<AssetKind> AssetKinds()
    {
        var kinds = new List<AssetKind>();
        if (Project.AssetRoad) kinds.Add(AssetKind.Road);
        if (Project.AssetTrack) kinds.Add(AssetKind.Track);
        if (Project.AssetBridge) kinds.Add(AssetKind.Bridge);
        if (Project.AssetTrees) kinds.Add(AssetKind.Trees);
        if (Project.AssetLamps) kinds.Add(AssetKind.Lamps);
        if (Project.AssetShrines) kinds.Add(AssetKind.Shrines);
        if (Project.AssetSidewalks) kinds.Add(AssetKind.Sidewalks);
        if (Project.AssetHouses) kinds.Add(AssetKind.Houses);
        return kinds;
    }

    private string AssetFolderChecked()
    {
        if (!Project.Assets3D) throw new InvalidOperationException(L.T("Die 3D-Assets sind in diesem Projekt ausgeschaltet."));
        if (string.IsNullOrWhiteSpace(Project.AssetFolder)) throw new InvalidOperationException(L.T("Bitte zuerst einen Ordner für die 3D-Assets wählen."));
        var folder = AssetTargetFolder!;
        return Project.Generated ? Path.GetFullPath(folder) : PdaExporter.CheckTarget(Project.MapPath, folder);
    }

    /// <summary>A folder per project inside the chosen one, so that the files of two maps cannot be mistaken for each other.</summary>
    public string? AssetTargetFolder =>
        string.IsNullOrWhiteSpace(Project.AssetFolder) ? null
        : ProjectPath is null ? Project.AssetFolder : Path.Combine(Project.AssetFolder, Path.GetFileNameWithoutExtension(ProjectPath));

    /// <summary>
    /// The roads models can be made of: all of a generated map; of an existing map only those the user drew,
    /// its own roads are models already. Null if there are none.
    /// </summary>
    public I3dAssets.Network? AssetNetwork()
    {
        if (ProjectPath is null || Model?.Terrain is not { } terrain) return null;
        if (Project.Generated)
            return Plan is { Roads.Count: > 0 } plan ? new I3dAssets.Network(plan.Roads, plan.Bridges, terrain) { Trees = plan.Trees, Villages = plan.Villages, Houses = plan.Houses, LampsAtHouses = plan.Settings.RealPlace is not null, SidewalksAtHouses = Project.SidewalksAtHouses, Designs = Project.DecoHouses ? HouseDesigns : null } : null;
        var drawn = Roads().Select(r => new Road(r.Kind, r.Line) { CustomWidth = r.Width }).ToList();
        return drawn.Count > 0 ? new I3dAssets.Network(drawn, [], terrain) : null;
    }

    private I3dAssets.Network? NetworkFor(bool network)
    {
        if (!network) return null;
        var own = AssetNetwork() ?? throw new InvalidOperationException(L.T("Es gibt keine Straßen, aus denen Modelle entstehen können."));
        if (!Project.Generated || Project.FitMap is null) return own;
        var (fit, theirs) = FitTo(Project.FitMap);
        return TerrainFit.Apply(own, fit, theirs);
    }

    private (string Key, TerrainFit.Fit Fit, Terrain Ground)? _fit;

    /// <summary>Where our land lies in another map; refused if that map's ground is not the same landscape.</summary>
    public (TerrainFit.Fit Fit, Terrain Ground) FitTo(string map)
    {
        if (Model?.Terrain is not { } ours) throw new InvalidOperationException(L.T("Diese Karte ist noch nicht geladen."));
        if (!File.Exists(map)) throw new InvalidOperationException(L.F($"Die Map für das Gelände gibt es nicht mehr: {map}"));
        var theirs = TerrainFit.Read(map);
        // the same ground as last time: no need to search again
        var key = $"{map}|{ours.Heights.Sum(h => (double)h)}|{theirs.Heights.Sum(h => (double)h)}";
        if (_fit is { } known && known.Key == key) return (known.Fit, known.Ground);
        var fit = TerrainFit.Find(ours, theirs);
        if (fit.Correlation < TerrainFit.Enough)
            throw new InvalidOperationException(L.F($"Das Gelände dieser Map passt nicht zu dieser Karte (Übereinstimmung {100 * fit.Correlation:0} %). Zeigt die Map wirklich denselben Ort?"));
        _fit = (key, fit, theirs);
        return (fit, theirs);
    }

    /// <summary>The files an asset export would replace.</summary>
    public List<string> AssetsThere(bool network = false) =>
        I3dAssets.Targets(AssetFolderChecked(), AssetKinds(), Project.Edits, network).Where(File.Exists).ToList();

    /// <summary>Builds the files of the chosen categories, or of one of them alone, without writing.</summary>
    public I3dAssets.Prepared PrepareAssets(bool network, AssetKind? only = null) =>
        I3dAssets.Prepare(AssetFolderChecked(), only is { } one ? [one] : AssetKinds(), Project.GameFolder ?? GameFolder, Project.Edits, NetworkFor(network));

    public AssetPreview.Result PreviewAssets() => AssetPreview.Draw(NetworkFor(true)!, AssetKinds());

    public string BlueprintTarget()
    {
        var (model, folder) = ForExport();
        return Path.Combine(folder, model.Name + Blueprint.Extension);
    }

    public string ExportBlueprint()
    {
        var target = BlueprintTarget();
        var text = Blueprint.Write(Data(), Plan?.Settings);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, text);
        return target;
    }

    /// <summary>Draws the preview with the project's settings and stores it in the project.</summary>
    private readonly RenderCache _layers = new();

    // ---------------------------------------------------------------- roads

    private sealed record BuiltRoads(WorldPlan Stored, string Edits, WorldPlan Plan, List<RoadLineInfo> Roads, List<AreaInfo> Areas);
    private WorldPlan? _stored;             // the generated map as it is in its file, without the user's roads
    private BuiltRoads? _built, _tried;

    private static string Text(List<RoadEdit> edits) => JsonSerializer.Serialize(edits, ProjectFile.Json);

    private BuiltRoads Built(WorldPlan stored, List<RoadEdit> edits, Dictionary<string, AreaEdit>? areas = null)
    {
        areas ??= Project.Edits.Areas;
        var text = Text(edits) + JsonSerializer.Serialize(areas, ProjectFile.Json);
        foreach (var known in new[] { _built, _tried })
            if (known is not null && ReferenceEquals(known.Stored, stored) && known.Edits == text) return known;
        // buildings, water and woods first: a road then goes by what stands there now
        var (changed, items) = AreaDesigner.Build(stored, areas);
        var moved = new Dictionary<House, House>(ReferenceEqualityComparer.Instance);
        var placed = items.Where(i => i.House is not null && areas.GetValueOrDefault(i.Key)?.Add is not null)
            .ToDictionary(i => i.House!, i => areas[i.Key].After, (IEqualityComparer<House>)ReferenceEqualityComparer.Instance);
        // fields the user has given their shape, and how many road changes they have seen
        var shaped = items.Where(i => i.Kind == AreaItemKind.Field && areas.GetValueOrDefault(i.Key)?.Points is not null)
            .Select(i => (Field: changed.Fields.FirstOrDefault(f => ReferenceEquals(f.Outline, i.Line)), areas[i.Key].After))
            .Where(f => f.Field is not null).ToDictionary(f => f.Field!.Number, f => f.After);
        var yardsPlaced = new Dictionary<string, int>();
        foreach (var item in items.Where(i => i.Kind == AreaItemKind.Yard))
            if (changed.Sites.FirstOrDefault(s => s.Centre == item.Centre) is { } site) yardsPlaced[site.Name] = areas[item.Key].After;
        // the fields as the map and the user's drawings have them, for the roads to cut them
        var history = new Dictionary<int, (System.Numerics.Vector2[], AreaEdit, int)>();
        foreach (var (key, edit) in areas)
            if (edit.Add is null && edit.Changes && key[0] == 'p' && int.Parse(key[1..]) is var index && index < stored.Fields.Count)
                history[stored.Fields[index].Number] = (stored.Fields[index].Outline, edit, 0);
            else if (edit.Add != AreaItemKind.Field) continue;
            else if (edit.Drawn is { } first)
            {
                // the roads cut it as it was drawn; what the user did since applies to the part that kept the number
                var change = new AreaEdit
                {
                    Removed = edit.Removed, Dx = edit.Dx, Dz = edit.Dz, Scale = edit.Scale, After = edit.After,
                    Points = edit.Points is { } points && !(points.Count == first.Count && points.Zip(first).All(p => p.First.SequenceEqual(p.Second))) ? points : null,
                };
                float half = stored.Heights.Size / 2 - 1;
                history[edit.Number] = ([.. first.Select(p => System.Numerics.Vector2.Clamp(new(p[0], p[1]), new(-half), new(half)))], change, edit.DrawnAfter);
            }
            else if (!edit.Removed && changed.Fields.FirstOrDefault(f => f.Number == edit.Number) is { } drawn)
                history[drawn.Number] = (drawn.Outline, edit, edit.After);
        var pieces = new Dictionary<Parcel, string>(ReferenceEqualityComparer.Instance);
        var (plan, roads) = RoadDesigner.Build(changed, edits, moved, placed, shaped, yardsPlaced,
            new FieldHistory(history, areas, stored.Fields.Select(f => f.Number).DefaultIfEmpty(0).Max(), stored.Heights.Size / 2), pieces);
        // what has gone along with a road is picked where it is now, what a road has swept away not at all
        var houses = plan.Houses.ToHashSet(ReferenceEqualityComparer.Instance);
        IEnumerable<AreaInfo> picked = items.Select(i => i.House is { } h && moved.TryGetValue(h, out var now) ? AreaDesigner.Info(i.Key, now) : i)
            // a field is picked by the outline it has after the roads
            .Select(i => i.Kind != AreaItemKind.Field ? i : changed.Fields.FirstOrDefault(f => ReferenceEquals(f.Outline, i.Line)) is { } was
                && plan.Fields.FirstOrDefault(f => f.Number == was.Number) is { } after ? i with { Line = after.Outline, Centre = after.Label } : i)
            .Where(i => i.House is null || houses.Contains(i.House));
        // the parts a road has cut off a field are fields like the others
        List<AreaInfo> list = [.. picked, .. plan.Fields.Where(pieces.ContainsKey)
            .Select(f => new AreaInfo(pieces[f], AreaItemKind.Field, f.Outline, f.Label) { Size = f.Area })];
        return new BuiltRoads(stored, text, plan, roads, [.. list]);
    }

    // ---------------------------------------------------------------- new data for a real place

    /// <summary>Whether the open project is a map of the same ground as this freshly made one.</summary>
    public bool SamePlace(WorldPlan fresh) => ProjectPath is not null && Project.Generated && _stored is { } stored
        && stored.Settings.RealPlace is not null && stored.Settings.Seed == fresh.Settings.Seed && stored.Settings.Size == fresh.Settings.Size;

    /// <summary>What the project would be with the chosen parts new. Nothing is changed yet.</summary>
    public PlanUpdate PrepareUpdate(WorldPlan fresh, UpdateParts parts)
    {
        if (!SamePlace(fresh)) throw new InvalidOperationException(L.T("Das offene Projekt gehört nicht zu diesem Ausschnitt."));
        var update = PlanUpdate.Merge(_stored!, fresh, Project.Edits, parts);
        // the user's roads and changes have to fit onto the new ground
        var (changed, _) = AreaDesigner.Build(update.Plan, update.Edits.Areas);
        RoadDesigner.Build(changed, update.Edits.Roads);
        return update;
    }

    /// <summary>The update as a project of its own; the old one stays as it is.</summary>
    public void CreateUpdated(PlanUpdate update)
    {
        var old = Project;
        var name = Path.GetFileNameWithoutExtension(ProjectPath!);
        CreateGenerated(update.Plan, old.Style, name.EndsWith(" aktualisiert") ? name : name + " aktualisiert");
        (Project.FieldNumbers, Project.FarmlandBorders, Project.Symbols) = (old.FieldNumbers, old.FarmlandBorders, old.Symbols);
        (Project.ExportFieldNumbers, Project.ExportSymbols) = (old.ExportFieldNumbers, old.ExportSymbols);
        Project.Edits = update.Edits;
        Save();
        Watch();
    }

    // ---------------------------------------------------------------- buildings, water, woods

    /// <summary>What can be picked on a generated map; empty for an existing one.</summary>
    public IReadOnlyList<AreaInfo> Areas() => ProjectPath is not null && Model is not null && Project.Generated ? _built?.Areas ?? [] : [];

    /// <summary>Changes one building, water or wood. Where it cannot be, an error says why and nothing changes.</summary>
    public void ChangeArea(string key, Action<AreaEdit> change)
    {
        var stored = _stored ?? throw new InvalidOperationException(L.T("Gebäude, Gewässer und Wälder lassen sich nur auf erzeugten Karten ändern."));
        var next = JsonSerializer.Deserialize<Dictionary<string, AreaEdit>>(JsonSerializer.Serialize(Project.Edits.Areas, ProjectFile.Json), ProjectFile.Json)!;
        var edit = next.TryGetValue(key, out var old) ? old : next[key] = new AreaEdit();
        var points = edit.Points;
        // a drawn field a road has come across since: the shape it was drawn in is kept, the roads cut that one
        if (edit is { Add: AreaItemKind.Field, Drawn: null } && Project.Edits.Roads.Count > edit.After)
            (edit.Drawn, edit.DrawnAfter) = (edit.Points, edit.After);
        change(edit);
        if (!ReferenceEquals(points, edit.Points) && edit.Points is not null
            // a field is cut by the roads in turn: every change to one is remembered with its place among them
            || edit.Add is null && key[0] is 'p' or 'c' || edit.Drawn is not null) edit.After = Project.Edits.Roads.Count;
        // what the user drew is simply gone when removed
        // (a removed drawn field stays on the list where roads may have cut parts off it)
        if (!edit.Changes || edit.Add is not null && edit.Removed && edit.Drawn is null) next.Remove(key);
        _tried = Built(stored, Project.Edits.Roads, next);       // fails here, before anything is taken over
        Edit(x => x.Areas = next);
        Rebuild();
    }

    /// <summary>Where a new building will stand, and how it is turned.</summary>
    public sealed record HouseSpot(System.Numerics.Vector2 At, float Turn);

    private static (float Distance, System.Numerics.Vector2 On, System.Numerics.Vector2 Along, float Width) NearestRoad(WorldPlan plan, System.Numerics.Vector2 at)
    {
        (float Distance, System.Numerics.Vector2 On, System.Numerics.Vector2 Along, float Width) best = (float.MaxValue, at, System.Numerics.Vector2.UnitX, 0);
        foreach (var road in plan.Roads)
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                var (a, d) = (road.Points[i], road.Points[i + 1] - road.Points[i]);
                float t = Math.Clamp(System.Numerics.Vector2.Dot(at - a, d) / MathF.Max(d.LengthSquared(), 1e-6f), 0, 1);
                float distance = System.Numerics.Vector2.Distance(at, a + d * t);
                if (distance < best.Distance && d != default) best = (distance, a + d * t, System.Numerics.Vector2.Normalize(d), road.Width);
            }
        return best;
    }

    /// <summary>
    /// Where buildings would stand. Without a spacing each point is one building, turned to the road beside it. With a
    /// spacing the points are a line: buildings stand along it, and where it runs on a road, on both sides of the road.
    /// Places on a road, in water, off the map or on another building are left out.
    /// </summary>
    public IReadOnlyList<HouseSpot> PlanHouses(IReadOnlyList<System.Numerics.Vector2> points, float spacing = 0)
    {
        if (_stored is not { } stored || points.Count == 0) return [];
        var plan = Built(stored, Project.Edits.Roads).Plan;
        var wanted = new List<(System.Numerics.Vector2 At, System.Numerics.Vector2 Along)>();
        if (spacing <= 0)
            foreach (var p in points)
            {
                var road = NearestRoad(plan, p);
                wanted.Add((p, road.Distance < 40 ? road.Along : System.Numerics.Vector2.UnitX));
            }
        else
        {
            // every so many metres along the line
            float next = spacing / 2;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                var side = points[i + 1] - points[i];
                float length = side.Length();
                if (length < 0.01f) continue;
                var along = side / length;
                for (; next <= length && wanted.Count < 600; next += spacing)
                {
                    var p = points[i] + along * next;
                    var road = NearestRoad(plan, p);
                    if (road.Distance > road.Width / 2 + 5) { wanted.Add((p, along)); continue; }
                    var across = new System.Numerics.Vector2(-road.Along.Y, road.Along.X) * (road.Width / 2 + 9);
                    wanted.Add((road.On + across, road.Along));
                    wanted.Add((road.On - across, road.Along));
                }
                next -= length;
            }
        }

        var spots = new List<HouseSpot>();
        float half = plan.Heights.Size / 2 - 8;
        foreach (var (at, along) in wanted)
        {
            if (Math.Abs(at.X) > half || Math.Abs(at.Y) > half) continue;
            var road = NearestRoad(plan, at);
            if (road.Distance < road.Width / 2 + 4.5f || AreaDesigner.Wet(plan, at, 6)) continue;
            if (plan.Houses.Any(h => System.Numerics.Vector2.Distance(h.Centre, at) < 11) || spots.Any(s => System.Numerics.Vector2.Distance(s.At, at) < 11)) continue;
            spots.Add(new HouseSpot(at, MathF.Atan2(along.Y, along.X) * 180 / MathF.PI));
        }
        return spots;
    }

    /// <summary>All these buildings in one step: the ground is worked out once, and one undo takes them all back.</summary>
    public void AddHouses(IReadOnlyList<HouseSpot> spots)
    {
        var stored = _stored ?? throw new InvalidOperationException(L.T("Neu zeichnen geht nur auf erzeugten Karten."));
        if (spots.Count == 0) throw new InvalidOperationException(L.T("Dort ist kein Platz für ein Haus: nicht auf Straßen, Wasser oder andere Häuser setzen."));
        var next = JsonSerializer.Deserialize<Dictionary<string, AreaEdit>>(JsonSerializer.Serialize(Project.Edits.Areas, ProjectFile.Json), ProjectFile.Json)!;
        // a few sizes in turn, so that a row does not look stamped
        (float Length, float Depth, float Height)[] sizes = [(12, 9, 7), (10, 8, 6.5f), (13, 8.5f, 7.5f), (9, 8, 6)];
        int number = next.Count;
        foreach (var spot in spots)
        {
            var (length, depth, height) = sizes[number++ * 7 % sizes.Length];
            next["n" + Guid.NewGuid().ToString("N")[..10]] = new AreaEdit
            {
                Add = AreaItemKind.House, Points = [[spot.At.X, spot.At.Y]], Turn = spot.Turn, Length = length, Depth = depth, Height = height,
                After = Project.Edits.Roads.Count,
            };
        }
        _tried = Built(stored, Project.Edits.Roads, next);      // fails here, before anything is taken over
        Edit(x => x.Areas = next);
        Rebuild();
    }

    /// <summary>
    /// Where yards of a kind would lie: beside the nearest road and turned to it, if one is close. Places off the map,
    /// in water, on a road or on another yard are left out.
    /// </summary>
    public IReadOnlyList<HouseSpot> PlanYards(IReadOnlyList<System.Numerics.Vector2> points, SiteKind kind)
    {
        if (_stored is not { } stored) return [];
        var plan = Built(stored, Project.Edits.Roads).Plan;
        var (length, depth, _) = AreaDesigner.YardOf(kind);
        float half = plan.Heights.Size / 2 - 3;
        var spots = new List<HouseSpot>();
        foreach (var point in points)
        {
            var at = point;
            var along = System.Numerics.Vector2.UnitX;
            var road = NearestRoad(plan, at);
            if (road.Distance < depth / 2 + 60)
            {
                along = road.Along;
                var across = new System.Numerics.Vector2(-along.Y, along.X);
                // the second direction of a plot points to its back, away from the road
                if (System.Numerics.Vector2.Dot(across, at - road.On) < 0) (along, across) = (-along, -across);
                float needed = road.Width / 2 + 6 + depth / 2;
                if (road.Distance < needed) at = road.On + across * needed;
            }
            var site = new Site(kind, "", at, along, length, depth);
            bool Bad(System.Numerics.Vector2 p) => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) > half || AreaDesigner.Wet(plan, p, 8);
            var probe = from a in Enumerable.Range(-3, 7) from b in Enumerable.Range(-3, 7)
                        select at + site.Along * (a / 6f * length) + site.Across * (b / 6f * depth);
            if (probe.Any(Bad)) continue;
            if (plan.Roads.Where(r => !r.Drive).Any(r => r.Points.Any(p => site.Distance(p) < r.Width / 2))) continue;
            if (plan.Sites.Any(s => s.Distance(at) < depth / 2 + 4)) continue;
            if (spots.Any(s => System.Numerics.Vector2.Distance(s.At, at) < depth)) continue;
            spots.Add(new HouseSpot(at, MathF.Atan2(along.Y, along.X) * 180 / MathF.PI));
        }
        return spots;
    }

    /// <summary>Farms, shops or works placed in one step.</summary>
    public void AddYards(IReadOnlyList<HouseSpot> spots, SiteKind kind)
    {
        var stored = _stored ?? throw new InvalidOperationException(L.T("Neu zeichnen geht nur auf erzeugten Karten."));
        if (spots.Count == 0) throw new InvalidOperationException(L.T("Dort ist kein Platz: nicht auf Straßen, Wasser oder andere Höfe setzen."));
        var next = JsonSerializer.Deserialize<Dictionary<string, AreaEdit>>(JsonSerializer.Serialize(Project.Edits.Areas, ProjectFile.Json), ProjectFile.Json)!;
        foreach (var spot in spots)
            next["n" + Guid.NewGuid().ToString("N")[..10]] = new AreaEdit
            {
                Add = AreaItemKind.Yard, Site = kind, Points = [[spot.At.X, spot.At.Y]], Turn = spot.Turn, After = Project.Edits.Roads.Count,
            };
        _tried = Built(stored, Project.Edits.Roads, next);      // fails here, before anything is taken over
        Edit(x => x.Areas = next);
        Rebuild();
    }

    /// <summary>A building, field, wood or water the user draws. Where it cannot be, an error says why and nothing changes.</summary>
    /// <returns>Its key.</returns>
    public string AddArea(AreaItemKind kind, IReadOnlyList<System.Numerics.Vector2> points)
    {
        var stored = _stored ?? throw new InvalidOperationException(L.T("Neu zeichnen geht nur auf erzeugten Karten."));
        var edit = new AreaEdit { Add = kind, Points = [.. points.Select(p => new[] { p.X, p.Y })], After = Project.Edits.Roads.Count };
        var built = Built(stored, Project.Edits.Roads);
        if (kind == AreaItemKind.Field)
        {
            // nor the number of a removed drawn field whose parts are still there
            edit.Number = built.Plan.Fields.Select(f => f.Number).Concat(Project.Edits.Areas.Values.Select(a => a.Number)).DefaultIfEmpty(0).Max() + 1;
            if (edit.Number > 250) throw new InvalidOperationException(L.T("Mehr als 250 Felder kann das Spiel nicht."));
        }
        var next = JsonSerializer.Deserialize<Dictionary<string, AreaEdit>>(JsonSerializer.Serialize(Project.Edits.Areas, ProjectFile.Json), ProjectFile.Json)!;
        var key = "n" + Guid.NewGuid().ToString("N")[..10];
        next[key] = edit;
        _tried = Built(stored, Project.Edits.Roads, next);      // fails here, before anything is taken over
        Edit(x => x.Areas = next);
        Rebuild();
        return key;
    }

    /// <summary>Back to how it is in the generated map.</summary>
    public void ResetArea(string key) => ChangeArea(key, e =>
    {
        (e.Removed, e.Dx, e.Dz, e.Turn, e.Scale) = (false, 0, 0, 0, 1);
        (e.Length, e.Depth, e.Height, e.Width) = (null, null, null, null);
        if (e.Add is null) e.Points = null;
    });

    /// <summary>The roads that can be picked: all of a generated map, the planned ones of an existing map.</summary>
    public IReadOnlyList<RoadLineInfo> Roads()
    {
        if (ProjectPath is null || Model is null) return [];
        if (Project.Generated) return _built?.Roads ?? [];
        return PlannedRoads(Project.Edits.Roads);
    }

    private static List<RoadLineInfo> PlannedRoads(List<RoadEdit> edits)
    {
        var latest = new Dictionary<string, RoadEdit>();
        foreach (var edit in edits) latest[edit.Id] = edit;
        return [.. latest.Values.Where(e => !e.Removed).Select(e =>
            new RoadLineInfo(e.Id, e.Kind, new Road(e.Kind, []) { CustomWidth = e.Width }.Width, e.Radius, RoadDesigner.Line(e),
                [.. e.Points.Select(p => new System.Numerics.Vector2(p[0], p[1]))]))];
    }

    /// <summary>Adds or changes a road. Where the ground does not allow it, an error says why and nothing changes.</summary>
    public void SetRoad(RoadEdit edit) => ChangeRoads(list => RoadDesigner.Set(list, edit));

    public void RemoveRoad(string key) => ChangeRoads(list =>
    {
        if (Project.Generated) RoadDesigner.Remove(list, key);
        else list.RemoveAll(e => e.Id == key);
    });

    private void ChangeRoads(Action<List<RoadEdit>> change)
    {
        if (Project.Generated)
        {
            var stored = _stored ?? throw new InvalidOperationException(L.T("Die Map wurde noch nicht analysiert."));
            var next = JsonSerializer.Deserialize<List<RoadEdit>>(Text(Project.Edits.Roads), ProjectFile.Json)!;
            change(next);
            _tried = Built(stored, next);       // fails here, before anything is taken over
        }
        Edit(x => change(x.Roads));
        Rebuild();
    }

    /// <summary>Brings a generated map up to the roads of the project, after a change, undo or an older version.</summary>
    private void Rebuild()
    {
        if (!Project.Generated || _stored is not { } stored || Model is null) return;
        var built = Built(stored, Project.Edits.Roads);
        if (ReferenceEquals(built, _built)) return;
        var model = ModelOf(built.Plan, Path.GetFileNameWithoutExtension(ProjectPath!));
        (_built, Plan, Model) = (built, built.Plan, model);
    }

    // ---------------------------------------------------------------- own symbols and templates

    public IconLibrary Icons => new(_home);
    public TemplateStore Templates => new(_home);

    /// <summary>A changed symbol of the library is taken over where the open project uses it.</summary>
    public void UpdateIcon(CustomIcon icon)
    {
        Icons.Save(icon);
        if (ProjectPath is not null && Project.Edits.Icons.ContainsKey(icon.Id)) Edit(x => x.Icons[icon.Id] = icon);
    }

    /// <summary>The open project's look as a package: the style as it is drawn now, and the symbols of its kinds.</summary>
    public void ExportPackage(string path, PackageInfo info, bool style, bool symbols)
    {
        if (ProjectPath is null) throw new InvalidOperationException(L.T("Bitte zuerst ein Projekt öffnen."));
        if (string.IsNullOrWhiteSpace(info.Name)) throw new InvalidOperationException(L.T("Bitte dem Paket einen Namen geben."));
        var edits = Project.Edits;
        // symbols of the library belong to a symbol set even where no kind uses them yet
        var icons = symbols ? Icons.List().Where(i => !edits.Icons.ContainsKey(i.Id)).Concat(edits.Icons.Values).ToList() : [];
        if (!style && icons.Count == 0) throw new InvalidOperationException(L.T("Das Paket wäre leer: es gibt noch keine eigenen Symbole."));
        var package = new Package(info)
        {
            Style = style ? MapStyle.FileText(edits.Apply(MapStyle.Load(Project.Style))) : null,
            SymbolSize = edits.SymbolSize, NumberSize = edits.NumberSize, Icons = icons,
            KindIcons = symbols ? new(edits.KindIcons) : [], Preview = PackagePicture(),
        };
        package.Write(path);
    }

    /// <summary>The small picture that shows what a package looks like; planned roads are not part of the look.</summary>
    private byte[]? PackagePicture()
    {
        if (Model is null) return null;
        using var image = MapRenderer.Render(Model, new RenderOptions(512, Project.FieldNumbers, Project.FarmlandBorders, Project.Symbols,
            MapStyle.Load(Project.Style), Project.Edits));
        return Png(image);
    }

    /// <summary>Puts a package's style and symbols on the open project; the state before is kept as a version.</summary>
    public void ApplyPackage(Package package)
    {
        if (ProjectPath is null) throw new InvalidOperationException(L.T("Bitte zuerst ein Projekt öffnen."));
        CreateVersion(L.F($"Vor der Vorlage „{package.Info.Name}“"));
        var library = Icons;
        var known = library.List().Select(i => i.Id).ToHashSet();
        foreach (var icon in package.Icons.Where(i => !known.Contains(i.Id))) library.Save(icon);
        if (package.Style is not null) Project.Style = Templates.StyleFile(package);
        Edit(x =>
        {
            if (package.Style is not null)
            {
                x.Colors.Clear();
                (x.RoadLine, x.FieldLine, x.Font) = (1, 1, null);
                (x.SymbolSize, x.NumberSize) = (package.SymbolSize, package.NumberSize);
            }
            foreach (var (kind, id) in package.KindIcons) x.Assign(x.KindIcons, kind, package.Icons.First(i => i.Id == id));
        });
        Save();
    }

    public byte[] RenderPreview(int pixels = 2048) => PreparePreview(pixels)();

    /// <summary>
    /// Takes a copy of the choices now and returns the drawing work, which can then run on another thread
    /// while the user keeps changing things.
    /// </summary>
    public Func<byte[]> PreparePreview(int pixels = 2048)
    {
        Rebuild();
        var model = Model ?? throw new InvalidOperationException(L.T("Die Map wurde noch nicht analysiert."));
        var edits = JsonSerializer.Deserialize<MapEdits>(JsonSerializer.Serialize(Project.Edits, ProjectFile.Json), ProjectFile.Json)!;
        var options = new RenderOptions(pixels, Project.FieldNumbers, Project.FarmlandBorders, Project.Symbols, MapStyle.Load(Project.Style), edits, _layers,
            Project.Generated ? null : PlannedRoads(edits.Roads));
        return () =>
        {
            using var image = MapRenderer.Render(model, options);
            // the preview is made at every change: packed quickly, still without any loss
            using var pixmap = image.PeekPixels();
            using var data = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1))!;
            return _preview = data.ToArray();
        };
    }

    /// <summary>The picture as an export would show it.</summary>
    public byte[] RenderExport(int pixels = 2048)
    {
        using var image = MapRenderer.Render(Model ?? throw new InvalidOperationException(L.T("Die Map wurde noch nicht analysiert.")), ExportOptions(pixels));
        return Png(image);
    }

    private static byte[] Png(SKBitmap image)
    {
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private RenderOptions ExportOptions(int pixels = 2048) =>
        new(pixels, Project.ExportFieldNumbers, Project.FarmlandBorders, Project.ExportSymbols, MapStyle.Load(Project.Style), Project.Edits);

    private (MapModel Model, string Folder) ForExport()
    {
        var model = Model ?? throw new InvalidOperationException(L.T("Die Map wurde noch nicht analysiert."));
        if (string.IsNullOrWhiteSpace(Project.ExportFolder)) throw new InvalidOperationException(L.T("Bitte zuerst einen Zielordner wählen."));
        // a generated map has no original that could be touched
        return (model, Project.Generated ? Path.GetFullPath(Project.ExportFolder) : PdaExporter.CheckTarget(Project.MapPath, Project.ExportFolder));
    }

    /// <summary>The files the three exports would write, so that the window can ask before replacing one.</summary>
    public string PngTarget(int pixels) => Path.Combine(ForExport().Folder, $"{ForExport().Model.Name}_{pixels}.png");

    public string DdsTarget()
    {
        var (model, folder) = ForExport();
        if (Project.Generated) return Path.Combine(folder, model.Name, "overview.dds");
        return Path.Combine(folder, model.Name, model.PdaImagePath ?? throw new InvalidOperationException(L.T("Diese Map bringt keine eigene PDA-Datei mit.")));
    }

    public string TestModTarget() => Project.Generated
        ? throw new InvalidOperationException(L.T("Ein Test-Mod braucht eine vorhandene Map."))
        : Path.Combine(ForExport().Folder, PdaExporter.TestModName(Project.MapPath) + ".zip");

    /// <summary>The size of the PDA image for a generated map, the one most maps of the game use.</summary>
    public const int GeneratedDdsSize = 4096;

    /// <summary>Where height model, plan and backdrop of a generated map go: a folder that does not exist yet.</summary>
    public string MapDataTarget()
    {
        var (model, folder) = ForExport();
        var target = Path.Combine(folder, model.Name + L.T(" Mapdaten"));
        for (int i = 2; Directory.Exists(target) || File.Exists(target); i++) target = Path.Combine(folder, L.F($"{model.Name} Mapdaten ({i})"));
        return target;
    }

    /// <summary>The files for the GIANTS Editor; the picture among them carries the corrections.</summary>
    public string ExportMapData()
    {
        var plan = Plan ?? throw new InvalidOperationException(L.T("Nur erzeugte Karten haben ein eigenes Höhenmodell."));
        var target = MapDataTarget();
        using var image = MapRenderer.Render(ForExport().Model, ExportOptions());
        GeneratedMap.Write(plan, target, Png(image));
        return target;
    }

    // ---------------------------------------------------------------- sources of a real place

    public const string SourcesFile = "PDAStudio_quellen.txt";

    /// <summary>Whom to name when a map of a real place is passed on; null for every other map.</summary>
    public string? Sources => Plan?.Settings is { Credit: { } credit } settings
        ? L.F($"Echter Ort: {settings.RealPlace}\nWer die Map oder ihre Bilder weitergibt, nennt diese Quellen:\n{credit}")
        : null;

    /// <summary>Puts the sources beside exported files; does nothing where there are none to name.</summary>
    public void WriteSources(string folder)
    {
        if (Sources is { } text) File.WriteAllText(Path.Combine(folder, SourcesFile), text.ReplaceLineEndings("\r\n"));
    }

    public string ExportPng(int pixels)
    {
        var target = PngTarget(pixels);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var image = MapRenderer.Render(ForExport().Model, ExportOptions(pixels));
        File.WriteAllBytes(target, Png(image));
        return target;
    }

    public string ExportDds()
    {
        var target = DdsTarget();
        byte[] dds;
        if (Project.Generated)
        {
            using var image = PdaExporter.Compose(ForExport().Model, GeneratedDdsSize, ExportOptions());
            dds = Dds.EncodeDxt1(image);
        }
        else
        {
            using var source = OpenSource();
            dds = PdaExporter.CreateDds(source, ForExport().Model, ExportOptions());
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, dds);
        return target;
    }

    public string ExportTestMod(bool overwrite)
    {
        TestModTarget();
        var (model, folder) = ForExport();
        using var source = OpenSource();
        var dds = PdaExporter.CreateDds(source, model, ExportOptions());
        return PdaExporter.WriteTestMod(source, model, dds, folder, overwrite);
    }
}
