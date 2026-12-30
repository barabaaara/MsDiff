namespace MsDiff.App.FullView;

/// <summary>実物表示にできなかった理由。</summary>
public enum FullViewError
{
    /// <summary>WordまたはPowerPointが入っていない。</summary>
    OfficeNotInstalled,

    /// <summary>WordまたはPowerPointが、エラーで変換できなかった。</summary>
    OfficeFailed,

    /// <summary>WordまたはPowerPointの変換が、制限時間までに終わらなかった。</summary>
    OfficeTimeout,

    /// <summary>互換モードで使うブラウザの部品（WebView2）が入っていない。</summary>
    BrowserNotInstalled,

    /// <summary>互換モードで変換できなかった。</summary>
    BrowserFailed,
}

/// <summary>実物表示にできなかったことを示す。画面に出す文は、画面側が作る。</summary>
/// <param name="officeError">Officeモードを試した後で、互換モードも使えなかったとき、Officeモードを使えなかった理由。</param>
public sealed class FullViewException(FullViewError error, Exception? inner = null, FullViewError? officeError = null) : Exception(error.ToString(), inner)
{
    public FullViewError Error { get; } = error;
    public FullViewError? OfficeError { get; } = officeError;
}
