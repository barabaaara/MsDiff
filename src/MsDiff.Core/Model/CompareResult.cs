namespace MsDiff.Core.Model;

/// <summary>比べた結果の種類。左を元、右を新しいものとして見る。</summary>
public enum ChangeKind : byte
{
    Same,
    Modified,

    /// <summary>右だけにある。</summary>
    Added,

    /// <summary>左だけにある。</summary>
    Deleted,
}

/// <summary>左右を揃えて並べたときの1行（または1列）。片側にない場合、その番号は-1。</summary>
public readonly record struct AlignedItem(int Left, int Right, ChangeKind Kind)
{
    public int GetIndex(Side side) => side == Side.Left ? Left : Right;
}

public enum Side
{
    Left,
    Right,
}

/// <summary>差分1件。行の範囲は、揃えて並べたときの番号で表す。</summary>
/// <param name="StartRow">最初の行。列の差分では0。</param>
/// <param name="RowCount">行数。列の差分では全体の行数。</param>
/// <param name="StartColumn">最も左の違う列。</param>
/// <param name="ColumnCount">列の差分のときの列数。行の差分では0。</param>
/// <param name="Shape">図形の差分のときの、<see cref="SheetComparison.Shapes"/> の番号。それ以外では-1。</param>
public readonly record struct Difference(ChangeKind Kind, int StartRow, int RowCount, int StartColumn, int ColumnCount, int Shape = -1)
{
    /// <summary>列全体の追加・削除か。</summary>
    public bool IsColumn => ColumnCount > 0;

    /// <summary>シートの上に置かれた図形の差分か。セルの差分と同じ行に重なることがある。</summary>
    public bool IsShape => Shape >= 0;
}

/// <summary>セルの、違っている内容。</summary>
[Flags]
public enum CellChanges : byte
{
    None = 0,
    Value = 1,
    Formula = 2,
    Format = 4,
}

/// <summary>違いのあるセル。</summary>
/// <param name="Column">揃えた列の番号。</param>
public readonly record struct CellChange(int Column, CellChanges Kinds);

/// <summary>図形1組の比較結果。片側にしかない図形では、反対側がnullになる。</summary>
/// <param name="Kind">両方にあればSameかModified。</param>
public sealed record ShapeComparison(SheetShape? Left, SheetShape? Right, ChangeKind Kind)
{
    public SheetShape? GetShape(Side side) => side == Side.Left ? Left : Right;
}

/// <summary>「次の差分」などで移動できる、比較結果のまとまり。シート1組、または文書全体。</summary>
public interface IComparedSection
{
    /// <summary>左右を揃えた行や段落の並び。</summary>
    AlignedItem[] Rows { get; }

    Difference[] Differences { get; }

    /// <summary>違いが多く、対応付けが大まかになっているか。</summary>
    bool IsApproximate { get; }
}

/// <summary>シート1組の比較結果。片側にしかないシートでは、反対側がnullになる。</summary>
public sealed class SheetComparison(string name, Sheet? left, Sheet? right, AlignedItem[] rows, AlignedItem[] columns,
    Difference[] differences, bool[] changedColumns, bool isApproximate, Func<AlignedItem, CellChange[]>? findChanges = null) : IComparedSection
{
    public string Name { get; } = name;
    public Sheet? Left { get; } = left;
    public Sheet? Right { get; } = right;

    public AlignedItem[] Rows { get; } = rows;

    /// <summary>左右を揃えた列の並び。</summary>
    public AlignedItem[] Columns { get; } = columns;

    public Difference[] Differences { get; } = differences;

    /// <summary>揃えた列ごとに、違うセルが1つでもあるか。横スクロールバーの印に使う。</summary>
    public bool[] ChangedColumns { get; } = changedColumns;

    public bool IsApproximate { get; } = isApproximate;

    /// <summary>図形の比較結果。右のファイルの重なりの順（下から上）に並ぶ。</summary>
    public IReadOnlyList<ShapeComparison> Shapes { get; init; } = [];

    /// <summary>変更された行の中の、違いのあるセル。左から順に並ぶ。表示するときに計算する。</summary>
    public CellChange[] FindChanges(int row) =>
        Rows[row].Kind == ChangeKind.Modified && findChanges is not null ? findChanges(Rows[row]) : [];

    /// <summary>シート自体の状態。両方にあればSameかModified。</summary>
    public ChangeKind Kind =>
        Left is null ? ChangeKind.Added
        : Right is null ? ChangeKind.Deleted
        : Differences.Length > 0 ? ChangeKind.Modified
        : ChangeKind.Same;

    public Sheet? GetSheet(Side side) => side == Side.Left ? Left : Right;
}

