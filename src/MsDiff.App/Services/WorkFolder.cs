using System.IO;

namespace MsDiff.App.Services;

/// <summary>
/// 作業用の一時ファイルの置き場所。起動ごとに1つ作り、終了するときに消す。
/// 異常終了で残ったものは、次の起動のときに消す（N-13）。
/// </summary>
public static class WorkFolder
{
    /// <summary>使っている間、開いたままにするファイル。ほかのMsDiffが、使用中かどうかを見分けるために使う。</summary>
    private const string LockName = "lock";

    private static readonly Lock Gate = new();
    private static (string Path, FileStream Lock)? _own;

    /// <summary>中に、新しいフォルダを作る。</summary>
    public static string Create()
    {
        lock (Gate)
        {
            if (_own is null)
            {
                var path = Path.Combine(DataFolder.Work, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(path);
                _own = (path, new FileStream(Path.Combine(path, LockName), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose));
            }

            return Directory.CreateDirectory(Path.Combine(_own.Value.Path, Guid.NewGuid().ToString("N"))).FullName;
        }
    }

    /// <summary>フォルダを消す。Officeがファイルを閉じるのが少し遅れることがあるので、失敗したら何度か試す。</summary>
    public static void Delete(string folder)
    {
        for (var i = 0; i < 10; i++)
        {
            if (TryDelete(folder)) return;
            Thread.Sleep(200);
        }
    }

    /// <summary>この起動で作ったものを、すべて消す。</summary>
    public static void Close()
    {
        lock (Gate)
        {
            if (_own is not { } own) return;
            own.Lock.Dispose();
            Delete(own.Path);
            _own = null;
        }
    }

    /// <summary>動いていないMsDiffが残したものを消す。</summary>
    public static void DeleteOld()
    {
        try
        {
            if (!Directory.Exists(DataFolder.Work)) return;
            foreach (var folder in Directory.GetDirectories(DataFolder.Work))
            {
                var isNew = Directory.GetCreationTimeUtc(folder) > DateTime.UtcNow.AddMinutes(-1); // ほかのMsDiffが、作っている途中かもしれない
                if (!isNew && !IsInUse(folder)) TryDelete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("古い一時ファイルの削除", ex);
        }
    }

    private static bool IsInUse(string folder)
    {
        var path = Path.Combine(folder, LockName);
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static bool TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
