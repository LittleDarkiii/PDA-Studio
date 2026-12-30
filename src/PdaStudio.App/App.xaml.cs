using System.Globalization;
using System.IO;
using PdaStudio.Text;
using System.Windows;
using System.Windows.Threading;

namespace PdaStudio.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            // in the window's own look; the system box only if there is no window yet
            if (MainWindow is MainWindow { IsLoaded: true } main) _ = main.ShowError(args.Exception.Message);
            else MessageBox.Show(args.Exception.Message, "PDA Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        var home = Environment.GetEnvironmentVariable("PDASTUDIO_HOME") is { Length: > 0 } own
            ? own : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PDA Studio");
        // "--bild <folder> <map>": opens the map, saves a picture of every tab and closes (used to check the window)
        var args = e.Args;
        var ui = UiSettings.Load(home);
        L.Use(ui.Language ?? L.OfSystem());                 // before anything builds its texts
        if (L.IsEnglish) CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = L.Culture;
        Themes.Apply(ui.Theme);                             // before the window takes the colours
        var window = new MainWindow(home);
        window.Show();
        if (args.Length <= 1) window.WatchForUpdates();
        if (args.Length == 3 && args[0] == "--bild") _ = window.TakePictures(args[2], args[1]);
        else if (args.Length == 2 && args[0] == "--generator") _ = window.CheckGenerator(args[1]);
        else if (args.Length == 2 && args[0] == "--realworld") _ = window.CheckRealWorld(args[1]);
        else if (args.Length == 2 && args[0] == "--halle") _ = window.CheckHall(args[1]);
        else if (args.Length == 1) _ = window.Open(args[0]);
    }
}
