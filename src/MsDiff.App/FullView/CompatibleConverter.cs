using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.Core.Reading;

namespace MsDiff.App.FullView;

/// <summary>
/// Officeを使わずに、画面に出さないブラウザ（WebView2）の中で文書を描き、PDFにする（互換モード）。
/// 画面のスレッドから使う。
/// </summary>
internal static class CompatibleConverter
{
    /// <summary>MsDiffに付属する、描画用のページを置く場所。実在しない名前を使う。</summary>
    private const string PageHost = "msdiff.example";

    /// <summary>作業用コピーを置く場所。</summary>
    private const string WorkHost = "msdiff-work.example";

    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(1);

    /// <summary>画面に出さないウィンドウの親（HWND_MESSAGE）。</summary>
    private static readonly nint HiddenParent = -3;

    public static bool IsInstalled
    {
        get
        {
            try
            {
                return CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 };
            }
            catch (WebView2RuntimeNotFoundException)
            {
                return false;
            }
        }
    }

    /// <param name="folder">作業用コピーのあるフォルダ。</param>
    /// <param name="files">フォルダの中の、作業用コピーの名前と、作るPDFの名前。</param>
    /// <returns>ファイルごとの、ページの大きさ。</returns>
    public static async Task<IReadOnlyList<PageSize>[]> ConvertAsync(FileKind kind, string folder, IReadOnlyList<(string Source, string Target)> files, CancellationToken cancel)
    {
        if (!IsInstalled) throw new FullViewException(FullViewError.BrowserNotInstalled);
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, DataFolder.Browser, new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--disable-background-networking --disable-component-update", // ブラウザ自身の更新の確認などを止める
            });
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true; // 文書の中身を、ブラウザの記録に残さない
            var controller = await environment.CreateCoreWebView2ControllerAsync(HiddenParent, options);
            try
            {
                cancel.ThrowIfCancellationRequested();
                using var session = new Session(environment, controller.CoreWebView2, folder);
                return await session.RunAsync(kind, files, cancel);
            }
            finally
            {
                controller.Close();
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or FullViewException))
        {
            throw new FullViewException(FullViewError.BrowserFailed, ex);
        }
    }

    /// <summary>描画用のページを開いてから閉じるまで。</summary>
    private sealed class Session : IDisposable
    {
        private readonly CoreWebView2Environment _environment;
        private readonly CoreWebView2 _browser;
        private readonly string _folder;
        private readonly CancellationTokenSource _failed = new();
        private TaskCompletionSource<string> _message = new();

        public Session(CoreWebView2Environment environment, CoreWebView2 browser, string folder)
        {
            (_environment, _browser, _folder) = (environment, browser, folder);
            var settings = browser.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreHostObjectsAllowed = false;
            settings.AreDefaultScriptDialogsEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsReputationCheckingRequired = false; // 開くページの安全性を、Microsoftに問い合わせる機能
            browser.SetVirtualHostNameToFolderMapping(PageHost, Path.Combine(AppContext.BaseDirectory, "Assets", "Compatible"), CoreWebView2HostResourceAccessKind.DenyCors);
            browser.SetVirtualHostNameToFolderMapping(WorkHost, folder, CoreWebView2HostResourceAccessKind.Allow);
            browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            browser.WebResourceRequested += OnResourceRequested;
            browser.WebMessageReceived += (_, e) => _message.TrySetResult(e.WebMessageAsJson);
            browser.NewWindowRequested += (_, e) => e.Handled = true;
            browser.ProcessFailed += (_, e) =>
            {
                // 描画支援などの、すぐに立て直されるものは除く
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited) _failed.Cancel();
            };
        }

        /// <summary>付属のページと作業用コピー以外への通信を、すべて断る（N-11、N-12）。</summary>
        private void OnResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var isOwn = Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) && (uri.Host is PageHost or WorkHost || uri.Scheme is "blob" or "data" or "about");
            if (!isOwn) e.Response = _environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        }

        public async Task<IReadOnlyList<PageSize>[]> RunAsync(FileKind kind, IReadOnlyList<(string Source, string Target)> files, CancellationToken cancel)
        {
            await NavigateAsync(cancel);
            var result = new List<IReadOnlyList<PageSize>>();
            foreach (var (source, target) in files)
            {
                var (paper, pages) = await ShowAsync(kind, source, cancel);
                var settings = _environment.CreatePrintSettings();
                (settings.PageWidth, settings.PageHeight) = (paper.Width / 72, paper.Height / 72);
                settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = 0;
                settings.ShouldPrintBackgrounds = true;
                settings.ShouldPrintHeaderAndFooter = false;
                if (!await WaitAsync(_browser.PrintToPdfAsync(Path.Combine(_folder, target), settings), cancel)) throw new IOException();
                result.Add(pages);
            }

            return [.. result];
        }

        private async Task NavigateAsync(CancellationToken cancel)
        {
            var done = new TaskCompletionSource<bool>();
            _browser.NavigationCompleted += (_, e) => done.TrySetResult(e.IsSuccess);
            _browser.Navigate($"https://{PageHost}/index.html");
            if (!await WaitAsync(done.Task, cancel)) throw new IOException();
        }

        /// <summary>作業用コピーを読み込んで描く。戻り値は、紙の大きさと、ページごとの大きさ。</summary>
        private async Task<(PageSize Paper, List<PageSize> Pages)> ShowAsync(FileKind kind, string source, CancellationToken cancel)
        {
            _message = new TaskCompletionSource<string>();
            var arguments = $"{JsonSerializer.Serialize($"https://{WorkHost}/{source}")}, {(kind == FileKind.Word ? "\"word\"" : "\"slides\"")}";
            await _browser.ExecuteScriptAsync($"window.msdiff.start({arguments})");
            using var message = JsonDocument.Parse(await WaitAsync(_message.Task, cancel));
            var root = message.RootElement;
            if (root.TryGetProperty("error", out _)) throw new InvalidDataException();
            return (ReadSize(root), [.. root.GetProperty("pages").EnumerateArray().Select(ReadSize)]);

            static PageSize ReadSize(JsonElement element) => new(element.GetProperty("width").GetDouble() * 72 / 96, element.GetProperty("height").GetDouble() * 72 / 96);
        }

        private async Task<T> WaitAsync<T>(Task<T> task, CancellationToken cancel)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, _failed.Token);
            try
            {
                return await task.WaitAsync(TimeLimit, linked.Token);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new IOException(); // ブラウザが異常終了した
            }
        }

        public void Dispose() => _failed.Dispose();
    }
}
