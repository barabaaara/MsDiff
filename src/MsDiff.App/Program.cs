using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using MsDiff.App.FullView;
using MsDiff.App.Services;
using MsDiff.App.Styles;
using MsDiff.App.Views;

namespace MsDiff.App;

public static class Program
{
    /// <param name="args">左のファイルと右のファイル。省略すると、画面で指定する。</param>
    [STAThread]
    public static int Main(string[] args)
    {
        StartupLog.Mark(".NETの準備");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Log.Error("起動", ex);
        };

        // 描画支援（GPU）の設定は、WPFの準備が始まる前に行う必要がある
        var settings = SettingsStore.Default.Load();
        AppContext.SetSwitch("Switch.System.Windows.Media.EnableHardwareAccelerationInRdp", settings.UsesGpuInRemoteSession);

        // GPUの準備には0.6秒ほどかかり、その間は画面が出ない。最初はGPUを使わずに表示し、表示した後で切り替える（MainWindow.SwitchToGpuAsync）
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        StartupLog.Mark("設定の読み込み");

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose, Resources = FluentStyles.CreateResources() };
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Log.Error("画面", e.Exception);
            if (app.MainWindow is MainWindow { IsLoaded: true } main) main.ShowError(e.Exception);
            else MessageBox.Show(ErrorMessages.Get(e.Exception), "MsDiff", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        StartupLog.Mark("WPFの準備");

        var window = new MainWindow(settings, args.ElementAtOrDefault(0), args.ElementAtOrDefault(1));
        StartupLog.Mark("画面の組み立て");
        var code = app.Run(window);
        FullViewBuilder.Shutdown();
        return code;
    }
}
