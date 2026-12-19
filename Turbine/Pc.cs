using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Windows.Networking.Connectivity;

namespace Turbine;

// Les réglages du PC qu'on touche, et ce qu'on mesure. Rien ici ne demande les droits d'administrateur.
internal static class Pc
{
    // Outil de développement : un faux PC, pour ne rien changer chez la personne.
    private static bool Fake => Soi.Capture;
    internal static Guid FakePower = Soft;
    internal static int FakeHertz = 144, FakeLight = 100;
    internal static string? FakeWifi = "maison";
    internal static bool FakeLimited;
    internal static Func<double>? FakeFree, FakePing, FakeUse;

    // ——— La puissance : le choix « Mode d'alimentation » de Windows ———

    internal static Guid Strong => new("ded574b5-45a0-4f42-8737-46345c09c238");
    internal static Guid Soft => new("961cc777-2547-4f9d-8174-7d86181b8a7a");

    internal static Guid? Power
    {
        get
        {
            if (Fake) return FakePower;
            try { return PowerGetActualOverlayScheme(out var g) == 0 ? g : null; } catch { return null; }
        }
    }

    internal static bool SetPower(Guid mode)
    {
        if (Fake) { FakePower = mode; return true; }
        try { return PowerSetActiveOverlayScheme(mode) == 0 && Power == mode; } catch { return false; }
    }

    internal static bool Plugged => Fake || GetSystemPowerStatus(out var s) && s.Line == 1;

    // ——— L'écran ———

    internal static int Hertz
    {
        get
        {
            if (Fake) return FakeHertz;
            var m = DisplayMode.New();
            return EnumDisplaySettings(null, -1, ref m) ? m.Hertz : 0;
        }
    }

    // Windows garde son réglage de départ : après un redémarrage, l'écran revient tout seul.
    internal static bool SetHertz(int hertz)
    {
        if (Fake) { FakeHertz = hertz; return true; }
        var m = DisplayMode.New();
        if (!EnumDisplaySettings(null, -1, ref m)) return false;
        (m.Hertz, m.Fields) = (hertz, 0x400000 | 0x80000 | 0x100000);
        // D'abord un essai à blanc : l'écran ne bouge pas s'il ne sait pas le faire.
        return ChangeDisplaySettingsEx(null, ref m, IntPtr.Zero, 2, IntPtr.Zero) == 0 && ChangeDisplaySettingsEx(null, ref m, IntPtr.Zero, 0, IntPtr.Zero) == 0;
    }

    // Seulement l'écran d'un portable.
    internal static int? Light
    {
        get
        {
            if (Fake) return FakeLight;
            try
            {
                using var screens = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (var s in screens.Get()) return Convert.ToInt32(s["CurrentBrightness"]);
            }
            catch { }
            return null;
        }
    }

