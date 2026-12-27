using PdaStudio.Text;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PdaStudio.Analysis;
using PdaStudio.Core;
using PdaStudio.Render;
using Vector2 = System.Numerics.Vector2;

namespace PdaStudio.App;

/// <summary>The terrain page: views of the height model, the values under the mouse and a height profile.</summary>
public partial class MainWindow
{
    private const double Board = 1000;      // the picture and its overlay are laid out in this many units
    private TerrainView? _terrainView;
    private Terrain? _terrainShown;
    private Vector2? _profileFrom, _profileTo;
    private bool _drawingProfile;
    private int _terrainRequest;

    private sealed record LegendRow(Brush Color, string Text);

    private TerrainOptions TerrainChoice() => new(
        (TerrainMode)Math.Max(0, TerrainModes.SelectedIndex),
        (TerrainScale)Math.Max(0, TerrainScales.SelectedIndex),
        TerrainContours.SelectedIndex switch { 1 => 0f, 2 => 1f, 3 => 2f, 4 => 5f, 5 => 10f, _ => null },
        TerrainShade.IsChecked == true);

    private async Task ShowTerrain()
    {
        while (_busy) await Task.Delay(100);
        var terrain = _session.Model?.Terrain;
        if (!ReferenceEquals(terrain, _terrainShown))
        {
            // another map: its own line, none of the old one
            _terrainShown = terrain;
            ClearProfile();
        }
        TerrainContent.Visibility = terrain is null ? Visibility.Collapsed : Visibility.Visible;
        TerrainEmpty.Visibility = terrain is null ? Visibility.Visible : Visibility.Collapsed;
        TerrainEmpty.Text = _session.Model is null ? L.T("Öffne zuerst eine Map oder ein Projekt.") : L.T("Diese Map hat kein lesbares Höhenmodell.");
        _terrainView = null;
        if (terrain is null) return;

        var options = TerrainChoice();
        TerrainScaleBox.Visibility = options.Mode == TerrainMode.Height ? Visibility.Visible : Visibility.Collapsed;
        int request = ++_terrainRequest;
        TerrainWait.Visibility = Visibility.Visible;
        var view = await Task.Run(() => TerrainPicture.Draw(terrain, options));
        if (request != _terrainRequest) return;       // the choice has changed meanwhile
        TerrainWait.Visibility = Visibility.Collapsed;
        _terrainView = view;
        TerrainImage.Source = Bitmap(view.Png);
        TerrainUnder.Source = Map.Source;
        TerrainLegend.ItemsSource = view.Legend.Select(e => new LegendRow(new SolidColorBrush(Color.FromRgb(e.Color.Red, e.Color.Green, e.Color.Blue)), e.Text)).ToList();
        TerrainNote.Text = (view.ContourStep > 0 ? L.F($"Höhenlinien alle {view.ContourStep:0.#} m, jede fünfte dicker. ") : "")
            + L.F($"Weiße Dreiecke: höchster und tiefster Punkt. Höhenmodell: ein Wert alle {TerrainAnalysis.Spacing(terrain):0.##} m.");
        DrawProfile();
    }

    private static BitmapImage Bitmap(byte[] png)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private async void OnTerrainChoice(object sender, RoutedEventArgs e)
    {
        if (_session is null || Tabs.SelectedItem != PageTerrain) return;
        await ShowTerrain();
    }

    private void OnTerrainUnder(object sender, RoutedEventArgs e) => TerrainUnder.Opacity = TerrainOverlay.IsChecked == true ? 0.45 : 0;

    private Vector2 WorldOf(Point p) => new((float)(p.X / Board - 0.5) * _terrainShown!.Size, (float)(p.Y / Board - 0.5) * _terrainShown.Size);

    private Point BoardOf(Vector2 world) => new((world.X / _terrainShown!.Size + 0.5) * Board, (world.Y / _terrainShown.Size + 0.5) * Board);

    private void OnTerrainDown(object sender, MouseButtonEventArgs e)
    {
        if (_terrainShown is null) return;
        _profileFrom = _profileTo = WorldOf(e.GetPosition(TerrainBoard));
        _drawingProfile = TerrainBoard.CaptureMouse();
        DrawProfile();
    }

