using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace Turbine;

// Une appli ouverte, avec tous ses programmes.
internal sealed class Appli
{
    internal required string Key, Name, Exe;
    internal string? StoreId;
    internal List<int> Pids = [];
    internal long Memory;
    internal int Links;
    internal bool Windowed;
}

// Les applis ouvertes, ce qu'elles prennent, et comment les fermer sans rien casser.
internal static class Applis
{
    // Elles ne se coupent jamais : Windows, les pilotes, et nos applis à nous.
    private static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "Turbine", "Manege", "Vitrine", "Poche", "Barillet", "Jaquette", "Benne", "nusa", "Burger", "msedgewebview2", "ApplicationFrameHost", "TextInputHost", "SystemSettings",
        "SearchHost", "ShellExperienceHost", "StartMenuExperienceHost", "RuntimeBroker", "PhoneExperienceHost", "Widgets", "WidgetService", "Taskmgr", "powershell", "pwsh", "cmd", "WindowsTerminal", "conhost", "OpenConsole", "dotnet", "MSBuild", "VBCSCompiler", "node", "python", "git", "bash"
    };
    private static readonly string[] Drivers = ["nvidia", "nvcontainer", "amd", "radeon", "intel", "realtek", "rtk", "asus", "armoury", "lenovo", "dell", "acer", "logi", "lghub", "razer", "corsair", "steelseries", "easyanticheat", "vgc", "vgtray", "beservice"];
    private static readonly string[] Games = [@"\steamapps\common\", @"\GOG Games\", @"\XboxGames\", @"\Riot Games\", @"\Roblox\"];
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "opera", "brave", "vivaldi" };
    // Coupées d'office la première fois : elles n'ont rien à enregistrer. Les autres restent, sauf si la personne clique dessus.
    internal static readonly HashSet<string> Light = new(StringComparer.OrdinalIgnoreCase) { "Spotify", "EpicGamesLauncher", "GalaxyClient", "EADesktop", "UbisoftConnect", "upc", "Battle.net", "OneDrive" };
    // En appel ou en musique, ralentir s'entendrait.
    private static readonly HashSet<string> Alive = new(StringComparer.OrdinalIgnoreCase) { "Discord", "Spotify", "obs64", "Teams", "ms-teams" };

    // Un jeu, ou ce qui le fait marcher : Steam fermé, ses jeux se ferment aussi.
    internal static bool IsGame(string exe)
    {
        var name = Path.GetFileNameWithoutExtension(exe);
        return Array.Exists(Games, g => exe.Contains(g, StringComparison.OrdinalIgnoreCase))
            || exe.Contains(@"\Epic Games\", StringComparison.OrdinalIgnoreCase) && !exe.Contains(@"\Launcher\", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase) || name.ToLowerInvariant() is "java" or "javaw" or "steam" or "steamwebhelper";
    }

    // Le jeu qui est devant, sans compter son lanceur.
    internal static string? FrontGame()
    {
        var exe = Fenetres.ExeOf(Fenetres.Front);
        var name = Path.GetFileNameWithoutExtension(exe);
        return exe is not null && IsGame(exe) && name!.ToLowerInvariant() is not ("steam" or "steamwebhelper" or "java" or "javaw" or "robloxstudiobeta" or "wallpaper32" or "wallpaper64") ? name : null;
    }

    internal static bool Running(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    internal static bool Allowed(string exe)
    {
        var name = Path.GetFileNameWithoutExtension(exe);
        // Outil de développement : seulement les fausses applis de l'essai.
        if (Soi.Capture) return name.StartsWith("Cobaye", StringComparison.Ordinal);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        return !Never.Contains(name) && !exe.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && !IsGame(exe)
            && !Array.Exists(Drivers, d => name.StartsWith(d, StringComparison.OrdinalIgnoreCase) || d.Length > 4 && exe.Contains($@"\{d}", StringComparison.OrdinalIgnoreCase));
    }

    internal static List<Appli> Open()
    {
        var found = new Dictionary<string, Appli>(StringComparer.OrdinalIgnoreCase);
        var links = Links();
        using var me = Process.GetCurrentProcess();
        var session = me.SessionId;
        var windows = Fenetres.Open().Select(Fenetres.ExeOf).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                try { if (process.SessionId != session || process.Id == Environment.ProcessId) continue; } catch { continue; }
                if (Read(process.Id) is not { } p || !Allowed(p.Exe)) continue;
                var key = Path.GetFileNameWithoutExtension(p.Exe);
                if (!found.TryGetValue(key, out var app)) found[key] = app = new Appli { Key = key, Name = NameOf(p.Exe), Exe = p.Exe, StoreId = p.Store };
                app.Pids.Add(process.Id);
                app.Memory += p.Memory;
                app.Links += links.GetValueOrDefault(process.Id);
                app.Windowed |= windows.Contains(p.Exe);
            }
        return [.. found.Values.Where(a => a.Windowed || a.Memory > 120_000_000 || a.Links > 0)];
    }

    private static string NameOf(string exe)
    {
        string? name = null;
        try { name = FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim(); } catch { }
        return string.IsNullOrEmpty(name) || name.Length > 26 ? Path.GetFileNameWithoutExtension(exe) : name;
    }

    private static (string Exe, string? Store, long Memory)? Read(int pid)
    {
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            if (!QueryFullProcessImageName(process, 0, path, ref length)) return null;
            var id = new StringBuilder(512);
            var size = id.Capacity;
            // La mémoire que lui seul occupe, comme dans le Gestionnaire des tâches.
            var m = new Memory { Size = Marshal.SizeOf<Memory>() };
            if (!K32GetProcessMemoryInfo(process, ref m, m.Size))
            {
                m.Size = 80;
                K32GetProcessMemoryInfo(process, ref m, 80);
                m.PrivateSet = m.Private;
            }
            return (path.ToString(), GetApplicationUserModelId(process, ref size, id) == 0 ? id.ToString() : null, (long)m.PrivateSet);
        }
        finally { CloseHandle(process); }
    }

    // Combien de liaisons Internet chaque programme tient en ce moment.
    private static Dictionary<int, int> Links()
    {
        var count = new Dictionary<int, int>();
        foreach (var (family, row, state, far, owner) in new[] { (2, 24, 0, 12, 20), (23, 56, 48, 24, 52) })
        {
            var size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 5, 0);
            size += 4096;
            var table = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(table, ref size, false, family, 5, 0) != 0) continue;
                for (var i = 0; i < Marshal.ReadInt32(table); i++)
                {
                    var at = table + 4 + i * row;
                    if (Marshal.ReadInt32(at, state) != 5) continue;
                    var address = new byte[family == 2 ? 4 : 16];
                    Marshal.Copy(at + far, address, 0, address.Length);
                    if (IPAddress.IsLoopback(new IPAddress(address))) continue;
                    var pid = Marshal.ReadInt32(at, owner);
                    count[pid] = count.GetValueOrDefault(pid) + 1;
                }
            }
            finally { Marshal.FreeHGlobal(table); }
        }
        return count;
    }

    // ——— Fermer, sans jamais forcer ———

    internal enum Result { Closed, Hidden, Kept }

    private static bool Same(string? exe, Appli app) => string.Equals(Path.GetFileNameWithoutExtension(exe), app.Key, StringComparison.OrdinalIgnoreCase);
    private static List<int> Left(Appli app) => app.Pids.FindAll(pid => Same(Read(pid)?.Exe, app));
    private static List<IntPtr> WindowsOf(Appli app) => Fenetres.Open().FindAll(w => Same(Fenetres.ExeOf(w), app));

    private static async Task<bool> Until(Func<bool> done, int ms)
    {
        var start = Environment.TickCount64;
        while (!done())
        {
            if (Environment.TickCount64 - start > ms) return false;
            await Task.Delay(120);
        }
        return true;
    }

    // asks : prévenu si l'appli attend une réponse, par exemple pour enregistrer.
    internal static async Task<Result> Close(Appli app, Action asks, int patience = 20_000)
    {
        var had = false;
        // Un navigateur retient tous ses onglets quand on lui dit que la session se termine, pas quand on ferme ses fenêtres une à une.
        if (!Browsers.Contains(app.Key))
        {
            var windows = WindowsOf(app);
            had = windows.Count > 0;
            windows.ForEach(Fenetres.Close);
            if (had && !await Until(() => WindowsOf(app).Count == 0, 2500))
            {
                asks();
                if (!await Until(() => WindowsOf(app).Count == 0, patience)) return Result.Kept;
            }
            if (await Until(() => Left(app).Count == 0, had ? 1500 : 0)) return Result.Closed;
        }
        // Elle reste cachée près de l'horloge : on lui demande de s'arrêter comme quand Windows s'éteint. Elle peut refuser.
        var left = Left(app);
        await Task.Run(() => EndSession(left));
        if (await Until(() => Left(app).Count == 0, 4000)) return Result.Closed;
        return had ? Result.Hidden : Result.Kept;
    }

    private static void EndSession(List<int> pids)
    {
        var key = new StringBuilder(64);
        if (RmStartSession(out var session, 0, key) != 0) return;
        try
        {
            var list = new List<Unique>();
            foreach (var pid in pids)
                try
                {
                    using var p = Process.GetProcessById(pid);
                    var t = p.StartTime.ToFileTime();
                    list.Add(new Unique { Pid = pid, Low = (uint)t, High = (uint)(t >> 32) });
                }
                catch { }
            if (list.Count > 0 && RmRegisterResources(session, 0, null, (uint)list.Count, [.. list], 0, null) == 0) RmShutdown(session, 0, IntPtr.Zero);
        }
        finally { RmEndSession(session); }
    }

    internal static bool Reopen(Fermee app)
    {
        var here = Process.GetProcessesByName(app.Key);
        foreach (var p in here) p.Dispose();
        // Déjà rouverte par la personne : rien à faire.
        if (here.Length > 0 && !app.Hidden) return true;
        try
        {
            var start = app.StoreId is { } id ? new ProcessStartInfo(@"shell:AppsFolder\" + id) : new ProcessStartInfo(app.Exe) { WorkingDirectory = Path.GetDirectoryName(app.Exe)! };
            if (Browsers.Contains(app.Key)) start.Arguments = "--restore-last-session";
            (start.UseShellExecute, start.WindowStyle) = (true, ProcessWindowStyle.Minimized);
            Process.Start(start)?.Dispose();
            return true;
        }
        catch { return false; }
    }

    // ——— Celles qu'on garde passent au second plan du processeur ———

    internal static void Slow(IEnumerable<Appli> apps, bool slow)
    {
        foreach (var app in apps)
        {
            if (slow && Alive.Contains(app.Key)) continue;
            foreach (var pid in app.Pids)
            {
                var process = OpenProcess(0x0200, false, pid);
                if (process == IntPtr.Zero) continue;
                var state = new Throttle { Version = 1, Mask = slow ? 1u : 0, State = slow ? 1u : 0 };
                SetProcessInformation(process, 4, ref state, 12);
                CloseHandle(process);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Throttle { public uint Version, Mask, State; }
    [StructLayout(LayoutKind.Sequential)] private struct Unique { public int Pid; public uint Low, High; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public int Size, Faults; public nuint PeakSet, Set, QuotaPeakPaged, QuotaPaged, QuotaPeakNon, QuotaNon, Pagefile, PeakPagefile, Private, PrivateSet; public ulong Shared; }
    [DllImport("kernel32.dll")] private static extern bool K32GetProcessMemoryInfo(IntPtr process, ref Memory memory, int size);
    [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(IntPtr process, int kind, ref Throttle state, int size);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);
    [DllImport("iphlpapi.dll")] private static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int kind, int reserved);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmRegisterResources(uint session, uint files, string[]? names, uint apps, Unique[] list, uint services, string[]? serviceNames);
    [DllImport("rstrtmgr.dll")] private static extern int RmShutdown(uint session, int flags, IntPtr progress);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
}
