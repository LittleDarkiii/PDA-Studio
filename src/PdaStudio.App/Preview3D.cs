using PdaStudio.Text;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>
/// The map as a solid model to look around in: the ground from the height model with the map picture on it,
/// houses as blocks with gable roofs, trees as cones. A view only; nothing is changed or written.
/// </summary>
public sealed class Preview3D : Window
{
    private const int Cells = 384;          // ground squares per side

    private readonly PerspectiveCamera _camera = new() { FieldOfView = 45, NearPlaneDistance = 2, FarPlaneDistance = 40000 };
    private readonly ScaleTransform3D _raise = new(1, 1, 1);
    private readonly double _size;
    private double _turn, _tilt = 40, _distance;
    private Point3D _target;
    private Point _mouse;

    public int Triangles { get; private set; }

    public Preview3D(WorldPlan plan, BitmapSource picture, string name)
    {
        Title = $"3D-Ansicht: {name}";
        Width = 1100;
        Height = 760;
        Background = (Brush)FindResource("Bg1");
        Foreground = (Brush)FindResource("Text");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _size = plan.Settings.Size;

        var model = Build(plan, picture);
        model.Transform = _raise;
        var view = new Viewport3D { Camera = _camera, ClipToBounds = true };
        view.Children.Add(new ModelVisual3D { Content = model });

        // the area that takes the mouse; the viewport alone only does so where it shows something
        var stage = new System.Windows.Controls.Grid { Background = Brushes.Transparent };
        stage.Children.Add(view);
        stage.MouseDown += (_, e) => { _mouse = e.GetPosition(stage); stage.CaptureMouse(); };
        stage.MouseUp += (_, _) => stage.ReleaseMouseCapture();
        stage.MouseMove += (_, e) =>
        {
            if (!stage.IsMouseCaptured) return;
            var at = e.GetPosition(stage);
            var by = at - _mouse;
            _mouse = at;
            if (e.LeftButton == MouseButtonState.Pressed) Orbit(-by.X * 0.3, by.Y * 0.3);
            else Pan(by.X, by.Y);
        };
        stage.MouseWheel += (_, e) => Zoom(e.Delta > 0 ? 1 / 1.2 : 1.2);

        var raise = new Slider { Minimum = 1, Maximum = 5, Value = 1, Width = 160, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 16, 0) };
        var factor = new TextBlock { Text = L.T("Höhen 1 ×"), VerticalAlignment = VerticalAlignment.Center };
        raise.ValueChanged += (_, e) => { _raise.ScaleY = e.NewValue; factor.Text = L.F($"Höhen {e.NewValue:0.#} ×"); };
        var reset = new Button { Content = L.T("Ansicht zurücksetzen"), Margin = new Thickness(0, 0, 16, 0) };
        reset.Click += (_, _) => Reset();
        var bar = new WrapPanel { Margin = new Thickness(12, 8, 12, 8) };
        bar.Children.Add(factor);
        bar.Children.Add(raise);
        bar.Children.Add(reset);
        bar.Children.Add(new TextBlock
        {
            Text = L.T("Linke Maustaste dreht, rechte verschiebt, Mausrad vergrößert. Häuser und Bäume sind vereinfacht."),
            VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
        });
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(stage);
        Content = dock;
        Reset();
    }

    public void Reset() { _turn = 0; _tilt = 40; _distance = _size * 1.25; _target = new Point3D(); Place(); }
    public void Orbit(double turn, double tilt) { _turn += turn; _tilt = Math.Clamp(_tilt + tilt, 8, 89); Place(); }
    public void Zoom(double factor) { _distance = Math.Clamp(_distance * factor, 40, _size * 3); Place(); }

    private void Pan(double dx, double dy)
    {
        double turn = _turn * Math.PI / 180, step = _distance / 900;
        _target.X -= (dx * Math.Cos(turn) + dy * Math.Sin(turn)) * step;
        _target.Z -= (-dx * Math.Sin(turn) + dy * Math.Cos(turn)) * step;
        _target.X = Math.Clamp(_target.X, -_size / 2, _size / 2);
        _target.Z = Math.Clamp(_target.Z, -_size / 2, _size / 2);
        Place();
    }

    private void Place()
    {
        double turn = _turn * Math.PI / 180, tilt = _tilt * Math.PI / 180;
        var away = new Vector3D(Math.Sin(turn) * Math.Cos(tilt), Math.Sin(tilt), Math.Cos(turn) * Math.Cos(tilt));
        _camera.Position = _target + away * _distance;
        _camera.LookDirection = -away;
        _camera.UpDirection = new Vector3D(0, 1, 0);
    }

    // ---------------------------------------------------------------- the model

    private Model3DGroup Build(WorldPlan plan, BitmapSource picture)
    {
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(0x80, 0x80, 0x80)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(0x90, 0x8C, 0x84), new Vector3D(-0.5, -0.7, -0.4)));

        float half = plan.Settings.Size / 2f, low = plan.Heights.H.Min();
        double Ground(Vector2 p) => plan.Heights.At(p) - low;

        var ground = new MeshGeometry3D();
        var points = new Point3DCollection((Cells + 1) * (Cells + 1));
        var texture = new PointCollection((Cells + 1) * (Cells + 1));
        for (int z = 0; z <= Cells; z++)
            for (int x = 0; x <= Cells; x++)
            {
                var p = new Vector2(x * 2 * half / Cells - half, z * 2 * half / Cells - half);
                points.Add(new Point3D(p.X, Ground(p), p.Y));
                texture.Add(new Point((double)x / Cells, (double)z / Cells));
            }
        var indices = new Int32Collection(Cells * Cells * 6);
        for (int z = 0; z < Cells; z++)
            for (int x = 0; x < Cells; x++)
            {
                int a = z * (Cells + 1) + x, b = a + 1, c = a + Cells + 1, d = c + 1;
                foreach (int i in new[] { a, c, b, b, c, d }) indices.Add(i);
            }
        (ground.Positions, ground.TextureCoordinates, ground.TriangleIndices) = (points, texture, indices);
        var brush = new ImageBrush(picture) { ViewportUnits = BrushMappingMode.Absolute };
        Add(group, ground, brush);

        var walls = new MeshGeometry3D();
        var roofs = new[] { new MeshGeometry3D(), new MeshGeometry3D(), new MeshGeometry3D() };
        foreach (var house in plan.Houses)
        {
            var along = house.Along.LengthSquared() > 0 ? Vector2.Normalize(house.Along) : Vector2.UnitX;
            var l = along * house.Length / 2;
            var w = new Vector2(-along.Y, along.X) * house.Depth / 2;
            Vector2[] corner = [house.Centre - l - w, house.Centre + l - w, house.Centre + l + w, house.Centre - l + w];
            // on the lowest corner, so that no house floats on a slope
            double floor = corner.Min(Ground), eaves = floor + house.Height * 0.65, ridge = floor + house.Height;
            Point3D At(Vector2 p, double y) => new(p.X, y, p.Y);
            for (int i = 0; i < 4; i++)
                Quad(walls, At(corner[i], floor - 1), At(corner[(i + 1) % 4], floor - 1), At(corner[(i + 1) % 4], eaves), At(corner[i], eaves));
            var roof = roofs[Math.Abs(house.Roof) % roofs.Length];
            var (first, last) = (At(house.Centre - l, ridge), At(house.Centre + l, ridge));
            Quad(roof, At(corner[0], eaves), At(corner[1], eaves), last, first);
            Quad(roof, At(corner[2], eaves), At(corner[3], eaves), first, last);
            Triangle(walls, At(corner[1], eaves), At(corner[2], eaves), last);
            Triangle(walls, At(corner[3], eaves), At(corner[0], eaves), first);
        }
        Add(group, walls, new SolidColorBrush(Color.FromRgb(0xD8, 0xD0, 0xC0)));
        Color[] tiles = [Color.FromRgb(0xA8, 0x48, 0x32), Color.FromRgb(0x6E, 0x3A, 0x2C), Color.FromRgb(0x4A, 0x4E, 0x55)];
        for (int i = 0; i < roofs.Length; i++) Add(group, roofs[i], new SolidColorBrush(tiles[i]));

        var crowns = new MeshGeometry3D();
        foreach (var tree in plan.Trees)
        {
            double y = Ground(tree);
            var top = new Point3D(tree.X, y + 11, tree.Y);
            for (int i = 0; i < 5; i++)
            {
                Point3D Rim(int k) => new(tree.X + 3 * Math.Cos(k * 2 * Math.PI / 5), y + 2, tree.Y + 3 * Math.Sin(k * 2 * Math.PI / 5));
                Triangle(crowns, Rim(i + 1), Rim(i), top);
            }
        }
        Add(group, crowns, new SolidColorBrush(Color.FromRgb(0x3F, 0x76, 0x3C)));
        return group;
    }

    private void Add(Model3DGroup group, MeshGeometry3D mesh, Brush brush)
    {
        if (mesh.TriangleIndices.Count == 0) return;
        Triangles += mesh.TriangleIndices.Count / 3;
        mesh.Freeze();
        var material = new DiffuseMaterial(brush);
        group.Children.Add(new GeometryModel3D(mesh, material) { BackMaterial = material });
    }

    private static void Triangle(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c)
    {
        int first = mesh.Positions.Count;
        mesh.Positions.Add(a);
        mesh.Positions.Add(b);
        mesh.Positions.Add(c);
        for (int i = 0; i < 3; i++) mesh.TriangleIndices.Add(first + i);
    }

    private static void Quad(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c, Point3D d)
    {
        Triangle(mesh, a, b, c);
        Triangle(mesh, a, c, d);
    }
}
