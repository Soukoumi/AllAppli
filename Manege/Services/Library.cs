using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Manege.Services;

internal sealed record Shortcut(string Name, string Launch, BitmapSource? Icon);
internal sealed record Hidden(string Name, string Exe, BitmapSource? Icon, List<int> Processes);

internal static class Library
{
    internal static List<Shortcut> All { get; private set; } = [];
    private static bool loading;
    private static long loadedAt = -10_000_000;

    // Toutes les applis installées, lues à part pour ne pas bloquer la barre.
    internal static void Load(Action done)
    {
        if (loading || Environment.TickCount64 - loadedAt < 600_000) return;
        loading = true;
        var context = SynchronizationContext.Current!;
        var thread = new Thread(() =>
        {
            var found = new List<Shortcut>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string name = item.Name, path = item.Path;
                    // Les désinstalleurs, les modes d'emploi et les liens vers des sites ne sont pas des applis.
                    if (Regex.IsMatch(name, @"uninstall|d[ée]sinstall|read ?me|lisez|documentation|\bmanual\b|release notes", RegexOptions.IgnoreCase)
                        || Regex.IsMatch(path, @"^https?:|\.(txt|html?|url|pdf|chm|rtf)$", RegexOptions.IgnoreCase)) continue;
                    var launch = @"shell:AppsFolder\" + path;
                    found.Add(new Shortcut(name, launch, ImageService.ShellIcon(launch, 64)));
                }
            }
            catch { }
            found = found.DistinctBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            context.Post(_ =>
            {
                loading = false;
                if (found.Count == 0) return;
                (All, loadedAt) = (found, Environment.TickCount64);
                // Les grandes images de départ ne servent plus.
                GC.Collect();
                done();
            }, null);
        }) { IsBackground = true, Name = "Applis" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    // Les applis qui tournent en fond avec une petite icône près de l'heure.
    internal static List<Hidden> InBackground()
    {
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            foreach (var id in root?.GetSubKeyNames() ?? [])
            {
                using var key = root!.OpenSubKey(id);
                if (key?.GetValue("ExecutablePath") is string path && Expand(path) is { } exe) known.TryAdd(exe, (key.GetValue("InitialTooltip") as string ?? "").Split('\n')[0].Trim());
            }
        }
        catch { }
        var running = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var names = known.Keys.Select(p => Path.GetFileNameWithoutExtension(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                if (process.Id == Environment.ProcessId || !names.Contains(process.ProcessName) || Windows32.PathOf((uint)process.Id) is not { } exe || !known.ContainsKey(exe)) continue;
                if (!running.TryGetValue(exe, out var list)) running[exe] = list = [];
                list.Add(process.Id);
            }
        var result = new List<Hidden>();
        foreach (var (exe, ids) in running)
        {
            var file = Path.GetFileName(exe).ToLowerInvariant();
            if (file is "explorer.exe" or "vitrine.exe" or "manege.exe") continue;
            string? name = null;
            try { name = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch { }
            if (string.IsNullOrWhiteSpace(name)) name = known[exe] is { Length: > 0 } tip ? tip : Path.GetFileNameWithoutExtension(exe);
            result.Add(new Hidden(name, exe, ImageService.ShellIcon(exe, 64), ids));
        }
        return result.OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // Windows écrit parfois un dossier connu sous forme de code entre accolades.
    private static string? Expand(string path)
    {
        if (!path.StartsWith('{')) return path;
        var end = path.IndexOf('}');
        if (end < 0 || !Guid.TryParse(path[..(end + 1)], out var id) || SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var pointer) != 0) return null;
        try { return Marshal.PtrToStringUni(pointer) + path[(end + 1)..]; }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
