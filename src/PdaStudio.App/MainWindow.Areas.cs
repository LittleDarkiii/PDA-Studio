using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>Picking, moving, changing and removing buildings, water and woods on a generated map.</summary>
public partial class MainWindow
{
    private AreaInfo? _item;                                            // the picked element
    private (Point Start, Point Now, bool Moved)? _areaDrag;
    private DispatcherTimer? _areaTimer;

    private bool AreaTool => ToolArea.IsChecked == true;

    /// <summary>What lies under a spot in metres: buildings before water before woods.</summary>
    private AreaInfo? AreaAt(Vector2 at, float reach)
    {
        var all = _session.Areas();
        bool On(AreaInfo a) => a.Kind == AreaItemKind.River
            ? Enumerable.Range(0, a.Line.Length - 1).Any(i => Nearest(new Point(at.X, at.Y), new Point(a.Line[i].X, a.Line[i].Y),
                  new Point(a.Line[i + 1].X, a.Line[i + 1].Y)).Distance <= Math.Max(reach, a.Size / 2))
            : AreaDesigner.Contains(a.Line, at);
        foreach (var kind in new[] { AreaItemKind.House, AreaItemKind.Lake, AreaItemKind.River, AreaItemKind.Wood })
            if (all.LastOrDefault(a => a.Kind == kind && On(a)) is { } found) return found;
        return null;
    }

    /// <summary>True if the click belonged to this tool.</summary>
    private bool AreaDown(Point view, Point at, bool inside)
    {
        if (!AreaTool) return false;
        if (!inside || _busy) return false;
        var model = _session.Model!;
        float reach = (float)(RoadReach / Math.Max(1e-6, Map.ActualWidth * Map.RenderTransform.Value.M11) * model.Size);
        _item = AreaAt(World(at), reach);
        _areaDrag = _item is null ? null : (view, view, false);
        RefreshSelection();
        return _item is not null;       // beside everything the map is dragged
    }

    private bool AreaMoved(Point view)
    {
        if (_areaDrag is not { } drag) return false;
        if (!drag.Moved && (view - drag.Start).Length < 4) return true;
        _areaDrag = (drag.Start, view, true);
        DrawRoads();
        return true;
    }

    private async Task<bool> AreaUp()
    {
        if (_areaDrag is not { } drag) return false;
        _areaDrag = null;
        if (drag.Moved && _item is { } area)
        {
            var by = World(OnMap(drag.Now)) - World(OnMap(drag.Start));
            await ChangeArea(area.Key, e => (e.Dx, e.Dz) = (e.Dx + by.X, e.Dz + by.Y));
        }
        DrawRoads();
        return true;
    }

    private async Task<bool> ChangeArea(string key, Action<AreaEdit> change)
    {
        bool done = false;
        await Run("Karte wird angepasst …", async () =>
        {
            await Task.Run(() => _session.ChangeArea(key, change));
            done = true;
            ShowModel(_session.Model);
            await Draw();
        });
        _item = _session.Areas().FirstOrDefault(a => a.Key == key);
        UndoButton.IsEnabled = _session.CanUndo;
        RefreshSelection();
        return done;
    }

    private async Task DeleteArea()
    {
        if (_item is not { } area || _busy) return;
        await ChangeArea(area.Key, e => e.Removed = true);
    }

    private async void OnAreaDelete(object sender, RoutedEventArgs e) => await DeleteArea();

    private async void OnAreaReset(object sender, RoutedEventArgs e)
    {
        if (_item is not { } area || _busy) return;
        await ChangeArea(area.Key, x =>
        {
            (x.Removed, x.Dx, x.Dz, x.Turn, x.Scale) = (false, 0, 0, 0, 1);
            (x.Length, x.Depth, x.Height, x.Width) = (null, null, null, null);
        });
    }

