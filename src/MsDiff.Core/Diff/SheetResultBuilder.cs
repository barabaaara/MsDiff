using System.Collections.Concurrent;
using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>揃えた行の中で、値、数式、書式の違うセルと、違う図形を調べ、シートの比較結果を作る。</summary>
/// <param name="formulas">数式を比べないときはnull。</param>
/// <param name="formats">書式を比べないときはnull。</param>
internal sealed class SheetResultBuilder(CompareOptions options, FormulaComparer? formulas, FormatComparer? formats, bool comparesShapes, CancellationToken cancel)
{
    private readonly CellComparer _comparer = new(options);

    /// <summary>片側にしかないシートの結果。差分は、全体で1件とする。</summary>
    public SheetComparison CreateOneSided(string name, Sheet? left, Sheet? right)
    {
        var sheet = left ?? right ?? throw new ArgumentException("左右のどちらかのシートが必要");
        var kind = left is null ? ChangeKind.Added : ChangeKind.Deleted;
        AlignedItem Create(int i) => left is null ? new AlignedItem(-1, i, kind) : new AlignedItem(i, -1, kind);

        // 列は両側にあるものとして扱い、行だけを追加・削除にする
        var shapes = comparesShapes ? sheet.Shapes : [];
        var rows = Enumerable.Range(0, Math.Max(sheet.RowCount, CountRows(shapes))).Select(Create).ToArray();
        var columns = Enumerable.Range(0, Math.Max(sheet.ColumnCount, CountColumns(shapes))).Select(i => new AlignedItem(i, i, ChangeKind.Same)).ToArray();
        return new SheetComparison(name, left, right, rows, columns, [new Difference(kind, 0, rows.Length, 0, 0)], new bool[columns.Length], false)
        {
            Shapes = [.. shapes.Select(s => left is null ? new ShapeComparison(null, s, kind) : new ShapeComparison(s, null, kind))],
        };
    }

    public SheetComparison Build(string name, SheetAlignment alignment)
    {
        var (left, right) = (alignment.Left, alignment.Right);
        var changes = new CellChangeFinder(alignment, _comparer, formulas, formats);
        var rowChanges = FindRowChanges(alignment.Rows, changes);

        // 値のある範囲の外に図形があれば、そこまで空の行と列を足す
        var (leftShapes, rightShapes) = comparesShapes ? (left.Shapes, right.Shapes) : ([], []);
        var rows = Extend(rowChanges.Rows, left.RowCount, right.RowCount, Math.Max(CountRows(leftShapes) - left.RowCount, CountRows(rightShapes) - right.RowCount));
        var columns = Extend(alignment.Columns.Items, left.ColumnCount, right.ColumnCount, Math.Max(CountColumns(leftShapes) - left.ColumnCount, CountColumns(rightShapes) - right.ColumnCount));
        var changedColumns = rowChanges.ChangedColumns;
        Array.Resize(ref changedColumns, columns.Length);

        var differences = AlignmentBuilder.CreateDifferences(rows, row => rowChanges.FirstColumns[row], formats is null ? null : row => rowChanges.Groups[row]);
        var shapes = CompareShapes(leftShapes, rightShapes);
        if (shapes.Any(s => s.Kind != ChangeKind.Same)) differences = AddShapes(differences, shapes, rows, columns, changedColumns);
        return new SheetComparison(name, left, right, rows, columns, [.. CreateColumnDifferences(columns, rows.Length, changedColumns), .. differences],
            changedColumns, alignment.IsApproximate, changes.Find) { Shapes = shapes };
    }

    private static AlignedItem[] Extend(AlignedItem[] items, int leftCount, int rightCount, int count) =>
        count <= 0 ? items : [.. items, .. Enumerable.Range(0, count).Select(i => new AlignedItem(leftCount + i, rightCount + i, ChangeKind.Same))];

    // ---- 行 ----

    /// <param name="FirstColumns">行ごとの、最も左の違う列。</param>
    /// <param name="Groups">書式だけが違う行で、違う列の並びを表す値。続いた行で同じなら、1件の差分にまとめる。それ以外の行では0。</param>
    private sealed record RowChanges(AlignedItem[] Rows, int[] FirstColumns, ulong[] Groups, bool[] ChangedColumns);

    private RowChanges FindRowChanges(AlignedItem[] source, CellChangeFinder finder)
    {
        const int chunkSize = 1024;
        var result = new RowChanges([.. source], new int[source.Length], formats is null ? [] : new ulong[source.Length], new bool[finder.ColumnCount]);
        if (source.Length == 0) return result;

        // どの行も別々に調べられるので、大きな表では手分けする
        var ranges = Partitioner.Create(0, source.Length, chunkSize);
        Parallel.ForEach(ranges, new ParallelOptions { CancellationToken = cancel }, () => new CellChanges[finder.ColumnCount], (range, _, buffer) =>
        {
            for (var row = range.Item1; row < range.Item2; row++)
            {
                if (source[row] is not { Left: >= 0, Right: >= 0 } item || (item.Kind == ChangeKind.Same && !finder.HasMoreThanValues(item))) continue;
                Array.Clear(buffer);
                finder.Find(item, buffer);
                Record(result, row, item, buffer);
            }

            return buffer;
        }, _ => { });
        return result;
    }

