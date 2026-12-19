using System.Runtime.InteropServices;

namespace Manege.Services;

// Le son que le PC joue, découpé en colonnes du grave à l'aigu.
// Rien n'est enregistré : chaque morceau de son sert à dessiner une image, puis il est oublié. Le micro n'est jamais écouté.
internal sealed class Sound
{
    internal const int Bands = 64;
    private const int Size = 1024;
    // Le plus fort entendu récemment : la barre se remplit pareil, que la musique soit basse ou à fond.
    private double loudest = -25;
    private readonly float[] ring = new float[Size];
    private int at;
    private volatile float[] levels = new float[Bands];
    private volatile bool wanted, playing;
    private Thread? thread;

    internal float[] Levels => levels;
    internal bool Playing => playing;
    // Appelé depuis un autre fil quand du son commence.
    internal Action? Started { get; set; }

    internal void Set(bool on)
    {
        wanted = on;
        if (!on || thread is { IsAlive: true }) return;
        thread = new Thread(Run) { IsBackground = true, Name = "Son" };
        thread.Start();
    }

    // Une fonction de la sortie son actuelle (le volume, par exemple).
    internal static object Activate(Guid what)
    {
        ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDefaultAudioEndpoint(0, 1, out var device);
        device.Activate(ref what, 23, IntPtr.Zero, out var result);
        return result;
    }

    // La même fonction, sur chaque sortie branchée.
    internal static List<object> ActivateAll(Guid what)
    {
        var all = new List<object>();
        ((IMMDeviceEnumerator)new MMDeviceEnumerator()).EnumAudioEndpoints(0, 1, out var devices);
        devices.GetCount(out var count);
        for (var i = 0; i < count; i++)
            try
            {
                devices.Item(i, out var device);
                device.Activate(ref what, 23, IntPtr.Zero, out var result);
                all.Add(result);
            }
            catch { }
        return all;
    }

    private void Silence()
    {
        playing = false;
        levels = new float[Bands];
    }

    private void Run()
    {
        while (wanted)
        {
            // Casque branché, enceinte changée, pas de carte son : on recommence un peu plus tard.
            try { WaitThenListen(); } catch { }
            Silence();
            Thread.Sleep(250);
        }
    }

