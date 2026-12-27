using PdaStudio.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PdaStudio.App;

/// <summary>"Einstellungen": one tile per colour theme.</summary>
public partial class MainWindow
{
    private void FillThemes()
    {
        ThemeTiles.Children.Clear();
        foreach (var theme in Themes.All)
        {
            SolidColorBrush Of(string key) => new(theme[key]);
            bool active = theme == Themes.Current;
            // a small picture of the window in the theme's own colours
            var sample = new StackPanel { Orientation = Orientation.Horizontal };
            sample.Children.Add(new Border { Width = 16, Height = 44, Background = Of("Surface2"), CornerRadius = new CornerRadius(4, 0, 0, 4) });
            var page = new StackPanel { Margin = new Thickness(8, 8, 8, 0) };
            foreach (var (key, width) in new[] { ("Text", 62.0), ("Muted", 84.0), ("Accent", 36.0) })
                page.Children.Add(new Border { Height = 5, Width = width, Background = Of(key), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 0, 5), HorizontalAlignment = HorizontalAlignment.Left });
            sample.Children.Add(new Border { Width = 116, Height = 44, Background = Of("Surface1"), CornerRadius = new CornerRadius(0, 4, 4, 0), Child = page });
            var tile = new StackPanel { Width = 132 };
            tile.Children.Add(new Border { Child = sample, BorderBrush = (Brush)FindResource("Surface3"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left });
            tile.Children.Add(new TextBlock { Text = active ? $"✓ {theme.Name}" : theme.Name });
            tile.Children.Add(new TextBlock { Text = theme.Note, Style = (Style)FindResource("Hint"), FontSize = 11, LineHeight = 15, Height = 32 });
            var button = new Button { Content = tile, Padding = new Thickness(10), Margin = new Thickness(0, 0, 10, 10), ToolTip = theme.Note };
            if (active) button.BorderBrush = (Brush)FindResource("Accent");
            System.Windows.Automation.AutomationProperties.SetName(button, L.F($"Farbthema {theme.Name}"));
            button.Click += async (_, _) => await ChooseTheme(theme);
            ThemeTiles.Children.Add(button);
        }
    }

    private async void OnLanguage(object sender, RoutedEventArgs e)
    {
        var chosen = (string)((RadioButton)sender).Tag;
        if (chosen == L.Language) { _ui.Language = chosen; _ui.Save(_home); return; }
        if (_busy) return;
        _ui.Language = chosen;
        _ui.Save(_home);
        var name = chosen == L.English ? "English" : "Deutsch";
        if (await Ask(L.T("PDA Studio neu starten?"), L.F($"„{name}“ erscheint nach einem Neustart. Dein Projekt ist gespeichert und wird wieder geöffnet. ")
                + L.T("Eine im Map Creator erzeugte, noch nicht übernommene Karte geht dabei verloren."), L.T("Jetzt neu starten")))
            Restart();
        else Status.Text = L.F($"„{name}“ gilt ab dem nächsten Start.");
    }

    private async Task ChooseTheme(Themes.Theme theme)
    {
        if (theme == Themes.Current || _busy) return;
        _ui.Theme = theme.Id;
        _ui.Save(_home);
        if (!await Ask(L.T("PDA Studio neu starten?"), L.F($"„{theme.Name}“ erscheint nach einem Neustart. Dein Projekt ist gespeichert und wird wieder geöffnet. ")
                + L.T("Eine im Map Creator erzeugte, noch nicht übernommene Karte geht dabei verloren."), L.T("Jetzt neu starten")))
        {
            Status.Text = L.F($"„{theme.Name}“ gilt ab dem nächsten Start.");
            return;
        }
        Restart();
    }

    private void Restart()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!);
        if (_session.ProjectPath is { } project) start.ArgumentList.Add(project);
        Process.Start(start);
        Application.Current.Shutdown();
    }
}
