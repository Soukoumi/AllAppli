using System.Runtime.InteropServices;

namespace Commun;

// Jeter un fichier comme le fait Windows : il part dans la corbeille, et on peut le reprendre.
internal static class Jeter
{
    // Vrai si tout est parti. Windows prévient lui-même quand un fichier ne tient pas dans la corbeille.
    internal static bool ToBin(IEnumerable<string> files, IntPtr owner = default) => Run(files, owner, 0x40 | 0x10 | 0x4000);

    // Sans retour. Windows demande l'accord de l'administrateur s'il le faut.
    internal static bool Forever(IEnumerable<string> files, IntPtr owner = default) => Run(files, owner, 0x10);

    private static bool Run(IEnumerable<string> files, IntPtr owner, ushort flags)
    {
        // Un disque entier ne se jette pas.
        var list = files.Where(f => Path.IsPathFullyQualified(f) && Path.GetPathRoot(f) is { } root && !string.Equals(Path.TrimEndingDirectorySeparator(f), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase) && Path.Exists(f)).ToList();
        if (list.Count == 0) return false;
        var order = new Order { Owner = owner, What = 3, From = string.Join('\0', list) + "\0\0", Flags = flags };
        return SHFileOperation(ref order) == 0 && !order.Stopped;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Order
    {
        public IntPtr Owner;
        public uint What;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Stopped;
        public IntPtr Names;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] private static extern int SHFileOperation(ref Order order);
}
