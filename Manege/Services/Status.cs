using System.Management;
using System.Runtime.InteropServices;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace Manege.Services;

// Le volume, la luminosité, le réseau et la batterie.
internal static class Status
{
    // ——— Volume ———

    internal static (double Level, bool Mute)? Volume
    {
        get
        {
            try
            {
                var v = Endpoint();
                v.GetMasterVolumeLevelScalar(out var level);
                v.GetMute(out var mute);
                return (level, mute);
            }
            catch { return null; }
        }
    }

    internal static void SetVolume(double level)
    {
        if (Config.Capture) return;
        try
        {
            var v = Endpoint();
            var none = Guid.Empty;
            v.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), ref none);
            v.SetMute(false, ref none);
        }
        catch { }
    }

    internal static void SetMute(bool mute)
    {
        if (Config.Capture) return;
        try { var none = Guid.Empty; Endpoint().SetMute(mute, ref none); } catch { }
    }

    private static IAudioEndpointVolume Endpoint() => (IAudioEndpointVolume)Sound.Activate(typeof(IAudioEndpointVolume).GUID);

    // ——— Batterie ———

    // Null sur un PC fixe.
    internal static (int Percent, bool Charging)? Battery =>
        GetSystemPowerStatus(out var s) && (s.Flag & 128) == 0 && s.Percent <= 100 ? (s.Percent, s.Line == 1) : null;

    // ——— Réseau ———

    internal sealed record Net(string Name, bool Wifi, int Bars);

    // Null sans Internet.
    internal static Net? Network
    {
        get
        {
            try
            {
                if (NetworkInformation.GetInternetConnectionProfile() is not { } profile) return null;
                return new Net(profile.ProfileName, profile.IsWlanConnectionProfile, profile.GetSignalBars() ?? 4);
            }
            catch { return null; }
        }
    }

    internal static async Task<Radio?> RadioAsync(RadioKind kind)
    {
        try { return (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == kind); } catch { return null; }
    }

    internal static async Task SwitchAsync(Radio radio)
    {
        if (Config.Capture) return;
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return;
            await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On);
        }
        catch { }
    }

    // ——— Luminosité : seulement l'écran d'un portable. ———

    internal static Task<int?> BrightnessAsync() => Task.Run(() =>
    {
        try
        {
            using var screens = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (var screen in screens.Get()) return (int?)Convert.ToInt32(screen["CurrentBrightness"]);
        }
        catch { }
        return null;
    });

    private static int wanted = -1;
    private static Task setting = Task.CompletedTask;

    // Pendant qu'on fait glisser le curseur, seule la dernière valeur compte.
    internal static void SetBrightness(int percent)
    {
        if (Config.Capture) return;
        wanted = percent;
        if (!setting.IsCompleted) return;
        setting = Task.Run(() =>
        {
            for (var done = -1; done != wanted;)
                try
                {
                    done = wanted;
                    using var screens = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
                    foreach (ManagementObject screen in screens.Get()) screen.InvokeMethod("WmiSetBrightness", [0u, (byte)done]);
                }
                catch { }
        });
    }

    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte Line, Flag, Percent, Saver; public int Life, Full; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(); void UnregisterControlChangeNotify(); void GetChannelCount(); void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(); void SetChannelVolumeLevelScalar(); void GetChannelVolumeLevel(); void GetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
