using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>値を比べて揃えた、シート2枚の行と列。</summary>
/// <param name="Rows">揃えた行。値に違いのある行は「変更」になっている。</param>
internal sealed record SheetAlignment(Sheet Left, Sheet Right, AlignedItem[] Rows, ColumnMap Columns, bool IsApproximate);

/// <summary>シート2枚の値を比べ、左右の行と列を揃える。数式、書式、図形は <see cref="SheetResultBuilder"/> が調べる。</summary>
internal sealed class SheetComparer(CompareOptions options, CancellationToken cancel)
{
    /// <summary>この度合い以上似ている行同士を「変更」の組にする。</summary>
    private const double RowThreshold = 0.5;

    private readonly CellComparer _comparer = new(options);

    private CancellationToken Cancel => cancel;

    public SheetAlignment Align(Sheet left, Sheet right)
    {
        var columns = ColumnMap.Identity(left.ColumnCount, right.ColumnCount);
        var rows = AlignRows(left, right, columns);

        // 揃った行が半分に満たなければ、列の挿入・削除があると考えて列の対応を調べる
        if (rows.MatchedCount * 2 < rows.MaxCount && left.ColumnCount > 1 && right.ColumnCount > 1
            && Math.Max(left.ColumnCount, right.ColumnCount) <= ColumnMatcher.MaxColumns)
        {
            var matchedColumns = ColumnMatcher.Match(left, right, _comparer, cancel);
            var matchedRows = AlignRows(left, right, matchedColumns);
            if (matchedRows.MatchedCount > rows.MatchedCount) (columns, rows) = (matchedColumns, matchedRows);
        }

        var source = new RowSource(this, left, right, columns);
        return new SheetAlignment(left, right, new AlignmentBuilder(source, RowThreshold, cancel).Build(rows.RightOfLeft).Rows, columns, rows.IsApproximate);
    }

    /// <param name="RightOfLeft">左の行に対応する右の行。</param>
    /// <param name="MatchedCount">値がすべて同じ行の数。空の行は数えない。</param>
    /// <param name="MaxCount">空でない行の数。左右で多いほう。</param>
    private sealed record RowAlignment(int[] RightOfLeft, int MatchedCount, int MaxCount, bool IsApproximate);

    private RowAlignment AlignRows(Sheet left, Sheet right, ColumnMap columns)
    {
        const ulong blank = 0;
        var leftHashes = HashRows(left, columns, Side.Left);
        var rightHashes = HashRows(right, columns, Side.Right);
        var (rightOfLeft, isApproximate) = SequenceAligner.Align(leftHashes, rightHashes, cancel);

        var matched = 0;
        for (var i = 0; i < rightOfLeft.Length; i++)
        {
            if (rightOfLeft[i] >= 0 && leftHashes[i] != blank) matched++;
        }

        var max = Math.Max(leftHashes.Count(h => h != blank), rightHashes.Count(h => h != blank));
        return new RowAlignment(rightOfLeft, matched, max, isApproximate);
    }

    /// <summary>行ごとの要約値を作る。空の行は0になる。</summary>
    private ulong[] HashRows(Sheet sheet, ColumnMap columns, Side side)
    {
        var lookup = columns.CreateLookup(side, sheet.ColumnCount);
        var hashes = new ulong[sheet.RowCount];
        for (var r = 0; r < hashes.Length; r++)
        {
            if ((r & 1023) == 0) cancel.ThrowIfCancellationRequested();
            ulong hash = 0;
            foreach (ref readonly var cell in sheet.GetRow(r).Cells.AsSpan())
            {
                var column = lookup[cell.Column];
                if (columns.Reliable[column]) hash = CellComparer.Mix(hash ^ (_comparer.GetHash(cell) + (ulong)(column + 1) * 0x9E3779B97F4A7C15));
            }

            hashes[r] = hash;
        }

        return hashes;
    }

    /// <summary>行の比べ方。揃えた並びを作るのは <see cref="AlignmentBuilder"/> が受け持つ。</summary>
    private sealed class RowSource : IAlignmentSource
    {
        private readonly SheetComparer _owner;
        private readonly Sheet _left;
        private readonly Sheet _right;
        private readonly ColumnMap _columns;
        private readonly int[] _leftLookup;
        private readonly int[] _rightLookup;

        public RowSource(SheetComparer owner, Sheet left, Sheet right, ColumnMap columns)
        {
            _owner = owner;
            _left = left;
            _right = right;
            _columns = columns;
            _leftLookup = columns.CreateLookup(Side.Left, left.ColumnCount);
            _rightLookup = columns.CreateLookup(Side.Right, right.ColumnCount);
        }

        public int LeftCount => _left.RowCount;
        public int RightCount => _right.RowCount;

        /// <summary>行の中身を消した場合や、1つか2つしか値のない行を書き換えた場合は、1つの変更として見せる。</summary>
        public bool IsRewrite(int leftRow, int rightRow) => IsRewrite(_left.GetRow(leftRow).Cells, _right.GetRow(rightRow).Cells);

        public bool IsIgnorable(Side side, int index) => false;

