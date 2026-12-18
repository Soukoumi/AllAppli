using System.Windows;

namespace AllAppli;

public partial class App : Application
{
    private static Mutex? singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        singleInstance = new Mutex(initiallyOwned: true, "AllAppli-Soukoumi-SingleInstance", out var isNew);
        if (!isNew)
        {
            MessageBox.Show("AllAppli est déjà ouvert.", "AllAppli", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        base.OnStartup(e);
        var window = new MainWindow(e.Args.Contains("--autostart", StringComparer.OrdinalIgnoreCase));
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
