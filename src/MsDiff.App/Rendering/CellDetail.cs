using System.Text;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.App.Rendering;

/// <summary>詳細欄の片側に出す内容。</summary>
/// <param name="Title">セルの場所と種類。</param>
/// <param name="Ranges">反対側と違う文字の範囲。</param>
public sealed record CellDetailSide(string Title, string Text, IReadOnlyList<TextRange> Ranges);

/// <summary>選んだセルの、左右の全文と違う部分を求める。</summary>
public static class CellDetail
{
    // ---- Excel ----

    /// <summary>セルの詳細。値の下に、数式と、違いのある書式を並べる。</summary>
    public static (CellDetailSide Left, CellDetailSide Right) Create(WorkbookComparison book, SheetComparison sheet, int row, int column, CompareOptions options)
    {
        var left = GetCell(sheet, Side.Left, row, column);
        var right = GetCell(sheet, Side.Right, row, column);
        var changes = sheet.FindChanges(row).FirstOrDefault(c => c.Column == column).Kinds;
        var (leftText, rightText) = (new DetailText(), new DetailText());

        // 値
        var leftValue = left is { } l ? new CellFormatter(book.Left).Format(l) : "";
        var rightValue = right is { } r ? new CellFormatter(book.Right).Format(r) : "";
        var isEqual = left is { } a && right is { } b && new CellComparer(options).AreEqual(a, b);
        var showsValue = !isEqual && leftValue == rightValue; // 見た目が同じで値が違うときは、内部の値を示す
        AddPair("", leftValue, rightValue, isEqual, isText: IsText(left) && IsText(right));

        // 数式。旧形式のファイルでは読めないので、出さない
        var hasFormulas = book.Left.HasDetails && book.Right.HasDetails;
        var (leftFormula, rightFormula) = (GetFormula(sheet, Side.Left, row, column), GetFormula(sheet, Side.Right, row, column));
        if (hasFormulas && (leftFormula is not null || rightFormula is not null))
            AddPair("数式：", leftFormula ?? "なし", rightFormula ?? "なし", !changes.HasFlag(CellChanges.Formula), isText: leftFormula is not null && rightFormula is not null);

        // 書式
        if (changes.HasFlag(CellChanges.Format) && sheet is { Left: { } leftSheet, Right: { } rightSheet })
        {
            var formats = new FormatComparer(book.Left, book.Right);
            var (rows, columns) = (sheet.Rows[row], sheet.Columns[column]);
            var leftFormat = formats.GetFormat(Side.Left, leftSheet, rows.Left, FormatComparer.GetStyledCell(leftSheet, rows.Left, columns.Left));
            var rightFormat = formats.GetFormat(Side.Right, rightSheet, rows.Right, FormatComparer.GetStyledCell(rightSheet, rows.Right, columns.Right));
            foreach (var item in FormatComparer.Compare(leftFormat, rightFormat))
                AddPair($"{FormatText.GetName(item)}：", FormatText.Describe(item, leftFormat, leftValue), FormatText.Describe(item, rightFormat, rightValue), isEqual: false, isText: false);
        }

        return (leftText.Create(GetTitle(sheet, Side.Left, row, column, left, showsValue)), rightText.Create(GetTitle(sheet, Side.Right, row, column, right, showsValue)));

        // 左右の内容を1行ずつ足す。数値は一部だけ色を付けても意味がないので、全体を示す
        void AddPair(string label, string leftPart, string rightPart, bool isEqual, bool isText)
        {
            var difference = isEqual ? new TextDifference([], [])
                : isText ? new TextDiffer(options).Compare(leftPart, rightPart)
                : new TextDifference(All(leftPart), All(rightPart));
            if (left is not null) leftText.Add(label, leftPart, difference.Left);
            if (right is not null) rightText.Add(label, rightPart, difference.Right);
        }
    }

    /// <summary>詳細欄の片側の文字を、上から順に組み立てる。</summary>
    private sealed class DetailText
    {
        private readonly StringBuilder _text = new();
        private readonly List<TextRange> _ranges = [];

        public void Add(string label, string text, IReadOnlyList<TextRange> ranges)
        {
            if (text.Length == 0) return;
            if (_text.Length > 0) _text.Append('\n');
            _text.Append(label);
            _ranges.AddRange(ranges.Select(r => r with { Start = r.Start + _text.Length }));
            _text.Append(text);
        }

        public CellDetailSide Create(string title) => new(title, _text.ToString(), _ranges);
    }

    private static bool IsText(Cell? cell) => cell is null or { Kind: CellKind.Text or CellKind.Empty };

    private static TextRange[] All(string text) => text.Length == 0 ? [] : [new TextRange(0, text.Length)];

    /// <summary>反対側にしかない行・列ではnullを返す。</summary>
    private static (Sheet Sheet, int Row, int Column)? Locate(SheetComparison sheet, Side side, int row, int column)
    {
        var (sheetRow, sheetColumn) = (sheet.Rows[row].GetIndex(side), sheet.Columns[column].GetIndex(side));
        return sheetRow < 0 || sheetColumn < 0 || sheet.GetSheet(side) is not { } source ? null : (source, sheetRow, sheetColumn);
    }

    private static Cell? GetCell(SheetComparison sheet, Side side, int row, int column) =>
        Locate(sheet, side, row, column) is var (source, r, c) ? source.GetRow(r).GetCell(c) : null;

    private static string? GetFormula(SheetComparison sheet, Side side, int row, int column) =>
        Locate(sheet, side, row, column) is var (source, r, c) ? source.GetRow(r).GetFormula(c)?.Text : null;

