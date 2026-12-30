namespace MsDiff.Core.Reading;

/// <summary>
/// 箇条書きの記号に使われる、記号用フォント（Symbol、Wingdings）の文字を、普通のフォントで表せる文字に置き換える。
/// 記号用フォントの文字は、共通の決まりのない番号（U+F000からU+F0FF）で保存されていて、そのままでは表示できない。
/// </summary>
internal static class SymbolLetters
{
    private const char First = '\uF000';

    public static bool IsSymbolFont(string? font) =>
        font is not null && (font.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) || font.Equals("Symbol", StringComparison.OrdinalIgnoreCase));

    /// <param name="usesSymbolFont">記号用フォントを使う指定があるか。普通の文字の番号で保存されていることがある。</param>
    public static string Replace(string text, bool usesSymbolFont) => string.Concat(text.Select(c => c switch
    {
        >= First and <= '\uF0FF' => Convert(c - First),
        < '\u0100' when usesSymbolFont => Convert(c),
        _ => c,
    }));

    private static char Convert(int code) => code switch
    {
        ' ' => ' ',
        0x6C => '●',
        0x6E => '■',
        0x6F or 0x71 or 0x72 or 0xA8 => '□',
        0x75 => '◆',
        0x76 => '❖',
        0xA1 => '○',
        0xA7 => '▪',
        0xD8 => '➢',
        0xE0 or 0xE8 => '→',
        0xFB => '✗',
        0xFC => '✓',
        0xFE => '☑',
        _ => '•',
    };
}
