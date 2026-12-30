using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;

namespace MsDiff.UiTests.Support;

/// <summary>クリップボードの読み書き。Windowsの決まりで、専用の種類のスレッド（STA）から行う。</summary>
internal static class ClipboardText
{
    public static void Clear() => Run(() =>
    {
        Clipboard.Clear();
        return "";
    });

    public static string Get() => Run(Clipboard.GetText);

    private static string Run(Func<string> action)
    {
        var result = "";
        Exception? error = null;
        var thread = new Thread(() =>
        {
            // リモートデスクトップなどが一時的に使っていることがあるので、何度か試す
            for (var i = 0; i < 20; i++)
            {
                try
                {
                    result = action();
                    error = null;
                    return;
                }
                catch (ExternalException ex)
                {
                    error = ex;
                    Thread.Sleep(50);
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) ExceptionDispatchInfo.Throw(error);
        return result;
    }
}
