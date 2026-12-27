using PdaStudio.Text;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace PdaStudio.App;

/// <summary>Looks for a newer release on GitHub and says so on the dashboard; nothing is installed by itself.</summary>
public partial class MainWindow
{
    private const string Latest = "https://api.github.com/repos/LittleDarkiii/PDA-Studio/releases/latest";
    private const string Downloads = "https://github.com/LittleDarkiii/PDA-Studio/releases/latest";
    private DispatcherTimer? _updateTimer;

    /// <summary>For a window somebody works with; the automatic checks of the window leave it out.</summary>
    public void WatchForUpdates()
    {
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        _updateTimer.Tick += async (_, _) => await LookForUpdate();
        UpdateSwitch.IsChecked = _ui.CheckUpdates;
        ShowUpdate();
        if (!_ui.CheckUpdates) return;
        _updateTimer.Start();
        _ = LookForUpdate();
    }

    private async Task LookForUpdate()
    {
        try
        {
            using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            web.DefaultRequestHeaders.UserAgent.ParseAdd("PDA-Studio");     // GitHub wants a name
            using var answer = JsonDocument.Parse(await web.GetStringAsync(Latest));
            _ui.NewestVersion = answer.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v');
            _ui.Save(_home);
            ShowUpdate();
        }
        // without internet or without an answer nothing is said; the next look comes anyway
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { }
    }

    private void ShowUpdate()
    {
        var own = typeof(MainWindow).Assembly.GetName().Version!;
        bool newer = _ui.CheckUpdates && Version.TryParse(_ui.NewestVersion, out var there) && there > new Version(own.ToString(3));
        UpdateNotice.Visibility = newer ? Visibility.Visible : Visibility.Collapsed;
        if (newer) UpdateText.Text = L.F($"Version {_ui.NewestVersion} ist da, du hast {own.ToString(3)}. Lade die neue Setup-Datei und starte sie, deine Projekte bleiben erhalten.");
    }

    private void OnGetUpdate(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(Downloads) { UseShellExecute = true });

    private void OnUpdateOption(object sender, RoutedEventArgs e)
    {
        _ui.CheckUpdates = UpdateSwitch.IsChecked == true;
        _ui.Save(_home);
        ShowUpdate();
        if (!_ui.CheckUpdates) { _updateTimer?.Stop(); return; }
        _updateTimer?.Start();
        _ = LookForUpdate();
    }
}
