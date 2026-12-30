using System.Diagnostics;
using System.Runtime.InteropServices;
using MsDiff.App.Services;
using MsDiff.Core.Reading;

namespace MsDiff.App.FullView;

/// <summary>PCに入っているWordとPowerPointを裏で動かし、作業用コピーをPDFにする（Officeモード）。</summary>
internal static class OfficeConverter
{
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(3);

    // Officeの定数。特定の版の部品に縛られないように、値を直接書く
    private const int MacroDisabled = 3; // msoAutomationSecurityForceDisable
    private const int WordPdf = 17; // wdExportFormatPDF
    private const int SlidesPdf = 32; // ppSaveAsPDF
    private const int SlidesNoAlerts = 1; // ppAlertsNone

    private static readonly Lock StartGate = new();

    /// <summary>動いている変換。制限時間を過ぎたり、中止されたりした後も、終わるまで入っている。</summary>
    private static readonly List<Task> Running = [];

    public static bool IsInstalled(FileKind kind) => Type.GetTypeFromProgID(GetProgramId(kind)) is not null;

    private static string GetProgramId(FileKind kind) => kind == FileKind.Word ? "Word.Application" : "PowerPoint.Application";

    /// <summary>動いている変換が、すべて終わるまで待つ。</summary>
    public static async Task WaitAsync()
    {
        Task[] running;
        lock (Running) running = [.. Running];
        await Task.WhenAll(running).ConfigureAwait(false);
    }

    /// <summary>
    /// ファイルをPDFにする。Officeの変換は途中で止められないので、中止したときは、終わるのを待たずに戻る。
    /// 残った変換は、終わりしだいOfficeを終了する。
    /// </summary>
    public static async Task ConvertAsync(FileKind kind, IReadOnlyList<(string Source, string Target)> files, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var token = stop.Token;
        var words = new List<int>(); // 自分が起動したWordのプロセス
        Task[] works = kind == FileKind.Word
            ? [.. files.Select(f => RunOnThread(() => ConvertWord(f.Source, f.Target, words, token)))] // Wordは2つ同時に動かせる
            : [RunOnThread(() => ConvertSlides(files, token))];
        try
        {
            await Task.WhenAll(works).WaitAsync(TimeLimit, cancel).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            lock (words) words.ForEach(KillWord);
            throw new FullViewException(FullViewError.OfficeTimeout, ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new FullViewException(FullViewError.OfficeFailed, ex);
        }
    }

    /// <summary>Officeは専用のスレッドで動かす。</summary>
    private static Task RunOnThread(Action work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                OleMessageFilter.Register();
                work();
                done.SetResult();
            }
            catch (OperationCanceledException)
            {
                done.SetCanceled();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }) { IsBackground = true, Name = "Office" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        var finished = done.Task.ContinueWith(_ => { }, TaskScheduler.Default);
        lock (Running) Running.Add(finished);
        finished.ContinueWith(t =>
        {
            lock (Running) Running.Remove(t);
        }, TaskScheduler.Default);
        return done.Task;
    }

    private static dynamic Start(FileKind kind) => Activator.CreateInstance(Type.GetTypeFromProgID(GetProgramId(kind))!)!;

    // ---- Word ----

    private static void ConvertWord(string source, string target, List<int> words, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        dynamic word;
        lock (StartGate)
        {
            var before = GetProcessIds("WINWORD");
            word = Start(FileKind.Word);
            if (GetProcessIds("WINWORD").Except(before).ToList() is [var added])
            {
                lock (words) words.Add(added);
            }
        }

        try
        {
            word.Visible = false;
            word.DisplayAlerts = 0;
            word.AutomationSecurity = MacroDisabled;
            stop.ThrowIfCancellationRequested();
            dynamic document = word.Documents.Open(FileName: source, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false);
            try
            {
                stop.ThrowIfCancellationRequested();
                document.ExportAsFixedFormat(OutputFileName: target, ExportFormat: WordPdf, OpenAfterExport: false,
                    OptimizeFor: 0, Range: 0, Item: 0, CreateBookmarks: 0, DocStructureTags: false);
            }
            finally
            {
                document.Close(SaveChanges: 0);
            }
        }
        finally
        {
            // 利用者が開いた文書を、このWordが受け取っていることがある。残っているときは終了せずに、画面に出す
            if ((int)word.Documents.Count == 0) word.Quit(SaveChanges: 0);
            else word.Visible = true;
            Marshal.FinalReleaseComObject(word);
        }
    }

    private static List<int> GetProcessIds(string name)
    {
        var processes = Process.GetProcessesByName(name);
        var result = processes.Select(p => p.Id).ToList();
        foreach (var process in processes) process.Dispose();
        return result;
    }

    /// <summary>応答しなくなったWordを終了させる。自分が起動し、画面に出ていないものだけを対象にする。</summary>
    private static void KillWord(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            if (process.ProcessName.Equals("WINWORD", StringComparison.OrdinalIgnoreCase) && process.MainWindowHandle == 0) process.Kill();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Wordの強制終了", ex); // すでに終了している
        }
    }

    // ---- PowerPoint ----

    /// <summary>PowerPointは、利用者が開いているものと同じプログラムを共用する。そのため、2つのファイルを順に変換し、使用中なら終了しない。</summary>
    private static void ConvertSlides(IReadOnlyList<(string Source, string Target)> files, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var isShared = GetProcessIds("POWERPNT").Count > 0;
        var app = Start(FileKind.PowerPoint);
        var (alerts, security) = ((int)app.DisplayAlerts, (int)app.AutomationSecurity);
        try
        {
            app.DisplayAlerts = SlidesNoAlerts;
            app.AutomationSecurity = MacroDisabled;
            foreach (var (source, target) in files)
            {
                stop.ThrowIfCancellationRequested();
                dynamic deck = app.Presentations.Open(FileName: source, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                try
                {
                    deck.SaveAs(target, SlidesPdf);
                }
                finally
                {
                    deck.Close();
                }
            }
        }
        finally
        {
            app.DisplayAlerts = alerts;
            app.AutomationSecurity = security;
            if (!isShared && (int)app.Presentations.Count == 0 && (int)app.Visible == 0) app.Quit();
            Marshal.FinalReleaseComObject(app);
        }
    }
}
