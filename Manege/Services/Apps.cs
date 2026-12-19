using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Manege.Services;

internal sealed class AppEntry
{
    internal required string Launch { get; init; }   // Ce qu'on ouvre : raccourci, programme ou appli du Store.
    internal required string Name { get; init; }
    internal string? Exe { get; init; }
    internal string? AppId { get; init; }
    internal BitmapSource? Icon { get; init; }
    internal bool Pinned { get; set; }
    internal List<IntPtr> Windows { get; set; } = [];
    internal bool Active { get; set; }
    // Les notifications pas encore vues, et vrai quand l'appli réclame l'attention sans donner de numéro.
    internal int Unread { get; set; }
    internal bool Calls { get; set; }
    // Discord : ses clignotements, le dernier compté, et si sa pastille de Windows est apparue depuis.
    internal bool IsDiscord => Path.GetFileName(Exe ?? "").StartsWith("Discord", StringComparison.OrdinalIgnoreCase) || AppId is null && Name.StartsWith("Discord", StringComparison.OrdinalIgnoreCase);
    internal Flashes Flashes { get; } = new();
    internal long Flashed { get; set; } = long.MinValue / 2;
    internal bool Badged { get; set; }
    internal double Jump { get; set; }
    internal double X { get; set; }
    internal double Shift { get; set; }   // Le chemin qui reste à faire pour rejoindre sa place.

    // La couleur principale du logo : la lumière sous l'appli quand elle est ouverte.
    private (Brush Full, Brush Glow)? light;
    internal (Brush Full, Brush Glow) Light => light ??= MakeLight();

    private (Brush, Brush) MakeLight()
    {
        var color = Icon is { } icon && Music.Pick(icon) is var picked && picked != Music.Default ? picked.Item1 : Color.FromRgb(0xE8, 0xE4, 0xE0);
        var full = new SolidColorBrush(color);
        var glow = new LinearGradientBrush(Color.FromArgb(0, color.R, color.G, color.B), Color.FromArgb(0x78, color.R, color.G, color.B), 90);
        full.Freeze();
        glow.Freeze();
        return (full, glow);
    }

    internal bool Owns(Windows32.Owner owner)
    {
        if (AppId is not null || owner.AppId is not null && Exe is null) return string.Equals(AppId, owner.AppId, StringComparison.OrdinalIgnoreCase);
        if (Exe is null) return false;
        if (Exe.Equals(owner.Exe, StringComparison.OrdinalIgnoreCase)) return true;
        // Discord et d'autres se rangent dans un sous-dossier qui change à chaque version.
        return Path.GetFileName(Exe).Equals(Path.GetFileName(owner.Exe), StringComparison.OrdinalIgnoreCase)
            && owner.Exe.StartsWith(Path.GetDirectoryName(Exe) + "\\", StringComparison.OrdinalIgnoreCase);
    }
}

// Les applis de la barre : celles qu'on garde, puis celles qui sont ouvertes.
internal static class Apps
{
    private const string StorePrefix = @"shell:AppsFolder\";

    internal static List<string> PinnedInWindows()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        try { return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.lnk").OrderBy(File.GetCreationTimeUtc).ToList() : []; }
        catch { return []; }
    }

    internal static AppEntry? FromPath(string path)
    {
        if (path.StartsWith(StorePrefix, StringComparison.OrdinalIgnoreCase))
            return new AppEntry { Launch = path, Name = NameOf(path) ?? "Appli", AppId = path[StorePrefix.Length..], Icon = ImageService.ShellIcon(path, 64), Pinned = true };
        if (!File.Exists(path)) return null;
        string? exe = path;
        if (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            exe = TargetOf(path);
            // Le raccourci « Explorateur de fichiers » de Windows n'indique aucun programme.
            if (string.IsNullOrEmpty(exe)) exe = Path.GetFileName(path).Contains("Explorer", StringComparison.OrdinalIgnoreCase) ? ExplorerPath : null;
        }
        return new AppEntry { Launch = path, Name = NameOf(path) ?? Path.GetFileNameWithoutExtension(path), Exe = exe, Icon = ImageService.ShellIcon(path, 64), Pinned = true };
    }

    private static string ExplorerPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    internal static AppEntry FromOwner(Windows32.Owner owner)
    {
        var launch = owner.AppId is { } id ? StorePrefix + id : owner.Exe;
        var name = owner.AppId is not null ? NameOf(launch) : null;
        if (name is null)
            try { name = FileVersionInfo.GetVersionInfo(owner.Exe).FileDescription; } catch { }
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(owner.Exe);
        return new AppEntry { Launch = launch, Name = name, Exe = owner.Exe, AppId = owner.AppId, Icon = ImageService.ShellIcon(launch, 64) ?? ImageService.ShellIcon(owner.Exe, 64) };
    }

    // Met la liste à jour. Vrai si quelque chose est à redessiner.
    internal static bool Refresh(List<AppEntry> apps)
    {
        var open = new Dictionary<AppEntry, List<IntPtr>>();
        var changed = false;
        var front = Windows32.Foreground;
        foreach (var hwnd in Windows32.TaskWindows())
        {
            if (Windows32.OwnerOf(hwnd) is not { } owner) continue;
            var app = apps.Find(a => a.Owns(owner));
            if (app is null)
            {
                apps.Add(app = FromOwner(owner));
                changed = true;
            }
            if (!open.TryGetValue(app, out var list)) open[app] = list = [];
            list.Add(hwnd);
        }
        foreach (var app in apps)
        {
            var now = open.TryGetValue(app, out var list) ? list : [];
            var active = now.Contains(front);
            changed |= now.Count > 0 != app.Windows.Count > 0 || active != app.Active;
            (app.Windows, app.Active) = (now, active);
            // Ouverte devant nous : c'est vu.
            if (active && (app.Unread > 0 || app.Calls)) (app.Unread, app.Calls, changed) = (0, false, true);
            if (now.Count == 0) app.Calls = false;
        }
        return apps.RemoveAll(a => !a.Pinned && a.Windows.Count == 0) > 0 || changed;
    }

    private static string? TargetOf(string shortcut)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            return shell.CreateShortcut(shortcut).TargetPath as string;
        }
        catch { return null; }
    }

    // Le nom affiché par Windows, dans la langue du PC.
    private static string? NameOf(string path)
    {
        try
        {
            SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _);
            try
            {
                SHGetNameFromIDList(pidl, 0, out var name);
                return Path.GetExtension(name).ToLowerInvariant() is ".lnk" or ".exe" ? Path.GetFileNameWithoutExtension(name) : name;
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        catch { return null; }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint wanted, out uint found);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHGetNameFromIDList(IntPtr pidl, uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
}