/// <summary>ファイル2つの比較結果。</summary>
/// <param name="LeftNotes">左のファイルで、比べられなかった内容。</param>
public abstract record FileComparison(IReadOnlyList<ReadNote> LeftNotes, IReadOnlyList<ReadNote> RightNotes)
{
    public abstract int DifferenceCount { get; }
}

/// <summary>Excelファイル2つの比較結果。</summary>
public sealed record WorkbookComparison(Workbook Left, Workbook Right, IReadOnlyList<SheetComparison> Sheets) : FileComparison(Left.Notes, Right.Notes)
{
    /// <summary>書式も比べたか。</summary>
    public bool ComparesFormats { get; init; }

    public Workbook GetWorkbook(Side side) => side == Side.Left ? Left : Right;

    public override int DifferenceCount => Sheets.Sum(s => s.Differences.Length);
}

/// <summary>組になった2つの項目の、セルの対応。表の列が増減すると、左右でセルの数が違うことがある。段落はセル1つとして扱う。</summary>
/// <param name="pairs">対応するセルの番号と、同じ内容か。左から順に並ぶ。</param>
public sealed class CellMatch(IReadOnlyList<(int Left, int Right, bool IsSame)> pairs, int leftCount, int rightCount)
{
    /// <summary>反対側と違うか、反対側に対応するもののないセル。</summary>
    public int[] GetChanged(Side side)
    {
        var same = pairs.Where(p => p.IsSame).Select(p => side == Side.Left ? p.Left : p.Right);
        return [.. Enumerable.Range(0, side == Side.Left ? leftCount : rightCount).Except(same)];
    }

    /// <summary>反対側の対応するセルの番号。なければ-1。</summary>
    public int GetPartner(Side side, int cell)
    {
        foreach (var (left, right, _) in pairs)
        {
            if ((side == Side.Left ? left : right) == cell) return side == Side.Left ? right : left;
        }

        return -1;
    }
}

/// <summary>スライド1組の比較結果。片側にしかないスライドでは、反対側がnullになる。</summary>
/// <param name="FirstRow">揃えた並びの中での、最初の行。</param>
/// <param name="Kind">両方にあればSameかModified。</param>
public sealed record SlideComparison(Slide? Left, Slide? Right, int FirstRow, int RowCount, ChangeKind Kind);

/// <summary>WordまたはPowerPointのファイル2つの比較結果。</summary>
/// <param name="FindMatch">組になった項目の、セルの対応を求める処理。表示するときに計算する。</param>
public sealed record DocumentComparison(Document Left, Document Right, AlignedItem[] Rows, Difference[] Differences, bool IsApproximate,
    Func<AlignedItem, CellMatch> FindMatch) : FileComparison(Left.Notes, Right.Notes), IComparedSection
{
    /// <summary>スライドの一覧。Wordでは空。</summary>
    public IReadOnlyList<SlideComparison> Slides { get; init; } = [];

    public override int DifferenceCount => Differences.Length;

    /// <summary>揃えた並びの番号から項目を返す。片側にない場合はnull。</summary>
    public DocItem? GetItem(Side side, int row)
    {
        var index = Rows[row].GetIndex(side);
        return index < 0 ? null : (side == Side.Left ? Left : Right).Items[index];
    }

    /// <summary>セルの対応を返す。片側にしかない項目ではnull。</summary>
    public CellMatch? MatchCells(int row) => Rows[row] is { Left: >= 0, Right: >= 0 } item ? FindMatch(item) : null;

    /// <summary>差分を代表するセル。詳細欄に、最初に出すもの。</summary>
    public (Side Side, int Cell) GetTarget(Difference difference)
    {
        if (difference.Kind != ChangeKind.Modified) return (difference.Kind == ChangeKind.Deleted ? Side.Left : Side.Right, 0);
        var match = MatchCells(difference.StartRow)!;
        return match.GetChanged(Side.Right) is [var added, ..] ? (Side.Right, added)
            : match.GetChanged(Side.Left) is [var deleted, ..] ? (Side.Left, deleted)
            : (Side.Right, 0);
    }
}