    private static void Record(RowChanges result, int row, AlignedItem item, ReadOnlySpan<CellChanges> changes)
    {
        var first = changes.IndexOfAnyExcept(CellChanges.None);
        result.Rows[row] = item with { Kind = first < 0 ? ChangeKind.Same : ChangeKind.Modified };
        result.FirstColumns[row] = first;
        if (first < 0) return;

        ulong group = 1;
        for (var column = first; column < changes.Length; column++)
        {
            if (changes[column] == CellChanges.None) continue;
            result.ChangedColumns[column] = true;
            group = changes[column] == CellChanges.Format && group != 0 ? CellComparer.Mix(group + (ulong)column) | 1 : 0;
        }

        if (result.Groups.Length > 0) result.Groups[row] = group;
    }

    private static IEnumerable<Difference> CreateColumnDifferences(AlignedItem[] columns, int rowCount, bool[] changedColumns)
    {
        for (var start = 0; start < columns.Length;)
        {
            var kind = columns[start].Kind;
            var end = start + 1;
            while (end < columns.Length && columns[end].Kind == kind) end++;
            if (kind != ChangeKind.Same)
            {
                Array.Fill(changedColumns, true, start, end - start);
                yield return new Difference(kind, 0, rowCount, start, end - start);
            }

            start = end;
        }
    }

    // ---- 図形 ----

    private static int CountRows(IReadOnlyList<SheetShape> shapes) => shapes.Count == 0 ? 0 : shapes.Max(s => s.BottomRight.Row) + 1;

    private static int CountColumns(IReadOnlyList<SheetShape> shapes) => shapes.Count == 0 ? 0 : shapes.Max(s => s.BottomRight.Column) + 1;

    /// <summary>図形の文字を比べる。位置、大きさ、色だけの違いは見ない。</summary>
    private List<ShapeComparison> CompareShapes(IReadOnlyList<SheetShape> left, IReadOnlyList<SheetShape> right)
    {
        if (left.Count == 0 && right.Count == 0) return [];
        ShapeKey GetKey(SheetShape shape) => new(shape.Name, shape.Text, _comparer.GetHash(shape.Text));

        var leftOfRight = ShapeMatcher.Match([.. left.Select(GetKey)], [.. right.Select(GetKey)], _comparer);
        var result = right.Select((shape, i) => leftOfRight[i] < 0 ? new ShapeComparison(null, shape, ChangeKind.Added)
            : new ShapeComparison(left[leftOfRight[i]], shape, _comparer.AreEqual(left[leftOfRight[i]].Text, shape.Text) ? ChangeKind.Same : ChangeKind.Modified)).ToList();
        result.AddRange(Enumerable.Range(0, left.Count).Except(leftOfRight).Select(i => new ShapeComparison(left[i], null, ChangeKind.Deleted)));
        return result;
    }

    /// <summary>図形の差分を、上から順に移動できるように、セルの差分の間に入れる。</summary>
    private static List<Difference> AddShapes(List<Difference> differences, List<ShapeComparison> shapes, AlignedItem[] rows, AlignedItem[] columns, bool[] changedColumns)
    {
        for (var i = 0; i < shapes.Count; i++)
        {
            if (shapes[i].Kind == ChangeKind.Same) continue;
            var side = shapes[i].Right is null ? Side.Left : Side.Right;
            var shape = shapes[i].GetShape(side)!;
            var (top, bottom) = (Find(rows, shape.TopLeft.Row), Find(rows, shape.BottomRight.Row));
            var (first, last) = (Find(columns, shape.TopLeft.Column), Find(columns, shape.BottomRight.Column));
            differences.Add(new Difference(shapes[i].Kind, top, bottom - top + 1, first, 0, i));
            Array.Fill(changedColumns, true, first, last - first + 1);

            int Find(AlignedItem[] items, int index) => Array.FindIndex(items, item => item.GetIndex(side) == index);
        }

        return [.. differences.OrderBy(d => d.StartRow)]; // 同じ行では、セルの差分が先になる
    }
}

/// <summary>揃えた1行の中で、違いのあるセルを調べる。</summary>
internal sealed class CellChangeFinder(SheetAlignment alignment, CellComparer comparer, FormulaComparer? formulas, FormatComparer? formats)
{
    private readonly Sheet _left = alignment.Left;
    private readonly Sheet _right = alignment.Right;
    private readonly AlignedItem[] _columns = alignment.Columns.Items;
    private readonly int[] _leftLookup = alignment.Columns.CreateLookup(Side.Left, alignment.Left.ColumnCount);
    private readonly int[] _rightLookup = alignment.Columns.CreateLookup(Side.Right, alignment.Right.ColumnCount);
    private readonly SheetMap? _map = formulas is null ? null : new SheetMap(alignment);

    public int ColumnCount => _columns.Length;

