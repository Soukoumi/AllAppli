using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AllAppli.Services;

internal sealed class NativeAppHost : HwndHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsClipSiblings = 0x04000000;
    private readonly TaskCompletionSource<IntPtr> handleReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal IntPtr ContentHandle { get; private set; }
    internal Task<IntPtr> HandleReady => handleReady.Task;

    internal void AttachContent(IntPtr window)
    {
        ContentHandle = window;
        ResizeContent();
    }

    internal void DetachContent() => ContentHandle = IntPtr.Zero;

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var handle = CreateWindowExW(0, "Static", "AllAppli application host",
            WsChild | WsVisible | WsClipChildren | WsClipSiblings,
            0, 0, 1, 1, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        handleReady.TrySetResult(handle);
        return new HandleRef(this, handle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        ContentHandle = IntPtr.Zero;
        if (hwnd.Handle != IntPtr.Zero) DestroyWindow(hwnd.Handle);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ResizeContent();
    }

    private void ResizeContent()
    {
        if (ContentHandle == IntPtr.Zero || ActualWidth <= 0 || ActualHeight <= 0) return;
        var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var width = Math.Max(1, (int)Math.Round(ActualWidth * scale.M11));
        var height = Math.Max(1, (int)Math.Round(ActualHeight * scale.M22));
        WindowHostingService.ResizeHostedWindow(ContentHandle, width, height);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(int exStyle, string className, string windowName,
        int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);
}
