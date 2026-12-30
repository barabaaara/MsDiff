using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>シート1組の、左の行と列に対応する右の番号。数式の中の番地を、右のファイルでの番地に読み替えるために使う。</summary>
internal sealed class SheetMap(SheetAlignment alignment)
{
    private readonly int[] _rows = Invert(alignment.Rows, alignment.Left.RowCount);
    private readonly int[] _columns = Invert(alignment.Columns.Items, alignment.Left.ColumnCount);
    private readonly int _rightRowCount = alignment.Right.RowCount;
    private readonly int _rightColumnCount = alignment.Right.ColumnCount;

    public string RightName { get; } = alignment.Right.Name;

    public int FindRow(int row, bool isStart, bool isEnd) => Find(_rows, _rightRowCount, row, isStart, isEnd);

    public int FindColumn(int column, bool isStart, bool isEnd) => Find(_columns, _rightColumnCount, column, isStart, isEnd);

    private static int[] Invert(AlignedItem[] items, int count)
    {
        var result = new int[count];
        foreach (var item in items)
        {
            if (item.Left >= 0) result[item.Left] = item.Right;
        }

        return result;
    }

    /// <summary>
    /// 左の番号に対応する右の番号。なければ-1。
    /// 範囲の端の行が削除されたときは、Excelと同じく、範囲の中に残っている端の行に縮める。
    /// </summary>
    private static int Find(int[] map, int rightCount, int index, bool isStart, bool isEnd)
    {
        if (index < 0) return -1;
        if (index >= map.Length) return index - map.Length + rightCount; // 表より後ろは、増減した数だけずれる
        if (isStart)
        {
            while (index < map.Length - 1 && map[index] < 0) index++;
        }
        else if (isEnd)
        {
            while (index > 0 && map[index] < 0) index--;
        }

        return map[index];
    }
}

/// <summary>数式を比べる。行や列の増減で番地がずれただけの数式は、同じとみなす。</summary>
internal sealed class FormulaComparer
{
    private readonly Dictionary<string, SheetMap>.AlternateLookup<ReadOnlySpan<char>> _maps;

    /// <param name="alignments">組になったすべてのシート。ほかのシートを指す番地を読み替えるために使う。</param>
    public FormulaComparer(IEnumerable<SheetAlignment> alignments) =>
        _maps = alignments.ToDictionary(a => a.Left.Name, a => new SheetMap(a), StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    /// <param name="current">数式のあるシートの、行と列の対応。</param>
    public bool AreEqual(in CellFormula left, int leftRow, in CellFormula right, int rightRow, SheetMap current)
    {
        if (left.IsArray != right.IsArray) return false;
        if (left.Source == right.Source)
        {
            if (left.RowShift == right.RowShift && left.ColumnShift == right.ColumnShift) return true;
            if (leftRow - left.RowShift == rightRow - right.RowShift && left.Column - left.ColumnShift == right.Column - right.ColumnShift) return true;
        }

        return HaveSameMeaning(left, leftRow, right, rightRow, current) || ((left.RowShift | left.ColumnShift | right.RowShift | right.ColumnShift) != 0 && left.Text == right.Text);
    }

    /// <summary>番地以外の部分が同じで、番地がすべて同じセルを指しているか。</summary>
    private bool HaveSameMeaning(in CellFormula left, int leftRow, in CellFormula right, int rightRow, SheetMap current)
    {
        var l = new FormulaScanner(left.Source);
        var r = new FormulaScanner(right.Source);
        while (l.Read())
        {
            if (!r.Read() || l.Part != r.Part) return false;
            switch (l.Part)
            {
                case FormulaPart.Reference:
                    var (from, to) = (l.Reference.Shift(left.RowShift, left.ColumnShift), r.Reference.Shift(right.RowShift, right.ColumnShift));
                    if (from.IsRowFixed != to.IsRowFixed || from.IsColumnFixed != to.IsColumnFixed) return false;
                    var map = l.Sheet.IsEmpty ? current : FindMap(l.Sheet);
                    if (!IsShifted(from.Row, to.Row, from.IsRowFixed ? 0 : rightRow - leftRow) && map?.FindRow(from.Row, l.IsRangeStart, l.IsRangeEnd) != to.Row) return false;
                    if (!IsShifted(from.Column, to.Column, from.IsColumnFixed ? 0 : right.Column - left.Column) && map?.FindColumn(from.Column, l.IsRangeStart, l.IsRangeEnd) != to.Column) return false;
                    break;
                case FormulaPart.Sheet:
                    if (!l.Sheet.Equals(r.Sheet, StringComparison.OrdinalIgnoreCase) && !r.Sheet.Equals(FindMap(l.Sheet)?.RightName, StringComparison.OrdinalIgnoreCase)) return false;
                    break;
                default:
                    if (!l.Text.SequenceEqual(r.Text)) return false;
                    break;
            }
        }

        return !r.Read();
    }

    /// <summary>数式のあるセルから見た位置が同じか。数式を別の行に写すと、こうなる。</summary>
    private static bool IsShifted(int left, int right, int shift) => left < 0 || right < 0 ? left < 0 && right < 0 : left + shift == right;

    /// <summary>別のファイルのシートや、比べていないシートではnull。</summary>
    private SheetMap? FindMap(ReadOnlySpan<char> sheet) =>
        _maps.TryGetValue(sheet, out var map) || (sheet.Contains('\'') && _maps.TryGetValue(sheet.ToString().Replace("''", "'"), out map)) ? map : null;
}
