global using System.IO;
global using Commun;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Commun;

// Ce que chaque appli sait d'elle-même : son nom, son dossier, ses réglages.
internal static class Soi
{
    internal static readonly string Name = typeof(Soi).Assembly.GetName().Name!;

    // Outil de développement : hors écran, rien n'est enregistré ni réglé chez la personne.
    internal static readonly string? CaptureFolder = Environment.GetEnvironmentVariable(Name.ToUpperInvariant() + "_CAPTURE");
    internal static bool Capture => !string.IsNullOrWhiteSpace(CaptureFolder);

    internal static string FolderOf(string app) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), app);
    internal static string Folder => Capture ? Path.Combine(CaptureFolder!, "donnees") : FolderOf(Name);
    private static string Settings => Path.Combine(Folder, "reglages.json");

    internal static T Load<T>(out bool firstTime) where T : new()
    {
        firstTime = !File.Exists(Settings);
        try { if (!firstTime) return JsonSerializer.Deserialize<T>(File.ReadAllText(Settings)) ?? new T(); }
        catch { }
        return new T();
    }

    internal static void Save<T>(T config) => Write(Settings, JsonSerializer.SerializeToUtf8Bytes(config, new JsonSerializerOptions { WriteIndented = true }));

    // Un fichier à moitié écrit ne remplace jamais le bon.
    internal static bool Write(string path, byte[] content)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path + ".tmp", content);
            File.Move(path + ".tmp", path, overwrite: true);
            return true;
        }
        catch { return false; }
    }

    private static Mutex? single;

    // Une seule à la fois. Rouvrir l'appli quand elle tourne déjà la fait se montrer.
    internal static bool Begin(string[] args, Action show)
    {
        if (Capture) return true;
        var bell = new EventWaitHandle(false, EventResetMode.AutoReset, $"{Name}-Montre-Soukoumi");
        single = new Mutex(true, $"{Name}-Soukoumi", out var isNew);
        // Après une mise à jour, l'ancienne version finit de se fermer.
        if (!isNew && args.Contains(UpdateService.Argument))
            try { isNew = single.WaitOne(TimeSpan.FromSeconds(20)); } catch (AbandonedMutexException) { isNew = true; }
        if (!isNew) { bell.Set(); return false; }
        ThreadPool.RegisterWaitForSingleObject(bell, (_, _) => Application.Current?.Dispatcher.BeginInvoke(show), null, Timeout.Infinite, false);
        StartupService.WaitForDesktop();
        return true;
    }

    internal static async void KeepFresh(string[] args, bool wanted)
    {
        if (Capture) return;
        StartupService.Quicken();
        UpdateService.CleanUp();
        if (wanted && !args.Contains(UpdateService.Argument) && await UpdateService.RunAsync()) Application.Current.Shutdown();
    }

    internal static MenuItem Item(string text, Action action, bool? check = null)
    {
        var item = new MenuItem { Header = new TextBlock { Text = text, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = check == true };
        item.Click += (_, _) => action();
        return item;
    }
}
