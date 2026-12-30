using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Microsoft.Win32;
using PdaStudio.Render;
using PdaStudio.Text;

namespace PdaStudio.App;

/// <summary>The hall generator: sliders, the hall as a model to turn, and the mod for the game's build menu.</summary>
public partial class MainWindow
{
    private HallSpec? _hall;
    private readonly PerspectiveCamera _hallCamera = new() { FieldOfView = 40, NearPlaneDistance = 0.5, FarPlaneDistance = 2000 };
    private readonly Model3DGroup _hallScene = new();
    private double _hallTurn = 35, _hallTilt = 22, _hallZoom = 1;
    private Point _hallMouse;
    private bool _hallOpen;

    private void ShowHall()
    {
        if (_hall is not null) return;
        _hall = new HallSpec { Name = L.T("Meine Halle") };
        _collection = HallCollection.Load(_home);
        BuildHallControls();
        CollectionName.Text = _collection.Name.Length > 0 ? _collection.Name : L.T("Meine Gebäude");
        CollectionName.TextChanged += (_, _) => { _collection.Name = CollectionName.Text; _collection.Save(_home); };
        ShowCollection();

        var view = new Viewport3D { Camera = _hallCamera, ClipToBounds = true };
        view.Children.Add(new ModelVisual3D { Content = _hallScene });
        HallStage.Children.Insert(0, view);
        HallStage.MouseDown += (_, e) => { _hallMouse = e.GetPosition(HallStage); HallStage.CaptureMouse(); };
        HallStage.MouseUp += (_, _) => HallStage.ReleaseMouseCapture();
        HallStage.MouseMove += (_, e) =>
        {
            if (!HallStage.IsMouseCaptured) return;
            var at = e.GetPosition(HallStage);
            var by = at - _hallMouse;
            _hallMouse = at;
            _hallTurn -= by.X * 0.3;
            _hallTilt = Math.Clamp(_hallTilt + by.Y * 0.3, 2, 89);
            LookAtHall();
        };
        HallStage.MouseWheel += (_, e) => { _hallZoom = Math.Clamp(_hallZoom * (e.Delta > 0 ? 1 / 1.15 : 1.15), 0.15, 3); LookAtHall(); };
        DrawHall();
    }

