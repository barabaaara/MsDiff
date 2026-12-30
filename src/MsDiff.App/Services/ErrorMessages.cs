using System.IO;
using MsDiff.Core;
using MsDiff.Core.Model;

namespace MsDiff.App.Services;

/// <summary>比較できない理由を、利用者向けの文にする。</summary>
public static class ErrorMessages
{
    public static string Get(Exception exception) => exception switch
    {
        CompareException e => Get(e),
        OutOfMemoryException => "ファイルが大きすぎるため、比較を中止しました。",
        _ => $"予期しないエラーが発生しました。\n{exception.GetType().Name}: {exception.Message}\n\n詳しい記録は次のフォルダにあります。\n{Log.Folder}",
    };

    private static string Get(CompareException exception)
    {
        var file = exception.Path is null ? "" : $"「{Path.GetFileName(exception.Path)}」";
        return exception.Error switch
        {
            CompareError.UnsupportedExtension => $"{file}は対応していない種類のファイルです。\n対応している拡張子：{string.Join(" ", FileComparer.SupportedExtensions)}",
            CompareError.KindMismatch => "左右で種類の違うファイルは比較できません。同じ種類のファイルを指定してください。",
            CompareError.NotFound => $"{file}が見つかりません。",
            CompareError.CannotOpen => $"{file}を開けません。ほかのソフトが使用中か、読み取る権限がない可能性があります。",
            CompareError.EncryptedOrLegacy => $"{file}は、パスワード付きか、中身が旧形式のため比較できません。",
            CompareError.Encrypted => $"{file}は、パスワード付きのため比較できません。",
            CompareError.Corrupted => $"{file}を読み込めません。壊れているか、拡張子と中身が合っていない可能性があります。",
            CompareError.TooLarge => $"{file}が大きすぎるため、比較できません。",
            _ => exception.Message,
        };
    }
}
