namespace Vitrine.Models;

public sealed class WidgetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "photo";
    public double X { get; set; }
    public double Y { get; set; }
    public string Size { get; set; } = "M";
    public string Theme { get; set; } = "Nuit";
    public string CustomColor { get; set; } = "#7C5CFF";
    public double Opacity { get; set; } = 1;
    public string Corner { get; set; } = "Rond";
    public string Font { get; set; } = "Moderne";
    public bool Shadow { get; set; } = true;
    public string? Background { get; set; }
    public string? Image { get; set; }
    public string? Target { get; set; }
    public string Text { get; set; } = "";
    public List<string> Targets { get; set; } = [];
    public Dictionary<string, string> Options { get; set; } = [];

    // Une icône du bureau reprise par Vitrine.
    internal bool IsDesktopIcon => Type == "shortcut" && Get("desktop", "non") == "oui";

    public double Number(string key, double fallback) =>
        double.TryParse(Get(key, ""), System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;
    public void Set(string key, double value) => Set(key, value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));

    public string Get(string key, string fallback) => Options.TryGetValue(key, out var value) ? value : fallback;
    public void Set(string key, string? value)
    {
        if (value is null) Options.Remove(key);
        else Options[key] = value;
    }
}

public sealed class WidgetBoard
{
    public List<WidgetConfig> Widgets { get; set; } = [];
    public bool Locked { get; set; }
    public bool FirstRunDone { get; set; }
    public bool BehindIcons { get; set; }
    public int Version { get; set; }
    public bool AutoUpdate { get; set; } = true;
    // Raccourcis du bureau rangés dans un groupe, donc masqués par Vitrine. À remettre quand ils en sortent.
    public List<string> HiddenByVitrine { get; set; } = [];
    // Où était chaque appli sur le bureau avant d'entrer dans un groupe.
    public Dictionary<string, double[]> IconPlaces { get; set; } = [];
}
