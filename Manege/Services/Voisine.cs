using System.Runtime.InteropServices;

namespace Manege.Services;

// Une autre de nos applis, avec son bouton dans la barre. Il n'apparaît que si elle est installée.
internal sealed class Voisine(string name)
{
    internal static readonly Voisine Jaquette = new("Jaquette"), Benne = new("Benne");

    private readonly string note = Path.Combine(Config.Capture ? Config.CaptureFolder! : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name, "chemin.txt");
    private string? exe;

    internal bool Here => exe is not null;

    // Vrai si elle vient d'être installée ou enlevée.
    internal bool Look()
    {
        string? now = null;
        try { if (File.Exists(note) && File.ReadAllText(note).Trim() is var path && File.Exists(path)) now = path; } catch { }
        var changed = now is null != exe is null;
        exe = now;
        return changed;
    }

    internal void Open()
    {
        if (exe is null) return;
        // C'est nous qui avons reçu le clic : on lui donne le droit de passer devant.
        AllowSetForegroundWindow(-1);
        if (EventWaitHandle.TryOpenExisting($"{name}-Montre-Soukoumi", out var bell)) using (bell) bell.Set();
        else Windows32.Launch(exe);
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
}
