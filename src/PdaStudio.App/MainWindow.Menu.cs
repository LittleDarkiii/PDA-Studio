using PdaStudio.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PdaStudio.Core;

namespace PdaStudio.App;

/// <summary>The editor's context menu: what can be done at the clicked place, with the same calls as the tools.</summary>
public partial class MainWindow
{
    private ContextMenu? _menu;

    private async void OnMapMenu(object sender, MouseButtonEventArgs e)
    {
        if (!Ready || Map.Source is null) return;
        e.Handled = true;
        if (await RoadRightClick(e.GetPosition(View)) || await AreaRightClick(e.GetPosition(View))) return;
        var at = OnMap(e.GetPosition(View));
        await OpenMapMenu(at, atMouse: true);
    }

    private Task OpenMapMenu(Point at, bool atMouse = false)
    {
        if (!Ready || Map.Source is null) return Task.CompletedTask;
        var menu = new ContextMenu { PlacementTarget = View, Placement = atMouse ? PlacementMode.MousePoint : PlacementMode.Center };
        MenuItem Item(string text, Func<Task> action, ItemsControl? into = null, string gesture = "")
        {
            var item = new MenuItem { Header = text, InputGestureText = gesture };
            item.Click += async (_, args) => { args.Handled = true; await action(); };
            (into ?? menu).Items.Add(item);
            return item;
        }
        void Line() => menu.Items.Add(new Separator { Margin = new Thickness(6, 4, 6, 4), Background = (System.Windows.Media.Brush)FindResource("Surface3") });

        if (at.X is >= 0 and <= 1 && at.Y is >= 0 and <= 1)
        {
            if (_session.HitTest(at.X, at.Y) is { } hit)
            {
                ToolSelect.IsChecked = true;
                Select(hit);
                if (hit.Label is null) Item(L.T("Name als Beschriftung"), () => { OnNameToLabel(this, new RoutedEventArgs()); return Task.CompletedTask; });
                Item(hit.Label is null ? L.T("Symbol löschen") : L.T("Beschriftung löschen"), Delete, gesture: L.T("Entf"));
                Line();
            }
            else if (_session.FieldAt(at.X, at.Y) is { } field)
            {
                var number = _session.Project.Edits.Fields.GetValueOrDefault(field.Key)?.Number ?? field.Number;
                Item(L.F($"Feld {number} bearbeiten"), () =>
                {
                    ToolField.IsChecked = true;
                    _field = field;
                    _selected = null;
                    RefreshSelection();
                    return Task.CompletedTask;
                });
                Line();
            }
            Item(L.T("Beschriftung hier setzen"), async () =>
            {
                ToolLabel.IsChecked = true;
                await Down(Map.TranslatePoint(new Point(at.X * Map.ActualWidth, at.Y * Map.ActualHeight), View));
            });
            var symbols = new MenuItem { Header = L.T("Symbol hier setzen") };
            menu.Items.Add(symbols);
            foreach (var kind in Enum.GetValues<PlaceKind>())
                Item(MapAnalyzer.NameOf(kind), async () =>
                {
                    ToolSymbol.IsChecked = true;
                    NewKind.SelectedIndex = (int)kind;
                    await Down(Map.TranslatePoint(new Point(at.X * Map.ActualWidth, at.Y * Map.ActualHeight), View));
                }, symbols);
            Line();
        }
        Item(L.T("Ganze Karte zeigen"), () => { ResetView(); return Task.CompletedTask; });
        Item(L.T("Rückgängig"), Undo, gesture: L.T("Strg+Z")).IsEnabled = _session.CanUndo;
        _menu = menu;
        menu.IsOpen = true;
        return Task.CompletedTask;
    }
}
