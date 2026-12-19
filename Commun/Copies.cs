using System.Collections.Specialized;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Commun;

internal sealed class Copy
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    // texte, lien, couleur, image ou fichiers.
    public string Kind { get; set; } = "texte";
    public string Text { get; set; } = "";
    public List<string> Files { get; set; } = [];
    public bool Pinned { get; set; }
    // Pour reconnaître une copie déjà là.
    public string Key { get; set; } = "";

    // Ce qu'on lit dans la liste : une seule ligne, sans les blancs du début.
    internal string Label => Kind switch
    {
        "image" => "Image",
        "fichiers" => Files.Count == 1 ? Path.GetFileName(Files[0].TrimEnd('\\')) : $"{Files.Count} fichiers",
        _ => string.Join(' ', Text.TrimStart()[..Math.Min(Text.TrimStart().Length, 400)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
    };
}

// Les copies de Poche sur le disque. Windows les chiffre avec ton compte : un autre utilisateur du PC ne peut pas les lire.
internal static class Copies
{
    internal const string Mark = "Poche.Copie";
    private static string Folder => Soi.Capture ? Soi.Folder : Soi.FolderOf("Poche");
    internal static string ListPath => Path.Combine(Folder, "copies.dat");
    private static string ImagePath(Copy c) => Path.Combine(Folder, "images", c.Id + ".dat");

    internal static List<Copy> Load()
    {
        try { if (File.Exists(ListPath)) return JsonSerializer.Deserialize<List<Copy>>(Unlock(File.ReadAllBytes(ListPath))) ?? []; }
        catch { }
        return [];
    }

    // Épinglées d'abord, puis les plus récentes.
    internal static List<Copy> Sort(List<Copy> copies) => [.. copies.Where(c => c.Pinned), .. copies.Where(c => !c.Pinned)];

    internal static void Save(List<Copy> copies) => Soi.Write(ListPath, Lock(JsonSerializer.SerializeToUtf8Bytes(copies)));
    internal static bool SaveImage(Copy copy, byte[] png) => Soi.Write(ImagePath(copy), Lock(png));

    // Efface du disque les images qui ne sont plus dans la liste.
    internal static void Sweep(IEnumerable<Copy> kept)
    {
        try
        {
            var names = kept.Select(c => c.Id).ToHashSet();
            foreach (var file in Directory.GetFiles(Path.Combine(Folder, "images"))) if (!names.Contains(Path.GetFileNameWithoutExtension(file))) File.Delete(file);
        }
        catch { }
    }

    internal static BitmapSource? Image(Copy copy, int width = 0)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (width > 0) image.DecodePixelWidth = width;
            image.StreamSource = new MemoryStream(Unlock(File.ReadAllBytes(ImagePath(copy))));
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    internal static Color? ColorOf(Copy copy)
    {
        try { return copy.Kind == "couleur" ? (Color)ColorConverter.ConvertFromString(copy.Text.Trim()) : null; } catch { return null; }
    }

    internal static DataObject? Data(Copy copy)
    {
        var data = new DataObject();
        // Poche reconnaît ainsi ce qui vient d'elle et ne le garde pas une deuxième fois.
        data.SetData(Mark, copy.Id);
        if (copy.Kind == "image")
        {
            try
            {
                var png = Unlock(File.ReadAllBytes(ImagePath(copy)));
                data.SetData("PNG", new MemoryStream(png));
                data.SetImage(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            }
            catch { return null; }
        }
        else if (copy.Kind == "fichiers")
        {
            var files = new StringCollection();
            files.AddRange(copy.Files.Where(Path.Exists).ToArray());
            if (files.Count == 0) return null;
            data.SetFileDropList(files);
        }
        else data.SetText(copy.Text, TextDataFormat.UnicodeText);
        return data;
    }

    // Remet la copie dans le presse-papiers, puis fait Ctrl+V dans la fenêtre où on écrivait.
    internal static async Task<bool> Paste(Copy copy)
    {
        if (Data(copy) is not { } data) return false;
        if (Soi.Capture) return true;
        // Une autre appli tient parfois le presse-papiers un court instant.
        for (var i = 0; i < 6; i++)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
                Fenetres.PressPaste();
                return true;
            }
            catch { await Task.Delay(40); }
        }
        return false;
    }

    private static byte[] Lock(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    private static byte[] Unlock(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
}
