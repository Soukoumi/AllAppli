using System.Windows;
using AllAppli.Services;

namespace AllAppli;

public partial class App : Application
{
    private static Mutex? singleInstance;
    internal static bool IsSessionEnding { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Contains("--restore-windows", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var settings = SettingsService.Load();
                ShellService.Restore(settings);
                ShellService.StartWindowsExplorer();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Restauration impossible : " + ex.Message, "AllAppli", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            Shutdown();
            return;
        }

        singleInstance = new Mutex(initiallyOwned: true, "AllAppli-Soukoumi-SingleInstance", out var isNew);
        if (!isNew)
        {
            MessageBox.Show("AllAppli est déjà ouvert.", "AllAppli", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        base.OnStartup(e);
        var window = new MainWindow(
            e.Args.Contains("--autostart", StringComparer.OrdinalIgnoreCase),
            e.Args.Contains("--shell", StringComparer.OrdinalIgnoreCase));
        window.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        IsSessionEnding = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
