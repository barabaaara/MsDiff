using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MsDiff.UiTests.Support;

/// <summary>1つのウィンドウを写した画像。ほかのウィンドウやデスクトップは写らない。</summary>
internal sealed class ScreenImage
{
    private const int DefaultTolerance = 3;

    private readonly int[] _pixels;
    private readonly int _left;
    private readonly int _top;
    private readonly int _width;
    private readonly int _height;

    public ScreenImage(nint window)
    {
        NativeMethods.UsePhysicalPixels();
        NativeMethods.GetWindowRect(window, out var bounds);
        (_left, _top, _width, _height) = (bounds.Left, bounds.Top, Math.Max(1, bounds.Right - bounds.Left), Math.Max(1, bounds.Bottom - bounds.Top));
        _pixels = new int[_width * _height];

        var screen = NativeMethods.GetDC(0);
        var context = NativeMethods.CreateCompatibleDC(screen);
        var bitmap = NativeMethods.CreateCompatibleBitmap(screen, _width, _height);
        try
        {
            const uint renderFullContent = 2; // WPFのように、GPUで描いた画面も写す
            var previous = NativeMethods.SelectObject(context, bitmap);
            NativeMethods.PrintWindow(window, context, renderFullContent);
            NativeMethods.SelectObject(context, previous);

            var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = _width, Height = -_height, Planes = 1, BitCount = 32 };
            _ = NativeMethods.GetDIBits(context, bitmap, 0, (uint)_height, _pixels, ref header, 0);
        }
        finally
        {
            NativeMethods.DeleteObject(bitmap);
            NativeMethods.DeleteDC(context);
            _ = NativeMethods.ReleaseDC(0, screen);
        }
    }

    /// <summary>画面の座標で指定した範囲にある、指定した色のピクセルの数。</summary>
    public int Count(uint color, Rect area, int tolerance = DefaultTolerance) => Find(color, area, tolerance).Count();

    /// <summary>指定した色のピクセルの位置を、上から順に返す。位置は画面の座標。</summary>
    /// <param name="tolerance">赤・緑・青のそれぞれで、同じ色とみなす違いの大きさ。</param>
    public IEnumerable<Point> Find(uint color, Rect area, int tolerance = DefaultTolerance)
    {
        var (startX, endX) = (Math.Max(0, (int)Math.Ceiling(area.Left) - _left), Math.Min(_width, (int)area.Right - _left));
        var (startY, endY) = (Math.Max(0, (int)Math.Ceiling(area.Top) - _top), Math.Min(_height, (int)area.Bottom - _top));
        for (var y = startY; y < endY; y++)
        {
            for (var x = startX; x < endX; x++)
            {
                if (IsNear((uint)_pixels[y * _width + x], color, tolerance)) yield return new Point(x + _left, y + _top);
            }
        }
    }

    private static bool IsNear(uint a, uint b, int tolerance)
    {
        for (var shift = 0; shift <= 16; shift += 8)
        {
            if (Math.Abs((int)((a >> shift) & 0xFF) - (int)((b >> shift) & 0xFF)) > tolerance) return false;
        }

        return true;
    }

    public void Save(string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Bgr32, null, _pixels, _width * 4)));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