    private static string GetTitle(SheetComparison sheet, Side side, int row, int column, Cell? cell, bool showsValue)
    {
        var name = GetName(side);
        if (cell is not { } value) return $"{name}　対応するセルなし";

        var kind = value.Kind switch
        {
            CellKind.Number => "数値",
            CellKind.Text => "文字列",
            CellKind.Boolean => "真偽値",
            CellKind.Error => "エラー",
            _ => "空",
        };
        var note = showsValue && value.Kind == CellKind.Number ? $"　内部の値 {value.Number:G15}" : "";
        return $"{name} {GetAddress(sheet.Columns[column].GetIndex(side), sheet.Rows[row].GetIndex(side))}（{kind}）{note}";
    }

    private static string GetName(Side side) => side == Side.Left ? "左" : "右";

    private static string GetAddress(int column, int row) => $"{ColumnName.Get(column)}{row + 1}";

    /// <summary>図形の詳細。</summary>
    /// <param name="shape"><see cref="SheetComparison.Shapes"/> の番号。</param>
    public static (CellDetailSide Left, CellDetailSide Right) Create(SheetComparison sheet, int shape, CompareOptions options)
    {
        var comparison = sheet.Shapes[shape];
        var difference = comparison switch
        {
            { Kind: ChangeKind.Same } => new TextDifference([], []),
            { Left: { } left, Right: { } right } => new TextDiffer(options).Compare(left.Text, right.Text),
            _ => new TextDifference(All(comparison.Left?.Text ?? ""), All(comparison.Right?.Text ?? "")),
        };
        return (Create(Side.Left, difference.Left), Create(Side.Right, difference.Right));

        CellDetailSide Create(Side side, IReadOnlyList<TextRange> ranges) => comparison.GetShape(side) is { } source
            ? new CellDetailSide($"{GetName(side)} {GetAddress(source.TopLeft.Column, source.TopLeft.Row)} の図形［{(source.Name.Length > 0 ? source.Name : "図形")}］", source.Text, ranges)
            : new CellDetailSide($"{GetName(side)}　対応する図形なし", "", []);
    }

    // ---- 文書 ----

    /// <summary>文書の項目の詳細。表の行では、選んだセルと、反対側の対応するセルを出す。</summary>
    public static (CellDetailSide Left, CellDetailSide Right) Create(DocumentComparison document, int row, Side side, int cell, CompareOptions options)
    {
        // 片側にしかない項目では、どちら側を選んでも、ある側の内容を出す
        var partner = document.MatchCells(row)?.GetPartner(side, cell) ?? cell;
        var (leftCell, rightCell) = side == Side.Left ? (cell, partner) : (partner, cell);
        var left = GetText(document.GetItem(Side.Left, row), leftCell);
        var right = GetText(document.GetItem(Side.Right, row), rightCell);
        var difference = left is null || right is null || document.Rows[row].Kind != ChangeKind.Modified
            ? new TextDifference(left is null ? [] : AllIf(right is null, left), right is null ? [] : AllIf(left is null, right))
            : new TextDiffer(options).Compare(left, right);
        return (Create(document, Side.Left, row, leftCell, left, difference.Left), Create(document, Side.Right, row, rightCell, right, difference.Right));

        static string? GetText(DocItem? item, int cell) => item is not null && cell >= 0 && cell < item.Cells.Count ? item.Cells[cell].Text : null;

        static TextRange[] AllIf(bool isOneSided, string text) => isOneSided ? All(text) : [];
    }

    private static CellDetailSide Create(DocumentComparison document, Side side, int row, int cell, string? text, IReadOnlyList<TextRange> ranges)
    {
        var name = GetName(side);
        if (document.GetItem(side, row) is not { } item || text is null) return new CellDetailSide($"{name}　対応する箇所なし", "", []);
        if (document.Slides.Count > 0) return new CellDetailSide($"{name} {GetSlideLocation(document, side, row, item, cell)}", text, ranges);
        var kind = item switch
        {
            { Kind: DocItemKind.TableRow } => $"表の{cell + 1}列目",
            { Kind: DocItemKind.Label } => "区切り",
            { IsInShape: true } => "図形の中の段落",
            { HeadingLevel: > 0 } => $"見出し{item.HeadingLevel}",
            _ => "段落",
        };
        return new CellDetailSide($"{name}{GetNumber(item.Cells[cell])}（{kind}）", text, ranges);
    }

    /// <summary>「スライド 3［角丸四角形 2］」の形で、スライドと図形を示す。</summary>
    private static string GetSlideLocation(DocumentComparison document, Side side, int row, DocItem item, int cell)
    {
        var slide = document.Slides.Last(s => s.FirstRow <= row);
        var number = (side == Side.Left ? slide.Left : slide.Right)!.Number;
        if (item.Kind == DocItemKind.Slide) return $"スライド {number}（タイトル）";
        var label = Enumerable.Range(0, row + 1).Select(i => document.GetItem(side, row - i)).First(i => i?.Kind == DocItemKind.Label)!;
        return $"スライド {number}{label.Text}{(item.Kind == DocItemKind.TableRow ? $"（表の{cell + 1}列目）" : "")}";
    }

    /// <summary>場所の目印になる段落番号。「・」のような記号だけのものは出さない。</summary>
    private static string GetNumber(DocCell cell) =>
        cell.Numbers is [var number] && number.Length == cell.Text.Length && number.Text.Any(c => char.IsLetter(c) || char.IsNumber(c)) ? $" {number.Text}" : "";
}
