using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Benne;

// Une appli enlevée de l'écran : son raccourci, gardé de côté.
public sealed class Garde
{
    public string From { get; set; } = "";
    public string File { get; set; } = "";
}

internal sealed class Icone
{
    internal required string Name, Path;
    internal string? Target;
    internal DateTime? Last;
    // Sur l'écran de tous les comptes : Windows demande un accord pour l'enlever.
    internal bool Shared;
    internal Garde? Kept;
    internal bool Asleep => Last is { } l && (DateTime.Now - l).TotalDays > 60;
}

internal static class Ecran
{
    internal static string Mine = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    internal static string Shared = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    private static string Aside => System.IO.Path.Combine(Soi.Folder, "ecran");

    internal static List<Icone> Find(List<Garde> kept)
    {
        var usage = Usage();
        var steam = Steam();
        var all = new List<Icone>();
        foreach (var (folder, shared) in new[] { (Mine, false), (Shared, true) })
            try { foreach (var file in Directory.EnumerateFiles(folder)) if (Read(file, shared) is { } i) all.Add(i); } catch { }
        foreach (var g in kept.Where(g => File.Exists(g.File)))
            if (Read(g.File, false) is { } i) { i.Kept = g; i.Name = NameOf(g.From); all.Add(i); }
        return all;

        Icone? Read(string file, bool shared)
        {
            var end = System.IO.Path.GetExtension(file).ToLowerInvariant();
            string? target = null;
            if (end == ".lnk") { target = TargetOf(file); if (target is { Length: > 0 } && !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null; }
            else if (end == ".url")
            {
                try { target = File.ReadLines(file).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))?[4..]; } catch { }
                // Un site web n'est pas une appli.
                if (target is null || target.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
            }
            else if (end is not (".appref-ms" or ".exe")) return null;
            // Un programme posé là en vrai n'est pas un raccourci : on n'y touche pas.
            if (end == ".exe") return null;
            var tail = "\\" + System.IO.Path.GetFileName(file);
            DateTime? last = null;
            foreach (var (path, when) in usage)
                if ((path.EndsWith(tail, StringComparison.OrdinalIgnoreCase) || target is { Length: > 0 } && path.Equals(target, StringComparison.OrdinalIgnoreCase)) && (last is null || when > last)) last = when;
            if (target is not null && Regex.Match(target, @"^steam://rungameid/(\d+)") is { Success: true } m && steam.TryGetValue(m.Groups[1].Value, out var played) && (last is null || played > last)) last = played;
            return new Icone { Name = NameOf(file), Path = file, Target = target, Last = last, Shared = shared };
        }
    }

