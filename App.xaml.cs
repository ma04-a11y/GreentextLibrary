using System.Text;
using System.Windows;

namespace GreentextLibrary;

public partial class App : Application
{
    /// <summary>Lets the installer and uninstaller see that the app is open. Must match AppMutex in installer\GreentextLibrary.iss.</summary>
    public const string RunningMutexName = "GreentextLibrary.Running";
    static Mutex? _runningMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        _runningMutex = new Mutex(false, RunningMutexName);

        // Lets us read old Windows-1252 encoded .txt files.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Settings.Current = Settings.Load();
        Themes.Apply(Settings.Current.Theme);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "Greentext Library", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
    }
}
