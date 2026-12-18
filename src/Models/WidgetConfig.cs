namespace AllAppli.Models;

public sealed class WidgetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "photo";
    public double X { get; set; }
    public double Y { get; set; }
    public string Size { get; set; } = "M";
    public string Theme { get; set; } = "Nuit";
    public string? Image { get; set; }
    public string? Target { get; set; }
    public string Text { get; set; } = "";
}

public sealed class WidgetBoard
{
    public List<WidgetConfig> Widgets { get; set; } = [];
    public bool Locked { get; set; }
    public bool FirstRunDone { get; set; }
}