    private void OnAreaSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_session is null) return;
        RefreshAreaTexts();
        if (_filling || _item is not { } area) return;
        var slider = (Slider)sender;
        _areaTimer?.Stop();
        _areaTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _areaTimer.Tick += async (_, _) =>
        {
            _areaTimer!.Stop();
            if (_item?.Key != area.Key || _busy) return;
            float value = MathF.Round((float)slider.Value, 1);
            await ChangeArea(area.Key, x =>
            {
                if (slider == AreaLength) x.Length = value;
                else if (slider == AreaDepth) x.Depth = value;
                else if (slider == AreaHeight) x.Height = value;
                else if (slider == AreaTurn) x.Turn = MathF.Round(value);
                else if (slider == AreaScale) x.Scale = MathF.Round(value) / 100;
                else x.Width = value;
            });
        };
        _areaTimer.Start();
    }

    private void RefreshAreaTexts()
    {
        if (AreaRiverText is null) return;          // raised while the window is still being built
        AreaLengthText.Text = $"Länge: {AreaLength.Value:0.#} m";
        AreaDepthText.Text = $"Breite: {AreaDepth.Value:0.#} m";
        AreaHeightText.Text = $"Höhe: {AreaHeight.Value:0.#} m";
        AreaTurnText.Text = $"Drehung: {AreaTurn.Value:0}°";
        AreaScaleText.Text = $"Größe: {AreaScale.Value:0} %";
        AreaRiverText.Text = $"Breite: {AreaRiver.Value:0.#} m";
    }

    private void RefreshAreaPanel()
    {
        if (_item is { } old) _item = _session.Areas().FirstOrDefault(a => a.Key == old.Key);
        AreaPanel.Visibility = _item is null ? Visibility.Collapsed : Visibility.Visible;
        if (_item is not { } area) return;

        var edit = _session.Project.Edits.Areas.GetValueOrDefault(area.Key);
        bool filling = _filling;
        _filling = true;
        AreaTitle.Text = area.Kind switch { AreaItemKind.House => "Gebäude", AreaItemKind.Lake => "See oder Teich", AreaItemKind.River => "Wasserlauf", _ => "Wald" };
        AreaHouse.Visibility = area.Kind == AreaItemKind.House ? Visibility.Visible : Visibility.Collapsed;
        AreaSize.Visibility = area.Kind is AreaItemKind.Lake or AreaItemKind.Wood ? Visibility.Visible : Visibility.Collapsed;
        AreaWater.Visibility = area.Kind == AreaItemKind.River ? Visibility.Visible : Visibility.Collapsed;
        AreaFigure.Visibility = AreaSize.Visibility;
        AreaFigure.Text = $"{area.Size / 10000:0.00} ha";
        if (area.House is { } house)
        {
            AreaLength.Value = house.Length;
            AreaDepth.Value = house.Depth;
            AreaHeight.Value = house.Height;
            AreaTurn.Value = edit?.Turn ?? 0;
        }
        AreaScale.Value = (edit?.Scale ?? 1) * 100;
        if (area.Kind == AreaItemKind.River) AreaRiver.Value = area.Size;
        AreaReset.IsEnabled = edit is not null;
        _filling = filling;
        RefreshAreaTexts();
        SelectHint.Visibility = Visibility.Collapsed;
    }

    /// <summary>The outline of the picked element, where it is being dragged to.</summary>
    private void DrawArea()
    {
        if (_item is not { } area) return;
        var by = _areaDrag is { Moved: true } drag ? ScreenOf(World(OnMap(drag.Now))) - ScreenOf(World(OnMap(drag.Start))) : default;
        var points = new PointCollection(area.Line.Select(p => ScreenOf(p) + by));
        var accent = (Brush)FindResource("AccentHover");
        Shape shape = area.Kind == AreaItemKind.River
            ? new Polyline { Points = points }
            : new Polygon { Points = points };
        (shape.Stroke, shape.StrokeThickness, shape.StrokeLineJoin) = (accent, 3, PenLineJoin.Round);
        RoadOverlay.Children.Add(shape);
    }
}
