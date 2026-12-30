using System.Collections.Concurrent;

namespace MsDiff.App.Pdf;

/// <summary>PDFiumを使う処理を、1本のスレッドで順に実行する。</summary>
public static class PdfThread
{
    private static readonly Lazy<BlockingCollection<Action>> Works = new(Start);

    private static BlockingCollection<Action> Start()
    {
        var works = new BlockingCollection<Action>();
        new Thread(() =>
        {
            foreach (var work in works.GetConsumingEnumerable()) work();
        }) { IsBackground = true, Name = "PDF" }.Start();
        return works;
    }

    public static Task<T> RunAsync<T>(Func<T> work)
    {
        // 結果を受け取った側の続きの処理が、このスレッドで動かないようにする
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Works.Value.Add(() =>
        {
            try
            {
                result.SetResult(work());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return result.Task;
    }
}
