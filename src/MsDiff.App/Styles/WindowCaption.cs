using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MsDiff.App.Styles;

/// <summary>ウィンドウの題名の部分を、中の画面と同じ色にする。</summary>
internal static class WindowCaption
{
    private const int CaptionColor = 35;

    /// <param name="color">0xAARRGGBBで表した色。</param>
    public static void SetColor(Window window, uint color)
    {
        window.SourceInitialized += (_, _) =>
        {
            var value = ((color & 0xFF) << 16) | (color & 0xFF00) | ((color >> 16) & 0xFF); // Windowsでは、赤と青の順番が逆になる
            _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, CaptionColor, ref value, sizeof(uint)); // 使えないWindowsでは、標準の色のままになる
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref uint value, int size);
}
