using MsDiff.App.FullView;

namespace MsDiff.App.Services;

/// <summary>実物表示のモードと、使えなかった理由を、利用者向けの文にする。</summary>
public static class FullViewMessages
{
    private const string Difference = "見た目がOfficeと違う場合があります。";

    /// <summary>互換モードで表示していることを知らせる文（R-13）。</summary>
    /// <param name="office">WordまたはPowerPoint。</param>
    /// <param name="officeError">Officeモードを使えなかった理由。初めから互換モードを選んでいるときはnull。</param>
    public static string GetCompatible(string office, FullViewError? officeError) =>
        officeError is { } error ? $"{GetReason(office, error)}ため、互換モードで表示しています。{Difference}" : $"互換モードで表示しています。{Difference}";

    /// <summary>実物表示にできなかったことを知らせる文（R-09）。</summary>
    public static string GetFailed(string office, FullViewError error, FullViewError? officeError)
    {
        var reasons = new[] { officeError, error }.OfType<FullViewError>().Select(e => GetReason(office, e) + "。");
        return $"実物表示にできないため、簡易表示で続けます。{string.Concat(reasons)}";
    }

    private static string GetReason(string office, FullViewError error) => error switch
    {
        FullViewError.OfficeNotInstalled => $"{office}がこのPCに入っていない",
        FullViewError.OfficeFailed => $"{office}で変換できなかった",
        FullViewError.OfficeTimeout => $"{office}の変換が時間内に終わらなかった",
        FullViewError.BrowserNotInstalled => "互換モードに必要な部品（WebView2）がこのPCに入っていない",
        _ => "互換モードで変換できなかった",
    };
}