    private void WaitThenListen()
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        devices.GetDefaultAudioEndpoint(0, 1, out var device);
        var meterId = typeof(IAudioMeterInformation).GUID;
        device.Activate(ref meterId, 23, IntPtr.Zero, out var meterObject);
        var meter = (IAudioMeterInformation)meterObject;
        // Sans son, on regarde juste l'aiguille du volume : écouter en continu empêcherait le PC de se mettre en veille.
        for (var i = 0; i < 10; i++)
        {
            if (!wanted) return;
            meter.GetPeakValue(out var peak);
            if (peak > 0.0005f) { Listen(devices, device); return; }
            Thread.Sleep(200);
        }
    }

    private void Listen(IMMDeviceEnumerator devices, IMMDevice device)
    {
        device.GetId(out var id);
        var clientId = typeof(IAudioClient).GUID;
        device.Activate(ref clientId, 23, IntPtr.Zero, out var activated);
        var client = (IAudioClient)activated;
        client.GetMixFormat(out var format);
        int channels, rate;
        try
        {
            channels = Marshal.ReadInt16(format, 2);
            rate = Marshal.ReadInt32(format, 4);
            if (Marshal.ReadInt16(format, 14) != 32) { wanted = false; return; }
            client.Initialize(0, 0x00020000, 2_000_000, 0, format, IntPtr.Zero);
        }
        finally { Marshal.FreeCoTaskMem(format); }
        var captureId = typeof(IAudioCaptureClient).GUID;
        client.GetService(ref captureId, out var service);
        var capture = (IAudioCaptureClient)service;
        client.Start();
        try
        {
            var samples = Array.Empty<float>();
            var lastSound = Environment.TickCount64;
            var lastCheck = lastSound;
            while (wanted)
            {
                capture.GetNextPacketSize(out var waiting);
                while (waiting > 0)
                {
                    capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
                    var count = (int)frames * channels;
                    if (samples.Length < count) samples = new float[count];
                    if ((flags & 2) == 0) Marshal.Copy(data, samples, 0, count);
                    else Array.Clear(samples, 0, count);
                    capture.ReleaseBuffer(frames);
                    for (var f = 0; f < count; f += channels)
                    {
                        var sum = 0f;
                        for (var c = 0; c < channels; c++) sum += samples[f + c];
                        ring[at] = sum / channels;
                        if (MathF.Abs(ring[at]) > 0.0005f) lastSound = Environment.TickCount64;
                        at = (at + 1) % Size;
                    }
                    capture.GetNextPacketSize(out waiting);
                }
                var now = Environment.TickCount64;
                if (now - lastSound > 3000) return;
                if (now - lastSound < 500)
                {
                    var window = new double[Size];
                    for (var i = 0; i < Size; i++) window[i] = ring[(at + i) % Size];
                    levels = Analyse(window, rate, ref loudest);
                    if (!playing) { playing = true; Started?.Invoke(); }
                }
                else if (playing) Silence();
                if (now - lastCheck > 2000)
                {
                    lastCheck = now;
                    devices.GetDefaultAudioEndpoint(0, 1, out var current);
                    current.GetId(out var currentId);
                    if (currentId != id) return;
                }
                Thread.Sleep(30);
            }
        }
        finally { client.Stop(); Marshal.ReleaseComObject(client); }
    }

    internal static float[] Analyse(double[] real, int rate, ref double loudest)
    {
        for (var i = 0; i < Size; i++) real[i] *= 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1));
        var imaginary = new double[Size];
        Transform(real, imaginary);
        var decibels = new double[Bands];
        for (var b = 0; b < Bands; b++)
        {
            // De 45 Hz à 14 kHz, comme l'oreille : chaque colonne couvre le même intervalle musical.
            var low = 45 * Math.Pow(14000 / 45.0, (double)b / Bands) * Size / rate;
            var high = 45 * Math.Pow(14000 / 45.0, (b + 1.0) / Bands) * Size / rate;
            double peak = 0;
            if (high - low < 1)
            {
                var middle = (low + high) / 2;
                var k = (int)middle;
                peak = Magnitude(k) * (1 - (middle - k)) + Magnitude(k + 1) * (middle - k);
            }
            else for (var k = (int)Math.Ceiling(low); k <= high && k < Size / 2; k++) peak = Math.Max(peak, Magnitude(k));
            // Les aigus sont toujours plus faibles : on les remonte un peu.
            decibels[b] = 20 * Math.Log10(peak / (Size / 4.0) + 1e-9) + 16.0 * b / Bands;
        }
        // Monte tout de suite, redescend doucement : un passage calme reste plus bas que le refrain.
        loudest = Math.Clamp(Math.Max(decibels.Max(), loudest - 0.08), -58, 10);
        var top = loudest;
        return Array.ConvertAll(decibels, d => (float)Math.Clamp((d - top + 46) / 46, 0, 1));
        double Magnitude(int k) => Math.Sqrt(real[k] * real[k] + imaginary[k] * imaginary[k]);
    }

    private static void Transform(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var length = 2; length <= n; length <<= 1)
            for (var k = 0; k < length / 2; k++)
            {
                var (s, c) = Math.SinCos(-2 * Math.PI * k / length);
                for (var a = k; a < n; a += length)
                {
                    var b = a + length / 2;
                    var (tr, ti) = (re[b] * c - im[b] * s, re[b] * s + im[b] * c);
                    (re[b], im[b], re[a], im[a]) = (re[a] - tr, im[a] - ti, re[a] + tr, im[a] + ti);
                }
            }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out int count);
        void Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void OpenPropertyStore();
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation { void GetPeakValue(out float peak); }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int mode, int flags, long buffer, long period, IntPtr format, IntPtr session);
        void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported();
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset(); void SetEventHandle();
        void GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
