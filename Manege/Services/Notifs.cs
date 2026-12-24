using System.Runtime.InteropServices;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Manege.Services;

// Les numéros sur les icônes : combien de notifications chaque appli a reçues depuis la dernière fois qu'on l'a regardée.
// On ne lit que le nom de l'appli, jamais ce que dit la notification, et rien n'est gardé.
internal static class Notifs
{
    private static HashSet<uint>? known;
    private static bool reading, asked;

    // Le nom de chaque appli qui vient de recevoir quelque chose, une fois par notification.
    internal static async Task<List<(string Id, string Name)>> Fresh()
    {
        var fresh = new List<(string, string)>();
        if (reading) return fresh;
        reading = true;
        try
        {
            var listener = UserNotificationListener.Current;
            if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
            {
                // Windows pose la question lui-même, une seule fois.
                if (asked || Config.Capture) return fresh;
                asked = true;
                if (await listener.RequestAccessAsync() != UserNotificationListenerAccessStatus.Allowed) return fresh;
            }
            var now = new HashSet<uint>();
            foreach (var n in await listener.GetNotificationsAsync(NotificationKinds.Toast))
            {
                now.Add(n.Id);
                // Celles déjà là à l'ouverture de Manège ne comptent pas.
                if (known is null || known.Contains(n.Id)) continue;
                try { fresh.Add((n.AppInfo.AppUserModelId, n.AppInfo.DisplayInfo.DisplayName)); } catch { }
            }
            known = now;
        }
        catch { }
        finally { reading = false; }
        return fresh;
    }

    internal static AppEntry? AppOf(List<AppEntry> apps, string id, string name)
    {
        static string Plain(string? s) => s is null ? "" : new([.. s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
        var (mine, parts) = (Plain(name), id.Split('.', '!', '_', '\\').Select(Plain).ToHashSet());
        return apps.Find(a => a.AppId is not null && a.AppId.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? apps.Find(a => mine.Length > 0 && Plain(a.Name) == mine)
            ?? apps.Find(a => a.Exe is not null && Plain(Path.GetFileNameWithoutExtension(a.Exe)) is { Length: > 2 } exe && (exe == mine || parts.Contains(exe)))
            // « Opera GX » et « Navigateur Opera GX ».
            ?? apps.Find(a => mine.Length > 4 && Plain(a.Name) is { Length: > 4 } its && (its.EndsWith(mine) || mine.EndsWith(its)))
            ?? apps.Find(a => Plain(a.Name) is { Length: > 2 } its && parts.Contains(its))
            // « OperaSoftware.OperaGXWebBrowser » pour opera.exe, et le numéro que Firefox se donne.
            ?? apps.Find(a => a.Exe is not null && Plain(Path.GetFileNameWithoutExtension(a.Exe)) is { Length: > 4 } exe && (parts.Any(p => p.StartsWith(exe)) || exe == "firefox" && parts.Contains("308046b0af4a39cb")));
    }

    // Une appli qui réclame l'attention, comme quand son bouton clignote dans la barre de Windows.
    internal static readonly uint Shell = RegisterWindowMessage("SHELLHOOK");
    internal const int Flash = 0x8006;
    internal static void Listen(IntPtr window) => RegisterShellHookWindow(window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(IntPtr window);
}
