using System.Text;

namespace MsDiff.Core.Model;

/// <summary>文書の項目の種類。</summary>
public enum DocItemKind : byte
{
    /// <summary>段落。</summary>
    Paragraph,

    /// <summary>表の1行。</summary>
    TableRow,

    /// <summary>「ヘッダー」や図形の名前など、まとまりの始まりを示す見出し。文書の中の文字ではない。</summary>
    Label,

    /// <summary>スライドの始まり。文字は、スライドのタイトル。</summary>
    Slide,
}

/// <summary>元のファイルの中での位置。実物表示で、対応する箇所に色を付けるために使う。</summary>
/// <param name="Part">部品の名前（<c>word/document.xml</c> など）。</param>
/// <param name="First">最初の段落の番号。部品の中に出てくる段落を0から数える。</param>
/// <param name="Count">段落の数。</param>
public readonly record struct SourceRange(string Part, int First, int Count);

/// <summary>自動の段落番号や、箇条書きの記号。表示に使うだけで、比べない。</summary>
/// <param name="Start">番号の付く段落が、セルの文字の何文字目から始まるか。</param>
/// <param name="Length">段落の長さ。</param>
public readonly record struct ParagraphNumber(string Text, int Start, int Length);

/// <summary>段落の文字、または表のセル1つ。</summary>
/// <param name="Text">比べる文字。自動の段落番号は含まない。</param>
/// <param name="Width">表全体の幅に対する、セルの幅の割合（0から1）。段落では1。</param>
public sealed record DocCell(string Text, double Width, SourceRange Source)
{
    /// <summary>自動の段落番号。表のセルには段落がいくつも入るので、上から順に並べる。</summary>
    public IReadOnlyList<ParagraphNumber> Numbers { get; init; } = [];

    /// <summary>いくつかの段落を、改行でつないで1つにする。</summary>
    public static DocCell Join(IEnumerable<DocCell> cells, SourceRange source)
    {
        var text = new StringBuilder();
        var numbers = new List<ParagraphNumber>();
        foreach (var (cell, index) in cells.Select((c, i) => (c, i)))
        {
            if (index > 0) text.Append('\n');
            numbers.AddRange(cell.Numbers.Select(n => n with { Start = n.Start + text.Length }));
            text.Append(cell.Text);
        }

        return new DocCell(text.ToString(), 1, source) { Numbers = numbers };
    }
}

/// <summary>文書を上から順に並べたときの1項目。表は1行を1項目にして、段落と同じ並びで比べられるようにする。</summary>
/// <param name="Cells">段落と見出しでは1つ、表の行ではセルの数だけある。</param>
/// <param name="HeadingLevel">見出しの階層（1から9）。本文では0。</param>
/// <param name="IsInShape">図形やテキストボックスの中の文字か。</param>
/// <param name="IndentLevel">箇条書きの深さ（PowerPointのみ）。最も浅いものを0とする。</param>
public sealed record DocItem(DocItemKind Kind, IReadOnlyList<DocCell> Cells, int HeadingLevel = 0, bool IsInShape = false, int IndentLevel = 0)
{
    public static DocItem CreateLabel(string text) => new(DocItemKind.Label, [new DocCell(text, 1, default)]);

    /// <summary>文字がないか。</summary>
    public bool IsBlank => Cells.All(c => string.IsNullOrWhiteSpace(c.Text));

    /// <summary>コピーするときの文字。表のセルはタブで区切る。</summary>
    public string Text => Cells.Count == 1 ? Cells[0].Text : string.Join('\t', Cells.Select(c => c.Text.Replace('\n', ' ')));
}

/// <summary>スライド1枚。</summary>
/// <param name="Number">1から始まる番号。</param>
/// <param name="FirstItem">スライドの始まりを示す項目の番号。</param>
/// <param name="ItemCount">項目の数。</param>
public sealed record Slide(int Number, string Title, bool IsHidden, int FirstItem, int ItemCount);

/// <summary>WordまたはPowerPointのファイル1つ。</summary>
/// <param name="Notes">比べられなかった内容。</param>
public sealed record Document(IReadOnlyList<DocItem> Items, IReadOnlyList<ReadNote> Notes)
{
    /// <summary>スライドの一覧。Wordでは空。</summary>
    public IReadOnlyList<Slide> Slides { get; init; } = [];
}
