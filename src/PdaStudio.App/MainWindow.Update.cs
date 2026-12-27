using PdaStudio.Core;
using PdaStudio.Text;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace PdaStudio.App;

/// <summary>Looks for a newer release on GitHub and says so on the dashboard; installed only when the user asks.</summary>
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
            using var web = Web(TimeSpan.FromSeconds(15));
            _ui.NewestVersion = Updater.Read(await web.GetStringAsync(Latest)).Version;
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
        if (newer) UpdateText.Text = L.F($"Version {_ui.NewestVersion} ist da, du hast {own.ToString(3)}. Deine Projekte bleiben erhalten.");
    }

    private static HttpClient Web(TimeSpan patience)
    {
        var web = new HttpClient { Timeout = patience };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("PDA-Studio");     // GitHub wants a name
        return web;
    }

    private void OpenDownloads() => Process.Start(new ProcessStartInfo(Downloads) { UseShellExecute = true });

    /// <summary>Downloads the new setup, checks it, lets it install and comes back with the same project.</summary>
    private async void OnGetUpdate(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        // only an installed program can be replaced; one copied somewhere gets the download page
        var program = Environment.ProcessPath!;
        if (!File.Exists(Path.Combine(Path.GetDirectoryName(program)!, "unins000.exe"))) { OpenDownloads(); return; }
        if (!await Ask(L.T("Update jetzt installieren?"), L.T("PDA Studio lädt die neue Version, schließt sich, installiert sie und startet wieder. Dein Projekt ist gespeichert und wird wieder geöffnet. ")
                + L.T("Eine im Map Creator erzeugte, noch nicht übernommene Karte geht dabei verloren."), L.T("Jetzt aktualisieren")))
            return;
        string? setup = null;
        await Run(L.T("Update wird geladen …"), async () =>
        {
            using var web = Web(TimeSpan.FromSeconds(30));      // until the answer starts; Save watches the rest
            // the setups of earlier updates are done with
            foreach (var old in Directory.GetDirectories(Path.GetTempPath(), "PDA-Studio-Update-*"))
                try { Directory.Delete(old, true); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            var file = Path.Combine(Directory.CreateTempSubdirectory("PDA-Studio-Update-").FullName, Updater.SetupName);
            try
            {
                var release = Updater.Read(await web.GetStringAsync(Latest));
                if (release.Setup is null || release.Sha256 is null)
                    throw new InvalidOperationException(L.T("Zu diesem Release gibt es keine prüfbare Setup-Datei. Bitte lade sie von der Download-Seite."));
                using var response = await web.GetAsync(release.Setup, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync();
                var shown = new Progress<double>(share => Status.Text = L.F($"Update wird geladen … {share:P0}"));
                await Updater.Save(stream, file, release, shown);
            }
            catch (InvalidDataException) { throw new InvalidOperationException(L.T("Die geladene Datei ist beschädigt und wurde nicht gestartet. Bitte versuche es noch einmal.")); }
            catch (Exception x) when (x is HttpRequestException or IOException or OperationCanceledException) { throw new InvalidOperationException(L.T("Der Download ist abgebrochen. Prüfe deine Internetverbindung und versuche es noch einmal.")); }
            setup = file;
        });
        if (setup is null) return;
        Process.Start(Updater.Handover(setup, program, _session.ProjectPath));
        Application.Current.Shutdown();
    }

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