    /// <summary>The settings on the left, showing the building at hand; made anew when another one is taken up.</summary>
    private void BuildHallControls()
    {
        _hallShown = () => { };         // the old controls go: do not touch them while the new ones are made
        HallControls.Children.Clear();

        var name = new TextBox { Text = _hall!.Name, MaxLength = 40, Margin = new Thickness(0, 6, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(name, L.T("Name"));
        name.TextChanged += (_, _) => { _hall = _hall! with { Name = name.Text }; ShowCollectButton(); };
        Caption(L.T("Name"));
        HallControls.Children.Add(name);

        Choice(L.T("Gebäudeart"), [L.T("Halle"), L.T("Halle mit Hühnerstall"), L.T("Halle mit Schafstall"), L.T("Halle mit Schweinestall"), L.T("Halle mit Kuhstall"), L.T("Wohnhaus")], (int)_hall.Use, i => Kind((HallUse)i));
        var kind = Added(() => Choice(L.T("Haustyp"), [L.T("Dekohaus (geschlossen)"), L.T("Begehbares Haus")], _hall.Deco ? 0 : 1, i => _hall! with { Deco = i == 0 }));
        var storeys = Added(() => Choice(L.T("Stockwerke"), [L.T("Ein Stockwerk"), L.T("Zwei Stockwerke")], Math.Clamp(_hall.Storeys, 1, 2) - 1, i => _hall! with { Storeys = i + 1 }));
        var facade = Added(() => Choice(L.T("Fassade"), [L.T("Putz"), L.T("Ziegel")], _hall.Brick ? 1 : 0, i => _hall! with { Brick = i == 1 }));
        var run = new CheckBox { Content = L.T("Stall mit umzäuntem Auslauf"), IsChecked = _hall.Run, Margin = new Thickness(0, 0, 0, 14) };
        run.Click += (_, _) => { _hall = _hall! with { Run = run.IsChecked == true }; DrawHall(); };
        HallControls.Children.Add(run);
        var annex = Added(() => Amount(L.T("Tiefe des Stall-Anbaus"), 3, 8, 0.5, _hall.Annex, "m", v => _hall! with { Annex = v }));
        Amount(L.T("Breite"), _hall.House ? 6 : 8, _hall.House ? 14 : 30, 0.5, _hall.Width, "m", v => _hall! with { Width = v });
        Amount(L.T("Länge"), _hall.House ? 6 : 8, _hall.House ? 20 : 50, 0.5, _hall.Length, "m", v => _hall! with { Length = v });
        var height = Added(() =>
        {
            Amount(L.T("Wandhöhe"), 3, 8, 0.1, _hall.Eaves, "m", v => _hall! with { Eaves = v });
            Choice(L.T("Dachform"), [L.T("Satteldach"), L.T("Pultdach")], (int)_hall.Roof, i => _hall! with { Roof = (HallRoof)i });
        });
        var extras = Added(() =>
        {
            Choice(L.T("Dachform"), [L.T("Satteldach"), L.T("Walmdach")], _hall.Roof == HallRoof.Hip ? 1 : 0, i => _hall! with { Roof = i == 1 ? HallRoof.Hip : HallRoof.Gable });
            Amount(L.T("Gauben je Dachseite"), 0, 3, 1, _hall.Dormers, "", v => _hall! with { Dormers = (int)v });
            Tick(L.T("Haustür an der langen Seite"), _hall.SideDoor, on =>
            {
                _hallTurn = on ? -55 : 35;          // turn the preview to the door
                return _hall! with { SideDoor = on };
            });
            Tick(L.T("Fensterläden"), _hall.Shutters, on => _hall! with { Shutters = on });
            Tick(L.T("Vordach über der Haustür"), _hall.Canopy, on => _hall! with { Canopy = on });
            Tick(L.T("Angebaute Garage"), _hall.Garage, on => _hall! with { Garage = on });
        });
        Amount(L.T("Dachneigung"), _hall.House ? 20 : 5, _hall.House ? 45 : 30, 1, _hall.Pitch, "°", v => _hall! with { Pitch = v });
        int beforeGates = HallControls.Children.Count;
        Amount(L.T("Tore vorne (Giebel)"), 0, 3, 1, _hall.FrontGates, "", v => _hall! with { FrontGates = (int)v });
        var side = Added(() => Amount(L.T("Tore an der rechten Seite"), 0, 5, 1, _hall.SideGates, "", v => _hall! with { SideGates = (int)v }));
        Amount(L.T("Torbreite"), 2.5, 8, 0.1, _hall.GateWidth, "m", v => _hall! with { GateWidth = v });
        Amount(L.T("Torhöhe"), 2.5, 7.5, 0.1, _hall.GateHeight, "m", v => _hall! with { GateHeight = v });
        Amount(L.T("Türen an der linken Seite"), 0, 2, 1, _hall.Doors, "", v => _hall! with { Doors = (int)v });
        var doors = HallControls.Children.Cast<UIElement>().Skip(beforeGates).ToArray();
        Amount(L.T("Fenster vorne"), 0, 8, 1, _hall.FrontWindows, "", v => _hall! with { FrontWindows = (int)v });
        Amount(L.T("Fenster hinten"), 0, 8, 1, _hall.BackWindows, "", v => _hall! with { BackWindows = (int)v });
        Amount(L.T("Fenster links"), 0, 12, 1, _hall.LeftWindows, "", v => _hall! with { LeftWindows = (int)v });
        Amount(L.T("Fenster rechts"), 0, 12, 1, _hall.RightWindows, "", v => _hall! with { RightWindows = (int)v });
        Amount(L.T("Fensterbreite"), 0.6, 3, 0.1, _hall.WindowWidth, "m", v => _hall! with { WindowWidth = v });
        Amount(L.T("Fensterhöhe"), 0.5, 2.5, 0.1, _hall.WindowHeight, "m", v => _hall! with { WindowHeight = v });
        Amount(L.T("Brüstungshöhe der Fenster"), 0.6, 4, 0.1, _hall.Sill, "m", v => _hall! with { Sill = v });
        var opened = new CheckBox { IsChecked = _hallOpen, Content = L.T("Tore in der Vorschau öffnen"), Margin = new Thickness(0, 0, 0, 14) };
        opened.Click += (_, _) => { _hallOpen = opened.IsChecked == true; DrawHall(); };
        HallControls.Children.Add(opened);
        Colour(L.T("Wandfarbe"), _hall.WallColour, c => _hall! with { WallColour = c });
        var plinth = Added(() => Colour(L.T("Sockelfarbe"), _hall.PlinthColour, c => _hall! with { PlinthColour = c }));
        var inner = Added(() => Colour(L.T("Innenfarbe"), _hall.InsideColour, c => _hall! with { InsideColour = c }));
        Colour(L.T("Dachfarbe"), _hall.RoofColour, c => _hall! with { RoofColour = c });
        Colour(L.T("Farbe von Toren und Kanten"), _hall.TrimColour, c => _hall! with { TrimColour = c });
        var shutters = Added(() => Colour(L.T("Farbe der Fensterläden"), _hall.ShutterColour, c => _hall! with { ShutterColour = c }));

        // only what the chosen kind of building has: a run for chickens, a depth for any stable, and gates on the
        // right only where no stable stands against that wall
        _hallShown = () =>
        {
            static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
            run.Visibility = If(_hall!.Use == HallUse.Chickens);
            foreach (var part in annex) part.Visibility = If(_hall.Stable);
            foreach (var part in side) part.Visibility = If(!_hall.Stable);
            foreach (var part in kind.Concat(storeys).Concat(facade).Concat(extras)) part.Visibility = If(_hall.House);
            foreach (var part in shutters) part.Visibility = If(_hall.House && _hall.Shutters);
            foreach (var part in plinth) part.Visibility = If(_hall.Closed);
            foreach (var part in inner) part.Visibility = If(!_hall.Closed);
            foreach (var part in height.Concat(doors)) part.Visibility = If(!_hall.House);
        };
        _hallShown();

        // a house has other measures and colours than a hall: what still stands as the other kind starts it is changed
        HallSpec Kind(HallUse use)
        {
            var now = _hall! with { Use = use };
            if (now.House == _hall!.House) return now;
            var hall = new HallSpec();
            var house = hall with
            {
                Width = 9, Length = 11, Pitch = 38, WallColour = 0xE4E2DA, RoofColour = 0x7A2F28, TrimColour = 0x6B4A34, InsideColour = 0xE4E2DA,
                FrontWindows = 2, BackWindows = 2, LeftWindows = 2, RightWindows = 2, Sill = 0.9f, WindowHeight = 1.2f,
            };
            var (from, to) = now.House ? (hall, house) : (house, hall);
            if (now.House) now = now with { Deco = true };      // a new house starts as the one for a village
            T Or<T>(T mine, T was, T becomes) => Equals(mine, was) ? becomes : mine;
            var (nameWas, nameBecomes) = now.House ? (L.T("Meine Halle"), L.T("Mein Haus")) : (L.T("Mein Haus"), L.T("Meine Halle"));
            now = now with
            {
                Name = Or(now.Name, nameWas, nameBecomes),
                Width = Or(now.Width, from.Width, to.Width), Length = Or(now.Length, from.Length, to.Length), Pitch = Or(now.Pitch, from.Pitch, to.Pitch),
                WallColour = Or(now.WallColour, from.WallColour, to.WallColour), RoofColour = Or(now.RoofColour, from.RoofColour, to.RoofColour),
                TrimColour = Or(now.TrimColour, from.TrimColour, to.TrimColour), InsideColour = Or(now.InsideColour, from.InsideColour, to.InsideColour),
                FrontWindows = Or(now.FrontWindows, from.FrontWindows, to.FrontWindows), BackWindows = Or(now.BackWindows, from.BackWindows, to.BackWindows),
                LeftWindows = Or(now.LeftWindows, from.LeftWindows, to.LeftWindows), RightWindows = Or(now.RightWindows, from.RightWindows, to.RightWindows),
                Sill = Or(now.Sill, from.Sill, to.Sill), WindowHeight = Or(now.WindowHeight, from.WindowHeight, to.WindowHeight),
            };
            // the sliders' ends and values are the other kind's: make them anew once this choice has been taken
            if (!now.House && now.Roof == HallRoof.Hip) now = now with { Roof = HallRoof.Gable };
            _hall = now;
            Dispatcher.BeginInvoke(() => { BuildHallControls(); DrawHall(); ShowCollectButton(); });
            return now;
        }

        UIElement[] Added(Action add)
        {
            int before = HallControls.Children.Count;
            add();
            return [.. HallControls.Children.Cast<UIElement>().Skip(before)];
        }

        void Caption(string text) => HallControls.Children.Add(new TextBlock { Style = (Style)FindResource("Label"), Text = text, Margin = new Thickness(0, 6, 0, 0) });

        void Amount(string label, double min, double max, double step, double value, string unit, Func<float, HallSpec> set)
        {
            var title = new TextBlock { Style = (Style)FindResource("Label") };
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true, Margin = new Thickness(0, 6, 0, 14) };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            void Show() => title.Text = $"{label}: {slider.Value.ToString("0.#", L.Culture)} {unit}".TrimEnd();
            slider.ValueChanged += (_, e) => { _hall = set((float)e.NewValue); Show(); DrawHall(); };
            Show();
            HallControls.Children.Add(title);
            HallControls.Children.Add(slider);
        }

        void Tick(string label, bool on, Func<bool, HallSpec> set)
        {
            var box = new CheckBox { Content = label, IsChecked = on, Margin = new Thickness(0, 0, 0, 14) };
            box.Click += (_, _) => { _hall = set(box.IsChecked == true); DrawHall(); };
            HallControls.Children.Add(box);
        }

        void Choice(string label, string[] choices, int chosen, Func<int, HallSpec> set)
        {
            var box = new ComboBox { ItemsSource = choices, SelectedIndex = chosen, Margin = new Thickness(0, 6, 0, 14) };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            box.SelectionChanged += (_, _) => { _hall = set(box.SelectedIndex); DrawHall(); };
            Caption(label);
            HallControls.Children.Add(box);
        }

        void Colour(string label, int chosen, Func<int, HallSpec> set)
        {
            (string Name, int Rgb)[] colours =
            [
                (L.T("Blassgrün"), 0x6F7F73), (L.T("Dunkelgrün"), 0x2F5D43), (L.T("Ziegelrot"), 0x7A2F28), (L.T("Grau"), 0x7D8488),
                (L.T("Anthrazit"), 0x3B3F45), (L.T("Hellgrau"), 0xC9CBC8), (L.T("Weiß"), 0xE4E2DA), (L.T("Braun"), 0x6B4A34), (L.T("Blau"), 0x2E4C6E),
                (L.T("Cremeweiß"), 0xEDE3C8), (L.T("Sonnengelb"), 0xD9B45B), (L.T("Apricot"), 0xD99C7A), (L.T("Salbeigrün"), 0xA7B59A),
                (L.T("Hellblau"), 0x8FA9BF), (L.T("Rotbraun"), 0x8C4A36), (L.T("Schiefer"), 0x2F3338),
            ];
            Choice(label, [.. colours.Select(c => c.Name)], Array.FindIndex(colours, c => c.Rgb == chosen), i => set(colours[i].Rgb));
        }
    }

    private Action _hallShown = () => { };

    private void DrawHall()
    {
        _hallShown();
        var model = HallModel.Build(_hall!);
        var spec = model.Spec;
        _hallScene.Children.Clear();
        _hallScene.Children.Add(new AmbientLight(Color.FromRgb(0x78, 0x78, 0x7C)));
        _hallScene.Children.Add(new DirectionalLight(Color.FromRgb(0x98, 0x92, 0x88), new Vector3D(-0.4, -0.8, -0.5)));
        _hallScene.Children.Add(new DirectionalLight(Color.FromRgb(0x30, 0x34, 0x40), new Vector3D(0.8, -0.2, 0.6)));

        int[] colours = [spec.House ? spec.PlinthColour : spec.WallColour, spec.House ? spec.ShutterColour : spec.RoofColour, spec.TrimColour, 0x3A3F44];
        var moving = new HallMesh();
        foreach (var mover in model.Movers)
            foreach (var leaf in mover.Leaves)
                foreach (int i in leaf.Mesh.Indices)
                {
                    var (p, uv, n) = leaf.Mesh.Vertices[i];
                    moving.Indices.Add(moving.Vertices.Count);
                    moving.Vertices.Add((mover.World(leaf, p, _hallOpen), uv, HallModel.Turned(n, mover.Turn + (_hallOpen ? leaf.OpenTurn : 0))));
                }
        for (int colour = 0; colour < colours.Length; colour++)
        {
            Add(model.Paint, colour, colours[colour]);
            Add(moving, colour, colours[colour]);
        }
        Add(model.Concrete, -1, 0x9A9994);
        Add(model.Inside, -1, spec.InsideColour);
        Add(model.Marking, -1, 0xE3B21C);
        var lawn = new HallMesh();
        float x = spec.Width / 2 + 12, z = spec.Length / 2 + 12;
        lawn.Face(Vector3.UnitY, _ => default, new(-x, -0.02f, -z), new(x, -0.02f, -z), new(x, -0.02f, z), new(-x, -0.02f, z));
        Add(lawn, -1, 0x56653F);

        HallInfo.Text = spec.Closed ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Dekoration.")
            : spec.House ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Gebäude → Bauernhäuser.")
            : !spec.Stable ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Gebäude → Hallen.")
            : spec.Use == HallUse.Sheep ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Schafe. Der Stall steht rechts an der Halle, mit Weide. Bis {model.MaxAnimals} Schafe.")
            : spec.Use == HallUse.Pigs ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Schweine. Der Stall steht rechts an der Halle, mit Auslauf. Bis {model.MaxAnimals} Schweine.")
            : spec.Use == HallUse.Cows ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Kühe. Der Stall steht rechts an der Halle, mit Weide; Milch und Gülle holst du hinter der Halle ab. Bis {model.MaxAnimals} Kühe.")
            : spec.Run ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Hühner. Der Stall steht rechts an der Halle. Etwa {model.RunChickens} Hühner, mehr mit größerem Auslauf.")
            : L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Hühner. Der Stall steht rechts an der Halle. Bis {model.MaxAnimals} Hühner.");
        // say when the walls have no room for what was asked
        if (model.FrontGates != spec.FrontGates || model.SideGates != spec.SideGates || model.GateWidth < spec.GateWidth - 0.05f)
            HallInfo.Text += "\n" + L.F($"Es passen: {model.FrontGates} Tore vorne, {model.SideGates} an der Seite, {model.GateWidth:0.#} m breit.");
        foreach (var (mesh, rgb) in new[] { (model.Facade, spec.WallColour), (model.Tiles, spec.RoofColour), (model.Wood, 0x9A7046), (model.Rooms, 0x5A5048), (model.Curtains, 0xC4BAA6) })
            Add(mesh, -1, rgb);
        int windows = spec.FrontWindows + spec.BackWindows + spec.LeftWindows + spec.RightWindows;
        if (model.Windows < windows) HallInfo.Text += "\n" + L.F($"Es passen nur {model.Windows} Fenster.");
        if (spec.House && model.Dormers < spec.Dormers * 2)
            HallInfo.Text += "\n" + L.F($"Es passen nur {model.Dormers} Gauben.");
        Add(model.Glass, -1, 0x9CC4E4, 0.45);         // last: seen through onto what was drawn before
        LookAtHall();

        void Add(HallMesh mesh, int only, int rgb, double opacity = 1)
        {
            var geometry = new MeshGeometry3D();
            for (int i = 0; i < mesh.Indices.Count; i += 3)
            {
                if (only >= 0 && (int)(mesh.Vertices[mesh.Indices[i]].Uv.X * 4) != only) continue;
                for (int k = 0; k < 3; k++)
                {
                    var (p, _, n) = mesh.Vertices[mesh.Indices[i + k]];
                    geometry.TriangleIndices.Add(geometry.Positions.Count);
                    geometry.Positions.Add(new Point3D(p.X, p.Y, p.Z));
                    geometry.Normals.Add(new Vector3D(n.X, n.Y, n.Z));
                }
            }
            if (geometry.Positions.Count == 0) return;
            geometry.Freeze();
            var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)) { Opacity = opacity };
            _hallScene.Children.Add(new GeometryModel3D(geometry, new DiffuseMaterial(brush)));
        }
    }

    private void LookAtHall()
    {
        var spec = _hall!.Clamped();
        double turn = _hallTurn * Math.PI / 180, tilt = _hallTilt * Math.PI / 180;
        var away = new Vector3D(Math.Sin(turn) * Math.Cos(tilt), Math.Sin(tilt), Math.Cos(turn) * Math.Cos(tilt));
        double distance = (Math.Max(spec.Width, spec.Length) * 1.7 + 12) * _hallZoom;
        _hallCamera.Position = new Point3D(0, spec.Eaves / 2, 0) + away * distance;
        _hallCamera.LookDirection = -away;
        _hallCamera.UpDirection = new Vector3D(0, 1, 0);
    }

    // ---------------------------------------------------------------- the collection: several buildings in one mod

    private HallCollection _collection = new();

    /// <summary>The entry of the collection that was loaded or added last: changes to it are not to be lost.</summary>
    private HallSpec? _entry;

    private void KeepEntry()
    {
        int at = _collection.Buildings.FindIndex(b => ReferenceEquals(b, _entry));
        // under another name it is another building, added by the button only
        if (at < 0 || _hall == _entry || !string.Equals(_hall!.Name, _entry!.Name, StringComparison.CurrentCultureIgnoreCase)) return;
        _collection.Buildings[at] = _entry = _hall;
        _collection.Save(_home);
        ShowCollection();
    }

    private int InCollection(string name) => _collection.Buildings.FindIndex(b => string.Equals(b.Name, name, StringComparison.CurrentCultureIgnoreCase));

    private void ShowCollectButton() =>
        CollectButton.Content = InCollection(_hall!.Name) >= 0 ? L.T("In der Sammlung aktualisieren") : L.T("Zur Sammlung hinzufügen");

    private void ShowCollection()
    {
        CollectionList.Children.Clear();
        foreach (var building in _collection.Buildings)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var remove = new Button { Content = "✕", Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("Aus der Sammlung nehmen") };
            System.Windows.Automation.AutomationProperties.SetName(remove, L.F($"„{building.Name}“ aus der Sammlung nehmen"));
            remove.Click += (_, _) => { _collection.Buildings.Remove(building); _collection.Save(_home); ShowCollection(); };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var label = new StackPanel();
            label.Children.Add(new TextBlock { Text = building.Name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            label.Children.Add(new TextBlock { Style = (Style)FindResource("Hint"), FontSize = 11, TextAlignment = TextAlignment.Center, Text = BuildMenuPlace(building) });
            var take = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0), ToolTip = L.T("Zum Bearbeiten laden") };
            take.Click += (_, _) =>
            {
                KeepEntry();
                // the list may have been made anew just now: take the entry as it stands there
                int at = InCollection(building.Name);
                _hall = _entry = at >= 0 ? _collection.Buildings[at] : building;
                _hallTurn = _hall.House && _hall.SideDoor ? -55 : 35;          // show the front door
                BuildHallControls(); DrawHall();
                ShowCollectButton();
            };
            System.Windows.Automation.AutomationProperties.SetName(take, $"{building.Name}, {BuildMenuPlace(building)}");
            row.Children.Add(take);
            CollectionList.Children.Add(row);
        }
        // nothing gathered yet: neither the list nor its button takes room
        CollectionBox.Visibility = SaveCollectionButton.Visibility = _collection.Buildings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SaveCollectionButton.Content = L.F($"Sammel-Mod speichern ({_collection.Buildings.Count}) …");
        ShowCollectButton();
    }

    /// <summary>Where the game lists a building of this kind: stables stand with the animals, not with the sheds.</summary>
    private static string BuildMenuPlace(HallSpec building) => building.Use switch
    {
        HallUse.House when building.Deco => L.T("Baumenü: Dekoration"),
        HallUse.Chickens => L.T("Baumenü: Tiere → Hühner"),
        HallUse.Sheep => L.T("Baumenü: Tiere → Schafe"),
        HallUse.Pigs => L.T("Baumenü: Tiere → Schweine"),
        HallUse.Cows => L.T("Baumenü: Tiere → Kühe"),
        HallUse.House => L.T("Baumenü: Gebäude → Bauernhäuser"),
        _ => L.T("Baumenü: Gebäude → Hallen"),
    };

    /// <summary>Puts the building at hand into the collection; one of the same name is replaced.</summary>
    private void OnCollectHall(object sender, RoutedEventArgs e)
    {
        var spec = _hall!;
        int at = InCollection(spec.Name);
        if (at >= 0) _collection.Buildings[at] = spec;
        else _collection.Buildings.Add(spec);
        _entry = spec;
        _collection.Save(_home);
        ShowCollection();
        Say(L.F($"„{spec.Name}“ ist in der Sammlung."));
    }

    private async void OnSaveCollection(object sender, RoutedEventArgs e)
    {
        KeepEntry();
        var buildings = _collection.Buildings.ToList();
        var name = CollectionName.Text.Trim().Length > 0 ? CollectionName.Text.Trim() : L.T("Meine Gebäude");
        if (await AskWhereToSave(name) is not { } path) return;
        await Run(L.T("Sammel-Mod wird gespeichert …"), async () =>
        {
            await Task.Run(() => HallMod.Write(name, buildings, path));
            Say(L.F($"Gespeichert: {Path.GetFileName(path)}"));
        });
    }

    private async Task<string?> AskWhereToSave(string name)
    {
        var dialog = new SaveFileDialog { Filter = L.T("LS25-Mod (*.zip)|*.zip"), FileName = HallMod.FileName(name) };
        if (dialog.ShowDialog(this) != true) return null;
        // the game accepts few characters in a mod's file name
        var path = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, HallMod.FileName(Path.GetFileNameWithoutExtension(dialog.FileName).Replace("FS25_", "")));
        if (path != dialog.FileName && File.Exists(path)
            && !await Ask(L.T("Halle speichern"), L.F($"„{Path.GetFileName(path)}“ gibt es schon. Ersetzen?"), L.T("Ersetzen"))) return null;
        return path;
    }

    private async void OnSaveHall(object sender, RoutedEventArgs e)
    {
        var spec = _hall!;
        if (await AskWhereToSave(spec.Name) is not { } path) return;
        await Run(L.T("Halle wird gespeichert …"), async () =>
        {
            await Task.Run(() => HallMod.Write(spec, path));
            Say(L.F($"Gespeichert: {Path.GetFileName(path)}"));
        });
    }

    /// <summary>"--halle &lt;folder&gt;": a picture of the tab and the mod of its hall, for checking.</summary>
    public async Task CheckHall(string folder)
    {
        async Task Idle()
        {
            await Task.Delay(700);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        Directory.CreateDirectory(folder);
        await Idle();
        Tabs.SelectedItem = PageHall;
        await Idle();
        var bitmap = new RenderTargetBitmap((int)Root.ActualWidth, (int)Root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(folder, "halle.png"))) png.Save(file);
        HallMod.Write(_hall!, Path.Combine(folder, HallMod.FileName(_hall!.Name)));
        Close();
    }
}
