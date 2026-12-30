using System.IO;
using System.Text;

namespace MsDiff.App.Services;

/// <summary>
/// 調査用の記録。業務の情報が残らないように、ファイル名、ファイルの中身、
/// それらを含むことがある例外の説明文は書かない。
/// </summary>
public static class Log
{
    private const long MaxSize = 1 << 20;
    private const int MaxFiles = 3;

    private static readonly Lock Gate = new();

    public static string Folder { get; set; } = DataFolder.Logs;

    /// <summary>処理にかかった時間を書く。</summary>
    public static void Time(string action, TimeSpan elapsed, string note = "") => Write($"{action} {elapsed.TotalMilliseconds:F0} ms {note}".TrimEnd());

    public static void Error(string action, Exception exception)
    {
        var text = new StringBuilder($"エラー {action}");
        for (var ex = exception; ex is not null; ex = ex.InnerException) text.Append($"\n  {ex.GetType().FullName} (0x{ex.HResult:X8})\n{ex.StackTrace}");
        Write(text.ToString());
    }

    private static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var path = GetPath(0);
                if (File.Exists(path) && new FileInfo(path).Length > MaxSize) Rotate();
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 記録できなくても、比較は続けられる
        }
    }

    private static string GetPath(int number) => Path.Combine(Folder, number == 0 ? "msdiff.log" : $"msdiff.{number}.log");

    private static void Rotate()
    {
        for (var i = MaxFiles - 2; i >= 0; i--)
        {
            if (File.Exists(GetPath(i))) File.Move(GetPath(i), GetPath(i + 1), overwrite: true);
        }
    }
}
