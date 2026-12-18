using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AllAppli.Services;

internal static class WindowHostingService
{
    private const int GwlStyle = -16;
    private const int GwlExtendedStyle = -20;
    private const long WsPopup = 0x80000000L;
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const long WsChild = 0x40000000L;
    private const long WsVisible = 0x10000000L;
    private const long WsClipChildren = 0x02000000L;
    private const long WsClipSiblings = 0x04000000L;
    private const long WsExAppWindow = 0x00040000L;
    private const long WsExToolWindow = 0x00000080L;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const int SwRestore = 9;
    private const int SwShow = 5;

    internal static async Task<IntPtr> WaitForMainWindowAsync(Process process, TimeSpan timeout)
    {
        var limit = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < limit)
        {
            process.Refresh();
            if (process.HasExited) return IntPtr.Zero;
            var handle = process.MainWindowHandle;
            if (handle != IntPtr.Zero && IsWindow(handle) && IsWindowVisible(handle)) return handle;
            await Task.Delay(250);
        }
        return IntPtr.Zero;
    }

    internal static void Embed(HostedAppSession session, NativeAppHost host)
    {
        var window = session.WindowHandle;
        if (window == IntPtr.Zero || !IsWindow(window)) throw new InvalidOperationException("La fenêtre de l’application n’est plus disponible.");
        if (host.Handle == IntPtr.Zero) throw new InvalidOperationException("La zone d’intégration AllAppli n’est pas prête.");
        if (!GetWindowRect(window, out var bounds)) throw new Win32Exception(Marshal.GetLastWin32Error());

        var original = new NativeWindowState
        {
            Style = GetWindowLongPtrW(window, GwlStyle).ToInt64(),
            ExtendedStyle = GetWindowLongPtrW(window, GwlExtendedStyle).ToInt64(),
            Parent = GetParent(window),
            Left = bounds.Left,
            Top = bounds.Top,
            Right = bounds.Right,
            Bottom = bounds.Bottom
        };
        session.OriginalState = original;

        try
        {
            SetParent(window, host.Handle);
            if (GetParent(window) != host.Handle)
                throw new InvalidOperationException("Windows refuse d’héberger cette fenêtre dans AllAppli.");
            var style = original.Style;
            style &= ~(WsPopup | WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox);
            style |= WsChild | WsVisible | WsClipChildren | WsClipSiblings;
            SetWindowLongPtrW(window, GwlStyle, new IntPtr(style));
            if ((GetWindowLongPtrW(window, GwlStyle).ToInt64() & WsChild) != WsChild)
                throw new InvalidOperationException("Le style de la fenêtre n’a pas pu être adapté à AllAppli.");
            var extendedStyle = (original.ExtendedStyle & ~WsExAppWindow) | WsExToolWindow;
            SetWindowLongPtrW(window, GwlExtendedStyle, new IntPtr(extendedStyle));
            session.IsEmbedded = true;
            host.AttachContent(window);
            ShowWindowAsync(window, SwShow);
            SetForegroundWindow(window);
        }
        catch
        {
            host.DetachContent();
            session.IsEmbedded = false;
            Restore(window, original);
            session.OriginalState = null;
            throw;
        }
    }

    internal static void Detach(HostedAppSession session)
    {
        if (!session.IsEmbedded) return;
        var window = session.WindowHandle;
        session.Host?.DetachContent();
        session.IsEmbedded = false;
        if (window == IntPtr.Zero || !IsWindow(window)) return;
        if (session.OriginalState is { } original) Restore(window, original);
        else SetParent(window, IntPtr.Zero);
        ShowWindowAsync(window, SwRestore);
        SetForegroundWindow(window);
        session.OriginalState = null;
    }

    internal static void Focus(HostedAppSession session)
    {
        if (session.WindowHandle == IntPtr.Zero || !IsWindow(session.WindowHandle)) return;
        ShowWindowAsync(session.WindowHandle, SwRestore);
        SetForegroundWindow(session.WindowHandle);
    }

    internal static bool RequestClose(HostedAppSession session)
    {
        if (session.Process.HasExited) return true;
        return session.Process.CloseMainWindow();
    }

    internal static void ResizeHostedWindow(IntPtr window, int width, int height)
    {
        if (!IsWindow(window)) return;
        SetWindowPos(window, IntPtr.Zero, 0, 0, width, height,
            SwpNoZOrder | SwpNoActivate | SwpFrameChanged | SwpShowWindow);
    }

    private static void Restore(IntPtr window, NativeWindowState original)
    {
        SetParent(window, original.Parent);
        SetWindowLongPtrW(window, GwlStyle, new IntPtr(original.Style));
        SetWindowLongPtrW(window, GwlExtendedStyle, new IntPtr(original.ExtendedStyle));
        SetWindowPos(window, IntPtr.Zero, original.Left, original.Top,
            Math.Max(1, original.Right - original.Left), Math.Max(1, original.Bottom - original.Top),
            SwpNoZOrder | SwpNoActivate | SwpFrameChanged | SwpShowWindow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rectangle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);
}
