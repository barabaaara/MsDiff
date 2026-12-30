using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>結合セルの範囲を、左右を揃えた行と列の番号で表したもの。終わりを含む。</summary>
public readonly record struct MergeBox(int Top, int Left, int Bottom, int Right);

/// <summary>図形の位置。表の左上からの距離で表す。</summary>
/// <param name="Index"><see cref="SheetComparison.Shapes"/> の番号。</param>
public readonly record struct ShapeBox(int Index, Box Box);

/// <summary>左右を揃えた表の、行と列の位置を計算する。左右で大きさが違うときは、大きいほうに合わせる。</summary>
public sealed class GridLayout
{
    private readonly double[] _rowTops;
    private readonly double[] _columnLefts;
    private readonly MergeBox[] _leftMerges;
    private readonly MergeBox[] _rightMerges;
    private readonly ShapeBox[] _leftShapes;
    private readonly ShapeBox[] _rightShapes;

    /// <param name="zoom">拡大率。1で等倍。</param>
    /// <param name="pixelsPerDip">画面の拡大率。線がぼやけないように、位置を画面のピクセルに合わせるために使う。</param>
    public GridLayout(WorkbookComparison book, SheetComparison sheet, double zoom, double pixelsPerDip)
    {
        Zoom = zoom;
        FontSize = 13 * zoom;

        double Snap(double value) => Math.Max(1, Math.Round(value * zoom * pixelsPerDip)) / pixelsPerDip;

        _rowTops = Accumulate(sheet.Rows, item => Snap(Math.Max(
            item.Left < 0 ? 0 : GetRowHeight(sheet.Left!, item.Left), item.Right < 0 ? 0 : GetRowHeight(sheet.Right!, item.Right))));
        _columnLefts = Accumulate(sheet.Columns, item => Snap(Math.Max(
            GetColumnWidth(sheet.Left, item.Left, book.Left.DigitWidth), GetColumnWidth(sheet.Right, item.Right, book.Right.DigitWidth))));

        _leftMerges = CreateMerges(sheet, Side.Left);
        _rightMerges = CreateMerges(sheet, Side.Right);
        _leftShapes = CreateShapes(sheet, Side.Left, pixelsPerDip);
        _rightShapes = CreateShapes(sheet, Side.Right, pixelsPerDip);

        var digits = Math.Max(2, sheet.Rows.Length.ToString().Length);
        HeaderWidth = Snap(digits * 8 + 14);
        HeaderHeight = Snap(22);
        LineStep = Snap(20);
    }

    public double Zoom { get; }
    public double FontSize { get; }

    /// <summary>行番号の欄の幅。</summary>
    public double HeaderWidth { get; }

    /// <summary>列記号の欄の高さ。</summary>
    public double HeaderHeight { get; }

    /// <summary>矢印キーで動く量。</summary>
    public double LineStep { get; }

    public int RowCount => _rowTops.Length - 1;
    public int ColumnCount => _columnLefts.Length - 1;
    public double ContentWidth => _columnLefts[^1];
    public double ContentHeight => _rowTops[^1];

    public double GetRowTop(int row) => _rowTops[row];
    public double GetColumnLeft(int column) => _columnLefts[column];
    public MergeBox[] GetMerges(Side side) => side == Side.Left ? _leftMerges : _rightMerges;

    /// <summary>図形の位置。重なりの下から上の順に並ぶ。</summary>
    public ShapeBox[] GetShapes(Side side) => side == Side.Left ? _leftShapes : _rightShapes;

    /// <summary>図形の位置を返す。片側にしかない図形では、反対側でも同じ位置を返す。</summary>
    public Box GetShapeBox(Side side, int index)
    {
        var (own, other) = side == Side.Left ? (_leftShapes, _rightShapes) : (_rightShapes, _leftShapes);
        return own.Concat(other).First(s => s.Index == index).Box;
    }

