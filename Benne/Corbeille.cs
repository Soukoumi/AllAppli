using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Benne;

internal enum Sorte { Photos, Applis, Vidéos, Autres }

// Une chose jetée : le fichier lui-même, et la fiche où Windows note d'où il vient.
internal sealed class Jete
{
    internal required string From, Real, Note;
    internal long Size;
    internal DateTime When;
    internal string Name => Path.GetExtension(From).ToLowerInvariant() is ".lnk" or ".url" ? Path.GetFileNameWithoutExtension(From) : Path.GetFileName(From);
    internal string Kind => Directory.Exists(Real) ? "dossier" : Path.GetExtension(From).TrimStart('.').ToLowerInvariant();
    internal Sorte Sort => Directory.Exists(Real) ? Sorte.Autres : Kind switch
    {
        "jpg" or "jpeg" or "png" or "gif" or "bmp" or "webp" or "heic" or "tif" or "tiff" or "jfif" => Sorte.Photos,
        "mp4" or "mov" or "mkv" or "avi" or "webm" or "wmv" or "m4v" => Sorte.Vidéos,
        "exe" or "msi" or "lnk" or "url" or "msix" or "appx" => Sorte.Applis,
        _ => Sorte.Autres
    };
}

// La vraie corbeille de Windows. Rien n'en disparaît sans que la personne l'ait demandé.
internal static class Corbeille
{
    // Un dossier par disque, au nom du compte.
    internal static Func<IEnumerable<string>> Folders = () =>
    {
        var me = WindowsIdentity.GetCurrent().User?.Value;
        return me is null ? [] : DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => Path.Combine(d.Name, "$Recycle.Bin", me)).Where(Directory.Exists);
    };

    internal static List<Jete> Read()
    {
        var found = new List<Jete>();
        foreach (var folder in Folders())
            try
            {
                foreach (var note in Directory.EnumerateFiles(folder, "$I*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }))
                {
                    var real = Path.Combine(folder, "$R" + Path.GetFileName(note)[2..]);
                    // Windows laisse parfois une fiche derrière lui : sans son fichier, elle ne compte pas.
                    if (!Path.Exists(real)) continue;
                    try { if (Parse(File.ReadAllBytes(note)) is { } n) found.Add(new Jete { From = n.From, Size = n.Size, When = n.When, Real = real, Note = note }); } catch { }
                }
            }
            catch { }
        return [.. found.OrderByDescending(j => j.When)];
    }

    internal static (string From, long Size, DateTime When)? Parse(byte[] b)
    {
        if (b.Length < 28) return null;
        var version = BitConverter.ToInt64(b, 0);
        if (version is not (1 or 2)) return null;
        var text = version == 2 ? Encoding.Unicode.GetString(b, 28, Math.Min(BitConverter.ToInt32(b, 24) * 2, b.Length - 28)) : Encoding.Unicode.GetString(b, 24, b.Length - 24);
        var end = text.IndexOf('\0');
        if (end >= 0) text = text[..end];
        return Path.IsPathFullyQualified(text) ? (text, BitConverter.ToInt64(b, 8), DateTime.FromFileTime(BitConverter.ToInt64(b, 16))) : null;
    }

    // Retour à la place d'avant. Si un autre fichier y est déjà, celui-ci prend un numéro : rien n'est écrasé.
    internal static string? Restore(Jete j)
    {
        try
        {
            var folder = Path.GetDirectoryName(j.From)!;
            Directory.CreateDirectory(folder);
            var to = Free(j.From);
            if (Directory.Exists(j.Real)) Directory.Move(j.Real, to); else File.Move(j.Real, to);
            try { File.Delete(j.Note); } catch { }
            Tell(folder);
            return to;
        }
        catch { return null; }
    }

    internal static string Free(string path)
    {
        var (folder, name, end) = (Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
        for (var i = 2; Path.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}){end}");
        return path;
    }

    // Pour de bon. On ne touche qu'à un fichier de la corbeille.
    internal static bool Destroy(Jete j)
    {
        if (!Path.GetFileName(j.Real).StartsWith("$R", StringComparison.Ordinal) || !j.Real.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            if (Directory.Exists(j.Real))
            {
                foreach (var f in Directory.EnumerateFiles(j.Real, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    if ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(j.Real, true);
            }
            else if (File.Exists(j.Real)) { File.SetAttributes(j.Real, FileAttributes.Normal); File.Delete(j.Real); }
            File.Delete(j.Note);
            return true;
        }
        catch { return !Path.Exists(j.Real); }
    }

    // L'icône de la corbeille de Windows se met à jour.
    internal static void Told() { if (!Soi.Capture) SHUpdateRecycleBinIcon(); }
    private static void Tell(string folder) { if (!Soi.Capture) SHChangeNotify(0x1000, 5, folder, IntPtr.Zero); }

    [DllImport("shell32.dll")] private static extern int SHUpdateRecycleBinIcon();
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int what, uint flags, string path, IntPtr other);
}
