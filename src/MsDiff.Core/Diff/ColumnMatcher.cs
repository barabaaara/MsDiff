using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>左右の列の対応。</summary>
/// <param name="Items">左右を揃えた列の並び。</param>
/// <param name="Reliable">行の対応付けに使ってよい列か。値が大きく変わった列はfalse。</param>
public sealed record ColumnMap(AlignedItem[] Items, bool[] Reliable)
{
    /// <summary>同じ列番号同士を対応させる。片側にしかない列は追加・削除とする。</summary>
    public static ColumnMap Identity(int leftCount, int rightCount)
    {
        var items = new AlignedItem[Math.Max(leftCount, rightCount)];
        for (var i = 0; i < items.Length; i++)
        {
            items[i] = i >= leftCount ? new AlignedItem(-1, i, ChangeKind.Added)
                : i >= rightCount ? new AlignedItem(i, -1, ChangeKind.Deleted)
                : new AlignedItem(i, i, ChangeKind.Same);
        }

        return new ColumnMap(items, Array.ConvertAll(items, i => i.Kind == ChangeKind.Same));
    }

    /// <summary>シートの列番号から、揃えた並びの番号を引く表を作る。</summary>
    public int[] CreateLookup(Side side, int columnCount)
    {
        var lookup = new int[columnCount];
        for (var i = 0; i < Items.Length; i++)
        {
            var column = Items[i].GetIndex(side);
            if (column >= 0) lookup[column] = i;
        }

        return lookup;
    }
}

/// <summary>値の集まりが似ている列同士を、順番を保って対応付ける。列の挿入・削除を見つけるために使う。</summary>
public static class ColumnMatcher
{
    /// <summary>これより列が多いシートでは、時間がかかるため調べない。</summary>
    public const int MaxColumns = 300;

    private const int SketchSize = 128;
    private const double PairThreshold = 0.35;
    private const double ReliableThreshold = 0.5;
    private const double HeaderWeight = 0.3;

    public static ColumnMap Match(Sheet left, Sheet right, CellComparer comparer, CancellationToken cancel)
    {
        var leftColumns = Summarize(left, comparer, cancel);
        var rightColumns = Summarize(right, comparer, cancel);
        int n = leftColumns.Length, m = rightColumns.Length;

        var overlap = new double[n, m];
        var score = new double[n, m];
        for (var i = 0; i < n; i++)
        {
            cancel.ThrowIfCancellationRequested();
            for (var j = 0; j < m; j++)
            {
                overlap[i, j] = MeasureOverlap(leftColumns[i].Sketch, rightColumns[j].Sketch);
                var sameHeader = leftColumns[i].Header == rightColumns[j].Header;
                score[i, j] = (overlap[i, j] + (sameHeader ? HeaderWeight : 0)) / (1 + HeaderWeight);
            }
        }

        var pairs = MonotonicPairing.Find(n, m, (i, j) => score[i, j], PairThreshold);
        var items = new List<AlignedItem>();
        var reliable = new List<bool>();
        int x = 0, y = 0;
        foreach (var (i, j) in pairs.Append((n, m)))
        {
            AddGap(x, i, y, j);
            if (i < n) Add(new AlignedItem(i, j, ChangeKind.Same), overlap[i, j] >= ReliableThreshold);
            x = i + 1;
            y = j + 1;
        }

        return new ColumnMap([.. items], [.. reliable]);

        void Add(AlignedItem item, bool isReliable)
        {
            items.Add(item);
            reliable.Add(isReliable);
        }

        // 似た相手が見つからなかった列。数が同じなら値が全部変わった列とみなし、違えば見出しで探す。
        void AddGap(int l0, int l1, int r0, int r1)
        {
            var sameCount = l1 - l0 == r1 - r0;
            while (l0 < l1 || r0 < r1)
            {
                if (l0 < l1 && r0 < r1 && (sameCount || leftColumns[l0].Header == rightColumns[r0].Header))
                    Add(new AlignedItem(l0++, r0++, ChangeKind.Same), false);
                else if (l0 < l1 && !HasHeader(rightColumns, r0, r1, leftColumns[l0].Header)) Add(new AlignedItem(l0++, -1, ChangeKind.Deleted), false);
                else if (r0 < r1) Add(new AlignedItem(-1, r0++, ChangeKind.Added), false);
                else Add(new AlignedItem(l0++, -1, ChangeKind.Deleted), false);
            }
        }
    }

    private static bool HasHeader(ColumnSummary[] columns, int start, int end, ulong header)
    {
        for (var i = start; i < end; i++)
        {
            if (columns[i].Header == header) return true;
        }

        return false;
    }

    /// <param name="Header">最初の空でないセルの要約値。</param>
    /// <param name="Sketch">値の要約値のうち、小さいほうから一定数。列全体の値の集まりを代表する。</param>
    private sealed record ColumnSummary(ulong Header, ulong[] Sketch);

    private static ColumnSummary[] Summarize(Sheet sheet, CellComparer comparer, CancellationToken cancel)
    {
        var headers = new ulong[sheet.ColumnCount];
        var sketches = new SortedSet<ulong>[sheet.ColumnCount];
        for (var c = 0; c < sketches.Length; c++) sketches[c] = [];

        for (var r = 0; r < sheet.RowCount; r++)
        {
            if ((r & 1023) == 0) cancel.ThrowIfCancellationRequested();
            foreach (ref readonly var cell in sheet.GetRow(r).Cells.AsSpan())
            {
                var hash = comparer.GetHash(cell);
                var sketch = sketches[cell.Column];
                if (headers[cell.Column] == 0) headers[cell.Column] = hash;
                if (sketch.Count == SketchSize)
                {
                    if (hash >= sketch.Max || !sketch.Add(hash)) continue;
                    sketch.Remove(sketch.Max);
                }
                else sketch.Add(hash);
            }
        }

        return [.. headers.Zip(sketches, (header, sketch) => new ColumnSummary(header, [.. sketch]))];
    }

    /// <summary>2つの集まりに共通する値の割合を見積もる。</summary>
    private static double MeasureOverlap(ulong[] left, ulong[] right)
    {
        if (left.Length == 0 || right.Length == 0) return left.Length == right.Length ? 1 : 0;

        int i = 0, j = 0, common = 0, total = 0;
        while (total < SketchSize && (i < left.Length || j < right.Length))
        {
            total++;
            if (j == right.Length || (i < left.Length && left[i] < right[j])) i++;
            else if (i == left.Length || right[j] < left[i]) j++;
            else
            {
                common++;
                i++;
                j++;
            }
        }

        return (double)common / total;
    }
}
