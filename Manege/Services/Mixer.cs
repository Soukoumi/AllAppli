using System.Runtime.InteropServices;

namespace Manege.Services;

// Le son de chaque appli, comme dans le mélangeur de Windows : c'est le même réglage, gardé par Windows.
internal sealed class AppSound(Windows32.Owner? owner)
{
    // Null pour les sons de Windows.
    internal Windows32.Owner? Owner { get; } = owner;
    private readonly List<Mixer.ISimpleAudioVolume> parts = [];
    internal void Add(Mixer.ISimpleAudioVolume part) => parts.Add(part);

    // Un navigateur ouvre parfois plusieurs sons : on montre le plus fort et on les règle ensemble.
    internal double Level => parts.Max(p => { p.GetMasterVolume(out var level); return (double)level; });
    internal bool Mute => parts.All(p => { p.GetMute(out var mute); return mute; });

    internal void Set(double level)
    {
        if (!Config.Capture) Each(p => { var none = Guid.Empty; p.SetMasterVolume((float)Math.Clamp(level, 0, 1), ref none); p.SetMute(false, ref none); });
    }

    internal void SetMute(bool mute)
    {
        if (!Config.Capture) Each(p => { var none = Guid.Empty; p.SetMute(mute, ref none); });
    }

    // Une appli peut se fermer pendant qu'on la règle.
    private void Each(Action<Mixer.ISimpleAudioVolume> action) { foreach (var part in parts) try { action(part); } catch { } }
}

internal static class Mixer
{
    // Les applis qui ont du son, sur toutes les sorties : le casque et les enceintes peuvent servir en même temps.
    internal static List<AppSound> Read()
    {
        var found = new Dictionary<string, AppSound>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var manager in Sound.ActivateAll(typeof(IAudioSessionManager2).GUID).Cast<IAudioSessionManager2>())
                try
                {
                    manager.GetSessionEnumerator(out var sessions);
                    sessions.GetCount(out var count);
                    for (var i = 0; i < count; i++)
                        try
                        {
                            sessions.GetSession(i, out var session);
                            var control = (IAudioSessionControl2)session;
                            control.GetState(out var state);
                            if (state == 2) continue; // L'appli est partie.
                            Windows32.Owner? owner = null;
                            if (control.IsSystemSoundsSession() != 0)
                            {
                                control.GetProcessId(out var pid);
                                if (pid == Environment.ProcessId || (owner = Windows32.OwnerOf(pid)) is null) continue;
                            }
                            var key = owner is null ? "" : owner.AppId ?? owner.Exe;
                            if (!found.TryGetValue(key, out var app)) found[key] = app = new AppSound(owner);
                            app.Add((ISimpleAudioVolume)session);
                        }
                        catch { }
                }
                catch { }
        }
        catch { }
        return [.. found.Values];
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(); void GetSimpleAudioVolume();
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState(out int state);
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath(); void GetGroupingParam(); void SetGroupingParam();
        void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification();
        void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        // Les sons de Windows renvoient un code particulier ici, sans que ce soit une erreur.
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, ref Guid context);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
