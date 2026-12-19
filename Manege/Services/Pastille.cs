using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace Manege.Services;

// Discord n'envoie pas toujours ses notifications à Windows, et son numéro n'est que dessiné, jamais écrit.
// Mais il fait clignoter son bouton une fois par notification : c'est ça qu'on compte.
internal sealed class Flashes(double beat)
{
    internal Flashes() : this(GetCaretBlinkTime() is > 100 and < 3000 and var time ? time : 530) { }

    // Windows annonce un clignotement en cinq fois, toujours au même rythme.
    private static readonly int[] Beats = [1, 3, 5, 7, 8];
    private const double Near = 130;
    private readonly List<double> seen = [];
    private double start = double.MinValue / 4;
    private bool guessed;

    // Vrai si cette annonce appartient à un nouveau clignotement, donc à une nouvelle notification.
    internal bool IsNew(double now)
    {
        seen.RemoveAll(t => now - t > 20 * beat);
        var known = Beats.Any(b => Math.Abs(now - start - b * beat) < Near);
        seen.Add(now);
        if (known) return false;
        // Deux clignotements qui se suivent de près se mélangent : on cherche d'où part le nouveau.
        for (var k = Beats.Length - 1; k >= 0; k--)
        {
            var from = now - Beats[k] * beat;
            if (k > 0 && from < start + 100 || !Beats[..k].All(b => seen.Any(t => Math.Abs(t - from - b * beat) < Near))) continue;
            // Le départ supposé juste avant n'était pas le bon : c'est toujours la même notification.
            var same = k > 0 && guessed && !seen.Any(t => Math.Abs(t - start - Beats[^1] * beat) < Near);
            (start, guessed) = (from, k > 0);
            return !same;
        }
        return true;
    }

    [DllImport("user32.dll")] private static extern uint GetCaretBlinkTime();
}

internal static class Pastille
{
    // Vrai si la barre cachée de Windows montre une pastille sur cette appli, null si on ne trouve pas son bouton.
    internal static Task<bool?> On(string app) => Task.Run(() =>
    {
        try
        {
            var inside = IntPtr.Zero;
            var name = new StringBuilder(200);
            EnumChildWindows(FindWindow("Shell_TrayWnd", null), (hwnd, _) =>
            {
                GetClassName(hwnd, name, 200);
                if (name.ToString() == "Windows.UI.Input.InputSite.WindowClass") inside = hwnd;
                return inside == IntPtr.Zero;
            }, IntPtr.Zero);
            if (inside == IntPtr.Zero) return (bool?)null;
            bool? Look(AutomationElement element, int depth, bool mine)
            {
                var id = element.Current.AutomationId;
                if (mine && id == "OverlayIcon") return true;
                mine |= id.StartsWith("Appid:") && id.Contains(app, StringComparison.OrdinalIgnoreCase);
                bool? found = mine ? false : null;
                for (var next = depth < 8 ? TreeWalker.RawViewWalker.GetFirstChild(element) : null; next is not null; next = TreeWalker.RawViewWalker.GetNextSibling(next))
                    if (Look(next, depth + 1, mine) is { } answer) { found = answer; if (answer) break; }
                return found;
            }
            return Look(AutomationElement.FromHandle(inside), 0, false);
        }
        catch { return null; }
    });

    private delegate bool Each(IntPtr hwnd, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, Each each, IntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);
}
