namespace MsDiff.Core.Diff;

/// <summary>比べ方の設定。</summary>
/// <param name="IgnoreWhitespace">空白と改行だけの違いを無視する。</param>
/// <param name="IgnoreCase">大文字と小文字の違いを無視する。</param>
/// <param name="IgnoreWidth">全角と半角の違いを無視する。</param>
/// <param name="ComparesFormulas">Excelの数式を比べる。</param>
/// <param name="ComparesFormats">Excelの書式を比べる。</param>
/// <param name="ComparesShapes">Excelの図形の中の文字を比べる。</param>
public sealed record CompareOptions(bool IgnoreWhitespace = false, bool IgnoreCase = false, bool IgnoreWidth = false,
    bool ComparesFormulas = true, bool ComparesFormats = false, bool ComparesShapes = true)
{
    public static CompareOptions Default { get; } = new();

    public bool ChangesText => IgnoreWhitespace || IgnoreCase || IgnoreWidth;
}
