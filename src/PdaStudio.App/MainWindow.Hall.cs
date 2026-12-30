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

        var name = new TextBox { Text = _hall.Name, MaxLength = 40, Margin = new Thickness(0, 6, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(name, L.T("Name"));
        name.TextChanged += (_, _) => _hall = _hall! with { Name = name.Text };
        Caption(L.T("Name"));
        HallControls.Children.Add(name);

        Choice(L.T("Gebäudeart"), [L.T("Halle"), L.T("Halle mit Hühnerstall"), L.T("Halle mit Schafstall"), L.T("Halle mit Schweinestall"), L.T("Halle mit Kuhstall")], (int)_hall.Use, i => _hall! with { Use = (HallUse)i });
        var run = new CheckBox { Content = L.T("Stall mit umzäuntem Auslauf"), IsChecked = _hall.Run, Margin = new Thickness(0, 0, 0, 14) };
        run.Click += (_, _) => { _hall = _hall! with { Run = run.IsChecked == true }; DrawHall(); };
        HallControls.Children.Add(run);
        Amount(L.T("Tiefe des Stall-Anbaus"), 3, 8, 0.5, _hall.Annex, "m", v => _hall! with { Annex = v });
        Amount(L.T("Breite"), 8, 30, 0.5, _hall.Width, "m", v => _hall! with { Width = v });
        Amount(L.T("Länge"), 8, 50, 0.5, _hall.Length, "m", v => _hall! with { Length = v });
        Amount(L.T("Wandhöhe"), 3, 8, 0.1, _hall.Eaves, "m", v => _hall! with { Eaves = v });
        Choice(L.T("Dachform"), [L.T("Satteldach"), L.T("Pultdach")], 0, i => _hall! with { Roof = (HallRoof)i });
        Amount(L.T("Dachneigung"), 5, 30, 1, _hall.Pitch, "°", v => _hall! with { Pitch = v });
        Amount(L.T("Tore vorne (Giebel)"), 0, 3, 1, _hall.FrontGates, "", v => _hall! with { FrontGates = (int)v });
        Amount(L.T("Tore an der rechten Seite"), 0, 5, 1, _hall.SideGates, "", v => _hall! with { SideGates = (int)v });
        Amount(L.T("Torbreite"), 2.5, 8, 0.1, _hall.GateWidth, "m", v => _hall! with { GateWidth = v });
        Amount(L.T("Torhöhe"), 2.5, 7.5, 0.1, _hall.GateHeight, "m", v => _hall! with { GateHeight = v });
        Amount(L.T("Türen an der linken Seite"), 0, 2, 1, _hall.Doors, "", v => _hall! with { Doors = (int)v });
        var opened = new CheckBox { Content = L.T("Tore in der Vorschau öffnen"), Margin = new Thickness(0, 0, 0, 14) };
        opened.Click += (_, _) => { _hallOpen = opened.IsChecked == true; DrawHall(); };
        HallControls.Children.Add(opened);
        Colour(L.T("Wandfarbe"), _hall.WallColour, c => _hall! with { WallColour = c });
        Colour(L.T("Innenfarbe"), _hall.InsideColour, c => _hall! with { InsideColour = c });
        Colour(L.T("Dachfarbe"), _hall.RoofColour, c => _hall! with { RoofColour = c });
        Colour(L.T("Farbe von Toren und Kanten"), _hall.TrimColour, c => _hall! with { TrimColour = c });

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
            ];
            Choice(label, [.. colours.Select(c => c.Name)], Array.FindIndex(colours, c => c.Rgb == chosen), i => set(colours[i].Rgb));
        }
    }

    private void DrawHall()
    {
        var model = HallModel.Build(_hall!);
        var spec = model.Spec;
        _hallScene.Children.Clear();
        _hallScene.Children.Add(new AmbientLight(Color.FromRgb(0x78, 0x78, 0x7C)));
        _hallScene.Children.Add(new DirectionalLight(Color.FromRgb(0x98, 0x92, 0x88), new Vector3D(-0.4, -0.8, -0.5)));
        _hallScene.Children.Add(new DirectionalLight(Color.FromRgb(0x30, 0x34, 0x40), new Vector3D(0.8, -0.2, 0.6)));

        int[] colours = [spec.WallColour, spec.RoofColour, spec.TrimColour, 0x3A3F44];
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
        var lawn = new HallMesh();
        float x = spec.Width / 2 + 12, z = spec.Length / 2 + 12;
        lawn.Face(Vector3.UnitY, _ => default, new(-x, -0.02f, -z), new(x, -0.02f, -z), new(x, -0.02f, z), new(-x, -0.02f, z));
        Add(lawn, -1, 0x56653F);

        HallInfo.Text = !spec.Stable ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Gebäude → Hallen.")
            : spec.Use == HallUse.Sheep ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Schafe. Der Stall steht rechts an der Halle, mit Weide. Bis {model.MaxAnimals} Schafe.")
            : spec.Use == HallUse.Pigs ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Schweine. Der Stall steht rechts an der Halle, mit Auslauf. Bis {model.MaxAnimals} Schweine.")
            : spec.Use == HallUse.Cows ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Kühe. Der Stall steht rechts an der Halle, mit Weide; Milch und Gülle holst du hinter der Halle ab. Bis {model.MaxAnimals} Kühe.")
            : spec.Run ? L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Hühner. Der Stall steht rechts an der Halle. Etwa {model.RunChickens} Hühner, mehr mit größerem Auslauf.")
            : L.F($"Preis im Spiel: {spec.Price:N0} €. Im Baumenü unter Tiere → Hühner. Der Stall steht rechts an der Halle. Bis {model.MaxAnimals} Hühner.");
        // say when the walls have no room for what was asked
        if (model.FrontGates != spec.FrontGates || model.SideGates != spec.SideGates || model.GateWidth < spec.GateWidth - 0.05f)
            HallInfo.Text += "\n" + L.F($"Es passen: {model.FrontGates} Tore vorne, {model.SideGates} an der Seite, {model.GateWidth:0.#} m breit.");
        LookAtHall();

        void Add(HallMesh mesh, int only, int rgb)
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
            var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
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

    private async void OnSaveHall(object sender, RoutedEventArgs e)
    {
        var spec = _hall!;
        var dialog = new SaveFileDialog { Filter = L.T("LS25-Mod (*.zip)|*.zip"), FileName = HallMod.FileName(spec.Name) };
        if (dialog.ShowDialog(this) != true) return;
        // the game accepts few characters in a mod's file name
        var path = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, HallMod.FileName(Path.GetFileNameWithoutExtension(dialog.FileName).Replace("FS25_", "")));
        if (path != dialog.FileName && File.Exists(path)
            && !await Ask(L.T("Halle speichern"), L.F($"„{Path.GetFileName(path)}“ gibt es schon. Ersetzen?"), L.T("Ersetzen"))) return;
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
