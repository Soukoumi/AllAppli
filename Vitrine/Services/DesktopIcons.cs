using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Vitrine.Services;

// Les icônes du bureau Windows : où elles sont, et masquer celles qu'on range dans un groupe.
internal static class DesktopIcons
{
    internal static readonly string[] Folders =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
    ];

    // Icônes spéciales de Windows : identifiant, adresse, nom, affichée par défaut.
    private static readonly (string Id, string Target, string Name, bool Default)[] Special =
    [
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "shell:RecycleBinFolder", "Corbeille", true),
        ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "shell:MyComputerFolder", "Ce PC", false),
        ("{59031A47-3F72-44A7-89C5-5595FE6B30EE}", "shell:UsersFilesFolder", "Mes fichiers", false)
    ];

    internal const string RecycleBin = "shell:RecycleBinFolder";

    internal static bool IsSpecial(string target) => target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);

    internal static bool OnDesktop(string target) => IsSpecial(target)
        || Folders.Contains(Path.GetDirectoryName(target) ?? "", StringComparer.OrdinalIgnoreCase);

    internal static bool Exists(string? target) =>
        !string.IsNullOrWhiteSpace(target) && (IsSpecial(target) || File.Exists(target) || Directory.Exists(target));

    // Un raccourci qui a quitté le bureau, jeté ou mis de côté par Benne. Il garde sa place dans le groupe, au cas où il revient.
    internal static bool Gone(string target) => !IsSpecial(target) && OnDesktop(target) && !Exists(target);

    // Le même raccourci, passé d'un bureau à l'autre : celui de tous les comptes, ou celui de la personne.
    internal static string? Moved(string target) => !Gone(target) ? null
        : Folders.Select(f => Path.Combine(f, Path.GetFileName(target))).FirstOrDefault(File.Exists);

    // Prévient quand un fichier arrive sur le bureau ou en part.
    internal static List<FileSystemWatcher> Watch(Action changed)
    {
        var all = new List<FileSystemWatcher>();
        foreach (var folder in Folders.Where(Directory.Exists))
            try
            {
                var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName };
                watcher.Created += (_, _) => changed();
                watcher.Deleted += (_, _) => changed();
                watcher.Renamed += (_, _) => changed();
                watcher.EnableRaisingEvents = true;
                all.Add(watcher);
            }
            catch { }
        return all;
    }

    internal static string NameOf(string target)
    {
        if (IsSpecial(target)) return Special.FirstOrDefault(s => s.Target == target).Name ?? WindowsName(target);
        return Directory.Exists(target) ? Path.GetFileName(target) : Path.GetFileNameWithoutExtension(target);
    }

    private static readonly string[] Apps =
        [".lnk", ".url", ".exe", ".appref-ms", ".bat", ".cmd", ".com", ".msi", ".jar", ".scr", ".pif", ".msc", ".cpl", ".vbs", ".ps1", ".website", ".application"];

    // Tout ce qui se lance : raccourcis, jeux, programmes, et les icônes de Windows (Corbeille, Ce PC…).
    internal static bool IsApp(string path) => IsSpecial(path) || Apps.Contains(Path.GetExtension(path).ToLowerInvariant()) && !Directory.Exists(path);

    // Une appli du bureau : Vitrine la masque quand elle est dans un groupe. Jamais un dossier ni un document.
    // Les icônes de Windows (Corbeille…) restent aussi sur le bureau : les masquer fait retasser toutes les autres.
    internal static bool IsDesktopApp(string target) => !IsSpecial(target) && OnDesktop(target) && IsApp(target);

    // Windows appelle ses propres icônes « ::{identifiant} ».
    private static string KeyOf(string name) => !name.StartsWith("::") ? name
        : Special.FirstOrDefault(s => name.EndsWith(s.Id, StringComparison.OrdinalIgnoreCase)).Target ?? "shell:" + name;

    private static string WindowsName(string target)
    {
        try
        {
            SHParseDisplayName(target, IntPtr.Zero, out var pidl, 0, out _);
            try
            {
                SHGetNameFromIDList(pidl, 0, out var name);
                return name;
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        catch { return "Windows"; }
    }

    // « Caché » ne suffit pas : beaucoup de PC affichent les fichiers cachés. Avec « système » en plus, l'icône disparaît vraiment.
    internal static bool SetHidden(string path, bool hidden)
    {
        const FileAttributes flags = FileAttributes.Hidden | FileAttributes.System;
        try
        {
            if (!File.Exists(path)) return !hidden;
            var current = File.GetAttributes(path);
            var wanted = hidden ? current | flags : current & ~flags;
            if (wanted == current) return true;
            File.SetAttributes(path, wanted);
            Refresh();
            return true;
        }
        catch { return false; } // Bureau commun à tous les comptes : il faudrait être administrateur.
    }

    // Comme F5 sur le bureau. Sans ça, Windows garde en transparent une icône qui vient d'être masquée.
    internal static void Refresh()
    {
        var view = GetParent(IconList());
        if (view != IntPtr.Zero) PostMessage(view, 0x0111, 0x7103, 0);
    }

    internal static double IconSize
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Bags\1\Desktop");
            return key?.GetValue("IconSize") is int size and >= 16 and <= 256 ? size : 48;
        }
    }

    // Attend, sans presque rien coûter, qu'on appuie sur le bouton de la souris. Donne l'endroit où elle était juste avant.
    internal static void OnPress(Action<System.Windows.Point> pressed) => new Thread(() =>
    {
        var last = default(NativePoint);
        var down = false;
        while (true)
        {
            Thread.Sleep(15);
            var now = MouseDown;
            if (!now) GetCursorPos(out last);
            else if (!down)
            {
                var dpi = Math.Max(96, GetDpiForWindow(IconList())) / 96.0;
                pressed(new System.Windows.Point(last.X / dpi, last.Y / dpi));
            }
            down = now;
        }
    }) { IsBackground = true }.Start();

    internal static bool CursorOnDesktop(out System.Windows.Point cursor)
    {
        GetCursorPos(out var point);
        var list = IconList();
        var dpi = Math.Max(96, GetDpiForWindow(list)) / 96.0;
        cursor = new System.Windows.Point(point.X / dpi, point.Y / dpi);
        return list != IntPtr.Zero && WindowFromPoint(point) == list;
    }

    internal static bool MouseDown => (GetAsyncKeyState(1) & 0x8000) != 0;

    internal static void Show(bool visible)
    {
        if (Store.Capture) return;
        var list = IconList();
        if (list != IntPtr.Zero && IsWindowVisible(list) != visible) ShowWindow(list, visible ? 5 : 0);
    }

    // L'emplacement actuel de chaque icône de Windows, pour garder le même rangement.
    internal static Dictionary<string, System.Windows.Point> Positions()
    {
        var result = new Dictionary<string, System.Windows.Point>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var view = View();
            var list = IconList();
            var dpi = GetDpiForWindow(list) / 96.0;
            view.ItemCount(2, out var count);
            for (var i = 0; i < count; i++)
            {
                view.Item(i, out var pidl);
                try
                {
                    view.GetItemPosition(pidl, out var point);
                    SHGetNameFromIDList(pidl, 0x80028000, out var name);
                    ClientToScreen(list, ref point);
                    result[KeyOf(name)] = new System.Windows.Point(point.X / dpi, point.Y / dpi);
                }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
        }
        catch { }
        return result;
    }

    internal static bool IsHidden(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.Hidden | FileAttributes.System); }
        catch { return false; }
    }

    // Remet chaque icône où elle était, ou juste à côté si une autre a pris la place.
    // Renvoie celles que Windows n'affiche pas encore.
    // « busy » : ce que les widgets recouvrent, où aucune icône ne doit finir.
    internal static List<string> Place(IReadOnlyDictionary<string, double[]> places, IReadOnlyList<System.Windows.Rect>? busy = null)
    {
        var missing = places.Keys.ToList();
        try
        {
            var view = View();
            var list = IconList();
            var dpi = GetDpiForWindow(list) / 96.0;
            view.GetSpacing(out var step);
            view.ItemCount(2, out var count);
            var items = new List<(IntPtr Pidl, string Name, NativePoint At)>();
            try
            {
                for (var i = 0; i < count; i++)
                {
                    view.Item(i, out var pidl);
                    items.Add((pidl, "", default));
                    view.GetItemPosition(pidl, out var at);
                    SHGetNameFromIDList(pidl, 0x80028000, out var name);
                    items[^1] = (pidl, KeyOf(name), at);
                }
                var taken = items.Where(i => !places.ContainsKey(i.Name)).Select(i => i.At).ToList();
                GetClientRect(list, out var area);
                var corner = default(NativePoint);
                ClientToScreen(list, ref corner);
                var size = IconSize;
                bool Covered(NativePoint p) => busy is not null && Under(new System.Windows.Rect((p.X + corner.X) / dpi, (p.Y + corner.Y) / dpi, size, size), busy);
                foreach (var (pidl, name, _) in items)
                {
                    if (!places.TryGetValue(name, out var place)) continue;
                    var wanted = new NativePoint { X = (int)Math.Round(place[0] * dpi), Y = (int)Math.Round(place[1] * dpi) };
                    ScreenToClient(list, ref wanted);
                    var spot = Spot(wanted, step, area.Right, area.Bottom, taken, Covered);
                    taken.Add(spot);
                    view.SelectAndPositionItems(1, [pidl], [spot], 0x80);
                    missing.Remove(missing.First(m => m.Equals(name, StringComparison.OrdinalIgnoreCase)));
                }
            }
            finally { foreach (var item in items) Marshal.FreeCoTaskMem(item.Pidl); }
        }
        catch { }
        return missing;
    }

    // La case libre la plus proche de celle qu'on veut.
    internal static NativePoint Spot(NativePoint wanted, NativePoint step, int right, int bottom, List<NativePoint> taken, Func<NativePoint, bool> covered) =>
        (from dx in Enumerable.Range(-40, 81)
         from dy in Enumerable.Range(-25, 51)
         let p = new NativePoint { X = wanted.X + dx * step.X, Y = wanted.Y + dy * step.Y }
         where dx == 0 && dy == 0 || p.X >= 0 && p.Y >= 0 && p.X + step.X <= right && p.Y + step.Y <= bottom
         where !covered(p) && !taken.Any(t => Math.Abs(t.X - p.X) < step.X * 0.6 && Math.Abs(t.Y - p.Y) < step.Y * 0.6)
         orderby Math.Pow(p.X - wanted.X, 2) + Math.Pow(p.Y - wanted.Y, 2)
         select p).Append(wanted).First();

    // La place d'une icône avec son nom.
    internal static System.Windows.Rect Area(System.Windows.Rect icon) => new(icon.X - 8, icon.Y, icon.Width + 16, icon.Height + 30);

    // Un widget posé pile contre l'icône ne la cache pas : on laisse quelques pixels.
    internal static bool Under(System.Windows.Rect icon, IEnumerable<System.Windows.Rect> cards) =>
        cards.Any(c => c.IntersectsWith(System.Windows.Rect.Inflate(Area(icon), -4, -4)));

    // « Réorganiser automatiquement les icônes » : Windows remet alors chaque icône à sa place, on ne peut pas les bouger.
    internal static bool AutoArranged
    {
        get { try { return View().GetAutoArrange() == 0; } catch { return false; } }
    }

    private static IFolderView View()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        object location = 0, root = Type.Missing;
        int hwnd = 0;
        object desktop = shell.Windows().FindWindowSW(ref location, ref root, 8, ref hwnd, 1);
        var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        var browserId = typeof(IShellBrowser).GUID;
        ((IServiceProvider)desktop).QueryService(ref service, ref browserId, out var browser);
        ((IShellBrowser)browser).QueryActiveShellView(out var active);
        return (IFolderView)active;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint wanted, out uint found);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hwnd, ref NativePoint point);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        void QueryService(ref Guid service, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow(); void ContextSensitiveHelp(); void InsertMenusSB(); void SetMenuSB(); void RemoveMenusSB();
        void SetStatusTextSB(); void EnableModelessSB(); void TranslateAcceleratorSB(); void BrowseObject();
        void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
        void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }

    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        void GetCurrentViewMode(); void SetCurrentViewMode(); void GetFolder();
        void Item(int index, out IntPtr pidl);
        void ItemCount(uint flags, out int count);
        void Items(); void GetSelectionMarkedItem(); void GetFocusedItem();
        void GetItemPosition(IntPtr pidl, out NativePoint point);
        void GetSpacing(out NativePoint step);
        void GetDefaultSpacing();
        [PreserveSig] int GetAutoArrange();
        void SelectItem();
        void SelectAndPositionItems(uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, [MarshalAs(UnmanagedType.LPArray)] NativePoint[] points, uint flags);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHGetNameFromIDList(IntPtr pidl, uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static IntPtr iconList;

    // Gardée : on la demande à chaque instant pendant un clic.
    private static IntPtr IconList() => IsWindow(iconList) ? iconList : iconList = FindIconList();

    private static IntPtr FindIconList()
    {
        var view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        for (var worker = IntPtr.Zero; view == IntPtr.Zero;)
        {
            worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
            if (worker == IntPtr.Zero) return IntPtr.Zero;
            view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        }
        return FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? windowName);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
}
