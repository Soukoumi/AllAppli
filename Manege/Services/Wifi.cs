using System.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace Manege.Services;

// Les réseaux Wi-Fi autour, comme dans la liste de Windows.
internal static class Wifi
{
    internal sealed record Spot(string Name, int Bars, bool Locked, bool Here, bool Known, WiFiAvailableNetwork? Network);

    private static WiFiAdapter? card;

    // Null si Windows ne laisse pas voir les réseaux, ou sans carte Wi-Fi. scan : les cherche vraiment, en quelques secondes.
    internal static async Task<List<Spot>?> ListAsync(bool scan)
    {
        try
        {
            if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed) return null;
            card ??= (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault();
            if (card is null) return null;
            if (scan) await card.ScanAsync();
            var here = await HereAsync();
            var known = NetworkInformation.GetConnectionProfiles().Where(p => p.IsWlanConnectionProfile).Select(p => p.ProfileName).ToHashSet();
            // Le même réseau arrive souvent de plusieurs bornes : on garde la plus forte.
            return [.. card.NetworkReport.AvailableNetworks.Where(n => n.Ssid.Length > 0).GroupBy(n => n.Ssid).Select(g => g.MaxBy(n => n.NetworkRssiInDecibelMilliwatts)!)
                .Select(n => new Spot(n.Ssid, n.SignalBars, n.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.Owe), n.Ssid == here, known.Contains(n.Ssid), n))
                .OrderByDescending(s => s.Here).ThenByDescending(s => s.Known).ThenByDescending(s => s.Bars)];
        }
        catch { return null; }
    }

    internal static async Task<string?> HereAsync()
    {
        try { return card is not null && await card.NetworkAdapter.GetConnectedProfileAsync() is { IsWlanConnectionProfile: true } p ? p.WlanConnectionProfileDetails.GetConnectedSsid() : null; }
        catch { return null; }
    }

    // Le mot de passe d'une entreprise ou d'une école demande plus qu'une ligne : Windows s'en charge.
    internal static bool Simple(Spot spot) => spot.Network?.SecuritySettings.NetworkAuthenticationType is NetworkAuthenticationType.WpaPsk or NetworkAuthenticationType.RsnaPsk or NetworkAuthenticationType.Wpa3Sae;

    // Vrai une fois connecté. Le mot de passe va droit à Windows, qui le retient ; Manège n'en garde rien.
    internal static async Task<bool> JoinAsync(Spot spot, string? password)
    {
        if (Config.Capture || card is null || spot.Network is null) return false;
        try
        {
            if (spot.Known && password is null)
            {
                // Déjà connu : Windows a le mot de passe.
                var start = new ProcessStartInfo("netsh.exe") { CreateNoWindow = true, UseShellExecute = false };
                foreach (var part in new[] { "wlan", "connect", "name=" + spot.Name }) start.ArgumentList.Add(part);
                using var netsh = Process.Start(start)!;
                await netsh.WaitForExitAsync();
                for (var i = 0; i < 24; i++) { if (await HereAsync() == spot.Name) return true; await Task.Delay(500); }
                return false;
            }
            var result = password is null ? await card.ConnectAsync(spot.Network, WiFiReconnectionKind.Automatic) : await card.ConnectAsync(spot.Network, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });
            return result.ConnectionStatus == WiFiConnectionStatus.Success;
        }
        catch { return false; }
    }

    internal static void Leave() { if (!Config.Capture) try { card?.Disconnect(); } catch { } }
}

// Les appareils Bluetooth déjà associés au PC.
internal static class Bluetooth
{
    internal static async Task<List<(string Name, bool On)>> ListAsync()
    {
        var found = new Dictionary<string, bool>();
        try
        {
            foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
                Add(d.Name, await OnAsync(async () => { using var device = await BluetoothDevice.FromIdAsync(d.Id); return device?.ConnectionStatus; }));
            foreach (var d in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)))
                Add(d.Name, await OnAsync(async () => { using var device = await BluetoothLEDevice.FromIdAsync(d.Id); return device?.ConnectionStatus; }));
        }
        catch { }
        return [.. found.Select(f => (f.Key, f.Value)).OrderByDescending(f => f.Value).ThenBy(f => f.Key, StringComparer.CurrentCultureIgnoreCase)];
        void Add(string name, bool on) { if (name.Length > 0) found[name] = found.GetValueOrDefault(name) || on; }
        // Bluetooth coupé : Windows refuse de parler de l'appareil, qui reste dans la liste.
        static async Task<bool> OnAsync(Func<Task<BluetoothConnectionStatus?>> ask) { try { return await ask() == BluetoothConnectionStatus.Connected; } catch { return false; } }
    }
}
