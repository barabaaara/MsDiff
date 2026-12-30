using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>書式のうち、違いを示す単位。</summary>
public enum FormatItem
{
    NumberFormat,
    FontName,
    FontSize,
    Bold,
    Italic,
    Underline,
    Strike,
    FontColor,

    /// <summary>セルの一部の文字だけに付いた書式。</summary>
    PartialFont,
    Fill,
    TopBorder,
    BottomBorder,
    LeftBorder,
    RightBorder,
    DiagonalBorder,
    HorizontalAlignment,
    VerticalAlignment,
    WrapText,
    Indent,
    Rotation,
    ShrinkToFit,
}

/// <summary>画面に見える、セルの書式。</summary>
/// <param name="Style">セルに付いた書式。</param>
/// <param name="Font">文字の書式。</param>
/// <param name="Runs">文字の一部だけに付いた書式。文字の全体が同じ書式なら空。</param>
/// <param name="Borders">まわりの罫線。隣のセルに付いた線も含み、結合セルの内側の線は含まない。</param>
/// <param name="Kind">値の種類。</param>
/// <param name="IsCovered">結合セルのうち、左上以外の、隠れたセルか。</param>
public sealed record CellFormat(CellStyle Style, CellFont Font, IReadOnlyList<TextRun> Runs, CellBorders Borders, CellKind Kind, bool IsCovered);

/// <summary>セルの書式を、画面での見た目で比べる。</summary>
public sealed class FormatComparer
{
    private readonly Workbook _left;
    private readonly Workbook _right;
    private readonly int[] _leftIds;
    private readonly int[] _rightIds;

    public FormatComparer(Workbook left, Workbook right)
    {
        (_left, _right) = (left, right);

        // 同じ内容の書式に同じ番号を付け、ほとんどのセルを番号だけで比べられるようにする
        var ids = new Dictionary<CellStyle, int>();
        _leftIds = Number(left.Styles);
        _rightIds = Number(right.Styles);

        int[] Number(IReadOnlyList<CellStyle> styles) => [.. styles.Select(s => ids.TryGetValue(s, out var id) ? id : ids[s] = ids.Count)];
    }

    /// <summary>2つのセルの書式が同じか。</summary>
    public bool AreEqual(Sheet left, int leftRow, in Cell leftCell, Sheet right, int rightRow, in Cell rightCell)
    {
        if (GetId(_leftIds, leftCell.Style) == GetId(_rightIds, rightCell.Style) && !HasRuns(_left, leftCell) && !HasRuns(_right, rightCell)) return true;
        return !Compare(GetFormat(Side.Left, left, leftRow, leftCell), GetFormat(Side.Right, right, rightRow, rightCell)).Any();

        static int GetId(int[] ids, int style) => (uint)style < (uint)ids.Length ? ids[style] : -1;

        static bool HasRuns(Workbook book, in Cell cell) => cell.Kind == CellKind.Text && book.TextRuns.Count > 0 && book.TextRuns.ContainsKey(cell.Text);
    }

    /// <summary>セルに効いている書式の番号を付けたセルを返す。値のないセルでも、行や列の書式が効く。</summary>
    public static Cell GetStyledCell(Sheet sheet, int row, int column)
    {
        var cell = sheet.GetRow(row).GetCell(column);
        return cell.IsEmpty ? new Cell(column, CellKind.Empty, 0, null, sheet.GetStyle(row, column)) : cell;
    }

    /// <summary>画面に見える書式を求める。</summary>
    public CellFormat GetFormat(Side side, Sheet sheet, int row, in Cell cell)
    {
        var book = side == Side.Left ? _left : _right;
        var style = book.GetStyle(cell.Style);
        var merge = sheet.FindMerge(row, cell.Column);
        var isCovered = merge is { } m && (m.Top != row || m.Left != cell.Column);
        var (font, runs) = cell.Kind == CellKind.Text && book.TextRuns.TryGetValue(cell.Text, out var source) ? Simplify(source, style.Font) : (style.Font, []);
        return new CellFormat(style, font, runs, GetBorders(book, sheet, row, cell.Column, style, merge), cell.Kind, isCovered);
    }