        private bool IsRewrite(Cell[] left, Cell[] right)
        {
            if (left.Length == 0 || right.Length == 0) return left.Length != right.Length;
            if (left.Length > 2 || left.Length != right.Length) return false;
            return left.Zip(right).All(p => _leftLookup[p.First.Column] == _rightLookup[p.Second.Column]);
        }

        /// <summary>
        /// 行を見分けやすい列（番号など）を使って対応付ける。
        /// 全行の更新日だけが変わったような表でも、行の追加・削除を見つけられる。
        /// </summary>
        public int[]? AlignByKey(int l0, int l1, int r0, int r1)
        {
            var key = FindKeyColumn(l0, l1, r0, r1);
            return key < 0 ? null : SequenceAligner.Align(HashColumn(_left, l0, l1, _columns.Items[key].Left),
                HashColumn(_right, r0, r1, _columns.Items[key].Right), _owner.Cancel).RightOfLeft;
        }

        /// <summary>左右に共通する値の種類が最も多い列を探す。</summary>
        private int FindKeyColumn(int l0, int l1, int r0, int r1)
        {
            var values = new HashSet<ulong>?[_columns.Items.Length];
            for (var i = l0; i < l1; i++)
            {
                foreach (ref readonly var cell in _left.GetRow(i).Cells.AsSpan()) (values[_leftLookup[cell.Column]] ??= []).Add(_owner._comparer.GetHash(cell));
            }

            _owner.Cancel.ThrowIfCancellationRequested();
            var common = new int[values.Length];
            for (var j = r0; j < r1; j++)
            {
                foreach (ref readonly var cell in _right.GetRow(j).Cells.AsSpan())
                {
                    var column = _rightLookup[cell.Column];
                    if (values[column]?.Remove(_owner._comparer.GetHash(cell)) == true) common[column]++;
                }
            }

            var best = Array.IndexOf(common, common.Max());
            return common[best] * 2 >= Math.Min(l1 - l0, r1 - r0) ? best : -1;
        }

        private ulong[] HashColumn(Sheet sheet, int start, int end, int column)
        {
            var hashes = new ulong[end - start];
            for (var i = start; i < end; i++) hashes[i - start] = _owner._comparer.GetHash(sheet.GetRow(i).GetCell(column));
            return hashes;
        }

        /// <summary>行の似ている度合い。空のセルは数えない。</summary>
        public double GetSimilarity(int leftRow, int rightRow)
        {
            var (leftSource, rightSource) = (_left.GetRow(leftRow), _right.GetRow(rightRow));
            var (left, right) = (leftSource.Cells, rightSource.Cells);
            var hasFormulas = leftSource.Formulas.Length > 0 && rightSource.Formulas.Length > 0;
            var score = new RowScore();
            int i = 0, j = 0;
            while (i < left.Length || j < right.Length)
            {
                var l = i < left.Length ? _leftLookup[left[i].Column] : int.MaxValue;
                var r = j < right.Length ? _rightLookup[right[j].Column] : int.MaxValue;
                if (l == r)
                {
                    var similarity = _owner._comparer.GetSimilarity(left[i], right[j]);
                    if (similarity < 1 && hasFormulas) similarity = Math.Max(similarity, MeasureFormulas(leftSource, left[i].Column, rightSource, right[j].Column));
                    score.AddPair(similarity, GetWeight(left[i]), GetWeight(right[j]));
                    i++;
                    j++;
                }
                else if (l < r)
                {
                    if (_columns.Items[l].Kind == ChangeKind.Same) score.AddLeft(GetWeight(left[i]));
                    i++;
                }
                else
                {
                    if (_columns.Items[r].Kind == ChangeKind.Same) score.AddRight(GetWeight(right[j]));
                    j++;
                }
            }

            return score.Value;

            // 合計の行のように、数式が同じで計算結果だけが変わった行も、似ているとみなす。数式を比べない設定でも、行の対応は変えない
            static double MeasureFormulas(SheetRow left, int leftColumn, SheetRow right, int rightColumn) =>
                left.GetFormula(leftColumn) is { } l && right.GetFormula(rightColumn) is { } r ? TextSimilarity.Measure(l.Source, r.Source) : 0;

            static double GetWeight(in Cell cell) => RowScore.GetWeight(cell.Kind == CellKind.Text ? cell.Text.Length : 1);
        }

        /// <summary>値の違う列のうち、最も左のもの。片側にしかない列は見ない。</summary>
        public int FindFirstChange(int leftRow, int rightRow)
        {
            var left = _left.GetRow(leftRow).Cells;
            var right = _right.GetRow(rightRow).Cells;
            int i = 0, j = 0;
            while (i < left.Length || j < right.Length)
            {
                var l = i < left.Length ? _leftLookup[left[i].Column] : int.MaxValue;
                var r = j < right.Length ? _rightLookup[right[j].Column] : int.MaxValue;
                if (l == r)
                {
                    if (!_owner._comparer.AreEqual(left[i++], right[j++])) return l;
                    continue;
                }

                var column = Math.Min(l, r);
                if (l < r) i++;
                else j++;
                if (_columns.Items[column].Kind == ChangeKind.Same) return column;
            }

            return -1;
        }
    }
}
