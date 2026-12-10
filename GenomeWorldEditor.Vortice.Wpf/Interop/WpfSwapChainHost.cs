using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using GenomeWorldEditor.Dx11.Interfaces;
using GenomeWorldEditor.Dx11.Rendering;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace GenomeWorldEditor.Dx11.Wpf.Interop;

public sealed class WpfSwapChainHost : HwndHost, ISwapChainHost
{
    private const uint WsChild = 0x40000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsClipSiblings = 0x04000000;
    private const uint WsClipChildren = 0x02000000;

    public bool StretchSwapChain { get; set; }

    public Size PixelSize
    {
        get
        {
            var hwnd = Handle;
            if (hwnd == 0 || !GetClientRect(hwnd, out var rect))
            {
                return Size.Empty;
            }

            return new Size(rect.Right - rect.Left, rect.Bottom - rect.Top);
        }
    }

    public IDXGISwapChain1 CreateSwapChain(IDXGIFactory2 factory, ID3D11Device1 device, Size pixelSize)
        => HwndSwapChain.Create(factory, device, Handle, pixelSize, StretchSwapChain);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var hwnd = CreateWindowEx(
            0, "STATIC", null, WsChild | WsVisible | WsClipSiblings | WsClipChildren,
            0, 0, 1, 1, hwndParent.Handle, 0, 0, 0);
        if (hwnd == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DestroyWindow(hwnd.Handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        uint exStyle, string className, string? windowName, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint hwnd, out NativeRect rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);
}
