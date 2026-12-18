using System.Diagnostics;
using AllAppli.Models;

namespace AllAppli.Services;

internal sealed class HostedAppSession
{
    public required LauncherItem Item { get; init; }
    public required Process Process { get; init; }
    public string Name => Item.Name;
    public string ModeLabel => IsEmbedded ? "INTÉGRÉ" : "FENÊTRÉ";
    public string Status { get; set; } = "Recherche de la fenêtre de l’application…";
    public bool IsEmbedded { get; set; }
    public IntPtr WindowHandle { get; set; }
    internal NativeAppHost? Host { get; set; }
    internal NativeWindowState? OriginalState { get; set; }
}

internal sealed class NativeWindowState
{
    public long Style { get; init; }
    public long ExtendedStyle { get; init; }
    public IntPtr Parent { get; init; }
    public int Left { get; init; }
    public int Top { get; init; }
    public int Right { get; init; }
    public int Bottom { get; init; }
}
