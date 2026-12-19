using System.Text.Json;

namespace Turbine;

public enum Mode { Jeu, Connexion, Calme }

// Une appli fermée par nous, à rouvrir.
public sealed class Fermee
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string? StoreId { get; set; }
    // Sa fenêtre est partie, mais elle tourne toujours.
    public bool Hidden { get; set; }
}

// Ce qu'on a changé, écrit avant de le changer : même après une panne, tout peut revenir.
public sealed class Etat
{
    public Mode Mode { get; set; }
    // Le jeu qui a allumé ce mode tout seul.
    public string? Game { get; set; }
    public long Boot { get; set; }
    public Guid? Power { get; set; }
    public int? Hertz { get; set; }
    public int? Light { get; set; }
    public string? Wifi { get; set; }
    public bool Slowed { get; set; }
    public List<Fermee> Closed { get; set; } = [];
    public double? Before { get; set; }
    public double? After { get; set; }
    public string Unit { get; set; } = "";
}

// Une chose qu'un mode peut couper : une appli, ou un réglage du PC.
internal sealed class Coupe
{
    internal required string Id, Name;
    internal string Value = "";
    internal double Weight = 1;
    internal bool Cut;
    internal Appli? App;
    internal Action<Etat>? Do;
}

// Lance un mode, et remet tout comme avant.
internal sealed class Moteur
{
    private static string Note => Path.Combine(Soi.Folder, "etat.json");
    private static string Sign => Path.Combine(Soi.Folder, "mode.txt");
    private static readonly object Pen = new();
    internal Etat? Now { get; private set; }
    internal bool Busy { get; private set; }

