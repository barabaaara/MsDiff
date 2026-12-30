using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MsDiff.UiTests.Support;

/// <summary>ファイルのドラッグ元になる小さなウィンドウ。エクスプローラーの代わりに使う。</summary>
internal sealed class FileDragSource : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _shown = new();
    private Window? _window;

    /// <param name="center">ウィンドウを置く場所の中央。画面の座標。</param>
    public FileDragSource(Point center, params string[] files)
    {
        Center = center;
        _thread = new Thread(() => Run(files)) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_shown.Wait(TimeSpan.FromSeconds(10))) throw new AssertFailedException("ドラッグ元のウィンドウを出せませんでした。");
    }

    public Point Center { get; }

    private void Run(string[] files)
    {
        NativeMethods.UsePhysicalPixels();
        const int width = 120, height = 40;
        _window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowActivated = false,
            ShowInTaskbar = false,
            Topmost = true,
            Background = Brushes.LightSteelBlue,
            Content = "ドラッグ元",
        };

        _window.MouseLeftButtonDown += (_, _) => DragDrop.DoDragDrop(_window, new DataObject(DataFormats.FileDrop, files), DragDropEffects.Copy);
        _window.ContentRendered += (_, _) => _shown.Set();
        _window.Show();
        NativeMethods.SetWindowPos(new WindowInteropHelper(_window).Handle, NativeMethods.Topmost,
            (int)Center.X - width / 2, (int)Center.Y - height / 2, width, height, NativeMethods.NoActivate);
        Dispatcher.Run();
    }

    public void Dispose()
    {
        _window?.Dispatcher.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(5));
        _shown.Dispose();
    }
}
