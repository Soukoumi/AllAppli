namespace AllAppli.Models;

public sealed class CustomLauncherEntry
{
    public string Name { get; set; } = "";
    public string LaunchTarget { get; set; } = "";
    public string LaunchArguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public LauncherKind Kind { get; set; }
}

public sealed class ShellBackup
{
    public bool ValueExists { get; set; }
    public string? Value { get; set; }
    public int ValueKind { get; set; } = 1;
    public bool AutoStart { get; set; }
}

public sealed class LauncherSettings
{
    public bool AutoStart { get; set; } = true;
    public bool PcShellEnabled { get; set; }
    public ShellBackup? ShellBackup { get; set; }
    public bool StartFullscreen { get; set; } = true;
    public string AccentName { get; set; } = "Teal";
    public string ThemeName { get; set; } = "Nebula";
    public bool IntroEnabled { get; set; } = true;
    public List<CustomLauncherEntry> CustomEntries { get; set; } = [];
    public Dictionary<string, string> CustomArtwork { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> FavoriteIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