    /// <summary>位置にある行の番号。範囲の外なら、最も近い行。</summary>
    public int FindRow(double y) => Find(_rowTops, y);

    public int FindColumn(double x) => Find(_columnLefts, x);

    private static int Find(double[] starts, double position)
    {
        var index = Array.BinarySearch(starts, position);
        if (index < 0) index = ~index - 1;
        return Math.Clamp(index, 0, Math.Max(0, starts.Length - 2));
    }

    private static double[] Accumulate(AlignedItem[] items, Func<AlignedItem, double> getSize)
    {
        var starts = new double[items.Length + 1];
        for (var i = 0; i < items.Length; i++) starts[i + 1] = starts[i] + getSize(items[i]);
        return starts;
    }

    /// <summary>行の高さ（ピクセル）。非表示の行も標準の高さで見せる。</summary>
    private static double GetRowHeight(Sheet sheet, int row)
    {
        var height = sheet.GetRow(row).Height is > 0 and var value ? value : sheet.DefaultRowHeight;
        return Math.Max(height, 12) * 96 / 72;
    }

    /// <summary>列の幅（ピクセル）。非表示の列も標準の幅で見せる。</summary>
    private static double GetColumnWidth(Sheet? sheet, int column, int digitWidth)
    {
        return sheet is null || column < 0 ? 0 : sheet.GetColumnWidth(column, digitWidth) * digitWidth;
    }

    private static MergeBox[] CreateMerges(SheetComparison comparison, Side side)
    {
        if (comparison.GetSheet(side) is not { Merges.Count: > 0 } sheet) return [];
        var rows = Invert(comparison.Rows, side, sheet.RowCount);
        var columns = Invert(comparison.Columns, side, sheet.ColumnCount);
        return [.. sheet.Merges.Select(m => new MergeBox(rows[m.Top], columns[m.Left], rows[m.Bottom], columns[m.Right])).OrderBy(m => m.Top)];
    }

    private ShapeBox[] CreateShapes(SheetComparison comparison, Side side, double pixelsPerDip)
    {
        if (comparison.GetSheet(side) is not { } sheet || !comparison.Shapes.Any(s => s.GetShape(side) is not null)) return [];
        var rows = Invert(comparison.Rows, side, comparison.Rows.Length);
        var columns = Invert(comparison.Columns, side, comparison.Columns.Length);
        var order = new Dictionary<SheetShape, int>(ReferenceEqualityComparer.Instance);
        foreach (var (i, shape) in sheet.Shapes.Index()) order[shape] = i;
        return [.. comparison.Shapes.Select((shape, index) => (Shape: shape.GetShape(side), Index: index)).Where(s => s.Shape is not null)
            .OrderBy(s => order[s.Shape!])
            .Select(s => new ShapeBox(s.Index, GetBox(s.Shape!)))];

        Box GetBox(SheetShape shape)
        {
            var (left, top) = GetPosition(shape.TopLeft);
            var (right, bottom) = GetPosition(shape.BottomRight);
            return new Box(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        }

        // 非表示の行と列も標準の大きさで見せるので、ずれはセルの中に収める
        (double X, double Y) GetPosition(SheetPoint point)
        {
            var (row, column) = (rows[point.Row], columns[point.Column]);
            return (Snap(Math.Min(_columnLefts[column] + point.X * Zoom, _columnLefts[column + 1])), Snap(Math.Min(_rowTops[row] + point.Y * Zoom, _rowTops[row + 1])));
        }

        double Snap(double value) => Math.Round(value * pixelsPerDip) / pixelsPerDip;
    }

    /// <summary>シートの番号から、揃えた並びの番号を引く表を作る。</summary>
    private static int[] Invert(AlignedItem[] items, Side side, int count)
    {
        var result = new int[count];
        for (var i = 0; i < items.Length; i++)
        {
            var index = items[i].GetIndex(side);
            if (index >= 0 && index < count) result[index] = i;
        }

        return result;
    }
}
