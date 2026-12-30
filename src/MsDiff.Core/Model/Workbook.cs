namespace MsDiff.Core.Model;

/// <summary>列の順に並べて持ち、列番号で探せるもの。</summary>
public interface IColumnItem
{
    int Column { get; }
}

/// <summary>値がなく、書式だけがあるセル。</summary>
/// <param name="Style">書式の番号。</param>
public readonly record struct BlankCell(int Column, int Style) : IColumnItem;

/// <summary>結合セルの範囲。行と列は0から数え、終わりを含む。</summary>
public readonly record struct MergeRange(int Top, int Left, int Bottom, int Right);

/// <summary>シートの1行。</summary>
public sealed class SheetRow(Cell[] cells, double? height, bool hidden)
{
    public static SheetRow Empty { get; } = new([], null, false);

    /// <summary>空でないセル。列番号の順に並ぶ。</summary>
    public Cell[] Cells { get; } = cells;

    /// <summary>行の高さ（ポイント）。指定がなければnull。</summary>
    public double? Height { get; } = height;

    public bool Hidden { get; } = hidden;

    /// <summary>数式のあるセル。列番号の順に並ぶ。計算結果が空のものも含む。</summary>
    public CellFormula[] Formulas { get; init; } = [];

    /// <summary>値がなく、書式だけがあるセル。書式を比べるときだけ読む。列番号の順に並ぶ。</summary>
    public BlankCell[] Blanks { get; init; } = [];

    /// <summary>行全体に付いた書式の番号。なければ-1。</summary>
    public int Style { get; init; } = -1;

    /// <summary>指定した列のセルを返す。なければ空のセルを返す。</summary>
    public Cell GetCell(int column) => Find(Cells, column) is >= 0 and var i ? Cells[i] : new Cell(column, CellKind.Empty, 0, null, 0);

    /// <summary>指定した列の数式を返す。なければnull。</summary>
    public CellFormula? GetFormula(int column) => Find(Formulas, column) is >= 0 and var i ? Formulas[i] : null;

    /// <summary>セルに付いた書式の番号を返す。セルに付いていなければnull。</summary>
    public int? GetCellStyle(int column) =>
        Find(Cells, column) is >= 0 and var i ? Cells[i].Style : Find(Blanks, column) is >= 0 and var j ? Blanks[j].Style : null;

    private static int Find<T>(T[] items, int column) where T : struct, IColumnItem
    {
        int low = 0, high = items.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            var found = items[middle].Column;
            if (found == column) return middle;
            if (found < column) low = middle + 1;
            else high = middle - 1;
        }

        return -1;
    }
}

/// <summary>列の幅と非表示の情報。</summary>
/// <param name="Width">幅（標準フォントの数字の文字数）。</param>
/// <param name="Style">列全体に付いた書式の番号。</param>
public readonly record struct SheetColumn(double Width, bool Hidden, int Style = 0);

/// <summary>シート1枚。</summary>
public sealed class Sheet
{
    private readonly SheetRow?[] _rows;
    private readonly Dictionary<int, SheetColumn> _columns;
    private readonly Lazy<List<MergeRange>?[]> _mergesByRow;

    public Sheet(string name, bool hidden, SheetRow?[] rows, int columnCount, IReadOnlyList<MergeRange> merges,
        Dictionary<int, SheetColumn> columns, double? defaultColumnWidth, double defaultRowHeight)
    {
        Name = name;
        Hidden = hidden;
        _rows = rows;
        ColumnCount = columnCount;
        Merges = merges;
        _columns = columns;
        DefaultColumnWidth = defaultColumnWidth;
        DefaultRowHeight = defaultRowHeight;
        _mergesByRow = new Lazy<List<MergeRange>?[]>(GroupMerges);
    }

    private Sheet(Sheet source, IReadOnlyList<SheetShape> shapes)
        : this(source.Name, source.Hidden, source._rows, source.ColumnCount, source.Merges, source._columns, source.DefaultColumnWidth, source.DefaultRowHeight) => Shapes = shapes;

    /// <summary>図形を加えたシートを作る。</summary>
    public Sheet WithShapes(IReadOnlyList<SheetShape> shapes) => new(this, shapes);

    public string Name { get; }
    public bool Hidden { get; }

    /// <summary>値か結合セル（書式を比べるときは、見える書式も）のある、最後の行までの行数。</summary>
    public int RowCount => _rows.Length;

    /// <summary>値か結合セル（書式を比べるときは、見える書式も）のある、最後の列までの列数。</summary>
    public int ColumnCount { get; }

    public IReadOnlyList<MergeRange> Merges { get; }

    /// <summary>列幅の標準値（文字数）。ファイルに指定がなければnull。</summary>
    public double? DefaultColumnWidth { get; }

    /// <summary>行の高さの標準値（ポイント）。</summary>
    public double DefaultRowHeight { get; }

