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

    internal static string NameOf(string target)
    {
        if (IsSpecial(target)) return Special.FirstOrDefault(s => s.Target == target).Name ?? target;
        return Directory.Exists(target) ? Path.GetFileName(target) : Path.GetFileNameWithoutExtension(target);
    }

    // Un raccourci posé sur le bureau : le seul genre de fichier que Vitrine masque.
    internal static bool IsDesktopShortcut(string target) => !IsSpecial(target) && OnDesktop(target)
        && Path.GetExtension(target).ToLowerInvariant() is (".lnk" or ".url");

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
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            object location = 0, root = Type.Missing;
            int hwnd = 0;
            object desktop = shell.Windows().FindWindowSW(ref location, ref root, 8, ref hwnd, 1);
            var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            var browserId = typeof(IShellBrowser).GUID;
            ((IServiceProvider)desktop).QueryService(ref service, ref browserId, out var browser);
            ((IShellBrowser)browser).QueryActiveShellView(out var active);
            var view = (IFolderView)active;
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
                    var special = Special.FirstOrDefault(s => name.EndsWith(s.Id, StringComparison.OrdinalIgnoreCase));
                    result[special.Target ?? name] = new System.Windows.Point(point.X / dpi, point.Y / dpi);
                }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
        }
        catch { }
        return result;
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }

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
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void SHGetNameFromIDList(IntPtr pidl, uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static IntPtr IconList()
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
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
}
