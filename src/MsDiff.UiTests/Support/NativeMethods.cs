using System.Runtime.InteropServices;
using System.Text;

namespace MsDiff.UiTests.Support;

/// <summary>Windowsの機能の呼び出し。</summary>
internal static class NativeMethods
{
    public static readonly nint Topmost = -1;
    public static readonly nint NotTopmost = -2;
    public const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10;

    private static readonly nint PerMonitorAwareV2 = -4;

    /// <summary>
    /// 呼び出したスレッドで、画面の座標を実際のピクセルで扱うようにする。
    /// これをしないと、拡大率が100%でない画面で、押す位置がずれる。
    /// </summary>
    public static void UsePhysicalPixels() => SetThreadDpiAwarenessContext(PerMonitorAwareV2);

    /// <summary>プロセスが出している、見えているウィンドウ。前面にあるものから順に返す。</summary>
    public static IReadOnlyList<nint> GetWindows(int processId)
    {
        var windows = new List<nint>();
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var owner);
            if (owner == processId && IsWindowVisible(handle)) windows.Add(handle);
            return true;
        }, 0);
        return windows;
    }

    public static string GetTitle(nint handle)
    {
        var text = new StringBuilder(512);
        _ = GetWindowText(handle, text, text.Capacity);
        return text.ToString();
    }

    /// <summary>画面を操作できる状態か。ロック中や、リモートデスクトップの切断中はfalse。</summary>
    public static bool IsDesktopAvailable()
    {
        const uint switchDesktop = 0x100;
        var desktop = OpenInputDesktop(0, false, switchDesktop);
        if (desktop == 0) return false;
        CloseDesktop(desktop);
        return true;
    }

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint handle);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(nint handle, out NativeRect rect);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint count, NativeInput[] inputs, int size);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(nint handle, nint context, uint flags);

    [DllImport("user32.dll")]
    public static extern nint GetDC(nint handle);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(nint handle, nint context);

    [DllImport("gdi32.dll")]
    public static extern nint CreateCompatibleDC(nint context);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteDC(nint context);

    [DllImport("gdi32.dll")]
    public static extern nint CreateCompatibleBitmap(nint context, int width, int height);

    [DllImport("gdi32.dll")]
    public static extern nint SelectObject(nint context, nint item);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll")]
    public static extern int GetDIBits(nint context, nint bitmap, uint start, uint lines, int[] pixels, ref BitmapHeader header, uint usage);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint handle);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint handle, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint handle, StringBuilder text, int capacity);

    [DllImport("user32.dll")]
    private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    private delegate bool EnumWindowsCallback(nint handle, nint parameter);
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
    public int Left, Top, Right, Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeInput
{
    public uint Type;
    public NativeInputData Data;
}

[StructLayout(LayoutKind.Explicit)]
internal struct NativeInputData
{
    [FieldOffset(0)] public NativeMouseInput Mouse;
    [FieldOffset(0)] public NativeKeyInput Key;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeMouseInput
{
    public int X, Y, Data;
    public uint Flags, Time;
    public nint ExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeKeyInput
{
    public ushort VirtualKey, ScanCode;
    public uint Flags, Time;
    public nint ExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BitmapHeader
{
    public int Size, Width, Height;
    public short Planes, BitCount;
    public int Compression, ImageSize, XPixelsPerMeter, YPixelsPerMeter, ColorsUsed, ColorsImportant;
}