    private static string NameOf(string file) => Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(file), @"\s*-\s*(Raccourci|Shortcut)$", "", RegexOptions.IgnoreCase);

    // Les jeux Steam notent à part où est leur logo : Windows l'oublie quand le raccourci change de dossier.
    internal static string LogoOf(string file)
    {
        if (!file.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return file;
        try { return File.ReadLines(file).FirstOrDefault(l => l.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))?[9..].Trim() is { Length: > 0 } logo && File.Exists(logo) ? logo : file; }
        catch { return file; }
    }

    // D'abord une copie vérifiée, ensuite seulement le raccourci quitte l'écran. Rend celles qui sont bien parties.
    internal static List<Icone> Remove(List<Icone> icons, List<Garde> kept, Action save, IntPtr owner)
    {
        var ready = new List<(Icone Icon, Garde Keep)>();
        Directory.CreateDirectory(Aside);
        foreach (var i in icons.Where(i => i.Kept is null))
            try
            {
                var copy = System.IO.Path.Combine(Aside, Guid.NewGuid().ToString("N")[..8] + System.IO.Path.GetExtension(i.Path));
                File.Copy(i.Path, copy);
                if (!File.ReadAllBytes(copy).AsSpan().SequenceEqual(File.ReadAllBytes(i.Path))) { File.Delete(copy); continue; }
                var keep = new Garde { From = i.Path, File = copy };
                kept.Add(keep);
                ready.Add((i, keep));
            }
            catch { }
        save();
        foreach (var (i, _) in ready.Where(r => !r.Icon.Shared)) try { File.Delete(i.Path); } catch { }
        var shared = ready.Where(r => r.Icon.Shared).Select(r => r.Icon.Path).ToList();
        if (shared.Count > 0) Jeter.Forever(shared, owner);
        var gone = new List<Icone>();
        foreach (var (i, keep) in ready)
        {
            if (!File.Exists(i.Path)) { (i.Kept, i.Path) = (keep, keep.File); gone.Add(i); continue; }
            // Refusé : elle est toujours sur l'écran, la copie ne sert plus.
            kept.Remove(keep);
            try { File.Delete(keep.File); } catch { }
        }
        save();
        return gone;
    }

    // Elle revient toujours sur l'écran de la personne, qui n'a pas besoin d'accord.
    internal static bool PutBack(Icone i, List<Garde> kept, Action save)
    {
        if (i.Kept is not { } keep) return false;
        try
        {
            var to = Corbeille.Free(System.IO.Path.Combine(Mine, System.IO.Path.GetFileName(keep.From)));
            File.Copy(keep.File, to);
            // Vitrine cache les raccourcis rangés dans ses groupes. Il revient visible, et elle le reprend si elle est ouverte.
            File.SetAttributes(to, File.GetAttributes(to) & ~(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly));
            kept.Remove(keep);
            save();
            try { File.Delete(keep.File); } catch { }
            (i.Kept, i.Path, i.Shared) = (null, to, false);
            return true;
        }
        catch { return false; }
    }

    private static string? TargetOf(string link)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            return shell.CreateShortcut(link).TargetPath as string;
        }
        catch { return null; }
    }

    // Le compteur de Windows note la dernière ouverture de chaque programme.
    private static List<(string Path, DateTime When)> Usage()
    {
        var found = new List<(string, DateTime)>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist");
            foreach (var id in root?.GetSubKeyNames() ?? [])
            {
                using var key = root!.OpenSubKey(id + @"\Count");
                foreach (var name in key?.GetValueNames() ?? [])
                {
                    if (key!.GetValue(name) is not byte[] { Length: >= 68 } b) continue;
                    var when = BitConverter.ToInt64(b, 60);
                    if (when <= 0) continue;
                    // Windows décale les lettres de treize places.
                    var path = new string([.. name.Select(c => char.IsAsciiLetterUpper(c) ? (char)('A' + (c - 'A' + 13) % 26) : char.IsAsciiLetterLower(c) ? (char)('a' + (c - 'a' + 13) % 26) : c)]);
                    // Les dossiers connus sont notés par leur numéro.
                    if (path.Length > 38 && path[0] == '{' && Guid.TryParse(path[..38], out var known) && SHGetKnownFolderPath(known, 0, IntPtr.Zero, out var place) == 0)
                    {
                        path = Marshal.PtrToStringUni(place) + path[38..];
                        Marshal.FreeCoTaskMem(place);
                    }
                    found.Add((path, DateTime.FromFileTime(when)));
                }
            }
        }
        catch { }
        return found;
    }

    // Steam tient sa propre date pour chaque jeu.
    private static Dictionary<string, DateTime> Steam()
    {
        var found = new Dictionary<string, DateTime>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is not string root) return found;
            foreach (var account in Directory.GetDirectories(System.IO.Path.Combine(root, "userdata")))
            {
                var file = System.IO.Path.Combine(account, @"config\localconfig.vdf");
                if (!File.Exists(file)) continue;
                using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                foreach (Match m in Regex.Matches(reader.ReadToEnd(), "\"(\\d+)\"\\s*\\{([^{}]*)"))
                    if (long.TryParse(Regex.Match(m.Groups[2].Value, "\"LastPlayed\"\\s+\"(\\d+)\"").Groups[1].Value, CultureInfo.InvariantCulture, out var s) && s > 86400
                        && DateTimeOffset.FromUnixTimeSeconds(s).LocalDateTime is var when && (!found.TryGetValue(m.Groups[1].Value, out var before) || when > before)) found[m.Groups[1].Value] = when;
            }
        }
        catch { }
        return found;
    }

    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
