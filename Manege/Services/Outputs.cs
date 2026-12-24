using System.Runtime.InteropServices;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace Manege.Services;

// Par où sort le son : casque, enceintes, écran.
internal static class Outputs
{
    internal static async Task<List<(string Id, string Name, bool Here)>> ListAsync()
    {
        try
        {
            var here = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            return [.. (await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector())).Where(d => d.IsEnabled).Select(d => (d.Id, d.Name, d.Id == here)).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch { return []; }
    }

    // Windows n'a pas de porte officielle pour ça : c'est celle qu'utilise son propre panneau de son.
    internal static bool Choose(string id)
    {
        if (Config.Capture) return true;
        // « \\?\SWD#MMDEVAPI#{0.0.0.00000000}.{…}#{…} » : seul le milieu est le nom de la sortie.
        if (id.Split('#') is not [_, _, var middle, ..]) return false;
        try
        {
            var policy = (IPolicyConfig)new PolicyConfig();
            for (var role = 0; role < 3; role++) policy.SetDefaultEndpoint(middle, role);
            return true;
        }
        catch { return false; }
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] private class PolicyConfig { }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat(); void GetProcessingPeriod(); void SetProcessingPeriod(); void GetShareMode(); void SetShareMode(); void GetPropertyValue(); void SetPropertyValue();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