    /// <summary>同じ書式が続く部分をまとめる。全体が同じ書式なら、文字の書式として返す。</summary>
    private static (CellFont Font, IReadOnlyList<TextRun> Runs) Simplify(TextRun[] source, CellFont font)
    {
        var runs = new List<TextRun>();
        foreach (var run in source)
        {
            var current = run with { Font = run.Font ?? font };
            if (runs.Count > 0 && runs[^1].Font == current.Font) runs[^1] = runs[^1] with { Length = runs[^1].Length + current.Length };
            else runs.Add(current);
        }

        return runs.Count == 1 ? (runs[0].Font!, []) : (font, runs);
    }

    // ---- 罫線 ----

    private static CellBorders GetBorders(Workbook book, Sheet sheet, int row, int column, CellStyle style, MergeRange? merge)
    {
        var own = style.Borders;
        return new CellBorders(
            Get(0, -1, own.Left, b => b.Right), Get(-1, 0, own.Top, b => b.Bottom), Get(0, 1, own.Right, b => b.Left), Get(1, 0, own.Bottom, b => b.Top),
            own.Falling, own.Rising);

        // 隣り合うセルの間の線は、どちらのセルに付いていても見た目は同じになる
        BorderLine Get(int dr, int dc, BorderLine line, Func<CellBorders, BorderLine> getOpposite)
        {
            var (r, c) = (row + dr, column + dc);
            if (merge is { } m && r >= m.Top && r <= m.Bottom && c >= m.Left && c <= m.Right) return default; // 結合セルの内側の線は見えない
            return r < 0 || c < 0 ? line : BorderLine.Choose(line, getOpposite(book.GetStyle(sheet.GetStyle(r, c)).Borders));
        }
    }

    // ---- 比較 ----

    /// <summary>違いのある項目を返す。値がないセルの文字の色など、画面に出ない違いは含めない。</summary>
    public static IEnumerable<FormatItem> Compare(CellFormat left, CellFormat right)
    {
        var (l, r) = (left.Style, right.Style);
        var hasText = left.Kind != CellKind.Empty && right.Kind != CellKind.Empty;
        if (hasText)
        {
            if (left.Kind == CellKind.Number && right.Kind == CellKind.Number && l.FormatCode != r.FormatCode) yield return FormatItem.NumberFormat;
            if (left.Runs.Count > 0 || right.Runs.Count > 0)
            {
                if (!left.Runs.SequenceEqual(right.Runs)) yield return FormatItem.PartialFont;
            }
            else
            {
                if (left.Font.Name != right.Font.Name) yield return FormatItem.FontName;
                if (left.Font.Size != right.Font.Size) yield return FormatItem.FontSize;
                if (left.Font.Bold != right.Font.Bold) yield return FormatItem.Bold;
                if (left.Font.Italic != right.Font.Italic) yield return FormatItem.Italic;
                if (left.Font.Underline != right.Font.Underline) yield return FormatItem.Underline;
                if (left.Font.Strike != right.Font.Strike) yield return FormatItem.Strike;
                if (left.Font.Color != right.Font.Color) yield return FormatItem.FontColor;
            }
        }

        var isCovered = left.IsCovered || right.IsCovered;
        if (!isCovered && l.Fill != r.Fill) yield return FormatItem.Fill;
        if (left.Borders.Top != right.Borders.Top) yield return FormatItem.TopBorder;
        if (left.Borders.Bottom != right.Borders.Bottom) yield return FormatItem.BottomBorder;
        if (left.Borders.Left != right.Borders.Left) yield return FormatItem.LeftBorder;
        if (left.Borders.Right != right.Borders.Right) yield return FormatItem.RightBorder;
        if (!isCovered && (left.Borders.Falling != right.Borders.Falling || left.Borders.Rising != right.Borders.Rising)) yield return FormatItem.DiagonalBorder;

        if (!hasText) yield break;
        if (l.Alignment != r.Alignment) yield return FormatItem.HorizontalAlignment;
        if (l.VerticalPosition != r.VerticalPosition) yield return FormatItem.VerticalAlignment;
        if (l.WrapText != r.WrapText) yield return FormatItem.WrapText;
        if (l.Indent != r.Indent) yield return FormatItem.Indent;
        if (l.Rotation != r.Rotation) yield return FormatItem.Rotation;
        if (l.ShrinkToFit != r.ShrinkToFit) yield return FormatItem.ShrinkToFit;
    }
}