    /// <summary>文字のある図形。ファイルに書かれた順（重なりの下から上）に並ぶ。</summary>
    public IReadOnlyList<SheetShape> Shapes { get; } = [];

    /// <summary>行を返す。<see cref="RowCount"/> より後ろでは、空の行を返す。</summary>
    public SheetRow GetRow(int index) => index < _rows.Length && _rows[index] is { } row ? row : SheetRow.Empty;

    /// <summary>列の設定を返す。指定がなければnull。</summary>
    public SheetColumn? GetColumn(int index) => _columns.TryGetValue(index, out var column) ? column : null;

    /// <summary>列の幅（標準フォントの数字の文字数）。非表示の列も、標準の幅とする。</summary>
    /// <param name="digitWidth">標準フォントの数字1文字の幅（ピクセル）。</param>
    public double GetColumnWidth(int index, int digitWidth) =>
        GetColumn(index)?.Width is > 0 and var width ? width
        : DefaultColumnWidth is > 0 and var standard ? standard
        : Math.Ceiling((8 * digitWidth + 5) / 8.0) * 8 / digitWidth; // 指定がないときの、Excelの標準の幅

    /// <summary>セルに効いている書式の番号。セル、行、列の順に優先する。</summary>
    public int GetStyle(int row, int column)
    {
        var source = GetRow(row);
        return source.GetCellStyle(column) ?? (source.Style >= 0 ? source.Style : GetColumn(column)?.Style ?? 0);
    }

    /// <summary>セルを含む結合セル。なければnull。</summary>
    public MergeRange? FindMerge(int row, int column)
    {
        if (Merges.Count == 0 || row < 0 || row >= RowCount || _mergesByRow.Value[row] is not { } merges) return null;
        foreach (var merge in merges)
        {
            if (column >= merge.Left && column <= merge.Right) return merge;
        }

        return null;
    }

    private List<MergeRange>?[] GroupMerges()
    {
        var result = new List<MergeRange>?[RowCount];
        foreach (var merge in Merges)
        {
            for (var row = merge.Top; row <= Math.Min(merge.Bottom, RowCount - 1); row++) (result[row] ??= []).Add(merge);
        }

        return result;
    }
}

/// <summary>比べられなかった内容の種類。</summary>
public enum NoteKind
{
    /// <summary>計算結果が保存されていない数式。数式の文字で比べる。</summary>
    FormulaWithoutValue,

    /// <summary>壊れていて読めなかったシート。</summary>
    UnreadableSheet,

    /// <summary>グラフだけのシートなど、表ではないもの。</summary>
    UnsupportedSheet,

    /// <summary>画像・グラフ・SmartArtのあるシート。その中身は比べていない。</summary>
    Drawing,

    /// <summary>メモやコメントのあるシート。その中身は比べていない。</summary>
    Comment,

    /// <summary>値から離れた場所に、書式だけのセルがあるシート。その書式は比べていない。</summary>
    FarFormat,

    /// <summary>旧形式（.xls）のファイル。値だけを比べている。</summary>
    LegacyFormat,

    /// <summary>文書の中の画像・グラフなど。その中身は比べていない。</summary>
    Picture,

    /// <summary>壊れていて読めなかった、ヘッダーや脚注などの部分。</summary>
    UnreadablePart,
}

/// <summary>比べられなかった内容についての注意書き。</summary>
/// <param name="Sheet">シートや部分の名前。文書全体のことなら空。</param>
/// <param name="Count">件数。</param>
public sealed record ReadNote(NoteKind Kind, string Sheet, int Count = 1);

/// <summary>Excelファイル1つ。</summary>
/// <param name="UsesDate1904">日付を1904年から数えるファイルか。</param>
/// <param name="DigitWidth">標準フォントの数字1文字の幅（96dpiのピクセル）。列幅の計算に使う。</param>
/// <param name="Notes">比べられなかった内容。</param>
public sealed record Workbook(IReadOnlyList<Sheet> Sheets, IReadOnlyList<CellStyle> Styles, bool UsesDate1904,
    int DigitWidth, IReadOnlyList<ReadNote> Notes)
{
    private static readonly Dictionary<string, TextRun[]> NoRuns = [];

    /// <summary>数式、書式、図形も読めたか。旧形式（.xls）では、値しか読めない。</summary>
    public bool HasDetails { get; init; } = true;

    /// <summary>
    /// 文字の一部だけに書式が付いた文字列。文字列の実体（参照）で引く。
    /// 同じ文字でも書式の付き方が違うことがあるため、中身ではなく実体で見分ける。
    /// </summary>
    public IReadOnlyDictionary<string, TextRun[]> TextRuns { get; init; } = NoRuns;

    public CellStyle GetStyle(int index) => (uint)index < (uint)Styles.Count ? Styles[index] : CellStyle.Default;
}
