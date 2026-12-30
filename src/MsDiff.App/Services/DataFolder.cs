using System.IO;

namespace MsDiff.App.Services;

/// <summary>設定、記録、一時ファイルの保存先。</summary>
public static class DataFolder
{
    /// <summary>保存先を変える環境変数。画面の自動テストが、利用者の設定を書き換えないために使う。</summary>
    public const string VariableName = "MSDIFF_DATA_FOLDER";

    private static readonly string? Custom = Environment.GetEnvironmentVariable(VariableName) is { Length: > 0 } path ? path : null;

    public static string Settings => Custom ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MsDiff");

    public static string Logs => Path.Combine(Local, "logs");

    /// <summary>作業用の一時ファイル。</summary>
    public static string Work => Path.Combine(Local, "work");

    /// <summary>互換モードで使うブラウザの部品が、自分の設定を置く場所。文書の中身は入らない。</summary>
    public static string Browser => Path.Combine(Local, "webview2");

    private static string Local => Custom ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MsDiff");
}