    /// <summary>値のほかに、比べるものがある行か。</summary>
    public bool HasMoreThanValues(AlignedItem row) =>
        formats is not null || (formulas is not null && (_left.GetRow(row.Left).Formulas.Length > 0 || _right.GetRow(row.Right).Formulas.Length > 0));

    public CellChange[] Find(AlignedItem row)
    {
        var changes = new CellChanges[ColumnCount];
        Find(row, changes);
        return [.. changes.Select((kinds, column) => new CellChange(column, kinds)).Where(c => c.Kinds != CellChanges.None)];
    }

    /// <param name="changes">結果を入れる場所。揃えた列の数だけ必要で、中は空にしておく。</param>
    public void Find(AlignedItem row, Span<CellChanges> changes)
    {
        CompareValues(_left.GetRow(row.Left).Cells, _right.GetRow(row.Right).Cells, changes);
        if (formulas is not null) CompareFormulas(formulas, row, changes);
        if (formats is not null) CompareFormats(formats, row, changes);
    }

    private void CompareValues(Cell[] left, Cell[] right, Span<CellChanges> changes)
    {
        int i = 0, j = 0;
        while (i < left.Length || j < right.Length)
        {
            var l = i < left.Length ? _leftLookup[left[i].Column] : int.MaxValue;
            var r = j < right.Length ? _rightLookup[right[j].Column] : int.MaxValue;
            if (l != r) Mark(Math.Min(l, r), CellChanges.Value, changes);
            else if (!comparer.AreEqual(left[i], right[j])) changes[l] = CellChanges.Value;
            if (l <= r) i++;
            if (r <= l) j++;
        }
    }

    /// <summary>片側だけにあるものを記録する。片側にしかない列は、列の追加・削除として示すので除く。</summary>
    private void Mark(int column, CellChanges kind, Span<CellChanges> changes)
    {
        if (_columns[column].Kind == ChangeKind.Same) changes[column] |= kind;
    }

    private void CompareFormulas(FormulaComparer formulas, AlignedItem row, Span<CellChanges> changes)
    {
        var (left, right) = (_left.GetRow(row.Left).Formulas, _right.GetRow(row.Right).Formulas);
        int i = 0, j = 0;
        while (i < left.Length || j < right.Length)
        {
            // 計算結果が空の数式は、表の範囲の外にあることがある
            var l = i < left.Length ? GetColumn(_leftLookup, left[i].Column) : int.MaxValue;
            var r = j < right.Length ? GetColumn(_rightLookup, right[j].Column) : int.MaxValue;
            if (l == int.MaxValue && r == int.MaxValue) return;
            if (l != r) Mark(Math.Min(l, r), CellChanges.Formula, changes);
            else if (!formulas.AreEqual(left[i], row.Left, right[j], row.Right, _map!)) changes[l] |= CellChanges.Formula;
            else if (changes[l] == CellChanges.Value && IsUncalculated(_left, row.Left, left[i].Column) && IsUncalculated(_right, row.Right, right[j].Column))
                changes[l] = CellChanges.None; // 値の代わりに出している数式の、番地がずれただけの違い
            if (l <= r) i++;
            if (r <= l) j++;
        }

        static int GetColumn(int[] lookup, int column) => column < lookup.Length ? lookup[column] : int.MaxValue;

        static bool IsUncalculated(Sheet sheet, int row, int column) => sheet.GetRow(row).GetCell(column) is { Kind: CellKind.Text } cell && cell.Text.StartsWith('=');
    }

    private void CompareFormats(FormatComparer formats, AlignedItem row, Span<CellChanges> changes)
    {
        var left = new StyledRow(_left, row.Left);
        var right = new StyledRow(_right, row.Right);
        for (var column = 0; column < _columns.Length; column++)
        {
            if (_columns[column] is not { Left: >= 0, Right: >= 0 } item) continue;
            if (!formats.AreEqual(_left, row.Left, left.MoveTo(item.Left), _right, row.Right, right.MoveTo(item.Right))) changes[column] |= CellChanges.Format;
        }
    }

    /// <summary>1行のセルを、左から順に書式付きで取り出す。</summary>
    private ref struct StyledRow(Sheet sheet, int index)
    {
        private readonly SheetRow _row = sheet.GetRow(index);
        private int _cell;
        private int _blank;

        /// <param name="column">前に取り出した列より右の列。</param>
        public Cell MoveTo(int column)
        {
            var (cells, blanks) = (_row.Cells, _row.Blanks);
            while (_cell < cells.Length && cells[_cell].Column < column) _cell++;
            if (_cell < cells.Length && cells[_cell].Column == column) return cells[_cell];
            while (_blank < blanks.Length && blanks[_blank].Column < column) _blank++;
            var style = _blank < blanks.Length && blanks[_blank].Column == column ? blanks[_blank].Style
                : _row.Style >= 0 ? _row.Style : sheet.GetColumn(column)?.Style ?? 0;
            return new Cell(column, CellKind.Empty, 0, null, style);
        }
    }
}