    // L'heure de démarrage du PC, en minutes.
    private static long Boot => (DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64)).Ticks / TimeSpan.TicksPerMinute;

    // Au départ de Turbine : un mode était resté allumé ?
    internal void Recall()
    {
        try { if (File.Exists(Note)) Now = JsonSerializer.Deserialize<Etat>(File.ReadAllText(Note)); } catch { }
        if (Now is { } s && Math.Abs(s.Boot - Boot) > 3)
        {
            // Le PC a redémarré depuis : on remet les réglages, sans rouvrir les applis de la veille.
            Undo(s);
            Now = null;
        }
        Save();
    }

    private void Save()
    {
        if (Now is { } s)
        {
            Put(s);
            // Manège lit ce fichier pour colorer son bouton.
            Soi.Write(Sign, System.Text.Encoding.UTF8.GetBytes(s.Mode.ToString()));
            return;
        }
        try { File.Delete(Note); File.Delete(Sign); } catch { }
    }

    private static void Put(Etat s) { lock (Pen) Soi.Write(Note, JsonSerializer.SerializeToUtf8Bytes(s)); }

    internal static string Amount(double value, string unit) => unit is "Go" or "GHz" ? $"{value:0.0}" : $"{value:0}";

    internal static async Task<(double Value, string Unit)?> Measure(Mode mode) => mode switch
    {
        Mode.Jeu => (Pc.Free, "Go"),
        Mode.Connexion => await Pc.Ping() is { } p ? (p, "ms") : null,
        _ => await Pc.Use()
    };

    // Ce que ce mode peut couper en ce moment. wanted : le choix déjà fait par la personne.
    internal static List<Coupe> Choices(Mode mode, Func<string, bool?> wanted)
    {
        var list = new List<Coupe>();
        if (mode == Mode.Calme)
        {
            if (Pc.Power is { } power && power != Pc.Soft)
                list.Add(new Coupe { Id = "puissance", Name = "Puissance", Value = "baisse", Weight = 3, Do = s => { s.Power = power; Put(s); if (!Pc.SetPower(Pc.Soft)) s.Power = null; } });
            if (Pc.Hertz is > 65 and var hertz)
                list.Add(new Coupe { Id = "images", Name = $"{hertz} images/s", Value = "baisse à 60", Weight = 2, Do = s => { s.Hertz = hertz; Put(s); if (!Pc.SetHertz(60)) s.Hertz = null; } });
            if (Pc.Light is > 45 and var light)
                list.Add(new Coupe { Id = "eclairage", Name = "Lumière", Value = "baisse à 40 %", Weight = 2, Do = s => { s.Light = light; Put(s); if (!Pc.SetLight(40)) s.Light = null; } });
        }
        else
        {
            if (mode == Mode.Connexion && Pc.FreeWifi is { } wifi)
                list.Add(new Coupe { Id = "windows", Name = "Mises à jour", Value = "en pause", Weight = 9, Do = s => { s.Wifi = wifi; Put(s); if (!Pc.LimitWifi(wifi, true)) s.Wifi = null; } });
            var apps = Applis.Open().Where(a => mode == Mode.Jeu ? a.Memory > 60_000_000 || Soi.Capture : a.Links > 0 || Soi.Capture);
            foreach (var app in apps.OrderByDescending(a => mode == Mode.Jeu ? a.Memory : a.Links).Take(7 - list.Count))
                list.Add(new Coupe
                {
                    Id = app.Key, Name = app.Name, App = app, Weight = mode == Mode.Jeu ? app.Memory / 1e8 : Math.Max(1, app.Links),
                    Value = mode != Mode.Jeu ? app.Links > 1 ? $"{app.Links} liaisons" : "1 liaison" : app.Memory >= 1_000_000_000 ? $"{app.Memory / 1073741824.0:0.0} Go" : $"{app.Memory / 1048576} Mo"
                });
        }
        foreach (var c in list) c.Cut = wanted(c.Id) ?? (c.App is null || Applis.Light.Contains(c.Id));
        return list;
    }

    // said : ce qui se passe, pour l'afficher. done : cette chose est coupée, ou n'a pas voulu.
    internal async Task<List<string>> Start(Mode mode, List<Coupe> choices, string? game, Action<string> said, Action<Coupe, bool> done)
    {
        var refused = new List<string>();
        if (Busy) return refused;
        Busy = true;
        try
        {
            // D'un mode à l'autre, les réglages reviennent, mais les applis déjà fermées le restent.
            var old = Now;
            if (old is not null) await Task.Run(() => Undo(old));
            var first = await Measure(mode);
            var s = Now = new Etat { Mode = mode, Game = game, Boot = Boot, Closed = old?.Closed ?? [], Before = first?.Value, Unit = first?.Unit ?? "" };
            Save();
            if (mode == Mode.Jeu)
            {
                var kept = choices.Where(c => !c.Cut).Select(c => c.App).OfType<Appli>().ToList();
                await Task.Run(() =>
                {
                    // Sur batterie, pousser le PC la viderait : on n'y touche pas.
                    if (Pc.Plugged && Pc.Power is { } power && power != Pc.Strong)
                    {
                        s.Power = power;
                        Put(s);
                        if (!Pc.SetPower(Pc.Strong)) s.Power = null;
                    }
                    s.Slowed = true;
                    Put(s);
                    Applis.Slow(kept, true);
                });
            }
            foreach (var c in choices.Where(c => c is { Cut: true, Do: not null })) { await Task.Run(() => c.Do!(s)); done(c, true); }
            await Task.WhenAll(choices.Where(c => c is { Cut: true, App: not null }).Select(async c =>
            {
                var app = c.App!;
                var note = new Fermee { Key = app.Key, Name = app.Name, Exe = app.Exe, StoreId = app.StoreId };
                s.Closed.Add(note);
                Put(s);
                var result = await Applis.Close(app, () => said(app.Name + " te demande quelque chose"));
                note.Hidden = result == Applis.Result.Hidden;
                if (result == Applis.Result.Kept) s.Closed.Remove(note);
                if (result != Applis.Result.Closed) refused.Add(app.Name);
                done(c, result == Applis.Result.Closed);
            }));
            // Windows met un instant à rendre la mémoire et à calmer le réseau.
            await Task.Delay(Soi.Capture ? 50 : 1200);
            s.After = await Measure(mode) is { } last && last.Unit == s.Unit ? last.Value : null;
            Save();
        }
        finally { Busy = false; }
        return refused;
    }

    private static void Undo(Etat s)
    {
        if (s.Power is { } power) Pc.SetPower(power);
        if (s.Hertz is { } hertz && Pc.Hertz != hertz) Pc.SetHertz(hertz);
        if (s.Light is { } light) Pc.SetLight(light);
        if (s.Wifi is { } wifi) Pc.LimitWifi(wifi, false);
        if (s.Slowed) Applis.Slow(Applis.Open(), false);
    }

    // Rend le nom des applis qui n'ont pas pu se rouvrir.
    internal async Task<List<string>> Stop()
    {
        if (Busy || Now is not { } s) return [];
        Busy = true;
        try
        {
            var failed = await Task.Run(() =>
            {
                Undo(s);
                return s.Closed.Where(a => !Applis.Reopen(a)).Select(a => a.Name).ToList();
            });
            Now = null;
            Save();
            return failed;
        }
        finally { Busy = false; }
    }

    // Le gain, seulement s'il a été mesuré et s'il se voit.
    internal static string Gain(Etat s)
    {
        if (s.Before is not { } a || s.After is not { } b) return "Gain impossible à mesurer cette fois";
        var d = s.Mode == Mode.Jeu ? b - a : a - b;
        if (d < s.Unit switch { "Go" or "GHz" => 0.15, "ms" => 2, _ => 1 })
            return s.Mode switch { Mode.Jeu => "Rien à libérer de plus", Mode.Connexion => "Ta connexion était déjà libre", _ => "Pas de différence visible pour l’instant" };
        return $"{Amount(d, s.Unit)} {s.Unit} " + s.Mode switch { Mode.Jeu => d >= 2 ? "libérés pour ton jeu" : "libéré pour ton jeu", Mode.Connexion => "de ping en moins", _ => "en moins" };
    }
}