    private void OnTerrainMove(object sender, MouseEventArgs e)
    {
        if (_terrainShown is not { } terrain) return;
        var p = e.GetPosition(TerrainBoard);
        p = new Point(Math.Clamp(p.X, 0, Board), Math.Clamp(p.Y, 0, Board));
        var world = WorldOf(p);
        TerrainReadout.Text = L.F($"X {world.X:0}   Z {world.Y:0}   Höhe {terrain.At(world.X, world.Y):0.0} m   Steigung {TerrainAnalysis.Slope(terrain, world.X, world.Y, TerrainAnalysis.Spacing(terrain)):0} %");
        if (!_drawingProfile) return;
        _profileTo = world;
        DrawProfile();
    }

    private void OnTerrainUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawingProfile) return;
        _drawingProfile = false;
        TerrainBoard.ReleaseMouseCapture();
        if (_profileFrom is { } a && _profileTo is { } b && Vector2.Distance(a, b) < 5) ClearProfile();    // a mere click
    }

    private void OnTerrainLeave(object sender, MouseEventArgs e) => TerrainReadout.Text = L.T("Zeig auf die Karte, um Höhe und Steigung zu lesen.");

    private void OnClearProfile(object sender, RoutedEventArgs e) => ClearProfile();

    private void ClearProfile()
    {
        _profileFrom = _profileTo = null;
        _drawingProfile = false;
        DrawProfile();
    }

    /// <summary>The line on the map and the height curve beside it.</summary>
    private void DrawProfile()
    {
        TerrainLines.Children.Clear();
        ProfileChart.Children.Clear();
        ProfileBox.Visibility = Visibility.Collapsed;
        ProfileHint.Visibility = Visibility.Visible;
        if (_terrainShown is not { } terrain || _profileFrom is not { } from || _profileTo is not { } to || Vector2.Distance(from, to) < 1) return;

        Point a = BoardOf(from), b = BoardOf(to);
        foreach (var (brush, width) in new[] { (Brushes.Black, 7.0), (Brushes.White, 3.5) })
            TerrainLines.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = brush, StrokeThickness = width });
        foreach (var (point, name) in new[] { (a, "A"), (b, "B") })
        {
            var mark = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(2),
                Child = new TextBlock { Text = name, Foreground = Brushes.Black, FontSize = 17, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            Canvas.SetLeft(mark, point.X - 15);
            Canvas.SetTop(mark, point.Y - 15);
            TerrainLines.Children.Add(mark);
        }

        var profile = TerrainAnalysis.Along(terrain, from, to);
        ProfileHint.Visibility = Visibility.Collapsed;
        ProfileBox.Visibility = Visibility.Visible;
        // at least five metres of height, so that flat land does not look like mountains
        float range = Math.Max(5, profile.Highest - profile.Lowest), bottom = (profile.Highest + profile.Lowest) / 2 - range / 2;
        double w = ProfileChart.Width, h = ProfileChart.Height;
        var curve = new PointCollection(profile.Points.Select(p => new Point(p.Distance / profile.Length * w, h - 6 - (p.Height - bottom) / range * (h - 12))));
        var area = new PointCollection(curve) { new Point(w, h), new Point(0, h) };
        ProfileChart.Children.Add(new Polygon { Points = area, Fill = (Brush)FindResource("AccentSoft") });
        ProfileChart.Children.Add(new Polyline { Points = curve, Stroke = (Brush)FindResource("Accent"), StrokeThickness = 2 });

        ProfileTop.Text = $"{bottom + range:0.0} m";
        ProfileBottom.Text = $"{bottom:0.0} m";
        ProfileEnd.Text = $"B · {(profile.Length >= 1000 ? $"{profile.Length / 1000:0.00} km" : $"{profile.Length:0} m")}";
        float start = profile.Points[0].Height, end = profile.Points[^1].Height;
        ProfileFacts.Text = $"A {start:0.0} m → B {end:0.0} m ({(end >= start ? "+" : "−")}{Math.Abs(end - start):0.0} m)\n"
            + L.F($"bergauf zusammen {profile.Up:0.0} m, bergab {profile.Down:0.0} m\n")
            + L.F($"steilstes Stück {profile.Steepest:0} % (über etwa 10 m)");
    }

    private async void OnSaveTerrain(object sender, RoutedEventArgs e)
    {
        if (_terrainView is not { } view) return;
        var mode = TerrainChoice().Mode;
        await Export(() => _session.TerrainTarget(mode), () => _session.ExportTerrain(mode, view.Png));
    }
}
