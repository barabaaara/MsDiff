namespace MsDiff.UiTests.Support;

/// <summary>テストの結果と画面の画像を、1つのフォルダに残す。</summary>
internal static class Report
{
    private static readonly Lock Gate = new();

    public static string Folder { get; } = MsDiffApp.GetMetadata("ReportFolder");

    private static string TextPath => Path.Combine(Folder, "結果.txt");

    /// <summary>前回の結果を消して、新しく始める。</summary>
    public static void Start()
    {
        Directory.CreateDirectory(Folder);
        foreach (var path in Directory.GetFiles(Folder, "*.png")) File.Delete(path);
        File.WriteAllText(TextPath, "");
        Write($"MsDiff 画面の自動テスト　{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Write($"Windows {Environment.OSVersion.Version}、論理コア {Environment.ProcessorCount}、リモートデスクトップ {(System.Windows.SystemParameters.IsRemoteSession ? "はい" : "いいえ")}");
        Write($"対象：{(MsDiffApp.IsPublished ? "配布用のビルド" : "開発用のビルド")}");
        Write("");
    }

    public static void Write(string text)
    {
        lock (Gate) File.AppendAllText(TextPath, text + Environment.NewLine);
    }
}