    internal static bool SetLight(int percent)
    {
        if (Fake) { FakeLight = percent; return true; }
        try
        {
            using var screens = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject s in screens.Get()) s.InvokeMethod("WmiSetBrightness", [0u, (byte)percent]);
            return true;
        }
        catch { return false; }
    }

    // ——— Le Wi-Fi « limité » : Windows, le Store et OneDrive retiennent alors leurs gros téléchargements ———

    // Le nom du Wi-Fi s'il n'est pas déjà limité. Null par câble.
    internal static string? FreeWifi
    {
        get
        {
            if (Fake) return FakeLimited ? null : FakeWifi;
            try
            {
                return NetworkInformation.GetInternetConnectionProfile() is { IsWlanConnectionProfile: true } p && p.GetConnectionCost().NetworkCostType == NetworkCostType.Unrestricted ? p.ProfileName : null;
            }
            catch { return null; }
        }
    }

    internal static bool LimitWifi(string name, bool limited)
    {
        if (Fake) { FakeLimited = limited; return true; }
        try
        {
            var start = new ProcessStartInfo("netsh.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var a in new[] { "wlan", "set", "profileparameter", "name=" + name, "cost=" + (limited ? "Fixed" : "Unrestricted") }) start.ArgumentList.Add(a);
            using var p = Process.Start(start)!;
            p.StandardOutput.ReadToEnd();
            return p.WaitForExit(5000) && p.ExitCode == 0;
        }
        catch { return false; }
    }

    // ——— Les mesures ———

    // La mémoire libre, en Go.
    internal static double Free
    {
        get
        {
            if (Fake && FakeFree is { } f) return f();
            var m = new MemoryState { Size = 64 };
            GlobalMemoryStatusEx(ref m);
            return m.Available / 1073741824.0;
        }
    }

    // Un aller-retour sur Internet, en millisecondes : le milieu de plusieurs essais. Null sans réponse.
    internal static async Task<double?> Ping(int tries = 5)
    {
        if (Fake && FakePing is { } f) return f();
        var times = new List<long>();
        using var ping = new Ping();
        for (var i = 0; i < tries; i++)
        {
            try { if (await ping.SendPingAsync("1.1.1.1", 900) is { Status: IPStatus.Success } r) times.Add(r.RoundtripTime); } catch { }
            if (i + 1 < tries) await Task.Delay(120);
        }
        times.Sort();
        return times.Count == 0 ? null : times[times.Count / 2];
    }

    // Ce que le PC tire de sa batterie, en watts. Branché, Windows ne le dit pas : on lit la vitesse du processeur.
    internal static Task<(double Value, string Unit)?> Use() => Task.Run<(double, string)?>(async () =>
    {
        if (Fake && FakeUse is { } f) return (f(), "W");
        try
        {
            using var batteries = new ManagementObjectSearcher(@"root\wmi", "SELECT PowerOnline, DischargeRate FROM BatteryStatus");
            foreach (var b in batteries.Get()) if (b["PowerOnline"] is false && Convert.ToDouble(b["DischargeRate"]) is > 0 and var rate) return (rate / 1000, "W");
        }
        catch { }
        if (PdhOpenQuery(null, 0, out var query) != 0) return null;
        try
        {
            if (PdhAddEnglishCounter(query, @"\Processor Information(_Total)\Processor Frequency", 0, out var speed) != 0
                || PdhAddEnglishCounter(query, @"\Processor Information(_Total)\% Processor Performance", 0, out var part) != 0) return null;
            PdhCollectQueryData(query);
            await Task.Delay(900);
            PdhCollectQueryData(query);
            if (PdhGetFormattedCounterValue(speed, 0x200, IntPtr.Zero, out var a) != 0 || PdhGetFormattedCounterValue(part, 0x200 | 0x8000, IntPtr.Zero, out var b) != 0) return null;
            return (a.Value * b.Value / 100000, "GHz");
        }
        finally { PdhCloseQuery(query); }
    });

    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte Line, Flag, Percent, Saver; public int Life, Full; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryState { public int Size, Load; public ulong Total, Available, A, B, C, D, E; }
    [StructLayout(LayoutKind.Explicit, Size = 16)] private struct Counter { [FieldOffset(0)] public int Status; [FieldOffset(8)] public double Value; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short Spec, Driver, Size, Extra;
        public int Fields, X, Y, Orientation, Fixed;
        public short Color, Duplex, YRes, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short LogPixels;
        public int Bits, Width, Height, Flags, Hertz, Icm, Intent, Media, Dither, R1, R2, Pw, Ph;
        internal static DisplayMode New() => new() { Size = (short)Marshal.SizeOf<DisplayMode>() };
    }
    [DllImport("powrprof.dll")] private static extern uint PowerGetActualOverlayScheme(out Guid mode);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(Guid mode);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryState state);
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string? device, int mode, ref DisplayMode found);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string? device, ref DisplayMode mode, IntPtr hwnd, uint flags, IntPtr data);
    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string? source, nint data, out IntPtr query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, nint data, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Counter value);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
}
